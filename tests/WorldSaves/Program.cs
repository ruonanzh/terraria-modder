// Run offline with dotnet run --project tests/WorldSaves
using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using Terraria;
using TerrariaModder.Core.Assets;
using Game = Terraria.Main;

internal static class Program
{
    static void Main(string[] args)
    {
        Game.ActiveWorldFileData.UniqueId = Guid.Parse("2ae75c9b-4585-47a3-9c21-74837a159790");
        WorldSavePatches.Initialize(null);
        WorldSavePatches.ApplyPatches();
        if (args is ["--stop-before-postfix", "before" or "after", var root])
        {
            Game.SavePath = root;
            Load("crash-" + args[1]);
            Slots[1] = Slots[39];
            Slots[39] = null;
            Harmony.Hooks["SaveWorld_Prefix"]();
            Check(Slots[1]?.IsAir == true, "expected extraction before interruption");
            if (args[1] == "after") File.AppendAllText(Game.ActiveWorldFileData.Path, " saved");
            // End this process without running either cleanup hook.
            Environment.Exit(42);
        }

        Game.SavePath = Directory.CreateTempSubdirectory("world-tests-").FullName;
        try
        {
            Run("interrupted before vanilla write", () => Interrupt("before", 39));
            Run("interrupted after vanilla write", () => Interrupt("after", 1));
            Run("different world at same path", () => Interrupt("after", 1, replaceWorld: true));
            Run("corrupted journal keeps both originals", () =>
            {
                Load("corrupt", seed: true);
                var original = File.ReadAllBytes(Sidecar);
                Slots[1] = Slots[39];
                Slots[39] = null;
                Harmony.Hooks["SaveWorld_Prefix"]();
                var journal = Sidecar + ".saving";
                var damaged = File.ReadAllBytes(journal);
                damaged[damaged.Length - 1] ^= 1;
                File.WriteAllBytes(journal, damaged);
                Harmony.Finalizer(new IOException("interrupted"));
                File.AppendAllText(Game.ActiveWorldFileData.Path, " changed");
                Load("corrupt");
                Check(Slots.All(i => i == null), "damaged journal replayed");
                Check(File.ReadAllBytes(Sidecar).SequenceEqual(original), "sidecar changed");
                Check(File.ReadAllBytes(journal).SequenceEqual(damaged), "journal changed");
            });
            Run("unload before save", () =>
            {
                Load("disabled", enabled: false, seed: true);
                Check(Slots.All(i => i == null), "disabled item injected");
                Exit();
                VerifyRecord("chest_0", 39);
                Load("disabled");
                Check(Slots[39]?.type == 101 && Slots.Count(i => i != null) == 1, "blade missing or duplicated");
            });
            Run("full chest and disabled pending round trip", () =>
            {
                Load("full", seed: true, full: true);
                Check(Slots.All(i => i.type == 1 && i.stack == 12), "vanilla item replaced");
                CheckPending();
                Exit();
                VerifyRecord("pending_world", 0);
                Load("full", enabled: false);
                Check(PendingItemStore.WorldItems.Count == 0, "disabled item available");
                Exit();
                VerifyRecord("pending_world", 0);
                Load("full");
                CheckPending();
            });
            Run("switch to empty world", () =>
            {
                Load("source", seed: true, full: true);
                CheckPending();
                Exit();
                Load("empty");
                Check(PendingItemStore.WorldItems.Count == 0, "pending crossed worlds");
                Exit();
                Check(!File.Exists(Sidecar), "empty world acquired sidecar");
            });
            Run("disabled records stay in their own world", () =>
            {
                Load("first", seed: true, enabled: false);
                Exit();
                Load("second", enabled: false);
                Exit();
                Check(!File.Exists(Sidecar), "disabled record crossed worlds");
                Load("first");
                VerifyRecord("chest_0", 39);
                Check(Slots[39]?.type == 101, "first world lost blade");
            });
            Run("claim pending item and save twice", () =>
            {
                Load("claim", seed: true, full: true);
                CheckPending();
                var pending = PendingItemStore.WorldItems.Single();
                PendingItemStore.RemoveWorldItem(pending);
                Slots[2] = new Item { type = pending.RuntimeType, stack = pending.Stack, prefix = (byte)pending.Prefix };
                Save();
                Exit();
                VerifyRecord("chest_0", 2);
                Load("claim");
                Check(Slots[2]?.type == 101 && PendingItemStore.WorldItems.Count == 0, "claim duplicated or lost");
            });
            Run("switch after interrupted load", () =>
            {
                Load("old", seed: true, full: true);
                CheckPending();
                WorldSavePatches.OnWorldUnload();
                Select("interrupted");
                Harmony.Hooks["LoadWorld_Prefix"]();
                WorldGen.loadFailed = true;
                Harmony.Hooks["LoadWorld_Postfix"]();
                WorldGen.loadFailed = false;
                Check(PendingItemStore.WorldItems.Count == 0, "pending crossed worlds on failure");
                Load("interrupted");
                Exit();
                Check(!File.Exists(Sidecar), "pending record crossed worlds after failed load");
            });
            Run("vanilla exception restores chest", () =>
            {
                Load("exception", seed: true);
                var blade = Slots[39];
                Harmony.Hooks["SaveWorld_Prefix"]();
                Check(blade != null && Slots[39]?.IsAir == true, "item was not extracted");
                var failure = new IOException("simulated vanilla failure");
                Check(Harmony.Finalizer != null && Harmony.Finalizer(failure) == failure, "exception swallowed or finalizer missing");
                Check(Slots[39] == blade, "exception lost extracted item");
                Exit();
                VerifyRecord("chest_0", 39);
            });
            Run("write error and retry", () =>
            {
                Load("retry", seed: true);
                var original = File.ReadAllBytes(Sidecar);
                var blade = Slots[2] = Slots[39];
                Slots[39] = null;
                string blocked = Sidecar + ".saving";
                Directory.CreateDirectory(blocked);
                Exception error = null;
                try { Harmony.Hooks["SaveWorld_Prefix"](); }
                catch (Exception e) { error = e; }
                Check(error != null, "vanilla save allowed after write error");
                Check(Harmony.Finalizer(error) == error, "write failure swallowed");
                Check(Slots[2] == blade, "write failure lost original reference");
                Check(original.SequenceEqual(File.ReadAllBytes(Sidecar)), "write failure changed previous save");
                Directory.Delete(blocked);
                Save(() => Check(Slots[2]?.IsAir == true, "custom item exposed to vanilla save"));
                Check(Slots[2] == blade, "original reference lost");
                VerifyRecord("chest_0", 2);
            });
        }
        finally
        {
            Directory.Delete(Game.SavePath, recursive: true);
        }

    }
    static Item[] Slots => Game.chest[0].item;
    static string Sidecar => ModdataFile.GetWorldModdataPath(Game.ActiveWorldFileData.Path);

    static void Interrupt(string phase, int expectedSlot, bool replaceWorld = false)
    {
        string name = "crash-" + phase;
        Load(name, seed: true);
        WorldSavePatches.OnWorldUnload();
        var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add("--stop-before-postfix");
        start.ArgumentList.Add(phase);
        start.ArgumentList.Add(Game.SavePath);
        using var child = Process.Start(start);
        child.WaitForExit();
        Check(child.ExitCode == 42, "child did not reach interruption");
        if (replaceWorld)
        {
            var transaction = File.ReadAllBytes(Sidecar + ".saving");
            File.Delete(Sidecar);
            File.WriteAllText(Game.ActiveWorldFileData.Path, "replacement world");
            Game.ActiveWorldFileData.UniqueId = Guid.NewGuid();
            Load(name);
            Check(Slots.All(i => i == null) && !File.Exists(Sidecar), "recovered another world's transaction");
            Check(transaction.SequenceEqual(File.ReadAllBytes(Sidecar + ".saving")), "foreign transaction changed");
            return;
        }
        Load(name);
        VerifyRecord("chest_0", expectedSlot);
        Check(Slots[expectedSlot]?.type == 101 && Slots.Count(i => i != null) == 1, "bad recovery");
    }

    static void Select(string name)
    {
        Game.ActiveWorldFileData.Path = Path.Combine(Game.SavePath, name + ".wld");
        if (!File.Exists(Game.ActiveWorldFileData.Path)) File.WriteAllText(Game.ActiveWorldFileData.Path, name);
        Game.chest[0] = new Chest();
    }

    static void Load(string name, bool enabled = true, bool seed = false, bool full = false)
    {
        Select(name);
        ItemRegistry.Enabled = enabled;
        if (seed)
            Check(ModdataFile.Write(Sidecar, [new() { Location = "chest_0", Slot = 39,
            Stack = 3, Prefix = 7, ItemId = ItemRegistry.Blade }]), "seed failed");
        if (full)
            for (int i = 0; i < Slots.Length; i++) Slots[i] = new Item { type = 1, stack = 12 };
        if (Harmony.Hooks.TryGetValue("LoadWorld_Prefix", out var begin)) begin();
        Harmony.Hooks["LoadWorld_Postfix"]();
        WorldSavePatches.EnsureWorldItemsInjected();
    }

    static void Save(Action during = null)
    {
        Harmony.Hooks["SaveWorld_Prefix"]();
        during?.Invoke();
        File.AppendAllText(Game.ActiveWorldFileData.Path, " saved");
        Harmony.Hooks["SaveWorld_Postfix"]();
        Check(Harmony.Finalizer?.Invoke(null) == null, "success finalizer failed");
    }

    static void Exit()
    {
        WorldSavePatches.OnWorldUnload();
        Save();
    }

    static void VerifyRecord(string location, int slot)
    {
        Check(File.Exists(Sidecar), $"missing {location} file");
        var entries = ModdataFile.Read(Sidecar, ["mint-blade", "marker"], out var preserved);
        Check(entries.Count == 1 && preserved.Count == 0 && entries[0].Location == location &&
            entries[0].Slot == slot && entries[0].ItemId == ItemRegistry.Blade &&
            entries[0].Stack == 3 && entries[0].Prefix == 7, $"incorrect {location} record");
    }

    static void CheckPending()
    {
        Check(PendingItemStore.WorldItems.Single() is
        {
            RuntimeType: 101, Stack: 3, Prefix: 7,
            ItemId: ItemRegistry.Blade
        }, "wrong pending item");
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void Run(string name, Action test)
    {
        try
        {
            test();
            Console.WriteLine($"PASS {name}");
        }
        catch (Exception e)
        {
            Environment.ExitCode = 1;
            Console.Error.WriteLine($"FAIL {name} {e}");
        }
        finally
        {
            WorldGen.loadFailed = false;
            PendingItemStore.ClearWorld();
            WorldSavePatches.OnWorldUnload();
        }
    }
}
