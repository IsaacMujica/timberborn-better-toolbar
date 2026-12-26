using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Timberborn.BlockObjectTools;
using Timberborn.AssetSystem;
using Timberborn.BlueprintSystem;
using Timberborn.CoreUI;
using Timberborn.Debugging;
using Timberborn.EntitySystem;
using Timberborn.Localization;
using Timberborn.SingletonSystem;
using Timberborn.ToolButtonSystem;
using Timberborn.ToolSystem;
using Timberborn.ToolSystemUI;
using Timberborn.TooltipSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberbornBetterToolbar
{
    // One button of the stock bottom bar that the player can hide, move or pin.
    internal sealed class Item
    {
        internal string Key;
        internal string Name;
        internal VisualElement Root;
        internal ToolButton Tool;          // null for a group button
        internal ToolGroupButton Group;    // null for a tool button; both are null for a plain button (AddPlainButtons)
        internal string Container;         // order key of the row it sits in
        internal VisualElement Badges;     // edit-mode overlay
        internal List<string> Tags;        // filter tags of a building (ToolbarService.Filters.cs); null for other items
    }

    // Owns the toolbar changes. Main thread only: every method runs from game events, UI callbacks or
    // Harmony postfixes on UI methods. Any setup error turns the mod off and leaves the stock bar.
    public sealed partial class ToolbarService : ILoadableSingleton, IUpdatableSingleton, IUnloadableSingleton
    {
        internal static ToolbarService Instance { get; private set; }

        private static readonly Color Panel = new Color(0.10f, 0.12f, 0.10f, 0.92f);
        private static readonly Color Gold = new Color(0.80f, 0.68f, 0.40f);
        private static readonly Color TextColor = new Color(0.93f, 0.89f, 0.78f);
        private static readonly Color Muted = new Color(0.70f, 0.66f, 0.56f);
        private static readonly Color HideColor = new Color(0.70f, 0.22f, 0.18f);
        private static readonly Color ShowColor = new Color(0.30f, 0.50f, 0.26f);
        private const string ActiveClass = "button--active";

        private readonly ToolButtonService _toolButtons;
        private readonly VisualElementLoader _loader;
        private readonly VisualElementInitializer _initializer;
        private readonly ILoc _loc;
        private readonly EventBus _eventBus;
        private readonly ISpecService _specs;
        private readonly IAssetLoader _assets;
        private readonly ITooltipRegistrar _tooltips;

        private readonly List<Item> _items = new List<Item>();
        private readonly HashSet<VisualElement> _forcedHidden = new HashSet<VisualElement>();
        private readonly Dictionary<VisualElement, Item> _byRoot = new Dictionary<VisualElement, Item>();
        private readonly Dictionary<object, Item> _byButton = new Dictionary<object, Item>();
        private readonly Dictionary<string, Item> _byKey = new Dictionary<string, Item>(StringComparer.Ordinal);
        private readonly Dictionary<VisualElement, string> _containerOf = new Dictionary<VisualElement, string>();
        private readonly List<(VisualElement clone, ToolButton tool)> _clones = new List<(VisualElement, ToolButton)>();

        private ToolbarLayout _layout;
        private string _layoutPath;
        private bool _ready;
        private bool _failed;
        private bool _editing;
        private VisualElement _barRoot;
        private VisualElement _middle;
        private VisualElement _left, _right;
        private VisualElement _quickBar;
        private VisualElement _favoritesRow;
        private VisualElement _dynamicRow;
        private VisualElement _sectionsBox;
        private List<ToolbarSectionSpec> _sectionSpecs;
        private VisualElement _editRow;
        private Button _editButton;
        private Button _gearButton;
        private TextField _search;
        private string _query = string.Empty;

        // Drag state (edit mode).
        private VisualElement _dragRoot;
        private string _dragKey;
        private string _dragContainer;
        private Vector2 _dragStart;
        private bool _dragging;
        private bool _swallowClick;

        // Quick bar: compact (grip + favorites) until the grip is hovered; the grip also moves the panel.
        private const float SnapDistance = 40;
        private VisualElement _mainRow;
        private VisualElement _grip;
        private bool _expanded = true;
        private bool _searchFocused;
        private bool _panelDrag;
        private Vector2 _panelGrab;
        private Vector2? _hold;    // the quick bar's bottom-left corner on screen, kept while its settings are being clicked
        private float _size = 24; // quick bar button size: half a stock toolbar button

        public ToolbarService(ToolButtonService toolButtons, VisualElementLoader loader,
            VisualElementInitializer initializer, ILoc loc, EventBus eventBus, ISpecService specs,
            IAssetLoader assets, ITooltipRegistrar tooltips, TooltipBlocker tooltipBlocker)
        {
            _toolButtons = toolButtons;
            _loader = loader;
            _initializer = initializer;
            _loc = loc;
            _eventBus = eventBus;
            _specs = specs;
            _assets = assets;
            _tooltips = tooltips;
            _tooltipBlocker = tooltipBlocker;
        }

        public void Load()
        {
            Instance = this;
            _layoutPath = Path.Combine(Application.persistentDataPath, "BetterToolbar", "layout.txt");
            _layout = ToolbarLayout.Load(_layoutPath);
            _eventBus.Register(this);
            ToolbarSettings.Changed += OnSettingsChanged;
            ToolbarSections.Changed += OnSectionsChanged;
            // Mod Settings, when installed, owns the values; otherwise the saved file next to the layout.
            ToolbarSettings.FilePath = Path.Combine(Path.GetDirectoryName(_layoutPath), "settings.txt");
            if (ToolbarSettings.External == null) ToolbarSettings.Load();
        }

        public void Unload()
        {
            ToolbarSettings.Changed -= OnSettingsChanged;
            ToolbarSections.Changed -= OnSectionsChanged;
            _eventBus.Unregister(this);
            ReleaseFilters();
            ToolbarSettings.FilePath = null;
            _layout?.SaveIfChanged(_layoutPath);
            if (Instance == this) Instance = null;
        }

        // Setup waits for the first frame: by then every stock button exists and has run PostLoad.
        public void UpdateSingleton()
        {
            if (_ready) { PollMouse(); return; }
            if (_failed) return;
            try
            {
                Setup();
                _ready = true;
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Warning("Setup failed; the stock toolbar is used. " + e);
                RestoreStock();
            }
        }

        // ---- Queries used by the Harmony postfixes ----

        // True when the stock code must treat the button as not there: hidden, or left out by the open group's filter
        // (not while editing).
        internal bool Hides(object button) =>
            _ready && !_editing && _byButton.TryGetValue(button, out var item) && (_layout.IsHidden(item.Key) || FilteredOut(item));

        // ---- Setup ----

        private void Setup()
        {
            _barRoot = BottomBarRootPatch.Root ?? throw new InvalidOperationException("Bottom bar root not captured.");
            _middle = _barRoot.Q("MiddleSection");
            var groups = Reflect.Get<IList>(_toolButtons, "_toolGroupButtons").Cast<ToolGroupButton>().ToList();
            var tools = _toolButtons.ToolButtons.ToList();
            var groupRows = new Dictionary<VisualElement, Item>();

            foreach (var group in groups)
            {
                var spec = Reflect.Get<ToolGroupSpec>(group, "_toolGroup");
                var item = new Item { Key = "g:" + spec.Id, Name = SafeT(spec.DisplayNameLocKey), Root = group.Root, Group = group };
                Add(item);
                var row = Reflect.Get<VisualElement>(group, "ToolButtonsElement");
                if (row != null) groupRows[row] = item;
            }
            // Moddable Tool Groups (also used by CustomTools) nests groups and gives every button an id.
            var moddable = ModdableToolGroups.TryCreate();
            moddable?.AddGroupRows(groupRows, g => _byButton.TryGetValue(g, out var i) ? i : null);
            var ordinals = new Dictionary<string, int>();
            var renamed = new Dictionary<string, string>();
            foreach (var tool in tools)
            {
                var key = ToolKey(tool, moddable, ordinals);
                var plant = PlantKey(tool.Tool);
                if (key != null && plant != null) { renamed[key] = plant; key = plant; }
                if (key == null || _byKey.ContainsKey(key)) continue;
                Add(new Item { Key = key, Root = tool.Root, Tool = tool });
            }

            foreach (var pair in ToolbarLayout.BuildingRenames(_byKey.Keys)) renamed[pair.Key] = pair.Value;
            _layout.Rename(renamed);

            // Managed rows: the three sections of the bar and every group's row. Buttons anywhere else
            // (other mods' own panels) stay as they are.
            var sections = new Dictionary<VisualElement, string>();
            if (_middle != null) sections[_middle] = ToolbarLayout.GroupsContainer;
            var left = _left = _barRoot.Q("LeftSection");
            var right = _right = _barRoot.Q("RightSection");
            if (left != null) sections[left] = "left";
            if (right != null) sections[right] = "right";
            AddPlainButtons(sections.Keys, moddable);
            foreach (var item in _items.ToList())
            {
                var parent = item.Root?.parent;
                if (parent == null)
                {
                    // Another mod can keep one button per design group and take the others off the bar until one
                    // is picked. They stay known, so the button that comes back has its source and types.
                    if (item.Tool?.Tool is BlockObjectTool && OwnerGroup(item.Tool) is Item home) item.Container = "in:" + home.Key;
                    else Forget(item);
                    continue;
                }
                if (sections.TryGetValue(parent, out var section)) item.Container = section;
                else if (groupRows.TryGetValue(parent, out var owner)) item.Container = "in:" + owner.Key;
                else if (item.Tool != null && OwnerGroup(item.Tool) is Item group) item.Container = "in:" + group.Key;
                else { Forget(item); continue; }
                _containerOf[parent] = item.Container;
            }

            MoveToSavedSections(sections);
            foreach (var parent in _containerOf.Keys.ToList()) ApplyOrder(parent);
            LogFixed(sections.Keys);
            var stock = _items.FirstOrDefault(i => i.Group != null)?.Root.resolvedStyle.height ?? float.NaN;
            if (!float.IsNaN(stock) && stock > 20) _size = Mathf.Round(stock / 2);
            _rowPerMod = ToolbarSettings.RowPerMod;
            BuildQuickBar();
            RegisterDragHandlers();
            RefreshVisibility();
            FindSources();
            FindTags();
            BuildGroupPanel();
            ApplyRows();
            ApplyLook();
            UpdateGroupPanel();
            Log.Info($"Ready: {_items.Count(i => i.Group != null)} groups, {_items.Count(i => i.Tool != null)} tools, " +
                     $"{_items.Count(i => i.Tool == null && i.Group == null)} plain buttons, {_containerOf.Count} rows, layout {_layoutPath}");
            Log.Info("Bottom bar tree: " + Describe(_barRoot, 0));
        }

        // Buttons made from the game's button template that the game's own lists do not know: another mod's (Pipette Tool)
        // and the game's menu button. Only their place changes; their click stays their own. They go by their picture.
        private void AddPlainButtons(IEnumerable<VisualElement> sections, ModdableToolGroups moddable)
        {
            var numbers = new Dictionary<string, int>();
            foreach (var root in sections.SelectMany(s => s.Children()).Where(c => !_byRoot.ContainsKey(c)).ToList())
            {
                if (root.Q("ToolImage") == null) continue;
                var icon = FindIcon(root).value;
                var name = icon.sprite != null ? icon.sprite.name : icon.texture != null ? icon.texture.name : root.name ?? "";
                var id = moddable?.IdOf(root);
                var key = !string.IsNullOrEmpty(id) ? "id:" + id : "el:" + name.Replace('|', ' ').Replace('\t', ' ');
                numbers.TryGetValue(key, out int n);
                numbers[key] = n + 1;
                Add(new Item { Key = n == 0 ? key : key + "#" + n, Name = name, Root = root });
                // The template's tooltip label shows until its owner hides it. Pipette Tool never uses it, so the label
                // still has the template's own text and stays on screen.
                if (root.Q<Label>("Tooltip") is Label unused && unused.text == "Tooltip") unused.style.display = DisplayStyle.None;
            }
        }

        // Group buttons and tools the player moved to another section of the bar.
        private void MoveToSavedSections(Dictionary<VisualElement, string> sections)
        {
            foreach (var item in _items)
            {
                if (item.Root.parent == null || !sections.ContainsKey(item.Root.parent)) continue;
                var saved = _layout.SavedContainer(item.Key, item.Container, sections.Values);
                if (saved == null || saved == item.Container) continue;
                var target = sections.First(s => s.Value == saved).Key;
                item.Root.RemoveFromHierarchy();
                target.Insert(target.IndexOf(target.Children().LastOrDefault(_byRoot.ContainsKey)) + 1, item.Root);
                item.Container = saved;
                _containerOf[target] = saved;
            }
        }

        // Elements of the bar this mod cannot move (other mods' own), for Player.log.
        private void LogFixed(IEnumerable<VisualElement> sections)
        {
            var names = sections.SelectMany(s => s.Children()).Where(c => !_byRoot.ContainsKey(c) && c.name != "EndSpacer")
                .Select(c => Describe(c, 2)).ToList();
            if (names.Count > 0) Log.Info("Fixed in the bar: " + string.Join(", ", names));
        }

        // ---- Which mod a building comes from ----

        private readonly Dictionary<Item, string> _sourceOf = new Dictionary<Item, string>();

        // First file of each building's blueprint, as the game recorded it; the source most buildings share is
        // the base game. Buildings with no record (and every other tool) count as base game.
        private void FindSources()
        {
            _sourceOf.Clear();
            var service = BlueprintSourcePatch.Service;
            if (service == null) { Log.Info("Blueprint sources not recorded: mod rows off."); return; }
            try
            {
                foreach (var item in _items)
                {
                    var blueprint = (item.Tool?.Tool as BlockObjectTool)?.Template?.Blueprint;
                    if (blueprint == null) continue;
                    BlueprintFileBundle bundle;
                    try { bundle = service.Get(blueprint); }
                    catch (Exception) { continue; } // no record for this blueprint: counts as base game
                    var sources = bundle?.Sources ?? default;
                    if (!sources.IsDefaultOrEmpty) _sourceOf[item] = sources[0];
                }
                var counts = _sourceOf.Values.GroupBy(s => s).OrderByDescending(g => g.Count()).ToList();
                if (counts.Count > 0) _stockSource = counts[0].Key;
                Log.Info($"Blueprint sources: {string.Join(", ", counts.Take(12).Select(g => g.Key + " x" + g.Count()))}");
            }
            catch (Exception e)
            {
                _sourceOf.Clear();
                Log.Warning("Blueprint sources not read, mod rows off: " + e.Message);
            }
        }

        private string _stockSource;

        private string SourceOf(VisualElement root) =>
            _byRoot.TryGetValue(root, out var item) && _sourceOf.TryGetValue(item, out var source) ? source : _stockSource;

        private void Add(Item item)
        {
            if (item.Root == null || _byKey.ContainsKey(item.Key)) return;
            _items.Add(item);
            _byKey[item.Key] = item;
            _byRoot[item.Root] = item;
            if (((object)item.Tool ?? item.Group) is object button) _byButton[button] = item;
            var tooltip = item.Root.Q<Label>("Tooltip");
            if (tooltip == null) return;
            item.Root.RegisterCallback<MouseEnterEvent>(_ => LiftTooltip(item.Root, tooltip));
            item.Root.RegisterCallback<MouseLeaveEvent>(_ => DropTooltip(tooltip));
        }

        // ---- Tooltips over wrapped rows ----

        // UI Toolkit draws later siblings on top, so in a wrapped row a button's tooltip can end up behind the
        // buttons of another row. While shown, the tooltip moves to a layer at the end of the bar, kept at the
        // same place on screen, and goes back into its button when the pointer leaves.
        private readonly Dictionary<Label, (VisualElement Button, int Index)> _lifted = new Dictionary<Label, (VisualElement, int)>();
        private VisualElement _tooltipLayer;

        private void LiftTooltip(VisualElement button, Label tooltip)
        {
            if (_items.Count == 0 || _barRoot == null) return;
            DropTooltip(tooltip);
            if (button.parent == null || button.parent.resolvedStyle.flexWrap == Wrap.NoWrap) return;
            // One frame later the stock handler has shown it and it has a place on screen.
            tooltip.schedule.Execute(() =>
            {
                try
                {
                    if (tooltip.parent != button || tooltip.resolvedStyle.display == DisplayStyle.None || _items.Count == 0) return;
                    var target = tooltip.worldBound.position;
                    if (float.IsNaN(target.x)) return;
                    if (_tooltipLayer == null || _tooltipLayer.parent != _barRoot)
                    {
                        _tooltipLayer = new VisualElement { name = "BetterToolbarTooltips", pickingMode = PickingMode.Ignore };
                        _tooltipLayer.style.position = Position.Absolute;
                        _tooltipLayer.style.left = 0;
                        _tooltipLayer.style.top = 0;
                        _tooltipLayer.style.right = 0;
                        _tooltipLayer.style.bottom = 0;
                    }
                    _barRoot.Add(_tooltipLayer); // last child: drawn over every row
                    _lifted[tooltip] = (button, button.IndexOf(tooltip));
                    tooltip.pickingMode = PickingMode.Ignore;
                    _tooltipLayer.Add(tooltip);
                    tooltip.RegisterCallback<GeometryChangedEvent>(PlaceLifted);
                    tooltip.userData = target;
                }
                catch (Exception e) { Log.Warning("Tooltip not lifted: " + e.Message); DropTooltip(tooltip); }
            });
        }

        // ---- Tool description above wrapped rows ----

        private VisualElement _description;

        internal void KeepAboveRows(VisualElement description)
        {
            if (description == null || _barRoot == null) return;
            if (_description != description)
            {
                _description = description;
                description.RegisterCallback<GeometryChangedEvent>(_ => LiftDescription());
            }
            description.schedule.Execute(LiftDescription);
        }

        // Moves the description up by however far it reaches into the shown rows (no move when they leave room).
        private void LiftDescription()
        {
            try
            {
                var panel = _description;
                if (panel == null || panel.resolvedStyle.display == DisplayStyle.None) return;
                float top = float.MaxValue;
                if (_items.Count > 0)
                    foreach (var row in _containerOf.Keys)
                        if (row.resolvedStyle.display != DisplayStyle.None && row.childCount > 0 && row.worldBound.height > 1)
                            top = Math.Min(top, row.worldBound.yMin);
                // The open group's header and strip are part of the rows above the description when shown.
                if (_groupPanel != null && _groupPanel.resolvedStyle.display != DisplayStyle.None && _groupPanel.worldBound.height > 1)
                    top = Math.Min(top, _groupPanel.worldBound.yMin);
                float lift = panel.style.translate.value.y.value;
                float bottom = panel.worldBound.yMax - lift; // where it sits with no lift
                float want = top == float.MaxValue || float.IsNaN(bottom) ? 0 : Math.Min(0, top - 4 - bottom);
                want = Math.Max(want, -(panel.worldBound.yMin - lift)); // never past the top of the screen
                if (Math.Abs(want - lift) < 0.5f) return;
                panel.style.translate = want == 0 ? new StyleTranslate(StyleKeyword.Null) : new StyleTranslate(new Translate(0, want));
                Log.Info($"Tool description moved up {-want:0} px to clear the rows.");
            }
            catch (Exception e) { Log.Warning("Tool description not moved: " + e.Message); }
        }

        // Moves the lifted tooltip by however far it landed from where it was inside its button.
        private void PlaceLifted(GeometryChangedEvent evt)
        {
            var tooltip = (Label)evt.target;
            tooltip.UnregisterCallback<GeometryChangedEvent>(PlaceLifted);
            if (!(tooltip.userData is Vector2 target) || !_lifted.ContainsKey(tooltip)) return;
            var now = tooltip.worldBound.position;
            tooltip.style.left = tooltip.resolvedStyle.left + target.x - now.x;
            tooltip.style.top = tooltip.resolvedStyle.top + target.y - now.y;
            tooltip.style.right = StyleKeyword.Auto;
            tooltip.style.bottom = StyleKeyword.Auto;
        }

        private void DropTooltip(Label tooltip)
        {
            if (!_lifted.TryGetValue(tooltip, out var home)) return;
            _lifted.Remove(tooltip);
            tooltip.UnregisterCallback<GeometryChangedEvent>(PlaceLifted);
            tooltip.style.left = StyleKeyword.Null;
            tooltip.style.top = StyleKeyword.Null;
            tooltip.style.right = StyleKeyword.Null;
            tooltip.style.bottom = StyleKeyword.Null;
            tooltip.userData = null;
            home.Button.Insert(Math.Min(home.Index, home.Button.childCount), tooltip);
        }

        private void Forget(Item item)
        {
            _items.Remove(item);
            _byKey.Remove(item.Key);
            _byRoot.Remove(item.Root);
            if (((object)item.Tool ?? item.Group) is object button) _byButton.Remove(button);
        }

        // The group whose stock list holds this tool (for rows other mods build themselves).
        private Item OwnerGroup(ToolButton tool)
        {
            foreach (var item in _items)
            {
                if (item.Group == null) continue;
                try
                {
                    if (item.Group.HasToolButton(tool)) return item;
                }
                catch
                {
                    return null;
                }
            }
            return null;
        }

        private string ToolKey(ToolButton button, ModdableToolGroups moddable, Dictionary<string, int> ordinals)
        {
            var tool = button.Tool;
            if (tool == null) return null;
            if (tool is BlockObjectTool blockObjectTool)
            {
                var name = blockObjectTool.Template?.Blueprint?.Name;
                if (!string.IsNullOrEmpty(name)) return "bo:" + name;
            }
            var id = moddable?.IdOf(button.Root);
            if (!string.IsNullOrEmpty(id)) return "id:" + id;
            var type = tool.GetType().FullName;
            ordinals.TryGetValue(type, out var n);
            ordinals[type] = n + 1;
            return "t:" + type + "#" + n;
        }

        // Crops and trees share one tool type, and their number in the list changes with the faction and the mods, so they
        // go by the plant's name. Null for other tools.
        private static string PlantKey(object tool)
        {
            if (tool?.GetType().Name != "PlantingTool") return null;
            try { return "plant:" + Reflect.Get<string>(Reflect.Get<object>(tool, "PlantableSpec"), "TemplateName"); }
            catch (Exception e) { Log.Warning("Plant name not read: " + e.Message); return null; }
        }

        private string NameOf(Item item)
        {
            if (item.Name != null) return item.Name;
            try
            {
                if (item.Tool?.Tool is BlockObjectTool blockObjectTool)
                {
                    var locKey = blockObjectTool.Template?.GetSpec<LabeledEntitySpec>()?.DisplayNameLocKey;
                    if (!string.IsNullOrEmpty(locKey)) return item.Name = SafeT(locKey);
                }
                if (item.Tool?.Tool is IToolDescriptor descriptor)
                {
                    var title = descriptor.DescribeTool()?.Title;
                    if (!string.IsNullOrEmpty(title)) return item.Name = title;
                }
            }
            catch (Exception e)
            {
                Log.Warning("No name for " + item.Key + ": " + e.Message);
            }
            return item.Name = item.Key.Substring(item.Key.IndexOf(':') + 1);
        }

        private string SafeT(string key)
        {
            try { return string.IsNullOrEmpty(key) ? string.Empty : _loc.T(key); }
            catch { return key; }
        }

        // ---- Order ----

        // Puts the managed buttons of one row in the saved order, in the slots they already occupy,
        // so other children of the row (spacers, other mods' elements) keep their places.
        private void ApplyOrder(VisualElement parent)
        {
            var container = _containerOf[parent];
            var children = parent.Children().ToList();
            var slots = new List<int>();
            var keys = new List<string>();
            for (int i = 0; i < children.Count; i++)
            {
                if (!_byRoot.TryGetValue(children[i], out var item)) continue;
                slots.Add(i);
                keys.Add(item.Key);
            }
            var arranged = _layout.Arrange(container, keys);
            if (arranged.SequenceEqual(keys)) return;
            foreach (var key in keys) parent.Remove(_byKey[key].Root);
            for (int i = 0; i < arranged.Count; i++) parent.Insert(slots[i], _byKey[arranged[i]].Root);
            SyncNavigationOrder(parent);
        }

        private void SaveOrder(VisualElement parent)
        {
            var keys = parent.Children().Where(_byRoot.ContainsKey).Select(c => _byRoot[c].Key).ToList();
            _layout.SetOrder(_containerOf[parent], keys);
            SyncNavigationOrder(parent);
        }

        // Keeps the game's keyboard next/previous order (the stock lists) the same as on screen.
        private void SyncNavigationOrder(VisualElement parent)
        {
            try
            {
                SortInPlace(Reflect.Get<IList>(_toolButtons, "_rootButtons"), parent);
                foreach (var item in _items.Where(i => i.Group != null))
                    SortInPlace(Reflect.Get<IList>(item.Group, "_toolButtons"), parent);
            }
            catch (Exception e)
            {
                Log.Warning("Keyboard order not updated: " + e.Message);
            }
        }

        private void SortInPlace(IList list, VisualElement parent)
        {
            var positions = new List<int>();
            var entries = new List<object>();
            for (int i = 0; i < list.Count; i++)
            {
                if (!_byButton.TryGetValue(list[i], out var item) || item.Root.parent != parent) continue;
                positions.Add(i);
                entries.Add(list[i]);
            }
            entries.Sort((a, b) => parent.IndexOf(_byButton[a].Root).CompareTo(parent.IndexOf(_byButton[b].Root)));
            for (int i = 0; i < positions.Count; i++) list[positions[i]] = entries[i];
        }

        // ---- Visibility ----

        // Re-runs the stock visibility code; the postfixes then hide what the player hid.
        private void RefreshVisibility()
        {
            foreach (var item in _items)
            {
                try
                {
                    if (item.Tool != null) Reflect.Call(item.Tool, "UpdateToolVisibility");
                    else if (item.Group != null) Reflect.Call(item.Group, "OnDevModeToggledEvent", new object[] { null });
                }
                catch (Exception e)
                {
                    Log.Warning("Visibility refresh failed for " + item.Key + ": " + e.Message);
                }
                item.Root.style.opacity = _editing && _layout.IsHidden(item.Key) ? 0.35f : StyleKeyword.Null;
                // The stock refresh does not cover every button (seen in game: hidden left-section buttons stayed),
                // so hidden ones are also taken out here; only those this mod took out are shown again.
                bool hide = !_editing && _layout.IsHidden(item.Key);
                if (hide && item.Root.style.display != DisplayStyle.None)
                {
                    item.Root.style.display = DisplayStyle.None;
                    _forcedHidden.Add(item.Root);
                }
                else if (!hide && _forcedHidden.Remove(item.Root)) item.Root.style.display = StyleKeyword.Null;
            }
        }

        // Postfix of ToolButton.UpdateToolVisibility: the stock code just set the display.
        internal void AfterToolVisibility(ToolButton button)
        {
            if (Hides(button)) button.Root.style.display = DisplayStyle.None;
        }

        // ---- Rows ----

        private void ApplyRows()
        {
            if (_groupPanel != null) FlowGroupRows();
            foreach (var pair in _containerOf)
            {
                var parent = pair.Key;
                bool groups = parent == _middle;
                bool side = SideRow(parent);
                if (!groups && !side && !pair.Value.StartsWith("in:", StringComparison.Ordinal)) continue;
                if (!groups && !side) AlignRowsLeft(parent.parent);
                WrapRow(parent);
                if (parent.userData as string != "BetterToolbarRows")
                {
                    parent.userData = "BetterToolbarRows";
                    // Sizes are known only after layout (a closed group has none): wrap when they appear.
                    parent.RegisterCallback<GeometryChangedEvent>(_ =>
                    {
                        WrapRow(parent);
                        if (parent == _openRow) UpdateNestedMargin(); // a nested row does not change the panel's own size
                    });
                }
            }
        }

        // The open group's building rows sit in the panel's flow. Moddable Tool Groups floats them above their container
        // (absolute, bottom 100%, centred), which put them over the group's title. Saved once, restored with the panel.
        private void FlowGroupRows()
        {
            if (_subSection == null) return;
            _subSection.style.flexShrink = 0;
            _subSection.style.justifyContent = Justify.Center; // the block of rows is centred; each row stays left-aligned
            _groupPanel.style.flexShrink = 0;
            foreach (var pair in _containerOf)
            {
                var row = pair.Key;
                if (row.parent != _subSection || !pair.Value.StartsWith("in:", StringComparison.Ordinal)) continue;
                if (!_flowedRows.ContainsKey(row))
                    _flowedRows[row] = (row.style.position, row.style.bottom, row.style.left, row.style.translate);
                row.style.position = Position.Relative;
                row.style.bottom = StyleKeyword.Auto;
                row.style.left = 0;
                row.style.translate = StyleKeyword.None;
            }
        }

        // The group panel's layout changed: the seam, a nested row's margin, the quick bar's place, and a one-time log.
        private void OnGroupGeometry()
        {
            if (_groupPanel == null) return;
            UpdateSeam();
            UpdateNestedMargin();
            PlacePanel();
            LogLayoutOnce();
        }

        // A nested group's row floats above its parent row, over the title: SubSection's top margin makes room for it.
        // The row moves together with SubSection, so the distance does not depend on the margin and settles at once.
        private void UpdateNestedMargin()
        {
            if (_subSection == null) return;
            float want = 0;
            if (_openRow != null && _openRow.parent != _subSection && _openRow.worldBound.height > 0)
                want = Math.Max(0, _subSection.worldBound.yMin - _openRow.worldBound.yMin);
            if (float.IsNaN(want) || Math.Abs(want - _subMargin) < 2.5f) return; // rounded places: see SteadyWidth
            _subMargin = want;
            _subSection.style.marginTop = want;
        }

        // Once per session, when a group is open and laid out: the boxes behind the layout fix, for Player.log.
        private void LogLayoutOnce()
        {
            if (_layoutLogged || _openRow == null || _main == null || _subSection == null || _groupPanel.worldBound.height <= 0) return;
            _layoutLogged = true;
            Log.Info($"Group layout: panel {BoxText(_groupPanel)}, sub {BoxText(_subSection)}, row {BoxText(_openRow)}, main {BoxText(_main)}");
        }

        private static string BoxText(VisualElement element)
        {
            var box = element.worldBound;
            return $"({box.x:0},{box.y:0},{box.width:0},{box.height:0})";
        }

        private void WrapRow(VisualElement parent)
        {
            // The side sections wrap in the new look only (their geometry callback stays when it is turned off).
            if (!ToolbarSettings.NewLook && (parent == _left || parent == _right)) return;
            // Group rows: the middle section, and the side sections in the new look. They split by GroupRows.
            bool groupRow = parent == _middle || SideRow(parent);
            var visible = parent.Children().Where(Shown).ToList();
            float buttonWidth = visible.Count == 0 ? 0 : visible.Max(c => c.layout.width + c.resolvedStyle.marginLeft + c.resolvedStyle.marginRight);
            buttonWidth = Steady(parent, buttonWidth);
            int fit = ButtonsAcrossToolbar(buttonWidth);
            // Buttons that start another mod's run of buildings begin a new row.
            var runStarts = new List<VisualElement>();
            var runs = new List<int>();
            if (!groupRow && SortsBySource(parent))
            {
                GroupBySource(parent);
                visible = parent.Children().Where(Shown).ToList();
                string last = null;
                foreach (var button in visible)
                {
                    var source = SourceOf(button);
                    if (runs.Count == 0 || source != last) { if (runs.Count > 0) runStarts.Add(button); runs.Add(0); last = source; }
                    runs[runs.Count - 1]++;
                }
            }
            // The new look never wraps a building row wider than the bar (a MaxPerRow above the fit would widen the panel).
            bool capped = ToolbarSettings.NewLook && !groupRow;
            int perRow = groupRow
                ? ToolbarSettings.PerRow(visible.Count, BarRows)
                : runs.Count > 1
                    ? ToolbarSettings.SegmentedPerRow(runs.ToArray(), fit, capped)
                    : ToolbarSettings.BuildingPerRow(visible.Count, fit, capped);
            if (runs.Count > 1 && perRow > 0)
            {
                // Each run also breaks at its own even length, so a short run is not split by a longer run's width.
                int max = ToolbarSettings.RowLimit(fit, capped);
                runStarts.Clear();
                int start = 0;
                foreach (int run in runs)
                {
                    int chunk = ToolbarSettings.RunPerRow(run, max);
                    for (int at = 0; at < run; at += chunk)
                        if (start + at > 0) runStarts.Add(visible[start + at]);
                    start += run;
                }
            }
            // Group rows break at fixed places: a section stretched by a wide bar would else put more in a row.
            if (groupRow) runStarts.AddRange(ToolbarSettings.RowStarts(visible.Count, perRow).Select(at => visible[at]));
            if (perRow == 0 || float.IsNaN(buttonWidth) || buttonWidth <= 1) runStarts.Clear();
            SetRowBreaks(parent, runStarts);
            var spacer = parent.Q("EndSpacer");
            // Set before the early returns below: one row of group buttons is centred too.
            if (groupRow) parent.style.justifyContent = ToolbarSettings.NewLook ? Justify.Center : perRow == 0 ? new StyleEnum<Justify>(StyleKeyword.Null) : Justify.FlexStart;
            // A wrapped row has half a button of slack on its right: a quarter to the right centres the buttons.
            if (_flowedRows.ContainsKey(parent))
                parent.style.left = perRow > 0 && !float.IsNaN(buttonWidth) && buttonWidth > 1 ? buttonWidth / 4 : 0;
            if (perRow == 0 || float.IsNaN(buttonWidth) || buttonWidth <= 1)
            {
                if (parent.style.flexWrap.keyword != StyleKeyword.Null || parent.style.width.keyword != StyleKeyword.Null)
                {
                    parent.style.flexWrap = StyleKeyword.Null;
                    parent.style.width = StyleKeyword.Null;
                    if (!groupRow) parent.style.justifyContent = StyleKeyword.Null;
                    if (spacer != null) spacer.style.display = StyleKeyword.Null;
                }
                return;
            }
            // style.width includes the row's own padding and border, so add them or the last button of a full row wraps.
            var rs = parent.resolvedStyle;
            // Half a button of slack: buttons differ by fractions of a pixel, and a full row must never drop its last one.
            float width = perRow * buttonWidth + buttonWidth / 2 + rs.paddingLeft + rs.paddingRight + rs.borderLeftWidth + rs.borderRightWidth;
            if (Math.Abs(parent.style.width.value.value - width) < 0.5f && parent.style.flexWrap.value == Wrap.Wrap) return;
            if (parent != _middle)
                Log.Info($"Rows: {visible.Count} buttons, runs [{string.Join(",", runs)}], fit {fit}, {perRow} per row, button {buttonWidth:0.#} px, width {width:0.#} px.");
            parent.style.flexWrap = Wrap.Wrap;
            parent.style.width = width;
            parent.style.flexShrink = 0;
            // Left-aligned grid: only the last row may be shorter, and its buttons sit under the columns above.
            if (!groupRow) parent.style.justifyContent = Justify.FlexStart;
            if (spacer != null) spacer.style.display = DisplayStyle.None;
        }

        // A row's buildings are sorted by mod until the player drops one among another mod's.
        private bool SortsBySource(VisualElement row) =>
            ToolbarSettings.RowPerMod && _sourceOf.Count > 0 && _containerOf.TryGetValue(row, out var kind) && !_layout.IsMixed(kind);

        // Button width last used for a row (and for the main section's least width): see SteadyWidth.
        private readonly Dictionary<VisualElement, float> _heldWidth = new Dictionary<VisualElement, float>();

        private float Steady(VisualElement row, float measured)
        {
            if (float.IsNaN(measured) || measured <= 1) return measured;
            _heldWidth.TryGetValue(row, out float held);
            return _heldWidth[row] = ToolbarSettings.SteadyWidth(held, measured);
        }

        // Puts a group's buttons together by source: base game first, then each mod in the order it first appears.
        // Order inside a source is kept; other children keep their places. Changed only when out of order, so the
        // geometry callback that runs this settles.
        private void GroupBySource(VisualElement parent)
        {
            var slots = new List<int>();
            var buttons = new List<VisualElement>();
            for (int i = 0; i < parent.childCount; i++)
                if (_byRoot.ContainsKey(parent[i])) { slots.Add(i); buttons.Add(parent[i]); }
            var rank = new Dictionary<string, int> { [_stockSource ?? ""] = 0 };
            foreach (var button in buttons)
            {
                var source = SourceOf(button) ?? "";
                if (!rank.ContainsKey(source)) rank[source] = rank.Count;
            }
            var sorted = buttons.Select((b, i) => (b, i)).OrderBy(x => rank[SourceOf(x.b) ?? ""]).ThenBy(x => x.i).Select(x => x.b).ToList();
            if (sorted.SequenceEqual(buttons)) return;
            foreach (var button in buttons) button.RemoveFromHierarchy();
            for (int i = 0; i < slots.Count; i++) parent.Insert(slots[i], sorted[i]);
        }

        // Zero-height full-width elements before the given buttons force a new line in a wrapping row. Changed only
        // when they differ, so the geometry callback that runs this settles.
        private const string RowBreak = "BetterToolbarRowBreak";

        private static void SetRowBreaks(VisualElement parent, List<VisualElement> before)
        {
            var current = parent.Children().Where(c => c.name == RowBreak).ToList();
            bool same = current.Count == before.Count;
            for (int i = 0; same && i < before.Count; i++)
            {
                int at = parent.IndexOf(before[i]);
                same = at > 0 && parent[at - 1] == current[i];
            }
            if (same) return;
            foreach (var old in current) old.RemoveFromHierarchy();
            foreach (var button in before)
            {
                var gap = new VisualElement { name = RowBreak, pickingMode = PickingMode.Ignore };
                gap.style.width = Length.Percent(100);
                gap.style.height = 0;
                gap.style.flexShrink = 0;
                parent.Insert(parent.IndexOf(button), gap);
            }
        }

        // Building rows stack in one container (the bar's sub-section, or a nested group's); with the stock centring
        // a short row sits centred over a longer one. Left alignment lines every row up on the same left edge.
        private readonly HashSet<VisualElement> _aligned = new HashSet<VisualElement>();

        private void AlignRowsLeft(VisualElement container)
        {
            if (container == null || !_aligned.Add(container)) return;
            container.style.alignItems = Align.FlexStart;
            bool logged = false;
            container.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                if (logged) return;
                logged = true;
                Log.Info($"Rows container {container.name} at x={container.worldBound.xMin:0} w={container.worldBound.width:0}, " +
                         $"direction {container.resolvedStyle.flexDirection}, rows left-aligned.");
            });
        }

        // How many buttons of this width fit across the bottom bar (left section to right section), so a wrapped
        // group is as wide as the toolbar; 0 when the bar has no layout yet.
        private int ButtonsAcrossToolbar(float buttonWidth)
        {
            if (ToolbarSettings.NewLook && _main != null && !float.IsNaN(buttonWidth) && buttonWidth > 1)
            {
                float inside = _main.layout.width - LookInset - buttonWidth / 2;
                return float.IsNaN(inside) || inside <= 0 ? 0 : (int)(inside / buttonWidth);
            }
            var first = _left ?? _middle;
            var last = _right ?? _middle;
            if (first == null || last == null || float.IsNaN(buttonWidth) || buttonWidth <= 1) return 0;
            float across = last.worldBound.xMax - first.worldBound.xMin;
            return float.IsNaN(across) || across <= 0 ? 0 : (int)(across / buttonWidth);
        }

        // ---- Quick bar: edit button, search, favorites, recent ----

        private void BuildQuickBar()
        {
            // The column is as wide as its widest row (the edit hint); its empty area must not catch clicks
            // meant for the open group's tool row next to it, so only the rows themselves take the pointer.
            _quickBar = new VisualElement { name = "BetterToolbarQuickBar", pickingMode = PickingMode.Ignore };
            _quickBar.style.position = Position.Absolute;
            _quickBar.style.flexDirection = FlexDirection.Column;
            _quickBar.style.alignItems = Align.FlexStart;

            _editRow = Row();
            _editRow.style.display = DisplayStyle.None;
            var hint = new Label(T("BetterToolbar.EditHint"));
            hint.style.color = TextColor;
            hint.style.fontSize = 12;
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.maxWidth = 520;
            _editRow.Add(hint);
            _editRow.Add(TextButton(T("BetterToolbar.ShowAll"), ShowAll));
            _editRow.Add(TextButton(T("BetterToolbar.Reset"), ResetLayout));
            PanelStyle(_editRow);
            _quickBar.Add(_editRow);

            _sectionsBox = new VisualElement { name = "BetterToolbarSections", pickingMode = PickingMode.Ignore };
            _sectionsBox.style.alignItems = Align.FlexStart;
            _quickBar.Add(_sectionsBox);
            AddSettingsBox();

            var main = _mainRow = Row();
            PanelStyle(main);
            _grip = Grip();
            main.Add(_grip);
            _editButton = EditButton();
            main.Add(_editButton);
            _gearButton = GearButton();
            main.Add(_gearButton);
            _search = new TextField { name = "BetterToolbarSearch" };
            _search.AddToClassList("text-field");
            _search.style.width = 150;
            StyleField(_search, _size);
            _search.style.marginLeft = 4;
            AddPlaceholder(_search, T("BetterToolbar.Search"));
            _search.RegisterValueChangedCallback(evt => { _query = evt.newValue?.Trim() ?? string.Empty; RebuildButtons(); });
            _search.RegisterCallback<KeyDownEvent>(OnSearchKey, TrickleDown.TrickleDown);
            _search.RegisterCallback<FocusInEvent>(_ => _searchFocused = true);
            _search.RegisterCallback<FocusOutEvent>(_ => _searchFocused = false);
            main.Add(_search);
            _favoritesRow = Row();
            _favoritesRow.name = "BetterToolbarFavorites";
            _favoritesRow.style.minHeight = _size;
            main.Add(_favoritesRow);
            _dynamicRow = Row();
            main.Add(_dynamicRow);
            _quickBar.Add(main);

            _barRoot.Add(_quickBar);
            PlacePanel();
            // Game initializers: the search field then blocks game hotkeys while it has focus.
            _initializer.InitializeVisualElement(_quickBar);
            ApplyQuickBarSettings();
            RebuildButtons();
        }

        private void ApplyQuickBarSettings()
        {
            if (_quickBar == null) return;
            _quickBar.style.display = ToolbarSettings.ShowQuickBar || _editing ? DisplayStyle.Flex : DisplayStyle.None;
            if (!ToolbarSettings.ShowSearch && _query.Length > 0) _search.value = string.Empty;
            if (ToolbarSettings.QuickBarAlwaysOpen) _expanded = true;
            ApplyExpanded();
        }

        // Compact: only the grip and favorites. Edit, search and recent show while the grip or the open bar
        // is hovered, and stay while searching, editing or dragging.
        private void ApplyExpanded()
        {
            var shown = _expanded ? DisplayStyle.Flex : DisplayStyle.None;
            _editButton.style.display = shown;
            _gearButton.style.display = shown;
            _search.style.display = _expanded && ToolbarSettings.ShowSearch ? DisplayStyle.Flex : DisplayStyle.None;
            _dynamicRow.style.display = shown;
        }

        private void UpdateExpanded(Vector2 position, bool hasMouse)
        {
            bool over = hasMouse && (_grip.worldBound.Contains(position)
                                     || _expanded && Grow(_mainRow.worldBound, 6).Contains(position));
            bool expanded = _dragging ? _expanded : ToolbarSettings.QuickBarAlwaysOpen || over || _editing || _searchFocused || _query.Length > 0 || _panelDrag || _settingsOpen;
            if (expanded == _expanded) return;
            _expanded = expanded;
            ApplyExpanded();
        }

        private static Rect Grow(Rect rect, float by) =>
            new Rect(rect.xMin - by, rect.yMin - by, rect.width + 2 * by, rect.height + 2 * by);

        // ---- Moving the quick bar: docked on top of the toolbar, or anywhere on screen ----

        // Docked: just above the bar at PanelX. Free: PanelX from the bar's left, PanelY from its bottom edge.
        private void PlacePanel()
        {
            var screen = _barRoot.panel?.visualTree?.worldBound ?? Rect.zero;
            var bar = _barRoot.worldBound;
            if (_hold is Vector2 corner)
            {
                _quickBar.style.left = corner.x - bar.xMin;
                _quickBar.style.bottom = bar.yMax - corner.y;
                return;
            }
            float x = _layout.PanelX, y = _layout.PanelY;
            if (screen.width > 0 && !float.IsNaN(bar.xMin))
            {
                // A layout saved at another resolution must not leave the panel off screen.
                x = Mathf.Clamp(x, screen.xMin - bar.xMin, screen.xMax - bar.xMin - 40);
                y = Mathf.Clamp(y, 0, bar.yMax - screen.yMin - 40);
            }
            // A free quick bar must not cover the open group: while one is open, it sits just above the bar when it would
            // overlap. The saved place is not changed; a drag keeps its own place.
            if (!_layout.PanelDocked && !_panelDrag && _openRow != null && _main != null)
            {
                float height = _quickBar.worldBound.height;
                if (height > 0 && y < bar.height && y + height > _main.worldBound.height)
                    y = Math.Min(bar.height + 4, bar.yMax - screen.yMin - height);
            }
            _quickBar.style.left = x;
            _quickBar.style.bottom = _layout.PanelDocked ? Length.Percent(100) : new Length(y);
        }

        private void StartPanelDrag(PointerDownEvent evt)
        {
            if (evt.button != 0 || _resizing) return;
            var box = _quickBar.worldBound;
            _panelGrab = (Vector2)evt.position - new Vector2(box.xMin, box.yMax);
            _panelDrag = true;
            _hold = null;
            _quickBar.style.opacity = 0.75f;
            evt.StopPropagation();
        }

        // The panel's bottom-left corner follows the mouse; near the top of the toolbar it snaps onto it.
        private void PollPanelDrag(Vector2 position, bool pressed)
        {
            if (!_panelDrag) return;
            if (!pressed)
            {
                _panelDrag = false;
                _quickBar.style.opacity = StyleKeyword.Null;
                _layout.SaveIfChanged(_layoutPath);
                Log.Info($"Quick bar {(_layout.PanelDocked ? "docked" : "placed")} at x={_layout.PanelX:0} y={_layout.PanelY:0}");
                return;
            }
            var bar = _barRoot.worldBound;
            var corner = position - _panelGrab;
            bool docked = corner.y > bar.yMin - SnapDistance;
            _layout.SetPanel(docked, corner.x - bar.xMin, bar.yMax - corner.y);
            PlacePanel();
        }

        private void OnSearchKey(KeyDownEvent evt)
        {
            if (evt.keyCode == KeyCode.Escape)
            {
                _search.value = string.Empty;
                _search.Blur();
                evt.StopPropagation();
            }
            else if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            {
                var first = SearchResults().FirstOrDefault();
                _search.value = string.Empty;
                _search.Blur();
                first?.Tool.Select();
                evt.StopPropagation();
            }
        }

        private IEnumerable<Item> SearchResults()
        {
            if (_query.Length == 0) return Enumerable.Empty<Item>();
            return _items.Where(i => i.Tool != null && OnBar(i) && ToolEnabled(i.Tool))
                .Select(i => (Item: i, Rank: SearchMatch.Rank(_query, NameOf(i), DesignNames(i))))
                .Where(m => m.Rank != SearchMatch.None).OrderBy(m => m.Rank).Select(m => m.Item).Take(14);
        }

        // Other names a button is found by: its design group and the group's designs that are off the bar.
        private IEnumerable<string> DesignNames(Item item)
        {
            if (!_designGroupOf.TryGetValue(item, out var group)) return Enumerable.Empty<string>();
            return _designGroupOf.Where(d => d.Value == group && !OnBar(d.Key) && ToolEnabled(d.Key.Tool))
                .Select(d => NameOf(d.Key)).Prepend(SearchMatch.Words(group));
        }

        // A managed element that is drawn: a group button only when the game shows it (its inner wrapper is hidden otherwise).
        private bool Shown(VisualElement element) =>
            _byRoot.TryGetValue(element, out var item) && element.resolvedStyle.display != DisplayStyle.None
            && (item.Group == null || item.Group.IsVisible);

        // Another mod can take a button off the bar and put it back later (see Setup).
        private static bool OnBar(Item item) => item.Root.parent != null;

        private static bool ToolEnabled(ToolButton button)
        {
            try { return Reflect.Get<bool>(button, "ToolEnabled"); }
            catch { return true; }
        }

        // Favorites always; then search results while searching, else recent tools.
        private void RebuildButtons()
        {
            if (_favoritesRow == null) return;
            ClearDragVisuals();
            _clones.Clear();
            _favoritesRow.Clear();
            _dynamicRow.Clear();
            foreach (var key in _layout.Favorites)
            {
                if (_byKey.TryGetValue(key, out var item) && item.Tool != null && ToolEnabled(item.Tool))
                    _favoritesRow.Add(Clone(item, true));
            }
            // Counted by what shows: a saved favorite may not exist in this game.
            if (_favoritesRow.childCount == 0 && _editing) _favoritesRow.Add(NoFavorites());
            IEnumerable<Item> extra;
            if (_query.Length > 0) extra = SearchResults();
            // Recent is left out while editing: the row is long and would cover the open group's tools.
            else if (ToolbarSettings.RecentCount > 0 && !_editing)
                extra = _layout.Recent.Where(k => !_layout.IsFavorite(k) && _byKey.ContainsKey(k)).Select(k => _byKey[k])
                    .Where(i => i.Tool != null && ToolEnabled(i.Tool) && !IsCursorTool(i.Tool.Tool)).Take(ToolbarSettings.RecentCount);
            else extra = Enumerable.Empty<Item>();
            var list = extra.ToList();
            if (list.Count > 0)
            {
                var label = new Label(T(_query.Length > 0 ? "BetterToolbar.Results" : "BetterToolbar.Recent"));
                label.style.color = Muted;
                label.style.fontSize = 11;
                label.style.marginLeft = 8;
                label.style.marginRight = 2;
                label.pickingMode = PickingMode.Ignore;
                _dynamicRow.Add(label);
            }
            else if (_query.Length > 0)
            {
                var none = new Label(T("BetterToolbar.NoResults"));
                none.style.color = Muted;
                none.style.marginLeft = 8;
                _dynamicRow.Add(none);
            }
            foreach (var item in list) _dynamicRow.Add(Clone(item, false));
            RebuildSections();
        }

        private Label NoFavorites()
        {
            var empty = new Label(T("BetterToolbar.NoFavorites"));
            empty.style.color = Muted;
            empty.style.fontSize = 12;
            empty.style.marginLeft = 6;
            empty.pickingMode = PickingMode.Ignore;
            return empty;
        }

        // A copy of a stock tool or group button (same template and icon) that does the same thing.
        private VisualElement Clone(Item item, bool favorite)
        {
            var tool = item.Tool;
            var clone = MakeButton(FindIcon(item.Root), NameOf(item), () =>
            {
                if (_editing && favorite) return; // edit mode: favorites are dragged or unpinned, not used
                if (tool != null) tool.Select();
                else item.Group.Select();
                if (_query.Length > 0) _search.value = string.Empty;
            });
            if (tool != null && tool.IsActive) Inner(clone).AddToClassList(ActiveClass);
            clone.userData = item.Key; // a copy can be dragged onto favorites; favorites also reorder by it
            if (favorite && _editing) AddBadges(clone, item, true);
            if (tool != null) _clones.Add((clone, tool));
            return clone;
        }

        private VisualElement MakeButton(StyleBackground icon, string name, Action onClick)
        {
            VisualElement button;
            try
            {
                button = _loader.LoadVisualElement("Common/BottomBar/ToolButton");
                var image = button.Q("ToolImage");
                if (image != null) image.style.backgroundImage = icon;
            }
            catch (Exception e)
            {
                Log.Warning("Tool button template unavailable; using a text button. " + e.Message);
                button = TextButton(name, null);
            }
            button.style.flexShrink = 0;
            var tooltip = button.Q<Label>("Tooltip");
            if (tooltip != null)
            {
                tooltip.text = name;
                tooltip.style.display = DisplayStyle.None;
                button.RegisterCallback<MouseEnterEvent>(_ => tooltip.style.display = DisplayStyle.Flex);
                button.RegisterCallback<MouseLeaveEvent>(_ => tooltip.style.display = DisplayStyle.None);
            }
            else Tip(button, name);
            button.RegisterCallback<ClickEvent>(_ =>
            {
                try { onClick(); }
                catch (Exception e) { Log.Warning("Button action failed (" + name + "): " + e); }
            });
            return Shrink(button);
        }

        // The icon of a stock button: the first element in it with an inline background image.
        private static StyleBackground FindIcon(VisualElement root)
        {
            var image = root.Q("ToolImage");
            if (image != null && image.style.backgroundImage.keyword == StyleKeyword.Undefined) return image.style.backgroundImage;
            foreach (var element in root.Query<VisualElement>().ToList())
                if (element.style.backgroundImage.keyword == StyleKeyword.Undefined) return element.style.backgroundImage;
            return new StyleBackground(StyleKeyword.Null);
        }

        // ---- Sections from other mods (blueprints and the C# API) ----

        private sealed class Section
        {
            internal string Id;
            internal string Title;
            internal int Order;
            internal List<ToolbarEntry> Entries;
        }

        private List<Section> CollectSections()
        {
            var sections = new List<Section>();
            if (_sectionSpecs == null)
            {
                try { _sectionSpecs = _specs.GetSpecs<ToolbarSectionSpec>().ToList(); }
                catch (Exception e)
                {
                    Log.Warning("Toolbar section blueprints not read: " + e.Message);
                    _sectionSpecs = new List<ToolbarSectionSpec>();
                }
            }
            foreach (var spec in _sectionSpecs)
            {
                if (string.IsNullOrEmpty(spec.Id)) continue;
                var entries = spec.Entries.IsDefault ? new List<ToolbarEntry>() : spec.Entries.Select(ToolbarEntry.Button).ToList();
                sections.Add(new Section { Id = spec.Id, Title = string.IsNullOrEmpty(spec.TitleLocKey) ? spec.Id : SafeT(spec.TitleLocKey), Order = spec.Order, Entries = entries });
            }
            foreach (var registered in ToolbarSections.All)
            {
                try
                {
                    sections.RemoveAll(s => s.Id == registered.Id); // code wins over a blueprint with the same id
                    sections.Add(new Section { Id = registered.Id, Title = registered.Title ?? registered.Id, Order = registered.Order,
                        Entries = (registered.GetEntries() ?? Enumerable.Empty<ToolbarEntry>()).Where(e => e != null).ToList() });
                }
                catch (Exception e)
                {
                    Log.Warning("Section " + registered.Id + " skipped: " + e.Message);
                }
            }
            return sections.OrderBy(s => s.Order).ThenBy(s => s.Id, StringComparer.Ordinal).ToList();
        }

        // Entry names: our keys, a building blueprint name, a group id or a Moddable Tool Groups id.
        private Item Resolve(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            foreach (var candidate in new[] { key, "bo:" + key, "g:" + key, "id:" + key })
                if (_byKey.TryGetValue(candidate, out var item)) return item;
            return null;
        }

        private void RebuildSections()
        {
            if (_sectionsBox == null) return;
            _sectionsBox.Clear();
            foreach (var section in CollectSections())
            {
                string hideKey = "s:" + section.Id, collapseKey = "collapsed:s:" + section.Id;
                bool hidden = _layout.IsHidden(hideKey);
                if (hidden && !_editing) continue;
                var row = Row();
                PanelStyle(row, ToolbarSettings.NewLook);
                if (hidden) row.style.opacity = 0.35f;
                bool collapsed = _layout.IsHidden(collapseKey);
                var title = TextButton((collapsed ? "+ " : "- ") + section.Title, () =>
                {
                    _layout.SetHidden(collapseKey, !_layout.IsHidden(collapseKey));
                    RebuildSections();
                });
                Tip(title, T("BetterToolbar.SectionTip"));
                row.Add(title);
                if (_editing)
                    row.Add(Badge(hidden ? "+" : "-", hidden ? ShowColor : HideColor, T("BetterToolbar.HideSectionTip"), () =>
                    {
                        _layout.SetHidden(hideKey, !_layout.IsHidden(hideKey));
                        RebuildSections();
                    }));
                int shown = 0;
                if (!collapsed)
                {
                    foreach (var entry in section.Entries)
                    {
                        VisualElement button = null;
                        if (entry.OnClick != null) button = MakeButton(entry.Icon != null ? new StyleBackground(entry.Icon) : new StyleBackground(StyleKeyword.Null), entry.Tooltip ?? entry.Id, entry.OnClick);
                        else if (Resolve(entry.ButtonKey) is Item item && (item.Tool != null ? ToolEnabled(item.Tool) : item.Group != null)) button = Clone(item, false);
                        if (button == null) continue;
                        row.Add(button);
                        shown++;
                    }
                }
                // A section with nothing to show for this faction stays out of the way (unless collapsed or editing).
                if (shown == 0 && !collapsed && !_editing) continue;
                _sectionsBox.Add(row);
            }
        }

        private void OnSectionsChanged()
        {
            if (_ready) RebuildSections();
        }

        [OnEvent]
        public void OnToolEntered(ToolEnteredEvent toolEnteredEvent)
        {
            if (!_ready) return;
            foreach (var (clone, tool) in _clones)
                if (tool.Tool == toolEnteredEvent.Tool) Inner(clone).AddToClassList(ActiveClass);
            var item = _items.FirstOrDefault(i => i.Tool != null && i.Tool.Tool == toolEnteredEvent.Tool);
            // Another mod may just have put this button in the place of another one: rows and filters count again.
            if (item?.Tags != null && item.Container == _openContainer && !_dragging
                && _items.Any(i => i.Container == item.Container && !OnBar(i))) ApplyFilter();
            // Escape and right-click return to the cursor tool; it is not a building pick, so keep it out of Recent.
            if (item == null || ToolbarSettings.RecentCount == 0 || IsCursorTool(toolEnteredEvent.Tool)) return;
            var before = _layout.Recent.Count > 0 ? _layout.Recent[0] : null;
            _layout.Touch(item.Key, 12);
            if (before != item.Key && _query.Length == 0 && !_dragging) RebuildButtons();
        }

        [OnEvent]
        public void OnToolExited(ToolExitedEvent toolExitedEvent)
        {
            foreach (var (clone, tool) in _clones)
                if (tool.Tool == toolExitedEvent.Tool) Inner(clone).RemoveFromClassList(ActiveClass);
        }

        // ---- Edit mode ----

        private void SetEditing(bool editing)
        {
            _editing = editing;
            _editRow.style.display = editing ? DisplayStyle.Flex : DisplayStyle.None;
            _editButton.style.backgroundColor = editing ? Gold : new Color(0.20f, 0.18f, 0.15f);
            foreach (var item in _items)
            {
                item.Badges?.RemoveFromHierarchy();
                // A group the game does not show has a button of no size: its badge would hang below the last row.
                bool shown = item.Group == null || item.Group.IsVisible;
                item.Badges = editing && shown ? AddBadges(item.Root, item, false) : null;
            }
            if (!editing)
            {
                _layout.SaveIfChanged(_layoutPath);
                _settingsOpen = false;
            }
            ApplyQuickBarSettings();
            RefreshVisibility();
            ApplyFilter();
            RebuildButtons();
            RebuildGroupPanel();
            RefreshSettingsBox();
            WrapRowsSoon();
        }

        [OnEvent]
        public void OnDevModeToggled(DevModeToggledEvent devModeToggledEvent) => WrapRowsSoon();

        // Buttons were shown or hidden. A wrapped row has a fixed width, so its own geometry may not change and its
        // callback may not run: count again once the new styles are resolved.
        private void WrapRowsSoon()
        {
            if (!_ready) return;
            _barRoot.schedule.Execute(() => { if (_items.Count > 0) ApplyRows(); }).ExecuteLater(50);
        }

        // Small corner buttons on each managed button: hide/show (left) and pin/unpin (right).
        private VisualElement AddBadges(VisualElement root, Item item, bool favorite)
        {
            var overlay = new VisualElement { name = "BetterToolbarBadges", pickingMode = PickingMode.Ignore };
            overlay.style.position = Position.Absolute;
            overlay.style.left = 0;
            overlay.style.right = 0;
            overlay.style.top = 0;
            overlay.style.flexDirection = FlexDirection.Row;
            overlay.style.justifyContent = Justify.SpaceBetween;
            if (favorite)
            {
                overlay.Add(new VisualElement { pickingMode = PickingMode.Ignore });
                // Smaller and over the corner: a favorite is half the size of a toolbar button.
                var unpin = Badge("x", HideColor, T("BetterToolbar.Unpin"), () => { _layout.SetFavorite(item.Key, false); RebuildButtons(); });
                unpin.style.width = 12;
                unpin.style.height = 12;
                unpin.style.fontSize = 9;
                unpin.style.marginRight = -3;
                unpin.style.marginTop = -3;
                overlay.Add(unpin);
            }
            else
            {
                Button hide = null;
                hide = Badge(_layout.IsHidden(item.Key) ? "+" : "-", _layout.IsHidden(item.Key) ? ShowColor : HideColor,
                    T("BetterToolbar.HideTip"), () =>
                    {
                        bool hidden = !_layout.IsHidden(item.Key);
                        _layout.SetHidden(item.Key, hidden);
                        hide.text = hidden ? "+" : "-";
                        hide.style.backgroundColor = hidden ? ShowColor : HideColor;
                        item.Root.style.opacity = hidden ? 0.35f : StyleKeyword.Null;
                    });
                overlay.Add(hide);
                if (item.Tool != null)
                {
                    Button pin = null;
                    pin = Badge("*", _layout.IsFavorite(item.Key) ? Gold : new Color(0.25f, 0.25f, 0.25f), T("BetterToolbar.PinTip"), () =>
                    {
                        _layout.SetFavorite(item.Key, !_layout.IsFavorite(item.Key));
                        pin.style.backgroundColor = _layout.IsFavorite(item.Key) ? Gold : new Color(0.25f, 0.25f, 0.25f);
                        RebuildButtons();
                    });
                    overlay.Add(pin);
                }
            }
            root.Add(overlay);
            return overlay;
        }

        private Button Badge(string text, Color color, string tooltip, Action action)
        {
            var badge = new Button { text = text, name = "BetterToolbarBadge" };
            Tip(badge, tooltip);
            badge.style.width = 16;
            badge.style.height = 16;
            badge.style.marginLeft = 0;
            badge.style.marginRight = 0;
            badge.style.marginTop = 0;
            badge.style.paddingLeft = 0;
            badge.style.paddingRight = 0;
            badge.style.paddingTop = 0;
            badge.style.paddingBottom = 0;
            badge.style.fontSize = 12;
            badge.style.color = Color.white;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.backgroundColor = color;
            Border(badge, Color.black);
            // Act on click and stop it here, so the stock button under it does not also react.
            badge.RegisterCallback<ClickEvent>(evt => { evt.StopPropagation(); action(); });
            badge.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());
            return badge;
        }

        private void ShowAll()
        {
            foreach (var item in _items) _layout.SetHidden(item.Key, false);
            _layout.UnhideAll("f:"); // the strip's hidden filters
            SetEditing(true);
        }

        private void ResetLayout()
        {
            _layout.Reset();
            FindTags();
            // Stock order comes back on the next load; hidden, favorites and recent reset now.
            SetEditing(true);
        }

        // ---- Drag and drop (edit mode) ----

        private void RegisterDragHandlers()
        {
            _barRoot.RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            _barRoot.RegisterCallback<PointerMoveEvent>(OnPointerMove, TrickleDown.TrickleDown);
            _barRoot.RegisterCallback<PointerUpEvent>(OnPointerUp, TrickleDown.TrickleDown);
            // Only our own loss of the pointer cancels: taking it from the stock button sends that button a
            // capture-out too, which bubbles up here and must not end the drag that just started.
            _barRoot.RegisterCallback<PointerCaptureOutEvent>(evt => { if (evt.target == _barRoot) CancelDrag(); });
            _barRoot.RegisterCallback<ClickEvent>(evt =>
            {
                if (!_swallowClick) return;
                _swallowClick = false;
                evt.StopPropagation();
            }, TrickleDown.TrickleDown);
        }

        private void OnPointerDown(PointerDownEvent evt)
        {
            _swallowClick = false; // a drop that produced no click must not eat this new press
            if (ToolbarSettings.MoveOnlyInEdit && !_editing) return;
            // Drag works in and out of edit mode; a press that does not move 10 px stays a normal click.
            if (evt.button != 0 || _panelDrag || _resizing || IsHandle(evt.target as VisualElement) || IsBadge(evt.target as VisualElement)) return;
            if (!TryFindDraggable(evt.target as VisualElement, out _dragRoot, out _dragKey, out _dragContainer)) return;
            _dragStart = evt.position;
            _dragging = false;
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (_dragRoot == null || _dragging) return;
            if (((Vector2)evt.position - _dragStart).sqrMagnitude < 100) return;
            StartDrag(evt.pointerId);
        }

        private void StartDrag(int? pointerId)
        {
            if (_resizing || _panelDrag || _pressed != Edge.None) return; // one drag at a time
            int id = pointerId ?? PointerId.mousePointerId;
            _dragging = true;
            _dragRoot.style.opacity = 0.5f;
            BeginDragVisuals();
            // The stock button holds the pointer from its press; taking it stops that button's click on release.
            _barRoot.CapturePointer(id);
        }

        private void OnPointerUp(PointerUpEvent evt)
        {
            if (_dragRoot == null) return;
            if (_barRoot.HasPointerCapture(evt.pointerId)) _barRoot.ReleasePointer(evt.pointerId);
            // A quick drag can start and end between two frames; the release place is exact here, so it still counts.
            if (!_dragging && !_resizing && !_panelDrag && ((Vector2)evt.position - (Vector2)_dragStart).sqrMagnitude >= 100) _dragging = true;
            if (_dragging) evt.StopPropagation();
            FinishDrag(evt.position);
        }

        // The game sends the bar no pointer-move events while a stock button is held (seen in game), and the
        // release may not arrive either, so the drag follows the mouse state each frame.
        private void PollMouse()
        {
            if (_barRoot?.panel == null) return;
            var mouse = UnityEngine.InputSystem.Mouse.current; // the game reads input through the Input System package
            if (mouse == null) { UpdateExpanded(Vector2.zero, false); return; }
            var screen = mouse.position.ReadValue();
            var position = RuntimePanelUtils.ScreenToPanel(_barRoot.panel, new Vector2(screen.x, Screen.height - screen.y));
            _pointer = position;
            bool pressed = mouse.leftButton.isPressed;
            PollDragRelease(position, pressed);
            UpdateDragVisuals(position);
            PollPanelDrag(position, pressed);
            PollResize(position, pressed);
            UpdateHandles(position);
            UpdateExpanded(position, true);
            FollowHold(position, pressed);
            HoldTooltips(_dragging || _resizing || _panelDrag);
        }

        private void PollDragRelease(Vector2 position, bool pressed)
        {
            if (_dragRoot == null) return;
            if (pressed)
            {
                if (!_dragging && (position - (Vector2)_dragStart).sqrMagnitude >= 100) StartDrag(null);
                return;
            }
            FinishDrag(position);
        }

        private void FinishDrag(Vector2 position)
        {
            var dragged = _dragRoot;
            bool dragging = _dragging;
            _dragRoot = null;
            _dragging = false;
            // Before the visuals go: without its hint an empty favorites row has no size, and the drop would miss it.
            var spot = dragging ? DropSpotAt(dragged, _dragKey, _dragContainer, position) : default;
            ClearDragVisuals();
            dragged.style.opacity = _editing && _byRoot.TryGetValue(dragged, out var draggedItem) && _layout.IsHidden(draggedItem.Key) ? 0.35f : StyleKeyword.Null;
            if (!dragging) return;
            _swallowClick = true;
            ApplyDrop(spot, dragged, _dragKey, _dragContainer);
        }

        // The pointer was taken away mid-drag (focus lost, another capture): drop nothing, restore the look.
        private void CancelDrag()
        {
            if (_dragRoot == null) return;
            ClearDragVisuals();
            var dragged = _dragRoot;
            _dragRoot = null;
            _dragging = false;
            dragged.style.opacity = _editing && _byRoot.TryGetValue(dragged, out var item) && _layout.IsHidden(item.Key) ? 0.35f : StyleKeyword.Null;
        }

        // The managed button (or favorite) that contains the element, walking up the hierarchy.
        private bool TryFindDraggable(VisualElement element, out VisualElement root, out string key, out string container)
        {
            for (var e = element; e != null && e != _barRoot; e = e.parent)
            {
                if (_byRoot.TryGetValue(e, out var item) && item.Container != null)
                {
                    root = e; key = item.Key; container = item.Container;
                    return true;
                }
                if (e.parent == _favoritesRow && e.userData is string favoriteKey)
                {
                    root = e; key = favoriteKey; container = ToolbarLayout.FavoritesContainer;
                    return true;
                }
                if (IsDraggableFilter(e))
                {
                    root = e; key = (string)e.userData; container = FilterContainer();
                    return true;
                }
                if (e.userData is string copyKey && _byKey.ContainsKey(copyKey) && (e.parent == _dynamicRow || IsInside(e, _sectionsBox)))
                {
                    root = e; key = copyKey; container = CopyContainer;
                    return true;
                }
            }
            root = null; key = null; container = null;
            return false;
        }

        private const string CopyContainer = "copy";

        private static bool IsCursorTool(object tool) => tool?.GetType().Name == "CursorTool";

        private static bool IsBadge(VisualElement element)
        {
            for (var e = element; e != null; e = e.parent)
                if (e.name == "BetterToolbarBadge") return true;
            return false;
        }

        private static bool IsInside(VisualElement element, VisualElement ancestor)
        {
            for (var e = element; e != null; e = e.parent)
                if (e == ancestor) return true;
            return false;
        }

        // ---- Settings and fallback ----

        private void OnSettingsChanged()
        {
            if (!_ready) return;
            // A setting that resizes the toolbar must not move the settings away from under the mouse.
            if (_settingsOpen && _hold == null && _quickBar.worldBound.Contains(_pointer))
                _hold = new Vector2(_quickBar.worldBound.xMin, _quickBar.worldBound.yMax);
            // "Mod buildings on their own rows" switched on: every group is sorted by mod again.
            if (ToolbarSettings.RowPerMod && !_rowPerMod) { _layout.ClearMixed(); _layout.SaveIfChanged(_layoutPath); }
            _rowPerMod = ToolbarSettings.RowPerMod;
            ApplyQuickBarSettings();
            ApplyRows();
            RebuildButtons();
            ApplyLook();
            UpdateGroupPanel();
            RefreshSettingsBox();
        }

        private bool _rowPerMod = true; // the setting at the last change

        // Ends when the mouse leaves the quick bar or the settings close: it goes back to its own place.
        private void FollowHold(Vector2 position, bool pressed)
        {
            if (_hold == null) return;
            if (!_settingsOpen || !pressed && !Grow(_quickBar.worldBound, 6).Contains(position)) _hold = null;
            PlacePanel();
        }

        private void RestoreStock()
        {
            try
            {
                HoldTooltips(false);
                _editing = false;
                ClearDragVisuals();
                ReleaseFilters();
                RestoreGroupPanel();
                CancelResize();
                ClearLook();
                RemoveHandles();
                foreach (var tooltip in _lifted.Keys.ToList()) DropTooltip(tooltip);
                if (_description != null) _description.style.translate = StyleKeyword.Null;
                _tooltipLayer?.RemoveFromHierarchy();
                _quickBar?.RemoveFromHierarchy();
                foreach (var item in _items)
                {
                    item.Badges?.RemoveFromHierarchy();
                    item.Root.style.opacity = StyleKeyword.Null;
                }
                foreach (var root in _forcedHidden) root.style.display = StyleKeyword.Null;
                _forcedHidden.Clear();
                foreach (var row in _containerOf.Keys)
                    foreach (var gap in row.Children().Where(c => c.name == RowBreak).ToList()) gap.RemoveFromHierarchy();
                foreach (var container in _aligned) container.style.alignItems = StyleKeyword.Null;
                _aligned.Clear();
                _items.Clear();
                _byButton.Clear();
            }
            catch (Exception e)
            {
                Log.Warning("Restore failed: " + e.Message);
            }
        }

        // ---- Small UI helpers ----

        // The game's own tooltip (UI Toolkit's tooltip property is not shown in game panels).
        private void Tip(VisualElement element, string text)
        {
            try { _tooltips.Register(element, text); }
            catch (Exception e) { Log.Warning("Tooltip not registered: " + e.Message); }
        }

        // Pencil icon (mod Sprites/BetterToolbar/Edit.png); its tooltip says Edit toolbar / Done. Lit while editing.
        private Button EditButton() =>
            IconButton("BetterToolbarEdit", "Sprites/BetterToolbar/Edit", () => SetEditing(!_editing),
                () => T(_editing ? "BetterToolbar.Done" : "BetterToolbar.Edit"), "E");

        // A square icon button of the quick bar: the mod sprite (or a letter when it does not load), a tooltip, a click.
        private Button IconButton(string name, string sprite, Action onClick, Func<string> tooltip, string letter)
        {
            var button = new Button(onClick) { name = name };
            button.style.width = _size;
            button.style.height = _size;
            button.style.marginLeft = 2;
            button.style.marginRight = 2;
            button.style.backgroundColor = new Color(0.20f, 0.18f, 0.15f);
            Border(button, Gold);
            Sprite icon = null;
            try { icon = _assets.LoadSafe<Sprite>(sprite); }
            catch (Exception e) { Log.Warning("Icon " + sprite + " not loaded: " + e.Message); }
            if (icon != null)
            {
                var image = new VisualElement { pickingMode = PickingMode.Ignore };
                image.style.flexGrow = 1;
                image.style.backgroundImage = new StyleBackground(icon);
                button.Add(image);
            }
            else button.text = letter;
            try { _tooltips.RegisterUpdatable(button, tooltip); }
            catch (Exception e) { Log.Warning("Tooltip not registered: " + e.Message); }
            return button;
        }

        // Six-dot handle: hover opens the quick bar, dragging moves it.
        private VisualElement Grip()
        {
            var grip = new VisualElement { name = "BetterToolbarGrip" };
            grip.style.width = Mathf.Round(_size * 0.7f);
            grip.style.height = _size;
            grip.style.marginRight = 2;
            Sprite icon = null;
            try { icon = _assets.LoadSafe<Sprite>("Sprites/BetterToolbar/Grip"); }
            catch (Exception e) { Log.Warning("Grip icon not loaded: " + e.Message); }
            if (icon != null) grip.style.backgroundImage = new StyleBackground(icon);
            else
            {
                var dots = new Label(":::") { pickingMode = PickingMode.Ignore };
                dots.style.color = Gold;
                grip.Add(dots);
            }
            Tip(grip, T("BetterToolbar.Grip"));
            grip.RegisterCallback<PointerDownEvent>(StartPanelDrag);
            return grip;
        }

        // Quick bar copies are half the stock size. The stock template keeps fixed sizes inside (resizing its
        // box did not shrink it in game), so the whole button is scaled down inside a holder of the small size.
        private VisualElement Shrink(VisualElement button)
        {
            var holder = new VisualElement { name = "BetterToolbarHolder" };
            holder.style.flexShrink = 0;
            holder.style.width = _size;
            holder.style.height = _size;
            holder.style.marginLeft = 1;
            holder.style.marginRight = 1;
            button.style.position = Position.Absolute;
            button.style.left = 0;
            button.style.top = 0;
            button.style.transformOrigin = new TransformOrigin(0, 0, 0);
            button.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                float height = evt.newRect.height;
                if (float.IsNaN(height) || height <= 0) return;
                float k = Mathf.Min(1, _size / height);
                button.style.scale = new Scale(new Vector3(k, k, 1));
                holder.style.width = Mathf.Round(evt.newRect.width * k);
            });
            holder.Add(button);
            return holder;
        }

        // The stock button inside a quick bar copy (it carries the game's active-tool style).
        private static VisualElement Inner(VisualElement clone) =>
            clone.name == "BetterToolbarHolder" && clone.childCount > 0 ? clone[0] : clone;

        private string T(string key) => SafeT(key);

        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            return row;
        }

        // followLook: the new look's background and edge colors (ToolbarService.Look.cs); false = the stock panel.
        private static void PanelStyle(VisualElement element, bool followLook = false)
        {
            element.style.backgroundColor = followLook ? BackColor : Panel;
            Border(element, followLook ? EdgeColor : Gold);
            element.style.paddingLeft = 4;
            element.style.paddingRight = 4;
            element.style.paddingTop = 2;
            element.style.paddingBottom = 2;
            element.style.marginBottom = 2;
        }

        private static Button TextButton(string text, Action action)
        {
            var button = new Button { text = text };
            if (action != null) button.clicked += action;
            button.style.backgroundColor = new Color(0.20f, 0.18f, 0.15f);
            button.style.color = TextColor;
            button.style.height = 26;
            button.style.marginLeft = 2;
            button.style.marginRight = 2;
            Border(button, Gold);
            return button;
        }

        private static void Border(VisualElement element, Color color)
        {
            element.style.borderTopWidth = 1;
            element.style.borderBottomWidth = 1;
            element.style.borderLeftWidth = 1;
            element.style.borderRightWidth = 1;
            element.style.borderTopColor = color;
            element.style.borderBottomColor = color;
            element.style.borderLeftColor = color;
            element.style.borderRightColor = color;
        }

        // The game's text field, cut down to a quick bar row of the given size (search box and filter name field).
        private static void StyleField(TextField field, float size)
        {
            field.style.height = size;
            field.style.fontSize = Mathf.Max(10, Mathf.Round(size / 2));
            // The game's text-field style sets a taller input inside; keep it inside the small box.
            foreach (var part in field.Query<VisualElement>().ToList())
            {
                part.style.minHeight = StyleKeyword.Null;
                part.style.maxHeight = size;
                part.style.paddingTop = 0;
                part.style.paddingBottom = 0;
                part.style.marginTop = 0;
                part.style.marginBottom = 0;
            }
            field.style.backgroundColor = new Color(0.08f, 0.12f, 0.10f, 0.95f);
            field.style.color = TextColor;
            Border(field, Gold);
        }

        private static void AddPlaceholder(TextField field, string text)
        {
            var hint = new Label(text) { pickingMode = PickingMode.Ignore };
            hint.style.color = Muted;
            hint.style.position = Position.Absolute;
            hint.style.left = 6;
            hint.style.top = 0;
            hint.style.bottom = 0;
            hint.style.unityTextAlign = TextAnchor.MiddleLeft;
            field.Add(hint);
            bool focused = false;
            Action update = () => hint.style.display = !focused && string.IsNullOrEmpty(field.value) ? DisplayStyle.Flex : DisplayStyle.None;
            field.RegisterValueChangedCallback(_ => update());
            field.RegisterCallback<FocusInEvent>(_ => { focused = true; update(); });
            field.RegisterCallback<FocusOutEvent>(_ => { focused = false; update(); });
            update();
        }

        // Compact tree dump for Player.log (names and classes, 3 levels), to check the layout in game.
        private static string Describe(VisualElement element, int depth)
        {
            var text = (element.name ?? "") + "[" + string.Join(".", element.GetClasses()) + "]";
            if (depth >= 2 || element.childCount == 0) return text;
            return text + "{" + string.Join(", ", element.Children().Take(8).Select(c => Describe(c, depth + 1))) +
                   (element.childCount > 8 ? ", +" + (element.childCount - 8) : "") + "}";
        }
    }
}
