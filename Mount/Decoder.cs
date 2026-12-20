using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimeLib.Content.Frostbite;
using RimeLib.Content.Mounting;
using RimeLib.IO;
using RimeLib.Mesh.Frostbite2_0;
using RimeLib.Texture.Frostbite2_0;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;

namespace Bf3;

// Reuse the open index and let Rime resolve streamed chunks on demand.
public sealed class Decoder(IEngineMounter reader)
{
    IResourceVariant Resolve(string name, ResourceType type)
    {
        if (!reader.TryGetResource(name, out var item))
            throw new FileNotFoundException($"No resource named '{name}'.");
        var resource = item.FirstVariant;
        if (resource.GetResourceType() != type)
            throw new InvalidDataException($"Expected {type} for '{name}', found {resource.GetResourceType()}.");
        return resource;
    }

    public byte[] Texture(string name)
    {
        using var output = new MemoryStream();
        using (var writer = new RimeWriter(output))
            new TextureConverter().ConvertToDDS(Resolve(name, ResourceType.DxTexture), reader, writer);
        var bytes = output.ToArray();
        if (bytes.Length <= 128 || bytes[0] != 'D' || bytes[1] != 'D' || bytes[2] != 'S' || bytes[3] != ' ')
            throw new InvalidDataException($"No usable DDS for '{name}'.");
        return bytes;
    }

    public IReadOnlyList<MeshBuilder<VertexPosition, VertexTexture1>> Mesh(string name)
    {
        var meshes = new MeshConverter().ConvertToMeshBuilders(Resolve(name, ResourceType.MeshSet), reader);
        meshes.RemoveAll(m => !m.Primitives.Any(p => p.Triangles.Count > 0));
        if (meshes.Count == 0)
            throw new InvalidDataException($"No triangles for '{name}'. Check mesh chunks and vertex format.");
        return meshes;
    }
}
