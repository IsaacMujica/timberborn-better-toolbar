using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Timberborn.ToolButtonSystem;
using UnityEngine.UIElements;

namespace TimberbornBetterToolbar
{
    // Optional bridge to Moddable Tool Groups (id ModdableToolGroups; CustomTools builds on it), read by
    // reflection so this mod has no reference to it. That mod nests groups inside other groups' rows,
    // can put groups in any bar section, and registers an id for every button. Without it: null.
    internal sealed class ModdableToolGroups
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private readonly object _lookup;
        private readonly MethodInfo _tryGet;
        private readonly object _buttons;

        private ModdableToolGroups(object lookup, MethodInfo tryGet, object buttons)
        {
            _lookup = lookup;
            _tryGet = tryGet;
            _buttons = buttons;
        }

        internal static ModdableToolGroups TryCreate()
        {
            try
            {
                Type lookupType = null, buttonsType = null;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != "ConfigurableToolGroups") continue;
                    lookupType = assembly.GetType("ConfigurableToolGroups.Services.BottomBarButtonLookupService");
                    buttonsType = assembly.GetType("ConfigurableToolGroups.Services.ModdableToolGroupButtonService");
                }
                if (lookupType == null && buttonsType == null) return null;
                var lookup = lookupType?.GetProperty("Instance", All)?.GetValue(null);
                MethodInfo tryGet = null;
                if (lookupType != null)
                    foreach (var method in lookupType.GetMethods(All))
                    {
                        var parameters = method.GetParameters();
                        if (method.Name == "TryGet" && !method.IsGenericMethod && parameters.Length == 2 && parameters[0].ParameterType == typeof(VisualElement))
                            tryGet = method;
                    }
                var buttons = buttonsType?.GetProperty("Instance", All)?.GetValue(null);
                Log.Info($"Moddable Tool Groups found: ids {(lookup != null && tryGet != null ? "on" : "off")}, nested rows {(buttons != null ? "on" : "off")}.");
                return new ModdableToolGroups(lookup, tryGet, buttons);
            }
            catch (Exception e)
            {
                Log.Warning("Moddable Tool Groups bridge unavailable: " + e.Message);
                return null;
            }
        }

        // The id Moddable Tool Groups registered for a button element, or null.
        internal string IdOf(VisualElement root)
        {
            if (_lookup == null || _tryGet == null || root == null) return null;
            try
            {
                var args = new object[] { root, null };
                if (!(bool)_tryGet.Invoke(_lookup, args) || args[1] == null) return null;
                return args[1].GetType().GetProperty("Id", All)?.GetValue(args[1]) as string;
            }
            catch
            {
                return null;
            }
        }

        // Maps the row element of each of its group buttons to our item for that group.
        internal void AddGroupRows(Dictionary<VisualElement, Item> rows, Func<ToolGroupButton, Item> itemOf)
        {
            if (_buttons == null) return;
            try
            {
                if (!(_buttons.GetType().GetProperty("AllButtons", All)?.GetValue(_buttons) is IEnumerable all)) return;
                // AllButtons lists the stock ToolGroupButtons; the service indexer gives each wrapper.
                var indexer = _buttons.GetType().GetProperty("Item", All, null, null, new[] { typeof(ToolGroupButton) }, null);
                foreach (var entry in all)
                {
                    if (!(entry is ToolGroupButton group)) continue;
                    var button = indexer?.GetValue(_buttons, new object[] { group });
                    var row = button?.GetType().GetProperty("ToolButtonsElement", All)?.GetValue(button) as VisualElement;
                    var item = itemOf(group);
                    if (row != null && item != null) rows[row] = item;
                }
            }
            catch (Exception e)
            {
                Log.Warning("Moddable Tool Groups rows not read: " + e.Message);
            }
        }
    }
}
