using Editor;
using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

namespace Bf3;

// The source mount shadows the installed BF3 package in its own editor project.
// Reuse the scanner embedded by the local build without locking its output file.
public static class ArchiveReader
{
    static Type connected;

    static Task refresh;
    static DateTime scannerVersion;
    static string ScannerFile => Path.Combine(Sandbox.Project.Current.GetRootPath(), "..", ".artifacts", "native", "package.local.bf3.dll");

    internal static Task Ready()
    {
        // A rebuilt scanner can change the index format without changing
        // the source mount type. Check once per map open, outside the frame loop.
        if (refresh?.IsCompleted != false && scannerVersion != File.GetLastWriteTimeUtc(ScannerFile))
            connected = null;
        Connect();
        return refresh ?? Task.CompletedTask;
    }

    [EditorEvent.Frame]
    public static void Connect()
    {
        if (Sandbox.Mounting.Directory.Get("bf3") is not Bf3Mount mount || !mount.IsInstalled || connected == mount.GetType()) return;
        connected = mount.GetType();
        refresh = Refresh(mount);
    }

    static async Task Refresh(Bf3Mount mount)
    {
        try
        {
            var file = ScannerFile;
            if (!File.Exists(file)) return;
            var version = File.GetLastWriteTimeUtc(file);
            var package = Assembly.Load(File.ReadAllBytes(file));
            var read = package.GetType("Bf3.ArchiveCache",true).GetMethod("Read");
            var terrain = package.GetType("Bf3.ScannerContext",true).GetMethod("Terrain");
            var setup = mount.GetType().GetMethod("SetEditorReader");
            if (setup == null)
            {
                Log.Warning($"BF3 awaiting source mount update: {connected.Assembly.FullName}");
                return;
            }
            // MountContext is stack-only. Finish the slow initial scan before asking
            // the editor to synchronously register resources from the cache.
            var root = mount.EditorRoot;
            var scan = read.CreateDelegate<Func<string,Action<string>,string[]>>();
            var rows = await System.Threading.Tasks.Task.Run(() => scan(root, message => Log.Info(message)));
            if (Sandbox.Mounting.Directory.Get("bf3") != mount) return;
            Func<string,Action<string>,string[]> index = (path,log) =>
            {
                var first = rows;
                rows = null;
                return first != null && root == path ? first : scan(path,log);
            };
            setup.Invoke(null,new object[] { index, terrain.CreateDelegate(setup.GetParameters()[1].ParameterType) });
            scannerVersion = version;
            Log.Info("BF3 connected the local archive reader.");
            if (mount.IsMounted) await EditorUtility.Mounting.Refresh("bf3");
        }
        catch (Exception ex) { Log.Warning($"BF3 editor archive reader: {ex.Message}"); }
    }
}
