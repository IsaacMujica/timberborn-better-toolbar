using Bindito.Core;
using YourMod;

namespace ToolbarKitExample
{
    // Uses the game's own buildings, so the sample needs no models. In your mod, name your own.
    [Context("Game")]
    internal sealed class ExampleToolbar : ToolbarKit
    {
        // Without Better Toolbar: a "Pumps" group right after Water, and the campfire at the start of Housing.
        // With Better Toolbar: the pumps stay in Water under a "Pumps" filter, and the quick bar gets a "Water works" row.
        protected override void AddToToolbar()
        {
            AddGroup("ToolbarKitExample", "ToolbarKitExample.Pumps", "Sprites/BottomBar/BuildingGroups/Water", After("Water"),
                "WaterPump", "LargeWaterPump", "DeepWaterPump", "MechanicalPump", "DeepMechanicalPump", "CompactMechanicalPump");

            AddToGroup("Housing", 1, "Campfire");

            AddSubgroup("ToolbarKitExample.Pumps", "ToolbarKitExample.Pumps", "Water", 100,
                "WaterPump", "LargeWaterPump", "DeepWaterPump", "MechanicalPump", "DeepMechanicalPump", "CompactMechanicalPump");

            AddSection("ToolbarKitExample.WaterWorks", "ToolbarKitExample.WaterWorks", 100, "Discharge", "AquiferDrill", "g:Water");
        }
    }
}
