# Better Toolbar

Better Toolbar is a Timberborn mod that makes the bottom toolbar yours. Hide the buildings you never use, put the ones you use most in order, pin favorites, filter big groups, and find any tool by typing its name.

[Steam Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3860876701) · [All my Timberborn mods](https://github.com/IsaacMujica/timberborn-mods)

![The quick bar: favorites, search and recent tools above the toolbar](pictures/03-quick-bar.gif)

## What it does for players

- Hide groups and buildings you don't use.
- Drag buttons into your own order.
- Pin favorites and reach recent tools in a quick bar.
- Search for any building by name.
- Filter an open group by mod or by building type.
- Resize the toolbar and choose its colors.

## Requirements

- Timberborn 1.1.2.9 or newer
- [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=3284904751) 2.4.1 or newer
- Optional: [Mod Settings](https://steamcommunity.com/sharedfiles/filedetails/?id=3283831040) (eMka), to change the settings from the main menu too

It changes nothing in your saves. Your layout is stored once and used for all of them.

## How it works

### Edit mode

The pencil button in the quick bar starts it. **-** hides a group or building, **+** shows it again, and **\*** pins a tool to favorites. Hidden buttons stay faded while you edit and disappear when you click the pencil again. "Show all" and "Reset" undo your changes.

![Hiding buildings in edit mode and bringing them back](pictures/01-edit-hide.gif)

### Dragging

It works in and out of edit mode, unless **Move buttons only in edit mode** is on. A press that moves less than 10 pixels stays a click.

- Any toolbar button moves inside its row. Group buttons and tools also move between the left, middle and right parts of the toolbar.
- Pipette Tool's button and the game's menu button can be moved and hidden too. What a click on them does stays the same.
- Any tool can be dropped on the favorites bar to pin it, search results, recent tools and section buttons included.
- A copy of the button follows the mouse, and a gold line shows where it will land.
- The game's next and previous tool keys skip hidden buttons and follow your order.

![Dragging a group to a new place in the toolbar](pictures/02-drag.gif)

### Rows

A group wider than the toolbar opens as a left-aligned grid with even rows. Base game buildings come first, then each mod's buildings start a new row. The mod is read from the game's own record of where each blueprint came from. The rows are counted again when you hide or show buttons. If you drop a building beside another mod's, that group keeps your own order from then on. Turn **Mod buildings on their own rows** off and on to sort it by mod again.

![The Storage group in rows, with the base game first and mod buildings below](pictures/04-group-rows.png)

### Quick bar

It holds the favorites and a six-dot grip. Point at the grip to open the pencil, the gear, the search box and the recent tools. In the search box, Enter picks the first match and Escape clears it. Buttons whose own name matches come first. Drag the grip to move the bar anywhere, or drop it within 40 pixels of the toolbar to dock it.

With mods that group their designs under one button, the design you pick follows the filters above the group. The search can also find such a group by its name or by any of its designs, if Better Toolbar supports that mod. Groups that only hold tools don't show a building count.

### Filters in an open group

When a group is open, a strip of icons sits between its buildings and the toolbar. The first half filters by source (the base game, then each mod) and the second half by type, such as materials or liquids in Storage.

- Click a filter to show only its buildings. Double-click to show everything.
- Right-click a filter to hide its buildings, or to show them again.
- In edit mode you can hide, rename and reorder filters, or add your own. Drag a building onto a type filter to give it that type.
- The strip shows only when a group has enough buildings and at least two filters.

![Showing only liquid storage, hiding a mod, and showing everything again](pictures/06-filters.gif)

### Look and size

The new look is a solid teal background with wood edges, centered group rows and a gold edge on the open group. Drag the toolbar's sides, top or corners to resize it, and double-click an edge to go back to the automatic size. Turning **New look** off brings back the base game look.

![Resizing the toolbar by its edge, then going back to the automatic size](pictures/05-resize.gif)

You can also pick your own background and border colors in the settings: click or drag on the color bar, type a color code, or change the transparency in steps of 10%. The toolbar changes when you let go. **Default** sets the base game toolbar's look: brown, 20% transparent and without a border.

![Choosing colors and transparency, then Default](pictures/08-colors.gif)

### Where your layout is stored

`%USERPROFILE%\AppData\LocalLow\Mechanistry\Timberborn\BetterToolbar\layout.txt`, with the settings in `settings.txt` next to it. With Mod Settings installed, Mod Settings keeps the values. The layout before the last save stays next to it as `layout.txt.bak`, and it is used when `layout.txt` is damaged.

Buttons that aren't in the game now, such as the other faction's or those of a mod that is off, keep their saved place. Buildings renamed in Decor and Leisure 0.31.1 keep their place, favorites and filters.

### Changes to the game

The mod patches seven game methods: loading the bottom bar, a button's visibility update, the two checks for whether a button or group is visible, the cancel input (so a right-click on a filter doesn't close the group), the tool description's position, and the record of which mod each blueprint comes from. The rest is layout changes on the existing buttons. If setup fails, it logs a warning and leaves the base game toolbar.

## Settings

The gear button next to the pencil opens them in the game. Changes are saved at once.

![Opening the settings and changing the rows and the look](pictures/07-gear.gif)

| Setting | Default | What it does |
|---|---|---|
| Filter by source | on | A filter for the base game and each mod |
| Filter by type | on | A filter for each building type |
| Min buildings for filters | 6 | Smaller groups show no filters (2 to 40) |
| New look | on | The teal background, wood edges and resizing |
| Background color, Border color | teal, wood | Color and transparency, new look only |
| Split big groups into rows | on | Off opens every group as one row |
| Max buildings per row | 0 | 0 is as wide as the toolbar; up to 30 |
| Mod buildings on their own rows | on | Each mod starts a new row |
| Move buttons only in edit mode | off | On, buttons can be dragged only after a click on the pencil |
| Group button rows | 1 | 1 to 4 |
| Toolbar width | 0 | 0 is automatic |
| Show quick bar | on | Can only be hidden when Mod Settings is installed, because you need it to turn the bar back on |
| Show search box | on | |
| Keep quick bar open | off | On keeps the pencil, search and recent tools visible |
| Recent tools shown | 6 | 0 to 12 |

## For mod authors

### Toolbar kit: groups and filters in a few lines

[`toolbar-kit/`](toolbar-kit) has one file that you copy into your mod. It gives your buildings a toolbar group of their own, and with Better Toolbar a filter or a quick bar row. Your mod doesn't need Better Toolbar for it.

```csharp
AddGroup("MyMod", "MyMod.Toolbar", "Sprites/MyMod/Toolbar", After("Water"), "MyPump", "MyTank");
AddSubgroup("MyMod.Pumps", "MyMod.PumpsFilter", "Water", 100, "MyPump");
```

The guide is in [toolbar-kit/README.md](toolbar-kit/README.md). The sections below are for Better Toolbar only.

### Building filters

A `ToolbarSubgroupSpec` gives the buildings it names their own filter in the strip above the group, in place of the
built-in types. Blueprint file, for example `Blueprints/ToolbarSubgroups/MyPumps.blueprint.json`:

```json
{ "ToolbarSubgroupSpec": { "Id": "MyMod.Pumps", "ToolGroupId": "BlockObjectToolGroupSpec.Water",
  "TitleLocKey": "MyMod.PumpsFilter", "Order": 100,
  "Buildings": [ "MyPump.Folktails", "MyPump.IronTeeth" ] } }
```

`ToolGroupId` is the group whose buildings are named (empty = any group). `TitleLocKey` must exist in your mod's
localization. A building named by two subgroups gets the first one in `Order`. A type the player set in edit mode wins over
both. Full example: `docs/example/Blueprints/ToolbarSubgroups/`.

### Toolbar sections

Your mod can add its own titled row of buttons to the quick bar. Players can collapse a section by clicking its title, or hide it in edit mode. Without Better Toolbar installed, a blueprint section is ignored.

**No code (blueprint):** add a file such as `Blueprints/ToolbarSections/ToolbarSection.MyMod.blueprint.json` to your mod:

```json
{ "ToolbarSectionSpec": { "Id": "MyMod.Water", "TitleLocKey": "MyMod.WaterSection", "Order": 100,
  "Entries": [ "Levee.Folktails", "Levee.IronTeeth", "g:WaterManagement" ] } }
```

Entries name existing toolbar buttons: a building blueprint name, `g:<tool group id>`, or this mod's keys (`bo:...`,
`id:<Moddable Tool Groups id>`). Names that do not exist (other faction, mod not installed) are skipped. Sections are
sorted by `Order`. Full example: `docs/example/`.

**C#:** reference `TimberbornBetterToolbar.dll` (Private=false), add `LocalAI.TimberbornBetterToolbar` to your manifest's
`RequiredMods`, then from a game-context singleton:

```csharp
public void Load() => ToolbarSections.Register(new SimpleToolbarSection("MyMod.Tools", "My tools", 100, new[] {
    ToolbarEntry.Button("Path"),
    ToolbarEntry.Custom("MyMod.Report", myIconSprite, "Show report", () => myPanel.Show()) }));
public void Unload() => ToolbarSections.Unregister("MyMod.Tools");
```

Implement `IToolbarSection` for entries that change, and call `ToolbarSections.Refresh()` after a change. A C# section with
the same id as a blueprint section replaces it. All calls on the main thread.

## Works with other mods

- Works with [Moddable Tool Groups](https://steamcommunity.com/sharedfiles/filedetails/?id=3612110827) and [CustomTools](https://steamcommunity.com/sharedfiles/filedetails/?id=3619414212): their tools and nested group rows can be hidden and reordered too. They are not required.
- Works next to [TImprove 4 UI](https://steamcommunity.com/sharedfiles/filedetails/?id=3472334132), which does not change the bottom bar.

## Known limits

- 0.6.11 was checked in the game with both factions, next to many other mods, at 80% UI scale only.
- "Reset" restores hidden buttons, favorites and recent tools at once. The base game button order comes back the next time a save is loaded.
- Without Moddable Tool Groups, other mods' tools that aren't buildings, crops or trees are remembered by type and position. If another mod adds more tools of the same type, their saved order or hiding can shift.
- For supported mods that group their designs, the search knows the group names in English only. Design names are searched in your game's language.

## Build it yourself

You need PowerShell 7, the .NET SDK, your own copy of Timberborn and the Harmony mod. The game's files are not included here. The build runs offline and writes to `staging/`, never to the Mods folder.

```powershell
pwsh -File scripts/Build-Package.ps1 -GamePath "<your Timberborn folder>"
```

- `-HarmonyPath` and `-ModSettingsPath` set those folders when they are not in the same Steam library as the game.
- `-StagingPath` changes where the package goes.
- Without Mod Settings, the package is built without its settings page.

To check the layout logic without the game, run `dotnet run --project tests/LayoutTests.csproj`.

## Report a problem

Post in the Discussions tab of the [Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3860876701) and attach your full log:

1. Close the game right after the problem happens, because the log is replaced each time the game starts.
2. Press Win+R, paste `%USERPROFILE%\AppData\LocalLow\Mechanistry\Timberborn` and press Enter.
3. Take `Player.log`, or `Player-prev.log` if you already restarted the game.
4. If the game showed an error window, also take the newest zip from `Documents\Timberborn\Error reports`.
5. Upload the files to a file host and paste the link in your post, with what you were doing and your mod list.

## About

- Version described: 0.6.11. The version history is in the Workshop page's Change Notes.
- Made with the help of AI: AI tools were used to write, test and document this mod.
- Licence: [MIT](LICENSE). You may reuse and change this code if you keep the copyright notice. It covers this repository only, not the game or other mods.
- This is a fan-made mod. It is not made or endorsed by Mechanistry.