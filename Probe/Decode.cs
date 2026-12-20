using Bf3;
using System.Buffers.Binary;

static class Decode
{
    public static async Task<int> Run(string[] args)
    {
        if (args.Length < 4 || args[2] is not ("mesh" or "texture"))
        {
            Console.Error.WriteLine("Usage: decode <root> mesh|texture <resource name> [...]");
            return 2;
        }
        var archive = new Archive();
        try { await archive.Open(args[1]); }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        var decoder = new Decoder(archive.Reader);
        int status = 0;
        foreach (string name in args.Skip(3))
        {
            try
            {
                if (args[2] == "mesh")
                {
                    var meshes = decoder.Mesh(name);
                    var parts = meshes.SelectMany(m => m.Primitives);
                    Console.WriteLine($"{name}: mesh count {meshes.Count}, {parts.Sum(p => p.Vertices.Count)} vertices, {parts.Sum(p => p.Triangles.Count)} triangles");
                }
                else
                {
                    var dds = decoder.Texture(name);
                    int Field(int offset) => BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(offset));
                    Console.WriteLine($"{name}: {Field(16)}x{Field(12)}, {Math.Max(1, Field(28))} mips, {dds.Length} DDS bytes");
                }
            }
            catch (Exception ex) { Console.Error.WriteLine($"{name}: {ex.Message}"); status = 1; }
        }
        return status;
    }
}
