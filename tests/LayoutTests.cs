using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TimberbornBetterToolbar;

internal static class LayoutTests
{
    private static int _failed;
    private static int _changes;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
        if (!ok) _failed++;
    }

    private static void CountChange() => _changes++;

    // Every option back to its default (through Apply, so Changed fires as usual).
    private static void ResetSettings()
    {
        foreach (var option in ToolbarSettings.Options) ToolbarSettings.Apply(option.Key, option.Default);
    }

    private static string Types(string group, string name, string good, IReadOnlyCollection<string> groups, IReadOnlyCollection<string> needs) =>
        string.Join(",", BuildingTypes.TypesOf(group, name, good, groups, needs));

    // The mod/Localizations folder, found by going up from the build folder.
    private static string FindLocalizations()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var folder = Path.Combine(dir.FullName, "mod", "Localizations");
            if (File.Exists(Path.Combine(folder, "enUS.csv"))) return folder;
        }
        return null;
    }

    // Keys (first column) of a CSV file, header skipped.
    private static HashSet<string> CsvKeys(string path) =>
        new HashSet<string>(File.ReadAllLines(path).Skip(1).Where(line => line.Length > 0).Select(line => line.Split(',')[0]), StringComparer.Ordinal);

    // HSL lightness of an 0xRRGGBBAA color, 0..1.
    private static float Lightness(int color)
    {
        float r = (color >> 24) & 0xFF, g = (color >> 16) & 0xFF, b = (color >> 8) & 0xFF;
        return (Math.Max(r, Math.Max(g, b)) + Math.Min(r, Math.Min(g, b))) / 510f;
    }

    // The bar in numbers: centred on the screen, every edge snapped to whole pixels, its width made from the measured
    // button widths. Without SteadyWidth the bar keeps moving at some UI scales; with it, it must settle at every one.
    private static void CheckBarSettles()
    {
        int shaking = 0, before = 0;
        foreach (var (left, middle, screen) in new[] { (3, 16, 1920f), (3, 8, 3440f), (6, 13, 1920f), (2, 10, 3440f) })
            for (int percent = 50; percent <= 200; percent++)
            {
                if (Moves(left, middle, screen, percent / 100f, true)) shaking++;
                if (Moves(left, middle, screen, percent / 100f, false)) before++;
            }
        Check(before > 0, "the old rule shakes at some UI scales: " + before);
        Check(shaking == 0, "the bar settles at every UI scale: " + shaking);
    }

    private static bool Moves(int left, int middle, float pixels, float scale, bool steady)
    {
        double Snap(double v) => Math.Floor(v * scale + 0.5) / scale;
        double Widest(double x, int count, bool first) =>
            Enumerable.Range(0, first ? 1 : count).Max(i => Snap(x + 54 * (i + 1)) - Snap(x + 54 * i));
        float heldLeft = 0, heldMiddle = 0, heldFirst = 0;
        float Use(ref float held, double now) => held = steady ? ToolbarSettings.SteadyWidth(held, (float)now) : (float)now;
        double screen = pixels / scale, buttonLeft = 54, buttonMiddle = 54, least = 0;
        var places = new List<double>();
        for (int pass = 0; pass < 60; pass++)
        {
            double leftWidth = (left + 0.5) * Use(ref heldLeft, buttonLeft), middleWidth = (middle + 0.5) * Use(ref heldMiddle, buttonMiddle);
            double content = 38 + leftWidth + middleWidth, width = Math.Max(content, least), x = Snap((screen - width) / 2);
            double middleX = x + 24 + leftWidth + (middleWidth + width - content - middle * 54) / 2;
            buttonLeft = Widest(x + 14, left, false);
            buttonMiddle = Widest(middleX, middle, false);
            least = Math.Min(18 * Use(ref heldFirst, Widest(middleX, middle, true)), 0.9 * screen);
            places.Add(Math.Round(x, 3));
        }
        return places.Skip(40).Distinct().Count() > 1;
    }

    private static int Main()
    {
        ToolbarSettings.Changed += CountChange;

        var layout = new ToolbarLayout();
        var stock = new List<string> { "a", "b", "c", "d" };
        Check(layout.Arrange("r", stock).SequenceEqual(stock), "no saved order keeps stock order");

        layout.SetOrder("r", new[] { "c", "a", "b", "d" });
        Check(string.Join("", layout.Arrange("r", stock)) == "cabd", "saved order applied");

        // A new button (x) after b in stock order stays right after b; a removed one (d) is ignored.
        var withNew = new List<string> { "a", "b", "x", "c" };
        Check(string.Join("", layout.Arrange("r", withNew)) == "cabx", "new key follows its stock neighbour: " + string.Join("", layout.Arrange("r", withNew)));
        var newFirst = new List<string> { "y", "a", "b", "c", "d" };
        Check(layout.Arrange("r", newFirst)[0] == "y", "new key before every saved key stays first");

        // Buttons that are not on the bar now (other faction, mod off) keep their saved place when the rest is reordered.
        var places = new ToolbarLayout();
        places.SetOrder("r", new[] { "m", "a", "x", "y", "b", "c" });
        places.SetOrder("r", new[] { "c", "a", "b" });
        Check(string.Join("", places.Arrange("r", new List<string> { "a", "b", "c", "m", "x", "y" })) == "mcaxyb", "absent buttons keep their place: " + string.Join("", places.Arrange("r", new List<string> { "a", "b", "c", "m", "x", "y" })));

        // A button moved to another section is saved there only.
        places.SetOrder("left", new[] { "l", "a" });
        Check(places.SavedContainer("a", "r", new[] { "left", "r" }) == "r", "a button saved where it stands stays there");
        places.RemoveFromOrder("r", "a");
        Check(places.SavedContainer("a", "r", new[] { "left", "r" }) == "left" && places.SavedContainer("q", "r", new[] { "left", "r" }) == null, "a moved button goes to its saved section");

        places.SetMixed("in:g:Storage");
        Check(ToolbarLayout.Parse(places.Serialize()).IsMixed("in:g:Storage"), "a group in the player's own order survives save/load");
        places.ClearMixed();
        Check(!ToolbarLayout.Parse(places.Serialize()).IsMixed("in:g:Storage"), "groups sorted by mod again");

        // Buildings renamed by Decor and Leisure 0.31.1 keep what the player saved, unless the old name is another mod's.
        var decor = ToolbarLayout.Parse("hidden\tbo:FlowerArch.Folktails\norder\tr\tbo:PicnicTable.Folktails|bo:Farm\nfavorite\tbo:PicnicTable.Folktails\ntype\tbo:PicnicTable.Folktails\ttype:custom1\n");
        decor.Rename(ToolbarLayout.BuildingRenames(new List<string> { "bo:Farm", "bo:DLPicnicTable.Folktails", "bo:DLFlowerArch.Folktails" }));
        Check(decor.IsHidden("bo:DLFlowerArch.Folktails") && decor.IsFavorite("bo:DLPicnicTable.Folktails") && decor.TypeOf("bo:DLPicnicTable.Folktails") == "type:custom1"
              && string.Join(",", decor.Arrange("r", new List<string> { "bo:Farm", "bo:DLPicnicTable.Folktails" })) == "bo:DLPicnicTable.Folktails,bo:Farm", "renamed buildings keep place, hiding, favorite and type");
        Check(ToolbarLayout.BuildingRenames(new List<string> { "bo:PicnicTable.Folktails", "bo:DLPicnicTable.Folktails" }).Count == 0
              && ToolbarLayout.BuildingRenames(new List<string> { "bo:DLOther.Folktails" }).Count == 0, "both names in the game: nothing moves");

        // Crops saved by number (0.6.8 and older) are found again by name.
        var crops = ToolbarLayout.Parse("hidden\tt:P#1\norder\tr\tt:P#1|t:P#0|t:P#2\nfavorite\tt:P#0\n");
        crops.Rename(new Dictionary<string, string> { ["t:P#0"] = "plant:Carrot", ["t:P#1"] = "plant:Oak", ["t:P#2"] = "plant:Pine" });
        Check(crops.IsHidden("plant:Oak") && !crops.IsHidden("t:P#1") && crops.IsFavorite("plant:Carrot") && crops.Changed
              && string.Join(",", crops.Arrange("r", new List<string> { "plant:Carrot", "plant:Oak", "plant:Pine" })) == "plant:Oak,plant:Carrot,plant:Pine", "old crop keys become names");

        Check(ToolbarSettings.SteadyWidth(0, 54) == 54 && ToolbarSettings.SteadyWidth(54.3f, 53.6f) == 54.3f
              && ToolbarSettings.SteadyWidth(54, 54.3f) == 54.3f && ToolbarSettings.SteadyWidth(54, 40) == 40, "button width ignores pixel rounding, follows real changes");
        CheckBarSettles();

        layout.SetHidden("bo:Path", true);
        layout.SetFavorite("bo:Farm", true);
        layout.SetFavorite("bo:Lodge", true);
        layout.SetFavoriteOrder(new[] { "bo:Lodge", "bo:Farm" });
        for (int i = 0; i < 20; i++) layout.Touch("t" + i, 5);
        layout.Touch("t17", 5);
        Check(layout.Recent.Count == 5 && layout.Recent[0] == "t17" && layout.Recent.Distinct().Count() == 5, "recent: most recent first, unique, capped");

        var copy = ToolbarLayout.Parse(layout.Serialize());
        Check(copy.IsHidden("bo:Path") && !copy.IsHidden("bo:Farm"), "hidden survives save/load");
        Check(copy.Favorites.SequenceEqual(new[] { "bo:Lodge", "bo:Farm" }), "favorite order survives save/load");
        Check(string.Join("", copy.Arrange("r", stock)) == "cabd", "row order survives save/load");
        Check(copy.Recent.SequenceEqual(layout.Recent), "recent survives save/load");
        Check(copy.PanelDocked && copy.PanelX == 8, "panel docked by default");
        layout.SetPanel(false, 640.5f, 300);
        var moved = ToolbarLayout.Parse(layout.Serialize());
        Check(!moved.PanelDocked && Math.Abs(moved.PanelX - 640.5f) < 0.01f && moved.PanelY == 300, "free panel place survives save/load");
        Check(ToolbarLayout.Parse("panel\tfree\tx\t1").PanelDocked, "bad panel line keeps the docked default");
        Check(ToolbarLayout.Parse("garbage\nhidden\t\norder\tr\n\u0000").Favorites.Count == 0, "damaged text loads as empty layout");

        Check(ToolbarSettings.PerRow(11, 2) == 6, "11 group buttons in 2 rows = 6 per row");
        Check(string.Join(",", ToolbarSettings.RowStarts(13, 4)) == "4,7,10", "13 in rows of 4 = 4 + 3 + 3 + 3");
        Check(string.Join(",", ToolbarSettings.RowStarts(17, 6)) == "6,12" && ToolbarSettings.RowStarts(5, 5).Count == 0 && ToolbarSettings.RowStarts(5, 0).Count == 0, "17 in rows of 6 = 6 + 6 + 5; one row has no breaks");
        Check(ToolbarSettings.PerRow(30, 1) == 0, "1 row never wraps");
        Check(ToolbarSettings.EvenPerRow(10, 10) == 0, "10 buildings with max 10 stay in one row");
        Check(ToolbarSettings.EvenPerRow(31, 10) == 8, "31 buildings, max 10 = rows of 8, 8, 8, 7");
        Check(ToolbarSettings.EvenPerRow(12, 10) == 6, "12 buildings, max 10 = 6 + 6");
        Check(ToolbarSettings.EvenPerRow(21, 10) == 7, "21 buildings, max 10 = 7 + 7 + 7");
        Check(ToolbarSettings.SegmentedPerRow(new[] { 12, 5 }, 22) == 12, "runs 12 + 5 that fit: rows of 12, then the mod's 5");
        Check(ToolbarSettings.SegmentedPerRow(new[] { 30, 4 }, 22) == 15, "a run longer than the toolbar spreads evenly: 15 + 15, then 4");
        Check(ToolbarSettings.SegmentedPerRow(new[] { 18, 46 }, 22) == 18, "base 18 fits one row; mod 46 runs 16 + 16 + 14 under it");
        Check(ToolbarSettings.RunPerRow(46, 22) == 16 && ToolbarSettings.RunPerRow(18, 22) == 18, "each run keeps its own row length");
        Check(ToolbarSettings.SegmentedPerRow(new[] { 9 }, 22) == 0, "one source: no mod rows");
        Check(ToolbarSettings.BuildingPerRow(34, 22) == 17, "auto: 34 buildings, 22 fit across the toolbar = 17 + 17");
        Check(ToolbarSettings.BuildingPerRow(20, 22) == 0, "auto: 20 buildings fit in one toolbar-wide row");
        Check(ToolbarSettings.BuildingPerRow(34, 0) == 0, "auto with no toolbar layout yet leaves the row alone");
        Check(ToolbarSettings.RowLimit(16, true) == 16 && ToolbarSettings.RowLimit(0, true) == 0, "MaxPerRow 0: the limit is what fits");
        ResetSettings();
        ToolbarSettings.Apply("MaxPerRow", 22);
        Check(ToolbarSettings.SegmentedPerRow(new[] { 8, 37 }, 16, true) == ToolbarSettings.RunPerRow(37, ToolbarSettings.RowLimit(16, true)), "capped: the block is as wide as its longest line");
        Check(ToolbarSettings.SegmentedPerRow(new[] { 8, 37 }, 16, true) == 13 && ToolbarSettings.SegmentedPerRow(new[] { 15, 19, 3, 1 }, 16, true) == 15, "max 22, 16 fit: rows of 13 and 15");
        Check(ToolbarSettings.BuildingPerRow(20, 16, true) == 10 && ToolbarSettings.BuildingPerRow(20, 16) == 0, "max 22, 16 fit: 20 buildings wrap only when capped");
        Check(ToolbarSettings.RowLimit(0, true) == 22, "no fit known: no cap");
        ToolbarSettings.Apply("MaxPerRow", 10);
        Check(ToolbarSettings.BuildingPerRow(31, 22) == 8, "fixed max 10 ignores the toolbar width");
        ToolbarSettings.Apply("SplitGroups", 0);
        Check(ToolbarSettings.BuildingPerRow(31, 22) == 0, "split off keeps one row");
        ResetSettings();

        // Resizing: width of the bar per row count, the fewest rows for a width, the side and top edge rows, the width steps.
        var counts = new[] { 10, 5 };
        Check(ToolbarSettings.WidthForRows(counts, 40, 20, 1) == 620, "width: 1 row of 10 and 5 = 20 + 400 + 200, no slack");
        Check(ToolbarSettings.WidthForRows(counts, 40, 20, 2) == 380, "width: 2 rows = 20 + 220 + 140");
        Check(ToolbarSettings.WidthForRows(new[] { 0, 4 }, 40, 20, 1) == 180, "width: an empty section takes no room");
        Check(ToolbarSettings.RowsForWidth(counts, 40, 20, 380, 4) == 2 && ToolbarSettings.RowsForWidth(counts, 40, 20, 378, 4) == 3, "rows for width: fewest that fit");
        Check(ToolbarSettings.RowsForWidth(counts, 40, 20, 260, 4) == 4 && ToolbarSettings.RowsForWidth(counts, 40, 20, 100, 4) == 4, "rows for width: max when none fits");
        Check(ToolbarSettings.RowsWhileWidening(1, 1, 2, 4) == 2, "narrowing adds a row");
        Check(ToolbarSettings.RowsWhileWidening(2, 2, 1, 4) == 1 && ToolbarSettings.RowsWhileWidening(3, 2, 1, 4) == 2, "widening takes the row away, never below need");
        Check(ToolbarSettings.RowsWhileWidening(3, 1, 4, 4) == 4 && ToolbarSettings.RowsWhileWidening(1, 1, 1, 4) == 1, "rows clamp to the maximum");
        Check(ToolbarSettings.RowsForHeight(1, 30, 40, 4) == 1 && ToolbarSettings.RowsForHeight(1, 36, 40, 4) == 2, "second row near two rows high");
        Check(ToolbarSettings.RowsForHeight(4, 100, 40, 4) == 4 && ToolbarSettings.RowsForHeight(1, -100, 40, 4) == 1, "rows for height clamp to 1..max");
        Check(ToolbarSettings.StepWidth(0, 1234, 1) == 1300 && ToolbarSettings.StepWidth(0, 1234, -1) == 1200, "width steps start from the width rounded to 50");
        Check(ToolbarSettings.StepWidth(1200, 0, -1) == 1150 && ToolbarSettings.StepWidth(450, 0, -1) == 400 && ToolbarSettings.StepWidth(400, 0, -1) == 0, "width steps: under 400 is automatic");

        // Drop spot: the box a release lands beside (a gap, a short last row, two rows, one box, none).
        var gapBoxes = new List<DropBox> { new DropBox(0, 0, 10, 10), new DropBox(20, 0, 10, 10) };
        int gapAt = DropGeometry.NearestSlot(gapBoxes, 14, 5, out bool gapAfter);
        Check(gapAt == 0 && gapAfter, "drop in a gap: the nearer button, after its centre");
        int gapLeft = DropGeometry.NearestSlot(gapBoxes, 3, 5, out bool gapLeftAfter);
        Check(gapLeft == 0 && !gapLeftAfter, "drop left of a button's centre: before it");
        var shortRow = new List<DropBox> { new DropBox(0, 0, 10, 10), new DropBox(12, 0, 10, 10), new DropBox(24, 0, 10, 10), new DropBox(0, 20, 10, 10) };
        int right = DropGeometry.NearestSlot(shortRow, 40, 5, out bool rightAfter);
        Check(right == 2 && rightAfter, "right of a short row's last button: that row, after it");
        int below = DropGeometry.NearestSlot(shortRow, 5, 22, out bool belowAfter);
        Check(below == 3 && !belowAfter, "two rows: the row nearest in height");
        int above = DropGeometry.NearestSlot(shortRow, 5, 2, out bool aboveAfter);
        Check(above == 0 && !aboveAfter, "two rows: the upper row when the point is in it");
        int only = DropGeometry.NearestSlot(new List<DropBox> { new DropBox(0, 0, 10, 10) }, 100, 100, out bool onlyAfter);
        Check(only == 0 && onlyAfter, "one button: it is the choice, after its centre");
        Check(DropGeometry.NearestSlot(new List<DropBox>(), 1, 1, out _) == -1, "no buttons: no choice");

        // Options: clamp to Min..Max, MaxPerRow 1 becomes 2, Changed only on a real change.
        _changes = 0;
        Check(!ToolbarSettings.Apply("NoSuchOption", 1) && _changes == 0, "unknown option key is refused and raises nothing");
        Check(ToolbarSettings.Apply("MaxPerRow", 1) && ToolbarSettings.MaxPerRow == 2, "MaxPerRow 1 becomes 2");
        Check(ToolbarSettings.Apply("MaxPerRow", 99) && ToolbarSettings.MaxPerRow == 30, "MaxPerRow clamps to 30");
        ToolbarSettings.Apply("GroupRows", 0);
        Check(ToolbarSettings.GroupRows == 1, "GroupRows clamps to 1");
        ToolbarSettings.Apply("RecentCount", -5);
        Check(ToolbarSettings.RecentCount == 0, "RecentCount clamps to 0");
        ToolbarSettings.Apply("FilterMinBuildings", 1);
        Check(ToolbarSettings.FilterMinBuildings == 2, "FilterMinBuildings clamps to 2");
        ToolbarSettings.Apply("NewLook", 5);
        Check(ToolbarSettings.NewLook, "a bool option clamps to 1");
        ResetSettings();
        _changes = 0;
        ToolbarSettings.Apply("SplitGroups", 1);
        Check(_changes == 0, "same value raises no Changed");
        ToolbarSettings.Apply("SplitGroups", 0);
        Check(_changes == 1, "changed value raises Changed once");
        ResetSettings();
        _changes = 0;
        ToolbarSettings.ApplyAll(new[] { new KeyValuePair<string, int>("RecentCount", 3), new KeyValuePair<string, int>("ShowSearch", 0) });
        Check(_changes == 1 && ToolbarSettings.RecentCount == 3 && !ToolbarSettings.ShowSearch, "ApplyAll sets all and raises Changed once");
        _changes = 0;
        ToolbarSettings.ApplyAll(new KeyValuePair<string, int>[0]);
        Check(_changes == 1, "ApplyAll raises Changed even when nothing changed");
        ResetSettings();

        // Settings file: save and load round trip; bad lines are ignored.
        var settingsPath = Path.Combine(Path.GetTempPath(), "BetterToolbarSettingsTest.txt");
        ToolbarSettings.Apply("FilterMinBuildings", 9);
        ToolbarSettings.Apply("MaxPerRow", 7);
        ToolbarSettings.FilePath = settingsPath;
        ToolbarSettings.Save();
        ResetSettings();
        ToolbarSettings.Load();
        Check(ToolbarSettings.FilterMinBuildings == 9 && ToolbarSettings.MaxPerRow == 7, "settings survive save/load");
        File.WriteAllText(settingsPath, "FilterMinBuildings\t12\nbogus line\nNoSuchKey\t5\nMaxPerRow\tnot a number\nNewLook\t0\n");
        ResetSettings();
        ToolbarSettings.Load();
        Check(ToolbarSettings.FilterMinBuildings == 12 && ToolbarSettings.MaxPerRow == 0 && !ToolbarSettings.NewLook, "bad settings lines are ignored");
        ToolbarSettings.FilePath = null;
        File.Delete(settingsPath);
        ResetSettings();

        // Colors: the saved file keeps the negative int of a color whose red byte is high.
        ToolbarSettings.Apply("BorderColor", unchecked((int)0x977D52FF));
        ToolbarSettings.FilePath = settingsPath;
        ToolbarSettings.Save();
        ResetSettings();
        ToolbarSettings.Load();
        Check(ToolbarSettings.BorderColor == unchecked((int)0x977D52FF) && ToolbarSettings.BackgroundColor == 0x11302EFF, "both colors survive save/load");
        ToolbarSettings.FilePath = null;
        File.Delete(settingsPath);
        ResetSettings();

        // Hex text and transparency steps.
        int brown = unchecked((int)0x977D52FF);
        Check(ToolbarSettings.Hex(0x11302EFF) == "11302EFF" && ToolbarSettings.Hex(brown) == "977D52FF", "Hex writes RRGGBBAA in upper case");
        Check(ToolbarSettings.TryHex(" #977d52 ", unchecked((int)0x11302E80), out int hexSix) && hexSix == unchecked((int)0x977D5280), "6 digits with # keep the alpha of the current color");
        Check(ToolbarSettings.TryHex("11302E40", 0, out int hexEight) && hexEight == 0x11302E40, "8 digits are taken as given");
        Check(ToolbarSettings.TryHex("112233", 0, out int hexZero) && (hexZero & 0xFF) == 0xFF, "6 digits with alpha 0 become visible");
        Check(ToolbarSettings.TryHex("11223300", 0, out int hexZero8) && hexZero8 == 0x11223300, "8 digits are taken as given, alpha 0 included");
        foreach (int defaultColor in new[] { 0x11302EFF, unchecked((int)0x977D52FF) })
        {
            int invisible = ToolbarSettings.WithTransparency(defaultColor, 100);
            Check(ToolbarSettings.TryHex(ToolbarSettings.Hex(invisible), defaultColor, out int roundTrip) && roundTrip == invisible && ToolbarSettings.Transparency(roundTrip) == 100,
                "100% transparency survives Hex and TryHex: " + ToolbarSettings.Hex(invisible));
        }
        Check(!ToolbarSettings.TryHex("12345", 0, out _) && !ToolbarSettings.TryHex("GGGGGG", 0, out _) && !ToolbarSettings.TryHex("", 0, out _) && !ToolbarSettings.TryHex(null, 0, out _), "bad hex text is refused");
        Check(ToolbarSettings.Transparency(ToolbarSettings.BaseGameBackground) == 20 && ToolbarSettings.Transparency(ToolbarSettings.BaseGameBorder) == 100, "Default button: the stock bar's 20% and no edge");
        Check(ToolbarSettings.Options.Where(o => o.IsColor).All(o => o.BaseGame != 0 && o.BaseGame != o.Default), "every color has a base game value");
        Check(ToolbarSettings.Transparency(0x11302EFF) == 0 && ToolbarSettings.Transparency(0x11302E00) == 100, "transparency: alpha 255 is 0%, alpha 0 is 100%");
        Check(ToolbarSettings.WithTransparency(0x11302EFF, 30) == 0x11302EB2 && ToolbarSettings.Transparency(0x11302EB2) == 30, "30% keeps the color and sets alpha 178");
        Check(ToolbarSettings.WithTransparency(0x11302EFF, 0) == 0x11302EFF && ToolbarSettings.WithTransparency(0x11302EFF, 100) == 0x11302E00, "0% and 100% are the ends");
        Check(ToolbarSettings.WithTransparency(0x11302EFF, 150) == 0x11302E00 && ToolbarSettings.WithTransparency(0x11302EFF, -5) == 0x11302EFF, "transparency clamps to 0..100");

        // Color bar: corners, the gray strip, alpha, and a round trip through BarPlace.
        Check(Math.Abs(Lightness(ToolbarSettings.BarColor(0.3f, 0f, -1)) - 0.74f) <= 0.01f, "bar top has lightness 0.74");
        Check(Math.Abs(Lightness(ToolbarSettings.BarColor(0.3f, 1f, -1)) - 0.06f) <= 0.01f, "bar bottom has lightness 0.06");
        ToolbarSettings.BarPlace(0x11302EFF, out float tealX, out float tealY);
        ToolbarSettings.BarPlace(unchecked((int)0x977D52FF), out float woodX, out float woodY);
        Check(Math.Abs(tealX - 0.46f) <= 0.03f && Math.Abs(tealY - 0.90f) <= 0.03f, "teal 11302E lands near x 0.46, y 0.90 on the bar");
        Check(Math.Abs(woodX - 0.10f) <= 0.03f && Math.Abs(woodY - 0.41f) <= 0.03f, "wood 977D52 lands near x 0.10, y 0.41 on the bar");
        int gray = ToolbarSettings.BarColor(1f, 0.5f, -1);
        Check((gray >> 24 & 0xFF) == (gray >> 16 & 0xFF) && (gray >> 16 & 0xFF) == (gray >> 8 & 0xFF), "bar right strip is a gray");
        Check((ToolbarSettings.BarColor(0.5f, 0.5f, unchecked((int)0x11302E80)) & 0xFF) == 0x80, "bar keeps the alpha of the current color");
        Check((ToolbarSettings.BarColor(0.5f, 0.5f, 0x11302E00) & 0xFF) == 0xFF, "bar alpha 0 becomes 255");
        int roundTripFailures = 0;
        for (int i = 0; i < 20; i++)
        {
            float px = (i * 0.37f) % 1f, py = 0.15f + i * 0.035f;
            ToolbarSettings.BarPlace(ToolbarSettings.BarColor(px, py, -1), out float backX, out float backY);
            bool sameX = px >= 0.94f ? backX >= 0.94f : Math.Abs(backX - px) <= 0.02f;
            if (!sameX || Math.Abs(backY - py) > 0.02f) roundTripFailures++;
        }
        Check(roundTripFailures == 0, "BarPlace(BarColor(p)) returns p for 20 points (y 0.15 to 0.8)");

        // Change: with External set, the value goes there (clamped) and is not applied here.
        string seen = null;
        ToolbarSettings.External = (key, value) => seen = key + "=" + value;
        ToolbarSettings.Change("MaxPerRow", 12);
        Check(seen == "MaxPerRow=12" && ToolbarSettings.MaxPerRow == 0, "Change with External set does not apply the value itself");
        ToolbarSettings.Change("MaxPerRow", 1);
        Check(seen == "MaxPerRow=2", "Change with External set clamps first");
        ToolbarSettings.External = null;
        ToolbarSettings.Change("MaxPerRow", 12);
        Check(ToolbarSettings.MaxPerRow == 12, "Change without External applies the value");
        ResetSettings();

        // Group filters: click, right-click hide, refused hide, show all.
        var a = new[] { "base", "liquids" };
        var b = new[] { "base", "underground" };
        var c = new[] { "mod:Dam", "liquids" };
        var all = new List<IReadOnlyCollection<string>> { a, b, c };
        var liquidsOnly = new List<IReadOnlyCollection<string>> { a, c };
        var designs = new[] { SearchMatch.Words("Beams"), "Diamond Beam", "Cross Beam" };
        Check(SearchMatch.Rank("beam", "Arch Brace", designs) == 2, "search finds a design group by its other designs");
        Check(SearchMatch.Rank("arch", "Arch Brace", designs) == 0 && SearchMatch.Rank("BRACE", "Arch Brace", designs) == 1,
            "search puts a button's own name before its group");
        Check(SearchMatch.Rank("lamp", "Arch Brace", designs) == SearchMatch.None, "search leaves out other buttons");
        Check(SearchMatch.Words("FlowerBoxes") == "Flower Boxes", "a design group id is searched as words");

        var filter = new GroupFilter();
        Check(!filter.Active && filter.Shows(a) && filter.State("liquids") == FilterState.Shown, "a new group filter shows everything");
        filter.Click("liquids");
        Check(filter.Active && filter.Shows(a) && !filter.Shows(b) && filter.State("liquids") == FilterState.Shown && filter.State("underground") == FilterState.Dimmed, "click shows only that filter; the others are dimmed");
        Check(filter.ToggleHide("underground", all) && filter.State("underground") == FilterState.Crossed, "after a click, hiding another filter works");
        Check(filter.Shows(a) && !filter.Shows(b), "a hidden filter stays hidden");
        Check(filter.ToggleHide("underground", all) && filter.State("underground") == FilterState.Dimmed, "hiding a hidden filter again shows it");
        filter.ShowAll();
        Check(!filter.Active && filter.State("liquids") == FilterState.Shown, "show all clears the filter");
        Check(!filter.ToggleHide("liquids", liquidsOnly) && filter.Shows(a) && filter.State("liquids") == FilterState.Shown, "hide is refused when no building would show");
        Check(filter.ToggleHide("liquids", all) && filter.State("liquids") == FilterState.Crossed, "hide is allowed while some building still shows");
        filter.ShowAll();
        filter.ToggleHide("underground", all);
        filter.Click("base");
        Check(filter.State("underground") == FilterState.Dimmed && filter.Shows(b), "a click clears the right-click hides");

        // Building types from blueprint names, with fallbacks.
        Check(Types("Storage", "SmallTank.Folktails", null, null, null) == "liquids", "SmallTank is liquids");
        Check(Types("Storage", "UndergroundPile.Folktails", null, null, null) == "materials,underground", "UndergroundPile: materials, then underground");
        Check(Types("Storage", "RoofCrate.IronTeeth", null, null, null) == "ingredients,aboveground", "RoofCrate: ingredients, then aboveground");
        Check(Types("Decoration", "RoofLantern", null, null, null) == "lights", "RoofLantern is a light (first match wins)");
        Check(Types("Decoration", "WallBanner", null, null, null) == "walls", "WallBanner is a wall");
        foreach (var (group, name) in new[] { ("Decoration", "PicnicTable"), ("Decoration", "FlowerArch"), ("Decoration", "LogBench"), ("Decoration", "StoneLantern"),
                     ("Decoration", "Chimney"), ("Decoration", "WallBanner"), ("Wellbeing", "FerrisWheel"), ("Landscaping", "StoneDam") })
            foreach (var faction in new[] { ".Folktails", ".IronTeeth" })
                Check(Types(group, "DL" + name + faction, null, null, null) == Types(group, name + faction, null, null, null)
                      && ToolbarLayout.BuildingRenames(new List<string> { "bo:DL" + name + faction }).ContainsKey("bo:" + name + faction), "renamed " + name + faction + ": same type, saved data moves");
        Check(Types("Decoration", "Roof2x3", null, null, null) == "roofs", "Roof2x3 is a roof");
        Check(Types("Wellbeing", "AromaLounge.Folktails", null, null, null) == "social", "AromaLounge in Folktails is social");
        Check(Types("Wellbeing", "AromaLounge.IronTeeth", null, null, null) == "fun", "AromaLounge in IronTeeth is fun");
        Check(Types("Storage", "MysteryDepot.Folktails", "Liquid", null, null) == "liquids", "unknown storage with goodType Liquid is liquids");
        Check(Types("Wellbeing", "MysteryHut.Folktails", null, new[] { "BasicNeeds", "Fun" }, null) == "fun", "unknown wellbeing building: Fun beats BasicNeeds");
        Check(Types("Nope", "SmallTank.Folktails", null, null, null) == "" && BuildingTypes.For("Nope").Count == 0, "unknown group has no types");

        // Layout: types, filter names, custom filters.
        var typed = new ToolbarLayout();
        typed.SetType("bo:SmallTank", "type:custom1");
        Check(typed.TypeOf("bo:SmallTank") == "type:custom1" && typed.TypeOf("bo:Other") == null, "a building keeps its own type");
        typed.SetFilterName("Storage", "base", "  Mine\tstuff\n ");
        Check(typed.FilterName("Storage", "base") == "Mine stuff", "filter name: tabs and line ends become spaces, trimmed");
        typed.SetFilterName("Storage", "liquids", new string('x', 50));
        Check(typed.FilterName("Storage", "liquids").Length == 40, "filter name is at most 40 characters");
        typed.SetFilterName("Storage", "base", "   ");
        Check(typed.FilterName("Storage", "base") == null, "a blank filter name removes the name");
        var pots = typed.AddCustomFilter("Storage", "Pots");
        var crates = typed.AddCustomFilter("Storage", "Crates");
        Check(pots == "type:custom1" && crates == "type:custom2" && typed.AddCustomFilter("Storage", " ") == null, "custom filters numbered from 1; a blank name adds none");
        Check(string.Join(",", typed.CustomFilters("Storage")) == "type:custom1,type:custom2" && typed.CustomFilters("Liquids").Count() == 0, "custom filters are listed per group");
        typed.SetHidden("f:Storage|type:custom1", true);
        typed.SetHidden("f:Storage|base", true);
        typed.SetHidden("bo:Path", true);
        typed.UnhideAll("f:");
        Check(!typed.IsHidden("f:Storage|type:custom1") && !typed.IsHidden("f:Storage|base") && typed.IsHidden("bo:Path"), "UnhideAll removes only that prefix");
        var saved = ToolbarLayout.Parse(typed.Serialize());
        Check(saved.TypeOf("bo:SmallTank") == "type:custom1" && saved.FilterName("Storage", "base") == null
            && saved.FilterName("Storage", "liquids").Length == 40 && saved.CustomFilters("Storage").SequenceEqual(new[] { "type:custom1", "type:custom2" }),
            "types, filter names and custom filters survive save/load");
        saved.Reset();
        Check(saved.TypeOf("bo:SmallTank") == null && saved.CustomFilters("Storage").Count() == 0, "Reset clears types and filter names");

        var damaged = ToolbarLayout.Parse("type\tbo:X\ntype\t\tcustom1\nfiltername\tStorage\tbase\nfiltername\tStorage\tbase\t\nfiltername\t\tbase\tName\n");
        Check(damaged.TypeOf("bo:X") == null && damaged.FilterName("Storage", "base") == null && damaged.CustomFilters("Storage").Count() == 0, "damaged type and filter-name lines are ignored");

        var oldFile = ToolbarLayout.Parse("# Better Toolbar layout v1\nhidden\tbo:Path\nfavorite\tbo:Farm\nrecent\tt1\npanel\tdocked\t8\t0\norder\tr\tc|a|b|d\n");
        Check(oldFile.IsHidden("bo:Path") && oldFile.IsFavorite("bo:Farm") && oldFile.TypeOf("bo:Path") == null && string.Join("", oldFile.Arrange("r", stock)) == "cabd", "a 0.4.7 layout file still loads");

        // Update from 0.6.8: every kind of line it wrote is kept, also after the crops get their names and the file is saved again.
        var from068 = ToolbarLayout.Parse("# Better Toolbar layout v1\nhidden\tg:TreeCutting\nhidden\tf:Storage:base\n"
            + "order\tleft\tt:Cursor#0|g:Fields|g:Forestry\norder\tgroups\tg:Storage|g:Paths|g:Water\norder\tin:g:Fields\tt:P#1|t:P#0\n"
            + "order\tin:g:Storage\tbo:Tank.Folktails|bo:Pile.Folktails\nfavorite\tbo:Farm\nfavorite\tt:P#0\nrecent\tt:P#1\n"
            + "type\tbo:Pile.Folktails\ttype:custom1\nfiltername\tStorage\ttype:custom1\tMine\npanel\tfree\t-831.3\t255\n");
        from068.Rename(new Dictionary<string, string> { ["t:P#0"] = "plant:Carrot", ["t:P#1"] = "plant:Oak" });
        var updated = ToolbarLayout.Parse(from068.Serialize());
        string Order(string row, params string[] stockOrder) => string.Join(",", updated.Arrange(row, stockOrder));
        Check(updated.IsHidden("g:TreeCutting") && updated.IsHidden("f:Storage:base"), "0.6.8 update: hidden buttons");
        Check(Order("left", "g:Fields", "g:Forestry", "t:Cursor#0") == "t:Cursor#0,g:Fields,g:Forestry"
              && Order("groups", "g:Paths", "g:Water", "g:Storage") == "g:Storage,g:Paths,g:Water"
              && Order("in:g:Storage", "bo:Pile.Folktails", "bo:Tank.Folktails") == "bo:Tank.Folktails,bo:Pile.Folktails"
              && Order("in:g:Fields", "plant:Carrot", "plant:Oak") == "plant:Oak,plant:Carrot", "0.6.8 update: order of every row, crops included");
        Check(updated.Favorites.SequenceEqual(new[] { "bo:Farm", "plant:Carrot" }) && updated.Recent.SequenceEqual(new[] { "plant:Oak" }), "0.6.8 update: favorites and recent");
        Check(updated.TypeOf("bo:Pile.Folktails") == "type:custom1" && updated.FilterName("Storage", "type:custom1") == "Mine", "0.6.8 update: types and filter names");
        Check(!updated.PanelDocked && Math.Abs(updated.PanelX + 831.3f) < 0.01f && updated.PanelY == 255, "0.6.8 update: quick bar place");
        Check(!updated.IsMixed("in:g:Storage") && !ToolbarSettings.MoveOnlyInEdit, "0.6.8 update: nothing new is switched on");

        // A damaged layout file: the copy of the save before it is used, and saving again does not lose that copy.
        var folder = Path.Combine(Path.GetTempPath(), "BetterToolbarTests-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "layout.txt");
        try
        {
            Check(ToolbarLayout.Load(file).Favorites.Count == 0, "no layout file: stock layout");
            var kept = new ToolbarLayout();
            kept.SetFavorite("bo:Farm", true);
            kept.SaveIfChanged(file);
            kept.SetFavorite("bo:Lodge", true);
            kept.SaveIfChanged(file);
            Check(ToolbarLayout.Load(file).Favorites.Count == 2, "layout file loads");
            File.WriteAllText(file, "\0\0\0\0");
            var rescued = ToolbarLayout.Load(file);
            Check(rescued.IsFavorite("bo:Farm"), "damaged layout file: the copy is used");
            rescued.SetFavorite("bo:Path", true);
            rescued.SaveIfChanged(file);
            Check(ToolbarLayout.Load(file).IsFavorite("bo:Path") && File.ReadAllText(file + ".bak").Contains("bo:Farm"), "saving over a damaged file keeps the good copy");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        // Every enUS key exists in esES, and the reverse.
        var localizations = FindLocalizations();
        if (localizations == null) Check(false, "localization files found");
        else
        {
            var en = CsvKeys(Path.Combine(localizations, "enUS.csv"));
            var es = CsvKeys(Path.Combine(localizations, "esES.csv"));
            Check(en.Count > 0 && en.SetEquals(es), "every enUS key exists in esES and the reverse");
        }

        ToolbarSettings.Changed -= CountChange;
        Console.WriteLine(_failed == 0 ? "All checks passed." : _failed + " check(s) failed.");
        return _failed == 0 ? 0 : 1;
    }
}
