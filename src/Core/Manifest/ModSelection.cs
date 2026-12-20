using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TerrariaModder.Core.IO;
using TerrariaModder.Core.Logging;

namespace TerrariaModder.Core.Manifest
{
    internal sealed class ModSelection
    {
        private readonly string _path;
        private readonly ILogger _log;
        private readonly HashSet<string> _initial = new HashSet<string>();
        private HashSet<string> _next;
        public bool Writable { get; }
        public bool Changed => !_initial.SetEquals(_next);
        public bool Contains(string id) => _next.Contains(id);

        public ModSelection(string path, bool writable, ILogger log)
        {
            Writable = writable;
            _log = log;
            try
            {
                if (string.IsNullOrEmpty(path) || Path.GetFullPath(path) != path)
                    throw new InvalidDataException("Expected an absolute selection path");
                _path = path;
                if (File.Exists(path))
                {
                    foreach (var value in SidecarJson.DeserializeArray(SidecarJson.ReadText(path)))
                    {
                        if (!(value is string id) || !Regex.IsMatch(id, @"^[a-z0-9-]+\z"))
                            throw new InvalidDataException("Invalid selection ID");
                        _initial.Add(id);
                    }
                }
            }
            catch (Exception ex)
            {
                _initial.Clear();
                log.Error("Cannot read selection, starting with Core only", ex);
            }
            _next = new HashSet<string>(_initial);
        }

        public bool Toggle(string id)
        {
            if (!Writable || _path == null) return false;
            var next = new HashSet<string>(_next);
            if (!next.Remove(id)) next.Add(id);
            try
            {
                AtomicFile.WriteText(_path, SidecarJson.Serialize(next.OrderBy(x => x).ToList()), new UTF8Encoding(false));
                _next = next;
                return true;
            }
            catch (Exception ex)
            {
                _log.Error("Cannot save mod selection", ex);
                return false;
            }
        }

        public DependencyResult Resolve(IEnumerable<ModManifest> manifests)
        {
            var selected = new List<ModManifest>();
            foreach (var group in manifests.GroupBy(m => m.Id))
            {
                if (group.Count() > 1)
                    _log.Error($"Duplicate ID {group.Key}: {string.Join(", ", group.Select(m => m.FolderPath))}");
                else if (Contains(group.Key)) selected.Add(group.First());
            }

            var result = new DependencyResolver(_log).Resolve(selected);
            foreach (var pair in result.Incompatibilities.ToArray())
                foreach (var id in pair.Value)
                    if (!result.Incompatibilities.ContainsKey(id))
                        result.Incompatibilities[id] = new List<string> { pair.Key };

            // Required dependencies must have survived resolution earlier in load order.
            var ready = new HashSet<string>();
            foreach (var mod in result.LoadOrder.ToArray())
            {
                var missing = mod.Dependencies.Where(id => !ready.Contains(id)).ToList();
                if (missing.Count != 0)
                {
                    result.MissingDependencies[mod.Id] = missing;
                    _log.Error($"[{mod.Id}] Unavailable dependencies: {string.Join(", ", missing)}");
                }
                else if (!result.Incompatibilities.ContainsKey(mod.Id)) ready.Add(mod.Id);
            }
            result.LoadOrder.RemoveAll(m => !ready.Contains(m.Id));
            return result;
        }
    }
}
