using System;
using System.IO;
using System.Buffers.Binary;
using Sandbox;

namespace Bf3;

public sealed record Dds(int Width, int Height, int Levels, ImageFormat Format, byte[] Blocks)
{
    public static Dds Parse(ReadOnlySpan<byte> data)
    {
        static int Read(ReadOnlySpan<byte> span, int offset) =>
            BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset, 4));
        if (data.Length < 128 || !data[..4].SequenceEqual("DDS "u8) ||
            Read(data, 4) != 124 || Read(data, 76) != 32 || (Read(data, 80) & 4) == 0 ||
            Read(data, 112) != 0)
            throw new InvalidDataException("Expected a 2D FourCC DDS.");
        int w = Read(data, 16), h = Read(data, 12), levels = Read(data, 28);
        if (levels == 0) levels = 1;
        if (w is < 1 or > 16384 || h is < 1 or > 16384 || levels < 1 ||
            levels > 1 + int.Log2(Math.Max(w, h)))
            throw new InvalidDataException("Invalid dimensions or mip count.");
        var format = Read(data, 84) switch
        {
            0x31545844 => ImageFormat.DXT1,
            0x33545844 => ImageFormat.DXT3,
            0x35545844 => ImageFormat.DXT5,
            _ => throw new NotSupportedException("Expected DXT1, DXT3 or DXT5.")
        };
        int size = 0;
        for (int i = 0; i < levels; i++)
            size += ((Math.Max(1, w >> i) + 3) / 4) * ((Math.Max(1, h >> i) + 3) / 4)
                * (format == ImageFormat.DXT1 ? 8 : 16);
        if (size != data.Length - 128) throw new InvalidDataException("DDS mip payload length mismatch.");
        return new(w, h, levels, format, data[128..].ToArray());
    }
}
