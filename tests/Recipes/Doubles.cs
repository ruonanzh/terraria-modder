using System;
using System.Reflection;

namespace HarmonyLib
{
    class HarmonyMethod
    {
        public Action Callback;
        public HarmonyMethod(Type type, string name) =>
            Callback = type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate<Action>();
    }

    class Harmony
    {
        public static Action AfterSetup;
        public static int Count;
        public Harmony(string id) {}
        public void Patch(MethodInfo original, HarmonyMethod postfix)
        {
            if (original != typeof(Terraria.Recipe).GetMethod("SetupRecipes")) throw new Exception();
            Count++;
            AfterSetup = postfix.Callback;
        }
    }
}

namespace Terraria
{
    namespace ID { class ItemID {} class TileID { public const ushort WorkBenches = 18; } }
    namespace GameContent { class TextureAssets {} }
    class Lang {}
    class Main { public static Recipe[] recipe = new Recipe[Recipe.maxRecipes]; }
    class Item
    {
        public int type, stack;
        public void SetDefaults(int id) => type = id;
    }
    class Recipe
    {
        public record RequiredItemEntry(int Type, int Stack);
        public RequiredItemEntry[] requiredItemQuickLookup;
        public static void SetupRecipes() {}
        public static int numRecipes;
        public const int maxRecipes = 10, maxRequirements = 5;
        public static bool[] TileUsedInRecipes = new bool[32];
        public Item createItem = new();
        public Item[] requiredItem;
        public bool alchemy;
        public int requiredTile = -1;
    }
}

namespace TerrariaModder.Core.Assets
{
    class PluginLoader { public static bool IsDedicatedServer => false; }
    class Stub
    {
        public static void Initialize(params object[] args) {}
        public static void ApplyPatches() {}
        public static void Register(object value) {}
    }
    class Save : Stub
    {
        public static int Count;
        public new static void ApplyPatches() => Count++;
    }
    class PlayerSavePatches : Save {}
    class WorldSavePatches : Save {}
    class ItemRegistry : Stub
    {
        public class Adapter {}
        public static int VanillaItemCount => 3;
        public static int Count => 0;
        public static string[] AllIds => Array.Empty<string>();
        public static int ResolveItemType(string name) => name switch { "DirtBlock" => 1, "ClayBlock" => 2, _ => -1 };
        public static bool Register(string mod, string name, ItemDefinition definition) => false;
        public static void RegisterModFolder(string mod, string path) {}
        public static bool IsCustomItem(int id) => false;
        public static string GetFullId(int id) => null;
        public static int GetRuntimeType(string name) => -1;
        public static ItemDefinition GetDefinition(int type) => null;
    }
    class ContentRegistry : Stub
    {
        public static int TotalCount => 0;
        public static void AssignAllRuntimeTypes() {}
    }
    class ContentTypeDescriptor
    {
        public record NamedField(Type Type, string Name);
        public Type IdClass;
        public int VanillaCount, ExtendedCount;
        public NamedField[] AdditionalFields;
    }
    class TypeExtension { public static int Apply(object log, object descriptor) => throw new Exception(); }
    class TextureLoader : Stub
    {
        public static int InjectAllTextures() => 0;
        public static bool VerifyTextures() => true;
        public static void ReinjectCachedTextures() {}
    }
    class ContentPatches : Stub
    {
        public static void RegisterDrop(object value) {}
        public static void RegisterShopItem(object value) {}
    }
    class PendingItemStore { public static int TotalCount => 0; }
    class PendingItemsUI : Stub { public static void Toggle() {} }
    class LangPatches : Stub { public static void InvalidateCaches() {} }
    class SetDefaultsPatch : Stub { public static void InvalidateMaterialCache() {} }
    class ItemProtectionPatches : Stub {}
    class ItemBehaviorPatches : Stub {}
    class ModdataFile : Stub {}
    class ShimmerRegistry : Stub {}
    class TooltipPatches : Stub {}
    class TooltipRegistry : Stub {}
    class DrawPatches : Stub {}
}
