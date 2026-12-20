namespace Bf3;

public static class Scan
{
    public static string[] Read(string root)
    {
        var archive = new Archive();
        archive.Open(root).GetAwaiter().GetResult();
        var rows = Catalog.Read(archive,root);
        var bindings = Bindings.Read(archive.Reader);
        return [string.Join("\n",rows),string.Join("\n",bindings)];
    }
}
