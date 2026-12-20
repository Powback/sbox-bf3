using System;
using System.Reflection;
using System.Runtime.Loader;
using System.IO;

[assembly: AssemblyMetadata("Ident", "local.bf3")]
namespace Bf3;

// Isolate Rime from the engine and release the scanner after registration.
sealed class ScannerContext() : AssemblyLoadContext("BF3 reader", isCollectible: true)
{
    protected override Assembly Load(AssemblyName name)
    {
        using var source = typeof(ScannerContext).Assembly.GetManifestResourceStream(name.Name + ".dll");
        return source == null ? null : LoadFromStream(source);
    }

    public static string[] Read(string root) =>
        Invoke("Bf3.Scan", method => method.CreateDelegate<Func<string, string[]>>()(root));

    public static (float X, float Z, float Step, float[] Heights, byte[] Layers, byte[] Weights)[] Terrain(string root, string key, Action<int,string,float[],int[]> emit) =>
        Invoke("Bf3.Ground", method => method.CreateDelegate<Func<string, string, Action<int,string,float[],int[]>, (float, float, float, float[], byte[], byte[])[]>>()(root, key, emit));

    static T Invoke<T>(string name, Func<MethodInfo, T> action)
    {
        var context = new ScannerContext();
        try
        {
            var scan = context.LoadFromAssemblyName(new AssemblyName("Runtime")).GetType(name, true);
            return action(scan.GetMethod("Read"));
        }
        finally { context.Unload(); }
    }
}
