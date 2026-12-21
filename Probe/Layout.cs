using RimeLib.Content.Mounting;
using RimeLib.Content.Frostbite2_0.Frostbite.Cas;
using RimeLib.Frostbite.Core;
using RimeLib.Frostbite;
using RimeLib.IO;
using RimeLib.Mesh.Frostbite2_0.Frostbite;
using RimeLib.Texture.Frostbite2_0.Frostbite;
using VertexElementUsage = fb.VertexElementUsage;

static class Layout
{
    // Rime's public variant API exposes a reader but not its CAS address.
    static string Address(string root, IEngineMounter reader, IObjectVariant variant)
    {
        var source = variant.GetType().GetMethod("GetReadable").Invoke(variant, null);
        var type = source.GetType();
        object Member(string property, string field) =>
            type.GetProperty(property)?.GetValue(source) ??
            type.GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(source)
            ?? throw new NotSupportedException(type.Name);
        string Location(string file, long offset, long size)
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\','/');
            if (relative.StartsWith("..") || Path.IsPathRooted(relative)) throw new InvalidDataException("Outside installation");
            var compressed = source is RimeLib.Content.Frostbite2_0.Frostbite.Bundles.ResourceEntry entry
                ? entry.PayloadSize != entry.GetSize() : (bool)Member("Compressed","m_Compressed");
            return $"{relative}\t{offset}\t{size}\t{compressed}";
        }
        if (type.Name == "InlineReadable" && reader is Bf3.ArchiveMounter archive)
        {
            var data = (byte[])type.GetMethod("GetCompressedData").Invoke(source, null);
            var (inlineFile,offset) = archive.Locate(variant,data);
            return Location(inlineFile,offset,data.Length);
        }
        if (source is RimeLib.Content.Frostbite2_0.Frostbite.Bundles.ResourceEntry inline)
        {
            var bundle = inline.ContainedBundle;
            if (bundle.PatchBundle != null && !bundle.InUpdate) throw new NotSupportedException("Multiplexed patch");
            var sb = inline.ContainedSuperbundle;
            return Location((bundle.InUpdate ? sb.PatchPath ?? sb.Path : sb.Path) + ".sb",
                bundle.ContainedBundle.Offset + (long)Member("SeekOffset","m_SeekOffset"), inline.PayloadSize);
        }
        if (source is RimeLib.Content.Frostbite2_0.Frostbite.Bundles.BundleChunkEntry part)
        {
            var bundle = part.ContainedBundle;
            if (bundle.PatchBundle != null && !bundle.InUpdate) throw new NotSupportedException("Multiplexed patch");
            var sb = part.ContainedSuperbundle;
            return Location((bundle.InUpdate ? sb.PatchPath ?? sb.Path : sb.Path) + ".sb",
                bundle.ContainedBundle.Offset + (long)Member("SeekOffset","m_SeekOffset"), part.PayloadSize);
        }
        if (type.Name == "SbChunkEntry")
        {
            var sb = (RimeLib.Content.Frostbite2_0.Frostbite.Sb.SuperbundleEntry)Member("ContainedSuperbundle","");
            return Location(((bool)Member("InPatch","") ? sb.PatchPath : sb.Path) + ".sb",
                (long)Member("Offset",""), (long)Member("Size",""));
        }
        var catalog = (RimeLib.Content.Frostbite2_0.Frostbite.Cas.Catalog)Member("ContainedCatalog","m_Catalog");
        var hash = (Sha1)Member("Hash","m_Hash");
        if (catalog.AuthoritativeCatalog?.ContainsEntry(hash) == true) catalog = catalog.AuthoritativeCatalog;
        var entry = catalog[hash];
        var file = Path.Combine(Path.GetDirectoryName(catalog.Path), $"cas_{entry.FileNumber:D2}.cas");
        return Location(file, entry.FileOffset, entry.FileSize);
    }

    public static string Read(string root, IEngineMounter reader, IResourceVariant resource)
    {
        using var input = resource.GetReader();
        if (resource.GetResourceType() == RimeLib.Content.Frostbite.ResourceType.DxTexture)
        {
            var h = new DxTexture(input);
            if (h.Type != TextureType.TextureType_2D) throw new NotSupportedException(h.Type.ToString());
            if (!reader.TryGetChunk(h.StreamingChunkId, out var data)) throw new InvalidDataException("No chunk");
            var variant = data.Variants.First(v => v.GetLogicalOffset() == 0);
            return $"{Address(root,reader,variant)}\t{h.Width},{h.Height},{h.MipmapCount},{h.Format.ToString().Replace("TextureFormat_","")},{h.MipmapChainSize}";
        }
        using var buffer = new RimeReader(new MemoryStream(input.ReadBytes((int)input.Length)));
        var set = new MeshSetLayout(buffer);
        var lod = set.Lods[0].Object;
        IObjectVariant payload;
        long origin = 0;
        if (((uint)set.Flags & 1) != 0)
        {
            if (!reader.TryGetChunk(lod.DataChunkId, out var chunk)) throw new InvalidDataException("No mesh chunk");
            payload = chunk.FirstVariant;
        }
        else
        {
            // Small props and tree cards can embed LOD0 in the mesh resource itself.
            if (!resource.TryGetMeta(out var meta)) throw new InvalidDataException("No mesh metadata");
            var cookie = ResourceCookie.Read<MeshLayoutCookie>(meta);
            if (cookie.PayloadSize != input.Length || cookie.RsxBlockSize == 0 ||
                (long)lod.AuxVertexIndexDataOffset + lod.VertexDataSize + lod.IndexDataSize > cookie.RsxBlockSize)
                throw new InvalidDataException("No mesh chunk");
            origin = (long)cookie.CellBlockSize + lod.AuxVertexIndexDataOffset;
            payload = resource;
        }
        var parts = new List<string>();
        foreach (var i in lod.CategorySubsetIndices[(int)MeshSubsetCategory.Opaque].Get)
        {
            var s = lod.Subsets.Get[i];
            if (s.PrimitiveType != PrimitiveType.PrimitiveType_TriangleList || s.PrimitiveCount == 0) continue;
            var elements = s.GeometryDeclarationDesc.Elements;
            var pos = elements.First(e => e.Usage == VertexElementUsage.VertexElementUsage_Pos);
            var uv = elements.FirstOrDefault(e => e.Usage == VertexElementUsage.VertexElementUsage_TexCoord0);
            var format = pos.Format.ToString().Split('_').Last();
            if (!format.StartsWith("Half") && !format.StartsWith("Float")) throw new NotSupportedException(format);
            parts.Add($"{origin+s.VertexOffset},{s.VertexStride},{s.VertexCount},{pos.Offset},{format},{origin+lod.VertexDataSize+2*s.StartIndex},{s.PrimitiveCount},{uv?.Offset ?? 0},{uv?.Format.ToString().Split('_').Last() ?? "None"},{s.MaterialIndex}");
        }
        if (parts.Count == 0) throw new InvalidDataException("No opaque triangles");
        return Address(root,reader,payload)+"\t"+string.Join(";",parts);
    }
}
