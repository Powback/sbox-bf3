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

    public static void Build(IEngineMounter reader, string terrain,
        (float X, float Z, float Step, float[] Heights, byte[] Layers, byte[] Weights)[] tiles,
        Action<int,string,float[],int[]> emit)
    {
        if (!reader.TryGetResource(terrain + ".visual", out var visual) ||
            !new VisualTerrainReader().ReadVisualTerrain(visual.FirstVariant,reader,out var info)) return;
        var plants = new List<Plant>();
        foreach (var rule in info.Scattering)
        {
            var name = rule.MeshName.ToLowerInvariant();
            if (!(rule.Density > 0) || !float.IsFinite(rule.Density) || !reader.TryGetResource(name, out var mesh)) continue;
            try
            {
                var plant = Read(name,rule,mesh.FirstVariant);
                if (plant != null) plants.Add(plant);
            }
            catch (Exception ex) { Console.Error.WriteLine($"BF3 scatter {name}: {ex.Message}"); }
        }
        // Keep billboard stands separate so high-density ground cover cannot
        // consume the entire static geometry budget on a mixed layer.
        var groups = plants.GroupBy(p => (p.Rule.Layer, p.Rule.BillboardingEnable))
            .OrderByDescending(g => g.Key.BillboardingEnable).ToArray();
        // Limit total geometry on levels with many high-resolution tiles.
        int Budget(float step) => step <= 1 ? 26000 : step <= 2 ? 8500 : 3500;
        float fractionAvailable = Math.Min(1f, 2_000_000f / tiles.Sum(t => Budget(t.Step)));
        for (int tile = 0; tile < tiles.Length; tile++)
        {
            var (x,z,step,h,layers,weights) = tiles[tile];
            int n = (int)Math.Sqrt(layers.Length);
            var random = new Random(7531 + tile);
            var cumulative = new int[layers.Length];
            int remaining = (int)(Budget(step) * fractionAvailable);
            if (groups.Any(g => g.Key.BillboardingEnable)) remaining = Math.Max(remaining, 2560);
            foreach (var group in groups)
            {
                var (layer,billboard) = group.Key;
                int stride = weights.Length / layers.Length;
                if ((uint)layer >= stride || remaining == 0) continue;
                int cap = billboard ? 640 : step <= 1 ? 800 : step <= 2 ? 240 : 48;
                // Compress density differences when capping. Preserve sparse
                // shrubs among flowers without exceeding their authored count.
                float share = group.Sum(p => MathF.Sqrt(p.Rule.Density));
                int budget = billboard ? Math.Min(remaining, 2560) : remaining;
                foreach (var plant in group)
                {
                    var rule = plant.Rule;
                    // Each rule remaps the painted mask before testing density.
                    // Equal endpoints indicate a unit range, including 0..0.
                    float delta = rule.MaxMask - rule.MinMask;
                    if (delta == 0) delta = 1;
                    int total = 0;
                    for (int i = 0; i < layers.Length; i++)
                    {
                        float value = (weights[i*stride+layer] - 255 * rule.MinMask) / delta;
                        cumulative[i] = total += (int)Math.Clamp(value, 0, 255);
                    }
                    if (total == 0) continue;
                    float area = total / 255f * step * step;
                    int planes = billboard && plant.Indices.Length == 6 ? 2 : 1;
                    int triangles = planes * plant.Indices.Length / 3;
                    if (triangles == 0 || remaining < triangles) continue;
                    float fraction = MathF.Sqrt(rule.Density) / share;
                    float demand = Math.Min(area * rule.Density, fraction * Math.Min(cap, budget / triangles));
                    int amount = Math.Min(remaining / triangles, (int)(demand + random.NextSingle()));
                    if (amount == 0) continue;
                    remaining -= amount * triangles;
                    float baseY = 0;
                    if (rule.GroundClampBoundingBoxEnable)
                    {
                        baseY = plant.Vertices[1];
                        for (int i = 6; i < plant.Vertices.Length; i += 5)
                            baseY = Math.Min(baseY, plant.Vertices[i]);
                    }
                    var v = new List<float>(plant.Vertices.Length * amount * planes);
                    var indices = new List<int>(plant.Indices.Length * amount * planes);
                    for (int j = 0; j < amount; j++)
                    {
                        // Search between integer weights to skip zero-width intervals.
                        int target = random.Next(total), lo = 0, hi = cumulative.Length - 1;
                        while (lo < hi)
                        {
                            int mid = (lo + hi) / 2;
                            if (cumulative[mid] <= target) lo = mid + 1;
                            else hi = mid;
                        }
                        int col = lo % n, row = lo / n;
                        int a = row * (n+1) + col;
                        float u = random.NextSingle(), w = random.NextSingle();
                        float y = u+w <= 1 ? h[a]*(1-u-w) + h[a+1]*u + h[a+n+1]*w :
                            h[a+n+2]*(u+w-1) + h[a+1]*(1-w) + h[a+n+1]*(1-u);
                        float size = random.NextSingle();
                        float scale = rule.MinScaleX + size * (rule.MaxScaleX-rule.MinScaleX);
                        float height = rule.MinScaleY + size * (rule.MaxScaleY-rule.MinScaleY);
                        if (!(height > 0)) height = scale;
                        float mask = (cumulative[lo] - (lo == 0 ? 0 : cumulative[lo-1])) / 255f;
                        scale *= mask + (1 - mask) * rule.MinMaskScaleFactorX;
                        height *= mask + (1 - mask) * rule.MinMaskScaleFactorY;
                        var (sin,cos) = MathF.SinCos(random.NextSingle() * MathF.Tau);
                        // The game turns billboard trees towards the camera. Use crossed
                        // planes for static geometry so a grove never vanishes edge-on.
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
                                v.Add(y + height*(src[i+1]-baseY));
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
