#if BF3_CLIENT
using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;

namespace Bf3;

sealed class Landscape
{
    // Share a single streaming tree read across the scene's terrain models.
    public const int Groups = 32;
    readonly string key;
    public readonly Lazy<(float X, float Z, float Step, float[] Heights, byte[] Layers, byte[] Weights)[]> Tiles;
    public readonly Dictionary<int,List<(string Name,float[] Data,int[] Indices)>> Plants = new();

    public Landscape(string root, string key)
    {
        this.key = key;
        Tiles = new(() => ScannerContext.Terrain(root,key,(tile,name,data,indices) =>
        {
            if (!Plants.TryGetValue(tile,out var batch)) Plants[tile] = batch = new();
            batch.Add((name,data,indices));
        }));
    }

    // Diffuse candidates for Caspian Border's ten mask slots. Layers 1 and 2
    // share the grass/earth base where the shader only supplies a detail mask.
    static readonly string[] Diffuse = { "grass01_c","grass02_c","earth02_d","earth02_d",
        "grass01_c","earth03_d","burnt_d","asphalt01_d","gravel01_d","mountain01_c" };
    readonly Material[] materials = new Material[Diffuse.Length];

    string PathFor(int layer) => layer switch
        {
            4 => "levels/sp_valley/terrain/textures/t_grass_01_d",
            // Caspian asphalt stores a surface mask in blue. Use a neutral
            // tarmac diffuse until the original packed shader is supported.
            7 => "levels/coop_009/textures/tarmac_01_d",
            _ => $"levels/{key}/textures/{key}_{Diffuse[layer]}"
        };

    readonly (int Width,int Height,byte[] Pixels)[] sources = new (int,int,byte[])[Diffuse.Length];

    readonly Texture[] details = new Texture[Diffuse.Length];

    // Keep the coarse mask blend and tile a centred luminance detail map over it.
    // The tiling frequency stays constant across different terrain resolutions.
    void Detail(Bf3Mount host, Material material, int layer, float metres)
    {
        if (details[layer] == null)
        {
            var (w,h,data) = host.ReadSurface(PathFor(layer),512);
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
        for (int k = 0; k < Diffuse.Length; k++)
        for (int i = k; i < weights.Length; i += Diffuse.Length)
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
                if (sources[k].Pixels == null) sources[k] = host.ReadSurface(PathFor(k),64);
                if (sources[k].Pixels == null) return null;
            }
            int side = n*4;
            var pixels = SurfacePixels.Blend(x,z,step,n,weights,sources,active);
            var material = host.Standard($"bf3/terrain/{key}/blend/{tile}", Bf3Mount.Mipped(side,side,pixels));
            var totals = new int[Diffuse.Length];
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
        if (!name.StartsWith("road/")) return decorations[name] = host.Surface(name,"0");
        var texture = name switch
        {
            "road/asphalt" => Texture.Load($"mount://bf3/textures/levels/{key}/textures/mp007_road_01_d.vtex"),
            "road/dirt" => Texture.Load($"mount://bf3/textures/levels/{key}/textures/mp_007_dirtroad_01_d.vtex"),
            _ => Texture.Create(1,1,ImageFormat.RGBA8888).WithData(new byte[]{184,181,169,255}).Finish()
        };
        material = host.Standard($"bf3/{key}/{name}",texture ?? Texture.White);
        material.SetFeature("F_RENDER_BACKFACES",1);
        return decorations[name] = material;
    }

    public Material Surface(Bf3Mount host, int layer)
    {
        if (layer < 0 || layer >= materials.Length) layer = 0;
        if (materials[layer] != null) return materials[layer];
        string path = PathFor(layer);
        var texture = Texture.Load($"mount://bf3/textures/{path}.vtex");
        return materials[layer] = host.Standard($"bf3/terrain/{key}/{layer}",
            texture != null && texture.Width > 0 ? texture : Texture.White);
    }
}

sealed class GroundModel(Landscape ground, int group) : ResourceLoader<Bf3Mount>
{
    protected override object Load()
    {
        var tiles = ground.Tiles.Value;
        var builder = Model.Builder.WithName(Path);
        BBox bounds = default;
        int start = tiles.Length * group / Landscape.Groups, end = tiles.Length * (group + 1) / Landscape.Groups;
        var foliage = new Dictionary<string,(List<Vertex> Vertices,List<int> Indices,BBox Bounds)>();
        for (int tile = start; tile < end; tile++)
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
            var box = BBox.FromPoints(positions, 0);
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
            builder.AddCollisionMesh(positions.AsSpan(), collision.ToArray().AsSpan());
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
        }
        return builder.WithViewBounds(bounds).WithHullBounds(bounds).Create();
    }
}
#endif
