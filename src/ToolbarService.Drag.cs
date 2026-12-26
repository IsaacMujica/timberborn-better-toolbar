using System;
using System.Collections.Generic;
using System.Linq;
using Timberborn.TooltipSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberbornBetterToolbar
{
    // Where a dragged button lands, and the copy and the mark that show it. DropSpotAt decides; FinishDrag and the mark
    // use the same answer, so the mark never lies. The copy and the mark live in the tooltip layer (never in a row).
    public sealed partial class ToolbarService
    {
        private enum DropKind { None, Beside, Favorite, Type }

        private struct DropSpot
        {
            public DropKind Kind;
            public VisualElement Target; // Beside: the button or filter; Favorite: the favorite it lands beside (null: the end); Type: the filter
            public bool After;
            public string Tag;           // Type: the type tag
        }

        private const float MarkWidth = 3, MarkGap = 2, OutlineWidth = 2, IconOpacity = 0.8f, OwnRowSlack = 8;

        private VisualElement _dragIcon;     // copy of the dragged button, follows the mouse
        private Vector2 _dragIconSize;
        private Label _dragHint;             // the hint in an empty favorites row, so that it can take the drop
        private VisualElement _mark;         // the landing mark
        private DropSpot _markSpot;
        private readonly TooltipBlocker _tooltipBlocker;
        private readonly List<VisualElement> _hiddenTips = new List<VisualElement>(); // button tooltips hidden during a drag
        private bool _tipsHeld;

        private static bool SameSpot(DropSpot a, DropSpot b) => a.Kind == b.Kind && a.Target == b.Target && a.After == b.After && a.Tag == b.Tag;

        // The drop for the release at position. Rules: a filter strip (while a group is open), the favorites row, copies
        // (they only pin), then a move beside a button of the same container. A release in the box of the dragged
        // item's own row (grown by 8 px) but not on a button uses the nearest button of that row.
        private DropSpot DropSpotAt(VisualElement dragged, string dragKey, string dragContainer, Vector2 position)
        {
            var none = new DropSpot();
            var picked = _barRoot.panel?.Pick(position);
            // picked is null over a gap that no element fills: the nearest-button rule below still applies.
            if (_openOwner != null && _filterRow != null)
            {
                var filter = FilterElementAt(picked);
                if (dragContainer == FilterContainer())
                {
                    bool after = filter != null && position.x > filter.worldBound.center.x;
                    if (filter == null) filter = NearestInOwnRow(dragged, position, IsFilter, out after);
                    if (filter == null || filter == dragged || IsSourceTag(TagOf(dragged)) != IsSourceTag(TagOf(filter))) return none;
                    return new DropSpot { Kind = DropKind.Beside, Target = filter, After = after };
                }
                if (_editing && dragContainer == _openContainer && filter != null)
                {
                    var tag = TagOf(filter);
                    if (!IsSourceTag(tag) && _byKey.TryGetValue(dragKey, out var typed) && typed.Tool != null)
                        return new DropSpot { Kind = DropKind.Type, Target = filter, Tag = tag };
                    return none;
                }
            }

            // A tool dropped on the favorites row is pinned there, at the drop place.
            if (dragContainer != ToolbarLayout.FavoritesContainer && IsInside(picked, _favoritesRow))
            {
                if (!_byKey.TryGetValue(dragKey, out var pinned) || pinned.Tool == null) return none;
                if (TryFindDraggable(picked, out var near, out _, out var nearContainer) && nearContainer == ToolbarLayout.FavoritesContainer)
                    return new DropSpot { Kind = DropKind.Favorite, Target = near, After = position.x > near.worldBound.center.x };
                return new DropSpot { Kind = DropKind.Favorite };
            }

            // Copies (search, recent, sections) only pin; they have no order of their own.
            if (dragContainer == CopyContainer) return none;

            VisualElement target;
            string targetContainer;
            bool beside;
            if (TryFindDraggable(picked, out var found, out _, out var foundContainer))
            {
                target = found;
                targetContainer = foundContainer;
                beside = position.x > found.worldBound.center.x;
            }
            else
            {
                target = NearestInOwnRow(dragged, position, IsRowButton, out beside);
                targetContainer = dragContainer;
            }
            if (target == null || target == dragged) return none;
            var parent = dragged.parent;
            if (parent == null || target.parent == null) return none;
            if (target.parent != parent || targetContainer != dragContainer)
            {
                // Between the left, middle and right sections of the bar. The last button of a section stays: an empty
                // section has no size to drop it back on.
                if (!IsSection(parent) || !IsSection(target.parent) || !_byRoot.ContainsKey(target) || parent.Children().Count(Shown) < 2) return none;
            }
            return new DropSpot { Kind = DropKind.Beside, Target = target, After = beside };
        }

        private bool IsSection(VisualElement row) => row != null && (row == _left || row == _middle || row == _right);

        private bool IsRowButton(VisualElement element) => _byRoot.ContainsKey(element) || element.userData is string;

        // The nearest shown button of the dragged item's row, when the release is inside the row's box grown by 8 px.
        private VisualElement NearestInOwnRow(VisualElement dragged, Vector2 position, Func<VisualElement, bool> counts, out bool after)
        {
            after = false;
            var row = dragged.parent;
            if (row == null) return null;
            var box = row.worldBound;
            if (float.IsNaN(box.xMin) || position.x < box.xMin - OwnRowSlack || position.x > box.xMax + OwnRowSlack
                || position.y < box.yMin - OwnRowSlack || position.y > box.yMax + OwnRowSlack) return null;
            var items = row.Children().Where(c => c != dragged && counts(c) && c.resolvedStyle.display != DisplayStyle.None && c.worldBound.width > 0).ToList();
            var boxes = items.Select(c => new DropBox(c.worldBound.xMin, c.worldBound.yMin, c.worldBound.width, c.worldBound.height)).ToList();
            int index = DropGeometry.NearestSlot(boxes, position.x, position.y, out after);
            return index < 0 ? null : items[index];
        }

        // A building dropped beside one of another mod in a row that is sorted by mod (GroupBySource).
        private bool LeavesItsMod(VisualElement dragged, VisualElement target) =>
            _byRoot.ContainsKey(target) && !IsSection(target.parent) && SortsBySource(target.parent) && SourceOf(target) != SourceOf(dragged);

        // Does the drop change the order at all? A spot that leaves the button where it is gets no mark.
        private static bool Moves(VisualElement dragged, DropSpot spot)
        {
            var parent = dragged.parent;
            if (parent == null || spot.Target == null || spot.Target.parent != parent) return true;
            int from = parent.IndexOf(dragged);
            int at = parent.IndexOf(spot.Target) + (spot.After ? 1 : 0);
            if (at > from) at--;
            return at != from;
        }

        // The change a drop makes. The same steps as before the spot rules: order, favorites, types.
        private void ApplyDrop(DropSpot spot, VisualElement dragged, string dragKey, string dragContainer)
        {
            switch (spot.Kind)
            {
                case DropKind.Type:
                    if (!_byKey.TryGetValue(dragKey, out var typed) || typed.Tool == null) return;
                    _layout.SetType(dragKey, spot.Tag);
                    typed.Tags = ItemTags(typed);
                    _layout.SaveIfChanged(_layoutPath);
                    ApplyFilter();
                    RebuildGroupPanel();
                    return;
                case DropKind.Favorite:
                    if (!_byKey.TryGetValue(dragKey, out var pinned) || pinned.Tool == null) return;
                    var order = _favoritesRow.Children().Select(c => c.userData as string).Where(k => k != null && k != dragKey).ToList();
                    int at = spot.Target == null ? order.Count : order.IndexOf(spot.Target.userData as string) + (spot.After ? 1 : 0);
                    order.Insert(Mathf.Clamp(at, 0, order.Count), dragKey);
                    _layout.SetFavorite(dragKey, true);
                    _layout.SetFavoriteOrder(order);
                    _layout.SaveIfChanged(_layoutPath);
                    RebuildButtons();
                    return;
                case DropKind.Beside:
                    var parent = spot.Target.parent;
                    if (LeavesItsMod(dragged, spot.Target)) _layout.SetMixed(_containerOf[parent]); // the player's own order from now on
                    if (parent != dragged.parent && _byRoot.TryGetValue(dragged, out var moved))
                    {
                        _layout.RemoveFromOrder(moved.Container, moved.Key);
                        moved.Container = _containerOf[parent];
                    }
                    dragged.RemoveFromHierarchy();
                    parent.Insert(parent.IndexOf(spot.Target) + (spot.After ? 1 : 0), dragged);
                    if (dragContainer == FilterContainer()) _layout.SetOrder(dragContainer, parent.Children().Where(IsFilter).Select(TagOf).ToList());
                    else if (dragContainer == ToolbarLayout.FavoritesContainer) _layout.SetFavoriteOrder(parent.Children().Select(c => c.userData as string).Where(k => k != null));
                    else SaveOrder(parent);
                    _layout.SaveIfChanged(_layoutPath);
                    WrapRowsSoon();
                    return;
            }
        }

        // ---- Drag visuals ----

        // The tooltip layer, last child of the bar: the copy and the mark are drawn over every row and pick nothing.
        private VisualElement DragLayer()
        {
            if (_tooltipLayer == null)
            {
                _tooltipLayer = new VisualElement { name = "BetterToolbarTooltips", pickingMode = PickingMode.Ignore };
                _tooltipLayer.style.position = Position.Absolute;
                _tooltipLayer.style.left = 0;
                _tooltipLayer.style.top = 0;
                _tooltipLayer.style.right = 0;
                _tooltipLayer.style.bottom = 0;
            }
            if (_tooltipLayer.parent != _barRoot) _barRoot.Add(_tooltipLayer);
            return _tooltipLayer;
        }

        // A drag starts: a copy follows the mouse at 80%.
        private void BeginDragVisuals()
        {
            if (_dragRoot == null) return;
            ClearDragVisuals();
            var layer = DragLayer();
            _dragIcon = DragCopy(_dragRoot);
            _dragIconSize = _dragRoot.worldBound.size;
            _dragIcon.style.position = Position.Absolute;
            _dragIcon.style.width = _dragIconSize.x;
            _dragIcon.style.height = _dragIconSize.y;
            _dragIcon.style.opacity = IconOpacity;
            IgnorePicking(_dragIcon);
            layer.Add(_dragIcon);
            if (_favoritesRow.childCount == 0 && _byKey.TryGetValue(_dragKey, out var item) && item.Tool != null)
                _favoritesRow.Add(_dragHint = NoFavorites()); // an empty row has no width to drop on
        }

        // The button's icon on the green tile, as large as the button itself (a quick bar copy would be half the size).
        private VisualElement DragCopy(VisualElement dragged)
        {
            Item source = null;
            if (!_byRoot.TryGetValue(dragged, out source) && dragged.userData is string key) _byKey.TryGetValue(key, out source);
            var icon = source != null ? FindIcon(source.Root) : dragged.Q("BetterToolbarFilterIcon")?.style.backgroundImage ?? new StyleBackground(StyleKeyword.Null);
            var copy = new VisualElement();
            copy.style.backgroundColor = new Color(0.13f, 0.27f, 0.22f); // fallback when no green tile is found
            SetTile(copy, StockTile());
            SetEdge(copy, Bright, 1);
            var image = new VisualElement();
            image.style.flexGrow = 1;
            image.style.backgroundImage = icon;
            image.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            copy.Add(image);
            return copy;
        }

        private static void IgnorePicking(VisualElement element)
        {
            element.pickingMode = PickingMode.Ignore;
            foreach (var child in element.Children()) IgnorePicking(child);
        }

        // Centred on the mouse; the layer is the bar's padding box, so the mouse is converted to its place.
        private void MoveDragIcon(Vector2 position)
        {
            if (_dragIcon == null || _tooltipLayer == null) return;
            var origin = _tooltipLayer.worldBound.position;
            if (float.IsNaN(origin.x)) return;
            _dragIcon.style.left = position.x - origin.x - _dragIconSize.x / 2;
            _dragIcon.style.top = position.y - origin.y - _dragIconSize.y / 2;
        }

        // The landing mark: a gold line in the gap beside a button, or a 2 px outline on a filter or an empty favorites row.
        private void ShowMark(DropSpot spot, VisualElement dragged)
        {
            if (_mark != null) { _mark.RemoveFromHierarchy(); _mark = null; }
            if (spot.Kind == DropKind.None || _tooltipLayer == null) return;
            if (spot.Kind == DropKind.Beside && !Moves(dragged, spot)) return;
            Rect box;
            bool line = true;
            bool after = spot.After;
            if (spot.Kind == DropKind.Type) { box = spot.Target.worldBound; line = false; }
            else if (spot.Kind == DropKind.Beside) box = spot.Target.worldBound;
            else
            {
                var last = spot.Target ?? _favoritesRow.Children().LastOrDefault(c => c.userData is string);
                if (last != null) { box = last.worldBound; after = spot.Target == null || after; }
                else { box = _favoritesRow.worldBound; line = false; }
            }
            if (float.IsNaN(box.xMin)) return;
            var origin = _tooltipLayer.worldBound.position;
            var mark = new VisualElement { name = "BetterToolbarDropMark", pickingMode = PickingMode.Ignore };
            mark.style.position = Position.Absolute;
            if (line)
            {
                float x = after ? box.xMax + MarkGap : box.xMin - MarkGap - MarkWidth;
                mark.style.left = x - origin.x;
                mark.style.top = box.yMin - origin.y;
                mark.style.width = MarkWidth;
                mark.style.height = box.height;
                mark.style.backgroundColor = Bright;
                mark.style.borderTopLeftRadius = MarkWidth / 2; mark.style.borderTopRightRadius = MarkWidth / 2;
                mark.style.borderBottomLeftRadius = MarkWidth / 2; mark.style.borderBottomRightRadius = MarkWidth / 2;
            }
            else
            {
                mark.style.left = box.xMin - origin.x;
                mark.style.top = box.yMin - origin.y;
                mark.style.width = box.width;
                mark.style.height = box.height;
                mark.style.borderTopWidth = OutlineWidth; mark.style.borderBottomWidth = OutlineWidth;
                mark.style.borderLeftWidth = OutlineWidth; mark.style.borderRightWidth = OutlineWidth;
                mark.style.borderTopColor = Bright; mark.style.borderBottomColor = Bright;
                mark.style.borderLeftColor = Bright; mark.style.borderRightColor = Bright;
            }
            _tooltipLayer.Add(mark);
            _mark = mark;
        }

        // Each frame of a button drag: the copy follows the mouse; the mark is redrawn only when the spot changes.
        private void UpdateDragVisuals(Vector2 position)
        {
            if (_dragRoot == null || !_dragging) return;
            if (_dragRoot.panel == null) { CancelDrag(); return; } // the dragged button left the hierarchy
            MoveDragIcon(position);
            var spot = DropSpotAt(_dragRoot, _dragKey, _dragContainer, position);
            if (SameSpot(spot, _markSpot)) return;
            _markSpot = spot;
            ShowMark(spot, _dragRoot);
        }

        // Removes the copy, the mark and the hint. Every end of a drag, and every rebuild, calls it.
        private void ClearDragVisuals()
        {
            _dragIcon?.RemoveFromHierarchy();
            _dragIcon = null;
            _mark?.RemoveFromHierarchy();
            _mark = null;
            _markSpot = default;
            _dragHint?.RemoveFromHierarchy();
            _dragHint = null;
        }

        // No tooltip shows during any drag: the game's own are blocked, and the labels inside the buttons are hidden
        // (by visibility, because the game sets display itself).
        private void HoldTooltips(bool hold)
        {
            if (hold == _tipsHeld) return;
            _tipsHeld = hold;
            if (!hold)
            {
                _tooltipBlocker.RemoveBlocker(this);
                foreach (var tip in _hiddenTips) tip.style.visibility = StyleKeyword.Null;
                _hiddenTips.Clear();
                return;
            }
            _tooltipBlocker.AddBlocker(this);
            _hiddenTips.AddRange(_lifted.Keys);
            foreach (var button in _byRoot.Keys.Concat(_clones.Select(c => c.clone)))
                if (button.Q<Label>("Tooltip") is Label tip)
                {
                    _hiddenTips.Add(tip);
                    // A group's label sits in a frame of its own, which the game shows and hides.
                    if (_byRoot.TryGetValue(button, out var item) && item.Group != null && tip.parent != button) _hiddenTips.Add(tip.parent);
                }
            foreach (var tip in _hiddenTips) tip.style.visibility = Visibility.Hidden;
        }
    }
}
