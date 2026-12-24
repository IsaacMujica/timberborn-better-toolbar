using System.Reflection;
using HarmonyLib;
using Timberborn.BlueprintSystem;
using Timberborn.InputSystem;
using Timberborn.BottomBarSystem;
using UnityEngine.UIElements;
using Timberborn.ToolButtonSystem;

namespace TimberbornBetterToolbar
{
    // Hidden buttons stay out of the bar and out of keyboard next/previous navigation.
    // Each postfix only narrows the stock answer; with the mod not ready they change nothing.
    [HarmonyPatch(typeof(ToolButton), "UpdateToolVisibility")]
    internal static class ToolButtonVisibilityPatch
    {
        private static void Postfix(ToolButton __instance) => ToolbarService.Instance?.AfterToolVisibility(__instance);
    }

    [HarmonyPatch(typeof(ToolButton), "IsVisible", MethodType.Getter)]
    internal static class ToolButtonIsVisiblePatch
    {
        private static void Postfix(ToolButton __instance, ref bool __result)
        {
            if (__result && ToolbarService.Instance != null && ToolbarService.Instance.Hides(__instance)) __result = false;
        }
    }

    [HarmonyPatch(typeof(ToolGroupButton), "IsVisible", MethodType.Getter)]
    internal static class ToolGroupButtonIsVisiblePatch
    {
        private static void Postfix(ToolGroupButton __instance, ref bool __result)
        {
            if (__result && ToolbarService.Instance != null && ToolbarService.Instance.Hides(__instance)) __result = false;
        }
    }

    // A right-click on the filter strip hides a filter; the same click must not also close the open group.
    [HarmonyPatch(typeof(InputService), "Cancel", MethodType.Getter)]
    internal static class CancelOnFiltersPatch
    {
        private static void Postfix(InputService __instance, ref bool __result)
        {
            if (__result && ToolbarService.Instance?.PointerOnFilters == true && !__instance.UICancel) __result = false;
        }
    }

    // The game records which files (base game or mods) each blueprint came from; the service is captured as it
    // fills, so buildings can be told apart by mod.
    [HarmonyPatch(typeof(BlueprintSourceService), nameof(BlueprintSourceService.Add))]
    internal static class BlueprintSourcePatch
    {
        internal static BlueprintSourceService Service { get; private set; }

        private static void Postfix(BlueprintSourceService __instance) => Service = __instance;
    }

    // The selected tool's description sits just above the stock bar and is drawn before it, so taller wrapped rows
    // would cover it; after each show it is moved up clear of the rows.
    [HarmonyPatch]
    internal static class DescriptionPanelPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Timberborn.ToolSystemUI.IToolDescriptor).Assembly.GetType("Timberborn.ToolSystemUI.DescriptionPanelController", true), "Show");

        private static void Postfix(object __instance) => ToolbarService.Instance?.KeepAboveRows(Reflect.Get<VisualElement>(__instance, "_root"));
    }

    // BottomBarPanel is internal: its root element is captured when it loads (once per save load).
    [HarmonyPatch]
    internal static class BottomBarRootPatch
    {
        internal static VisualElement Root { get; private set; }

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(BottomBarModule).Assembly.GetType("Timberborn.BottomBarSystem.BottomBarPanel", true), "Load");

        private static void Postfix(object __instance) => Root = Reflect.Get<VisualElement>(__instance, "_root");
    }
}
