using System;
using Terraria;
using TerrariaModder.Core.Assets;

AssetSystem.Initialize(null);
foreach (string station in new[] { null, "WorkBenches", "MissingStation", "-1", "32", "31" })
    AssetSystem.RegisterRecipe(new RecipeDefinition {
        Result = "ClayBlock", Ingredients = { ["DirtBlock"] = 7 }, Station = station
    });

if (args.Length == 1 && args[0] == "stations")
    RecipeRegistrar.ApplyPatches();
else
{
    AssetSystem.ApplyPatches();
    AssetSystem.ApplyPatches();
}
Console.WriteLine($"Recipe patches: {HarmonyLib.Harmony.Count}, save patches: {Save.Count}");
if (HarmonyLib.Harmony.Count != 1 || Save.Count != 0) return 1;
HarmonyLib.Harmony.AfterSetup();
Console.WriteLine($"Added {Recipe.numRecipes}/6");
if (Recipe.numRecipes != 3) return 1;
int i = 0;
foreach (int tile in new[] { -1, 18, 31 })
{
    var recipe = Terraria.Main.recipe[i++];
    if (recipe.requiredTile != tile || recipe.createItem.type != 2 ||
        recipe.createItem.stack != 1 || recipe.requiredItem[0].type != 1 ||
        recipe.requiredItem[0].stack != 7 || (tile >= 0 && !Recipe.TileUsedInRecipes[tile])) return 1;
}
return 0;
