using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Timberborn.BlockObjectTools;
using Timberborn.BlueprintSystem;
using Timberborn.NeedSpecs;
using Timberborn.SingletonSystem;
using Timberborn.ToolSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberbornBetterToolbar
{
    // Filters of an open group: the header and the filter strip above its buildings, and the sources and types the
    // strip filters by. Refreshed from events (a group opened or closed, a filter clicked), never per frame.
    public sealed partial class ToolbarService
    {
        private const string SourceBase = "base";
        private const string SourceMod = "mod:";
        private const string TypePrefix = "type:";
        // userData of a filter box in the strip: FilterData + its tag. Filter boxes are the only strip children with it.
        private const string FilterData = "filter:";
        private const float DoubleClickSeconds = 0.35f;
        private static readonly Color DarkEdge = new Color(0.13f, 0.10f, 0.07f); // the thin edge of every filter box
        private bool _greenTileFound;           // StockTile's green picture, once found
        private StyleBackground _greenTile;
        private bool _tileRetryPending;

        private sealed class FilterEntry
        {
            internal string Tag;
            internal readonly List<Item> Items = new List<Item>();
        }

        // ToolbarSubgroupSpec entries in blueprint order: id and title key.
        private readonly List<(string Id, string Title)> _subgroups = new List<(string Id, string Title)>();
        // Building to the id of the ToolbarSubgroupSpec that names it.
        private readonly Dictionary<Item, string> _subgroupOf = new Dictionary<Item, string>();
        // Design group of a building whose mod keeps one button for several designs.
        private readonly Dictionary<Item, string> _designGroupOf = new Dictionary<Item, string>();
        private Dictionary<string, string> _needGroupOf;

        private VisualElement _groupPanel;      // takes the place of SubSection in the bar root
        private VisualElement _groupHeader;
        private VisualElement _subSection;      // the bar's SubSection, moved inside _groupPanel
        // Building rows of the bar's SubSection, as they were before the panel took them (position, bottom, left, translate).
        private readonly Dictionary<VisualElement, (StyleEnum<Position> position, StyleLength bottom, StyleLength left, StyleTranslate translate)> _flowedRows
            = new Dictionary<VisualElement, (StyleEnum<Position>, StyleLength, StyleLength, StyleTranslate)>();
        private float _subMargin;               // top margin given to SubSection for a nested group's row (ToolbarService.cs)
        private bool _layoutLogged;             // the open group's layout is logged once per session
        private VisualElement _subParent;       // where SubSection was
        private int _subIndex;
        private VisualElement _filterRow;
        private VisualElement _filterEditRow;
        private VisualElement _openRow;         // building row of the open group, or null
        private string _openContainer;          // its container key: "in:" + group key
        private Item _openOwner;                // the open group
        private GroupFilter _filter;
        private IVisualElementScheduledItem _groupSchedule;
        private Vector2 _pointer;               // last mouse position in panel coordinates, from PollMouse
        private string _lastFilterTag;
        private float _lastFilterTime = -10;
        private string _selectedTag;            // filter picked for renaming (edit mode)
        private TextField _filterName;
        private Button _filterButton;

        private float FilterSize => Mathf.Round(_size * 1.4f);

        // ---- Tags of the buildings (B1) ----

        // Filter tags of every building: its source, then its types. Setup runs it, and so does a layout reset.
        private void FindTags()
        {
            _subgroupOf.Clear();
            _subgroups.Clear();
            try { ReadSubgroups(); }
            catch (Exception e) { Log.Warning("Toolbar subgroups not read: " + e.Message); }
            foreach (var item in _items)
                item.Tags = item.Tool?.Tool is BlockObjectTool ? ItemTags(item) : null;
            FindDesignGroups();
        }

        // Read by type name: Better Toolbar has no reference to the mod.
        private void FindDesignGroups()
        {
            _designGroupOf.Clear();
            try
            {
                foreach (var item in _items)
                {
                    var spec = (item.Tool?.Tool as BlockObjectTool)?.Template?.Blueprint?.Specs
                        .FirstOrDefault(s => s.GetType().FullName == "HousesAndDecorations.DesignSpec");
                    if (spec == null) continue;
                    var group = Reflect.Get<string>(spec, "Group");
                    if (!string.IsNullOrEmpty(group)) _designGroupOf[item] = group;
                }
            }
            catch (Exception e)
            {
                Log.Warning("Design groups not read: " + e.Message);
            }
        }

        private void ReadSubgroups()
        {
            var specs = _specs.GetSpecs<ToolbarSubgroupSpec>()
                .OrderBy(s => s.Order).ThenBy(s => s.Id, StringComparer.Ordinal).ToList();
            foreach (var spec in specs)
            {
                if (string.IsNullOrEmpty(spec.Id)) continue;
                _subgroups.Add((spec.Id, spec.TitleLocKey));
                if (spec.Buildings.IsDefault) continue;
                foreach (var name in spec.Buildings)
                {
                    var item = Resolve(name);
                    if (item == null || !(item.Tool?.Tool is BlockObjectTool) || _subgroupOf.ContainsKey(item)) continue;
                    if (!string.IsNullOrEmpty(spec.ToolGroupId) && item.Container != "in:g:" + spec.ToolGroupId) continue;
                    _subgroupOf[item] = spec.Id;
                }
            }
        }

        private List<string> ItemTags(Item item)
        {
            var tags = new List<string> { SourceTag(item) };
            tags.AddRange(TypeTags(item));
            return tags;
        }

        // "base" for the base game (and buildings with no record), else "mod:" and the source name.
        private string SourceTag(Item item)
        {
            var source = SourceOf(item.Root);
            if (source == null || source == _stockSource) return SourceBase;
            return SourceMod + source.Replace('|', '_').Replace('\t', '_');
        }

        // The player's own type alone when set; else the ToolbarSubgroupSpec that names the building; else the
        // built-in types of its group.
        private List<string> TypeTags(Item item)
        {
            var own = _layout.TypeOf(item.Key);
            if (own != null) return new List<string> { own };
            if (_subgroupOf.TryGetValue(item, out var subgroup)) return new List<string> { TypePrefix + subgroup };
            var blueprint = (item.Tool.Tool as BlockObjectTool)?.Template?.Blueprint;
            ReadNeeds(blueprint, out var goodType, out var needs);
            var groups = needs.Select(NeedGroupOf).Where(g => g != null).ToList();
            return BuildingTypes.TypesOf(GroupName(item), blueprint?.Name, goodType, groups, needs)
                .Select(id => TypePrefix + id).ToList();
        }

        // Good type of a stockpile and the needs of attraction and effect buildings, matched by type name.
        private static void ReadNeeds(Blueprint blueprint, out string goodType, out List<string> needs)
        {
            goodType = null;
            needs = new List<string>();
            if (blueprint == null) return;
            try
            {
                foreach (var spec in blueprint.Specs)
                {
                    var type = spec.GetType().Name;
                    if (type == "StockpileSpec")
                    {
                        goodType = Reflect.Get<string>(spec, "WhitelistedGoodType");
                    }
                    else if (type == "AttractionSpec" || type == "ContinuousEffectBuildingSpec")
                    {
                        foreach (var effect in Reflect.Get<IEnumerable>(spec, "Effects"))
                        {
                            var need = Reflect.Get<string>(effect, "NeedId");
                            if (need != null) needs.Add(need);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Log.Warning("Building specs not read: " + e.Message);
            }
        }

        private string NeedGroupOf(string needId)
        {
            if (_needGroupOf == null)
            {
                _needGroupOf = new Dictionary<string, string>(StringComparer.Ordinal);
                try
                {
                    foreach (var need in _specs.GetSpecs<NeedSpec>())
                        if (need.Id != null) _needGroupOf[need.Id] = need.NeedGroupId;
                }
                catch (Exception e)
                {
                    Log.Warning("Need groups not read: " + e.Message);
                }
            }
            return needId != null && _needGroupOf.TryGetValue(needId, out var group) ? group : null;
        }

        // The group a building sits in, named as BuildingTypes names it: "Storage" for in:g:BlockObjectToolGroupSpec.Storage.
        private static string GroupName(Item item) =>
            item.Container != null && item.Container.StartsWith("in:", StringComparison.Ordinal) ? GroupNameOf(item.Container.Substring(3)) : null;

        private static string GroupNameOf(string groupKey) => groupKey.Substring(groupKey.LastIndexOf('.') + 1);

        private static bool IsSourceTag(string tag) => tag == SourceBase || tag.StartsWith(SourceMod, StringComparison.Ordinal);

        private static string FilterKey(string group, string tag) => "f:" + group + "|" + tag;

        // The name of a filter: the player's name, else the base game, the mod, or the type's name.
        private string FilterLabel(string group, string tag)
        {
            var own = _layout.FilterName(group, tag);
            if (own != null) return own;
            if (tag == SourceBase) return T("BetterToolbar.BaseGame");
            if (IsSourceTag(tag)) return tag.Substring(SourceMod.Length);
            var id = tag.Substring(TypePrefix.Length);
            foreach (var subgroup in _subgroups)
                if (subgroup.Id == id) return SafeT(subgroup.Title);
            return id.StartsWith("custom", StringComparison.Ordinal) ? id : T("BetterToolbar.Type." + id);
        }

        // ---- Filters of a group (B2) ----

        // Buildings of a group the player can see: on the bar, enabled, tagged, and not hidden in the bar.
        private List<Item> BuildingsOf(string container) =>
            _items.Where(i => i.Container == container && i.Tags != null && i.Tool != null && OnBar(i) && ToolEnabled(i.Tool) && !_layout.IsHidden(i.Key)).ToList();

        // The strip's filters of the open group, in order: sources (base game first, then mods by first appearance),
        // then types. Empty when the strip does not show: too few buildings, a setting off, or fewer than two filters.
        private List<FilterEntry> FiltersOf(Item owner, List<Item> buildings)
        {
            var group = owner.Key;
            var sources = new List<FilterEntry>();
            var types = new List<FilterEntry>();
            foreach (var item in buildings)
                foreach (var tag in item.Tags)
                {
                    var list = IsSourceTag(tag) ? sources : types;
                    var entry = list.Find(e => e.Tag == tag);
                    if (entry == null) list.Add(entry = new FilterEntry { Tag = tag });
                    entry.Items.Add(item);
                }
            sources = sources.OrderBy(e => e.Tag == SourceBase ? 0 : 1).ToList();

            // Types: the group's table, then the subgroups, then the player's own filters.
            var table = BuildingTypes.For(GroupNameOf(group)).Select(t => TypePrefix + t.Id).ToList();
            var customs = _layout.CustomFilters(group).ToList();
            if (_editing)
                foreach (var tag in customs)
                    if (types.Find(e => e.Tag == tag) == null) types.Add(new FilterEntry { Tag = tag });
            types = types.OrderBy(e => TypeRank(e.Tag, table, customs)).ToList();
            // A filter with no building is left out; the player's own filters stay while editing.
            types.RemoveAll(e => e.Items.Count == 0 && !(_editing && customs.Contains(e.Tag)));
            sources = Arranged(group, sources);
            types = Arranged(group, types);

            // Filters hidden in edit mode are left out of the strip (they are only drawn faded while editing).
            if (!_editing)
            {
                sources.RemoveAll(e => _layout.IsHidden(FilterKey(group, e.Tag)));
                types.RemoveAll(e => _layout.IsHidden(FilterKey(group, e.Tag)));
            }
            if (!ToolbarSettings.FilterBySource || sources.Count < 2) sources.Clear();
            if (!ToolbarSettings.FilterByType || types.Count < 2) types.Clear();
            if (buildings.Count < ToolbarSettings.FilterMinBuildings || sources.Count + types.Count < 2)
                return new List<FilterEntry>();
            sources.AddRange(types);
            return sources;
        }

        private int TypeRank(string tag, List<string> table, List<string> customs)
        {
            int at = table.IndexOf(tag);
            if (at >= 0) return at;
            at = _subgroups.FindIndex(s => TypePrefix + s.Id == tag);
            if (at >= 0) return 1000 + at;
            at = customs.IndexOf(tag);
            return at >= 0 ? 2000 + at : 3000;
        }

        // The saved order of one half of the strip (the saved list holds both halves, so each keeps its own order).
        private List<FilterEntry> Arranged(string group, List<FilterEntry> entries)
        {
            if (entries.Count < 2) return entries;
            var byTag = entries.ToDictionary(e => e.Tag);
            return _layout.Arrange("filters:" + group, entries.Select(e => e.Tag).ToList()).Select(tag => byTag[tag]).ToList();
        }

        // One building picture per filter: types choose first, and sources take a building no type has when they can.
        private static StyleBackground[] IconsFor(List<FilterEntry> filters)
        {
            var icons = new StyleBackground[filters.Count];
            for (int i = 0; i < icons.Length; i++) icons[i] = new StyleBackground(StyleKeyword.Null);
            var used = new HashSet<Item>();
            foreach (int i in Enumerable.Range(0, filters.Count).OrderBy(n => IsSourceTag(filters[n].Tag) ? 1 : 0))
            {
                var entry = filters[i];
                var pick = entry.Items.FirstOrDefault(item => !used.Contains(item)) ?? entry.Items.FirstOrDefault();
                if (pick == null) continue;
                used.Add(pick);
                icons[i] = FindIcon(pick.Root);
            }
            return icons;
        }

        // A building of the open group that the strip's filter leaves out (see Hides). Not while editing.
        private bool FilteredOut(Item item) =>
            !_editing && _filter != null && _openContainer != null && item.Tags != null
            && item.Container == _openContainer && !_filter.Shows(item.Tags);

        // ---- Group panel: header, strip, edit row ----

        // The group panel takes the place of SubSection in the bar root and holds SubSection, the header, the strip
        // and the edit row. Without SubSection there is no panel: the stock bar stays as it is.
        private void BuildGroupPanel()
        {
            _subSection = _barRoot.Q("SubSection");
            _subParent = _subSection?.parent;
            if (_subSection == null || _subParent == null)
            {
                Log.Warning("SubSection not found: no group header or filter strip.");
                _subSection = null;
                return;
            }
            _subIndex = _subParent.IndexOf(_subSection);
            _groupPanel = new VisualElement { name = "BetterToolbarGroupPanel" };
            _groupPanel.style.flexDirection = FlexDirection.Column;
            _groupPanel.style.alignItems = Align.Stretch;
            _groupPanel.RegisterCallback<GeometryChangedEvent>(_ => OnGroupGeometry());
            _groupHeader = Row();
            _groupHeader.name = "BetterToolbarGroupHeader";
            _groupHeader.style.justifyContent = Justify.Center;
            _groupHeader.style.display = DisplayStyle.None;
            _filterRow = Row();
            _filterRow.name = "BetterToolbarFilters";
            _filterRow.style.flexWrap = Wrap.Wrap;
            _filterRow.style.justifyContent = Justify.Center;
            _filterRow.style.alignSelf = Align.Center;
            _filterRow.style.display = DisplayStyle.None;
            BuildFilterEditRow();
            _subParent.Insert(_subIndex, _groupPanel);
            _groupPanel.Add(_groupHeader);
            _groupPanel.Add(_subSection);
            _groupPanel.Add(_filterRow);
            _groupPanel.Add(_filterEditRow);
            _initializer.InitializeVisualElement(_filterEditRow); // the name field blocks game hotkeys while focused
        }

        private void BuildFilterEditRow()
        {
            _filterEditRow = Row();
            _filterEditRow.name = "BetterToolbarFilterEdit";
            _filterEditRow.style.justifyContent = Justify.Center;
            _filterEditRow.style.display = DisplayStyle.None;
            _filterName = new TextField { name = "BetterToolbarFilterName" };
            _filterName.AddToClassList("text-field");
            StyleField(_filterName, _size);
            _filterName.style.width = 180;
            _filterName.style.marginLeft = 4;
            AddPlaceholder(_filterName, T("BetterToolbar.FilterNew"));
            _filterName.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                CommitFilterName();
                evt.StopPropagation();
            }, TrickleDown.TrickleDown);
            _filterButton = TextButton(T("BetterToolbar.FilterAdd"), CommitFilterName);
            _filterEditRow.Add(_filterName);
            _filterEditRow.Add(_filterButton);
        }

        // Puts SubSection back where it was and drops the panel (setup failure, or the stock bar again).
        private void RestoreGroupPanel()
        {
            foreach (var pair in _flowedRows)
            {
                pair.Key.style.position = pair.Value.position;
                pair.Key.style.bottom = pair.Value.bottom;
                pair.Key.style.left = pair.Value.left;
                pair.Key.style.translate = pair.Value.translate;
            }
            _flowedRows.Clear();
            if (_subSection != null)
            {
                _subSection.style.flexShrink = StyleKeyword.Null;
                _subSection.style.justifyContent = StyleKeyword.Null;
                _subSection.style.marginTop = StyleKeyword.Null;
            }
            _subMargin = 0;
            _layoutLogged = false;
            if (_subSection != null && _subParent != null)
                _subParent.Insert(Math.Min(_subIndex, _subParent.childCount), _subSection);
            _groupPanel?.RemoveFromHierarchy();
            _groupPanel = null;
            _subSection = null;
            _openRow = null;
            _openOwner = null;
            _openContainer = null;
            _filter = null;
        }

        // Unload: the pending group update is dropped; the next load builds the panel again.
        private void ReleaseFilters()
        {
            _groupSchedule?.Pause();
            _groupSchedule = null;
            _greenTileFound = false; // per game: looked up again in the next session
            _greenTile = default;
        }

        // A group was opened or closed. The stock handlers may run after ours, so the panel updates next frame.
        private void ScheduleGroupPanel()
        {
            if (!_ready || _barRoot == null || _groupSchedule != null) return;
            _groupSchedule = _barRoot.schedule.Execute(() =>
            {
                _groupSchedule = null;
                UpdateGroupPanel();
            });
        }

        [OnEvent]
        public void OnGroupEntered(ToolGroupEnteredEvent toolGroupEnteredEvent) => ScheduleGroupPanel();

        [OnEvent]
        public void OnGroupExited(ToolGroupExitedEvent toolGroupExitedEvent) => ScheduleGroupPanel();

        // The building row that is open: the deepest shown one (a group nested in another's row counts deeper), then the
        // one with more buildings. Null when no group is open.
        private VisualElement OpenRow()
        {
            VisualElement best = null;
            int bestDepth = -1, bestCount = -1;
            foreach (var pair in _containerOf)
            {
                if (!pair.Value.StartsWith("in:", StringComparison.Ordinal)) continue;
                int depth = 0;
                bool shown = true;
                for (var e = pair.Key; e != null && e != _barRoot; e = e.parent)
                {
                    if (e.resolvedStyle.display == DisplayStyle.None) { shown = false; break; }
                    if (e != pair.Key && _containerOf.TryGetValue(e, out var outer) && outer.StartsWith("in:", StringComparison.Ordinal)) depth++;
                }
                if (!shown) continue;
                int count = _items.Count(i => i.Container == pair.Value && i.Tags != null);
                if (depth > bestDepth || depth == bestDepth && count > bestCount)
                {
                    best = pair.Key;
                    bestDepth = depth;
                    bestCount = count;
                }
            }
            return best;
        }

        private Item OwnerOfContainer(string container) =>
            container != null && _byKey.TryGetValue(container.Substring(3), out var item) ? item : null;

        // The open group changed or closed: the old group's buttons show again, the new group starts with no filter.
        private void UpdateGroupPanel()
        {
            if (_groupPanel == null) return;
            try
            {
                var row = OpenRow();
                if (row != _openRow)
                {
                    var old = _openRow;
                    _filter?.ShowAll();
                    if (old != null) UpdateRowVisibility(_containerOf[old]);
                    var owner = row == null ? null : OwnerOfContainer(_containerOf[row]);
                    _openRow = owner == null ? null : row;
                    _openOwner = owner;
                    _openContainer = _openRow == null ? null : _containerOf[_openRow];
                    _filter = _openRow == null ? null : new GroupFilter();
                    _selectedTag = null;
                    _lastFilterTag = null;
                    ApplyLook();
                    _barRoot.schedule.Execute(() => { ClearStockBackground(); UpdateSeam(); UpdateNestedMargin(); PlacePanel(); }); // the new row's styles resolve next frame
                    PlacePanel();
                }
                RebuildGroupPanel();
            }
            catch (Exception e)
            {
                Log.Warning("Group panel not updated: " + e.Message);
            }
        }

        // Runs the stock visibility code on each button of a row. The postfix hides what the filter leaves out.
        private void UpdateRowVisibility(string container)
        {
            foreach (var item in _items.Where(i => i.Tool != null && i.Container == container))
            {
                try { Reflect.Call(item.Tool, "UpdateToolVisibility"); }
                catch (Exception e) { Log.Warning("Visibility not refreshed for " + item.Key + ": " + e.Message); }
            }
        }

        // The filter changed: the buttons take the new visibility now; next frame the row wraps again and the header,
        // strip and description refresh (the stock code has set the display by then).
        private void ApplyFilter()
        {
            if (_openRow == null || _groupPanel == null) return;
            UpdateRowVisibility(_openContainer);
            var row = _openRow;
            _barRoot.schedule.Execute(() =>
            {
                try
                {
                    WrapRow(row);
                    RebuildGroupPanel();
                    LiftDescription();
                }
                catch (Exception e)
                {
                    Log.Warning("Filter not applied: " + e.Message);
                }
            });
        }

        // Header, strip and edit row of the open group. Without an open group they are hidden.
        private void RebuildGroupPanel()
        {
            if (_groupPanel == null) return;
            ClearDragVisuals();
            try
            {
                _groupHeader.Clear();
                _filterRow.Clear();
                _groupHeader.style.display = DisplayStyle.None;
                _filterRow.style.display = DisplayStyle.None;
                _filterEditRow.style.display = DisplayStyle.None;
                if (!_editing) _selectedTag = null;
                if (_openOwner == null || _openRow == null || _filter == null) return;

                var owner = _openOwner;
                var buildings = BuildingsOf(_openContainer);
                var filters = FiltersOf(owner, buildings);
                // All icons dimmed, or all lit, while a filter is on: its own icon went away (a setting changed), and
                // the player could not turn it off.
                if (_filter.Active && !_editing && (filters.All(f => _filter.State(f.Tag) == FilterState.Dimmed)
                                                    || filters.All(f => _filter.State(f.Tag) == FilterState.Shown)))
                {
                    _filter.ShowAll();
                    ApplyFilter();
                }

                bool filtered = _filter.Active && !_editing;
                int shown = filtered ? buildings.Count(b => _filter.Shows(b.Tags)) : buildings.Count;
                _groupHeader.style.display = DisplayStyle.Flex;
                _groupHeader.Add(Caption(NameOf(owner), Gold, 14));
                // A group of tools only (another mod's brushes, for example) has nothing to count.
                if (buildings.Count > 0) _groupHeader.Add(Caption(filtered
                    ? string.Format(T("BetterToolbar.CountOf"), shown, buildings.Count)
                    : string.Format(T("BetterToolbar.Count"), buildings.Count), Muted, 12));

                if (_editing)
                {
                    _filterEditRow.style.display = DisplayStyle.Flex;
                    _filterButton.text = T(_selectedTag != null ? "BetterToolbar.FilterRename" : "BetterToolbar.FilterAdd");
                }
                if (filters.Count == 0) return;
                _filterRow.style.display = DisplayStyle.Flex;
                var icons = IconsFor(filters);
                var tile = StockTile();
                for (int i = 0; i < filters.Count; i++)
                {
                    if (i > 0 && IsSourceTag(filters[i - 1].Tag) != IsSourceTag(filters[i].Tag)) _filterRow.Add(Divider(FilterSize));
                    _filterRow.Add(FilterButton(owner, filters[i], icons[i], buildings, tile));
                }
                if (!HasPicture(tile.value) && !_tileRetryPending)
                {
                    _tileRetryPending = true;
                    var row = _openRow;
                    _barRoot.schedule.Execute(() => RetryTile(row));
                }
            }
            catch (Exception e)
            {
                Log.Warning("Group panel not drawn: " + e.Message);
            }
        }

        private static Label Caption(string text, Color color, int size)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.color = color;
            label.style.fontSize = size;
            label.style.marginRight = 8;
            // Readable without the teal backdrop; stock look (no backdrop) stays unshadowed.
            if (ToolbarSettings.NewLook) label.style.textShadow = new TextShadow { offset = new Vector2(1, 1), blurRadius = 1, color = Color.black };
            return label;
        }

        // The green tile of the toolbar's group buttons, copied from a group other than the open one whose button is not
        // active. Our own elements and the group's icon are skipped, and so is the bar-bg picture. Kept once found.
        private StyleBackground StockTile()
        {
            if (_greenTileFound) return _greenTile;
            foreach (var item in _items)
            {
                if (item.Group == null || item == _openOwner || item.Root == null || item.Root.ClassListContains(ActiveClass)) continue;
                var green = item.Root.Q(className: "bottom-bar-button--green");
                if (green == null) continue;
                var icon = item.Root.Q<Button>("ToolGroupButton");
                foreach (var part in new[] { green }.Concat(green.Query<VisualElement>().ToList()))
                {
                    if (part.name != null && part.name.StartsWith("BetterToolbar", StringComparison.Ordinal)) continue;
                    if (icon != null && IsInside(part, icon)) continue;
                    var image = part.resolvedStyle.backgroundImage;
                    if (!HasPicture(image) || PictureName(image) == "bar-bg") continue;
                    _greenTile = new StyleBackground(image);
                    _greenTileFound = true;
                    return _greenTile;
                }
            }
            return default;
        }

        private static bool HasPicture(Background image) => image.sprite != null || image.texture != null;

        private static string PictureName(Background image) =>
            image.sprite != null ? image.sprite.name : image.texture != null ? image.texture.name : null;

        // The green tile on a filter box, stretched to the box. Without a picture the box keeps its fallback color.
        private static void SetTile(VisualElement box, StyleBackground tile)
        {
            if (!HasPicture(tile.value)) return;
            box.style.backgroundImage = tile;
            box.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
        }

        // The tile is looked up again one frame later, once per pending retry, for a strip built before the group
        // buttons had their styles. A strip rebuilt meanwhile already had its own lookup.
        private void RetryTile(VisualElement row)
        {
            _tileRetryPending = false;
            if (_openRow != row || _groupPanel == null) return;
            var tile = StockTile();
            if (!HasPicture(tile.value)) return;
            foreach (var box in _filterRow.Children().Where(c => c.name == "BetterToolbarFilter")) SetTile(box, tile);
        }

        private static VisualElement Divider(float size)
        {
            var divider = new VisualElement { pickingMode = PickingMode.Ignore };
            divider.style.width = 2;
            divider.style.height = size;
            divider.style.marginLeft = 4;
            divider.style.marginRight = 4;
            divider.style.backgroundColor = new Color(Gold.r, Gold.g, Gold.b, 0.5f);
            return divider;
        }

        // One filter of the strip: a box in the toolbar's green tile with a building picture and a thin dark edge (gold
        // while editing = selected). Dimmed = faded; crossed = hidden by a right-click (red bars over the faded picture).
        private VisualElement FilterButton(Item owner, FilterEntry entry, StyleBackground icon, List<Item> buildings, StyleBackground tile)
        {
            var group = owner.Key;
            var tag = entry.Tag;
            var key = FilterKey(group, tag);
            bool faded = _editing && _layout.IsHidden(key);
            bool selected = _editing && _selectedTag == tag;
            var state = _editing ? FilterState.Shown : _filter.State(tag);

            var box = new VisualElement { name = "BetterToolbarFilter", userData = FilterData + tag };
            box.style.width = FilterSize;
            box.style.height = FilterSize;
            box.style.marginLeft = 2;
            box.style.marginRight = 2;
            box.style.flexShrink = 0;
            box.style.backgroundColor = new Color(0.13f, 0.27f, 0.22f); // fallback when no green tile is found
            SetTile(box, tile);
            SetEdge(box, selected ? Bright : DarkEdge, 1);
            if (faded || state == FilterState.Dimmed) box.style.opacity = 0.35f;

            var image = new VisualElement { name = "BetterToolbarFilterIcon", pickingMode = PickingMode.Ignore };
            image.style.position = Position.Absolute;
            image.style.left = 1;
            image.style.right = 1;
            image.style.top = 1;
            image.style.bottom = 1;
            image.style.backgroundImage = icon;
            image.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            if (state == FilterState.Crossed) image.style.opacity = 0.35f;
            box.Add(image);
            if (state == FilterState.Crossed)
            {
                box.Add(CrossBar(45));
                box.Add(CrossBar(-45));
            }

            if (_editing)
            {
                var badge = Badge(faded ? "+" : "-", faded ? ShowColor : HideColor, T("BetterToolbar.FilterHideTip"), () =>
                {
                    _layout.SetHidden(key, !faded);
                    RebuildGroupPanel();
                });
                badge.style.position = Position.Absolute;
                badge.style.right = 0;
                badge.style.top = 0;
                box.Add(badge);
                box.RegisterCallback<ClickEvent>(_ => SelectFilter(group, tag));
            }
            else
            {
                box.RegisterCallback<ClickEvent>(_ => OnFilterClick(tag));
                box.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button != 1) return;
                    ToggleFilterHide(tag, buildings);
                    evt.StopPropagation();
                });
            }
            TipLive(box, () => FilterLabel(group, tag) + " (" + entry.Items.Count + ")\n"
                              + T(_editing ? "BetterToolbar.FilterEditTip" : "BetterToolbar.FilterTip"));
            return box;
        }

        // One of the two red bars drawn over a crossed filter.
        private static VisualElement CrossBar(float degrees)
        {
            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            bar.style.position = Position.Absolute;
            bar.style.left = Length.Percent(10);
            bar.style.right = Length.Percent(10);
            bar.style.top = Length.Percent(50);
            bar.style.height = 2;
            bar.style.marginTop = -1;
            bar.style.backgroundColor = HideColor;
            bar.style.rotate = new Rotate(new Angle(degrees, AngleUnit.Degree));
            return bar;
        }

        private static void SetEdge(VisualElement element, Color color, float width)
        {
            element.style.borderTopWidth = width;
            element.style.borderBottomWidth = width;
            element.style.borderLeftWidth = width;
            element.style.borderRightWidth = width;
            element.style.borderTopColor = color;
            element.style.borderBottomColor = color;
            element.style.borderLeftColor = color;
            element.style.borderRightColor = color;
        }

        // A click shows only this filter; a second click on it within 0.35 s shows every building again.
        private void OnFilterClick(string tag)
        {
            if (_filter == null) return;
            bool twice = tag == _lastFilterTag && Time.unscaledTime - _lastFilterTime < DoubleClickSeconds;
            _lastFilterTag = twice ? null : tag;
            _lastFilterTime = Time.unscaledTime;
            if (twice) _filter.ShowAll();
            else _filter.Click(tag);
            ApplyFilter();
        }

        // A right-click hides the filter, or shows it again. A hide that would leave no building does nothing.
        private void ToggleFilterHide(string tag, List<Item> buildings)
        {
            if (_filter == null) return;
            _filter.ToggleHide(tag, buildings.Select(b => (IReadOnlyCollection<string>)b.Tags).ToList());
            ApplyFilter();
        }

        // Pointer over the visible strip (from PollMouse): a right-click there must not close the group (Patches).
        internal bool PointerOnFilters =>
            _ready && _filterRow != null && _filterRow.childCount > 0
            && _filterRow.resolvedStyle.display != DisplayStyle.None && _filterRow.worldBound.Contains(_pointer);

        // ---- Editing filters (B3) ----

        // Edit mode: a click picks a filter for renaming and puts its name in the field.
        private void SelectFilter(string group, string tag)
        {
            _selectedTag = _selectedTag == tag ? null : tag;
            _filterName.value = _selectedTag == null ? string.Empty : FilterLabel(group, tag);
            RebuildGroupPanel();
        }

        // Renames the selected filter, or adds a custom one. Enter does the same as the button.
        private void CommitFilterName()
        {
            if (_openOwner == null || _filterName == null) return;
            if (_selectedTag != null) _layout.SetFilterName(_openOwner.Key, _selectedTag, _filterName.value);
            else if (_layout.AddCustomFilter(_openOwner.Key, _filterName.value) != null) _filterName.value = string.Empty;
            RebuildGroupPanel();
        }

        private static bool IsFilter(VisualElement element) =>
            element.userData is string data && data.StartsWith(FilterData, StringComparison.Ordinal);

        private static string TagOf(VisualElement filter) => ((string)filter.userData).Substring(FilterData.Length);

        private string FilterContainer() => "filters:" + _openOwner?.Key;

        // A filter box of the strip can be dragged in edit mode (see DropSpotAt).
        internal bool IsDraggableFilter(VisualElement element) =>
            _editing && _openOwner != null && element.parent == _filterRow && IsFilter(element);

        // The filter box under an element of the strip, or null.
        private VisualElement FilterElementAt(VisualElement element)
        {
            for (var e = element; e != null && e != _barRoot; e = e.parent)
                if (e.parent == _filterRow && IsFilter(e)) return e;
            return null;
        }
    }
}
