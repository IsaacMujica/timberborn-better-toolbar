using System.Collections.Generic;
using Bindito.Core;
using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace TimberbornBetterToolbar.ModSettingsIntegration
{
    // Loaded by OptionalModSettings only when Mod Settings is installed (never scanned by the game).
    public sealed class BetterToolbarModSettingsConfigurator : Configurator
    {
        protected override void Configure() => Bind<BetterToolbarModSettings>().AsSingleton();
    }

    public sealed class BetterToolbarModSettings : ModSettingsOwner
    {
        public BetterToolbarModSettings(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository repository)
            : base(settings, registry, repository)
        {
        }

        protected override string ModId => "LocalAI.TimberbornBetterToolbar";
        public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

        // Property names are the saved keys: keep them. Order follows ToolbarSettings.Options.
        public ModSetting<bool> FilterBySource { get; } = new ModSetting<bool>(true, Describe("FilterBySource"));
        public ModSetting<bool> FilterByType { get; } = new ModSetting<bool>(true, Describe("FilterByType"));
        public RangeIntModSetting FilterMinBuildings { get; } = new RangeIntModSetting(6, 2, 40, Describe("FilterMinBuildings"));
        public ModSetting<bool> NewLook { get; } = new ModSetting<bool>(true, Describe("NewLook"));
        // Colors are "RRGGBBAA" text; the picker has a transparency slider.
        public ColorModSetting BackgroundColor { get; } = new ColorModSetting("11302EFF", Describe("BackgroundColor"), true);
        public ColorModSetting BorderColor { get; } = new ColorModSetting("977D52FF", Describe("BorderColor"), true);
        public ModSetting<bool> SplitGroups { get; } = new ModSetting<bool>(true, Describe("SplitGroups"));
        public RangeIntModSetting MaxPerRow { get; } = new RangeIntModSetting(0, 0, 30, Describe("MaxPerRow"));
        public ModSetting<bool> RowPerMod { get; } = new ModSetting<bool>(true, Describe("RowPerMod"));
        public RangeIntModSetting GroupRows { get; } = new RangeIntModSetting(1, 1, 4, Describe("GroupRows"));
        public RangeIntModSetting BarWidth { get; } = new RangeIntModSetting(0, 0, 4000, Describe("BarWidth"));
        public ModSetting<bool> ShowQuickBar { get; } = new ModSetting<bool>(true, Describe("ShowQuickBar"));
        public ModSetting<bool> ShowSearch { get; } = new ModSetting<bool>(true, Describe("ShowSearch"));
        public ModSetting<bool> QuickBarAlwaysOpen { get; } = new ModSetting<bool>(false, Describe("QuickBarAlwaysOpen"));
        public RangeIntModSetting RecentCount { get; } = new RangeIntModSetting(6, 0, 12, Describe("RecentCount"));
        public ModSetting<bool> MoveOnlyInEdit { get; } = new ModSetting<bool>(false, Describe("MoveOnlyInEdit"));

        private static ModSettingDescriptor Describe(string name) =>
            ModSettingDescriptor.CreateLocalized("BetterToolbar.Setting" + name).SetLocalizedTooltip("BetterToolbar.Setting" + name + "Tooltip");

        protected override void OnAfterLoad()
        {
            // The in-game panel changes values through SetFromPanel; Mod Settings saves them.
            ToolbarSettings.External = SetFromPanel;
            ToolbarSettings.ApplyAll(CurrentValues());
            FilterBySource.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(FilterBySource), Num(FilterBySource.Value));
            FilterByType.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(FilterByType), Num(FilterByType.Value));
            FilterMinBuildings.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(FilterMinBuildings), FilterMinBuildings.Value);
            NewLook.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(NewLook), Num(NewLook.Value));
            BackgroundColor.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(BackgroundColor), ColorOf(BackgroundColor.Value, ToolbarSettings.BackgroundColor));
            BorderColor.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(BorderColor), ColorOf(BorderColor.Value, ToolbarSettings.BorderColor));
            SplitGroups.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(SplitGroups), Num(SplitGroups.Value));
            MaxPerRow.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(MaxPerRow), MaxPerRow.Value);
            RowPerMod.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(RowPerMod), Num(RowPerMod.Value));
            GroupRows.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(GroupRows), GroupRows.Value);
            BarWidth.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(BarWidth), BarWidth.Value);
            ShowQuickBar.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(ShowQuickBar), Num(ShowQuickBar.Value));
            ShowSearch.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(ShowSearch), Num(ShowSearch.Value));
            QuickBarAlwaysOpen.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(QuickBarAlwaysOpen), Num(QuickBarAlwaysOpen.Value));
            RecentCount.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(RecentCount), RecentCount.Value);
            MoveOnlyInEdit.ValueChanged += (_, _) => ToolbarSettings.Apply(nameof(MoveOnlyInEdit), Num(MoveOnlyInEdit.Value));
        }

        private IEnumerable<KeyValuePair<string, int>> CurrentValues() => new[]
        {
            Pair(nameof(FilterBySource), Num(FilterBySource.Value)),
            Pair(nameof(FilterByType), Num(FilterByType.Value)),
            Pair(nameof(FilterMinBuildings), FilterMinBuildings.Value),
            Pair(nameof(NewLook), Num(NewLook.Value)),
            Pair(nameof(BackgroundColor), ColorOf(BackgroundColor.Value, ToolbarSettings.BackgroundColor)),
            Pair(nameof(BorderColor), ColorOf(BorderColor.Value, ToolbarSettings.BorderColor)),
            Pair(nameof(SplitGroups), Num(SplitGroups.Value)),
            Pair(nameof(MaxPerRow), MaxPerRow.Value),
            Pair(nameof(RowPerMod), Num(RowPerMod.Value)),
            Pair(nameof(GroupRows), GroupRows.Value),
            Pair(nameof(BarWidth), BarWidth.Value),
            Pair(nameof(ShowQuickBar), Num(ShowQuickBar.Value)),
            Pair(nameof(ShowSearch), Num(ShowSearch.Value)),
            Pair(nameof(QuickBarAlwaysOpen), Num(QuickBarAlwaysOpen.Value)),
            Pair(nameof(RecentCount), RecentCount.Value),
            Pair(nameof(MoveOnlyInEdit), Num(MoveOnlyInEdit.Value)),
        };

        private void SetFromPanel(string key, int value)
        {
            switch (key)
            {
                case nameof(FilterBySource): FilterBySource.SetValue(value != 0); break;
                case nameof(FilterByType): FilterByType.SetValue(value != 0); break;
                case nameof(FilterMinBuildings): FilterMinBuildings.SetValue(value); break;
                case nameof(NewLook): NewLook.SetValue(value != 0); break;
                case nameof(BackgroundColor): BackgroundColor.SetValue(ToolbarSettings.Hex(value)); break;
                case nameof(BorderColor): BorderColor.SetValue(ToolbarSettings.Hex(value)); break;
                case nameof(SplitGroups): SplitGroups.SetValue(value != 0); break;
                case nameof(MaxPerRow): MaxPerRow.SetValue(value); break;
                case nameof(RowPerMod): RowPerMod.SetValue(value != 0); break;
                case nameof(GroupRows): GroupRows.SetValue(value); break;
                case nameof(BarWidth): BarWidth.SetValue(value); break;
                case nameof(ShowQuickBar): ShowQuickBar.SetValue(value != 0); break;
                case nameof(ShowSearch): ShowSearch.SetValue(value != 0); break;
                case nameof(QuickBarAlwaysOpen): QuickBarAlwaysOpen.SetValue(value != 0); break;
                case nameof(RecentCount): RecentCount.SetValue(value); break;
                case nameof(MoveOnlyInEdit): MoveOnlyInEdit.SetValue(value != 0); break;
            }
        }

        private static KeyValuePair<string, int> Pair(string key, int value) => new KeyValuePair<string, int>(key, value);

        private static int Num(bool value) => value ? 1 : 0;

        // Stored text back to 0xRRGGBBAA; text that is not a color keeps the current value.
        private static int ColorOf(string text, int current) => ToolbarSettings.TryHex(text, current, out int color) ? color : current;
    }
}
