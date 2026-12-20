using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Bf3;

sealed class LevelScene(string key, List<Placement> objects, List<Transform> spawns) : SceneLoader<Bf3Mount>
{
    public override string Title => key switch
    {
        "mp_007" => "Caspian Border",
        "xp2_factory" => "Scrapmetal",
        "xp2_office" => "Operation 925",
        "xp2_palace" => "Donya Fortress",
        "xp2_skybar" => "Ziba Tower",
        _ => key
    };

    // SceneLoader serializes the temporary Scene synchronously. Resolve assets
    // first, before the SDK opens its scene and callback scopes.
    readonly Dictionary<string,Model> prepared = new();

    protected override async Task<object> LoadAsync()
    {
        async Task Prepare(string path)
        {
            if (prepared.ContainsKey(path)) return;
            prepared[path] = await Model.LoadAsync($"mount://bf3/{path}.vmdl");
            if (prepared.Count % 16 == 0) await Task.Yield();
        }

        try
        {
#if BF3_CLIENT
            if (key == "mp_007")
                for (int i = 0; i < Landscape.Groups; i++)
                    await Prepare($"terrain/{key}/{i}");
#endif
            foreach (var part in objects) await Prepare("world/" + part.ModelName);
            Log.Info($"BF3 {key} prepared {prepared.Count} unique models");
            return base.Load();
        }
        finally { prepared.Clear(); }
    }

    Model Resolve(string path) => prepared.TryGetValue(path,out var model) ? model : Model.Load($"mount://bf3/{path}.vmdl");

    protected override void BuildScene()
    {
        var sun = new GameObject(true, "Daylight");
        sun.WorldRotation = Rotation.From(55, 25, 0);
        var light = sun.Components.Create<DirectionalLight>();
        light.LightColor = Color.White * 1.8f;
        light.SkyColor = new Color(0.67f, 0.77f, 0.93f) * 0.65f;
#if BF3_CLIENT
        if (key == "mp_007")
        {
            for (int i = 0; i < Landscape.Groups; i++)
            {
                var ground = Resolve($"terrain/{key}/{i}");
                if (ground == null || ground.IsError) throw new System.InvalidOperationException($"Missing terrain group {i}");
                var tile = new GameObject(false, $"Ground {i}") { IsStatic = true };
                tile.Components.Create<ModelRenderer>().Model = ground;
                var solid = tile.Components.Create<ModelCollider>();
                solid.Static = true;
                solid.Model = ground;
                tile.Enabled = true;
            }
        }
#endif
        int placed = 0;
        foreach (var part in objects)
        {
            var model = Resolve("world/" + part.ModelName);
            if (model == null || model.IsError) continue;
            var obj = new GameObject(false, part.ModelName) { WorldTransform = part.Pose, IsStatic = true };
            if (!part.ModelName.Contains("invisiblecollision"))
                obj.Components.Create<ModelRenderer>().Model = model;
            var collider = obj.Components.Create<ModelCollider>();
            collider.Static = true;
            collider.Model = model;
            obj.Enabled = true;
            placed++;
        }
        foreach (var spawn in spawns)
        {
            var point = new GameObject(true, "Player spawn");
            point.WorldPosition = spawn.Position + Vector3.Up * 12;
            point.WorldRotation = spawn.Rotation;
            point.Components.Create<SpawnPoint>();
        }
        Log.Info($"BF3 {key} placed {placed}/{objects.Count} models and {spawns.Count} spawn points.");
    }
}
