using RimeLib.Content.Mounting;
using RimeLib.Frostbite;
using RimeLib.IO;
using RimeLib.Mesh.Frostbite2_0.Frostbite;
using RimeLib.Terrain.Frostbite2_0;
using RimeLib.Terrain.Resources;

namespace Bf3;

// Terrain scatter meshes store vertices in the mesh resource's embedded RSX block.
static class Scattering
{
    record Plant(string Name, VisualTerrainScattering Rule, float[] Vertices, int[] Indices);

    static Plant Read(string name, VisualTerrainScattering rule, IResourceVariant resource)
    {
        if (!resource.TryGetMeta(out var meta)) return null;
        var cookie = ResourceCookie.Read<MeshLayoutCookie>(meta);
        using var raw = resource.GetReader();
        if (cookie.PayloadSize != raw.Length || raw.Length > 1024 * 1024) return null;
        var bytes = raw.ReadBytes((int)raw.Length);
        using var input = new RimeReader(new MemoryStream(bytes));
        var set = new MeshSetLayout(input);
        if (((uint)set.Flags & 1) != 0 || set.LodCount == 0) return null;
        var lod = set.Lods[0].Object;
        var subset = lod.Subsets.Get.Single();
        var elements = subset.GeometryDeclarationDesc.Elements;
        var pos = elements.First(e => e.Usage == fb.VertexElementUsage.VertexElementUsage_Pos);
        var uv = elements.First(e => e.Usage == fb.VertexElementUsage.VertexElementUsage_TexCoord0);
        if (pos.Format != fb.VertexElementFormat.VertexElementFormat_Half3 ||
            uv.Format != fb.VertexElementFormat.VertexElementFormat_Half2 ||
            subset.PrimitiveType != PrimitiveType.PrimitiveType_TriangleList ||
            subset.VertexCount > 2048 || subset.PrimitiveCount > 2048 ||
            lod.AuxVertexIndexDataOffset + (long)lod.VertexDataSize + lod.IndexDataSize > cookie.RsxBlockSize) return null;
        int start = checked((int)(cookie.CellBlockSize + lod.AuxVertexIndexDataOffset));
        float HalfAt(int at) => (float)BitConverter.ToHalf(bytes, at);
        var vertices = new float[subset.VertexCount * 5];
        for (int i = 0; i < subset.VertexCount; i++)
        {
            int at = start + (int)subset.VertexOffset + subset.VertexStride * i;
            for (int j = 0; j < 3; j++) vertices[5*i+j] = HalfAt(at + pos.Offset + 2*j);
            vertices[5*i+3] = HalfAt(at + uv.Offset);
            vertices[5*i+4] = HalfAt(at + uv.Offset + 2);
        }
        var indices = new int[subset.PrimitiveCount * 3];
        int first = start + (int)lod.VertexDataSize + 2 * (int)subset.StartIndex;
        for (int i = 0; i < indices.Length; i++) indices[i] = BitConverter.ToUInt16(bytes, first + 2*i);
        if (indices.Any(i => i >= subset.VertexCount) || vertices.Any(v => !float.IsFinite(v))) return null;
        return new(name, rule, vertices, indices);
    }

    public static void Build(IEngineMounter reader, string key,
        (float X, float Z, float Step, float[] Heights, byte[] Layers, byte[] Weights)[] tiles,
        Action<int,string,float[],int[]> emit)
    {
        if (!reader.TryGetResource($"levels/{key}/terrain/{key}.visual", out var visual) ||
            !new VisualTerrainReader().ReadVisualTerrain(visual.FirstVariant,reader,out var info)) return;
        var plants = new List<Plant>();
        foreach (var rule in info.Scattering)
        {
            var name = rule.MeshName.ToLowerInvariant();
            if (!name.Contains("/meshscatteringtypes/") || name.Contains("earth01rocks") ||
                !reader.TryGetResource(name, out var mesh) || !(rule.Density > 0)) continue;
            try
            {
                var plant = Read(name,rule,mesh.FirstVariant);
                if (plant != null) plants.Add(plant);
            }
            catch (Exception ex) { Console.Error.WriteLine($"BF3 scatter {name}: {ex.Message}"); }
        }
        // Fixed-density approximation for a static map. Cap the geometry per tile
        // instead of reproducing Frostbite's view-dependent streaming.
        for (int tile = 0; tile < tiles.Length; tile++)
        {
            var (x,z,step,h,layers,weights) = tiles[tile];
            int n = (int)Math.Sqrt(layers.Length);
            var random = new Random(7531 + tile);
            foreach (var group in plants.GroupBy(p => p.Rule.Layer))
            {
                float density = group.Sum(p => p.Rule.Density);
                if ((uint)group.Key >= 10) continue;
                // Include partially painted woodland at the edge of the forest.
                var cells = Enumerable.Range(0,layers.Length).Where(i => layers[i] == group.Key ||
                    (group.Key == 9 && weights[i*10+9] >= 64)).ToArray();
                if (cells.Length == 0) continue;
                int cap = group.Key == 9 ? 512 : step <= 1 ? 480 : step <= 2 ? 96 : 0;
                int count = (int)Math.Min(cap, cells.Length * step * step * density);
                foreach (var plant in group)
                {
                    var rule = plant.Rule;
                    int amount = (int)(count * rule.Density / density + random.NextSingle());
                    if (amount == 0) continue;
                    var v = new List<float>();
                    var indices = new List<int>();
                    for (int j = 0; j < amount; j++)
                    {
                        int cell = cells[random.Next(cells.Length)], col = cell % n, row = cell / n;
                        int a = row * (n+1) + col;
                        float u = random.NextSingle(), w = random.NextSingle();
                        float y = u+w <= 1 ? h[a]*(1-u-w) + h[a+1]*u + h[a+n+1]*w :
                            h[a+n+2]*(u+w-1) + h[a+1]*(1-w) + h[a+n+1]*(1-u);
                        float scale = rule.MinScaleX + random.NextSingle() * (rule.MaxScaleX-rule.MinScaleX);
                        var (sin,cos) = MathF.SinCos(random.NextSingle() * MathF.Tau);
                        // The game turns billboard trees towards the camera. Use crossed
                        // planes for static geometry so a grove never vanishes edge-on.
                        int planes = group.Key == 9 && plant.Indices.Length == 6 ? 2 : 1;
                        for (int plane = 0; plane < planes; plane++)
                        {
                            if (plane == 1) (sin,cos) = (cos,-sin);
                            int offset = v.Count / 5;
                            foreach (int i in plant.Indices) indices.Add(offset+i);
                            var src = plant.Vertices;
                            for (int i = 0; i < src.Length; i += 5)
                            {
                                v.Add(z + (row+w)*step + scale*(src[i]*sin + src[i+2]*cos));
                                v.Add(x + (col+u)*step + scale*(src[i]*cos - src[i+2]*sin));
                                v.Add(y + scale*src[i+1]);
                                v.Add(src[i+3]);
                                v.Add(src[i+4]);
                            }
                        }
                    }
                    emit(tile,plant.Name,v.ToArray(),indices.ToArray());
                }
            }
        }
    }
}
