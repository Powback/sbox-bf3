using Editor;
using Sandbox;
using System;
using System.Linq;

namespace Bf3;

// Mounted assets keep their URI across reloads, but existing renderers hold
// the previous instance. Rebind once per mount without changing scene transforms.
public static class RefreshModels
{
    static Bf3Mount previous;
    static Scene previousScene;

    [EditorEvent.Frame]
    public static void Check()
    {
        if (Sandbox.Mounting.Directory.Get("bf3") is not Bf3Mount source || !source.IsIndexed) return;
        var scene = SceneEditorSession.Active?.Scene;
        if (scene == null || (source == previous && scene == previousScene) || Game.IsPlaying) return;
        previous = source;
        previousScene = scene;
        int changed = 0;
        if (SceneEditorSession.Active.IsMounted && scene.Source?.ResourcePath is string scenePath &&
            scenePath.StartsWith("mount://bf3/maps/") && !scene.GetAllComponents<ModelRenderer>().Any(r =>
                r.GameObject.Name.StartsWith("Ground ") || r.Model?.ResourcePath?.StartsWith("mount://bf3/terrain/") == true))
            RestoreGround(source,scene,System.IO.Path.GetFileNameWithoutExtension(scenePath));
        using var scope = SceneEditorSession.Scope();
        foreach (var renderer in scene.GetAllComponents<ModelRenderer>())
        {
            var path = renderer.Model?.ResourcePath;
            if (path?.StartsWith("mount://bf3/models/", StringComparison.OrdinalIgnoreCase) != true) continue;
            var replacement = Model.Load(path);
            if (replacement == null || replacement.IsError || replacement == renderer.Model) continue;
            renderer.Model = replacement;
            changed++;
        }
        Log.Info($"BF3 refreshed {changed} mounted models in the active scene.");
    }

    // Opening an existing mounted tab can reactivate an old scene even after
    // the mount has been refreshed. Repair only missing ground in mounted tabs.
    static async void RestoreGround(Bf3Mount source, Scene scene, string key)
    {
        try
        {
            var paths = source.Resources.Select(r => r.Path).Where(p => p.StartsWith($"mount://bf3/terrain/{key}/")).ToArray();
            if (paths.Length == 0) return;
            var models = new System.Collections.Generic.List<Model>();
            foreach (var path in paths)
            {
                var model = await Model.LoadAsync(path);
                if (model != null && !model.IsError && model.Bounds.Size.Length > 0) models.Add(model);
            }
            if (SceneEditorSession.Active?.Scene != scene || !SceneEditorSession.Active.IsMounted ||
                Game.IsPlaying || scene.GetAllComponents<ModelRenderer>().Any(r => r.GameObject.Name.StartsWith("Ground "))) return;
            using var scope = SceneEditorSession.Scope();
            int index = 0;
            foreach (var model in models)
            {
                var obj = new GameObject(false, $"Ground {index++}") { IsStatic = true };
                obj.Components.Create<ModelRenderer>().Model = model;
                var collider = obj.Components.Create<ModelCollider>();
                collider.Static = true;
                collider.Model = model;
                obj.Enabled = true;
            }
            Log.Info($"BF3 {key} restored {index} ground groups in the mounted tab.");
        }
        catch (Exception ex) { Log.Warning($"BF3 {key} terrain refresh: {ex}"); }
    }
}
