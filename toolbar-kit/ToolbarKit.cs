// ToolbarKit: copy this one file into your Timberborn mod to put your buildings in toolbar groups and sub-groups.
// Works with and without Better Toolbar. Needs no other mod, no Harmony and no RequiredMods entry.
// Free to use and change (MIT). Change the namespace to your own.
//
//    [Context("Game")]
//    internal sealed class MyToolbar : ToolbarKit
//    {
//        protected override void AddToToolbar()
//        {
//            AddGroup("MyMod", "MyMod.Toolbar", "Sprites/MyMod/Toolbar", After("Water"), "MyPump", "MyTank");
//            AddSubgroup("MyMod.Pumps", "MyMod.PumpsFilter", "Water", 100, "MyPump");
//        }
//    }
//
// Guide: https://github.com/IsaacMujica/timberborn-better-toolbar/tree/main/toolbar-kit
// References: Bindito.Core, System.Collections.Immutable, Timberborn.AssetSystem,
// Timberborn.BlueprintSystem, Timberborn.SingletonSystem, UnityEngine.CoreModule. Game 1.1.2.9 or later.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Text;
using Bindito.Core;
using Timberborn.AssetSystem;
using Timberborn.BlueprintSystem;
using Timberborn.SingletonSystem;
using UnityEngine;

namespace YourMod
{
    /// <summary>Derive from it, add [Context("Game")], and call the Add methods in AddToToolbar. The game finds the class
    /// by itself: nothing to register. Building names are blueprint names. "MyPump" stands for MyPump.Folktails,
    /// MyPump.IronTeeth and any other faction's MyPump; a full name stands for that one only.</summary>
    public abstract class ToolbarKit : Configurator
    {
        private static readonly Dictionary<string, int> StockGroups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Paths"] = 1, ["Landscaping"] = 5, ["Storage"] = 20, ["DistrictManagement"] = 30, ["Housing"] = 40, ["Water"] = 45,
            ["Food"] = 50, ["Wood"] = 60, ["Metal"] = 65, ["Power"] = 70, ["Science"] = 80, ["Automation"] = 90,
            ["Wellbeing"] = 100, ["Decoration"] = 110, ["Monuments"] = 120, ["MapEditor"] = 130, ["MapEditorWater"] = 140,
            ["MapEditorObjects"] = 150, ["Ruins"] = 170, ["Other"] = 300
        };

        private Entries _entries;

        /// <summary>Raised when the kit gets new methods.</summary>
        public const int KitVersion = 1;

        /// <summary>True when the player has Better Toolbar with sub-groups (0.6.0 or later).</summary>
        public static bool HasBetterToolbar { get; private set; }

        /// <summary>Your calls go here. It runs each time a game is loaded.</summary>
        protected abstract void AddToToolbar();

        /// <summary>False: with Better Toolbar your buildings stay in the game's groups, where its filters set them apart, and
        /// your own groups only show without it. True: your own groups always show.</summary>
        protected virtual bool KeepGroupsWithBetterToolbar => false;

        /// <summary>A new group button with these buildings, in this order.</summary>
        /// <param name="id">Yours and unique, for example MyMod.</param>
        /// <param name="nameLocKey">Key of the group's name in your localization files.</param>
        /// <param name="icon">Path of the icon in your mod, without extension. 112 x 112 like the game's.</param>
        /// <param name="order">Place on the bar: use After or Before.</param>
        protected void AddGroup(string id, string nameLocKey, string icon, int order, params string[] buildings)
        {
            Need(id, nameof(id));
            Need(nameLocKey, nameof(nameLocKey));
            Need(icon, nameof(icon));
            if (StockGroups.ContainsKey(id)) throw new ArgumentException($"\"{id}\" is a group of the game: use AddToGroup.");
            if (!OwnGroups) return;

            _entries.Files.Add(new Blueprint("BlockObjectToolGroups", "BlockObjectToolGroup", id, "BlockObjectToolGroupSpec",
                Text("Id", id), Number("Order", order), Text("NameLocKey", nameLocKey), Text("Icon", icon), "\"FallbackGroup\":false"));
            Place(id, 10, buildings);
        }

        /// <summary>Puts buildings in a group that exists already: the game's, such as "Water", or another mod's.</summary>
        /// <param name="firstOrder">Place of the first building in the group; the next ones follow in steps of 10.</param>
        protected void AddToGroup(string groupId, int firstOrder, params string[] buildings)
        {
            Need(groupId, nameof(groupId));
            if (StockGroups.ContainsKey(groupId) || OwnGroups) Place(groupId, firstOrder, buildings);
        }

        /// <summary>A filter of its own for these buildings, above the open group. Shown by Better Toolbar only; without it
        /// this does nothing.</summary>
        /// <param name="groupId">The group the buildings are in, such as "Water".</param>
        /// <param name="order">Low numbers come first.</param>
        protected void AddSubgroup(string id, string titleLocKey, string groupId, int order, params string[] buildings)
        {
            Need(id, nameof(id));
            Need(titleLocKey, nameof(titleLocKey));
            Need(groupId, nameof(groupId));
            Check(buildings);
            if (!HasBetterToolbar) return;

            _entries.Files.Add(new Blueprint("ToolbarSubgroups", "ToolbarSubgroup", id, "ToolbarSubgroupSpec",
                Text("Id", id), Text("ToolGroupId", "BlockObjectToolGroupSpec." + groupId), Text("TitleLocKey", titleLocKey),
                Number("Order", order), Texts("Buildings", BothFactions(buildings))));
        }

        /// <summary>A titled row of existing buttons in Better Toolbar's quick bar. Without it this does nothing.</summary>
        /// <param name="entries">Building names, or "g:Water" for a whole group.</param>
        protected void AddSection(string id, string titleLocKey, int order, params string[] entries)
        {
            Need(id, nameof(id));
            Need(titleLocKey, nameof(titleLocKey));
            Check(entries);
            if (!HasBetterToolbar) return;

            _entries.Files.Add(new Blueprint("ToolbarSections", "ToolbarSection", id, "ToolbarSectionSpec",
                Text("Id", id), Text("TitleLocKey", titleLocKey), Number("Order", order), Texts("Entries", BothFactions(entries))));
        }

        /// <summary>Order number right after one of the game's groups, such as After("Water").</summary>
        protected static int After(string stockGroup) => OrderOf(stockGroup) + 1;

        /// <summary>Order number right before one of the game's groups.</summary>
        protected static int Before(string stockGroup) => OrderOf(stockGroup) - 1;

        private bool OwnGroups => KeepGroupsWithBetterToolbar || !HasBetterToolbar;

        private static string ModName => typeof(ToolbarKit).Assembly.GetName().Name;

        protected sealed override void Configure()
        {
            HasBetterToolbar = AppDomain.CurrentDomain.GetAssemblies()
                .Any(a => a.GetName().Name == "TimberbornBetterToolbar" && a.GetType("TimberbornBetterToolbar.ToolbarSubgroupSpec") != null);
            _entries = new Entries();
            try
            {
                AddToToolbar();
            }
            catch (Exception e)
            {
                _entries = new Entries();
                Debug.LogError($"{ModName}: {GetType().Name} failed, its buildings stay in the game's groups. {e}");
            }

            Source.All[GetType()] = _entries;
            MultiBind<IBlueprintModifierProvider>().To<Source>().AsSingleton();
        }

        private void Place(string groupId, int order, string[] buildings)
        {
            Check(buildings);
            foreach (var building in buildings)
            {
                _entries.Places[building] = $"{{\"PlaceableBlockObjectSpec\":{{{Text("ToolGroupId", groupId)},{Number("ToolOrder", order)}}}}}";
                order += 10;
            }
        }

        private static int OrderOf(string stockGroup) => StockGroups.TryGetValue(stockGroup ?? "", out var order)
            ? order
            : throw new ArgumentException($"\"{stockGroup}\" is not a group of the game. Its groups: {string.Join(", ", StockGroups.Keys)}.");

        private static void Need(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException(name + " is empty.");
        }

        private static void Check(string[] names)
        {
            if (names == null || names.Length == 0) throw new ArgumentException("No buildings were named.");
            foreach (var name in names) Need(name, "A building name");
        }

        // Better Toolbar wants full names and skips the ones that aren't in the game being played.
        private static IEnumerable<string> BothFactions(IEnumerable<string> names) => names.SelectMany(name =>
            name.Contains('.') || name.Contains(':') ? new[] { name } : new[] { name, name + ".Folktails", name + ".IronTeeth" });

        private static string Text(string key, string value) => Quote(key) + ":" + Quote(value);
        private static string Number(string key, int value) => Quote(key) + ":" + value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        private static string Texts(string key, IEnumerable<string> values) => Quote(key) + ":[" + string.Join(",", values.Select(Quote)) + "]";

        private static string Quote(string text)
        {
            var quoted = new StringBuilder("\"");
            foreach (var c in text)
            {
                if (c == '"' || c == '\\') quoted.Append('\\').Append(c);
                else if (c < ' ') quoted.Append("\\u").Append(((int)c).ToString("x4"));
                else quoted.Append(c);
            }

            return quoted.Append('"').ToString();
        }

        private sealed class Entries
        {
            internal readonly List<Blueprint> Files = new List<Blueprint>();
            internal readonly Dictionary<string, string> Places = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class Blueprint
        {
            internal readonly string Path;
            internal readonly string Name;
            internal readonly string Json;

            internal Blueprint(string folder, string prefix, string id, string spec, params string[] fields)
            {
                Name = prefix + "." + id + ".blueprint";
                Path = AssetPathHelper.NormalizePath("Blueprints/" + folder + "/" + Name);
                Json = "{" + Quote(spec) + ":{" + string.Join(",", fields) + "}}";
            }
        }

        // Hands the entries to the game: buildings through its own blueprint modifiers, groups and sub-groups as if they
        // were blueprint files of the mod, so other toolbar mods read them too.
        private sealed class Source : IBlueprintModifierProvider, IPostLoadableSingleton
        {
            internal static readonly Dictionary<Type, Entries> All = new Dictionary<Type, Entries>();

            private readonly HashSet<string> _used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly bool _ready;

            // The game makes this before it reads the blueprints.
            public Source(IAssetLoader assetLoader) => _ready = Files.AddTo(assetLoader);

            public string ModifierName => ModName + " toolbar";

            public IEnumerable<string> GetModifiers(string blueprintPath)
            {
                if (!_ready || blueprintPath == null) yield break;

                var name = blueprintPath.Substring(blueprintPath.LastIndexOfAny(new[] { '/', '\\' }) + 1);
                var end = name.LastIndexOf(".blueprint", StringComparison.OrdinalIgnoreCase);
                if (end >= 0) name = name.Substring(0, end);
                var dot = name.LastIndexOf('.');
                foreach (var entries in All.Values)
                {
                    var key = entries.Places.ContainsKey(name) || dot < 0 ? name : name.Substring(0, dot);
                    if (!entries.Places.TryGetValue(key, out var modifier)) continue;
                    _used.Add(key);
                    yield return modifier;
                }
            }

            public void PostLoad()
            {
                var unused = All.Values.SelectMany(e => e.Places.Keys).Where(name => !_used.Contains(name)).Distinct().ToList();
                if (_ready && unused.Count > 0)
                    Debug.Log($"{ModName}: no building in this game is named {string.Join(", ", unused)}. Right for another faction's buildings, else a typing mistake.");
            }
        }

        // The game's asset loader lives as long as the program, so one provider per mod is added to it once.
        private sealed class Files : IAssetProvider
        {
            private static bool _added;

            public bool IsBuiltIn => false;

            internal static bool AddTo(IAssetLoader assetLoader)
            {
                if (_added) return true;
                var field = assetLoader.GetType().GetField("_assetProviders", BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null || !(field.GetValue(assetLoader) is ImmutableArray<IAssetProvider> providers))
                {
                    Debug.LogWarning(ModName + ": this game version keeps its asset providers elsewhere. The buildings stay in the game's groups.");
                    return false;
                }

                field.SetValue(assetLoader, providers.Add(new Files()));
                return _added = true;
            }

            public bool TryLoad<T>(string path, out OrderedAsset orderedAsset) where T : UnityEngine.Object
            {
                orderedAsset = default;
                return false;
            }

            public IEnumerable<OrderedAsset> LoadAll<T>(string path, IEnumerable<string> resourceAssets) where T : UnityEngine.Object
            {
                if (typeof(T) != typeof(BlueprintAsset)) yield break;
                foreach (var file in Source.All.Values.SelectMany(e => e.Files))
                {
                    if (!file.Path.StartsWith(path, StringComparison.Ordinal)) continue;
                    var asset = BlueprintAsset.Create(file.Path, file.Json, ModName);
                    asset.name = file.Name;
                    yield return new OrderedAsset(0, asset);
                }
            }

            public void Reset()
            {
            }
        }
    }
}
