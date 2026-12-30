using System;
using System.IO;
using System.Linq;
using TerrariaModder.Core.Manifest;
using TerrariaModder.Core.Logging;

var root = Directory.CreateTempSubdirectory();
try
{
    string path = Path.Combine(root.FullName, "ids.json");
    var log = new Log();
    ModSelection Open(bool writable = true) => new ModSelection(path, writable, log);
    var s = Open();
    Check(!s.Contains("a") && s.Toggle("a") && s.Changed && Open().Contains("a"), "first selection");
    Check(!Open(false).Toggle("a") && Open().Contains("a"), "test read only");
    Check(s.Toggle("a") && !s.Changed && File.ReadAllText(path) == "[]", "clear");
    foreach (var bad in new[]{"[\"a\"", "[\"a\",2]", "{\"a\":true}", "[\"a\"] junk"})
    {
        File.WriteAllText(path, bad);
        Check(!Open().Contains("a") && File.ReadAllText(path) == bad, "invalid");
    }
    File.Delete(path);
    Directory.CreateDirectory(path);
    Check(!s.Toggle("a") && !s.Contains("a"), "failed write");
    Directory.Delete(path);
    ModManifest Mod(string id, params string[] deps) => new ModManifest {
        Id = id, FolderPath = Path.Combine(root.FullName, "mods", id), Dependencies = deps.ToList() };
    foreach (var id in new[]{"a","b","c","x","y","z","ok"}) Check(s.Toggle(id), id);
    var a = Mod("a","b");
    var b = Mod("b","c");
    var c = Mod("c");
    var x = Mod("x","y");
    var y = Mod("y","x");
    var z = Mod("z");
    z.IncompatibleWith.Add("c");
    var ok = Mod("ok");
    string Order(params ModManifest[] mods) => string.Join(",", s.Resolve(mods).LoadOrder.Select(m => m.Id));
    Check(Order(a,b,c) == "c,b,a", "load order");
    Check(s.Toggle("c") && Order(a,b,c,ok) == "ok", "disabled transitive");
    Check(s.Toggle("c") && Order(a,b,c) == "c,b,a", "restore");
    Check(Order(a,b,c,c,ok) == "ok", "duplicate");
    Check(Order(x,y,Mod("a","x"),ok) == "ok", "cycle");
    Check(Order(c,z,ok) == "ok", "conflict");
    string packs = Path.Combine(root.FullName, "WorldPacks");
    Check(!WorldPresetLibrary.Files(packs).Any(), "no presets on first launch");
    string Place(string project, string file)
    {
        string next = Path.Combine(packs, project, file);
        Directory.CreateDirectory(Path.GetDirectoryName(next));
        File.WriteAllText(next, "template");
        return next;
    }
    var island = Place("alpha", "island.wld");
    var house = Place("alpha", "house.wld");
    var other = Place("beta", "house.wld");
    Place("alpha", "house.wld.bak");
    Place(".staging", "incomplete.wld");
    Place("alpha", "tmp/unfinished.wld");
    if (!OperatingSystem.IsWindows())
    {
        Directory.CreateSymbolicLink(Path.Combine(packs, "link"), Path.GetDirectoryName(house));
        File.CreateSymbolicLink(Path.Combine(packs, "beta", "external.wld"), house);
    }
    Check(WorldPresetLibrary.Files(packs).SequenceEqual(new[] { house, island, other }), "only direct templates");
    File.Delete(house);
    Check(WorldPresetLibrary.Files(packs).SequenceEqual(new[] { island, other }), "removed template disappears");
    string Name(string proposed, params string[] used) => WorldPresetLibrary.FreeName(proposed, used);
    Check(Name(" Lake ") == "Lake", "display name");
    Check(Name("Lake", "LAKE", "Lake (2)") == "Lake (3)", "repeat import");
    var longName = new string('A', 22) + char.ConvertFromUtf32(0x1F600) + "end";
    Check(Name(longName, longName) == new string('A', 22) + " (2)", "do not split surrogate pair");
    Console.WriteLine("PASS selection and world templates");
}
finally { root.Delete(true); }

static void Check(bool ok, string name) { if (!ok) throw new Exception(name); }
class Log : ILogger
{
    public LogLevel MinLevel {get;set;}
    public string ModId => "test";
    public void Info(string message) {}
    public void Debug(string message) {}
    public void Warn(string message) {}
    public void Error(string message) {}
    public void Error(string message, Exception ex) {}
}
