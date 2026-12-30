using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.Prefabs;
using Game.Rendering;
using Game.SceneFlow;

namespace TaxiPlanner
{
    public class Mod : IMod
    {
        public static ILog log = LogManager.GetLogger($"{nameof(TaxiPlanner)}.{nameof(Mod)}").SetShowsErrorsInUI(false);
        public static TaxiPlannerSettings Settings;
        public static Game.Input.ProxyAction ToggleViewAction { get; private set; }

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info(nameof(OnLoad));
            log.Info($"Game version {Game.Version.current.shortVersion}.");

            Settings = new TaxiPlannerSettings(this);
            Settings.RegisterKeyBindings();
            Settings.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(Settings));
            AssetDatabase.global.LoadSettings(nameof(TaxiPlanner), Settings, new TaxiPlannerSettings(this));

            ToggleViewAction = Settings.GetAction(TaxiPlannerSettings.kToggleViewAction);
            ToggleViewAction.shouldBeEnabled = true;

            // The Taxi Planner map view, its colors and the hover text. Reads the game's taxi data;
            // writes nothing to the simulation and nothing to the save.
            TaxiInfoview.Register(updateSystem.World.GetOrCreateSystemManaged<PrefabSystem>());
            updateSystem.UpdateAfter<TaxiColorSystem, ObjectColorSystem>(SystemUpdatePhase.Rendering);
            updateSystem.UpdateAt<TaxiTooltipSystem>(SystemUpdatePhase.UITooltip);
            // The view's hotkey, and box selection with its pane.
            updateSystem.UpdateAt<TaxiAreaSystem>(SystemUpdatePhase.UIUpdate);
            // The memory of phone calls for a taxi (runs while the game runs, so the map is ready when opened).
            updateSystem.UpdateAt<TaxiCallsSystem>(SystemUpdatePhase.GameSimulation);
            // Halos around taxi stands, phone-call dots and suggested stand spots, drawn on the ground.
            updateSystem.UpdateBefore<TaxiHaloSystem, OverlayRenderSystem>(SystemUpdatePhase.Rendering);
        }

        public void OnDispose()
        {
            log.Info(nameof(OnDispose));
            Settings?.UnregisterInOptionsUI();
            Settings = null;
        }
    }
}
