using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

const string usage = "Usage: ./build-mac.sh --app PATH/Terraria.app [--harmony lib.harmony.2.4.2.nupkg] [--mod DIR]... [--host DIR]";
if (args.Contains("--help"))
{
    Console.WriteLine(usage);
    return 0;
}

try
{
    string? app = null, harmony = null, host = null;
    var mods = new List<string>();
    for (int i = 1; i < args.Length; i += 2)
    {
        if (i + 1 == args.Length) throw new ArgumentException(usage);
        var path = Path.GetFullPath(args[i + 1]);
        switch (args[i])
        {
            case "--app": app = path; break;
            case "--harmony": harmony = path; break;
            case "--host": host = path; break;
            case "--mod": mods.Add(path); break;
            default: throw new ArgumentException(usage);
        }
    }
    if (app == null) throw new ArgumentException(usage);
    var resources = Path.Combine(app, "Contents", "Resources");
    foreach (var file in new[] { "Terraria.exe", "FNA.dll", "mscorlib.dll" })
        if (!File.Exists(Path.Combine(resources, file)))
            throw new FileNotFoundException($"Missing {file} in {resources}");

    var build = Directory.CreateDirectory(Path.Combine(args[0], "build")).FullName;
    var stage = Directory.CreateDirectory(Path.Combine(build, $"mac-{Guid.NewGuid()}")).FullName;
    try
    {
        var core = Path.Combine(stage, "TerrariaModder", "core");
        var deps = Directory.CreateDirectory(Path.Combine(core, "deps")).FullName;
        var patch = Path.Combine(deps, "0Harmony.dll");
        await ExtractHarmony(harmony, patch);

        var refs = Directory.GetFiles(resources, "*.dll")
            .Append(Path.Combine(resources, "Terraria.exe")).Append(patch)
            .Select(file => MetadataReference.CreateFromFile(file)).ToList();

        void Compile(string source, string output, string version, bool exe = false)
        {
            var trees = Files(source).Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: f)).ToList();
            if (trees.Count == 0) throw new InvalidDataException($"No C# sources in {source}");
            var numeric = Version.Parse(version.Split('-', '+')[0]);
            trees.Add(CSharpSyntaxTree.ParseText($"[assembly:System.Reflection.AssemblyVersion(\"{numeric}\")]"));
            var kind = exe ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary;
            var compilation = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(output), trees, refs,
                new CSharpCompilationOptions(kind, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
            using var stream = File.Create(output);
            var result = compilation.Emit(stream);
            if (!result.Success)
                throw new InvalidDataException(string.Join(Environment.NewLine,
                    result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
            Console.WriteLine($"Built {Path.GetRelativePath(stage, output)}");
        }

        var src = Path.Combine(args[0], "src", "Core");
        var project = XDocument.Load(Path.Combine(src, "TerrariaModder.Core.csproj"));
        var dll = Path.Combine(core, "TerrariaModder.Core.dll");
        Compile(src, dll, project.Descendants("Version").Single().Value);
        refs.Add(MetadataReference.CreateFromFile(dll));
        // Match deploy.bat. Core otherwise looks in the legacy Mods/plugins tree.
        File.WriteAllText(Path.Combine(core, "config.json"), JsonSerializer.Serialize(new
        {
            rootFolder = "TerrariaModder",
            coreFolder = "core",
            depsFolder = "core/deps",
            modsFolder = "mods",
            logsFolder = "core/logs",
            logLevel = "info"
        }, new JsonSerializerOptions { WriteIndented = true }));
        Directory.CreateDirectory(Path.Combine(core, "assets"));
        foreach (var png in Directory.GetFiles(Path.Combine(src, "Assets"), "*.png"))
            File.Copy(png, Path.Combine(core, "assets", Path.GetFileName(png)));

        foreach (var mod in mods)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(mod, "manifest.json")));
            string Field(string name) => doc.RootElement.GetProperty(name).GetString()
                ?? throw new InvalidDataException($"Missing {name} in {mod}");
            var id = Field("id");
            var entry = Field("entry_dll");
            if (!Regex.IsMatch(id, @"^[a-z0-9][a-z0-9._-]*\z") ||
                !Regex.IsMatch(entry, @"^[\w.-]+\.dll\z", RegexOptions.IgnoreCase))
                throw new InvalidDataException($"Invalid id or entry_dll in {mod}");
            var target = Path.Combine(stage, "TerrariaModder", "mods", id);
            if (Directory.Exists(target)) throw new InvalidDataException($"Duplicate mod id: {id}");
            Directory.CreateDirectory(target);
            Compile(mod, Path.Combine(target, entry), Field("version"));
            foreach (var file in Files(mod))
            {
                var relative = Path.GetRelativePath(mod, file);
                if (relative != "manifest.json" && !relative.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                var dest = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest);
            }
        }
        host ??= Path.Combine(args[0], "macOS", "Host");
        Compile(host, Path.Combine(stage, "MintLab.exe"), "1.0.0", true);

        var output = Path.Combine(build, "mac");
        if (Directory.Exists(output)) Directory.Delete(output, true);
        Directory.Move(stage, output);
        Console.WriteLine($"Output: {output}");
    }
    finally
    {
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
    }
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static IEnumerable<string> Files(string dir)
{
    foreach (var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
    {
        if (item.Name.StartsWith('.') || item.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
        if (item is DirectoryInfo)
        {
            if (item.Name is "bin" or "obj" or "build") continue;
            foreach (var child in Files(item.FullName)) yield return child;
        }
        else yield return item.FullName;
    }
}

static async Task ExtractHarmony(string? path, string output)
{
    const string url = "https://api.nuget.org/v3-flatcontainer/lib.harmony/2.4.2/lib.harmony.2.4.2.nupkg";
    const string digest = "D64592E53090464559FCE48612C9CA7C8DC73113841376B7AA3455F46FC5D579";
    using var client = new HttpClient();
    var bytes = path == null ? await client.GetByteArrayAsync(url) : await File.ReadAllBytesAsync(path);
    if (Convert.ToHexString(SHA256.HashData(bytes)) != digest)
        throw new InvalidDataException("Unexpected Lib.Harmony 2.4.2 SHA-256");
    using var zip = new ZipArchive(new MemoryStream(bytes));
    zip.GetEntry("lib/net48/0Harmony.dll")!.ExtractToFile(output);
}
