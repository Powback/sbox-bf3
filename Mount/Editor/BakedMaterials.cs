using System;
using Editor;
using Sandbox;

namespace Bf3;

// The native atlas rebuilds runtime meshes from Model.GetVertices(), which
// currently returns positions without the mounted model's material UVs.
// Leave the bake's probe textures in place and draw the original mesh.
internal static class BakedMaterials
{
    static Scene lastScene;
    static object lastTextures;

    [EditorEvent.Frame]
    public static void Check()
    {
        var session = SceneEditorSession.Active;
        var scene = session?.Scene;
        var bake = scene?.Lightmap;
        if (scene == null || session.IsMounted || Game.IsPlaying || bake?.Textures == null || bake.BakeProgress != null)
        {
            lastScene = null;
            lastTextures = null;
            return;
        }
        if (scene == lastScene && ReferenceEquals(lastTextures,bake.Textures)) return;
        lastScene = scene;
        lastTextures = bake.Textures;
        int changed = 0;
        using var scope = SceneEditorSession.Scope();
        foreach (var renderer in scene.GetAllComponents<ModelRenderer>())
        {
            if (renderer.LightmapOffset == null ||
                renderer.Model?.ResourcePath?.StartsWith("mount://bf3/",StringComparison.OrdinalIgnoreCase) != true) continue;
            renderer.LightmapOffset = null;
            changed++;
        }
        // Scenes saved by older imports can still have indexed lights or
        // lights folded entirely into irradiance when the index limit was hit.
        int restored = 0;
        foreach (var lamp in scene.GetAllComponents<Light>())
        {
            if (!lamp.GameObject.Tags.Has("bf3_light")) continue;
            if (!lamp.GameObject.IsStatic && lamp.BakeLightIndex < 0 && !lamp.BakedIntoIrradiance) continue;
            lamp.GameObject.IsStatic = false;
            lamp.BakeLightIndex = -1;
            lamp.BakeLightIndexScale = 1;
            lamp.BakedIntoIrradiance = false;
            if (lamp.Enabled)
            {
                lamp.Enabled = false;
                lamp.Enabled = true;
            }
            restored++;
        }
        if (changed==0 && restored==0) return;
        session.HasUnsavedChanges=true;
        Log.Info($"BF3 restored original UVs on {changed} models and real-time lighting on {restored} fixtures.");
    }
}
