using System;
using System.Collections.Generic;
using System.Reflection;

namespace HarmonyLib
{
    internal class HarmonyMethod(Type owner, string name)
    {
        public MethodInfo Method => owner.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
    }

    internal class Harmony(string id)
    {
        public static readonly Dictionary<string, Action> Hooks = new();
        public static Func<Exception, Exception> Finalizer;
        public void Patch(MethodInfo original, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod finalizer = null)
        {
            if (finalizer != null) Finalizer = finalizer.Method.CreateDelegate<Func<Exception, Exception>>();
            if (prefix != null) Hooks[original.Name.Replace("InternalSaveWorld", "SaveWorld") + "_Prefix"] = prefix.Method.CreateDelegate<Action>();
            if (postfix != null) Hooks[original.Name.Replace("InternalSaveWorld", "SaveWorld") + "_Postfix"] = postfix.Method.CreateDelegate<Action>();
        }
        public override string ToString() => id;
    }
}

namespace Terraria.IO
{
    public class WorldFile
    {
        public static void LoadWorld() { }
        public static void SaveWorld() { }
        private static void InternalSaveWorld(bool cloud, bool reset, bool force) { }
        public Guid UniqueId = Guid.Empty;
        public bool IsCloudSave = false;
        public string Path { get; set; }
    }
}

namespace Terraria
{
    public static class WorldGen { public static bool loadFailed; }
    public class Player { }
    internal static class Main
    {
        public static string SavePath { get; set; }
        public static IO.WorldFile ActiveWorldFileData { get; } = new();
        public static Player LocalPlayer { get; } = new();
        public static Chest[] chest = new Chest[1];
        public static int maxChests => chest.Length;
    }

    internal class Chest
    {
        public Item[] item = new Item[40];
    }

    internal class Item
    {
        public int type, stack;
        public byte prefix;
        public bool IsAir => type == 0 || stack <= 0;
        public void SetDefaults(int value) => type = value;
        public void Prefix(int value) => prefix = (byte)value;
    }
}

namespace TerrariaModder.Core.Assets
{
    internal class PlayerItemSaveState
    {
        public static PlayerItemSaveState For(Terraria.Player player) => throw new InvalidOperationException();
        public List<PendingItemStore.PendingItem> Pending { get; } = new();
    }

    internal static class ItemRegistry
    {
        public const int VanillaItemCount = 100;
        public const string Blade = "mint-blade:blade";
        public static bool Enabled;
        public static string[] AllIds => Enabled ? ["marker:control", Blade] : ["marker:control"];
        public static int GetRuntimeType(string id)
        {
            int i = Array.IndexOf(AllIds, id);
            return i >= 0 ? VanillaItemCount + i : -1;
        }
        public static string GetFullId(int type) => type >= 100 && type < 100 + AllIds.Length ? AllIds[type - 100] : null;
    }
}
