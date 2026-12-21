using System;
using System.Threading;
using System.Threading.Tasks;
using Editor;
using Sandbox;

namespace Bf3;

public static class Bf3Placement
{
    const string Prefix = "mount://bf3/models/";
    internal static bool IsProp(string path) => path.StartsWith("mount://bf3/prefabs/",StringComparison.OrdinalIgnoreCase) &&
        path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase);
    internal const string Suffix = ".bf3drop";
    static AssetList current;
    static Func<object,bool> originalDrag;
    static Action<object> originalActivate;

    // MountLocation constructs FileInfo from the mount URI. FullName can turn
    // that URI into a Windows path, so prefer the original string.
    static string MountPath(object item)
    {
        if (item is not AssetEntry entry) return null;
        var path = entry.FileInfo.ToString().Replace('\\','/');
        var start = path.IndexOf("mount:/", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        path = "mount://" + path[(start+7)..].TrimStart('/');
        return path;
    }

    internal static string ModelPath(object item)
    {
        var path = MountPath(item);
        if (path == null) return null;
        return IsProp(path) || path.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith(".vmdl",StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    [EditorEvent.Frame]
    public static void Update()
    {
        AssetList hovered = null;
        for (var w = Editor.Application.HoveredWidget; w.IsValid(); w = w.Parent)
            if (w is AssetList list) { hovered = list; break; }
        if (current == hovered) return;
        if (current.IsValid())
        {
            if (current.ItemDrag == DragModel) current.ItemDrag = originalDrag;
            if (current.ItemActivated == Activate) current.ItemActivated = originalActivate;
        }
        current = hovered;
        originalDrag = current?.ItemDrag;
        originalActivate = current?.ItemActivated;
        if (current == null) return;
        current.ItemDrag = DragModel;
        current.ItemActivated = Activate;
    }

    static bool DragModel(object item)
    {
        var path = ModelPath(item);
        if (path == null) return originalDrag?.Invoke(item) ?? false;
        // Route only this drag through our drop handler. Never override vmdl globally.
        var drag = new Drag(current);
        drag.Data.Text = path + Suffix;
        drag.Execute();
        return true;
    }

    static async void Activate(object item)
    {
        var uri = MountPath(item);
        if (uri?.StartsWith("mount://bf3/maps/",StringComparison.OrdinalIgnoreCase) == true &&
            uri.EndsWith(".scene",StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Log.Info($"BF3 opening {uri}");
                await EditableMap.Open(uri);
            }
            catch (Exception ex) { Log.Warning($"BF3 scene {uri}: {ex.Message}"); }
            return;
        }
        var path = ModelPath(item);
        if (path == null) { originalActivate?.Invoke(item); return; }
        var view = SceneViewWidget.Current?.LastSelectedViewportWidget;
        if (view == null || SceneEditorSession.Active?.Scene == null)
        {
            Log.Warning("BF3 placement requires an open scene and a scene viewport.");
            return;
        }
        var model = Load(path);
        if (model == null) return;
        var camera = view.State;
        var distance = MathF.Max(120, model.Bounds.Size.Length * 1.5f);
        var center = camera.CameraPosition + camera.CameraRotation.Forward * distance;
        Place(model, path, new Transform(center - model.Bounds.Center));
    }

    internal static Model Load(string path)
    {
        if (IsProp(path))
        {
            var mount = Sandbox.Mounting.Directory.Get("bf3") as Bf3Mount;
            path = mount?.PrefabModel(path);
            if (path == null) return null;
        }
        var model = Model.Load(path);
        if (model != null && !model.IsError) return model;
        Log.Warning($"BF3 could not load {path}");
        return null;
    }

    internal static GameObject Place(Model model, string path, Transform transform)
    {
        using var scene = SceneEditorSession.Scope();
        using var undo = SceneEditorSession.Active.UndoScope("Place BF3 model").WithGameObjectCreations().Push();
        GameObject obj;
        if (IsProp(path))
        {
            var prefab = PrefabFile.Load(path);
            if (prefab == null) { Log.Warning($"BF3 missing prefab {path}"); return null; }
            obj = GameObject.Clone(prefab, transform, null, true, System.IO.Path.GetFileNameWithoutExtension(path));
        }
        else
        {
            obj = new GameObject(false, System.IO.Path.GetFileNameWithoutExtension(path));
            obj.WorldTransform = transform;
            obj.Components.Create<ModelRenderer>().Model = model;
            obj.Enabled = true;
        }
        EditorScene.Selection.Clear();
        EditorScene.Selection.Add(obj);
        Log.Info($"BF3 placed {path}");
        return obj;
    }
}

[DropObject("bf3model", Bf3Placement.Suffix)]
public sealed class Bf3ModelDrop : BaseDropObject
{
    string path;
    Model model;

    protected override Task Initialize(string data, CancellationToken token)
    {
        if (token.IsCancellationRequested || !data.EndsWith(Bf3Placement.Suffix)) return Task.CompletedTask;
        path = data[..^Bf3Placement.Suffix.Length];
        if (!Bf3Placement.IsProp(path) && !(path.StartsWith("mount://bf3/models/") && path.EndsWith(".vmdl")))
            return Task.CompletedTask;
        model = Bf3Placement.Load(path);
        if (model != null)
        {
            Bounds = model.Bounds;
            PivotPosition = Bounds.ClosestPoint(Vector3.Down * 10000);
        }
        return Task.CompletedTask;
    }

    public override void OnUpdate()
    {
        if (model == null) return;
        using var scope = Gizmo.Scope("BF3 placement", traceTransform);
        Gizmo.Draw.Color = Color.White;
        Gizmo.Draw.Model(model);
    }

    public override Task OnDrop()
    {
        if (model != null) GameObject = Bf3Placement.Place(model, path, traceTransform);
        return Task.CompletedTask;
    }
}
