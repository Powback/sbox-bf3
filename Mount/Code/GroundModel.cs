#if BF3_CLIENT
using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;

namespace Bf3;

sealed class Landscape(string root, string key)
{
    // Share a single streaming tree read across the scene's terrain models.
    public const int Groups = 32;
    public readonly Lazy<(float X, float Z, float Step, float[] Heights, byte[] Layers)[]> Tiles =
        new(() => ScannerContext.Terrain(root, key));

    // Diffuse candidates for Caspian Border's ten mask slots. Layers 1 and 2
    // share the grass/earth base where the shader only supplies a detail mask.
    static readonly string[] Diffuse = { "grass01_c","grass02_c","earth02_d","earth02_d",
        "grass01_c","earth03_d","burnt_d","asphalt01_d","gravel01_d","mountain01_c" };
    readonly Material[] materials = new Material[Diffuse.Length];

    public Material Surface(Bf3Mount host, int layer)
    {
        if (layer < 0 || layer >= materials.Length) layer = 0;
        if (materials[layer] != null) return materials[layer];
        string path = layer switch
        {
            4 => "levels/sp_valley/terrain/textures/t_grass_01_d",
            // Caspian asphalt stores a surface mask in blue. Use a neutral
            // tarmac diffuse until the original packed shader is supported.
            7 => "levels/coop_009/textures/tarmac_01_d",
            _ => $"levels/{key}/textures/{key}_{Diffuse[layer]}"
        };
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
        for (int tile = start; tile < end; tile++)
        {
            var (x, z, step, height, layer) = tiles[tile];
            int count = (int)Math.Sqrt(layer.Length), width = count + 1;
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
                        new Vector3(1, 0, dz).Normal, new Vector4(Z / 6, X / 6, 0, 0))
                    { Color = Color.White };
                }
            var byLayer = new Dictionary<byte, List<int>>();
            for (int row = 0; row < count; row++)
                for (int col = 0; col < count; col++)
                {
                    byte paint = layer[row * count + col];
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
                var mesh = new Mesh(ground.Surface(Host, paint)) { Bounds = box };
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
        }
        return builder.WithViewBounds(bounds).WithHullBounds(bounds).Create();
    }
}
#endif
