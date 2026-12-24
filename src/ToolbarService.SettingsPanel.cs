using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberbornBetterToolbar
{
    // The gear next to the pencil opens a box of settings above the main row of the quick bar. Changes go through
    // ToolbarSettings.Change, so Mod Settings (when installed) and the saved file both see them.
    public sealed partial class ToolbarService
    {
        private VisualElement _settingsBox;
        private bool _settingsOpen;
        private bool _hideArmed;    // the quick bar's hide switch was clicked once: the next click hides it

        // Added to the quick bar between the recent-row and the main row.
        private void AddSettingsBox()
        {
            _settingsBox = new VisualElement { name = "BetterToolbarSettingsBox" };
            _settingsBox.style.alignItems = Align.FlexStart;
            PanelStyle(_settingsBox);
            _quickBar.Add(_settingsBox);
            RefreshSettingsBox();
        }

        private Button GearButton() =>
            IconButton("BetterToolbarGear", "Sprites/BetterToolbar/Gear", ToggleSettings, () => T("BetterToolbar.SettingsTip"), "G");

        private void ToggleSettings()
        {
            _settingsOpen = !_settingsOpen;
            _hideArmed = false;
            RefreshSettingsBox();
        }

        // Rebuilt from the current values whenever a setting changes; only while it is open.
        private void RefreshSettingsBox()
        {
            if (_settingsBox == null) return;
            _settingsBox.Clear();
            _settingsBox.style.display = _settingsOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (!_settingsOpen) return;
            var title = new Label(T("BetterToolbar.Settings")) { pickingMode = PickingMode.Ignore };
            title.style.color = Gold;
            title.style.fontSize = 13;
            title.style.marginBottom = 4;
            _settingsBox.Add(title);

            // Without Mod Settings nothing would turn the quick bar back on, so its switch is left out.
            var options = ToolbarSettings.Options.Where(o => !o.IsColor && (o.Key != "ShowQuickBar" || ToolbarSettings.External != null)).ToList();
            var columns = Row();
            columns.style.alignItems = Align.FlexStart;
            var first = Column();
            var second = Column();
            int half = (options.Count + 1) / 2;
            for (int i = 0; i < options.Count; i++)
                (i < half ? first : second).Add(OptionRow(options[i]));
            columns.Add(first);
            columns.Add(second);
            _settingsBox.Add(columns);
            if (ToolbarSettings.NewLook)
                foreach (var option in ToolbarSettings.Options.Where(o => o.IsColor)) _settingsBox.Add(ColorRow(option));

            if (!_hideArmed) return;
            var confirm = new Label(T("BetterToolbar.HideQuickBarConfirm")) { pickingMode = PickingMode.Ignore };
            confirm.style.color = Muted;
            confirm.style.fontSize = 12;
            confirm.style.marginTop = 4;
            _settingsBox.Add(confirm);
        }

        private static VisualElement Column()
        {
            var column = new VisualElement();
            column.style.flexDirection = FlexDirection.Column;
            column.style.marginRight = 12;
            return column;
        }

        // Name (tooltip from the locale), then a switch, or "-", the value and "+".
        private VisualElement OptionRow(ToolbarOption option)
        {
            var row = Row();
            row.style.marginBottom = 3;
            var name = new Label(T("BetterToolbar.Setting" + option.Key));
            name.style.color = TextColor;
            name.style.fontSize = 12;
            name.style.width = 170;
            name.style.marginRight = 6;
            Tip(name, T("BetterToolbar.Setting" + option.Key + "Tooltip"));
            row.Add(name);
            if (option.IsBool)
            {
                row.Add(SwitchButton(option));
                return row;
            }
            row.Add(StepButton("-", option, -1));
            var value = new Label((option.Key == "MaxPerRow" || option.Key == "BarWidth") && option.Value == 0 ? T("BetterToolbar.Auto") : option.Value.ToString());
            value.style.color = TextColor;
            value.style.fontSize = 12;
            value.style.width = 60;
            value.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(value);
            row.Add(StepButton("+", option, 1));
            return row;
        }

        // A small square: gold centre when on, the locale's On or Off as tooltip.
        private Button SwitchButton(ToolbarOption option)
        {
            var button = new Button { name = "BetterToolbarSwitch" };
            button.style.width = _size;
            button.style.height = _size;
            button.style.marginLeft = 2;
            button.style.marginRight = 2;
            button.style.backgroundColor = new Color(0.20f, 0.18f, 0.15f);
            Border(button, Gold);
            if (option.Value != 0)
            {
                var centre = new VisualElement { pickingMode = PickingMode.Ignore };
                centre.style.position = Position.Absolute;
                centre.style.left = Length.Percent(25);
                centre.style.right = Length.Percent(25);
                centre.style.top = Length.Percent(25);
                centre.style.bottom = Length.Percent(25);
                centre.style.backgroundColor = Gold;
                button.Add(centre);
            }
            TipLive(button, () => T(option.Value != 0 ? "BetterToolbar.On" : "BetterToolbar.Off"));
            button.clicked += () => ClickSwitch(option);
            return button;
        }

        private void ClickSwitch(ToolbarOption option)
        {
            // The quick bar's hide switch asks once: hiding it also hides this box, so the second click confirms.
            if (option.Key == "ShowQuickBar" && option.Value != 0 && !_hideArmed)
            {
                _hideArmed = true;
                RefreshSettingsBox();
                return;
            }
            _hideArmed = false;
            ToolbarSettings.Change(option.Key, option.Value != 0 ? 0 : 1);
        }

        private Button StepButton(string text, ToolbarOption option, int direction)
        {
            var button = TextButton(text, () => ToolbarSettings.Change(option.Key, StepValue(option, direction)));
            button.style.width = _size;
            button.style.height = _size;
            button.style.paddingLeft = 0;
            button.style.paddingRight = 0;
            return button;
        }

        private const float ColorBarWidth = 260, BarHeight = 32, MarkerSize = 10;

        // The mod's painted color bar (Sprites/BetterToolbar/ColorBar.png, matches ToolbarSettings.BarColor); null if missing.
        private Sprite LoadBarSprite()
        {
            try { return _assets.LoadSafe<Sprite>("Sprites/BetterToolbar/ColorBar"); }
            catch (Exception e) { Log.Warning("Color bar not loaded: " + e.Message); return null; }
        }

        // Name, swatch, color bar, Default, the RRGGBB code (Enter applies) and transparency: one full row per color, new look only.
        private VisualElement ColorRow(ToolbarOption option)
        {
            var row = Row();
            row.style.marginBottom = 3;
            var name = new Label(T("BetterToolbar.Setting" + option.Key));
            name.style.color = TextColor;
            name.style.fontSize = 12;
            name.style.width = 170;
            name.style.marginRight = 6;
            Tip(name, T("BetterToolbar.Setting" + option.Key + "Tooltip"));
            row.Add(name);

            var swatch = new VisualElement { pickingMode = PickingMode.Ignore };
            swatch.style.width = _size;
            swatch.style.height = _size;
            swatch.style.marginRight = 4;
            swatch.style.backgroundColor = ToColor(option.Value);
            Border(swatch, DarkEdge);
            row.Add(swatch);

            TextField field = null;
            row.Add(ColorBar(option, color =>
            {
                swatch.style.backgroundColor = ToColor(color);
                if (field != null) field.SetValueWithoutNotify(RgbText(color));
            }));
            row.Add(TextButton(T("BetterToolbar.ColorDefault"), () => ToolbarSettings.Change(option.Key, option.BaseGame)));

            field = new TextField { name = "BetterToolbarColorField", value = RgbText(option.Value) };
            field.AddToClassList("text-field");
            StyleField(field, _size);
            field.style.width = 90;
            field.style.marginLeft = 6;
            field.style.marginRight = 6;
            Tip(field, T("BetterToolbar.ColorCodeTip"));
            // Enter only: focus-out would rebuild this box (Changed) before the next click could land.
            field.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter) return;
                evt.StopPropagation();
                if (ToolbarSettings.TryHex(field.value, option.Value, out int color)) ToolbarSettings.Change(option.Key, color);
                else field.SetValueWithoutNotify(RgbText(option.Value));
            }, TrickleDown.TrickleDown);
            _initializer.InitializeVisualElement(field); // the code field blocks game hotkeys while focused
            row.Add(field);

            var label = new Label(T("BetterToolbar.Transparency"));
            label.style.color = TextColor;
            label.style.fontSize = 12;
            label.style.marginRight = 6;
            row.Add(label);
            row.Add(TransparencyButton("-", option, -10));
            var percent = new Label(ToolbarSettings.Transparency(option.Value) + "%");
            percent.style.color = TextColor;
            percent.style.fontSize = 12;
            percent.style.width = 44;
            percent.style.unityTextAlign = TextAnchor.MiddleCenter;
            row.Add(percent);
            row.Add(TransparencyButton("+", option, 10));
            return row;
        }

        private Button TransparencyButton(string text, ToolbarOption option, int step)
        {
            var button = TextButton(text, () => ToolbarSettings.Change(option.Key,
                ToolbarSettings.WithTransparency(option.Value, ToolbarSettings.Transparency(option.Value) + step)));
            button.style.width = _size;
            button.style.height = _size;
            button.style.paddingLeft = 0;
            button.style.paddingRight = 0;
            return button;
        }

        // The bar picks a color: a drag previews it (swatch, marker, code); the release commits it with Change, once.
        // Change rebuilds this box, so it must not run during the drag.
        private VisualElement ColorBar(ToolbarOption option, Action<int> preview)
        {
            var bar = new VisualElement { name = "BetterToolbarColorBar" };
            bar.style.width = ColorBarWidth;
            bar.style.height = BarHeight;
            bar.style.marginLeft = 2;
            bar.style.marginRight = 6;
            var picture = LoadBarSprite();
            if (picture != null)
            {
                bar.style.backgroundImage = new StyleBackground(picture);
                bar.style.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            }
            Tip(bar, T("BetterToolbar.ColorBarTip"));

            // A round cream ring, 2 px, centred on the chosen point.
            var marker = new VisualElement { pickingMode = PickingMode.Ignore };
            marker.style.position = Position.Absolute;
            marker.style.width = MarkerSize;
            marker.style.height = MarkerSize;
            marker.style.borderTopLeftRadius = MarkerSize / 2;
            marker.style.borderTopRightRadius = MarkerSize / 2;
            marker.style.borderBottomLeftRadius = MarkerSize / 2;
            marker.style.borderBottomRightRadius = MarkerSize / 2;
            marker.style.borderTopWidth = marker.style.borderBottomWidth = marker.style.borderLeftWidth = marker.style.borderRightWidth = 2;
            var cream = new Color(0.93f, 0.89f, 0.80f);
            marker.style.borderTopColor = marker.style.borderBottomColor = marker.style.borderLeftColor = marker.style.borderRightColor = cream;
            bar.Add(marker);
            ToolbarSettings.BarPlace(option.Value, out float savedX, out float savedY);
            PlaceMarker(marker, savedX, savedY);

            bool dragging = false;
            void Show(float x, float y)
            {
                PlaceMarker(marker, x, y);
                preview(ToolbarSettings.BarColor(x, y, option.Value));
            }
            bar.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0 || !Locate(bar, evt.localPosition, out float x, out float y)) return;
                bar.CapturePointer(evt.pointerId);
                dragging = true;
                Show(x, y);
                evt.StopPropagation();
            });
            bar.RegisterCallback<PointerMoveEvent>(evt =>
            {
                if (!dragging || !Locate(bar, evt.localPosition, out float x, out float y)) return;
                Show(x, y);
                evt.StopPropagation();
            });
            bar.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (!dragging) return;
                dragging = false;
                bool picked = Locate(bar, evt.localPosition, out float x, out float y);
                int color = picked ? ToolbarSettings.BarColor(x, y, option.Value) : option.Value;
                bar.ReleasePointer(evt.pointerId);
                evt.StopPropagation();
                ToolbarSettings.Change(option.Key, color);
            });
            bar.RegisterCallback<PointerCaptureOutEvent>(_ =>
            {
                // Released without a pointer-up: the saved color comes back.
                if (!dragging) return;
                dragging = false;
                ToolbarSettings.BarPlace(option.Value, out float backX, out float backY);
                PlaceMarker(marker, backX, backY);
                preview(option.Value);
            });
            return bar;
        }

        // The point in the bar as 0..1 (y = 0 at the top); false when the bar has no size yet.
        private static bool Locate(VisualElement bar, Vector2 local, out float x, out float y)
        {
            float width = bar.contentRect.width, height = bar.contentRect.height;
            x = y = 0;
            if (float.IsNaN(width) || float.IsNaN(height) || width <= 0 || height <= 0) return false;
            x = local.x / width;
            y = local.y / height;
            return true;
        }

        // The marker stays inside the bar, centred on the point.
        private static void PlaceMarker(VisualElement marker, float x, float y)
        {
            marker.style.left = Mathf.Clamp(x * ColorBarWidth - MarkerSize / 2, 0, ColorBarWidth - MarkerSize);
            marker.style.top = Mathf.Clamp(y * BarHeight - MarkerSize / 2, 0, BarHeight - MarkerSize);
        }

        private static string RgbText(int color) => ToolbarSettings.Hex(color).Substring(0, 6);

        // BarWidth: steps of 50 from the bar's current width (see ToolbarSettings.StepWidth); the others move by one step.
        private int StepValue(ToolbarOption option, int direction) =>
            option.Key == "BarWidth" ? ToolbarSettings.StepWidth(option.Value, (int)(_main?.layout.width ?? 0f), direction) : Step(option, direction);

        // MaxPerRow: 0 (toolbar width) goes up to 2, and 2 goes down to 0; the other numbers move by one.
        private static int Step(ToolbarOption option, int direction)
        {
            if (option.Key != "MaxPerRow") return option.Value + direction;
            if (direction > 0) return option.Value == 0 ? 2 : option.Value + 1;
            return option.Value == 2 ? 0 : option.Value - 1;
        }

        // A tooltip that reads its text again on every update (the switch's On or Off).
        private void TipLive(VisualElement element, Func<string> text)
        {
            try { _tooltips.RegisterUpdatable(element, text); }
            catch (Exception e) { Log.Warning("Tooltip not registered: " + e.Message); }
        }
    }
}
