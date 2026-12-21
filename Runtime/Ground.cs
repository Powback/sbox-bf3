using RimeLib.Content.Frostbite2_0.Mounting;
using RimeLib.Frostbite;
using RimeLib.Terrain.Frostbite2_0;
using RimeLib.Terrain.Resources;

namespace Bf3;

public static class Ground
{
    // The mount calls this only for the selected scene. No terrain samples are written to disk.
    public static (float X, float Z, float Step, float[] Heights, byte[] Layers, byte[] Weights)[] Read(string root, string key, Action<int,string,float[],int[]> emit = null)
    {
        var reader = new EngineMounter();
        reader.Mount(root, false, EngineType.Frostbite2_0).GetAwaiter().GetResult();
        foreach (var bundle in reader.GetAvailableSuperbundles())
            if (bundle.StartsWith($"win32/levels/{key}/", StringComparison.OrdinalIgnoreCase)
                || bundle.StartsWith("win32/chunks", StringComparison.OrdinalIgnoreCase)
                || bundle.EndsWith("chunks", StringComparison.OrdinalIgnoreCase))
                reader.MountSuperbundle(bundle, true).GetAwaiter().GetResult();

        // Rime decodes the game's water collision triangles in world space.
        // Retain the actual shorelines and the Y of every vertex, including sloped rivers.
        bool hasWater = false;
        if (emit != null)
        foreach (var (name,resource) in reader.GetResources().Where(r => r.Key.EndsWith(".water.mesh") &&
            r.Value.FirstVariant.GetContainedSuperbundle().StartsWith($"win32/levels/{key}/", StringComparison.OrdinalIgnoreCase)))
        {
            var converter = new RimeLib.Havok.Frostbite2_0.Converters.HavokConverter();
            foreach (var shape in converter.GetShapes(resource.FirstVariant,reader))
            {
                if (shape.Kind != "mesh" || shape.Indices.Count == 0) continue;
                var points = shape.Vertices.Select(p => p+shape.Centre).ToArray();
                var vertices = new float[points.Length*5];
                for (int i=0;i<points.Length;i++)
                {
                    var p=points[i];
                    vertices[i*5]=p.Z; vertices[i*5+1]=p.X; vertices[i*5+2]=p.Y;
                    vertices[i*5+3]=p.Z/8; vertices[i*5+4]=p.X/8;
                }
                var faces = new List<int>();
                for (int i=0;i+2<shape.Indices.Count;i+=3)
                {
                    int a=shape.Indices[i],b=shape.Indices[i+1],c=shape.Indices[i+2];
                    var area = System.Numerics.Vector3.Cross(points[b]-points[a],points[c]-points[a]).Y;
                    if (Math.Abs(area)<0.00001f) continue;
                    if (area<0) (b,c)=(c,b);
                    faces.Add(a); faces.Add(b); faces.Add(c);
                }
                if (faces.Count == 0) continue;
                emit(0,"water",vertices,faces.ToArray());
                hasWater=true;
            }
        }
        var tree = reader.GetResources().Where(r => r.Key.EndsWith(".streamingtree") &&
            r.Value.FirstVariant.GetContainedSuperbundle().StartsWith($"win32/levels/{key}/", StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Key).Order(StringComparer.Ordinal).FirstOrDefault();
        if (tree == null && hasWater) return [];
        if (tree == null || !reader.TryGetResource(tree, out var data) ||
            !new TerrainSurfaceReader().ReadSurface(data.FirstVariant, reader, out var surface) ||
            surface.Tiles.Count == 0 || surface.MissingChunks != 0)
            throw new InvalidDataException($"Incomplete terrain for {key}");
        int side = surface.SamplesPerSide, border = surface.BorderWidth;
        int cells = side - 2 * border - 1;
        if (cells < 2 || (cells & (cells-1)) != 0 || surface.Tiles.Any(t => t.Heights.Length != side * side))
            throw new InvalidDataException("Unsupported terrain layout");

        // A partially streamed parent only supplies quadrants not covered by a child.
        // Preserve the parent sample stride when cropping these quadrants.
        var patches = new List<(TerrainSurfaceTile Tile,int X,int Z,int Span,int Count)>();
        int finest = surface.Tiles.Max(t => t.Level);
        foreach (var t in surface.Tiles)
        {
            int count = Math.Min(cells, t.Level == finest ? 128 : 32);
            if (t.Excluded.Count == 0)
            {
                patches.Add((t,0,0,cells,count));
                continue;
            }
            float half = (t.MaxX-t.MinX)/2;
            for (int z=0; z<2; z++)
            for (int x=0; x<2; x++)
            {
                float left = t.MinX+x*half, top = t.MinZ+z*half;
                if (t.Excluded.Any(e => e[0] == left && e[1] == top)) continue;
                var tile = new TerrainSurfaceTile { MinX=left, MinZ=top, MaxX=left+half, MaxZ=top+half, Heights=t.Heights };
                patches.Add((tile,x*cells/2,z*cells/2,cells/2,count/2));
            }
        }
        var tiles = patches.OrderByDescending(p => (p.Tile.MaxX - p.Tile.MinX) / p.Count).ToArray();
        int channels = 1 + surface.MaskNodes.SelectMany(node => node.Layers)
            .Select(layer => (int)layer.Layer).Where(id => id is >= 0 and < 256).DefaultIfEmpty(0).Max();
        var output = new (float X, float Z, float Step, float[] Heights, byte[] Layers, byte[] Weights)[tiles.Length];
        for (int i = 0; i < tiles.Length; i++)
        {
            var (tile,ox,oz,span,count) = tiles[i];
            float step = (tile.MaxX - tile.MinX) / count;
            var heights = new float[(count + 1) * (count + 1)];
            for (int z = 0; z <= count; z++)
                for (int x = 0; x <= count; x++)
                    heights[z * (count + 1) + x] = tile.Heights[(border + oz + z * span / count) * side + border + ox + x * span / count] * surface.WorldScaleY;
            // Match fine boundary samples to the coarser neighbour's linear edges.
            for (int j = 0; j < i; j++)
            {
                var coarse = output[j];
                if (coarse.Step <= step) continue;
                var other = tiles[j].Tile;
                bool edgeX = tile.MinX == other.MaxX || tile.MaxX == other.MinX;
                bool edgeZ = tile.MinZ == other.MaxZ || tile.MaxZ == other.MinZ;
                if (!edgeX && !edgeZ) continue;
                int width = (int)Math.Sqrt(coarse.Heights.Length);
                for (int k = 0; k <= count; k++)
                {
                    int x = edgeX ? (tile.MinX == other.MaxX ? 0 : count) : k;
                    int z = edgeX ? k : (tile.MinZ == other.MaxZ ? 0 : count);
                    float sx = (tile.MinX + x * step - coarse.X) / coarse.Step;
                    float sz = (tile.MinZ + z * step - coarse.Z) / coarse.Step;
                    if (sx < 0 || sz < 0 || sx > width - 1 || sz > width - 1) continue;
                    int at = (int)sz * width + (int)sx;
                    float f = edgeX ? sz - (int)sz : sx - (int)sx;
                    heights[z * (count + 1) + x] = f == 0 ? coarse.Heights[at] :
                        coarse.Heights[at] * (1 - f) + coarse.Heights[at + (edgeX ? width : 1)] * f;
                }
            }
            output[i] = (tile.MinX, tile.MinZ, step, heights, Paint(surface, tile, count, step, channels, out var weights), weights);
        }
        if (emit != null)
        {
            try { Scattering.Build(reader,tree[..^".streamingtree".Length],output,emit); }
            catch (Exception ex) { Console.Error.WriteLine($"BF3 {key} scatter: {ex.Message}"); }
            try { Roads.Build(reader,key,output,emit); }
            catch (Exception ex) { Console.Error.WriteLine($"BF3 {key} roads: {ex.Message}"); }
        }
        return output;
    }

    static byte[] Paint(TerrainSurface surface, TerrainSurfaceTile tile, int count, float step, int channels, out byte[] weights)
    {
        var layers = new byte[count * count];
        weights = new byte[layers.Length * channels];
        for (int i = 0; i < layers.Length; i++) weights[i*channels] = 255;
        int side = surface.MaskSamplesPerSide, border = surface.MaskBorderWidth;
        foreach (var node in surface.MaskNodes)
        {
            if (node.MaxX <= tile.MinX || node.MinX >= tile.MaxX || node.MaxZ <= tile.MinZ || node.MinZ >= tile.MaxZ) continue;
            foreach (var layer in node.Layers)
            {
                int x0 = Math.Max(0, (int)((layer.MinX - tile.MinX) / step));
                int z0 = Math.Max(0, (int)((layer.MinZ - tile.MinZ) / step));
                int x1 = Math.Min(count, (int)((layer.MaxX - tile.MinX) / step));
                int z1 = Math.Min(count, (int)((layer.MaxZ - tile.MinZ) / step));
                for (int z = z0; z < z1; z++)
                    for (int x = x0; x < x1; x++)
                    {
                        if ((uint)layer.Layer >= channels) continue;
                        int alpha = 255;
                        if (layer.Samples != null)
                        {
                            int u = border + (int)((tile.MinX + (x + 0.5f) * step - layer.MinX) * (side - 2 * border) / (layer.MaxX - layer.MinX));
                            int v = border + (int)((tile.MinZ + (z + 0.5f) * step - layer.MinZ) * (side - 2 * border) / (layer.MaxZ - layer.MinZ));
                            alpha = layer.Samples[v * side + u];
                        }
                        if (alpha == 0) continue;
                        int cell = z * count + x;
                        int remaining = 255;
                        for (int k = 0; k < channels; k++)
                        {
                            if (k == layer.Layer) continue;
                            int index = cell*channels + k;
                            int next = Math.Min(remaining,(weights[index]*(255-alpha)+127)/255);
                            weights[index] = (byte)next;
                            remaining -= next;
                        }
                        weights[cell*channels + (int)layer.Layer] = (byte)remaining;
                        if (alpha >= 128) layers[cell] = (byte)layer.Layer;
                    }
            }
        }
        return layers;
    }
}
