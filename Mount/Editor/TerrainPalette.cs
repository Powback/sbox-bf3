using Editor;
using Sandbox;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Security.Cryptography;

namespace Bf3;

internal static class TerrainPalette
{
    // TerrainMaterial needs image source files, so keep the local imports addressable
    // across scene saves. Never write to the game installation or distribute these.
    static async Task<string> Image(Bf3Mount mount, string source)
    {
        var (width,height,pixels) = mount.TerrainImage(source);
        if (pixels == null) return null;
        for (int i=3; i<pixels.Length; i+=4) pixels[i]=255;
        var id = Convert.ToHexString(SHA256.HashData(pixels))[..16].ToLowerInvariant();
        string relative = $"bf3_terrain/{id}_{width}x{height}.png";
        string file = Absolute(relative);
        if (!File.Exists(file))
        {
            await Task.Run(() =>
            {
                using var bitmap = new Bitmap(width,height);
                for (int i=0; i<width*height; i++)
                    bitmap.SetPixel(i%width,i/width,new Color32(pixels[i*4],pixels[i*4+1],pixels[i*4+2],255));
                File.WriteAllBytes(file,bitmap.ToPng());
            });
        }
        AssetSystem.RegisterFile(file);
        return relative;
    }

    static string Absolute(string path) => Path.Combine(Sandbox.Project.Current.GetRootPath(),"Assets",path);

    static async Task<TerrainMaterial> Import(Bf3Mount mount, string source)
    {
        Directory.CreateDirectory(Absolute("bf3_terrain"));
        var color = await Image(mount,source);
        if (color == null) return null;
        string normal = source.EndsWith("_d") || source.EndsWith("_c") ? await Image(mount,source[..^1]+"n") :
            source.Contains("_d_xp") ? await Image(mount,source.Replace("_d_xp","_n_xp")) : null;
        var name = Path.GetFileNameWithoutExtension(color);
        if (normal != null) name += "_" + Path.GetFileNameWithoutExtension(normal);
        string path = Absolute($"bf3_terrain/{name}.tmat");
        if (!File.Exists(path))
        {
            var material = new {
                AlbedoImage=color, NormalImage=normal ?? "materials/bf3/normal.png",
                RoughnessImage="materials/bf3/rough.png", HeightImage="materials/bf3/relief.png",
                AOImage="materials/bf3/ao.png", UVScale=6, NormalStrength=1,
                HeightBlendStrength=0, DisplacementScale=0, __version=0
            };
            File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(material));
        }
        var asset = AssetSystem.RegisterFile(path);
        if (asset == null) return null;
        await asset.CompileIfNeededAsync();
        return asset.LoadResource<TerrainMaterial>();
    }

    public static async Task<TerrainMaterial[]> Load(Bf3Mount mount,string[] paths)
    {
        var results = new TerrainMaterial[paths.Length];
        for (int i=0;i<paths.Length;i++)
        {
            try { results[i]=await Import(mount,paths[i]); }
            catch (Exception e) { Log.Warning($"BF3 terrain {paths[i]}: {e.Message}"); }
            if (results[i] == null)
            {
                Log.Warning($"BF3 terrain fallback for {paths[i]}");
                results[i]=ResourceLibrary.Get<TerrainMaterial>("materials/bf3/earth.tmat");
            }
            else Log.Info($"BF3 terrain material {i}: {paths[i]}");
        }
        return results;
    }
}
