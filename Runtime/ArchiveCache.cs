using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Bf3;

// Shared by Sandbox and editor sessions. Only metadata is persisted.
static class ArchiveCache
{
    static string Stamp(string root)
    {
        var manifest = new StringBuilder().AppendLine(typeof(ArchiveCache).Module.ModuleVersionId.ToString())
            .AppendLine(root);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var folder in new[] { "Data", "Update" })
        {
            var dir = new DirectoryInfo(Path.Combine(root,folder));
            if (!dir.Exists) continue;
            foreach (var file in dir.EnumerateFiles("*",options).OrderBy(f=>f.FullName,StringComparer.Ordinal))
            {
                if (file.Extension.ToLowerInvariant() is not (".toc" or ".cat" or ".cas" or ".sb" or ".mft")) continue;
                manifest.Append(file.FullName).Append('|').Append(file.Length).Append('|')
                    .Append(file.LastWriteTimeUtc.Ticks).AppendLine();
            }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ToString())));
    }

    public static string[] Read(string root, Action<string> log)
    {
        string path = null, stamp = null;
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local)) throw new IOException("Local application data is unavailable");
            path = Path.Combine(local,"sbox","BF3","archives.cache");
            stamp = Stamp(root);
            if (File.Exists(path) && new FileInfo(path).Length is > 130 and < 134217728)
            {
                var bytes = File.ReadAllBytes(path);
                if (Encoding.ASCII.GetString(bytes,0,64) == stamp &&
                    SHA256.HashData(bytes.AsSpan(96)).AsSpan().SequenceEqual(bytes.AsSpan(64,32)))
                {
                    var index = Encoding.UTF8.GetString(bytes,96,bytes.Length-96).Split('\0');
                    if (index.Length == 2)
                    {
                        log("BF3 using cached archive index.");
                        return index;
                    }
                }
            }
        }
        catch (Exception ex) { log($"BF3 cache read skipped: {ex.Message}"); }

        log("BF3 indexing local archives in the background.");
        var result = ScannerContext.Read(root);
        if (stamp == null || result.Any(string.IsNullOrEmpty)) return result;
        try
        {
            if (stamp != Stamp(root)) return result;
            var payload = Encoding.UTF8.GetBytes(string.Join("\0",result));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = File.Create(temp))
                {
                    output.Write(Encoding.ASCII.GetBytes(stamp));
                    output.Write(SHA256.HashData(payload));
                    output.Write(payload);
                }
                File.Move(temp,path,true);
                log("BF3 cached archive index.");
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) { log($"BF3 cache write skipped: {ex.Message}"); }
        return result;
    }
}
