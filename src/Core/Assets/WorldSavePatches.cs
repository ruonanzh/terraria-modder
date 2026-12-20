using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Terraria;
using Terraria.IO;
using TerrariaModder.Core.IO;
using TerrariaModder.Core.Logging;

namespace TerrariaModder.Core.Assets
{
    /// <summary>
    /// Save interception for world files.
    ///
    /// SaveAndQuit signals unload before the last write. Keep world-owned records
    /// until a new load starts. The sidecar is stored beside the .wld.
    /// </summary>
    internal static class WorldSavePatches
    {
        private static Harmony _harmony;
        private static ILogger _log;
        private static bool _applied;
        private static bool _worldItemsInjected;
        private static string _loadedWorld;
        [ThreadStatic] private static WorldSaveTransaction _transaction;

        // Capture the actual slot arrays. Restoring through Main.chest after a
        // transition could put the previous world's items into the new world.
        [ThreadStatic] private static List<(Item[] Slots, int Slot, Item Original)> _extractedItems;

        // Items from unloaded mods — preserved across save/load cycles (H2)
        private static List<ModdataFile.ItemEntry> _preservedItems = new List<ModdataFile.ItemEntry>();

        public static void Initialize(ILogger logger)
        {
            _log = logger;
            _harmony = new Harmony("com.terrariamodder.assets.v3.worldsave");
        }

        public static void ApplyPatches()
        {
            if (_applied) return;

            try
            {
                PatchSaveWorld();
                PatchLoadWorld();
                _applied = true;
                _log?.Info("[WorldSavePatches] Applied successfully");
            }
            catch (Exception ex)
            {
                _log?.Error($"[WorldSavePatches] Failed: {ex.Message}");
            }
        }

        private static void PatchSaveWorld()
        {
            var worldFileType = typeof(Terraria.IO.WorldFile);
            // Run inside the game's world I/O lock. Skipped autosaves never enter this method.
            var saveMethod = worldFileType.GetMethod("InternalSaveWorld",
                BindingFlags.NonPublic | BindingFlags.Static, null,
                new[] { typeof(bool), typeof(bool), typeof(bool) }, null)
                ?? worldFileType.GetMethod("SaveWorld",
                    BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(bool), typeof(bool), typeof(bool) }, null);

            if (saveMethod == null)
                saveMethod = worldFileType.GetMethod("SaveWorld",
                    BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(bool), typeof(bool) }, null);

            if (saveMethod == null)
                saveMethod = worldFileType.GetMethod("SaveWorld",
                    BindingFlags.Public | BindingFlags.Static, null,
                    Type.EmptyTypes, null);

            if (saveMethod == null)
            {
                _log?.Warn("[WorldSavePatches] WorldFile.SaveWorld not found");
                return;
            }

            _harmony.Patch(saveMethod,
                prefix: new HarmonyMethod(typeof(WorldSavePatches), nameof(SaveWorld_Prefix)),
                postfix: new HarmonyMethod(typeof(WorldSavePatches), nameof(SaveWorld_Postfix)),
                finalizer: new HarmonyMethod(typeof(WorldSavePatches), nameof(SaveWorld_Finalizer)));
        }

        private static void PatchLoadWorld()
        {
            var worldFileType = typeof(Terraria.IO.WorldFile);
            var loadMethod = worldFileType.GetMethod("LoadWorld",
                BindingFlags.Public | BindingFlags.Static, null,
                Type.EmptyTypes, null);

            if (loadMethod == null)
            {
                _log?.Warn("[WorldSavePatches] WorldFile.LoadWorld() not found");
                return;
            }

            _harmony.Patch(loadMethod,
                prefix: new HarmonyMethod(typeof(WorldSavePatches), nameof(LoadWorld_Prefix)),
                postfix: new HarmonyMethod(typeof(WorldSavePatches), nameof(LoadWorld_Postfix)));
        }

        // ── Save prefix: extract custom items from chests ──

        private static void SaveWorld_Prefix()
        {
            _transaction = null;
            _extractedItems = new List<(Item[], int, Item)>();

            try
            {
                var customItems = new List<ModdataFile.ItemEntry>();

                // Scan all world chests
                for (int c = 0; c < Main.maxChests; c++)
                {
                    var chest = Main.chest[c];
                    if (chest?.item == null) continue;

                    for (int s = 0; s < chest.item.Length; s++)
                    {
                        var item = chest.item[s];
                        if (item == null || item.IsAir) continue;

                        // Custom items (any slot) — extract to prevent vanilla save corruption
                        if (item.type >= ItemRegistry.VanillaItemCount)
                        {
                            string fullId = ItemRegistry.GetFullId(item.type);
                            if (fullId == null)
                            {
                                throw new InvalidDataException($"Unregistered item {item.type} in chest_{c}[{s}]");
                            }

                            customItems.Add(new ModdataFile.ItemEntry
                            {
                                Location = $"chest_{c}",
                                Slot = s,
                                ItemId = fullId,
                                Stack = item.stack,
                                Prefix = item.prefix,
                                Favorited = false
                            });
                            _extractedItems.Add((chest.item, s, item));
                        }
                    }
                }

                string worldPath = GetCurrentWorldPath();
                if (string.IsNullOrEmpty(worldPath))
                    throw new IOException("Cannot identify the world being saved");
                if (!string.Equals(worldPath, _loadedWorld, StringComparison.Ordinal))
                {
                    // Vanilla can create a new world before its first LoadWorld.
                    if (customItems.Count == 0) return;
                    throw new IOException("World changed before its custom items were loaded");
                }
                customItems.AddRange(PendingItemStore.GetWorldModdataEntries());

                _transaction = WorldSaveTransaction.Begin(worldPath, customItems, _preservedItems);

                // Replace extracted items with air so vanilla save doesn't see them
                foreach (var entry in _extractedItems)
                    entry.Slots[entry.Slot] = new Item();
                _log?.Info($"[WorldSavePatches] Extracted {customItems.Count} items from chests" +
                    (_preservedItems.Count > 0 ? $" ({_preservedItems.Count} preserved from unloaded mods)" : ""));
            }
            catch (Exception ex)
            {
                _log?.Error($"[WorldSavePatches] Prefix error: {ex.Message}");
                RestoreExtracted();
                throw;
            }
        }

        // ── Save postfix: restore items ──

        private static void SaveWorld_Postfix()
        {
            RestoreExtracted();
            _transaction?.Finish();
            _transaction = null;
        }

        private static Exception SaveWorld_Finalizer(Exception __exception)
        {
            RestoreExtracted();
            _transaction = null;
            return __exception;
        }

        private static void RestoreExtracted()
        {
            if (_extractedItems == null) return;
            foreach (var entry in _extractedItems)
                entry.Slots[entry.Slot] = entry.Original;
            _extractedItems = null;
        }

        // ── Load postfix: inject items into chests ──

        private static void LoadWorld_Prefix()
        {
            _worldItemsInjected = false;
            _loadedWorld = null;
            _preservedItems.Clear();
            PendingItemStore.ClearWorld();
        }

        private static void LoadWorld_Postfix()
        {
            if (WorldGen.loadFailed) return;
            if (_worldItemsInjected)
            {
                _log?.Debug("[WorldSavePatches] Skipping duplicate injection — items already injected for this world load");
                return;
            }

            try
            {
                string worldPath = GetCurrentWorldPath();
                if (worldPath == null) { _worldItemsInjected = true; return; }
                if (_loadedWorld != worldPath) LoadWorld_Prefix();
                WorldSaveTransaction.Recover(worldPath);

                // H3: One-time migration from legacy sidecar
                string v2Path = ModdataFile.GetWorldModdataPath(worldPath);
                string v1Path = ModdataFile.GetLegacyWorldModdataPath(worldPath);
                if (v2Path != null && v1Path != null)
                    ModdataFile.MigrateIfNeeded(v2Path, v1Path);

                if (v2Path == null) { _worldItemsInjected = true; return; }

                // Get loaded mod IDs
                var loadedModIds = new HashSet<string>(
                    ItemRegistry.AllIds.Select(id =>
                    {
                        int c = id.IndexOf(':');
                        return c > 0 ? id.Substring(0, c) : null;
                    }).Where(m => m != null),
                    StringComparer.OrdinalIgnoreCase);

                var items = ModdataFile.Read(v2Path, loadedModIds, out var preserved);
                _preservedItems = preserved ?? new List<ModdataFile.ItemEntry>();
                _loadedWorld = worldPath;

                if (_preservedItems.Count > 0)
                    _log?.Info($"[WorldSavePatches] Preserving {_preservedItems.Count} item(s) from unloaded mod(s)");

                if (items.Count == 0) { _worldItemsInjected = true; return; }

                int injected = 0, skipped = 0;

                foreach (var entry in items)
                {
                    try
                    {
                        // Pending world items from previous session — re-add to store
                        if (entry.Location == "pending_world")
                        {
                            int rt = ItemRegistry.GetRuntimeType(entry.ItemId);
                            if (rt >= 0)
                            {
                                PendingItemStore.AddWorldItem(new PendingItemStore.PendingItem
                                {
                                    ItemId = entry.ItemId,
                                    RuntimeType = rt,
                                    Stack = entry.Stack,
                                    Prefix = entry.Prefix,
                                    Favorited = false
                                });
                            }
                            else _preservedItems.Add(entry);
                            skipped++;
                            continue;
                        }

                        // Parse chest index from location "chest_N"
                        if (!entry.Location.StartsWith("chest_")) { skipped++; continue; }
                        if (!int.TryParse(entry.Location.Substring(6), out int chestIdx)) { skipped++; continue; }
                        if (chestIdx < 0 || chestIdx >= Main.maxChests || Main.chest[chestIdx]?.item == null) { skipped++; continue; }

                        int runtimeType;
                        bool isVanillaOverflow = entry.ItemId.StartsWith("vanilla:");

                        if (isVanillaOverflow)
                        {
                            // Vanilla overflow item: "vanilla:{typeId}"
                            if (!int.TryParse(entry.ItemId.Substring(8), out runtimeType) || runtimeType <= 0)
                            { skipped++; continue; }
                        }
                        else
                        {
                            runtimeType = ItemRegistry.GetRuntimeType(entry.ItemId);
                            if (runtimeType < 0) { _preservedItems.Add(entry); skipped++; continue; }

                            // Log alias resolution
                            string resolvedId = ItemRegistry.GetFullId(runtimeType);
                            if (resolvedId != null && !string.Equals(resolvedId, entry.ItemId, StringComparison.OrdinalIgnoreCase))
                                _log?.Info($"[Moddata] Resolved alias \"{entry.ItemId}\" → \"{resolvedId}\"");
                        }

                        var item = new Item();
                        item.SetDefaults(runtimeType);
                        item.stack = entry.Stack;
                        item.prefix = (byte)entry.Prefix;
                        if (entry.Prefix > 0) item.Prefix(entry.Prefix);

                        var chest = Main.chest[chestIdx];
                        if (entry.Slot >= 0 && entry.Slot < chest.item.Length &&
                            (chest.item[entry.Slot] == null || chest.item[entry.Slot].IsAir))
                        {
                            chest.item[entry.Slot] = item;
                            injected++;
                        }
                        else
                        {
                            // Find empty slot in same chest
                            bool placed = false;
                            for (int s = 0; s < chest.item.Length; s++)
                            {
                                if (chest.item[s] == null || chest.item[s].IsAir)
                                {
                                    chest.item[s] = item;
                                    injected++;
                                    placed = true;
                                    break;
                                }
                            }
                            if (!placed)
                            {
                                _log?.Info($"[WorldSavePatches] No slot for {entry.ItemId} in chest {chestIdx} — added to pending items");
                                PendingItemStore.AddWorldItem(new PendingItemStore.PendingItem
                                {
                                    ItemId = entry.ItemId,
                                    RuntimeType = runtimeType,
                                    Stack = entry.Stack,
                                    Prefix = entry.Prefix,
                                    Favorited = false
                                });
                                skipped++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _log?.Error($"[WorldSavePatches] Failed to inject {entry.ItemId}: {ex.Message}");
                        skipped++;
                    }
                }

                _log?.Info($"[WorldSavePatches] Injected {injected} items into chests, skipped {skipped}");
                _worldItemsInjected = true;
            }
            catch (Exception ex)
            {
                _log?.Error($"[WorldSavePatches] Load postfix error: {ex.Message}");
            }
        }

        /// <summary>
        /// Re-inject custom items from world sidecar if they're missing from chests.
        /// Called from OnWorldLoad events as a safety net — on the H&P server, LoadWorld runs
        /// before Harmony patches are applied, so LoadWorld_Postfix never fires. This method
        /// provides the same injection, callable at any time after world load.
        /// Idempotent: guarded by _worldItemsInjected flag to prevent duplicate injection.
        /// </summary>
        public static void EnsureWorldItemsInjected()
        {
            LoadWorld_Postfix();
        }

        /// <summary>
        /// Reset world load injection state. Must be called on every world exit
        /// (singleplayer SaveAndQuit AND multiplayer disconnect) so the next world
        /// load can inject items fresh.
        /// </summary>
        public static void OnWorldUnload()
        {
            _worldItemsInjected = false;
            // LoadWorld_Prefix clears pending and disabled items after the last save.
        }

        // ── Helpers ──

        private static string GetCurrentWorldPath()
        {
            try
            {
                // Try Main.ActiveWorldFileData.Path
                var worldFileData = Main.ActiveWorldFileData;
                if (worldFileData != null)
                {
                    var pathProp = worldFileData.GetType().GetProperty("Path");
                    if (pathProp != null)
                    {
                        return pathProp.GetValue(worldFileData) as string;
                    }
                }

                // Fallback: Main.worldPathName (getter-only property)
                var worldPathProp = typeof(Main).GetProperty("worldPathName", BindingFlags.Public | BindingFlags.Static);
                return worldPathProp?.GetValue(null) as string;
            }
            catch
            {
                return null;
            }
        }
    }
}
