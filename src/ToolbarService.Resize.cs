using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberbornBetterToolbar
{
    // Resizing the bottom bar by its edges (new look only). The bar is centred, so a side edge changes the width by
    // twice the move; rows follow the width (side edges) or the height (top edge). Live values override the settings
    // while the drag runs; they are saved once, on release.
    public sealed partial class ToolbarService
    {
        private enum Edge { None, Left, Right, Top, TopLeft, TopRight }

        private sealed class Resizer
        {
            public VisualElement Root;
            public VisualElement Line;  // the 3 px line on the edge (the square of a corner)
            public VisualElement Grip;  // the short, thicker grip in the middle of an edge (none on corners)
        }

        private const float HandleSide = 10, CornerSide = 16, ResizeStartPx = 4, HandleDoubleClickSeconds = 0.4f;
        private const float ResizeMaxScreen = 0.98f;
        private const int ResizeMaxWidth = 4000;

        private readonly Dictionary<Edge, Resizer> _handles = new Dictionary<Edge, Resizer>();
        private Edge _pressed = Edge.None;      // handle under a press: armed until the mouse moves 4 px, then dragged
        private bool _resizing;
        private Vector2 _pressAt, _anchor;      // press position; the position where the drag began
        private Edge _lastClick = Edge.None;
        private float _lastClickTime = float.MinValue;
        private float _liveWidth = -1;          // width while dragging (-1: none)
        private int _liveRows;                  // rows while dragging (0: none)
        private float _startWidth, _startHeight, _button, _fixedPart, _rowHeight;
        private int[] _counts = new int[0];
        private int _startRows, _startNeeded;
        private int _appliedRows;
        private float _appliedWidth;

        // The bar's rows and width now: the live values while a resize drag runs, else the settings.
        private int BarRows => _liveRows > 0 ? _liveRows : ToolbarSettings.GroupRows;
        private int BarWidth => _liveWidth > 0 ? (int)Math.Round(_liveWidth) : ToolbarSettings.BarWidth;

        // Corners first: they lie over the edges.
        private static readonly Edge[] _hoverOrder = { Edge.TopLeft, Edge.TopRight, Edge.Top, Edge.Left, Edge.Right };

        private bool IsHandle(VisualElement element) => element != null && _handles.Values.Any(r => r.Root == element);

        // Handles sit over the edges of the main section (absolute, so they take no room in the row).
        private void EnsureHandles()
        {
            if (_handles.Count > 0 || _main == null) return;
            foreach (var edge in new[] { Edge.Left, Edge.Right, Edge.Top, Edge.TopLeft, Edge.TopRight }) AddHandle(edge); // corners last: drawn and picked above
        }

        private void AddHandle(Edge edge)
        {
            var corner = edge == Edge.TopLeft || edge == Edge.TopRight;
            var horizontal = edge == Edge.Top;
            var root = new VisualElement { name = "BetterToolbarResize" + edge, pickingMode = PickingMode.Position };
            root.style.position = Position.Absolute;
            float side = corner ? CornerSide : HandleSide;
            if (corner) { root.style.width = CornerSide; root.style.height = CornerSide; }
            else if (horizontal) { root.style.height = HandleSide; root.style.left = 0; root.style.right = 0; }
            else { root.style.width = HandleSide; root.style.top = 0; root.style.bottom = 0; }
            switch (edge)
            {
                case Edge.Left: root.style.left = -side / 2; break;
                case Edge.Right: root.style.right = -side / 2; break;
                case Edge.Top: root.style.top = 0; break; // inside: the docked quick bar sits right above
                case Edge.TopLeft: root.style.top = -side / 2; root.style.left = -side / 2; break;
                case Edge.TopRight: root.style.top = -side / 2; root.style.right = -side / 2; break;
            }
            var line = new VisualElement { name = "Line", pickingMode = PickingMode.Ignore };
            line.style.position = Position.Absolute;
            line.style.backgroundColor = Bright;
            line.style.display = DisplayStyle.None;
            var grip = corner ? null : new VisualElement { name = "Grip", pickingMode = PickingMode.Ignore };
            if (corner)
            {
                line.style.left = 4; line.style.top = 4; line.style.width = 8; line.style.height = 8; line.style.borderTopLeftRadius = 2;
                line.style.borderTopRightRadius = 2; line.style.borderBottomLeftRadius = 2; line.style.borderBottomRightRadius = 2;
            }
            else
            {
                // A 3 px line centred on the 10 px handle; the grip is 6 px thick and 28 px long, centred on the edge.
                if (horizontal)
                {
                    line.style.left = 0; line.style.right = 0; line.style.top = 0; line.style.height = 3;
                    grip.style.left = Length.Percent(50); grip.style.marginLeft = -14; grip.style.top = 0; grip.style.width = 28; grip.style.height = 6;
                }
                else
                {
                    line.style.top = 0; line.style.bottom = 0; line.style.left = (HandleSide - 3) / 2; line.style.width = 3;
                    grip.style.top = Length.Percent(50); grip.style.marginTop = -14; grip.style.left = 2; grip.style.width = 6; grip.style.height = 28;
                }
                grip.style.position = Position.Absolute;
                grip.style.backgroundColor = Bright;
                grip.style.display = DisplayStyle.None;
                grip.style.borderTopLeftRadius = 3; grip.style.borderTopRightRadius = 3; grip.style.borderBottomLeftRadius = 3; grip.style.borderBottomRightRadius = 3;
                root.Add(grip);
            }
            root.Add(line);
            root.RegisterCallback<PointerDownEvent>(evt => OnHandleDown(edge, evt));
            root.RegisterCallback<PointerUpEvent>(OnHandleUp);
            Tip(root, T("BetterToolbar.ResizeTip"));
            _main.Add(root);
            _handles[edge] = new Resizer { Root = root, Line = line, Grip = grip };
        }

        // Shown on the new look; the top edge and the corners are hidden while a group is open (the joint with the panel).
        private void ShowHandles()
        {
            bool open = _openRow != null;
            foreach (var pair in _handles)
            {
                bool top = pair.Key == Edge.Top || pair.Key == Edge.TopLeft || pair.Key == Edge.TopRight;
                pair.Value.Root.style.display = top && open ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        private void HideHandles()
        {
            foreach (var resizer in _handles.Values) resizer.Root.style.display = DisplayStyle.None;
        }

        private void RemoveHandles()
        {
            foreach (var resizer in _handles.Values) resizer.Root.RemoveFromHierarchy();
            _handles.Clear();
        }

        // Press on a handle: a double-click sets the automatic size; otherwise the press is armed until the mouse moves.
        private void OnHandleDown(Edge edge, PointerDownEvent evt)
        {
            if (evt.button != 0) return;
            evt.StopPropagation();
            if (_resizing || _dragRoot != null || _panelDrag) return;
            float now = Time.unscaledTime;
            if (evt.clickCount == 2 || _lastClick == edge && now - _lastClickTime < HandleDoubleClickSeconds)
            {
                _lastClick = Edge.None;
                _pressed = Edge.None; // both clicks can come within one frame
                ToolbarSettings.Change("BarWidth", 0);
                ToolbarSettings.Change("GroupRows", 1);
                Log.Info("Toolbar resized: width 0, rows 1");
                return;
            }
            _lastClick = edge;
            _lastClickTime = now;
            _pressed = edge;
            _pressAt = evt.position;
            _handles[edge].Root.CapturePointer(evt.pointerId); // so the release comes here, wherever the mouse is
        }

        private void OnHandleUp(PointerUpEvent evt)
        {
            if (evt.currentTarget is VisualElement root && root.HasPointerCapture(evt.pointerId)) root.ReleasePointer(evt.pointerId);
            if (_pressed != Edge.None && evt.button == 0) PollResize(evt.position, false);
        }

        // Called from PollMouse: the mouse decides the drag, because the game sends no reliable release.
        private void PollResize(Vector2 position, bool pressed)
        {
            if (_pressed == Edge.None) return;
            if (_main == null) { CancelResize(); return; }
            // A quick drag can start and end between two frames, so a release is measured like a move first.
            if (!_resizing && (position - _pressAt).sqrMagnitude >= ResizeStartPx * ResizeStartPx && !BeginResize(_pressAt)) _pressed = Edge.None;
            if (_resizing) FollowResize(position);
            if (!pressed) FinishResize();
        }

        // Measured once: the buttons per section, a button's width and height, and the fixed part of the bar's width.
        private bool BeginResize(Vector2 position)
        {
            var sections = new[] { _left, _middle, _right }.Where(s => s != null).ToList();
            if (_main == null || _barRoot?.panel == null || sections.Count == 0) return false;
            var counts = new List<int>();
            float button = 0, height = 0;
            foreach (var section in sections)
            {
                var visible = section.Children().Where(Shown).ToList();
                counts.Add(visible.Count);
                foreach (var b in visible)
                {
                    button = Math.Max(button, b.layout.width + b.resolvedStyle.marginLeft + b.resolvedStyle.marginRight);
                    height = Math.Max(height, b.layout.height + b.resolvedStyle.marginTop + b.resolvedStyle.marginBottom);
                }
            }
            if (button <= 1) return false;
            float fixedPart = LookInset;
            foreach (var section in sections)
            {
                var r = section.resolvedStyle;
                fixedPart += r.marginLeft + r.marginRight + r.paddingLeft + r.paddingRight + r.borderLeftWidth + r.borderRightWidth;
            }
            // Other mods' own elements in a section keep their width.
            foreach (var section in sections)
                foreach (var other in section.Children())
                    if (!_byRoot.ContainsKey(other) && other.name != RowBreak && other.name != "EndSpacer" && other.name != BackdropName
                        && other.resolvedStyle.display != DisplayStyle.None && other.layout.width > 0)
                        fixedPart += other.layout.width + other.resolvedStyle.marginLeft + other.resolvedStyle.marginRight;
            _counts = counts.ToArray();
            _button = button;
            _fixedPart = fixedPart;
            _rowHeight = height > 1 ? height : _size + 4;
            _startWidth = _main.worldBound.width;
            _startHeight = _main.worldBound.height;
            _startRows = ToolbarSettings.GroupRows;
            _startNeeded = ToolbarSettings.RowsForWidth(_counts, _button, _fixedPart, _startWidth, ToolbarSettings.MaxBarRows);
            _anchor = position;
            _appliedRows = _startRows;
            _appliedWidth = _startWidth;
            _liveRows = 0;
            _liveWidth = -1;
            _resizing = true;
            _lastClick = Edge.None; // a drag is not the first half of a double-click
            return true;
        }

        private void FollowResize(Vector2 position)
        {
            var edge = _pressed;
            bool right = edge == Edge.Right || edge == Edge.TopRight;
            bool left = edge == Edge.Left || edge == Edge.TopLeft;
            bool top = edge == Edge.Top || edge == Edge.TopLeft || edge == Edge.TopRight;
            float dx = position.x - _anchor.x;
            float dy = _anchor.y - position.y; // up is positive
            float width = _startWidth;
            if (right || left)
            {
                float min = ToolbarSettings.WidthForRows(_counts, _button, _fixedPart, ToolbarSettings.MaxBarRows);
                float max = Math.Max(min, ScreenWidth() * ResizeMaxScreen);
                float away = right ? dx : -dx; // the bar is centred: each side moves by the same amount
                width = Mathf.Clamp(_startWidth + 2 * away, min, max);
                _liveWidth = width;
            }
            int rows = _startRows;
            if (top)
            {
                // The height decides, but never fewer rows than fit: in the dragged width (corner), or on the screen (top
                // edge: the bar grows wider when fewer rows need it).
                int byHeight = ToolbarSettings.RowsForHeight(_startRows, dy, _rowHeight, ToolbarSettings.MaxBarRows);
                int byWidth = ToolbarSettings.RowsForWidth(_counts, _button, _fixedPart, right || left ? width : ScreenWidth() * ResizeMaxScreen, ToolbarSettings.MaxBarRows);
                rows = Math.Max(byHeight, byWidth);
                _main.style.minHeight = Mathf.Clamp(_startHeight + dy, 0, _startHeight + (ToolbarSettings.MaxBarRows - _startRows) * _rowHeight);
            }
            else
            {
                rows = ToolbarSettings.RowsWhileWidening(_startRows, _startNeeded,
                    ToolbarSettings.RowsForWidth(_counts, _button, _fixedPart, width, ToolbarSettings.MaxBarRows), ToolbarSettings.MaxBarRows);
            }
            _liveRows = rows;
            if (rows != _appliedRows || Math.Abs(width - _appliedWidth) >= 1)
            {
                _appliedRows = rows;
                _appliedWidth = width;
                ApplyLiveLayout();
            }
        }

        // Only when the rows or the width changed: the group rows wrap again, the main section takes the width, and the
        // open group follows the bar.
        private void ApplyLiveLayout()
        {
            if (_main == null) return;
            SetMinWidth(_main, MainMinWidth());
            foreach (var row in new[] { _middle, _left, _right })
                if (row != null) WrapRow(row);
            if (_openRow != null) WrapRow(_openRow);
            SyncGroupWidth();
        }

        private void FinishResize()
        {
            bool resized = _resizing;
            bool sized = _liveWidth > 0;
            int width = sized ? Math.Min(ResizeMaxWidth, BarWidth) : ToolbarSettings.BarWidth;
            int rows = BarRows;
            _pressed = Edge.None;
            _resizing = false;
            _liveWidth = -1;
            _liveRows = 0;
            if (_main != null) _main.style.minHeight = StyleKeyword.Null;
            if (!resized) return;
            bool changed = false;
            if (sized && width != ToolbarSettings.BarWidth) { ToolbarSettings.Change("BarWidth", width); changed = true; }
            if (rows != ToolbarSettings.GroupRows) { ToolbarSettings.Change("GroupRows", rows); changed = true; }
            if (!changed) ApplyLiveLayout();
            Log.Info($"Toolbar resized: width {width}, rows {rows}");
        }

        // Drops the drag without saving (RestoreStock, the new look off, the bar gone).
        private void CancelResize()
        {
            _pressed = Edge.None;
            _resizing = false;
            _liveWidth = -1;
            _liveRows = 0;
            if (_main != null) _main.style.minHeight = StyleKeyword.Null;
        }

        // The edge under the mouse, with the corners first. Nothing while another drag runs.
        private void UpdateHandles(Vector2 position)
        {
            bool free = _pressed == Edge.None && _dragRoot == null && !_panelDrag;
            Edge active = _resizing ? _pressed : Edge.None;
            if (!_resizing && free)
                foreach (var edge in _hoverOrder)
                    if (_handles.TryGetValue(edge, out var r) && r.Root.style.display != DisplayStyle.None && r.Root.worldBound.Contains(position))
                    {
                        active = edge;
                        break;
                    }
            foreach (var pair in _handles)
            {
                var show = pair.Key == active ? DisplayStyle.Flex : DisplayStyle.None;
                if (pair.Value.Line.style.display != show)
                {
                    pair.Value.Line.style.display = show;
                    if (pair.Value.Grip != null) pair.Value.Grip.style.display = show;
                }
            }
        }

        private float ScreenWidth() => _barRoot?.panel?.visualTree?.worldBound.width ?? 0;
    }
}
