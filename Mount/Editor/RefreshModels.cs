using Editor;
using Sandbox;
using System;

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
}
