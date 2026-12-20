using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;

namespace Bf3;

public class Bf3Mount : BaseGameMount
{
    const long App = 1238820;
    public override long? SteamAppId => App;
    public override string Ident => "bf3";
    public override string Title => "Battlefield 3";
    protected virtual BaseFileSystem Cache => FileSystem.Data;

    protected BaseFileSystem GameFiles;
    internal void Warn(string message) => Log.Warning(message);

    protected override void Initialize(InitializeContext context)
    {
        if (!context.IsAppInstalled(App))
        {
            context.AddError("Battlefield 3 is not installed via Steam.");
            return;
        }
        var game = GameFiles = context.GetFileSystem(App);
        if (game == null || !game.FileExists("Data/layout.toc"))
        {
            context.AddError("Battlefield 3 Data/layout.toc is unavailable.");
            return;
        }
        IsInstalled = true;
        Log.Info("BF3 detected Steam install and Data/layout.toc.");
#if !BF3_CLIENT
        _ = PrepareCatalog();
#endif
    }

    async Task PrepareCatalog()
    {
        try
        {
            // Mount registration completes after Initialize returns.
            await Task.Delay(1250);
            if (Game.Ident != "local.bf3" || Sandbox.Mounting.Directory.Get(Ident) != this) return;
            var active = await Sandbox.Mounting.Directory.Mount(Ident);
            if (active != null)
                Log.Info($"BF3 registered {active.Resources.Count} entries. First record {active.Resources.FirstOrDefault()?.Path}");
        }
        catch (Exception ex) { Log.Warning($"BF3 initialization failed: {ex.Message}"); }
    }

    protected virtual BaseFileSystem CatalogFiles => FileSystem.Mounted;
    const string CatalogPath = "bf3_index/catalog.txt";

    [ConCmd("bf3_find")]
    public static void Find(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        if (Sandbox.Mounting.Directory.Get("bf3") is not Bf3Mount source) return;
        var results = source.Resources.Where(r => r.Path.Contains(query, StringComparison.OrdinalIgnoreCase));
        int total = 0;
        foreach (var record in results)
        {
            if (++total <= 30) source.Log.Info(record is LiveAsset info ? info.Description : record.Path);
        }
        source.Log.Info($"BF3 found {total} matching records, showing up to 30.");
    }

#if BF3_CLIENT
    protected virtual string GameRoot => System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(
        GameFiles.GetFullPath("Data/layout.toc")));
#endif

    protected override Task Mount(MountContext context)
    {
        try
        {
#if BF3_CLIENT
            var root = GameRoot;
            var index = ArchiveCache.Read(root, message => Log.Info(message));
            RegisterCatalog(context, index[0], index[1]);
#else
            var files = CatalogFiles;
            const string bindings = "bf3_index/bindings.txt";
            if (files?.FileExists(CatalogPath) == true)
                RegisterCatalog(context, files.ReadAllText(CatalogPath), files.FileExists(bindings) ? files.ReadAllText(bindings) : "");
            else Log.Warning("Missing local BF3 index. Run the catalog command from the project root.");
#endif
        }
        catch (Exception ex) { Log.Warning($"BF3 catalog unavailable: {ex.Message}"); }
        try { RegisterCache(context); }
        catch (Exception ex) { Log.Warning($"BF3 cache unavailable: {ex.Message}"); }
        IsMounted = true;
        return Task.CompletedTask;
    }

    readonly Dictionary<string,string> colors = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> props = new(StringComparer.OrdinalIgnoreCase);
    public string PrefabModel(string path) => props.TryGetValue(path, out var model) ? model : null;

    internal Material Surface(string name, string slot)
    {
        if (colors.TryGetValue(name + "/" + slot, out var path))
        {
            try
            {
                var texture = Texture.Load($"mount://bf3/textures/{path}.vtex");
                if (texture != null && texture.Width > 0)
                {
                    return Standard($"bf3/{name}/{slot}", texture);
                }
            }
            catch (Exception ex) { Log.Warning($"BF3 material {name} slot {slot}: {ex.Message}"); }
        }
        return Neutral();
    }

    Texture flatNormal;
    Material Standard(string name, Texture color)
    {
        // standard.shader reads AO and packed normal/roughness even for color-only meshes.
        // RG 128/128 decodes to the tangent-space +Z axis. B controls roughness.
        flatNormal ??= Texture.Create(1, 1, ImageFormat.RGBA8888)
            .WithData(new byte[] { 128, 128, 190, 255 }).Finish();
        var material = Material.Create(name, "shaders/standard.shader");
        material.Set("g_tColor", color);
        material.Set("g_tNormal", flatNormal);
        material.Set("g_tAmbientOcclusion", Texture.White);
        return material;
    }

    Material neutral;
    Material Neutral()
    {
        if (neutral != null) return neutral;
        var gray = Texture.Create(1, 1, ImageFormat.RGBA8888).WithData(new byte[] { 155, 155, 155, 255 }).Finish();
        neutral = Standard("bf3_unmapped", gray);
        return neutral;
    }

    void RegisterBindings(MountContext context, HashSet<string> seen, string bindings)
    {
        colors.Clear();
        props.Clear();
        foreach (var line in bindings.Split('\n'))
        {
            var f = line.TrimEnd('\r').Split('\t');
            if (f.Length == 4 && (f[0] is "color" or "shader" or "fallback") && seen.Contains("models/" + f[1]) && seen.Contains("textures/" + f[3]))
                colors[f[1] + "/" + f[2]] = f[3];
            if (f.Length != 3 || f[0] != "prop" || !seen.Contains("models/" + f[2]) ||
                f[1].Split('/').Any(s => s is "" or "." or "..") ||
                f[1].Any(c => char.IsControl(c) || ":*?<>|\\".Contains(c))) continue;
            var path = "prefabs/" + f[1];
            if (!props.TryAdd($"mount://bf3/{path}.prefab", $"mount://bf3/models/{f[2]}.vmdl")) continue;
            var loader = new PropPrefab(f[2], f[1].Split('/').Last().Replace('_', ' '));
            loader.Tags.Add("item");
            context.Add(ResourceType.PrefabFile, path, loader);
        }
        Log.Info($"BF3 registered {colors.Count} color bindings and {props.Count} static prop prefabs in Q > Entities > Games > Battlefield 3.");
    }

    void RegisterCatalog(MountContext context, string text, string bindings)
    {
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int meshes = 0, textures = 0, rejected = 0;
        foreach (var row in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = row.TrimEnd('\r').Split('\t');
            if (fields.Length != 8 || fields[0] is not ("MeshSet" or "DxTexture") ||
                !long.TryParse(fields[1], out var size) || size < 0 ||
                fields[2].Any(c => char.IsControl(c) || ":*?<>|\\".Contains(c)) ||
                fields[2].Split('/').Any(segment => segment is "" or "." or ".."))
            {
                rejected++;
                continue;
            }
            bool model = fields[0] == "MeshSet";
            var path = (model ? "models/" : "textures/") + fields[2];
            if (!LiveAsset.Supports(fields, model)) { rejected++; continue; }
            if (!seen.Add(path)) { rejected++; continue; }
            context.Add(model ? ResourceType.Model : ResourceType.Texture, path, new LiveAsset(GameFiles, fields, model, size));
            if (fields[0] == "MeshSet") meshes++; else textures++;
        }
        RegisterBindings(context, seen, bindings);
        Log.Info($"BF3 live assets: {meshes} meshes, {textures} textures, {rejected} skipped.");
    }

    void RegisterCache(MountContext context)
    {
        var cache = Cache;
        const string manifest = "bf3/manifest.txt";
        if (cache == null || !cache.FileExists(manifest))
        {
            return;
        }
        foreach (var entry in cache.ReadAllText(manifest).Split('\n').Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (entry.Length == 0) continue;
            if (!entry.StartsWith("textures/", StringComparison.Ordinal) ||
                !entry.EndsWith(".dds", StringComparison.Ordinal) ||
                entry.Split('/').Any(p => p.Length == 0 || p.StartsWith(".")) ||
                entry.Any(c => !(char.IsAsciiLetterOrDigit(c) || "/._-".Contains(c))))
            {
                Log.Warning($"BF3 invalid relative texture path: {entry}");
                continue;
            }
            if (!cache.FileExists("bf3/" + entry))
            {
                Log.Warning($"BF3 missing cache file: {entry}");
                continue;
            }
            context.Add(ResourceType.Texture, entry, new DdsLoader(cache, entry));
        }
    }

    sealed class DdsLoader(BaseFileSystem cache, string path) : ResourceLoader<Bf3Mount>
    {
        protected override object Load()
        {
            try
            {
                var image = Dds.Parse(cache.ReadAllBytes("bf3/" + path));
                return Texture.Create(image.Width, image.Height, image.Format)
                    .WithMips(image.Levels).WithData(image.Blocks).Finish();
            }
            catch (Exception ex)
            {
                Host.Log.Warning($"BF3 {path}: {ex.Message}");
                return null;
            }
        }
    }
}
