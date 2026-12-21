using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using RimeLib.Content.Frostbite;
using RimeLib.Content.Frostbite2_0.Mounting;
using RimeLib.Content.Mounting;
using RimeLib.Frostbite;

namespace Bf3;

public sealed class Archive
{
    public IEngineMounter Reader { get; } = new ArchiveMounter();
    public async Task Open(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !File.Exists(Path.Combine(root, "Data", "layout.toc")))
            throw new DirectoryNotFoundException("BF3 installation missing Data/layout.toc");
        await Reader.Mount(root, true, EngineType.Frostbite2_0);
    }

    public IEnumerable<(string Name, IResourceVariant Resource)> Entries(ResourceType type)
    {
        foreach (var pair in Reader.GetResources())
            if (pair.Value.FirstVariant.GetResourceType() == type)
                yield return (pair.Key, pair.Value.FirstVariant);
    }
}

// Inline CAS entries live inside the bundle record. Keep only their exact byte
// range, just like a catalog reference, so the cache never contains game assets.
public sealed class ArchiveMounter : EngineMounter
{
    public (string File, long Offset) Locate(IObjectVariant variant, byte[] payload)
    {
        var bundle = variant.GetContainedBundle();
        foreach (var sb in m_Superbundles)
        {
            if (!string.Equals(sb.Name,variant.GetContainedSuperbundle(),StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var (path,toc) in new[] { (sb.PatchPath,sb.PatchToc), (sb.Path,sb.Toc) })
            {
                if (path == null || toc?.Layout?.Bundles == null) continue;
                foreach (var entry in toc.Layout.Bundles)
                {
                    if (!string.Equals(bundle,entry.Id,StringComparison.OrdinalIgnoreCase) ||
                        payload.Length == 0 || entry.Size < payload.Length || entry.Size > 128*1024*1024) continue;
                    using var stream = File.OpenRead(path+".sb");
                    stream.Position = entry.Offset;
                    var bytes = new byte[(int)entry.Size];
                    stream.ReadExactly(bytes);
                    int offset = bytes.AsSpan().IndexOf(payload);
                    if (offset >= 0) return (path+".sb",entry.Offset+offset);
                }
            }
        }
        throw new InvalidDataException("Inline data missing from bundle");
    }
}
