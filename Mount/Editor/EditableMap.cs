using Editor;
using Sandbox;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Bf3;

internal static class EditableMap
{
    const float Units = 39.37008f;
    record Surface(Vector3 Origin, float Size, float Height, int Resolution, ushort[] Samples, uint[] Paint, string[] Paths);

    // Resample BF3's adaptive tiles onto one square s&box heightfield.
    // Frostbite X maps to Sandbox Y and Frostbite Z maps to Sandbox X.
    static Surface Sample(Bf3Mount mount,string key,(float X,float Z,float Step,float[] Heights,byte[] Layers,byte[] Weights)[] tiles)
    {
        float minX = tiles.Min(t => t.X), minZ = tiles.Min(t => t.Z);
        float size = tiles.Max(t => Math.Max(t.X-minX,t.Z-minZ) + MathF.Sqrt(t.Layers.Length)*t.Step);
        float low = tiles.Min(t => t.Heights.Min()) - 32;
        float range = tiles.Max(t => t.Heights.Max()) + 32 - low;
        int resolution = 512;
        while (resolution < 8192 && size / resolution > tiles.Min(t => t.Step)) resolution *= 2;
        float pitch = size / resolution;
        var samples = new ushort[resolution*resolution];
        var paint = new uint[samples.Length];
        // s&box stores the strongest two paint materials per texel.
        int channels = tiles[0].Weights.Length / tiles[0].Layers.Length;
        var sources = Enumerable.Range(0,channels).Select(i => mount.LayerPath(key,i)).ToArray();
        var paths = sources.Distinct().ToArray();
        var materials = sources.Select(p => Array.IndexOf(paths,p)).ToArray();
        var totals = new int[paths.Length];
        foreach (var t in tiles)
        {
            int n = (int)Math.Sqrt(t.Layers.Length);
            int x0 = (int)MathF.Round((t.X-minX)/pitch), z0 = (int)MathF.Round((t.Z-minZ)/pitch);
            int width = (int)MathF.Round(n*t.Step/pitch);
            var masks = new uint[t.Layers.Length];
            for (int j=0;j<masks.Length;j++)
            {
                // Several BF3 layers can use the same base map. Merge their coverage
                // before choosing the two native paint slots.
                Array.Clear(totals);
                for (int k=0;k<channels;k++)
                    totals[materials[k]] += t.Weights[j*channels+k];
                int first=0, second=0;
                byte a=0,b=0;
                for (int k=0;k<totals.Length;k++)
                {
                    int weight=totals[k];
                    if (weight>first) { second=first; b=a; first=weight; a=(byte)k; }
                    else if (weight>second) { second=weight; b=(byte)k; }
                }
                masks[j]=new CompactTerrainMaterial(a,b,(byte)(255*second/Math.Max(1,first+second)),false).Packed;
            }
            for (int x=0;x<width;x++)
            for (int z=0;z<width;z++)
            {
                float u=x*pitch/t.Step, v=z*pitch/t.Step;
                int col=(int)u, row=(int)v, at=row*(n+1)+col;
                u-=col; v-=row;
                var h=t.Heights;
                float height = u+v<=1 ? h[at]*(1-u-v)+h[at+1]*u+h[at+n+1]*v :
                    h[at+n+2]*(u+v-1)+h[at+1]*(1-v)+h[at+n+1]*(1-u);
                int i=(x0+x)*resolution+z0+z;
                samples[i]=(ushort)Math.Clamp(MathF.Round((height-low)*65535/range),0,65535);
                paint[i]=masks[row*n+col];
            }
        }
        return new(new Vector3(minZ,minX,low)*Units,size*Units,range*Units,resolution,samples,paint,paths);
    }

    // Keep native GPU uploads and collision builds bounded without dropping samples.
    const int SectionSize = 1024;
    static IEnumerable<Surface> Sections(Surface data,Vector3 focus)
    {
        const int side = SectionSize;
        int n = data.Resolution;
        if (n <= side) { yield return data; yield break; }
        float pitch = data.Size/n;
        var offsets = from r in Enumerable.Range(0,n/side)
                      from c in Enumerable.Range(0,n/side)
                      let center = data.Origin + new Vector3(c+0.5f,r+0.5f,0)*(side*pitch)
                      orderby (focus-center).LengthSquared
                      select (r*side,c*side);
        foreach (var (row,col) in offsets)
        {
            var height = new ushort[side*side];
            var paint = new uint[side*side];
            for (int y=0;y<side;y++)
            {
                Array.Copy(data.Samples,(row+y)*n+col,height,y*side,side);
                Array.Copy(data.Paint,(row+y)*n+col,paint,y*side,side);
            }
            yield return new Surface(data.Origin+new Vector3(col,row,0)*pitch,
                side*pitch,data.Height,side,height,paint,data.Paths);
        }
    }

    static GameObject AddTerrain(Surface data,TerrainMaterial[] palette)
    {
        var storage = new TerrainStorage
        {
            EmbeddedResource = new Sandbox.Resources.EmbeddedResource { ResourceCompiler = "embed" },
            TerrainSize = data.Size, TerrainHeight = data.Height
        };
        storage.SetResolution(data.Resolution);
        storage.HeightMap = data.Samples;
        storage.ControlMap = data.Paint;
        storage.Materials = new(palette);
        storage.MapsChanged();
        var obj = new GameObject(false,"Terrain") { WorldPosition=data.Origin, IsStatic=true };
        var terrain = obj.Components.Create<Terrain>();
        terrain.ClipMapLodExtentTexels = 64;
        terrain.ClipMapLodLevels = (int)Math.Log2(data.Resolution)-5;
        terrain.Storage = storage;
        terrain.EnableCollision = true;
        obj.Enabled = true;
        terrain.UpdateMaterialsBuffer();
        return obj;
    }

    // The world origin can be below the street or outside the playable area.
    static async Task FrameMap(SceneEditorSession session,Bf3Mount mount,string key)
    {
        // Current changes in SceneViewWidget's frame callback, after MakeActive.
        // Yielding once can still target the previously active tab.
        for (int attempt=0; attempt<120; attempt++)
        {
            if (SceneEditorSession.Active != session || Game.IsPlaying) return;
            var widget = SceneViewWidget.Current;
            if (widget?.Session == session)
            {
                var view = widget.LastSelectedViewportWidget;
                if (view != null || widget.TryGetViewport(0,out view))
                {
                    var pose = OpeningView(session.Scene,mount,key);
                    if (pose.HasValue)
                    {
                        view.State.CameraRotation = pose.Value.Rotation;
                        view.State.CameraPosition = pose.Value.Position;
                        Log.Info($"BF3 {key} opening view {pose.Value.Position}");
                    }
                    return;
                }
            }
            await Task.Delay(16);
        }
    }

    static Transform? OpeningView(Scene scene,Bf3Mount mount,string key)
    {
        if (mount.TryDeploymentView(key,out var camera))
        {
            // Frostbite cameras look down their negative Z axis.
            return new Transform(camera.Position,Rotation.LookAt(-camera.Rotation.Forward,camera.Rotation.Up));
        }
        var points = scene.GetAllComponents<SpawnPoint>().Select(p => p.WorldPosition).ToArray();
        if (points.Length == 0) return null;
        var center = points.Aggregate(Vector3.Zero,(sum,p) => sum+p) / points.Length;
        var target = points.OrderBy(p => (p-center).LengthSquared).First();
        var rotation = Rotation.From(50,35,0);
        return new Transform(target - rotation.Forward * (95*Units),rotation);
    }

    static bool loading;
    static string pending;
    public static async Task Open(string path)
    {
        if (Game.IsPlaying) return;
        pending = path;
        if (loading) return;
        loading = true;
        try
        {
            using var progress = Editor.Application.Editor.ProgressSection();
            progress.Title = "Indexing Battlefield 3 archives";
            progress.TotalCount = 4;
            var cancel = progress.GetCancel();
            // The fixture can populate the browser before the live terrain catalog is ready.
            await ArchiveReader.Ready();
            // EditorUtility.Refresh can complete before the replacement catalog is registered.
            for (int i=0; i<600; i++)
            {
                if (cancel.IsCancellationRequested || Game.IsPlaying) return;
                if (Sandbox.Mounting.Directory.Get("bf3") is Bf3Mount current && !current.WaitingForArchives) break;
                await Task.Delay(25);
            }
            if (cancel.IsCancellationRequested || Game.IsPlaying) return;
            path = pending;
            var mount = Sandbox.Mounting.Directory.Get("bf3") as Bf3Mount;
            var key = System.IO.Path.GetFileNameWithoutExtension(path);
            if (mount == null || mount.WaitingForArchives) throw new InvalidOperationException($"Cannot read {path}");
            progress.Title = $"Loading {key} models";
            progress.Current = 1;
            var populate = await mount.PrepareEditable(key);
            if (cancel.IsCancellationRequested) return;
            progress.Title = $"Loading {key} terrain";
            progress.Current = 2;
            var data = await Task.Run(() =>
            {
                var tiles = mount.TerrainTiles(key);
                return tiles?.Length > 0 ? Sample(mount,key,tiles) : null;
            });
            progress.Title = $"Importing {key} terrain materials";
            var palette = data == null ? null : await TerrainPalette.Load(mount,data.Paths);
            progress.Title = $"Loading {key} roads and vegetation";
            progress.Current = 3;
            var decorations = new List<Model>();
            if (data != null)
                foreach (var group in mount.DecorationGroups(key))
                {
                    if (cancel.IsCancellationRequested) return;
                    var model = await Model.LoadAsync($"mount://bf3/decorations/{key}/{group}.vmdl");
                    if (model != null && !model.IsError) decorations.Add(model);
                }
            if (Game.IsPlaying || cancel.IsCancellationRequested) return;
            progress.Title = $"Creating {key} scene";
            progress.Current = 4;
            var session = SceneEditorSession.CreateDefault();
            session.MakeActive();
            // Use the native scene lightmap for the full imported level.
            session.Scene.LightingMode = SceneLightingMode.Lightmap;
            var lighting = session.Scene.Lightmap;
            lighting.Size = BakedLightmap.LightmapSize.Size4096;
            lighting.Quality = BakedLightmap.BakeQuality.Medium;
            lighting.Bounces = 2;
            lighting.Denoise = true;
            using (SceneEditorSession.Scope())
            {
                foreach (var obj in session.Scene.Children.ToArray()) obj.DestroyImmediate();
                populate();
                foreach (var model in decorations)
                {
                    var obj = new GameObject(true,"Roads and vegetation") { IsStatic=true };
                    obj.Components.Create<ModelRenderer>().Model = model;
                }
                session.Selection.Clear();
                session.HasUnsavedChanges = true;
            }
            await FrameMap(session,mount,key);
            if (data != null)
            {
                var focus = OpeningView(session.Scene,mount,key)?.Position ?? Vector3.Zero;
                int count = Math.Max(1,data.Resolution/SectionSize);
                count *= count;
                progress.TotalCount = count+4;
                var terrain = new List<Terrain>();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                foreach (var section in Sections(data,focus))
                {
                    if (SceneEditorSession.Active != session || Game.IsPlaying || cancel.IsCancellationRequested)
                    {
                        Log.Warning($"BF3 stopped {key} terrain after {terrain.Count}/{count} sections.");
                        break;
                    }
                    progress.Current = 4+terrain.Count;
                    progress.Title = $"Creating {key} terrain {terrain.Count+1}/{count}";
                    using (SceneEditorSession.Scope())
                    {
                        var obj = AddTerrain(section,palette);
                        terrain.Add(obj.Components.Get<Terrain>());
                        if (count>1) obj.Name = $"Terrain {terrain.Count}";
                        if (terrain.Count==1) session.Selection.Add(obj);
                        session.HasUnsavedChanges = true;
                    }
                    // Allow a real editor frame between native collision builds.
                    await Task.Delay(16);
                    if (terrain[^1].IsValid()) terrain[^1].UpdateMaterialsBuffer();
                }
                // Compiled textures can become resident after the first upload.
                await Task.Delay(250);
                foreach (var t in terrain)
                    if (t.IsValid()) t.UpdateMaterialsBuffer();
                Log.Info($"BF3 {key} created {terrain.Count}/{count} terrain sections in {timer.Elapsed.TotalSeconds:F1}s");
            }
            Log.Info($"BF3 {key} editable scene: {session.Scene.Children.Count} objects, {data?.Resolution ?? 0} terrain resolution, mounted={session.IsMounted}");
        }
        finally { loading=false; }
    }
}
