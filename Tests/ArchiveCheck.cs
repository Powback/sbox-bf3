using Bf3;
using RimeLib.Mesh.Frostbite2_0;
using RimeLib.Texture.Frostbite2_0.Frostbite;

var archive = new Archive();
await archive.Open(args[0]);
var seen = new HashSet<string>();
int passed = 0, failed = 0;
foreach (var line in File.ReadLines("Mount/Assets/bf3_index/catalog.txt"))
{
    var row = line.Split('\t');
    if (row.Length != 8) continue;
    string key = row[0]+row[3]+row[7].Split(',')[3];
    if (!seen.Add(key) && row[2] is not ("textures/white" or "objects/litter_01/litter_01_mesh")) continue;
    try
    {
        using var file = File.OpenRead(Path.Combine(args[0],row[3]));
        var bytes = Chunk.Read(file,long.Parse(row[4]),int.Parse(row[5]),bool.Parse(row[6]));
        if (!archive.Reader.TryGetResource(row[2],out var resource)) throw new Exception("No record");
        var item = resource.FirstVariant;
        using var header = item.GetReader();
        bool model = row[0]=="MeshSet";
        var lods = model ? new MeshConverter().GetLodChunkIds(item) : null;
        if (model && lods.Count == 0)
        {
            if (!bytes.AsSpan().SequenceEqual(header.ReadBytes((int)header.Length))) throw new Exception("Inline mesh mismatch");
            passed++;
            continue;
        }
        var id = model ? lods.First(l=>l.Lod==0).ChunkId :
            new DxTexture(header).StreamingChunkId;
        if (!archive.Reader.TryGetChunk(id,out var chunk)) throw new Exception("No chunk");
        using var expected = (model ? chunk.FirstVariant : chunk.Variants.First(v=>v.GetLogicalOffset()==0)).GetReader();
        if (!bytes.AsSpan().SequenceEqual(expected.ReadBytes((int)expected.Length))) throw new Exception("Data mismatch");
        if (!model && bytes.Length != int.Parse(row[7].Split(',')[4])) throw new Exception("Mip size mismatch");
        passed++;
    }
    catch (Exception ex)
    {
        if (++failed <= 10) Console.Error.WriteLine($"{row[2]} {ex.Message}");
    }
}
Console.WriteLine($"{passed} archive reads match Rime, {failed} failures");
return failed == 0 && passed > 0 ? 0 : 1;
