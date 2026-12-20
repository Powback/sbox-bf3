using RimeLib.Content.Frostbite;
using RimeLib.Content.Mounting;
using RimeLib.IO;
using RimeLib.Mesh.Frostbite2_0;
using SharpGLTF.Schema2;

static class MeshCommand
{
    public static int Run(string[] args)
    {
        try
        {
            if (args is not ["mesh", _, _])
                throw new ArgumentException("Usage: mesh <MeshSet payload> <LOD0 chunk>");
            var resource = Stub.Create<IResourceObject>((method, _) => method switch
            {
                "GetResourceType" => ResourceType.MeshSet,
                "GetReader" => new RimeReader(File.OpenRead(args[1])),
                _ => throw new MissingMethodException(method)
            });
            var converter = new MeshConverter();
            var lods = converter.GetLodChunkIds(resource);
            if (!lods.Any(x => x.Lod == 0))
                throw new InvalidDataException("Expected a streamed LOD0. Inline geometry is unsupported.");
            var lod = lods.First(x => x.Lod == 0);
            Console.WriteLine($"Expected LOD0 chunk {lod.ChunkId}");
            var variant = Stub.Create<IChunkVariant>((method, _) => method == "GetReader"
                ? new RimeReader(File.OpenRead(args[2])) : throw new MissingMethodException(method));
            var chunk = Stub.Create<IMountedObject<IChunkVariant>>((method, _) =>
                method == "get_FirstVariant" ? variant : throw new MissingMethodException(method));
            var mount = Stub.Create<IEngineMounter>((method, values) =>
            {
                if (method != "TryGetChunk") throw new MissingMethodException(method);
                values[1] = chunk;
                return lod.ChunkId.Equals(values[0]);
            });

            var directory = Directory.CreateDirectory(".artifacts");
            var temp = Path.Combine(directory.FullName, $"{Guid.NewGuid():N}.glb");
            try
            {
                converter.ConvertToGlb(resource, mount, temp);
                var model = ModelRoot.Load(temp);
                if (!model.LogicalMeshes.SelectMany(m => m.Primitives)
                    .Any(p => p.GetVertexAccessor("POSITION")?.Count >= 3))
                    throw new InvalidDataException("Rime returned no usable mesh primitives.");
                var path = Path.Combine(directory.FullName, Path.GetFileNameWithoutExtension(args[1]) + ".glb");
                File.Move(temp, path);
                Console.WriteLine(path);
            }
            finally { File.Delete(temp); }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Mesh conversion failed: {error.Message}");
            return 1;
        }
    }
}
