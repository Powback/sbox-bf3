using RimeLib.Content.Frostbite;

static class Catalog
{
    public static void Write(Bf3.Archive archive, string root)
    {
        const string dir = "Mount/Assets/bf3_index";
        if (!File.Exists("Mount/bf3.sbproj"))
            throw new InvalidOperationException("Run catalog from the sbox-bf3 directory.");
        var rows = Read(archive,root);
        Directory.CreateDirectory(dir);
        Bindings.Write(archive.Reader,dir);
        const string path = dir + "/catalog.txt";
        File.WriteAllLines(path + ".tmp", rows);
        File.Move(path + ".tmp", path, true);
        Console.WriteLine($"Indexed {rows.Count} local resource records in {path}");
    }

    public static List<string> Read(Bf3.Archive archive, string root)
    {
        var rows = new List<string>();
        var failures = new Dictionary<string,int>();
        foreach (var type in new[] { ResourceType.MeshSet, ResourceType.DxTexture })
        foreach (var (name, resource) in archive.Entries(type))
        {
            if (name.IndexOfAny(['\t','\r','\n']) >= 0) throw new InvalidDataException("Invalid resource name");
            string layout = "";
            try { layout = "\t" + Layout.Read(root, archive.Reader, resource); }
            catch (Exception ex) { failures[ex.Message] = failures.GetValueOrDefault(ex.Message) + 1; }
            rows.Add($"{type}\t{resource.GetSize()}\t{name}{layout}");
        }
        foreach (var f in failures.OrderByDescending(x => x.Value).Take(12)) Console.Error.WriteLine(f);
        rows.Sort(StringComparer.Ordinal);
        return rows;
    }
}
