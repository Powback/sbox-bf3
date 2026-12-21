using Editor;
using System.Linq;
using Sandbox.Mounting;

namespace Bf3;

public static class CatalogCheck
{
    static BaseGameMount materialMount;

    [EditorEvent.Frame]
    public static async void Check()
    {
        var source = Directory.Get("bf3");
        if (source == null || source == materialMount || !source.IsIndexed) return;
        materialMount = source;
        if (source.Resources.Count == 0) return;
        try
        {
            const string sample = "mount://bf3/models/objects/litter_01/litter_01_mesh.vmdl";
            var location = new MountLocation(source, sample[..sample.LastIndexOf('/')]);
            var file = location.GetFiles().First(f => f.Name == "litter_01_mesh.vmdl");
            var entry = new AssetEntry(file, null);
            var path = Bf3Placement.ModelPath(entry);
            var drag = path + Bf3Placement.Suffix;
            var handler = await BaseDropObject.CreateDropFor(drag);
            if (handler != null) await handler.StartInitialize(drag);
            Log.Info($"BF3 placement path={path == sample}, handler={handler is Bf3ModelDrop}, bounds={handler?.Bounds}");
            handler?.Delete();
            var model = Bf3Placement.Load(path);
            Log.Info($"BF3 model check valid={model != null && !model.IsError}, bounds={model?.Bounds}");
            var surface = model?.Materials.FirstOrDefault();
            var color = surface?.GetTexture("g_tColor");
            var normal = surface?.GetTexture("g_tNormal");
            var ao = surface?.GetTexture("g_tAmbientOcclusion");
            Log.Info($"BF3 standard inputs flat normal={normal?.Width}x{normal?.Height}, white AO={ao == Sandbox.Texture.White}");
            Log.Info($"BF3 bound color check {color?.Width}x{color?.Height}, expected 256x256");
            const string prop = "mount://bf3/prefabs/objects/litter_01/litter_01.prefab";
            var prefab = Sandbox.PrefabFile.Load(prop);
            if (prefab != null)
            {
                using var scope = new PrefabBuilder().WithName("bf3_prop_check").Scope();
                var instance = Sandbox.GameObject.Clone(prefab);
                var renderer = instance.Components.GetInDescendantsOrSelf<Sandbox.ModelRenderer>();
                var box = instance.Components.GetInDescendantsOrSelf<Sandbox.BoxCollider>();
                Log.Info($"BF3 prefab check renderer={renderer?.Model != null}, collider={box != null}");
            }
            var texture = Sandbox.Texture.Load("mount://bf3/textures/animations/characters/rat/textures/rat_d.vtex");
            Log.Info($"BF3 texture check {texture?.Width}x{texture?.Height}");
        }
        catch (System.Exception ex) { Log.Warning($"BF3 asset check failed {ex}"); }
        foreach (var kind in new[] { "models", "textures", "prefabs", "maps" })
        {
            var first = source.Resources.FirstOrDefault(r => r.Path.StartsWith($"mount://bf3/{kind}/"));
            if (first == null) continue;
            var folder = new MountLocation(source, first.Path.Substring(0, first.Path.LastIndexOf('/')));
            var visible = folder.GetFiles().Any(f => f.Name == first.Path.Split('/').Last());
            var asset = AssetSystem.FindByPath(first.Path);
            Log.Info($"BF3 {kind} browser folder entry={visible}, asset lookup={asset != null}, {first.Path}");
        }
    }
}
