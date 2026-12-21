using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Bf3;

readonly record struct Subworld(string Path,int Parent,bool AutoLoad);

sealed class LevelScene(string key, List<Placement> objects, List<(Transform Pose,int Team,int Layer)> spawns, string title, Landscape landscape, bool hasWater, List<(Transform Pose,int Layer)> objectives, List<LevelLight> lights, List<Subworld> layers, bool tdm) : SceneLoader<Bf3Mount>
{
    int groundGroups;
    public override string Title => title;

    // SceneLoader serializes the temporary Scene synchronously. Resolve assets
    // first, before the SDK opens its scene and callback scopes.
    readonly Dictionary<string,Model> prepared = new();

#if !BF3_CLIENT
    // Prepare only the placed models. The editor builds its own native terrain.
    public async Task<System.Action> PrepareEditable()
    {
        var copy = new LevelScene(key, objects, spawns, title, null, hasWater, objectives, lights, layers, tdm);
        if (hasWater)
        {
            await GameTask.RunInThreadAsync(() => landscape.GroupCount);
            copy.prepared["water/"+key] = await Model.LoadAsync($"mount://bf3/water/{key}.vmdl");
        }
        foreach (var part in objects)
        {
            var path = "world/" + part.ModelName;
            if (copy.prepared.ContainsKey(path)) continue;
            copy.prepared[path] = await Model.LoadAsync($"mount://bf3/{path}.vmdl");
            if (copy.prepared.Count % 16 == 0) await Task.Yield();
        }
        return () => copy.Populate();
    }
#endif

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
            if (landscape != null)
            {
                try
                {
                    groundGroups = await GameTask.RunInThreadAsync(() => landscape.GroupCount);
                    for (int i = 0; i < groundGroups; i++)
                        await Prepare($"terrain/{key}/{i}");
                }
                catch (System.Exception ex)
                {
                    Log.Warning($"BF3 {key} terrain unavailable: {ex.Message}");
                    groundGroups = 0;
                }
            }
            if (hasWater) await Prepare("water/"+key);
            foreach (var part in objects) await Prepare("world/" + part.ModelName);
            Log.Info($"BF3 {key} prepared {prepared.Count} unique models");
            return base.Load();
        }
        finally { prepared.Clear(); }
    }

    Model Resolve(string path) => prepared.TryGetValue(path,out var model) ? model : Model.Load($"mount://bf3/{path}.vmdl");

    protected override void BuildScene() => Populate();

    void Populate()
    {
        var sun = new GameObject(true, "Daylight") { IsStatic = true };
        sun.WorldRotation = Rotation.From(55, 25, 0);
        var light = sun.Components.Create<DirectionalLight>();
        light.LightColor = Color.White * 1.8f;
        light.SkyColor = new Color(0.67f, 0.77f, 0.93f) * 0.65f;
        // Event-controlled bundles remain separate. Disabling the parent removes
        // renderers, collision, light sources and spawn markers together.
        var roots = new List<GameObject> { null };
        if (layers != null)
            foreach (var layer in layers)
            {
                var root = new GameObject(false,layer.Path) { Parent=roots[layer.Parent] };
                root.Tags.Add("bf3_subworld");
                roots.Add(root);
            }
        if (lights != null)
        {
            foreach (var source in lights) source.Create(roots[source.Layer]);
            Log.Info($"BF3 {key} created {lights.Count} local lights");
        }
        int loadedGround = 0;
        if (groundGroups > 0)
        {
            for (int i = 0; i < groundGroups; i++)
            {
                var ground = Resolve($"terrain/{key}/{i}");
                if (ground == null || ground.IsError) continue;
                var tile = new GameObject(false, $"Ground {i}") { IsStatic = true };
                tile.Components.Create<ModelRenderer>().Model = ground;
                var solid = tile.Components.Create<ModelCollider>();
                solid.Static = true;
                solid.Model = ground;
                tile.Enabled = true;
                loadedGround++;
            }
        }
        Log.Info($"BF3 {key} loaded {loadedGround}/{groundGroups} terrain groups");
        if (hasWater && Resolve("water/"+key) is { IsError:false } water)
        {
            var obj = new GameObject(false,"Water");
            obj.Components.Create<ModelRenderer>().Model = water;
            var trigger = obj.Components.Create<ModelCollider>();
            trigger.Static = true;
            trigger.IsTrigger = true;
            trigger.Model = water;
            obj.Components.Create<WaterVolume>();
            obj.Enabled = true;
        }
        int placed = 0;
        foreach (var part in objects)
        {
            var model = Resolve("world/" + part.ModelName);
            if (model == null || model.IsError) continue;
            var obj = new GameObject(false, part.ModelName) { Parent=roots[part.Layer], WorldTransform = part.Pose, IsStatic = part.Layer==0 };
            if (!part.ModelName.Contains("invisiblecollision"))
                obj.Components.Create<ModelRenderer>().Model = model;
            var collider = obj.Components.Create<ModelCollider>();
            collider.Static = true;
            collider.Model = model;
            obj.Enabled = true;
            placed++;
        }
        if (objectives != null)
            foreach (var (goal,layer) in objectives)
            {
                var flag = new GameObject(true,"Capture point") { Parent=roots[layer], WorldTransform=goal };
                flag.Tags.Add("bf3_objective");
            }
        foreach (var (spawn,team,layer) in spawns)
        {
            var point = new GameObject(true, "Player spawn") { Parent=roots[layer] };
            if (tdm) point.Tags.Add("bf3_tdm");
            if (team>0) point.Tags.Add($"bf3_team_{team}");
            point.WorldPosition = spawn.Position + Vector3.Up * 12;
            point.WorldRotation = spawn.Rotation;
            point.Components.Create<SpawnPoint>();
        }
        for (int i=roots.Count-1;i>0;i--) roots[i].Enabled=layers[i-1].AutoLoad;
        Log.Info($"BF3 {key} placed {placed}/{objects.Count} models and {spawns.Count} spawn points.");
    }
}
