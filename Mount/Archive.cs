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
    public IEngineMounter Reader { get; } = new EngineMounter();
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
