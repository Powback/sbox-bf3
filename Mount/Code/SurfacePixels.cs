using System;
using System.IO;
using System.Collections.Generic;
using System.Buffers.Binary;

namespace Bf3;

// Decode the two normal channels before packing them for standard.shader.
// BC5 uses independent BC4 blocks. NormalDXT1 uses the red and green of BC1.
public static class SurfacePixels
{
    public static List<byte[]> Mips(int w, int h, byte[] pixels)
    {
        if (w < 1 || h < 1 || (long)w*h*4 != pixels.Length) throw new InvalidDataException("Invalid mip source");
        var levels = new List<byte[]> { pixels };
        while (w > 1 || h > 1)
        {
            int width = Math.Max(1,w/2), height = Math.Max(1,h/2);
            var next = new byte[width*height*4];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int src = 8*(y*w+x), dst = 4*(y*width+x);
                int right = w == 1 ? 0 : 4, down = h == 1 ? 0 : w*4;
                for (int i = 0; i < 4; i++,src++)
                    next[dst+i] = (byte)((pixels[src]+pixels[src+right]+pixels[src+down]+pixels[src+right+down]+2)/4);
            }
            levels.Add(next);
            pixels = next;
            w = width;
            h = height;
        }
        return levels;
    }

    // The layer maps are cell-centred. Interpolate the mask before sampling each
    // texture in world space so the pattern stays aligned across tile boundaries.
    public static byte[] Blend(float x, float z, float step, int n, byte[] weights,
        (int Width,int Height,byte[] Pixels)[] sources,List<int> active)
    {
        int side = n*4, channels = weights.Length/(n*n);
        var pixels = new byte[side*side*4];
        for (int row = 0; row < side; row++)
        for (int col = 0; col < side; col++)
        {
            float u = (float)row*n/(side-1), v = (float)col*n/(side-1);
            float a = Math.Clamp(u-0.5f,0,n-1), b = Math.Clamp(v-0.5f,0,n-1);
            int at = ((int)b*n + (int)a)*channels;
            int right = a >= n-1 ? 0 : channels, down = b >= n-1 ? 0 : n*channels;
            a -= (int)a;
            b -= (int)b;
            float s = (z+v*step)/6, t = (x+u*step)/6;
            s -= MathF.Floor(s);
            t -= MathF.Floor(t);
            float red = 0, green = 0, blue = 0;
            foreach (int k in active)
            {
                int i = at+k;
                float weight = ((1-a)*weights[i]+a*weights[i+right])*(1-b) +
                    ((1-a)*weights[i+down]+a*weights[i+right+down])*b;
                if (weight <= 0) continue;
                var (width,height,tex) = sources[k];
                int src = 4*((int)(t*height)*width+(int)(s*width));
                red += tex[src]*weight;
                green += tex[src+1]*weight;
                blue += tex[src+2]*weight;
            }
            int dst = (row*side+col)*4;
            pixels[dst] = (byte)(red/255+0.5f);
            pixels[dst+1] = (byte)(green/255+0.5f);
            pixels[dst+2] = (byte)(blue/255+0.5f);
            pixels[dst+3] = 255;
        }
        return pixels;
    }

    static ulong Channel(ReadOnlySpan<byte> src, Span<byte> table)
    {
        int a = table[0] = src[0], b = table[1] = src[1];
        int n = a > b ? 7 : 5;
        for (int i = 1; i < n; i++) table[i+1] = (byte)(((n-i)*a + i*b + n/2)/n);
        if (n == 5) { table[6] = 0; table[7] = 255; }
        return BinaryPrimitives.ReadUInt64LittleEndian(src) >> 16;
    }

    static int Rgb(int c) => ((c >> 11)*255/31) | (((c >> 5 & 63)*255/63) << 8) | ((c & 31)*255/31 << 16);
    static int Mix(int a, int b, int n)
    {
        int result = 0;
        for (int i = 0; i <= 16; i += 8)
            result |= ((((a >> i & 255)*(n-1) + (b >> i & 255))/n) << i);
        return result;
    }

    // Some asphalt shaders store independent detail and wear masks in RGB.
    // Detect both yellow masks and blue packed surfaces. Use the center of the road ribbon for color.
    public static void Asphalt(byte[] pixels, int width=0, byte[] road = null, int roadWidth = 0)
    {
        long green=0, blue=0;
        for (int i=0;i<pixels.Length;i+=4) { green+=pixels[i+1]; blue+=pixels[i+2]; }
        if (blue*3 >= green && blue < green*2) return;
        int roadHeight = roadWidth > 0 ? road.Length/(roadWidth*4) : 0;
        for (int i=0;i<pixels.Length;i+=4)
        {
            int shade = (pixels[i]+2*pixels[i+1])/4;
            if (roadHeight > 0)
            {
                // Keep the source cracks and avoid sampling the dirt shoulder.
                int x = roadWidth/2 + (i/4%width)%Math.Max(1,roadWidth/4);
                int y = (i/4/width)%roadHeight;
                int at = (x+y*roadWidth)*4;
                float detail = Math.Clamp(shade/(blue>green ? 57f : 78f),0.35f,1.3f);
                for (int k=0;k<3;k++) pixels[i+k]=(byte)Math.Min(255,road[at+k]*detail);
                continue;
            }
            pixels[i]=(byte)shade;
            pixels[i+1]=(byte)shade;
            pixels[i+2]=(byte)(shade+3);
        }
    }

    public static byte[] Decode(ReadOnlySpan<byte> data, int width, int height, string format, bool sourceNormals = false)
    {
        bool bc5 = format == "NormalDXN";
        bool normal = bc5 || format == "NormalDXT1";
        int stride = bc5 || format == "DXT5" ? 16 : 8;
        if (width is < 1 or > 2048 || height is < 1 or > 2048 ||
            data.Length != ((width+3)/4)*((height+3)/4)*stride) throw new InvalidDataException("Invalid surface mip");
        var pixels = new byte[width*height*4];
        Span<byte> r = stackalloc byte[8], g = stackalloc byte[8];
        Span<int> rgb = stackalloc int[4];
        for (int y = 0; y < height; y += 4)
        for (int x = 0; x < width; x += 4, data = data[stride..])
        {
            ulong red = 0, green = 0;
            uint bits = 0;
            if (bc5)
            {
                red = Channel(data,r);
                green = Channel(data[8..],g);
            }
            else
            {
                var block = data[(stride-8)..];
                int a = BinaryPrimitives.ReadUInt16LittleEndian(block);
                int b = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
                rgb[0] = Rgb(a);
                rgb[1] = Rgb(b);
                bool four = a > b || stride == 16;
                rgb[2] = Mix(rgb[0],rgb[1],four ? 3 : 2);
                rgb[3] = four ? Mix(rgb[1],rgb[0],3) : 0;
                bits = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
            }
            for (int j = 0; j < 4 && j+y < height; j++)
            for (int i = 0; i < 4 && i+x < width; i++)
            {
                int p = j*4+i, at = ((y+j)*width+x+i)*4;
                int c = rgb[(int)(bits >> (2*p) & 3)];
                if (normal)
                {
                    float u = (bc5 ? r[(int)(red >> (3*p) & 7)] : c & 255) / 127.5f - 1;
                    float v = (bc5 ? g[(int)(green >> (3*p) & 7)] : c >> 8 & 255) / 127.5f - 1;
                    float z = MathF.Sqrt(MathF.Max(0,1-u*u-v*v));
                    // The native terrain compiler expects XYZ, unlike standard.shader's packed RG.
                    if (sourceNormals)
                    {
                        pixels[at] = (byte)MathF.Round((u+1)*127.5f);
                        pixels[at+1] = (byte)MathF.Round((v+1)*127.5f);
                        pixels[at+2] = (byte)MathF.Round((z+1)*127.5f);
                        pixels[at+3] = 255;
                        continue;
                    }
                    float scale = 127.5f / (MathF.Abs(u)+MathF.Abs(v)+z);
                    pixels[at] = (byte)Math.Clamp(128.5f+(u+v)*scale,0,255);
                    pixels[at+1] = (byte)Math.Clamp(128.5f+(u-v)*scale,0,255);
                    pixels[at+2] = 190;
                }
                else
                {
                    pixels[at] = (byte)c;
                    pixels[at+1] = (byte)(c >> 8);
                    pixels[at+2] = (byte)(c >> 16);
                }
                pixels[at+3] = 255;
            }
        }
        return pixels;
    }
}
