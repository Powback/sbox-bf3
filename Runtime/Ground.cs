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
            if (bundle.Equals($"win32/levels/{key}/{key}", StringComparison.OrdinalIgnoreCase)
                || bundle.StartsWith("win32/chunks", StringComparison.OrdinalIgnoreCase)
                || bundle.Equals("win32/mpchunks", StringComparison.OrdinalIgnoreCase))
                reader.MountSuperbundle(bundle, true).GetAwaiter().GetResult();

        if (!reader.TryGetResource($"levels/{key}/terrain/{key}.streamingtree", out var data) ||
            !new TerrainSurfaceReader().ReadSurface(data.FirstVariant, reader, out var surface) ||
            surface.Tiles.Count == 0 || surface.MissingChunks != 0)
            throw new InvalidDataException($"Incomplete terrain for {key}");
        int side = surface.SamplesPerSide, border = surface.BorderWidth;
        int cells = side - 2 * border - 1;
        if (cells != 128 || surface.Tiles.Any(t => t.Excluded.Count != 0 || t.Heights.Length != side * side))
            throw new InvalidDataException("Unsupported terrain layout");
        // Keep full resolution in the playable area. Process coarse tiles first
        // so their edges are available when stitching the adjacent finer tiles.
        static int Cells(TerrainSurfaceTile tile)
        {
            if (tile.Level < 6) return 32;
            return tile.MaxX > -512 && tile.MinX < 512 && tile.MaxZ > -512 && tile.MinZ < 896 ? 128 : 64;
        }
        var tiles = surface.Tiles.OrderByDescending(t => (t.MaxX - t.MinX) / Cells(t)).ToArray();
        var output = new (float X, float Z, float Step, float[] Heights, byte[] Layers, byte[] Weights)[tiles.Length];
        for (int i = 0; i < tiles.Length; i++)
        {
            var tile = tiles[i];
            int count = Cells(tile);
            float step = (tile.MaxX - tile.MinX) / count;
            var heights = new float[(count + 1) * (count + 1)];
            for (int z = 0; z <= count; z++)
                for (int x = 0; x <= count; x++)
                    heights[z * (count + 1) + x] = tile.Heights[(border + z * cells / count) * side + border + x * cells / count] * surface.WorldScaleY;
            // Match fine boundary samples to the coarser neighbour's linear edges.
            for (int j = 0; j < i; j++)
            {
                var coarse = output[j];
                if (coarse.Step <= step) continue;
                var other = tiles[j];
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
            output[i] = (tile.MinX, tile.MinZ, step, heights, Paint(surface, tile, count, step, out var weights), weights);
        }
        if (emit != null) Scattering.Build(reader,key,output,emit);
        if (emit != null) Roads.Build(reader,key,output,emit);
        return output;
    }

    static byte[] Paint(TerrainSurface surface, TerrainSurfaceTile tile, int count, float step, out byte[] weights)
    {
        var layers = new byte[count * count];
        weights = new byte[layers.Length * 10];
        for (int i = 0; i < layers.Length; i++) weights[i*10] = 255;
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
                        if ((uint)layer.Layer >= 10) continue;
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
                        for (int k = 0; k < 10; k++)
                        {
                            if (k == layer.Layer) continue;
                            int index = cell*10 + k;
                            int next = Math.Min(remaining,(weights[index]*(255-alpha)+127)/255);
                            weights[index] = (byte)next;
                            remaining -= next;
                        }
                        weights[cell*10 + (int)layer.Layer] = (byte)remaining;
                        if (alpha >= 128) layers[cell] = (byte)layer.Layer;
                    }
            }
        }
        return layers;
    }
}
