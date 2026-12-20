using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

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
                var ground = Model.Load($"mount://bf3/terrain/{key}/{i}.vmdl");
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
        var models = new Dictionary<string, Model>();
        int placed = 0;
        foreach (var part in objects)
        {
            if (!models.TryGetValue(part.ModelName, out var model))
            {
                model = Model.Load($"mount://bf3/world/{part.ModelName}.vmdl");
                models[part.ModelName] = model;
            }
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
