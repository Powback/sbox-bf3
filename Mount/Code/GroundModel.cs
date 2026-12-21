using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Bf3;

sealed class Landscape
{
    // Share a single streaming tree read across the scene's terrain models.
    public const int Groups = 32;
    public int GroupCount => Math.Min(Groups,Tiles.Value.Length);
    readonly string key;
    public readonly Lazy<(float X, float Z, float Step, float[] Heights, byte[] Layers, byte[] Weights)[]> Tiles;
    public readonly List<(float[] Data,int[] Indices)> Water = new();
    public readonly Dictionary<int,List<(string Name,float[] Data,int[] Indices)>> Plants = new();

    public Landscape(string root, string key, Dictionary<string,string> roads, Dictionary<int,string> palette)
    {
        this.key = key;
        roadColors = roads;
        Array.Fill(paths,string.Empty);
        if (palette?.Count > 0)
        {
            string baseColor = palette.TryGetValue(0,out var zero) ? zero : palette.OrderBy(p => p.Key).First().Value;
            Array.Fill(paths,baseColor);
            foreach (var pair in palette) paths[pair.Key] = pair.Value;
        }
#if BF3_CLIENT
        var read = ScannerContext.Terrain;
#else
        var read = Bf3Mount.EditorTerrain;
#endif
        Tiles = new(() => read(root,key,(tile,name,data,indices) =>
        {
            if (name=="water") { Water.Add((data,indices)); return; }
            if (!Plants.TryGetValue(tile,out var batch)) Plants[tile] = batch = new();
            batch.Add((name,data,indices));
        }));
    }

    readonly string[] paths = new string[256];
    readonly Dictionary<string,string> roadColors;
    readonly Material[] materials = new Material[256];
    public string PathFor(int layer) => paths[layer];

    readonly (int Width,int Height,byte[] Pixels)[] sources = new (int,int,byte[])[256];

    readonly Texture[] details = new Texture[256];

    // Keep the coarse mask blend and tile a centred luminance detail map over it.
    // The tiling frequency stays constant across different terrain resolutions.
    void Detail(Bf3Mount host, Material material, int layer, float metres)
    {
        if (details[layer] == null)
        {
            var (w,h,data) = host.ReadGround(PathFor(layer),512);
            if (data == null) return;
            long sum = 0;
            for (int i = 0; i < data.Length; i += 4)
            {
                data[i] = (byte)((data[i]+2*data[i+1]+data[i+2])/4);
                sum += data[i];
            }
            int mean = (int)(sum/(w*h));
            for (int i = 0; i < data.Length; i += 4)
                data[i] = data[i+1] = data[i+2] = (byte)Math.Clamp(128+2*(data[i]-mean),0,255);
            details[layer] = Bf3Mount.Mipped(w,h,data);
        }
        float repeat = metres/4;
        material.SetFeature("F_DETAIL_TEXTURE",1);
        material.Set("g_tDetail",details[layer]);
        material.Set("g_tDetailMask",Texture.White);
        material.Set("g_flDetailBlendFactor",0.55f);
        material.Set("g_vDetailTexCoordScale",new Vector2(repeat,repeat));
    }

    public Material Blend(Bf3Mount host, int tile)
    {
        var (x,z,step,_,layers,weights) = Tiles.Value[tile];
        int n = (int)Math.Sqrt(layers.Length);
        if (step > 2) return null;
        // Preserve the high-resolution tiled material wherever only one layer is present.
        var active = new List<int>();
        int channels = weights.Length / layers.Length;
        for (int k = 0; k < channels; k++)
        for (int i = k; i < weights.Length; i += channels)
        {
            if (weights[i] == 0) continue;
            active.Add(k);
            break;
        }
        if (active.Count < 2) return null;
        try
        {
            foreach (int k in active)
            {
                if (sources[k].Pixels == null) sources[k] = host.ReadGround(PathFor(k),64);
                if (sources[k].Pixels == null) return null;
            }
            int side = n*4;
            var pixels = SurfacePixels.Blend(x,z,step,n,weights,sources,active);
            var material = host.Standard($"bf3/terrain/{key}/blend/{tile}", Bf3Mount.Mipped(side,side,pixels));
            var totals = new int[256];
            foreach (var layer in layers) totals[layer]++;
            Detail(host,material,Array.IndexOf(totals,System.Linq.Enumerable.Max(totals)),n*step);
            return material;
        }
        catch (Exception ex)
        {
            host.Warn($"BF3 terrain blend {tile}: {ex.Message}");
            return null;
        }
    }

    readonly Dictionary<string,Material> decorations = new();

    public Material Decoration(Bf3Mount host,string name)
    {
        if (decorations.TryGetValue(name,out var material)) return material;
        if (!name.StartsWith("road/")) return decorations[name] = host.Surface(name,"0",foliage:true);
        var texture = roadColors.TryGetValue(name[5..],out var path)
            ? Texture.Load($"mount://bf3/textures/{path}.vtex")
            : Texture.Create(1,1,ImageFormat.RGBA8888).WithData(new byte[]{150,150,145,255}).Finish();
        material = host.Standard($"bf3/{key}/{name}",texture ?? Texture.White);
        material.SetFeature("F_RENDER_BACKFACES",1);
        return decorations[name] = material;
    }

    public Material Surface(Bf3Mount host, int layer)
    {
        if (layer < 0 || layer >= materials.Length) layer = 0;
        if (materials[layer] != null) return materials[layer];
        string path = PathFor(layer);
        var (width,height,pixels) = host.ReadGround(path,512);
        var texture = pixels == null ? null : Bf3Mount.Mipped(width,height,pixels);
        return materials[layer] = host.Standard($"bf3/terrain/{key}/{layer}",
            texture != null && texture.Width > 0 ? texture : Texture.White);
    }
}

sealed class GroundModel(Landscape ground, int group, bool decorationsOnly = false) : ResourceLoader<Bf3Mount>
{
    protected override object Load()
    {
        var tiles = ground.Tiles.Value;
        var builder = Model.Builder.WithName(Path);
        BBox bounds = default;
        int start = tiles.Length * group / ground.GroupCount, end = tiles.Length * (group + 1) / ground.GroupCount;
        var foliage = new Dictionary<string,(List<Vertex> Vertices,List<int> Indices,BBox Bounds)>();
        for (int tile = start; tile < end; tile++)
        {
            BBox box = default;
            if (!decorationsOnly)
            {
                var (x, z, step, height, layer, weights) = tiles[tile];
                int count = (int)Math.Sqrt(layer.Length), width = count + 1;
                var blended = ground.Blend(Host,tile);
                var positions = new Vector3[height.Length];
                var vertices = new Vertex[height.Length];
                for (int row = 0; row <= count; row++)
                    for (int col = 0; col <= count; col++)
                    {
                        int i = row * width + col;
                        float X = x + col * step, Z = z + row * step;
                        positions[i] = new Vector3(Z, X, height[i]) * 39.37008f;
                        int left = Math.Max(0, col - 1), right = Math.Min(count, col + 1);
                        int back = Math.Max(0, row - 1), front = Math.Min(count, row + 1);
                        float dx = (height[row * width + right] - height[row * width + left]) / ((right - left) * step);
                        float dz = (height[front * width + col] - height[back * width + col]) / ((front - back) * step);
                        vertices[i] = new Vertex(positions[i], new Vector3(-dz, -dx, 1).Normal,
                            new Vector3(1, 0, dz).Normal, blended == null ? new Vector4(Z / 6, X / 6, 0, 0) :
                            new Vector4((0.5f + row*(4f-1f/count))/(4*count),(0.5f + col*(4f-1f/count))/(4*count),0,0))
                        { Color = Color.White };
                    }
                var byLayer = new Dictionary<byte, List<int>>();
                for (int row = 0; row < count; row++)
                    for (int col = 0; col < count; col++)
                    {
                        byte paint = blended == null ? layer[row * count + col] : (byte)0;
                        if (!byLayer.TryGetValue(paint, out var faces)) byLayer[paint] = faces = new();
                        int a = row * width + col;
                        faces.Add(a); faces.Add(a + width); faces.Add(a + 1);
                        faces.Add(a + 1); faces.Add(a + width); faces.Add(a + width + 1);
                    }
                box = BBox.FromPoints(positions, 0);
                bounds = tile == start ? box : bounds.AddBBox(box);
                var collision = new List<int>(count * count * 6);
                foreach (var (paint, faces) in byLayer)
                {
                    collision.AddRange(faces);
                    var mesh = new Mesh(blended ?? ground.Surface(Host, paint)) { Bounds = box };
                    // Compact each layer to the vertices it uses.
                    var remap = new int[vertices.Length];
                    var used = new List<Vertex>();
                    for (int i = 0; i < faces.Count; i++)
                    {
                        int original = faces[i];
                        if (remap[original] == 0)
                        {
                            used.Add(vertices[original]);
                            remap[original] = used.Count;
                        }
                        faces[i] = remap[original] - 1;
                    }
                    mesh.CreateVertexBuffer<Vertex>(used.Count, used);
                    mesh.CreateIndexBuffer(faces.Count, faces);
                    mesh.SetVertexRange(0, used.Count);
                    mesh.SetIndexRange(0, faces.Count);
                    builder.AddMesh(mesh);
                }
                var triangles = collision.ToArray();
                builder.AddTraceMesh(positions.AsSpan(), triangles.AsSpan());
                builder.AddCollisionMesh(positions.AsSpan(), triangles.AsSpan());
            }
            if (!ground.Plants.TryGetValue(tile,out var batches)) continue;
            foreach (var (name,data,indices) in batches)
            {
                if (!name.StartsWith("road/") && !Host.HasSurface(name)) continue;
                if (!foliage.TryGetValue(name,out var batch)) batch = (new(),new(),box);
                int offset = batch.Vertices.Count;
                foreach (var index in indices) batch.Indices.Add(index + offset);
                for (int i = 0; i < data.Length; i += 5)
                {
                    var point = new Vector3(data[i],data[i+1],data[i+2]) * 39.37008f;
                    batch.Bounds = batch.Bounds.AddPoint(point);
                    batch.Vertices.Add(new Vertex(point,Vector3.Up,Vector3.Forward,
                        new Vector4(data[i+3],data[i+4],0,0)) { Color = Color.White });
                }
                foliage[name] = batch;
            }
        }
        if (decorationsOnly && foliage.Count == 0) return null;
        // Only the ground participates in collision. Share a draw per plant type across tiles.
        foreach (var (name,batch) in foliage)
        {
            bounds = bounds.AddBBox(batch.Bounds);
            var mesh = new Mesh(ground.Decoration(Host,name)) { Bounds = batch.Bounds };
            mesh.CreateVertexBuffer<Vertex>(batch.Vertices.Count,batch.Vertices);
            mesh.CreateIndexBuffer(batch.Indices.Count,batch.Indices);
            mesh.SetVertexRange(0,batch.Vertices.Count);
            mesh.SetIndexRange(0,batch.Indices.Count);
            builder.AddMesh(mesh);
            if (decorationsOnly) builder.AddTraceMesh(batch.Vertices.Select(v => v.Position).ToList(),batch.Indices);
        }
        return builder.WithViewBounds(bounds).WithHullBounds(bounds).Create();
    }
}
