using System;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using Sandbox;
using Sandbox.Mounting;
class Test
{
    static void Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var path = Path.Combine(args[0], name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        if (args.Length > 1 && args[1] == "--client") CheckClient();
        else Run();
    }

    public class FixtureMount : Bf3.Bf3Mount
    {
        public static BaseFileSystem Data;
        protected override BaseFileSystem Cache => Data;
        protected override BaseFileSystem CatalogFiles => Data;
#if BF3_CLIENT
        protected override string GameRoot => Path.GetDirectoryName(Path.GetDirectoryName(Environment.GetEnvironmentVariable("BF3_TOC")));
#endif
        public FixtureMount() { IsInstalled = true; }
    }



    static void CheckClient()
    {
        var mount = new FixtureMount();
        var enable = typeof(BaseGameMount).GetMethod("MountInternal", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        ((System.Threading.Tasks.Task)enable.Invoke(mount, null)).GetAwaiter().GetResult();
        mount.PrepareAsync().GetAwaiter().GetResult();
        var prefabs = mount.GetAll(ResourceType.PrefabFile).ToArray();
        var listed = prefabs.Where(r => r.Tags.Contains("item")).ToArray();
        if (!mount.IsMounted || listed.Length == 0 || listed.Length != prefabs.Length ||
            listed.Any(r => mount.GetByPath(r.Path) == null || mount.GetByPath(mount.PrefabModel(r.Path)) == null))
            throw new Exception("Sandbox entity menu filter or preview model lookup failed");
        Console.WriteLine($"PASS {listed.Length} Sandbox items, all preview paths resolve.");
    }

    static void Run()
    {
        var game = FileSystem.CreateMemoryFileSystem();
        game.CreateDirectory("Data");
        game.WriteAllBytes("Data/layout.toc", File.ReadAllBytes(Environment.GetEnvironmentVariable("BF3_TOC")));
        using var stream = game.OpenRead("Data/layout.toc");
        if (!stream.CanSeek || stream.Seek(1, SeekOrigin.Begin) != 1 || stream.ReadByte() < 0 ||
            !System.Linq.Enumerable.Any(game.FindFile("Data", "*.toc", false))) throw new Exception("VFS probe failed");
        var fs = FixtureMount.Data = FileSystem.CreateMemoryFileSystem();
        fs.CreateDirectory("bf3/textures");
        fs.CreateDirectory("bf3_index");
        fs.WriteAllText("bf3_index/catalog.txt",
            "MeshSet\t20\tprops/sample\tData/cas_01.cas\t0\t128\tTrue\t0,32,3,0,Half3,96,1,24,Half2\nDxTexture\t128\tart/sample\tData/cas_01.cas\t0\t8\tFalse\t4,4,1,DXT1,8\nMeshSet\t20\tprops/sample\tData/cas_01.cas\t0\t128\tTrue\t0,32,3,0,Half3,96,1,24,Half2\nMeshSet\t2\t../bad\n");
        fs.WriteAllText("bf3_index/bindings.txt", "prop\tprops/sample\tprops/sample\nprop\tprops/missing\tprops/absent\n");
        fs.WriteAllText("bf3/manifest.txt", "textures/test.dds\ntextures/test.dds\ntextures/../bad.dds\ntextures/missing.dds\n");
        var bytes = File.ReadAllBytes(".artifacts/test.dds");
        fs.WriteAllBytes("bf3/textures/test.dds", bytes);
        var image = Bf3.Dds.Parse(fs.ReadAllBytes("bf3/textures/test.dds"));
        if (image.Width != 4 || image.Height != 4 || image.Levels != 1 || image.Format != ImageFormat.DXT1)
            throw new Exception("Bad reference DDS");
        try { Bf3.Dds.Parse(bytes.AsSpan(0, bytes.Length - 1)); throw new Exception("Accepted truncated data"); }
        catch (InvalidDataException) { }
        bytes[84] = 0;
        try { Bf3.Dds.Parse(bytes); throw new Exception("Accepted unknown format"); }
        catch (NotSupportedException) { }
        for (int i = 0; i < 3; i++)
        {
            if (i == 2) FixtureMount.Data = null;
            var mount = new FixtureMount();
            // Only the external harness substitutes for the engine lifecycle.
            var enable = typeof(BaseGameMount).GetMethod("MountInternal", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            ((System.Threading.Tasks.Task)enable.Invoke(mount, null)).GetAwaiter().GetResult();
            mount.PrepareAsync().GetAwaiter().GetResult();
            Console.WriteLine($"Mounted={mount.IsMounted}, resources={mount.Resources.Count}");
            var paths = System.Linq.Enumerable.Select(mount.Resources, r => r.Path);
            var actual = new System.Collections.Generic.HashSet<string>(paths);
            var expected = new System.Collections.Generic.List<string>();
            if (i < 2) expected.AddRange(["mount://bf3/textures/test.dds.vtex",
                "mount://bf3/models/props/sample.vmdl",
                "mount://bf3/prefabs/props/sample.prefab",
                "mount://bf3/textures/art/sample.vtex"]);
            if (i < 2 && !mount.GetByPath("mount://bf3/prefabs/props/sample.prefab").Tags.Contains("item"))
                throw new Exception("Missing Sandbox item tag");
            if (!actual.SetEquals(expected))
                throw new Exception("Unexpected registration paths");
            foreach (var path in actual) Console.WriteLine(path);
            if (!mount.IsMounted || mount.Resources.Count != expected.Count) throw new Exception("Registration failed");
        }
    }
}
