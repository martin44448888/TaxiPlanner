using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.Settings;

namespace TaxiPlanner
{
    [FileLocation("ModsSettings/" + nameof(TaxiPlanner) + "/" + nameof(TaxiPlanner))]
    [SettingsUITabOrder(kSection, kGuideSection)]
    [SettingsUIGroupOrder(kViewGroup, kGuideRead, kGuidePlan, kGuideTech)]
    [SettingsUIShowGroupName(kViewGroup, kGuideRead, kGuidePlan, kGuideTech)]
    [SettingsUIKeyboardAction(kToggleViewAction, ActionType.Button, usages: new[] { Usages.kDefaultUsage, Usages.kToolUsage })]
    // Unique class name: the game finds a settings class by its type name.
    public class TaxiPlannerSettings : ModSetting
    {
        public const string kSection = "Main";
        public const string kViewGroup = "View";
        public const string kToggleViewAction = "ToggleTaxiPlanner";

        /// <summary>The key held with the left mouse button to drag a box.</summary>
        public enum BoxKey { Ctrl, Shift, Alt }

        public const string kGuideSection = "Guide";
        public const string kGuideRead = "GuideRead";
        public const string kGuidePlan = "GuidePlan";
        public const string kGuideTech = "GuideTech";

        public TaxiPlannerSettings(IMod mod) : base(mod) { }

        /// <summary>Hover a depot or stand in the Taxi Planner view to see its numbers.</summary>
        [SettingsUISection(kSection, kViewGroup)]
        public bool HoverTooltip { get; set; } = true;

        /// <summary>Opens and closes the Taxi Planner view (no key by default).</summary>
        [SettingsUISection(kSection, kViewGroup)]
        [SettingsUIKeyboardBinding(BindingKeyboard.None, kToggleViewAction)]
        public ProxyBinding ToggleViewKey { get; set; }

        /// <summary>Hold this key and drag with the left mouse button to count the taxis in a box.</summary>
        [SettingsUISection(kSection, kViewGroup)]
        public BoxKey BoxSelectKey { get; set; } = BoxKey.Ctrl;

        [SettingsUISection(kSection, kViewGroup)]
        [SettingsUIButton]
        [SettingsUIConfirmation]
        public bool ResetKeys
        {
            set
            {
                ResetKeyBindings();
                ApplyAndSave();
            }
        }

        [SettingsUISection(kGuideSection, kGuideRead)]
        [SettingsUIMultilineText]
        public string GuideRead1 => string.Empty;

        [SettingsUISection(kGuideSection, kGuideRead)]
        [SettingsUIMultilineText]
        public string GuideRead2 => string.Empty;

        [SettingsUISection(kGuideSection, kGuideRead)]
        [SettingsUIMultilineText]
        public string GuideRead3 => string.Empty;

        [SettingsUISection(kGuideSection, kGuideRead)]
        [SettingsUIMultilineText]
        public string GuideRead4 => string.Empty;

        [SettingsUISection(kGuideSection, kGuideRead)]
        [SettingsUIMultilineText]
        public string GuideRead5 => string.Empty;

        [SettingsUISection(kGuideSection, kGuidePlan)]
        [SettingsUIMultilineText]
        public string GuidePlan1 => string.Empty;

        [SettingsUISection(kGuideSection, kGuidePlan)]
        [SettingsUIMultilineText]
        public string GuidePlan2 => string.Empty;

        [SettingsUISection(kGuideSection, kGuidePlan)]
        [SettingsUIMultilineText]
        public string GuidePlan3 => string.Empty;

        [SettingsUISection(kGuideSection, kGuideTech)]
        [SettingsUIMultilineText]
        public string GuideTech1 => string.Empty;

        public override void SetDefaults()
        {
            HoverTooltip = true;
            BoxSelectKey = BoxKey.Ctrl;
        }
    }

    public class LocaleEN : IDictionarySource
    {
        private readonly TaxiPlannerSettings m_Setting;

        public LocaleEN(TaxiPlannerSettings setting)
        {
            m_Setting = setting;
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Taxi Planner" },
                { m_Setting.GetOptionTabLocaleID(TaxiPlannerSettings.kSection), "Main" },
                { m_Setting.GetOptionTabLocaleID(TaxiPlannerSettings.kGuideSection), "Guide" },
                { m_Setting.GetOptionGroupLocaleID(TaxiPlannerSettings.kViewGroup), "Map view" },
                { m_Setting.GetOptionGroupLocaleID(TaxiPlannerSettings.kGuideRead), "Reading the view" },
                { m_Setting.GetOptionGroupLocaleID(TaxiPlannerSettings.kGuidePlan), "What to do about it" },
                { m_Setting.GetOptionGroupLocaleID(TaxiPlannerSettings.kGuideTech), "Under the hood (for the curious, and other modders)" },

                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.HoverTooltip)), "Hover text in the Taxi Planner view" },
                { m_Setting.GetOptionDescLocaleID(nameof(TaxiPlannerSettings.HoverTooltip)),
                    "Hover a taxi depot to see how many of its taxis are out and what they're doing (carrying passengers, driving to callers, at stands, returning). " +
                    "Hover a taxi stand to see how many people wait there, their average wait, and the taxis at the stand or on the way." },

                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.ToggleViewKey)), "Open or close the Taxi Planner view" },
                { m_Setting.GetOptionDescLocaleID(nameof(TaxiPlannerSettings.ToggleViewKey)), "A key that opens the Taxi Planner view, and closes it again. None by default." },
                { m_Setting.GetBindingKeyLocaleID(TaxiPlannerSettings.kToggleViewAction), "Open or close the Taxi Planner view" },
                // The mod's name where the game lists its keys (e.g. in a key conflict); without it the raw key shows.
                { m_Setting.GetBindingMapLocaleID(), "Taxi Planner" },
                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.BoxSelectKey)), "Count taxis in an area: key to hold while dragging" },
                { m_Setting.GetOptionDescLocaleID(nameof(TaxiPlannerSettings.BoxSelectKey)),
                    "In the Taxi Planner view, hold this key and drag with the left mouse button over part of the city: a pane shows the phone calls answered and given up, the waits, the stands and the depots inside the box. Ctrl by default." },
                { m_Setting.GetEnumValueLocaleID(TaxiPlannerSettings.BoxKey.Ctrl), "Ctrl" },
                { m_Setting.GetEnumValueLocaleID(TaxiPlannerSettings.BoxKey.Shift), "Shift" },
                { m_Setting.GetEnumValueLocaleID(TaxiPlannerSettings.BoxKey.Alt), "Alt" },
                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.ResetKeys)), "Reset key" },
                { m_Setting.GetOptionDescLocaleID(nameof(TaxiPlannerSettings.ResetKeys)), "Puts the open/close key back to its default (none)." },
                { m_Setting.GetOptionWarningLocaleID(nameof(TaxiPlannerSettings.ResetKeys)), "Put the open/close key back to its default (none)?" },

                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuideRead1)),
                    "Open the Taxi Planner view from the info view menu (the taxi with the gauge, below the author's other views). Until the city has a taxi depot, it shows a note asking you to build one. " +
                    "Taxi depots are colored by how much of their fleet is out, from pale (most taxis parked at the depot) to deep (the whole fleet out): blue for depots with a call centre, mint to turquoise for stand-only depots. " +
                    "Taxi stands get a halo on the ground, colored by how long people wait there on average, from yellow (short) to red (an hour or more). The more people waiting, the bigger the halo." },
                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuideRead2)),
                    "Depots with a call centre (the Dispatch Center upgrade) and stand-only depots are on separate rows of the legend. Untick one row to see the other kind on its own. " +
                    "Only depots with a working call centre answer phone calls; a stand-only depot's taxis only serve taxi stands, so a stand-only depot that stays pale has more taxis than its stands need." },
                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuideRead3)),
                    "The numbers move with the time of day, like traffic: look at a few different hours before you change anything." },

                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuideRead4)),
                    "Phone calls: a column for each person waiting at the curb for a taxi they phoned for: orange just after phoning, while the game looks for a taxi; green once one is coming; red if there's still no taxi after 10 in-game minutes. The longer they wait, the taller it grows. " +
                    "When they're gone, a mark stays and fades out over about 6 in-game hours: a green dot if a taxi came for them, a red cross if they gave up. Places where people phone a lot build up into a cluster. " +
                    "Tick \"Suggested stand spots\" in the legend (off by default) to see a dashed white ring with a plus where a cluster has no taxi stand within 300 m: a spot for a stand, with a dashed line to the nearest stand. " +
                    "People only phone where a taxi depot with a working call centre is in reach: the game doesn't offer the phone option elsewhere, so an empty area isn't always an area without demand. A new call-centre depot can make calls appear where there were none. " +
                    "The memory isn't saved: it starts empty when a city loads and fills up as you play. " +
                    "To see the numbers for part of the city, hold Ctrl and drag a box with the left mouse button (Shift or Alt instead can be picked above): a pane shows the calls answered and given up, the waits, the stands and the depots inside it, with a verdict in traffic-light colors." },

                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuideRead5)),
                    "The view's panel shows the whole city's numbers above the legend: phone calls answered and given up, waits, stands and depots. Below the legend, every taxi stand and every depot is listed, worst first; click one to go there. " +
                    "A depot's \"free\" count is its taxis that could take a new job now (parked, driving home empty, or at a stand with nobody waiting): a red dot means none are free. " +
                    "Hover a depot, on the map or in the list, to see dashed lines to the stands its taxis are working; hover a stand to see which depots its taxis come from. A taxi picks up stand work wherever it happens to be, so a depot's lines can reach across the map. " +
                    "Taxis on the road are painted yellow, and taxis from stand-only depots turquoise: untick either legend row to see them in the game's own colors." },

                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuidePlan1)),
                    "Red stands with no taxis on the way: the depots serving them are full, or too far away. A deep blue depot nearby needs more taxis (upgrades), or the area a second depot." },
                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuidePlan2)),
                    "A pale stand-only depot: its taxis sit idle. Add the Dispatch Center so they answer phone calls too, add stands near busy spots, or move the depot." },
                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuidePlan3)),
                    "Stands where taxis wait and nobody gets in: move them to where people are, such as transit stations, shops and offices. " +
                    "A dashed ring: put a stand there. Over the next in-game hours the red dots there should thin out as people walk to the stand instead of phoning." },

                { m_Setting.GetOptionLabelLocaleID(nameof(TaxiPlannerSettings.GuideTech1)),
                    "Read-only: the mod reads the game's own taxi data about once a second while the view is open and changes nothing in the simulation, so it works alongside mods that change taxi rules or fares. " +
                    "Nothing is stored in the save; you can remove the mod at any time. " +
                    "Fleet: the depot's vehicle capacity with upgrades, times its efficiency, as the game works it out. Average wait: the game's own number for each stand (WaitingPassengers), shown in in-game minutes. " +
                    "The game's own stand tooltip shows the same number as seconds (\"120s\" or \"2m\"), but the game counts it in steps of 80 simulation frames, about 0.44 in-game minutes each: so 120 there is about 53 in-game minutes here. Same number, read two ways." },

                { $"Infoviews.INFOVIEW[{TaxiInfoview.InfoviewName}]", "Taxi Planner" },
                { $"Infoviews.INFOVIEW_DESCRIPTION[{TaxiInfoview.InfoviewName}]",
                    "Taxi depots by how much of their fleet is out, taxi stands by how long people wait there, and where people phone for a taxi." },
                { $"Infoviews.INFOMODE[{TaxiInfoview.CallDepotModeName}]", "Depots with a call centre" },
                { $"Infoviews.INFOMODE_TOOLTIP[{TaxiInfoview.CallDepotModeName}]",
                    "Taxi depots with a working Dispatch Center: their taxis answer phone calls and serve stands. Pale: most taxis parked. Deep blue: the whole fleet out." },
                { $"Infoviews.LABEL[{TaxiInfoview.CallDepotModeName}Low]", "Few out" },
                { $"Infoviews.LABEL[{TaxiInfoview.CallDepotModeName}High]", "All out" },
                { $"Infoviews.INFOMODE[{TaxiInfoview.StandDepotModeName}]", "Stand-only depots" },
                { $"Infoviews.INFOMODE_TOOLTIP[{TaxiInfoview.StandDepotModeName}]",
                    "Taxi depots without the Dispatch Center upgrade: their taxis only serve taxi stands. Pale mint: most taxis parked. Strong turquoise: the whole fleet out." },
                { $"Infoviews.LABEL[{TaxiInfoview.StandDepotModeName}Low]", "Few out" },
                { $"Infoviews.LABEL[{TaxiInfoview.StandDepotModeName}High]", "All out" },
                { $"Infoviews.INFOMODE[{TaxiInfoview.StandModeName}]", "Taxi stands" },
                { $"Infoviews.INFOMODE_TOOLTIP[{TaxiInfoview.StandModeName}]",
                    "Taxi stands by the average of recent waits, the game's own number (it fades slowly, so a stand stays red for a while after a crowd has been picked up): yellow for a short wait, red for an hour or more. The halo grows with the number of people waiting." },
                { $"Infoviews.LABEL[{TaxiInfoview.StandModeName}Low]", "Short wait" },
                { $"Infoviews.LABEL[{TaxiInfoview.StandModeName}High]", "Long wait" },
                { $"Infoviews.INFOMODE[{TaxiInfoview.CallsModeName}]", "Phone calls" },
                { $"Infoviews.INFOMODE_TOOLTIP[{TaxiInfoview.CallsModeName}]",
                    "People phoning for a taxi: orange just after phoning, green once a taxi is coming, red if there's still no taxi after 10 in-game minutes. Earlier calls stay as fading green dots (served) or red crosses (gave up). The memory starts empty when a city loads and fills up as the game runs." },
                { $"Infoviews.LABEL[{TaxiInfoview.CallsModeName}Low]", "Taxi coming" },
                { $"Infoviews.LABEL[{TaxiInfoview.CallsModeName}High]", "No taxi" },
                { $"Infoviews.INFOMODE[{TaxiInfoview.TaxisModeName}]", "Taxis on the road" },
                { $"Infoviews.INFOMODE_TOOLTIP[{TaxiInfoview.TaxisModeName}]",
                    "Paints every taxi bright taxi yellow, so you can find them among the other cars. Untick to see them in the game's own colors." },
                { $"Infoviews.INFOMODE[{TaxiInfoview.StandTaxisModeName}]", "Taxis from stand-only depots" },
                { $"Infoviews.INFOMODE_TOOLTIP[{TaxiInfoview.StandTaxisModeName}]",
                    "Paints taxis from stand-only depots turquoise, like their depots, so you can tell them from the yellow call-centre taxis and see where they go. Untick to paint them yellow with the rest (or in the game's own colors if the taxis row is unticked too)." },
                { $"Infoviews.INFOMODE[{TaxiInfoview.MarkersModeName}]", "Taxi stand markers" },
                { $"Infoviews.INFOMODE_TOOLTIP[{TaxiInfoview.MarkersModeName}]",
                    "The game's own orange balloon over every taxi stand, as in its transport view: easy to spot from afar, and easy to point at instead of the tiny stand sign. Hover one for the stand's numbers, click it to select the stand." },
                { $"Infoviews.INFOMODE[{TaxiInfoview.SuggestModeName}]", "Suggested stand spots" },
                { $"Infoviews.INFOMODE_TOOLTIP[{TaxiInfoview.SuggestModeName}]",
                    "Off by default. A dashed white ring marks a spot where many people phone for a taxi and no taxi stand is within 300 m: a stand there could catch them. A dashed line leads to the nearest stand. Needs time: spots appear once enough calls have been seen, usually within an in-game hour after loading the city." },
            };
        }

        public void Unload() { }
    }
}
