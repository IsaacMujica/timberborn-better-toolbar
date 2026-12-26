using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TimberbornBetterToolbar
{
    // One type of buildings in a group. Extra types are added next to the main type when they match too.
    internal sealed class BuildingType
    {
        internal BuildingType(string id, string pattern, bool extra)
        {
            Id = id;
            LocKey = "BetterToolbar.Type." + id;
            Names = new Regex("^(?:" + pattern + ")$", RegexOptions.CultureInvariant);
            Extra = extra;
        }

        internal string Id { get; }
        internal string LocKey { get; }
        internal Regex Names { get; }
        internal bool Extra { get; }
    }

    // Building types per group for the filter strip. Plain C# (no Unity) so it can be tested outside the game.
    internal static class BuildingTypes
    {
        // T = a main type; X = an Extra type (added after the main one).
        private static BuildingType T(string id, string pattern) => new BuildingType(id, pattern, false);
        private static BuildingType X(string id, string pattern) => new BuildingType(id, pattern, true);

        private static readonly Dictionary<string, IReadOnlyList<BuildingType>> Groups = new Dictionary<string, IReadOnlyList<BuildingType>>(StringComparer.Ordinal)
        {
            ["Paths"] = new[]
            {
                T("paths", @"Path|.*Stairs|Gate|Airlock"),
                T("platforms", @".*Platform.*|GardenDeck"),
                T("bridges", @"SuspensionBridge.*|Overhang.*"),
                T("transport", @"Zipline.*|.*Tubeway.*"),
            },
            ["Landscaping"] = new[]
            {
                T("dams", @".*Dam|Levee|DamPlanter|DamWall|LampWall"),
                T("gates", @".*Floodgate|.*Valve"),
                T("barriers", @".*Barrier|ImpermeableFloor"),
                T("terrain", @".*Dynamite|ExplosivesFactory|Tunnel|DirtExcavator|TerrainBlock"),
            },
            ["Storage"] = new[]
            {
                T("materials", @".*Pile|LeanToRack|RackStore.*|RoofLogRack|SupplyShed|UndergroundBin"),
                T("ingredients", @".*Warehouse|Crate.*|PalletLoad|RoofCrate|UndergroundLarder"),
                T("liquids", @".*Tank|TankStore.*|.*Cistern|UndergroundValve"),
                X("underground", @"Underground.*"),
                X("aboveground", @"Roof.*|SupplyTank|SupplyShed"),
            },
            ["Housing"] = new[]
            {
                T("homes", @".*Lodge|.*Barrack|.*Rowhouse"),
                T("pods", @".*BreedingPod"),
            },
            ["Food"] = new[]
            {
                T("growing", @"GathererFlag|.*[Ff]arm[Hh]ouse|Beehive|HydroponicGarden"),
                T("cooking", @"Grill|Gristmill|Bakery|Fermenter|OilPress|FoodFactory|CoffeeBrewery|HH_.*"),
            },
            ["Water"] = new[]
            {
                T("clean", @"WaterPump|DeepWaterPump|LargeWaterPump"),
                T("moving", @"Discharge|.*MechanicalPump|AquiferDrill"),
                T("badwater", @".*Badwater.*|Centrifuge"),
            },
            ["Wood"] = new[]
            {
                T("trees", @"LumberjackFlag|Forester|TappersShack"),
                T("workshops", @".*LumberMill|GearWorkshop|PaperMill|PrintingPress|WoodWorkshop"),
            },
            ["Metal"] = new[]
            {
                T("mining", @"ScavengerFlag|.*Mine"),
                T("smelting", @"Smelter|Metalsmith"),
            },
            ["Power"] = new[]
            {
                T("generators", @".*Wheel|.*Turbine|.*Engine"),
                T("network", @".*Shaft|Clutch|GravityBattery"),
            },
            ["Science"] = new[]
            {
                T("research", @"Inventor|Observatory|Numbercruncher"),
                T("bots", @"Bot.*|Refinery|ChargingStation|ControlTower|GreaseFactory"),
            },
            ["Automation"] = new[]
            {
                T("sensors", @".*Sensor|Chronometer|WeatherStation|PowerMeter|.*Counter"),
                T("logic", @"Lever|Relay|Timer|Memory"),
                T("signals", @"Indicator|Speaker|FireworkLauncher|Detonator"),
                T("web", @"Http.*"),
            },
            ["Wellbeing"] = new[]
            {
                T("social", @"Campfire|RooftopTerrace|ContemplationSpot|Agora|DancePit|DanceHall|DomedGarden|StoryCircle|BonfireHall|BerryStall|RooftopGarden|Lookout|AromaLounge\.Folktails|TonicBar\.Folktails|MusicPavilion|HH_.*"),
                T("fun", @"Scratcher|Massager|Lido|SwimmingPool|Sauna|ExercisePlaza|Carousel|WindTunnel|Detailer|Motivatorium|MudPit|MudBath|SwingSet|ScratchingPost|SaunaCabin|Bathhouse|HotSpring|(DL)?FerrisWheel|Gym|MudSpa|MudRing|AromaLounge\.IronTeeth|TonicBar\.IronTeeth"),
                T("care", @"TeethGrindstone|.*Shower|MedicalBed|Herbalist|DecontaminationPod|Hospital|OpenWard"),
            },
            ["Decoration"] = new[]
            {
                T("plants", @"Shrub.*|PlanterBox|Topiary|(DL)?FlowerArch|ClimbingVine|MushroomRing|WindowPlanter|CloudPine|HedgeRow|BoxwoodBalls|SpiralTopiary|FlowerShrub|AncientOak|Baobab|Great.*|WeepingWillow|GiantRedwood"),
                T("lights", @".*Lantern.*|Brazier|.*Lamp|StringLights"),
                T("roofs", @"Roof.*|Pergola|(DL)?Chimney"),
                T("walls", @"(DL)?Wall.*|.*Fence|Hedge"),
                T("seats", @".*Bench.*|Hammock|(DL)?PicnicTable|PorchSwing"),
                T("signs", @"Scarecrow|Weathervane|Beaver.*|Bell|BulletinPole|DecorativeClock|StreamGauge|.*Banner|BannerPole|WindChime|CarvedTotem|StreetPillar"),
            },
        };

        // The types of a group in table order (Extra ones included); empty for an unknown group.
        internal static IReadOnlyList<BuildingType> For(string group) =>
            group != null && Groups.TryGetValue(group, out var types) ? types : Array.Empty<BuildingType>();

        // Type ids of one building: the first matching main type (or a fallback), then every matching Extra type.
        // The name is tried whole and without its last dot part (AromaLounge.Folktails and AromaLounge).
        internal static List<string> TypesOf(string group, string blueprintName, string goodType, IReadOnlyCollection<string> needGroups, IReadOnlyCollection<string> needs)
        {
            string full = blueprintName ?? string.Empty;
            int dot = full.LastIndexOf('.');
            string bare = dot >= 0 ? full.Substring(0, dot) : full;
            string main = null;
            var result = new List<string>();
            foreach (var type in For(group))
            {
                if (!type.Names.IsMatch(full) && !type.Names.IsMatch(bare)) continue;
                if (!type.Extra) main = main ?? type.Id;
                else result.Add(type.Id);
            }
            main = main ?? Fallback(group, goodType, needGroups, needs);
            if (main != null) result.Insert(0, main);
            return result;
        }

        // Used only when no main type matched: the building's own good or needs decide.
        private static string Fallback(string group, string goodType, IReadOnlyCollection<string> needGroups, IReadOnlyCollection<string> needs)
        {
            switch (group)
            {
                case "Storage":
                    return goodType == "Pileable" ? "materials" : goodType == "Box" ? "ingredients" : goodType == "Liquid" ? "liquids" : null;
                case "Wellbeing":
                    return Has(needGroups, "SocialLife") ? "social" : Has(needGroups, "Fun") ? "fun" : Has(needGroups, "BasicNeeds") ? "care" : null;
                case "Decoration":
                    return Has(needs, "Shrub") ? "plants" : (Has(needs, "Lantern") || Has(needs, "Brazier")) ? "lights" : Has(needs, "Roof") ? "roofs" : null;
                default:
                    return null;
            }
        }

        private static bool Has(IReadOnlyCollection<string> values, string value) => values != null && values.Contains(value);
    }
}
