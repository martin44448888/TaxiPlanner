using System.Collections.Generic;
using Colossal.Mathematics;
using Game.Prefabs;
using UnityEngine;

namespace TaxiPlanner
{
    /// <summary>
    /// The "Taxi Planner" info view: taxi depots colored by how much of their fleet is out (blue with a call centre,
    /// teal for stand-only depots, on separate rows so each kind can be looked at on its own), and taxi stands colored
    /// by how long people wait there. Same structure as the author's other info views.
    /// </summary>
    public static class TaxiInfoview
    {
        public const string InfoviewName = "TaxiPlanner";
        public const string CallDepotModeName = "TaxiPlannerCallDepots";
        public const int CallDepotModePriority = 2;
        public const string StandDepotModeName = "TaxiPlannerStandDepots";
        public const int StandDepotModePriority = 3;
        public const string StandModeName = "TaxiPlannerStands";
        public const int StandModePriority = 4;
        public const string CallsModeName = "TaxiPlannerCalls";
        public const int CallsModePriority = 5;
        public const string SuggestModeName = "TaxiPlannerSuggest";
        public const int SuggestModePriority = 6;
        public const string TaxisModeName = "TaxiPlannerTaxis";
        public const int TaxisModePriority = 7;
        public const string StandTaxisModeName = "TaxiPlannerStandTaxis";
        public const int StandTaxisModePriority = 8;
        public const string MarkersModeName = "TaxiPlannerStandMarkers";
        public const int MarkersModePriority = 9;
        /// <summary>The game's own taxi orange (its stand marker balloons), for the markers row's swatch.</summary>
        public static readonly Color MarkerOrange = new Color(1.00f, 0.65f, 0.00f);
        /// <summary>Taxis on the road, when that row is ticked: taxi yellow, to find them among the other cars.</summary>
        public static readonly Color TaxiYellow = new Color(1.00f, 0.82f, 0.05f);

        /// <summary>The wait (in-game minutes) shown as the far end of the stand colors.</summary>
        public const float LongWaitMinutes = 60f;

        // Not real BuildingStatusType values: the game's ObjectColorSystem ignores unknown types and leaves
        // these to TaxiColorSystem. Unemployment uses 1001+, Employers 1101+, Education Planner 1201+,
        // Homeless Shelters 1301+, Honest Demand Bars 1401+, so this mod takes 1501+.
        private const int kFirstType = 1501;

        // Depots with a call centre: pale blue (few taxis out) to deep blue (whole fleet out).
        // One hue per row on purpose: a row runs from less to more, and mixing hues would pass through grey.
        public static readonly Color FewOut = new Color(0.55f, 0.72f, 1.00f);
        public static readonly Color HalfOut = new Color(0.28f, 0.50f, 0.95f);
        public static readonly Color AllOut = new Color(0.08f, 0.22f, 0.78f);

        // Stand-only depots: pale mint to strong turquoise, so the two kinds of depot can be told apart at a glance.
        // The pale ends are kept saturated (periwinkle vs mint-green), or both look almost white and alike.
        // The busy end stays bright: a deep teal was lost against roads and shadows on a small depot.
        public static readonly Color StandFewOut = new Color(0.62f, 0.97f, 0.84f);
        public static readonly Color StandHalfOut = new Color(0.20f, 0.86f, 0.76f);
        public static readonly Color StandAllOut = new Color(0.00f, 0.70f, 0.68f);

        // Stands: yellow (short wait) to red (long wait), the "hot" scale of the author's other views.
        public static readonly Color ShortWait = new Color(0.98f, 0.84f, 0.15f);
        public static readonly Color MidWait = new Color(0.95f, 0.50f, 0.12f);
        public static readonly Color LongWait = new Color(0.90f, 0.15f, 0.12f);

        // Phone calls: green once a taxi is coming, orange just after phoning (the dispatcher is still looking),
        // red when still no taxi after 10 in-game minutes (traffic-light colors).
        public static readonly Color CallServed = new Color(0.24f, 0.79f, 0.29f);
        public static readonly Color CallMid = new Color(0.95f, 0.60f, 0.15f);
        public static readonly Color CallNoTaxi = new Color(0.90f, 0.10f, 0.10f);

        // The color scheme for this view, and for layers added later (drop-offs, trip lines, tourists):
        // - Color says how well it's going, traffic-light style, and only that: green = taxi coming or a quick
        //   pickup, orange = a slow wait, red = no taxi or a long wait.
        // - Things keep fixed colors used for nothing else: blue = depots with a call centre (and the selection
        //   box), teal = stand-only depots, yellow-to-red halos = stands by wait, white = the planner's hints
        //   (suggestion rings, trip lines).
        // - Shape says what kind of thing it is: column = waiting now, filled dot = a pickup in the memory,
        //   cross = gave up, hollow ring = a drop-off (planned), line = a trip (planned), halo = a stand,
        //   tinted building = a depot, taxi yellow car = a taxi on the road. No dark grey or black.

        // Menu icon: a yellow taxi with a roof sign, and the gauge (blue, yellow, red) of the author's views.
        private const string kIconSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\"> <defs><linearGradient id=\"c\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#ffd84a\"/><stop offset=\"1\" stop-color=\"#e8a915\"/></linearGradient><linearGradient id=\"g\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#3a4d60\"/><stop offset=\"1\" stop-color=\"#1f2c38\"/></linearGradient></defs> <rect x=\"8\" y=\"3.5\" width=\"7\" height=\"3\" rx=\"0.6\" fill=\"#ffffff\" stroke=\"#2a2a2a\" stroke-width=\"0.6\"/> <path fill=\"url(#c)\" stroke=\"#6b4b00\" stroke-width=\"0.6\" d=\"M2 16.5L2.6 13.2C2.8 12.3 3.5 11.8 4.4 11.6L6.6 7.8C7 7.1 7.7 6.7 8.5 6.7H15.2C16 6.7 16.7 7.1 17.1 7.8L19.3 11.6C20.4 11.8 21.4 12.6 21.6 13.7L22 16.5V19.2C22 19.8 21.6 20.2 21 20.2H3C2.4 20.2 2 19.8 2 19.2Z\"/> <path fill=\"#bfe6ff\" d=\"M7.8 11.5L9.2 8.4C9.3 8.2 9.5 8.1 9.7 8.1H11.4V11.5Z M12.6 11.5V8.1H14.1C14.3 8.1 14.5 8.2 14.6 8.4L16.4 11.5Z\"/> <rect x=\"2.5\" y=\"14.2\" width=\"19\" height=\"1.8\" fill=\"#2a2a2a\" opacity=\"0.75\"/> <rect x=\"4\" y=\"14.2\" width=\"1.8\" height=\"1.8\" fill=\"#ffffff\"/><rect x=\"7.6\" y=\"14.2\" width=\"1.8\" height=\"1.8\" fill=\"#ffffff\"/><rect x=\"11.2\" y=\"14.2\" width=\"1.8\" height=\"1.8\" fill=\"#ffffff\"/><rect x=\"14.8\" y=\"14.2\" width=\"1.8\" height=\"1.8\" fill=\"#ffffff\"/><rect x=\"18.4\" y=\"14.2\" width=\"1.8\" height=\"1.8\" fill=\"#ffffff\"/> <circle cx=\"6.5\" cy=\"20.4\" r=\"2.4\" fill=\"#222\" stroke=\"#ddd\" stroke-width=\"0.6\"/><circle cx=\"17.5\" cy=\"20.4\" r=\"2.4\" fill=\"#222\" stroke=\"#ddd\" stroke-width=\"0.6\"/> <circle cx=\"22.5\" cy=\"22.5\" r=\"9\" fill=\"url(#g)\" stroke=\"#e9eef2\" stroke-width=\"0.8\"/> <path d=\"M16.6 24.2A6.2 6.2 0 0 1 18.4 18\" stroke=\"#4f8ff0\" stroke-width=\"2.3\" fill=\"none\"/> <path d=\"M18.4 18A6.2 6.2 0 0 1 26.6 18\" stroke=\"#f5c935\" stroke-width=\"2.3\" fill=\"none\"/> <path d=\"M26.6 18A6.2 6.2 0 0 1 28.4 24.2\" stroke=\"#e0402e\" stroke-width=\"2.3\" fill=\"none\"/> <path d=\"M22.5 24L26.4 19.8\" stroke=\"#ffffff\" stroke-width=\"1.5\" stroke-linecap=\"round\"/> <circle cx=\"22.5\" cy=\"24\" r=\"1.4\" fill=\"#ffffff\"/> </svg>";
        public static readonly string DefaultIcon =
            "data:image/svg+xml;base64," + System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(kIconSvg));

        public static InfoviewPrefab Infoview { get; private set; }
        public static BuildingStatusInfomodePrefab CallDepotMode { get; private set; }
        public static BuildingStatusInfomodePrefab StandDepotMode { get; private set; }
        public static BuildingStatusInfomodePrefab StandMode { get; private set; }
        public static BuildingStatusInfomodePrefab CallsMode { get; private set; }
        public static BuildingStatusInfomodePrefab SuggestMode { get; private set; }
        public static BuildingStatusInfomodePrefab TaxisMode { get; private set; }
        public static BuildingStatusInfomodePrefab StandTaxisMode { get; private set; }
        /// <summary>
        /// The game's own kind of row for transport stops, set to taxis: while it's ticked, the game itself puts its
        /// breathing orange balloon over every taxi stand (MarkerCreateSystem), hoverable and clickable, as in its
        /// transport view. The tiny stand signs are hard to find and point at without it.
        /// </summary>
        public static TransportStopInfomodePrefab MarkersMode { get; private set; }

        private static BuildingStatusInfomodePrefab MakeMode(string name, int type, Color low, Color mid, Color high)
        {
            BuildingStatusInfomodePrefab mode = ScriptableObject.CreateInstance<BuildingStatusInfomodePrefab>();
            mode.name = name;
            mode.m_Type = (BuildingStatusType)type;
            mode.m_Range = new Bounds1(0f, 1f);
            mode.m_Steps = 11;
            mode.m_LegendType = GradientLegendType.Gradient;
            mode.m_LowLabelId = name + "Low";
            mode.m_MediumLabelId = null;
            mode.m_HighLabelId = name + "High";
            mode.m_Low = low;
            mode.m_Medium = mid;
            mode.m_High = high;
            return mode;
        }

        public static void Register(PrefabSystem prefabSystem)
        {
            if (Infoview != null)
                return;

            CallDepotMode = MakeMode(CallDepotModeName, kFirstType, FewOut, HalfOut, AllOut);
            StandDepotMode = MakeMode(StandDepotModeName, kFirstType + 1, StandFewOut, StandHalfOut, StandAllOut);
            StandMode = MakeMode(StandModeName, kFirstType + 2, ShortWait, MidWait, LongWait);
            CallsMode = MakeMode(CallsModeName, kFirstType + 3, CallServed, CallMid, CallNoTaxi);
            // Suggested stand spots: an on/off row (one white swatch, like a vacant row), off until ticked.
            SuggestMode = MakeMode(SuggestModeName, kFirstType + 4, Color.white, Color.white, Color.white);
            SuggestMode.m_LegendType = GradientLegendType.Fields;
            SuggestMode.m_LowLabelId = null;
            SuggestMode.m_HighLabelId = null;
            // Taxis on the road: an on/off row, on until unticked.
            TaxisMode = MakeMode(TaxisModeName, kFirstType + 5, TaxiYellow, TaxiYellow, TaxiYellow);
            TaxisMode.m_LegendType = GradientLegendType.Fields;
            TaxisMode.m_LowLabelId = null;
            TaxisMode.m_HighLabelId = null;
            // Taxis from stand-only depots: their depot's turquoise instead of yellow, on until unticked.
            StandTaxisMode = MakeMode(StandTaxisModeName, kFirstType + 6, StandHalfOut, StandHalfOut, StandHalfOut);
            StandTaxisMode.m_LegendType = GradientLegendType.Fields;
            StandTaxisMode.m_LowLabelId = null;
            StandTaxisMode.m_HighLabelId = null;

            MarkersMode = ScriptableObject.CreateInstance<TransportStopInfomodePrefab>();
            MarkersMode.name = MarkersModeName;
            MarkersMode.m_Type = TransportType.Taxi;
            MarkersMode.m_Color = MarkerOrange;

            InfoviewPrefab view = ScriptableObject.CreateInstance<InfoviewPrefab>();
            view.name = InfoviewName;
            view.m_IconPath = DefaultIcon;
            view.m_Priority = 1006;
            view.m_Group = 0;
            view.m_Infomodes = new[]
            {
                new InfomodeInfo { m_Mode = CallDepotMode, m_Priority = CallDepotModePriority },
                new InfomodeInfo { m_Mode = StandDepotMode, m_Priority = StandDepotModePriority },
                new InfomodeInfo { m_Mode = StandMode, m_Priority = StandModePriority },
                new InfomodeInfo { m_Mode = CallsMode, m_Priority = CallsModePriority },
                new InfomodeInfo { m_Mode = SuggestMode, m_Priority = SuggestModePriority },
                new InfomodeInfo { m_Mode = TaxisMode, m_Priority = TaxisModePriority },
                new InfomodeInfo { m_Mode = StandTaxisMode, m_Priority = StandTaxisModePriority },
                new InfomodeInfo { m_Mode = MarkersMode, m_Priority = MarkersModePriority },
            };

            foreach (InfomodePrefab mode in new InfomodePrefab[] { CallDepotMode, StandDepotMode, StandMode, CallsMode, SuggestMode, TaxisMode, StandTaxisMode, MarkersMode })
            {
                if (!prefabSystem.AddPrefab(mode))
                    Mod.log.Error($"Could not add infomode prefab {mode.name}");
            }
            if (!prefabSystem.AddPrefab(view))
                Mod.log.Error("Could not add the Taxi Planner info view prefab");

            Infoview = view;
            Mod.log.Info("Registered the Taxi Planner info view");
        }

        // The author's own rows at the bottom of the info view menu, below the game's rows (and other mods').
        // The first row is full (five icons: Unemployment, Employers, Education, Homeless, Commercial Busyness),
        // so Taxi Planner starts a second row under it. The other mods' lists don't know this view and would
        // treat it as someone else's row, so this mod lines all of them up again a moment after a city has
        // loaded, after the others have placed themselves.
        public static readonly string[] FirstRowViews = { "Unemployment", "Employers", "EducationPlanner", "HomelessShelters", "HonestDemandShops" };
        public static readonly string[] SecondRowViews = { InfoviewName, "VehicleFuel" };
        private const int kPlaceInRow = 1; // first in the second row

        private static bool IsOurs(string name) =>
            System.Array.IndexOf(FirstRowViews, name) >= 0 || System.Array.IndexOf(SecondRowViews, name) >= 0;

        /// <summary>Puts our views in two rows below everyone else's. Returns true if anything moved.</summary>
        public static bool PlaceInMenu(IEnumerable<InfoviewPrefab> allInfoviews)
        {
            if (Infoview == null)
                return false;
            List<InfoviewPrefab> views = new List<InfoviewPrefab>(allInfoviews);
            int lastGroup = int.MinValue;
            foreach (InfoviewPrefab view in views)
            {
                if (view == null || IsOurs(view.name))
                    continue;
                lastGroup = System.Math.Max(lastGroup, view.m_Group);
            }
            if (lastGroup == int.MinValue)
            {
                Mod.log.Warn("Found no other info views; leaving the icon where it is");
                return false;
            }
            int firstRow = lastGroup + 1;
            int secondRow = lastGroup + 2;

            bool moved = false;
            if (Infoview.m_Group != secondRow || Infoview.m_Priority != kPlaceInRow)
            {
                Infoview.m_Group = secondRow;
                Infoview.m_Priority = kPlaceInRow;
                moved = true;
            }
            foreach (InfoviewPrefab view in views)
            {
                if (view == null || view == Infoview)
                    continue;
                int row = System.Array.IndexOf(FirstRowViews, view.name) >= 0 ? firstRow
                    : System.Array.IndexOf(SecondRowViews, view.name) >= 0 ? secondRow : int.MinValue;
                if (row != int.MinValue && view.m_Group != row)
                {
                    view.m_Group = row;
                    moved = true;
                }
            }
            if (moved)
                Mod.log.Info($"Placed our info views in their own menu rows (groups {firstRow} and {secondRow})");
            return moved;
        }
    }
}
