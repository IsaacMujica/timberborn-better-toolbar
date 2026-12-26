using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace TimberbornBetterToolbar
{
    // The player's toolbar layout: hidden buttons, button order per row, favorites and recent tools.
    // Plain C# (no Unity) so it can be tested outside the game. Keys: "g:<tool group id>" for group
    // buttons, "bo:<blueprint name>" for buildings, "plant:<name>" for crops and trees, "t:<tool type>#<n>" for other tools.
    // Saved as tab-separated lines; unknown lines are ignored, so older or newer files still load.
    public sealed class ToolbarLayout
    {
        public const string GroupsContainer = "groups";
        public const string FavoritesContainer = "favorites";
        // Tags of the filters the player creates; the number follows them.
        private const string CustomPrefix = "type:custom";

        private readonly HashSet<string> _hidden = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _order = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly HashSet<string> _mixed = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> _favorites = new List<string>();
        private readonly List<string> _recent = new List<string>();
        // Building key to the player's own type tag, and "group<TAB>tag" to the player's filter name.
        private readonly Dictionary<string, string> _types = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _filterNames = new Dictionary<string, string>(StringComparer.Ordinal);

        public IReadOnlyList<string> Favorites => _favorites;
        public IReadOnlyList<string> Recent => _recent;
        public bool Changed { get; private set; }

        // Quick bar place: docked on the bar at PanelX, or free at (PanelX, PanelY), in screen-panel pixels.
        public bool PanelDocked { get; private set; } = true;
        public float PanelX { get; private set; } = 8;
        public float PanelY { get; private set; }

        public void SetPanel(bool docked, float x, float y)
        {
            if (docked == PanelDocked && Math.Abs(x - PanelX) < 0.5f && (docked || Math.Abs(y - PanelY) < 0.5f)) return;
            PanelDocked = docked;
            PanelX = x;
            PanelY = docked ? 0 : y;
            Changed = true;
        }

        public bool IsHidden(string key) => key != null && _hidden.Contains(key);

        public void SetHidden(string key, bool hidden)
        {
            if (key == null) return;
            if (hidden ? _hidden.Add(key) : _hidden.Remove(key)) Changed = true;
        }

        // Shows every hidden key that starts with prefix (ShowAll clears the filter keys, "f:").
        public void UnhideAll(string prefix)
        {
            if (prefix == null) return;
            if (_hidden.RemoveWhere(key => key.StartsWith(prefix, StringComparison.Ordinal)) > 0) Changed = true;
        }

        public bool IsFavorite(string key) => _favorites.Contains(key);

        public void SetFavorite(string key, bool favorite)
        {
            if (key == null || favorite == IsFavorite(key)) return;
            if (favorite) _favorites.Add(key);
            else _favorites.Remove(key);
            Changed = true;
        }

        public void SetFavoriteOrder(IEnumerable<string> keys)
        {
            var ordered = new List<string>();
            foreach (var key in keys) if (_favorites.Contains(key) && !ordered.Contains(key)) ordered.Add(key);
            foreach (var key in _favorites) if (!ordered.Contains(key)) ordered.Add(key);
            _favorites.Clear();
            _favorites.AddRange(ordered);
            Changed = true;
        }

        // Most recent first, no duplicates, at most max entries.
        public void Touch(string key, int max)
        {
            if (key == null || max <= 0) return;
            if (_recent.Count > 0 && _recent[0] == key) return;
            _recent.Remove(key);
            _recent.Insert(0, key);
            if (_recent.Count > max) _recent.RemoveRange(max, _recent.Count - max);
            Changed = true;
        }

        // Saved keys that are not on the bar now (the other faction's buildings, a mod that is off or being updated)
        // keep their place behind the key they followed.
        public void SetOrder(string container, IEnumerable<string> keys)
        {
            var order = new List<string>(keys);
            if (_order.TryGetValue(container, out var saved))
            {
                var present = new HashSet<string>(order, StringComparer.Ordinal);
                for (int i = 0; i < saved.Count; i++)
                    if (present.Add(saved[i])) order.Insert(i == 0 ? 0 : order.IndexOf(saved[i - 1]) + 1, saved[i]);
            }
            _order[container] = order;
            Changed = true;
        }

        // The button moved to another section: its old place must not call it back.
        public void RemoveFromOrder(string container, string key)
        {
            if (_order.TryGetValue(container, out var saved) && saved.Remove(key)) Changed = true;
        }

        // The container whose saved order holds the key: the current one when it does, else another of these, else null.
        public string SavedContainer(string key, string current, IEnumerable<string> containers) =>
            containers.OrderBy(c => c == current ? 0 : 1).FirstOrDefault(c => _order.TryGetValue(c, out var saved) && saved.Contains(key));

        // Rows where the player put buildings of different mods side by side: they are not sorted by mod any more.
        public bool IsMixed(string container) => _mixed.Contains(container);

        public void SetMixed(string container)
        {
            if (_mixed.Add(container)) Changed = true;
        }

        public void ClearMixed()
        {
            if (_mixed.Count == 0) return;
            _mixed.Clear();
            Changed = true;
        }

        // Decor and Leisure 0.31.1 renamed these buildings (another mod uses the same names).
        private static readonly string[] RenamedBuildings = { "PicnicTable", "FlowerArch", "LogBench", "StoneDam", "StoneLantern", "FerrisWheel", "Chimney", "WallBanner" };

        // Old key and new key of each renamed building in the game. When the old name is in the game too, it is the
        // other mod's building, and what the player saved stays with it.
        public static Dictionary<string, string> BuildingRenames(ICollection<string> keys)
        {
            var renames = new Dictionary<string, string>();
            foreach (var key in keys)
                foreach (var name in RenamedBuildings)
                    if (key.StartsWith("bo:DL" + name + ".", StringComparison.Ordinal))
                    {
                        var old = "bo:" + key.Substring("bo:DL".Length);
                        if (!keys.Contains(old)) renames[old] = key;
                    }
            return renames;
        }

        // A button's older key becomes its new one everywhere. Call it once with every pair; one pair's new key must
        // never be another pair's old key.
        public void Rename(IReadOnlyDictionary<string, string> newKeys)
        {
            bool renamed = false;
            void Apply(List<string> keys)
            {
                for (int i = keys.Count - 1; i >= 0; i--)
                {
                    if (!newKeys.TryGetValue(keys[i], out var key)) continue;
                    if (keys.Contains(key)) keys.RemoveAt(i);
                    else keys[i] = key;
                    renamed = true;
                }
            }
            foreach (var order in _order.Values) Apply(order);
            Apply(_favorites);
            Apply(_recent);
            foreach (var pair in newKeys)
            {
                if (_hidden.Remove(pair.Key)) { _hidden.Add(pair.Value); renamed = true; }
                if (_types.TryGetValue(pair.Key, out var type))
                {
                    _types.Remove(pair.Key);
                    if (!_types.ContainsKey(pair.Value)) _types[pair.Value] = type;
                    renamed = true;
                }
            }
            if (renamed) Changed = true;
        }

        // The player's own type tag for a building (set by dropping it on a filter); null = the stock types.
        public string TypeOf(string itemKey) => itemKey != null && _types.TryGetValue(itemKey, out var tag) ? tag : null;

        // A null or empty tag removes the player's type.
        public void SetType(string itemKey, string tag)
        {
            if (itemKey == null) return;
            if (string.IsNullOrEmpty(tag))
            {
                if (_types.Remove(itemKey)) Changed = true;
            }
            else if (TypeOf(itemKey) != tag)
            {
                _types[itemKey] = tag;
                Changed = true;
            }
        }

        // The player's name for a filter; null = the stock name.
        public string FilterName(string group, string tag) =>
            group != null && tag != null && _filterNames.TryGetValue(NameKey(group, tag), out var name) ? name : null;

        // A blank name removes the player's name. Tabs and line ends become spaces; at most 40 characters.
        public void SetFilterName(string group, string tag, string name)
        {
            if (group == null || tag == null) return;
            var key = NameKey(group, tag);
            var clean = CleanName(name);
            if (clean == null)
            {
                if (_filterNames.Remove(key)) Changed = true;
            }
            else if (!_filterNames.TryGetValue(key, out var old) || old != clean)
            {
                _filterNames[key] = clean;
                Changed = true;
            }
        }

        // Tags of the group's custom filters that have a name, in creation order (custom1, custom2, ... custom10).
        public IEnumerable<string> CustomFilters(string group) =>
            _filterNames.Keys
                .Where(key => key.StartsWith(group + "\t" + CustomPrefix, StringComparison.Ordinal))
                .Select(key => key.Substring(key.IndexOf('\t') + 1))
                .OrderBy(tag => tag.Length).ThenBy(tag => tag, StringComparer.Ordinal)
                .ToList();

        // A new custom filter with the first free number; null when the name is blank.
        public string AddCustomFilter(string group, string name)
        {
            var clean = CleanName(name);
            if (group == null || clean == null) return null;
            int number = 1;
            while (FilterName(group, CustomPrefix + number) != null) number++;
            var tag = CustomPrefix + number;
            SetFilterName(group, tag, clean);
            return tag;
        }

        public void Reset()
        {
            _hidden.Clear();
            _order.Clear();
            _mixed.Clear();
            _favorites.Clear();
            _recent.Clear();
            _types.Clear();
            _filterNames.Clear();
            PanelDocked = true;
            PanelX = 8;
            PanelY = 0;
            Changed = true;
        }

        // Sorts current keys by the saved order. Keys not saved keep their stock place relative to
        // each other and go after the saved ones that come before them in stock order.
        public List<string> Arrange(string container, IReadOnlyList<string> current)
        {
            var result = new List<string>(current);
            if (!_order.TryGetValue(container, out var saved) || saved.Count == 0) return result;
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < saved.Count; i++) rank[saved[i]] = i;
            // Unsaved keys inherit the rank of the closest saved key before them (stable sort).
            var ranks = new double[current.Count];
            double last = -1;
            for (int i = 0; i < current.Count; i++)
            {
                if (rank.TryGetValue(current[i], out var r)) last = r;
                ranks[i] = rank.ContainsKey(current[i]) ? r : last + 0.5;
            }
            var indexes = new List<int>();
            for (int i = 0; i < current.Count; i++) indexes.Add(i);
            indexes.Sort((a, b) => ranks[a] != ranks[b] ? ranks[a].CompareTo(ranks[b]) : a.CompareTo(b));
            result.Clear();
            foreach (var i in indexes) result.Add(current[i]);
            return result;
        }

        public string Serialize()
        {
            var text = new StringBuilder("# Better Toolbar layout v1\n");
            foreach (var key in _hidden) text.Append("hidden\t").Append(key).Append('\n');
            foreach (var pair in _order) text.Append("order\t").Append(pair.Key).Append('\t').Append(string.Join("|", pair.Value)).Append('\n');
            foreach (var key in _mixed) text.Append("mixed\t").Append(key).Append('\n');
            foreach (var key in _favorites) text.Append("favorite\t").Append(key).Append('\n');
            foreach (var key in _recent) text.Append("recent\t").Append(key).Append('\n');
            foreach (var pair in _types) text.Append("type\t").Append(pair.Key).Append('\t').Append(pair.Value).Append('\n');
            foreach (var pair in _filterNames) text.Append("filtername\t").Append(pair.Key).Append('\t').Append(pair.Value).Append('\n');
            text.Append("panel\t").Append(PanelDocked ? "docked" : "free").Append('\t')
                .Append(PanelX.ToString("0.#", CultureInfo.InvariantCulture)).Append('\t')
                .Append(PanelY.ToString("0.#", CultureInfo.InvariantCulture)).Append('\n');
            return text.ToString();
        }

        public static ToolbarLayout Parse(string text)
        {
            var layout = new ToolbarLayout();
            foreach (var raw in (text ?? string.Empty).Split('\n'))
            {
                var parts = raw.TrimEnd('\r').Split('\t');
                if (parts.Length < 2 || parts[1].Length == 0) continue;
                switch (parts[0])
                {
                    case "hidden": layout._hidden.Add(parts[1]); break;
                    case "mixed": layout._mixed.Add(parts[1]); break;
                    case "favorite": if (!layout._favorites.Contains(parts[1])) layout._favorites.Add(parts[1]); break;
                    case "recent": if (!layout._recent.Contains(parts[1])) layout._recent.Add(parts[1]); break;
                    case "type": if (parts.Length >= 3 && parts[2].Length > 0) layout._types[parts[1]] = parts[2]; break;
                    case "filtername":
                        if (parts.Length >= 4 && parts[2].Length > 0 && CleanName(parts[3]) is string name) layout._filterNames[NameKey(parts[1], parts[2])] = name;
                        break;
                    case "panel":
                        if (parts.Length >= 4
                            && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                            && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                        {
                            layout.PanelDocked = parts[1] != "free";
                            layout.PanelX = x;
                            layout.PanelY = layout.PanelDocked ? 0 : y;
                        }
                        break;
                    case "order":
                        if (parts.Length >= 3) layout._order[parts[1]] = new List<string>(parts[2].Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
                        break;
                }
            }
            return layout;
        }

        public static ToolbarLayout Load(string path)
        {
            try
            {
                if (ReadGood(path) is string text) return Parse(text);
                bool lost = File.Exists(path) || File.Exists(path + ".bak");
                if (ReadGood(path + ".bak") is string backup)
                {
                    Log.Warning("Layout file missing or damaged; using the copy of the save before it.");
                    return Parse(backup);
                }
                if (lost) Log.Warning("Layout file damaged and no copy of it; using the stock layout.");
                return new ToolbarLayout();
            }
            catch (Exception e)
            {
                // A damaged file must not lose the toolbar: start from the stock layout, keep the file.
                Log.Warning("Layout file unreadable; using the stock layout. " + e.Message);
                return new ToolbarLayout();
            }
        }

        // The file's text when it is there and holds something; a write cut short leaves an empty file or zeros.
        private static string ReadGood(string path)
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            return text.Trim('\0', ' ', '\r', '\n').Length > 0 ? text : null;
        }

        // The file it replaces stays as .bak, unless it is damaged: then the older copy stays.
        public void SaveIfChanged(string path)
        {
            if (!Changed) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temp = path + ".tmp";
                File.WriteAllText(temp, Serialize());
                if (File.Exists(path)) File.Replace(temp, path, ReadGood(path) != null ? path + ".bak" : null);
                else File.Move(temp, path);
                Changed = false;
            }
            catch (Exception e)
            {
                Log.Warning("Layout not saved: " + e.Message);
            }
        }

        private static string NameKey(string group, string tag) => group + "\t" + tag;

        // Null when nothing is left: no tabs or line ends, trimmed, at most 40 characters.
        private static string CleanName(string name)
        {
            if (name == null) return null;
            var clean = name.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (clean.Length == 0) return null;
            return clean.Length > 40 ? clean.Substring(0, 40).TrimEnd() : clean;
        }
    }

    // Logging that works in the game and in the plain test runner.
    public static class Log
    {
        public static Action<string> Sink = message => Console.WriteLine(message);
        public static void Info(string message) => Sink("[BetterToolbar] " + message);
        public static void Warning(string message) => Sink("[BetterToolbar] WARNING " + message);
    }
}
