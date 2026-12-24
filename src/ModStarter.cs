using System;
using Bindito.Core;
using HarmonyLib;
using Timberborn.ModManagerScene;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TimberbornBetterToolbar.ModSettings")]

namespace TimberbornBetterToolbar
{
    public sealed class BetterToolbarModStarter : IModStarter
    {
        internal const string HarmonyId = "LocalAI.TimberbornBetterToolbar";
        internal static string ModPath { get; private set; }
        internal static bool Patched { get; private set; }

        public void StartMod(IModEnvironment environment)
        {
            ModPath = environment.ModPath;
            Log.Sink = message => UnityEngine.Debug.Log(message);
            try
            {
                new Harmony(HarmonyId).PatchAll(typeof(BetterToolbarModStarter).Assembly);
                Patched = true;
            }
            catch (Exception e)
            {
                // Without the patches hidden buttons could not be hidden: the toolbar stays stock.
                UnityEngine.Debug.LogError("[BetterToolbar] Patches failed; mod inactive. " + e);
            }
        }
    }

    [Context("Game")]
    public sealed class BetterToolbarConfigurator : Configurator
    {
        protected override void Configure()
        {
            if (BetterToolbarModStarter.Patched) Bind<ToolbarService>().AsSingleton();
            OptionalModSettings.Install(Install);
        }
    }

    // Shows the Mod Settings page in the main menu too.
    [Context("MainMenu")]
    public sealed class BetterToolbarMainMenuConfigurator : Configurator
    {
        protected override void Configure() => OptionalModSettings.Install(Install);
    }

    // Mod Settings (eMka) is optional. Its page lives in a separate assembly shipped as .bin, so the
    // game's mod loader never scans it (missing references there would stop the game at startup).
    internal static class OptionalModSettings
    {
        private const string File = "TimberbornBetterToolbar.ModSettings.bin";
        private const string ConfiguratorType = "TimberbornBetterToolbar.ModSettingsIntegration.BetterToolbarModSettingsConfigurator";
        private static System.Reflection.Assembly _assembly;
        private static bool _tried;

        internal static void Install(Action<IConfigurator> install)
        {
            try
            {
                var assembly = Load();
                if (assembly != null) install((IConfigurator)Activator.CreateInstance(assembly.GetType(ConfiguratorType, true)));
            }
            catch (Exception e)
            {
                Log.Warning("Mod Settings page unavailable; default options are used. " + e);
            }
        }

        private static System.Reflection.Assembly Load()
        {
            if (_tried) return _assembly;
            _tried = true;
            bool present = false;
            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                if (loaded.GetName().Name == "ModSettings.Common") { present = true; break; }
            if (!present)
            {
                Log.Info("Mod Settings not loaded: default options.");
                return null;
            }
            AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
            {
                var name = new System.Reflection.AssemblyName(args.Name).Name;
                foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                    if (loaded.GetName().Name == name) return loaded;
                return null;
            };
            var path = System.IO.Path.Combine(BetterToolbarModStarter.ModPath ?? string.Empty, File);
            _assembly = System.Reflection.Assembly.Load(System.IO.File.ReadAllBytes(path));
            return _assembly;
        }
    }
}
