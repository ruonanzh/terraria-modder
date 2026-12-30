using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TerrariaModder.Core.Manifest
{
    internal static class WorldPresetLibrary
    {
        // Installed templates live in WorldPacks/<project>/<world-id>.wld.
        // Do not follow links or expose the installer's temporary directories.
        public static IEnumerable<string> Files(string root)
        {
            if (!Directory.Exists(root) || !Plain(root)) yield break;
            foreach (var dir in Directory.GetDirectories(root).OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!Plain(dir)) continue;
                foreach (var file in Directory.GetFiles(dir, "*.wld").OrderBy(p => p, StringComparer.Ordinal))
                    if (Plain(file)) yield return file;
            }
        }

        private static bool Plain(string path) =>
            !Path.GetFileName(path).StartsWith(".") && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

        public const int NameLength = 27; // The native world import keyboard limit.

        public static string FreeName(string proposed, IEnumerable<string> names)
        {
            var used = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            var stem = proposed.Trim();
            var name = stem;
            for (int n = 2; used.Contains(name); n++)
            {
                var suffix = " (" + n + ")";
                int length = Math.Min(stem.Length, NameLength - suffix.Length);
                if (length > 0 && char.IsHighSurrogate(stem[length - 1])) length--;
                name = stem.Substring(0, length).TrimEnd() + suffix;
            }
            return name;
        }
    }
}
