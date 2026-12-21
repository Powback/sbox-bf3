using RimeLib.Serialization.Frostbite2_0;
using RimeLib.Serialization.Frostbite2_0.Ebx;
using RimeLib.Content.Mounting;
using RimeLib.IO;
using RimeLib.Terrain.Frostbite2_0;
using RimeLib.Terrain.Resources;

// Exercise Rime's writers in memory. Never modify the mounted game files.
var archive = new Bf3.Archive();
await archive.Open(args[0]);
var reader = archive.Reader;
var heights = new TerrainHeightfieldReader();
int count = 0;
foreach (var (name, resource) in reader.GetResources().Where(p => p.Key.EndsWith(".streamingtree")))
{
    var item = resource.FirstVariant;
    if (!heights.ReadHeightfield(item, reader, out var field)) throw new InvalidDataException(name);
    var node = field.Nodes.First(t => t.Embedded?.Length > 2);
    var samples = node.Embedded.ToArray();
    samples[samples.Length / 2] ^= 1;
    var edit = new TerrainNodeEdit
    {
        Level = (ushort)node.Depth, IndexX = (ushort)node.IndexX, IndexY = (ushort)node.IndexY, Samples = samples
    };
    if (!heights.WriteHeightfield(item, new[] { edit }, out var payload, out var error))
        throw new InvalidDataException(error);
    var replacement = new RimeLib.Content.Building.ReplacedResource(item, payload);
    if (!heights.ReadHeightfield(replacement, reader, out var copy) ||
        !copy.Nodes.Any(t => t.Depth == node.Depth && t.IndexX == node.IndexX && t.IndexY == node.IndexY &&
                             t.Embedded.SequenceEqual(samples)))
        throw new InvalidDataException(name);
    count++;
}
if (count == 0) throw new InvalidDataException("No terrain found");
Console.WriteLine($"PASS embedded terrain edits in {count} trees");

foreach (var (name, partition) in reader.GetPartitions().Where(p => p.Key.StartsWith("levels/")))
{
    var db = new EbxReader().ParsePartition(name, partition.FirstVariant);
    var obj = db.Instances.OfType<fb.ReferenceObjectData>().FirstOrDefault();
    if (obj == null) continue;
    var transform = obj.BlueprintTransform;
    transform.trans.x += 1;
    obj.BlueprintTransform = transform;
    using var output = new MemoryStream();
    new EbxWriter().Serialize(new RimeWriter(output), db);
    var copy = new EbxReader().ParsePartition(name, new MemoryVariant(output.ToArray()));
    var edited = copy.Instances.OfType<fb.ReferenceObjectData>().Single(x => x.InstanceId.Equals(obj.InstanceId));
    if (edited.BlueprintTransform.trans.x != transform.trans.x) throw new InvalidDataException(name);
    Console.WriteLine($"PASS placement transform in {name}");
    return;
}
throw new InvalidDataException("No level placement found");

sealed class MemoryVariant(byte[] bytes) : IObjectVariant
{
    public bool Cas => false;
    public RimeReader GetReader() => new(new MemoryStream(bytes, false));
    public long GetSize() => bytes.Length;
    public RimeLib.Frostbite.Core.Sha1 GetSha1() => null;
    public string GetContainedSuperbundle() => "";
    public string GetContainedBundle() => null;
}
