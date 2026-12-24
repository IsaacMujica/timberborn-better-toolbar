using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Timberborn.BlueprintSystem;
using UnityEngine;

namespace System.Runtime.CompilerServices
{
    // Needed for init-only properties (records) on netstandard2.1.
    internal static class IsExternalInit
    {
    }
}

namespace TimberbornBetterToolbar
{
    // ---- Public API for other mods: toolbar sections ----
    //
    // A section is a titled row of buttons shown above the bottom bar, in Better Toolbar's quick bar.
    // Players can collapse a section (click its title) or hide it (edit mode). Two ways to add one:
    //
    // 1. No code: a blueprint file in your mod, for example Blueprints/ToolbarSections/MySection.blueprint.json:
    //    { "ToolbarSectionSpec": { "Id": "MyMod.Water", "TitleLocKey": "MyMod.WaterSection", "Order": 100,
    //      "Entries": [ "Levee.Folktails", "Levee.IronTeeth", "g:WaterManagement" ] } }
    //    Entries name existing toolbar buttons: a building blueprint name (Path.Folktails), "g:<tool group id>",
    //    or Better Toolbar's own keys ("bo:...", "id:..." with Moddable Tool Groups). Unknown names are skipped,
    //    so one file can list the buildings of both factions.
    //
    // 2. C#: reference TimberbornBetterToolbar.dll (Private=false), list "LocalAI.TimberbornBetterToolbar" in your
    //    manifest's RequiredMods, and call ToolbarSections.Register(section) from a game-context singleton's Load;
    //    call Unregister from Unload. Entries can also be your own buttons (icon, tooltip, click action).
    //    Call ToolbarSections.Refresh() after your entries change. Main thread only.

    public sealed record ToolbarSectionSpec : ComponentSpec
    {
        [Serialize] public string Id { get; init; }
        [Serialize] public string TitleLocKey { get; init; }
        [Serialize] public int Order { get; init; }
        [Serialize] public ImmutableArray<string> Entries { get; init; }
    }

    // ---- Public API for other mods: building subgroups (filters) ----
    //
    // A subgroup is a filter in the strip above an open group. Each building it names gets the subgroup's filter
    // in place of the built-in building types (materials, liquids, ...), so a mod's own buildings can form a filter
    // of their own. Blueprint file in your mod, for example Blueprints/ToolbarSubgroups/MyPumps.blueprint.json:
    //    { "ToolbarSubgroupSpec": { "Id": "MyMod.Pumps", "ToolGroupId": "BlockObjectToolGroupSpec.Water",
    //      "TitleLocKey": "MyMod.PumpsFilter", "Order": 100,
    //      "Buildings": [ "MyPump.Folktails", "MyPump.IronTeeth" ] } }
    //    ToolGroupId is the id of the group whose buildings are named (empty = any group). Buildings are blueprint
    //    names as in toolbar sections. A building named by two subgroups gets the first one, in Order.
    //    The player can still set a building's type by dragging it onto a filter in edit mode; that wins over both.

    public sealed record ToolbarSubgroupSpec : ComponentSpec
    {
        [Serialize] public string Id { get; init; }
        [Serialize] public string ToolGroupId { get; init; }
        [Serialize] public string TitleLocKey { get; init; }
        [Serialize] public int Order { get; init; }
        [Serialize] public ImmutableArray<string> Buildings { get; init; }
    }

    public interface IToolbarSection
    {
        string Id { get; }
        // Already localized text.
        string Title { get; }
        int Order { get; }
        IEnumerable<ToolbarEntry> GetEntries();
    }

    public sealed class ToolbarEntry
    {
        public string ButtonKey { get; private set; }
        public string Id { get; private set; }
        public Sprite Icon { get; private set; }
        public string Tooltip { get; private set; }
        public Action OnClick { get; private set; }

        // An existing toolbar button, named like in the blueprint Entries list.
        public static ToolbarEntry Button(string key) => new ToolbarEntry { ButtonKey = key };

        // A button of your own.
        public static ToolbarEntry Custom(string id, Sprite icon, string tooltip, Action onClick) =>
            new ToolbarEntry { Id = id, Icon = icon, Tooltip = tooltip, OnClick = onClick ?? throw new ArgumentNullException(nameof(onClick)) };
    }

    // A ready-made section for mods that just list buttons.
    public sealed class SimpleToolbarSection : IToolbarSection
    {
        private readonly List<ToolbarEntry> _entries;

        public SimpleToolbarSection(string id, string title, int order, IEnumerable<ToolbarEntry> entries)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Title = title ?? id;
            Order = order;
            _entries = new List<ToolbarEntry>(entries ?? Array.Empty<ToolbarEntry>());
        }

        public string Id { get; }
        public string Title { get; }
        public int Order { get; }
        public IEnumerable<ToolbarEntry> GetEntries() => _entries;
    }

    public static class ToolbarSections
    {
        private static readonly List<IToolbarSection> Registered = new List<IToolbarSection>();
        internal static event Action Changed;

        internal static IReadOnlyList<IToolbarSection> All => Registered;

        public static void Register(IToolbarSection section)
        {
            if (section == null) throw new ArgumentNullException(nameof(section));
            Registered.RemoveAll(s => s.Id == section.Id);
            Registered.Add(section);
            Changed?.Invoke();
        }

        public static void Unregister(string id)
        {
            if (Registered.RemoveAll(s => s.Id == id) > 0) Changed?.Invoke();
        }

        public static void Refresh() => Changed?.Invoke();
    }
}
