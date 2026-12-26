using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberbornBetterToolbar
{
    // The new look (setting NewLook): a solid teal backdrop with wood edges, centred group rows, and a gold edge on the
    // open group's button. Every inline style it sets is cleared again when the setting is off (ClearLook).
    public sealed partial class ToolbarService
    {
        private const string BackdropName = "BetterToolbarBackdrop";
        private const string OpenEdgeName = "BetterToolbarOpenGroup";
        private const float LookPadding = 10;
        private const float EdgeWidth = 4;
        // Edge and padding on each side of the main section: 4 + 10 px, so 28 px across.
        private const float LookInset = 28;
        private static readonly Color Bright = new Color(1.00f, 0.85f, 0.40f);

        // The backdrop and edge colors from the settings (defaults: the teal and wood above).
        private static Color BackColor => ToColor(ToolbarSettings.BackgroundColor);
        private static Color EdgeColor => ToColor(ToolbarSettings.BorderColor);

        private VisualElement _main;            // MainSection of the bar
        private float _groupWidth = -1;         // width last given to the group panel
        private float _seam;                    // how far the open group's backdrop reaches down over the gap (px)
        private bool _lookWired;
        // Elements whose stock green background image (bar-bg) the new look replaced with none; ClearLook puts them back.
        private readonly HashSet<VisualElement> _clearedBackgrounds = new HashSet<VisualElement>();
        private bool _barBackgroundFound;       // the stock image was seen once: no more checks on geometry
        private bool _barBackgroundLogged;

        // Applies the new look, or clears it when the setting is off. Runs on setup, settings and group changes.
        private void ApplyLook()
        {
            if (_barRoot == null) return;
            if (!ToolbarSettings.NewLook)
            {
                ClearLook();
                return;
            }
            _main = _main ?? _barRoot.Q("MainSection");
            // An open group joins the main section into one panel: one thin line between them (see UpdateSeam).
            bool open = _openRow != null;
            if (_main != null)
            {
                SetPadding(_main, true);
                Backdrop(_main, open ? EdgeWidth / 2 : EdgeWidth, EdgeWidth);
                SetMinWidth(_main, MainMinWidth());
                if (!_lookWired)
                {
                    _lookWired = true;
                    _main.RegisterCallback<GeometryChangedEvent>(_ => OnMainGeometry());
                }
            }
            if (_groupPanel != null)
            {
                // The panel is only a box while a group is open; closed, it must take no room.
                SetPadding(_groupPanel, open);
                if (open) Backdrop(_groupPanel, EdgeWidth, 0);
                else
                {
                    RemoveBackdrop(_groupPanel);
                    _seam = 0;
                }
            }
            EnsureHandles();
            ShowHandles();
            if (_middle != null) _middle.style.flexGrow = 1;
            if (_left != null)
            {
                _left.style.borderRightWidth = 2;
                _left.style.borderRightColor = EdgeColor;
                _left.style.marginRight = 8;
            }
            if (_right != null)
            {
                _right.style.borderLeftWidth = 2;
                _right.style.borderLeftColor = EdgeColor;
                _right.style.marginLeft = 8;
                _right.style.alignSelf = Align.Center;
            }
            PaintPanels(true);
            MarkOpenGroup();
            SyncGroupWidth();
            ClearStockBackground();
            UpdateSeam();
        }

        // Puts back every inline style the new look set, so the bar shows as it does without it.
        private void ClearLook()
        {
            CancelResize();
            HideHandles();
            RemoveBackdrops();
            PaintPanels(false);
            foreach (var element in _clearedBackgrounds) element.style.backgroundImage = StyleKeyword.Null;
            _clearedBackgrounds.Clear();
            _barBackgroundFound = false;
            if (_main != null)
            {
                SetPadding(_main, false);
                SetMinWidth(_main, 0);
            }
            if (_groupPanel != null)
            {
                SetPadding(_groupPanel, false);
                SetMinWidth(_groupPanel, 0);
                _filterRow.style.maxWidth = StyleKeyword.Null;
                _groupPanel.style.maxWidth = StyleKeyword.Null;
            }
            _groupWidth = -1;
            _seam = 0;
            if (_middle != null) _middle.style.flexGrow = StyleKeyword.Null;
            if (_left != null)
            {
                _left.style.borderRightWidth = StyleKeyword.Null;
                _left.style.borderRightColor = StyleKeyword.Null;
                _left.style.marginRight = StyleKeyword.Null;
                ResetWrap(_left);
            }
            if (_right != null)
            {
                _right.style.borderLeftWidth = StyleKeyword.Null;
                _right.style.borderLeftColor = StyleKeyword.Null;
                _right.style.marginLeft = StyleKeyword.Null;
                _right.style.alignSelf = StyleKeyword.Null;
                ResetWrap(_right);
            }
            foreach (var item in _items)
                if (item.Group != null) item.Root.Q(OpenEdgeName)?.RemoveFromHierarchy();
        }

        // The quick bar's rows are the look's colors in the new look, else the stock panel.
        private void PaintPanels(bool look)
        {
            if (_mainRow != null) PanelStyle(_mainRow, look);
            if (_sectionsBox != null)
                foreach (var row in _sectionsBox.Children()) PanelStyle(row, look);
        }

        // The stock bar paints its rows and buttons with a green image (bar-bg); the teal backdrop replaces it.
        // Runs after the layout has resolved the styles, so it is called again until the image is found.
        private void ClearStockBackground()
        {
            if (!ToolbarSettings.NewLook) return;
            int found = ClearBarBackground(_main) + ClearBarBackground(_groupPanel);
            if (found == 0) return;
            _barBackgroundFound = true;
            if (_barBackgroundLogged) return;
            _barBackgroundLogged = true;
            Log.Info($"Stock background cleared on {_clearedBackgrounds.Count} elements.");
        }

        // Returns how many elements had the stock image.
        private int ClearBarBackground(VisualElement root)
        {
            if (root == null) return 0;
            var elements = root.Query<VisualElement>().ToList();
            elements.Add(root);
            int found = 0;
            foreach (var element in elements)
            {
                if (!IsBarBackground(element.resolvedStyle.backgroundImage)) continue;
                element.style.backgroundImage = StyleKeyword.None;
                _clearedBackgrounds.Add(element);
                found++;
            }
            return found;
        }

        private static bool IsBarBackground(StyleBackground image) =>
            image.value.sprite != null && image.value.sprite.name == "bar-bg"
            || image.value.texture != null && image.value.texture.name == "bar-bg";

        // 0xRRGGBBAA as a Unity color.
        private static Color ToColor(int rgba)
        {
            uint c = unchecked((uint)rgba);
            return new Color(((c >> 24) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, (c & 0xFF) / 255f);
        }

        // Left and right sections wrap only in the new look: this takes their wrap back out.
        private static void ResetWrap(VisualElement section)
        {
            section.style.flexWrap = StyleKeyword.Null;
            section.style.width = StyleKeyword.Null;
            section.style.flexShrink = StyleKeyword.Null;
            section.style.justifyContent = StyleKeyword.Null;
            SetRowBreaks(section, new List<VisualElement>());
            var spacer = section.Q("EndSpacer");
            if (spacer != null) spacer.style.display = StyleKeyword.Null;
        }

        private static void SetPadding(VisualElement element, bool on)
        {
            if (on)
            {
                element.style.paddingLeft = LookPadding;
                element.style.paddingRight = LookPadding;
                element.style.paddingTop = LookPadding;
                element.style.paddingBottom = LookPadding;
            }
            else
            {
                element.style.paddingLeft = StyleKeyword.Null;
                element.style.paddingRight = StyleKeyword.Null;
                element.style.paddingTop = StyleKeyword.Null;
                element.style.paddingBottom = StyleKeyword.Null;
            }
        }

        private static void SetMinWidth(VisualElement element, float width)
        {
            if (width > 0) element.style.minWidth = width;
            else element.style.minWidth = StyleKeyword.Null;
        }

        // The main section is at least 18 stock buttons wide, and at most 90% of the screen (unless BarWidth is set).
        private float MainMinWidth()
        {
            float screen = _barRoot.panel?.visualTree?.worldBound.width ?? 0;
            // A width set by dragging or in the gear box (BarWidth) wins; it stays within the screen.
            if (BarWidth > 0 && screen > 0) return Math.Min(BarWidth, ResizeMaxScreen * screen);
            var button = _middle?.Children().FirstOrDefault(c => _byRoot.ContainsKey(c));
            float width = button == null ? 0 : button.layout.width + button.resolvedStyle.marginLeft + button.resolvedStyle.marginRight;
            if (float.IsNaN(width) || width <= 1 || screen <= 0) return 0;
            width = Steady(_main, width);
            return Math.Min(18 * width, 0.9f * screen);
        }

        // The buttons have a size only after the first layout, so the least width is set again here; the open group's
        // rows depend on the bar's width and wrap again. Both settle: the same width changes nothing.
        private void OnMainGeometry()
        {
            LogShaking();
            if (ToolbarSettings.NewLook)
            {
                SetMinWidth(_main, MainMinWidth());
                SyncGroupWidth();
                UpdateSeam();
                if (!_barBackgroundFound) ClearStockBackground();
            }
            if (_openRow != null) WrapRow(_openRow);
        }

        private float _shakeFrom;
        private int _shakes;
        private bool _shakeLogged;

        // A bar that changes size 20 times in a second while nothing drags it is shaking: say so once, with the numbers.
        private void LogShaking()
        {
            if (_shakeLogged || _resizing) return;
            if (Time.unscaledTime - _shakeFrom > 1) { _shakeFrom = Time.unscaledTime; _shakes = 0; }
            if (++_shakes < 20) return;
            _shakeLogged = true;
            Log.Warning($"The toolbar keeps changing size: main {_main.worldBound}, least width {_main.style.minWidth.value.value:0.##}, " +
                        $"middle {_middle?.layout.width:0.##}, screen {ScreenWidth():0.##}, rows {BarRows}, width setting {BarWidth}.");
        }

        // The group panel is as wide as the main section (updated on its geometry; only on a change over 0.5 px).
        private void SyncGroupWidth()
        {
            if (_groupPanel == null || _main == null || !ToolbarSettings.NewLook) return;
            float width = _main.layout.width;
            if (float.IsNaN(width) || Math.Abs(width - _groupWidth) <= 0.5f) return;
            if (width < _groupWidth && _groupWidth - width < 1.5f) return; // pixel rounding, not a narrower bar
            _groupWidth = width;
            // Exactly the main section's width: a long row or strip cannot make the panel wider than the bar.
            _groupPanel.style.minWidth = width;
            _groupPanel.style.maxWidth = width;
            _filterRow.style.maxWidth = width - LookInset; // many mods: the strip wraps instead of widening the panel
        }

        // A backdrop in the background and edge colors that covers the element's own background, with an edge around it.
        // top / bottom: the widths of those two edges (an open group thins the main section's top edge, and drops the
        // group panel's bottom edge, where the two meet). Reused, so every call sets the widths and colors again. Its
        // bottom offset is set by UpdateSeam.
        private static VisualElement Backdrop(VisualElement element, float top, float bottom)
        {
            var back = element.Children().FirstOrDefault(c => c.name == BackdropName);
            if (back == null)
            {
                back = new VisualElement { name = BackdropName, pickingMode = PickingMode.Ignore };
                back.style.position = Position.Absolute;
                back.style.left = 0;
                back.style.right = 0;
                back.style.top = 0;
                back.style.bottom = 0;
                element.Insert(0, back);
            }
            back.style.backgroundColor = BackColor;
            back.style.borderTopWidth = top;
            back.style.borderBottomWidth = bottom;
            back.style.borderLeftWidth = EdgeWidth;
            back.style.borderRightWidth = EdgeWidth;
            back.style.borderTopColor = EdgeColor;
            back.style.borderBottomColor = EdgeColor;
            back.style.borderLeftColor = EdgeColor;
            back.style.borderRightColor = EdgeColor;
            return back;
        }

        // While a group is open, its backdrop reaches down over the gap to the main section, so no see-through line
        // shows between them. The gap is in world units; the backdrop's style is in the panel's units. Written only
        // when the value changes by more than 0.5 px, so a layout pass cannot loop.
        private void UpdateSeam()
        {
            var back = _groupPanel?.Children().FirstOrDefault(c => c.name == BackdropName);
            if (back == null || _main == null) return;
            float gap = _main.worldBound.yMin - _groupPanel.worldBound.yMax;
            float scale = Math.Abs(_groupPanel.worldTransform.m11);
            float local = gap > 0 && gap <= 24 && scale > 0 ? gap / scale : 0;
            if (Math.Abs(local - _seam) <= 0.5f) return;
            _seam = local;
            back.style.bottom = -local;
        }

        private static void RemoveBackdrop(VisualElement element)
        {
            foreach (var child in element.Children().Where(c => c.name == BackdropName).ToList())
                child.RemoveFromHierarchy();
        }

        // The side sections (left, right) wrap like the middle one, in the new look only.
        private bool SideRow(VisualElement row) => ToolbarSettings.NewLook && (row == _left || row == _right);

        private void RemoveBackdrops()
        {
            if (_barRoot == null) return;
            foreach (var backdrop in _barRoot.Query<VisualElement>(BackdropName).ToList())
                backdrop.RemoveFromHierarchy();
        }

        // A gold edge inside the open group's button (the group button stays as it is).
        private void MarkOpenGroup()
        {
            foreach (var item in _items)
            {
                if (item.Group == null) continue;
                item.Root.Q(OpenEdgeName)?.RemoveFromHierarchy();
                if (item != _openOwner || !ToolbarSettings.NewLook) continue;
                var edge = new VisualElement { name = OpenEdgeName, pickingMode = PickingMode.Ignore };
                edge.style.position = Position.Absolute;
                edge.style.left = 0;
                edge.style.right = 0;
                edge.style.top = 0;
                edge.style.bottom = 0;
                edge.style.borderTopWidth = 2;
                edge.style.borderBottomWidth = 2;
                edge.style.borderLeftWidth = 2;
                edge.style.borderRightWidth = 2;
                edge.style.borderTopColor = Bright;
                edge.style.borderBottomColor = Bright;
                edge.style.borderLeftColor = Bright;
                edge.style.borderRightColor = Bright;
                (item.Root.Q("ToolGroupButtonWrapper") ?? item.Root).Add(edge); // the root also holds the tooltip
            }
        }
    }
}
