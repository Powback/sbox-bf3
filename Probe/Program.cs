using System.Reflection;
using System.Buffers.Binary;
using RimeLib.Content.Frostbite;
using RimeLib.Content.Mounting;
using RimeLib.IO;
using RimeLib.Texture.Frostbite2_0;
using RimeLib.Texture.Frostbite2_0.Frostbite;

if (args is ["install", ..])
{
    Environment.ExitCode = ClientInstall.Run(args);
    return;
}

if (args is ["decode", ..])
{
    Environment.ExitCode = await Decode.Run(args);
    return;
}

if (args is ["index" or "reference" or "catalog" or "shaders" or "bindings", var root])
{
    try
    {
        var archive = new Bf3.Archive();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await archive.Open(root);
        var names = archive.Entries(ResourceType.DxTexture).Select(x => x.Name).Order(StringComparer.Ordinal).ToArray();
        Console.Error.WriteLine($"{names.Length} textures, {archive.Entries(ResourceType.MeshSet).Count()} meshes, {timer.Elapsed}, peak RSS {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MiB");
        if (args[0] == "bindings")
        {
            Bindings.Write(archive.Reader,"Mount/Assets/bf3_index");
            return;
        }
        if (args[0] == "shaders")
        {
            Directory.CreateDirectory(".artifacts");
            var shaders = ShaderIndex.Read(archive.Reader);
            File.WriteAllLines(".artifacts/shaders.tsv",shaders.Select(p=>p.Key+"\t"+string.Join("\t",p.Value)));
            return;
        }
        if (args[0] == "catalog")
        {
            Catalog.Write(archive, root);
            return;
        }
        if (args[0] == "reference")
        {
            var item = archive.Entries(ResourceType.DxTexture).FirstOrDefault(x => x.Name == "textures/white");
            if (item.Resource == null) throw new InvalidDataException("No textures/white resource in the index.");
            using var input = item.Resource.GetReader();
            var info = new DxTexture(input);
            Console.WriteLine($"{item.Name} {info.Width}x{info.Height}, {info.Format}, {info.MipmapCount} mips, {info.Type}");
            using var result = new MemoryStream();
            using (var sink = new RimeWriter(result))
                new TextureConverter().ConvertToDDS(item.Resource, archive.Reader, sink);
            var bytes = result.ToArray();
            int Value(int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
            if (bytes.Length < 128 || !bytes.AsSpan(0, 4).SequenceEqual("DDS "u8) ||
                !bytes.AsSpan(84, 4).SequenceEqual("DXT1"u8) ||
                Value(12) != info.Height || Value(16) != info.Width ||
                Value(28) != info.MipmapCount || bytes.Length - 128 != info.MipmapChainSize)
                throw new InvalidDataException("DDS disagrees with the reference texture header.");
            Console.WriteLine($"PASS DDS length {bytes.Length}");
            return;
        }
        foreach (var name in names) Console.WriteLine(name);
        return;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"BF3 {args[0]} failed: {ex.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args.Length > 0 && args is not ["fixture"])
{
    Environment.ExitCode = MeshCommand.Run(args);
    return;
}

// RGB565 red and green endpoints, with a distinct selector per row.
byte[] block = [0, 248, 224, 7, 0, 85, 170, 255];
var texture = new DxTexture
{
    Type = TextureType.TextureType_2D, Format = TextureFormat.TextureFormat_DXT1,
    Width = 4, Height = 4, Depth = 1, SliceCount = 1,
    MipmapCount = 1, MipmapChainSize = 8, StreamingChunkId = Guid.NewGuid()
};
texture.MipmapSizes[0] = 8;
if (!texture.Serialize(out var header)) throw new InvalidDataException("Serialization failed");

var resource = Stub.Create<IResourceObject>((name, args) => name switch
{
    "GetResourceType" => ResourceType.DxTexture,
    "GetReader" => new RimeReader(new MemoryStream(header)),
    _ => throw new MissingMethodException(name)
});
var variant = Stub.Create<IChunkVariant>((name, args) => name switch
{
    "GetLogicalOffset" => 0u,
    "GetReader" => new RimeReader(new MemoryStream(block)),
    _ => throw new MissingMethodException(name)
});
var chunk = Stub.Create<IMountedObject<IChunkVariant>>((name, args) =>
    name == "get_Variants" ? new[] { variant } : throw new MissingMethodException(name));
var mount = Stub.Create<IEngineMounter>((name, args) =>
{
    if (name != "TryGetChunk") throw new MissingMethodException(name);
    args[1] = chunk;
    return texture.StreamingChunkId.Equals(args[0]);
});

var missing = Stub.Create<IEngineMounter>((method, values) =>
{
    if (method != "TryGetChunk") throw new MissingMethodException(method);
    values[1] = null;
    return false;
});
try
{
    using var discard = new RimeWriter(Stream.Null);
    new TextureConverter().ConvertToDDS(resource, missing, discard);
    throw new InvalidDataException("Unexpected success without chunk");
}
catch (Exception ex) when (ex.Message.Contains("Could not find chunk"))
{
    Console.WriteLine("PASS missing chunk diagnostic");
}

using var output = new MemoryStream();
using (var writer = new RimeWriter(output))
    new TextureConverter().ConvertToDDS(resource, mount, writer);

var dds = output.ToArray();
if (args is ["fixture"]) { Directory.CreateDirectory(".artifacts"); File.WriteAllBytes(".artifacts/test.dds", dds); }
uint Field(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(offset));
if (dds.Length != 136 || !dds.AsSpan(0, 4).SequenceEqual("DDS "u8) ||
    Field(4) != 124 || Field(12) != 4 || Field(16) != 4 ||
    !dds.AsSpan(84, 4).SequenceEqual("DXT1"u8) || !dds.AsSpan(128).SequenceEqual(block))
    throw new InvalidDataException($"Unexpected DDS {Convert.ToHexString(dds)}");
Console.WriteLine("PASS 4x4 DXT1 DDS with identical 8-byte pixel block");

public class Stub : DispatchProxy
{
    private Func<string, object[], object> handler;
    public static T Create<T>(Func<string, object[], object> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, Stub>();
        ((Stub)(object)proxy).handler = handler;
        return proxy;
    }
    protected override object Invoke(MethodInfo method, object[] args) => handler(method.Name, args);
}
