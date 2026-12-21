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
        var asphalt = new byte[] { 130, 102, 9, 255 };
        Bf3.SurfacePixels.Asphalt(asphalt);
        if (asphalt[0] != asphalt[1] || asphalt[2] < asphalt[0]) throw new Exception("Asphalt mask");
        var packed = new byte[]{70,80,240,255};
        Bf3.SurfacePixels.Asphalt(packed,1,new byte[]{93,92,91,255},1);
        if (packed[2] > packed[0] || packed[0] < 80) throw new Exception("Packed asphalt road tint");
        var bc5 = new byte[16];
        bc5[0] = bc5[8] = 128;
        var flat = Bf3.SurfacePixels.Decode(bc5,4,4,"NormalDXN");
        if (Math.Abs(flat[0]-128)>2 || flat[1]!=128 || flat[2]!=190 || flat[3]!=255)
            throw new Exception("BC5 flat normal");
        var xyz = Bf3.SurfacePixels.Decode(bc5,4,4,"NormalDXN",true);
        if (xyz[0]!=128 || xyz[1]!=128 || xyz[2]!=255 || xyz[3]!=255) throw new Exception("BC5 terrain source normal");
        var bc1 = Bf3.SurfacePixels.Decode(new byte[] { 0,248,0,0,0,0,0,0 },2,1,"DXT1");
        if (bc1.Length!=8 || bc1[0]!=255 || bc1[1]!=0 || bc1[2]!=0 ||
            Bf3.SurfacePixels.Mips(2,1,bc1).Last()[0]!=255) throw new Exception("BC1 red mip");
        var weights = new byte[40];
        for (int i=0; i<4; i++) weights[i*10+(i%2)] = 255;
        var blended = Bf3.SurfacePixels.Blend(0,0,1,2,weights,
            new[] { (1,1,new byte[]{255,0,0,255}), (1,1,new byte[]{0,255,0,255}) },new(){0,1});
        if (blended[0]!=255 || blended[^3]!=255 || blended[96] is 0 or 255)
            throw new Exception("Terrain mask blend");
        Console.WriteLine("PASS BC5 normal, BC1 color, mip chain and mask interpolation");
        var mount = new FixtureMount();
        var enable = typeof(BaseGameMount).GetMethod("MountInternal", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        ((System.Threading.Tasks.Task)enable.Invoke(mount, null)).GetAwaiter().GetResult();
        mount.PrepareAsync().GetAwaiter().GetResult();
        var prefabs = mount.GetAll(ResourceType.PrefabFile).ToArray();
        var listed = prefabs.Where(r => r.Tags.Contains("item")).ToArray();
        if (!mount.IsMounted || listed.Length == 0 || listed.Length != prefabs.Length ||
            listed.Any(r => mount.GetByPath(r.Path) == null || mount.GetByPath(mount.PrefabModel(r.Path)) == null))
            throw new Exception("Sandbox entity menu filter or preview model lookup failed");
        foreach (var scene in mount.GetAll(ResourceType.Scene)) Console.WriteLine($"Scene {scene.Path}");
#if BF3_CLIENT
        if (mount.GetByPath("mount://bf3/maps/mp_007.scene") != null)
        {
            var variations = mount.GetAll(ResourceType.Model).Where(r => r.Path.Contains("/world/variants/")).ToArray();
            if (variations.Length == 0 || variations.Any(r => mount.GetByPath(r.Path) == null))
                throw new Exception("Missing world material variations");
            Console.WriteLine($"PASS {variations.Length} world variation models");
            var type = typeof(Bf3.Bf3Mount).Assembly.GetType("Bf3.ScannerContext",true);
            var read = type.GetMethod("Terrain").CreateDelegate<Func<string,string,Action<int,string,float[],int[]>,(float X,float Z,float Step,float[] Heights,byte[] Layers, byte[] Weights)[]>>();
            string root = Path.GetDirectoryName(Path.GetDirectoryName(Environment.GetEnvironmentVariable("BF3_TOC")));
            int batches = 0, triangles = 0, roads = 0, trees = 0, water = 0;
            var tiles = read(root,"mp_007",(tile,name,v,idx) =>
            {
                if (tile < 0 || v.Length % 5 != 0 || v.Any(f => !float.IsFinite(f)) || idx.Any(i => i < 0 || i >= v.Length / 5))
                    throw new Exception($"Invalid scatter mesh {name}");
                if (name=="water") { water += idx.Length/3; return; }
                if (name.StartsWith("road/")) { roads += idx.Length/3; return; }
                if (name.Contains("billboardtree")) trees += idx.Length/12;
                batches++; triangles += idx.Length / 3;
            });
            if (water == 0) throw new Exception("Missing water");
            Console.WriteLine($"PASS {water} water triangles");
            if (roads == 0 || trees == 0) throw new Exception("Missing roads or trees");
            Console.WriteLine($"PASS {roads} road triangles and {trees} distant trees");
            if (batches == 0 || triangles == 0) throw new Exception("No scatter geometry");
            Console.WriteLine($"PASS {batches} foliage batches with {triangles} triangles");
            if (tiles.Length == 0 || tiles.Any(t => t.Step <= 0 || t.Heights.Any(h => !float.IsFinite(h)) ||
                Math.Sqrt(t.Heights.Length) != Math.Sqrt(t.Layers.Length)+1 || t.Layers.Any(l => l > 9)))
                throw new Exception("Invalid Caspian Border terrain");
            var area = tiles.Sum(t => (double)t.Layers.Length*t.Step*t.Step);
            if (Math.Abs(area - 8192d*8192d) > 1) throw new Exception($"Terrain covers {area} square metres");
            foreach (var tile in tiles)
            {
                int channels = tile.Weights.Length / tile.Layers.Length;
                for (int i=0; i<tile.Weights.Length; i+=channels)
                {
                    int total = 0;
                    for (int k=0;k<channels;k++) total += tile.Weights[i+k];
                    if (total != 255) throw new Exception("Terrain layer weights");
                }
                int n = (int)Math.Sqrt(tile.Layers.Length);
                for (int edge=0;edge<4;edge++)
                {
                    var x = tile.X + (edge==1 ? n*tile.Step : 0);
                    var z = tile.Z + (edge==3 ? n*tile.Step : 0);
                    float probeX = x + (edge==0 ? -0.25f : edge==1 ? 0.25f : n*tile.Step/2);
                    float probeZ = z + (edge==2 ? -0.25f : edge==3 ? 0.25f : n*tile.Step/2);
                    var other = tiles.FirstOrDefault(o => probeX>=o.X && probeZ>=o.Z &&
                        probeX<o.X+Math.Sqrt(o.Layers.Length)*o.Step && probeZ<o.Z+Math.Sqrt(o.Layers.Length)*o.Step);
                    if (other.Heights == null || other.Step < tile.Step) continue;
                    int w = (int)Math.Sqrt(other.Heights.Length);
                    for (int i=0;i<=n;i++)
                    {
                        float u = (x + (edge>=2 ? i*tile.Step : 0) - other.X)/other.Step;
                        float v = (z + (edge<2 ? i*tile.Step : 0) - other.Z)/other.Step;
                        int a = (int)v*w+(int)u;
                        float fraction = edge>=2 ? u-(int)u : v-(int)v;
                        float h = fraction==0 ? other.Heights[a] : other.Heights[a]*(1-fraction)+other.Heights[a+(edge<2 ? w : 1)]*fraction;
                        int here = edge<2 ? i*(n+1)+(edge==1?n:0) : (edge==3?n*(n+1):0)+i;
                        if (Math.Abs(tile.Heights[here]-h)>0.02f) throw new Exception($"Terrain seam at {x},{z} edge {edge}: {tile.Heights[here]} vs {h}");
                    }
                }
            }
            Console.WriteLine($"PASS {tiles.Length} streaming tree tiles covering {area} square metres");
        }
#endif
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
