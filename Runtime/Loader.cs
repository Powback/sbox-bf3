using System;
using System.Reflection;
using System.Runtime.Loader;
using System.IO;

[assembly: AssemblyMetadata("Ident","local.bf3")]
namespace Bf3;

// Isolate Rime from the engine and release the scanner after registration.
sealed class ScannerContext() : AssemblyLoadContext("BF3 reader", isCollectible: true)
{
    protected override Assembly Load(AssemblyName name)
    {
        using var source = typeof(ScannerContext).Assembly.GetManifestResourceStream(name.Name + ".dll");
        return source == null ? null : LoadFromStream(source);
    }

    public static string[] Read(string root)
    {
        var context = new ScannerContext();
        try
        {
            var scan = context.LoadFromAssemblyName(new AssemblyName("Runtime")).GetType("Bf3.Scan",true);
            var read = scan.GetMethod("Read").CreateDelegate<Func<string,string[]>>();
            return read(root);
        }
        finally { context.Unload(); }
    }
}
