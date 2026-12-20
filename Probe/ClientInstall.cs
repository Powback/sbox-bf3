using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

static class ClientInstall
{
    public static int Run(string[] args)
    {
        try
        {
            if (args.Length > 2) throw new ArgumentException("Usage: install [s&box folder]");
            string steam = OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/Steam");
            string game = Path.GetFullPath(args.Length == 2 ? args[1] :
                Environment.GetEnvironmentVariable("SBOX_ROOT") ?? Path.Combine(steam,"steamapps/common/sbox"));
            string managed = Path.Combine(game,"bin/managed");
            if (!File.Exists(Path.Combine(managed,"Sandbox.Mounting.dll")) || !Directory.Exists(Path.Combine(game,"mounts")))
                throw new DirectoryNotFoundException($"Expected an s&box installation at {game}. Pass its folder after install.");
            if (!File.Exists("Mount/bf3.sbproj")) throw new IOException("Run from the project root.");
            var runtime = Directory.GetDirectories(Path.Combine(game,"bin/dotnet/shared/Microsoft.NETCore.App"),"11.*")
                .OrderByDescending(p=>Version.Parse(Path.GetFileName(p).Split('-')[0])).FirstOrDefault()
                ?? throw new DirectoryNotFoundException("The installed s&box .NET 11 runtime was not found.");
            string output = Directory.CreateDirectory(".artifacts/client").FullName;
            const string dll = "package.local.bf3.dll";
            string generated = Path.Combine(output,"LocalIndex.cs");
            using (var writer = File.CreateText(generated))
            {
                writer.WriteLine("[assembly: System.Reflection.AssemblyMetadata(\"Ident\", \"local.bf3\")]");
                writer.WriteLine("namespace Bf3; internal static class LocalIndex {");
                foreach (string key in new[] { "catalog", "bindings" })
                {
                    string content = File.ReadAllText($"Mount/Assets/bf3_index/{key}.txt");
                    if (string.IsNullOrWhiteSpace(content)) throw new InvalidDataException($"Empty {key}. Run setup first.");
                    writer.WriteLine($"internal const string {key} = @\"{content.Replace("\"", "\"\"")}\";");
                }
                writer.WriteLine("}");
            }
            var references = new List<MetadataReference>();
            foreach (var file in Directory.EnumerateFiles(runtime,"*.dll"))
            {
                string name = Path.GetFileName(file);
                if (name.Contains("Native",StringComparison.OrdinalIgnoreCase)) continue;
                if (name.StartsWith("System.") || name.StartsWith("Microsoft.") || name is "netstandard.dll" or "mscorlib.dll")
                    references.Add(MetadataReference.CreateFromFile(file));
            }
            foreach (string name in new[] { "Sandbox.Mounting","Sandbox.System","Sandbox.Graphics","Sandbox.Engine",
                "Sandbox.Filesystem","Sandbox.Rendering","Sandbox.UI","Sandbox.Layout","Zio" })
                references.Add(MetadataReference.CreateFromFile(Path.Combine(managed,name+".dll")));
            var options = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["BF3_CLIENT"]);
            var sources = Directory.GetFiles("Mount/Code","*.cs").Append(generated)
                .Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), options, path));
            var build = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(dll), sources, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
            var result = build.Emit(Path.Combine(output,dll));
            foreach (var diagnostic in result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
                Console.Error.WriteLine(diagnostic);
            if (!result.Success) return 1;
            string folder = Directory.CreateDirectory(Path.Combine(game,"mounts","BF3")).FullName;
            string destination = Path.Combine(folder,dll);
            File.Copy(Path.Combine(output,dll),destination+".tmp",true);
            File.Move(destination+".tmp",destination,true);
            Console.WriteLine($"Installed {destination}. Restart s&box and enable Battlefield 3 in Mounts.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine($"Client installation failed: {ex.Message}"); return 1; }
    }
}
