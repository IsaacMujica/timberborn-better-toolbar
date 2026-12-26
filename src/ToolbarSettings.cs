using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace TimberbornBetterToolbar
{
    // One saved option: a bool (0 or 1) or a whole number kept within Min..Max.
    public sealed class ToolbarOption
    {
        public string Key { get; }
        public bool IsBool { get; }
        // A color: one int, 0xRRGGBBAA (the top byte is red).
        public bool IsColor { get; }
        public int Min { get; }
        public int Max { get; }
        public int Default { get; }
        public int Value { get; internal set; }

        // Colors only: what the "Default" button sets, the look of the base game's own toolbar.
        public int BaseGame { get; }

        internal ToolbarOption(string key, bool isBool, int min, int max, int def, bool isColor = false, int baseGame = 0)
        {
            Key = key;
            IsBool = isBool;
            IsColor = isColor;
            Min = min;
            Max = max;
            Default = def;
            BaseGame = baseGame;
            Value = def;
        }
    }

    // Options. Written by the optional Mod Settings page (main menu and in game); read by the toolbar.
    // Defaults apply when Mod Settings is not installed.
    public static class ToolbarSettings
    {
        // The stock toolbar (game 1.1.2.9), measured from screenshots of the same view with and without it: brown, 20%
        // transparent, with no edge (the wood color stays, fully transparent).
        public const int BaseGameBackground = 0x443A22CC;
        public const int BaseGameBorder = unchecked((int)0x977D5200);

        private static readonly List<ToolbarOption> _options = new List<ToolbarOption>
        {
            new ToolbarOption("FilterBySource", true, 0, 1, 1),
            new ToolbarOption("FilterByType", true, 0, 1, 1),
            new ToolbarOption("FilterMinBuildings", false, 2, 40, 6),
            new ToolbarOption("NewLook", true, 0, 1, 1),
            new ToolbarOption("BackgroundColor", false, int.MinValue, int.MaxValue, unchecked((int)0x11302EFF), true, BaseGameBackground),
            new ToolbarOption("BorderColor", false, int.MinValue, int.MaxValue, unchecked((int)0x977D52FF), true, BaseGameBorder),
            new ToolbarOption("SplitGroups", true, 0, 1, 1),
            new ToolbarOption("MaxPerRow", false, 0, 30, 0),
            new ToolbarOption("RowPerMod", true, 0, 1, 1),
            new ToolbarOption("GroupRows", false, 1, 4, 1),
            new ToolbarOption("BarWidth", false, 0, 4000, 0),
            new ToolbarOption("ShowQuickBar", true, 0, 1, 1),
            new ToolbarOption("ShowSearch", true, 0, 1, 1),
            new ToolbarOption("QuickBarAlwaysOpen", true, 0, 1, 0),
            new ToolbarOption("RecentCount", false, 0, 12, 6),
            new ToolbarOption("MoveOnlyInEdit", true, 0, 1, 0),
        };

        public static IReadOnlyList<ToolbarOption> Options => _options;

        // Off: every group opens as the stock single row.
        public static bool SplitGroups => Get("SplitGroups") != 0;
        // A group with more buildings than this opens as a grid of rows, none longer than this.
        // 0 = as many as fit across the toolbar, so the grid is as wide as the bar.
        public static int MaxPerRow => Get("MaxPerRow");
        // Each mod's buildings start a new row of the group (base game buildings first, as ordered).
        public static bool RowPerMod => Get("RowPerMod") != 0;
        // Rows for the group buttons in the middle of the bar.
        public static int GroupRows => Get("GroupRows");
        // Width of the bottom bar in panel pixels: 0 = automatic (at least 18 buttons wide). Set by dragging its edges.
        public static int BarWidth => Get("BarWidth");
        public static bool ShowQuickBar => Get("ShowQuickBar") != 0;
        public static bool ShowSearch => Get("ShowSearch") != 0;
        // On: edit, search and recent tools always show; off: only while the quick bar's grip is hovered or in use.
        public static bool QuickBarAlwaysOpen => Get("QuickBarAlwaysOpen") != 0;
        public static int RecentCount => Get("RecentCount");
        // On: buttons are dragged in edit mode only.
        public static bool MoveOnlyInEdit => Get("MoveOnlyInEdit") != 0;
        // Filter strip above an open group: one filter per source (base game or mod), and one per building type.
        public static bool FilterBySource => Get("FilterBySource") != 0;
        public static bool FilterByType => Get("FilterByType") != 0;
        // A group with fewer buildings than this shows no filter strip.
        public static int FilterMinBuildings => Get("FilterMinBuildings");
        // On: the teal backdrop and wood edges of the new look.
        public static bool NewLook => Get("NewLook") != 0;
        // Behind the toolbar, the open group and the quick bar; and the edge around the toolbar (new look only).
        public static int BackgroundColor => Get("BackgroundColor");
        public static int BorderColor => Get("BorderColor");

        public static event Action Changed;

        // When set, the Mod Settings page owns the values: changes are handed to it instead of applied here.
        public static Action<string, int> External { get; set; }

        // Where Load and Save read and write the options; null = do not save.
        public static string FilePath { get; set; }

        public static bool Apply(string key, int value)
        {
            var option = Find(key);
            if (option == null) return false;
            int next = Clamp(option, value);
            if (next == option.Value) return true;
            option.Value = next;
            Changed?.Invoke();
            return true;
        }

        public static void ApplyAll(IEnumerable<KeyValuePair<string, int>> values)
        {
            foreach (var pair in values)
            {
                var option = Find(pair.Key);
                if (option != null) option.Value = Clamp(option, pair.Value);
            }
            Changed?.Invoke();
        }

        // From the in-game panel: hand the value to Mod Settings, or apply and save it here.
        public static void Change(string key, int value)
        {
            var option = Find(key);
            if (option == null) return;
            if (External != null)
            {
                External(key, Clamp(option, value));
                return;
            }
            Apply(key, value);
            Save();
        }

        // Lines of key, tab, value. Written to a temporary file first, then moved over the old one.
        public static void Save()
        {
            if (FilePath == null) return;
            try
            {
                var text = new StringBuilder();
                foreach (var option in _options) text.Append(option.Key).Append('\t').Append(option.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var temp = FilePath + ".tmp";
                File.WriteAllText(temp, text.ToString());
                if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
                else File.Move(temp, FilePath);
            }
            catch (Exception e)
            {
                Log.Warning("Settings not saved: " + e.Message);
            }
        }

        public static void Load()
        {
            if (FilePath == null || !File.Exists(FilePath)) return;
            try
            {
                var values = new List<KeyValuePair<string, int>>();
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var parts = line.Split('\t');
                    if (parts.Length == 2 && Find(parts[0]) != null && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                        values.Add(new KeyValuePair<string, int>(parts[0], value));
                }
                ApplyAll(values);
            }
            catch (Exception e)
            {
                // A damaged file must not stop the game: the options keep their current values.
                Log.Warning("Settings unreadable; keeping the current values. " + e.Message);
            }
        }

        private static ToolbarOption Find(string key) => _options.Find(option => option.Key == key);

        private static int Get(string key) => Find(key)?.Value ?? 0;

        private static int Clamp(ToolbarOption option, int value)
        {
            int clamped = Math.Max(option.Min, Math.Min(option.Max, value));
            // A row of one button is not a row: MaxPerRow 1 becomes 2.
            return option.Key == "MaxPerRow" && clamped == 1 ? 2 : clamped;
        }

        // 8 upper-case digits, RRGGBBAA.
        public static string Hex(int color) => ((uint)color).ToString("X8", CultureInfo.InvariantCulture);

        // "RRGGBB" or "RRGGBBAA", optional "#". Six digits keep the alpha of `current`, and alpha 0 becomes 255 so the
        // typed color is visible. Eight digits are taken as given: a 100% transparent color from the slider stays so.
        public static bool TryHex(string text, int current, out int color)
        {
            color = current;
            var digits = (text ?? string.Empty).Trim();
            if (digits.StartsWith("#", StringComparison.Ordinal)) digits = digits.Substring(1);
            if (digits.Length != 6 && digits.Length != 8) return false;
            if (!uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value)) return false;
            color = digits.Length == 6 ? WithAlphaOf(value, current) : unchecked((int)value);
            return true;
        }

        // RGB (24 bits) with the alpha of `current`; alpha 0 becomes 255, so a color picked by its RGB is visible.
        private static int WithAlphaOf(uint rgb, int current)
        {
            uint alpha = (uint)current & 0xFF;
            if (alpha == 0) alpha = 0xFF;
            return unchecked((int)((rgb << 8) | alpha));
        }

        private const float BarGrayStart = 0.94f; // the bar's right strip is gray
        private const float BarSaturation = 0.40f; // the muted colors of Sprites/BetterToolbar/ColorBar.png
        private const float BarLightTop = 0.74f, BarLightSpan = 0.68f; // lightness at the top edge, and the drop to the bottom

        // The bar's color at x, y (0..1, y = 0 at the top): hue from left to right, lightness from the top down; the
        // strip at the right end is gray. Keeps the alpha of `current`. Must match the picture.
        public static int BarColor(float x, float y, int current)
        {
            x = Unit(x);
            float lightness = BarLightTop - BarLightSpan * Unit(y);
            float saturation = 0, hue = 0;
            if (x < BarGrayStart)
            {
                hue = x / BarGrayStart * 360;
                saturation = BarSaturation;
            }
            float chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
            float h = hue / 60;
            float second = chroma * (1 - Math.Abs(h % 2 - 1));
            float r = 0, g = 0, b = 0;
            switch ((int)h)
            {
                case 0: r = chroma; g = second; break;
                case 1: r = second; g = chroma; break;
                case 2: g = chroma; b = second; break;
                case 3: g = second; b = chroma; break;
                case 4: r = second; b = chroma; break;
                default: r = chroma; b = second; break;
            }
            float m = lightness - chroma / 2;
            uint rgb = (Channel(r + m) << 16) | (Channel(g + m) << 8) | Channel(b + m);
            return WithAlphaOf(rgb, current);
        }

        // The place on the bar (BarColor's x and y) that gives this color: gray colors go to the gray strip.
        public static void BarPlace(int color, out float x, out float y)
        {
            float r = ((color >> 24) & 0xFF) / 255f, g = ((color >> 16) & 0xFF) / 255f, b = ((color >> 8) & 0xFF) / 255f;
            float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            float delta = max - min;
            float lightness = (max + min) / 2;
            float saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * lightness - 1));
            y = Unit((BarLightTop - lightness) / BarLightSpan);
            if (saturation < 0.08f)
            {
                x = 0.97f;
                return;
            }
            float sector;
            if (max == r) sector = (g - b) / delta;
            else if (max == g) sector = (b - r) / delta + 2;
            else sector = (r - g) / delta + 4;
            if (sector < 0) sector += 6;
            x = sector * 60 / 360 * BarGrayStart;
        }

        private static float Unit(float value) => Math.Max(0f, Math.Min(1f, value));

        private static uint Channel(float value) => (uint)Math.Round(Unit(value) * 255);

        // Share of transparency in percent: 0 = solid, 100 = invisible.
        public static int Transparency(int color) => (int)Math.Round((255 - (color & 0xFF)) * 100.0 / 255);

        // Same color with the alpha for `percent` transparency (clamped to 0..100).
        public static int WithTransparency(int color, int percent)
        {
            int clamped = Math.Max(0, Math.Min(100, percent));
            int alpha = (int)Math.Round(255 * (100 - clamped) / 100.0);
            return unchecked((int)((uint)color & 0xFFFFFF00u)) | alpha;
        }

        // A measured button width that does not follow pixel rounding. The game snaps every edge to whole screen pixels, so
        // at most UI scales the same button measures up to a pixel more or less depending on where it stands. The bar is
        // centred: a width that follows the rounding moves the bar, which changes the rounding again, and it shakes.
        // Growth is taken at once; a drop only when it is more than rounding.
        public static float SteadyWidth(float held, float measured) =>
            held > 0 && measured <= held && held - measured < 2.5f ? held : measured;

        // Buttons per row so n buttons fill `rows` rows evenly; 0 = do not wrap.
        public static int PerRow(int visible, int rows)
        {
            if (rows <= 1 || visible < 2) return 0;
            return (visible + rows - 1) / rows;
        }

        // Where each new row starts when count buttons fill rows of at most perRow, spread evenly: 13 in rows of 4 is
        // 4, 3, 3, 3 (never one left alone at the end). Empty = one row.
        public static List<int> RowStarts(int count, int perRow)
        {
            var starts = new List<int>();
            if (perRow < 1 || count <= perRow) return starts;
            int rows = (count + perRow - 1) / perRow;
            for (int row = 1, at = 0; row < rows; row++)
            {
                at += count / rows + (row <= count % rows ? 1 : 0);
                starts.Add(at);
            }
            return starts;
        }

        // Fewest rows of at most `max` buttons, then spread evenly: 31 buttons, max 10 = 8+8+8+7, not 10+10+10+1.
        public static int EvenPerRow(int visible, int max)
        {
            if (max < 1 || visible <= max) return 0;
            return PerRow(visible, (visible + max - 1) / max);
        }

        // Row width for a group whose buildings come in runs from different mods, each run starting a new row:
        // the longest run, spread evenly when it is longer than the limit; 0 = do not wrap.
        public static int SegmentedPerRow(int[] runs, int fitAcrossToolbar, bool capToFit = false)
        {
            if (!SplitGroups || runs.Length < 2) return 0;
            int max = RowLimit(fitAcrossToolbar, capToFit);
            if (max < 1) return 0;
            int widest = 0;
            foreach (int run in runs) widest = Math.Max(widest, RunPerRow(run, max));
            return widest;
        }

        // Row length for one mod's run: the whole run when it fits, else spread evenly.
        public static int RunPerRow(int run, int max)
        {
            int even = EvenPerRow(run, max);
            return even > 0 ? even : run;
        }

        // Most buttons in one building row: MaxPerRow, or what fits across the bar when it is 0. capToFit: never more than
        // fits, when that is known. Rows are spread evenly under this limit, so it must be applied before spreading.
        public static int RowLimit(int fitAcrossToolbar, bool capToFit) =>
            MaxPerRow <= 0 ? fitAcrossToolbar
            : capToFit && fitAcrossToolbar > 0 ? Math.Min(MaxPerRow, fitAcrossToolbar) : MaxPerRow;

        // fitAcrossToolbar: buttons that fit across the bottom bar, used when MaxPerRow is 0 (0 = unknown yet).
        public static int BuildingPerRow(int visible, int fitAcrossToolbar, bool capToFit = false) =>
            !SplitGroups ? 0 : EvenPerRow(visible, RowLimit(fitAcrossToolbar, capToFit));

        // Most rows of group buttons the resized bar takes: the GroupRows maximum.
        public const int MaxBarRows = 4;

        // Width of the bar for the rows: per section, ceil(count / rows) buttons, plus the half button of slack that a
        // wrapped section has (one row, or a single button, does not wrap: see PerRow and WrapRow), on top of
        // the fixed part (margins, borders, padding). Sections without buttons take no room.
        public static float WidthForRows(int[] counts, float button, float fixedPart, int rows)
        {
            float width = fixedPart;
            int perRowMax = Math.Max(1, rows);
            foreach (int count in counts)
                if (count > 0) width += (float)Math.Ceiling(count / (float)perRowMax) * button + (perRowMax > 1 && count > 1 ? button / 2 : 0);
            return width;
        }

        // The fewest rows (1..maxRows) whose width fits in `width`; maxRows when none does.
        public static int RowsForWidth(int[] counts, float button, float fixedPart, float width, int maxRows)
        {
            for (int rows = 1; rows < maxRows; rows++)
                if (WidthForRows(counts, button, fixedPart, rows) <= width + 1) return rows; // 1 px for rounding
            return maxRows;
        }

        // Side edge: each row the icons need more than at the start adds a row while narrowing; widening takes it away,
        // but never below what the icons need now.
        public static int RowsWhileWidening(int startRows, int neededAtStart, int neededNow, int maxRows) =>
            Math.Min(maxRows, Math.Max(neededNow, startRows + neededNow - neededAtStart));

        // Top edge: the bar gains a row for each row height dragged up; a row appears when the bar is almost two rows high.
        public static int RowsForHeight(int startRows, float dragUp, float rowHeight, int maxRows)
        {
            if (rowHeight <= 0) return Math.Max(1, Math.Min(maxRows, startRows));
            int rows = (int)Math.Floor(startRows + dragUp / rowHeight + 0.15f);
            return Math.Max(1, Math.Min(maxRows, rows));
        }

        // Gear box steps of the bar width: from automatic (0) the first step is the width rounded to 50, plus or minus 50;
        // below 400 it is automatic again.
        public static int StepWidth(int value, int width, int direction)
        {
            if (value == 0) value = (int)(Math.Round(width / 50.0) * 50);
            int next = value + direction * 50;
            return next < 400 ? 0 : Math.Min(next, 4000);
        }
    }
}
