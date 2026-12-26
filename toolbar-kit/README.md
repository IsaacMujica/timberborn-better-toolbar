# Toolbar groups and sub-groups for modders

Put your buildings in a toolbar group of your own, or give them their own filter in Better Toolbar. Copy one file into your mod and call a few methods. Your mod keeps working for players without Better Toolbar.

## Quick start

1. Copy [`ToolbarKit.cs`](ToolbarKit.cs) into your mod and change its namespace. It needs no Harmony and no other mod.
2. Add this class. The game finds it by itself.

```csharp
[Context("Game")]
internal sealed class MyToolbar : ToolbarKit
{
    protected override void AddToToolbar()
    {
        AddGroup("MyMod", "MyMod.Toolbar", "Sprites/MyMod/Toolbar", After("Water"), "MyPump", "MyTank");
        AddSubgroup("MyMod.Pumps", "MyMod.PumpsFilter", "Water", 100, "MyPump");
    }
}
```

3. Put the names in your `Localizations` file: here `MyMod.Toolbar` and `MyMod.PumpsFilter`.
4. Leave `ToolGroupId` in your building blueprints on one of the game's groups, here `Water`. That is where the building goes with Better Toolbar, and if anything fails.
5. List Better Toolbar in `OptionalMods`, so that it loads before your mod: `{ "Id": "LocalAI.TimberbornBetterToolbar", "MinimumVersion": "0.6.8.0" }`

| Player has | Result of the example |
|---|---|
| No Better Toolbar | A "MyMod" group right after Water with both buildings |
| Better Toolbar | Both buildings in Water, and a filter of its own for `MyPump` |

## Methods

| Method | What it does | Without Better Toolbar | With it |
|---|---|---|---|
| `AddGroup(id, nameLocKey, icon, order, buildings…)` | New group button | Shown | Only if `KeepGroupsWithBetterToolbar` is true |
| `AddToGroup(groupId, firstOrder, buildings…)` | Moves buildings to an existing group | Works | Works for the game's groups; for other groups only if `KeepGroupsWithBetterToolbar` is true |
| `AddSubgroup(id, titleLocKey, groupId, order, buildings…)` | A filter above the open group | Does nothing | Shown |
| `AddSection(id, titleLocKey, order, entries…)` | A titled row in the quick bar | Does nothing | Shown |
| `After("Water")`, `Before("Food")` | Place next to one of the game's groups | | |
| `HasBetterToolbar` | True if the player has it | | |
| `KeepGroupsWithBetterToolbar` | Override it with `true` to always show your own groups | | |

- **Building names:** `"MyPump"` covers `MyPump.Folktails`, `MyPump.IronTeeth` and other factions' versions. `"MyPump.Folktails"` covers that one only. For another faction's building in `AddSubgroup` or `AddSection`, write the full name.
- **Icons:** the path in your mod without extension. The game's group icons are 112 x 112 pixels.
- **The game's groups:** Paths, Landscaping, Storage, DistrictManagement, Housing, Water, Food, Wood, Metal, Power, Science, Automation, Wellbeing, Decoration, Monuments, Ruins.
- **A group without buildings** in the faction being played gets no button.

## When something is wrong

Look in `Player.log` for your mod's name. An error in `AddToToolbar` is written there, that class is left out and the game loads. A building name that nothing in the game has is listed too: that is a typing mistake, or a building of the other faction.

## Without code

**A group:** add `Blueprints/BlockObjectToolGroups/BlockObjectToolGroup.MyMod.blueprint.json`, and set `"ToolGroupId": "MyMod"` in the `PlaceableBlockObjectSpec` of your buildings. This group also shows with Better Toolbar.

```json
{ "BlockObjectToolGroupSpec": { "Id": "MyMod", "Order": 46, "NameLocKey": "MyMod.Toolbar",
  "Icon": "Sprites/MyMod/Toolbar", "FallbackGroup": false } }
```

**A filter or a quick bar row:** see [For mod authors](../README.md#for-mod-authors) in Better Toolbar's README.

## Other toolbar mods

- **Buttons that aren't buildings**, or rows that change while playing: use Better Toolbar's own C# calls (`ToolbarSections.Register`), described in its README.
- **Groups inside groups**, for players without Better Toolbar: the mod Moddable Tool Groups does that. The kit doesn't copy it.

## Limits

- The game's bar has room for about 35 buttons on a 1920-wide screen, so use one group for your mod, not several.
- `AddToGroup` with another mod's group: if the player doesn't have that mod, the game puts the building in its "Other" group.
- `AddGroup` and `AddToGroup` change the building's `ToolGroupId`. A mod that looks at it, for example to recognise decorations by the group "Decoration", then sees your group id.
- The kit adds its groups through a private field of the game's asset loader. If a game update changes it, you get a warning in the log and the buildings stay in the game's groups.

## Example

[`example/`](example) is a small complete mod that uses the game's own pumps. To build it, use the .NET SDK and your own copy of the game:

```
dotnet build toolbar-kit/example/ToolbarKitExample.csproj -c Release -p:TimberbornManagedDirectory="<your Timberborn folder>/Timberborn_Data/Managed"
```

Put the DLL in a folder with the files of `example/mod`, and that folder in `Documents/Timberborn/Mods`. Take it out again afterwards: it moves the game's pumps and campfire on the toolbar.

Tested in game version 1.1.2.9, with and without Better Toolbar. MIT licence, like the rest of this repository.
