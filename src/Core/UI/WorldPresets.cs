using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.UI.Elements;
using Terraria.GameContent.UI.States;
using Terraria.IO;
using Terraria.Localization;
using Terraria.UI;
using TerrariaModder.Core.Logging;
using TerrariaModder.Core.Manifest;

namespace TerrariaModder.Core.UI
{
    // One client entry for all installed templates, independent of code mod selection.
    internal static class WorldPresets
    {
        private static string _root;
        private static ILogger _log;
        private static volatile WorldFileData _importing;

        internal static string Text(string en, string zh) =>
            Language.ActiveCulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? zh : en;

        internal static string Title => Text("World Presets", "预制世界");

        internal static void Install(ILogger log)
        {
            _root = Environment.GetEnvironmentVariable("TERRARIAMODDER_WORLDPACKS");
            _log = log;
            try
            {
                if (!WorldPresetLibrary.Files(_root).Any()) return;
                var patch = new Harmony("com.terrariamodder.worldpresets");
                patch.Patch(AccessTools.Method(typeof(WorldFile), nameof(WorldFile.LoadWorld), Type.EmptyTypes),
                    postfix: new HarmonyMethod(typeof(WorldPresets), nameof(AssignMapId)));
                patch.Patch(AccessTools.Method(typeof(UIWorldSelect), nameof(UIWorldSelect.OnInitialize)),
                    postfix: new HarmonyMethod(typeof(WorldPresets), nameof(Attach)));
            }
            catch (Exception e)
            {
                log.Error("Could not enable world presets", e);
            }
        }

        private static void Attach(UIWorldSelect __instance)
        {
            var back = AccessTools.Field(typeof(UIWorldSelect), "_backPanel")?.GetValue(__instance) as UIElement;
            var create = AccessTools.Field(typeof(UIWorldSelect), "_newPanel")?.GetValue(__instance) as UIElement;
            if (back?.Parent == null || create == null) return;

            var entry = Button(Title, .57f, () => Main.MenuUI.SetState(new PresetPage()));
            entry.CopyStyle(back);
            entry.HAlign = .5f;
            entry.Width.Set(-8, .40f);
            back.Width.Set(-8, .30f);
            create.Width.Set(-8, .30f);
            back.Parent.Append(entry);
            LanguageManager.Instance.OnLanguageChanged += _ => entry.SetText(Title);
        }

        internal static UITextPanel<string> Button(string text, float scale, Action click)
        {
            var button = new UITextPanel<string>(text, scale, true);
            button.Height.Set(50, 0);
            button.SetPadding(5);
            button.PaddingTop = 14;
            button.PaddingBottom = 0;
            button.OnLeftClick += (e, sender) => { if (e.Target == sender) click(); };
            button.OnMouseOver += (e, sender) => button.BackgroundColor = new Color(73, 94, 171);
            button.OnMouseOut += (e, sender) => button.BackgroundColor = new Color(63, 82, 151) * .7f;
            return button;
        }

        internal static void Populate(UIList list)
        {
            try
            {
                foreach (var file in WorldPresetLibrary.Files(_root))
                {
                    var data = WorldFile.GetAllMetadata(file, false);
                    if (data.IsValid) list.Add(new PresetItem(file, data));
                    else _log.Warn("Unreadable world preset: " + file);
                }
            }
            catch (Exception e)
            {
                _log.Error("Could not read world presets", e);
            }
        }

        internal static string FreeName(string name) =>
            WorldPresetLibrary.FreeName(name, Main.WorldList.Select(w => w.Name));

        internal static void Create(string file, string name)
        {
            // CopyToLocal changes its receiver's path. Always start from the template.
            var copy = WorldFile.GetAllMetadata(file, false);
            try
            {
                if (!copy.IsValid) throw new InvalidDataException(file);
                Main.menuMode = 10;
                _importing = copy;
                copy.CopyToLocal(FreeName(name), Main.GoToWorldSelect);
            }
            catch (Exception e)
            {
                _importing = null;
                _log.Error("Could not import world preset", e);
                Main.menuMode = 888;
                Main.MenuUI.SetState(new PresetPage(true));
            }
        }

        // CopyToLocal loads, renames and resaves the world on a worker thread.
        // Only this new copy needs its own map identity. A normal load keeps its GUID.
        private static void AssignMapId()
        {
            var copy = _importing;
            if (copy == null || !ReferenceEquals(copy, Main.ActiveWorldFileData)) return;
            _importing = null;
            if (!WorldGen.loadFailed) copy.UniqueId = Guid.NewGuid();
        }
    }

    internal sealed class PresetPage : UIState, IHaveBackButtonCommand
    {
        private readonly bool _failed;

        public PresetPage(bool failed = false) { _failed = failed; }

        public override void OnInitialize()
        {
            var frame = new UIElement { HAlign = .5f };
            frame.Width.Set(0, .84f);
            frame.MaxWidth.Set(720, 0);
            frame.Top.Set(220, 0);
            frame.Height.Set(-220, 1);
            Append(frame);

            var panel = new UIPanel { BackgroundColor = new Color(33, 43, 79) * .84f };
            panel.Width.Set(0, 1);
            panel.Height.Set(-110, 1);
            panel.SetPadding(15);
            frame.Append(panel);
            var header = new UITextPanel<string>(WorldPresets.Title, .8f, true)
            {
                HAlign = .5f, BackgroundColor = new Color(73, 94, 171)
            };
            header.Top.Set(-40, 0);
            header.SetPadding(15);
            frame.Append(header);

            var list = new UIList { ListPadding = 9f, ManualSortMethod = rows => { } };
            list.Width.Set(0, 1);
            list.Height.Set(-55, 1);
            list.Top.Set(51, 0);
            panel.Append(list);
            WorldPresets.Populate(list);
            var scroll = new UIScrollbar { HAlign = 1f };
            scroll.Height.Set(-55, 1);
            scroll.Top.Set(51, 0);
            panel.Append(scroll);
            list.Width.Set(-25, 1);
            list.SetScrollbar(scroll);

            string message = _failed ? WorldPresets.Text("Could not create the world.", "无法创建世界。")
                : list.Count == 0 ? WorldPresets.Text("No readable world presets.", "没有可读取的预制世界。")
                : WorldPresets.Text("Create a new world. Existing worlds keep their progress.", "创建一个新世界。已有世界的进度会保留。");
            var info = new UIText(message, .95f) { HAlign = .5f, TextColor = new Color(190, 217, 255) };
            info.Top.Set(14, 0);
            panel.Append(info);
            var back = WorldPresets.Button(WorldPresets.Text("Back", "返回"), .7f, HandleBackButtonUsage);
            back.HAlign = .5f;
            back.VAlign = 1;
            back.Top.Set(-45, 0);
            back.Width.Set(0, .5f);
            frame.Append(back);
        }

        public void HandleBackButtonUsage() => Main.GoToWorldSelect();
    }

    internal sealed class PresetItem : AWorldListItem
    {
        public readonly string Pack;

        public PresetItem(string path, WorldFileData metadata)
        {
            _data = metadata;
            Pack = new DirectoryInfo(Path.GetDirectoryName(path)).Name;
            Height.Set(102, 0);
            Width.Set(0, 1);
            SetPadding(9);
            BorderColor = new Color(89, 116, 213) * .8f;
            var icon = GetIconElement();
            icon.Left.Set(4, 0);
            icon.VAlign = .5f;
            Append(icon);

            var kind = metadata.SkyblockWorld ? WorldPresets.Text("Skyblock", "空岛")
                : metadata.HasCrimson ? WorldPresets.Text("Crimson", "猩红之地") : WorldPresets.Text("Corruption", "腐化之地");
            Line(metadata.Name, 6, 1.15f, new Color(255, 234, 164));
            Line($"{metadata.WorldSizeName}   /   {kind}   /   {metadata.WorldSizeX} x {metadata.WorldSizeY}", 37, .88f, Color.White);
            Line(WorldPresets.Text("Pack: ", "来源：") + Pack + WorldPresets.Text("    Seed: ", "    种子：") + metadata.SeedText,
                61, .81f, new Color(183, 215, 255));

            var create = WorldPresets.Button(WorldPresets.Text("Create World", "创建世界"), .49f, () =>
            {
                Main.clrInput();
                Main.MenuUI.SetState(new UIVirtualKeyboard(WorldPresets.Text("Name this world", "为世界命名"),
                    WorldPresets.FreeName(metadata.Name), name => WorldPresets.Create(path, name),
                    () => Main.MenuUI.SetState(new PresetPage()), 0, false, WorldPresetLibrary.NameLength));
            });
            create.Width.Set(192, 0);
            create.HAlign = 1;
            create.VAlign = .5f;
            create.Left.Set(-6, 0);
            Append(create);
        }

        private void Line(string text, float top, float scale, Color color)
        {
            var label = new UIText(text, scale) { TextColor = color, TextOriginX = 0, DynamicallyScaleDownToWidth = true };
            label.Width.Set(-300, 1);
            label.Left.Set(90, 0);
            label.Top.Set(top, 0);
            Append(label);
        }
    }
}
