# Recipe-only regression

Run from the repository root with .NET 8.

```sh
dotnet run --project tests/Recipes
dotnet run --project tests/Recipes -- stations
```

The first command initializes the production AssetSystem with zero custom
items, queues six recipes and calls ApplyPatches twice. Expect one recipe
hook and no world or player save hooks. The second command calls the
registrar directly to isolate station handling if hook installation fails.

Both commands invoke the captured SetupRecipes postfix. Expect three recipes
for seven DirtBlock to one ClayBlock, in order: by hand, at WorkBenches and
at the last valid numeric tile ID. An unknown name, -1 and the first ID
past the tile array must be rejected. The Terraria and Harmony doubles use
synthetic IDs and a 32-entry tile array.

In the game, test the standalone recipe with and without an item mod.
Count matching recipes and verify ingredient consumption. Repeat at a
workbench and away from it, then confirm an invalid station gives a warning
and no recipe. These runtime checks require a separate game session.
