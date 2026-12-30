using System.Collections.Generic;
using Game.Buildings;
using Game.Common;
using Game.Routes;
using Game.Tools;
using Game.UI.Localization;
using Game.UI.Tooltip;
using Unity.Entities;
using UnityEngine.Scripting;

namespace TaxiPlanner
{
    /// <summary>
    /// While the Taxi Planner info view is open, hovering a taxi depot shows its fleet and what its taxis are
    /// doing; hovering a taxi stand shows who's waiting, the average wait and the taxis there.
    /// Optional (on by default); read-only like the rest of the mod.
    /// </summary>
    public partial class TaxiTooltipSystem : TooltipSystemBase
    {
        private ToolSystem m_ToolSystem;
        private ToolRaycastSystem m_ToolRaycastSystem;
        private EntityQuery m_DepotQuery;
        private EntityQuery m_StandQuery;
        private EntityQuery m_TaxiQuery;
        private readonly List<StringTooltip> m_Lines = new List<StringTooltip>();
        private int m_Used;
        /// <summary>The depot or stand under the mouse on the map (lines to its stands or depots are drawn).</summary>
        public static Entity MapHover { get; private set; }
        /// <summary>True while the mouse is on a phone-call column, dot or cross: a ring shows the 100 m the numbers cover.</summary>
        public static bool CallHover { get; private set; }
        public static Unity.Mathematics.float3 CallHoverAt { get; private set; }

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ToolRaycastSystem = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            m_DepotQuery = GetEntityQuery(TaxiStats.DepotQueryDesc);
            m_StandQuery = GetEntityQuery(TaxiStats.StandQueryDesc);
            m_TaxiQuery = GetEntityQuery(TaxiStats.TaxiQueryDesc);
        }

        [Preserve]
        protected override void OnUpdate()
        {
            MapHover = Entity.Null;
            CallHover = false;
            if (Mod.Settings != null && !Mod.Settings.HoverTooltip)
                return;
            if (TaxiInfoview.Infoview == null || m_ToolSystem.activeInfoview != TaxiInfoview.Infoview)
                return;
            TaxiStats.RefreshIfStale(EntityManager, m_DepotQuery, m_StandQuery, m_TaxiQuery);
            m_Used = 0;

            // A phone-call column, dot or cross under the mouse. They're drawn over the map, and the game's picking
            // goes straight through them (on bare road it finds nothing at all): test them on screen instead.
            if (TaxiColorSystem.CallsShown && (ColumnUnderMouse(out Unity.Mathematics.float3 callAt) || MarkUnderMouse(out callAt)))
            {
                CallHover = true;
                CallHoverAt = callAt;
                ShowCallsAround(callAt);
                return;
            }

            if (!m_ToolRaycastSystem.GetRaycastResult(out RaycastResult result))
                return;

            // A suggested stand spot (the dashed ring), when that row is ticked.
            if (TaxiColorSystem.SuggestShown)
            {
                Unity.Mathematics.float3 at = result.m_Hit.m_HitPosition;
                foreach (TaxiSuggest.Spot spot in TaxiSuggest.Spots)
                {
                    if (Unity.Mathematics.math.distance(spot.Position.xz, at.xz) <= TaxiSuggest.RingDiameter * 0.6f)
                    {
                        ShowSpot(spot);
                        return;
                    }
                }
            }

            Entity hit = result.m_Owner;
            if (!EntityManager.Exists(hit))
                return;

            // A stand, or a part of one.
            Entity stand = FindUp(hit, e => TaxiStats.Stands.ContainsKey(e));
            if (stand != Entity.Null)
            {
                MapHover = stand;
                ShowStand(stand, TaxiStats.Stands[stand]);
                return;
            }

            // A depot, or a part of one (an extension, a sub-object).
            Entity depot = FindUp(hit, e => TaxiStats.Depots.ContainsKey(e));
            if (depot != Entity.Null)
            {
                MapHover = depot;
                ShowDepot(depot, TaxiStats.Depots[depot]);
                return;
            }

        }

        // The mouse is over a column within this many pixels of its centre line (plus its own width on screen).
        private const float kColumnPickPixels = 8f;

        /// <summary>The nearest phone-call column under the mouse on screen, if any.</summary>
        private static bool ColumnUnderMouse(out Unity.Mathematics.float3 position)
        {
            position = default;
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            if (cam == null || mouse == null || TaxiHaloSystem.Columns.Count == 0)
                return false;
            UnityEngine.Vector2 m = mouse.position.ReadValue();
            float best = float.MaxValue;
            bool found = false;
            foreach (TaxiHaloSystem.ColumnSpot spot in TaxiHaloSystem.Columns)
            {
                UnityEngine.Vector3 bottom = cam.WorldToScreenPoint(spot.Position);
                UnityEngine.Vector3 topWorld = spot.Position;
                topWorld.y += spot.Height;
                UnityEngine.Vector3 top = cam.WorldToScreenPoint(topWorld);
                if (bottom.z <= 0f || top.z <= 0f)
                    continue;
                // The column's width on screen, from its radius at the base.
                UnityEngine.Vector3 side = cam.WorldToScreenPoint((UnityEngine.Vector3)spot.Position + cam.transform.right * spot.Radius);
                float halfWidth = UnityEngine.Vector2.Distance(side, bottom);
                float d = DistanceToSegment(m, bottom, top);
                if (d <= halfWidth + kColumnPickPixels && d < best)
                {
                    best = d;
                    position = spot.Position;
                    found = true;
                }
            }
            return found;
        }

        private static float DistanceToSegment(UnityEngine.Vector2 p, UnityEngine.Vector2 a, UnityEngine.Vector2 b)
        {
            UnityEngine.Vector2 ab = b - a;
            float len = ab.sqrMagnitude;
            float t = len > 0f ? UnityEngine.Mathf.Clamp01(UnityEngine.Vector2.Dot(p - a, ab) / len) : 0f;
            return UnityEngine.Vector2.Distance(p, a + ab * t);
        }

        /// <summary>
        /// The nearest served dot or gave-up cross under the mouse on screen (only the marks that are drawn, the
        /// newest ones), if any.
        /// </summary>
        private static bool MarkUnderMouse(out Unity.Mathematics.float3 position)
        {
            position = default;
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            var marks = TaxiCallsSystem.Finished;
            if (cam == null || mouse == null || marks.Count == 0)
                return false;
            UnityEngine.Vector2 m = mouse.position.ReadValue();
            UnityEngine.Vector3 right = cam.transform.right;
            float best = float.MaxValue;
            bool found = false;
            int first = System.Math.Max(0, marks.Count - TaxiHaloSystem.kMaxDrawnMarks);
            for (int i = first; i < marks.Count; i++)
            {
                TaxiCallsSystem.Call call = marks[i];
                if (TaxiCallsSystem.Fade(call) <= 0f)
                    continue;
                UnityEngine.Vector3 centre = cam.WorldToScreenPoint(call.Position);
                if (centre.z <= 0f)
                    continue;
                float d = UnityEngine.Vector2.Distance(m, centre);
                if (d >= best)
                    continue;
                // The mark's size on screen: half a dot (or a cross arm's reach) across.
                UnityEngine.Vector3 edge = cam.WorldToScreenPoint((UnityEngine.Vector3)call.Position + right * (TaxiHaloSystem.kCallDot * 0.5f));
                float radius = UnityEngine.Vector2.Distance(edge, centre);
                if (d <= radius + kMarkPickPixels)
                {
                    best = d;
                    position = call.Position;
                    found = true;
                }
            }
            return found;
        }

        private const float kMarkPickPixels = 4f;

        private void ShowSpot(TaxiSuggest.Spot spot)
        {
            AddLine("Suggested taxi stand spot", TooltipColor.Warning);
            AddLine($"{spot.Calls} phone calls here in the last {MemoryHours()}, {spot.NoTaxi} of them with no taxi sent · average wait {spot.AverageWaitMinutes:0} min", TooltipColor.Info);
            AddLine(spot.HasStand
                ? $"Nearest taxi stand: {spot.StandMeters:0} m away, too far to walk to"
                : "No taxi stand within 2 km", TooltipColor.Info);
            AddLine("A stand here could catch many of these callers", TooltipColor.Info);
        }

        public const float kAroundMeters = 100f;

        /// <summary>Phone calls within 100 m of the cursor, waiting now and earlier.</summary>
        private void ShowCallsAround(Unity.Mathematics.float3 at)
        {
            int now = 0, nowNoTaxi = 0, earlier = 0, earlierNoTaxi = 0;
            int spot = 0, spotComing = 0;
            float spotLongest = 0f;
            foreach (var kv in TaxiCallsSystem.Waiting)
            {
                float d = Unity.Mathematics.math.distance(kv.Value.Position.xz, at.xz);
                if (d > kAroundMeters)
                    continue;
                now++;
                if (!kv.Value.TaxiComing)
                    nowNoTaxi++;
                // The column under the cursor: callers right here (a column groups callers within 6 m).
                if (d <= kSpotMeters)
                {
                    spot++;
                    if (kv.Value.TaxiComing)
                        spotComing++;
                    spotLongest = System.Math.Max(spotLongest, (TaxiCallsSystem.Frame - kv.Value.Start) / TaxiCallsSystem.FramesPerGameMinute);
                }
            }
            foreach (TaxiCallsSystem.Call call in TaxiCallsSystem.Finished)
            {
                if (TaxiCallsSystem.Fade(call) <= 0f || Unity.Mathematics.math.distance(call.Position.xz, at.xz) > kAroundMeters)
                    continue;
                earlier++;
                if (!call.EverServed)
                    earlierNoTaxi++;
            }
            if (now == 0 && earlier == 0)
                return;
            if (spot > 0)
            {
                string who = spot == 1 ? "1 person phoning" : $"{spot} people phoning";
                string taxi = spotComing == spot ? (spot == 1 ? "taxi on its way" : "taxis on their way")
                    : spotComing == 0 ? "no taxi on its way yet" : $"{spot - spotComing} with no taxi on its way yet";
                bool late = spotComing < spot && spotLongest >= TaxiCallsSystem.NoTaxiAlarmMinutes;
                AddLine($"Here: {who}, {taxi} · waiting {spotLongest:0} min",
                    late ? TooltipColor.Error : spotComing < spot ? TooltipColor.Warning : TooltipColor.Info);
            }
            if (now > 0)
                AddLine($"Within 100 m: {now} phoning now, {nowNoTaxi} with no taxi on its way",
                    nowNoTaxi > 0 ? TooltipColor.Warning : TooltipColor.Info);
            if (earlier > 0)
                AddLine($"Within 100 m, earlier calls (last {MemoryHours()}): {earlier}, {earlierNoTaxi} never got a taxi", TooltipColor.Info);
        }

        // A column groups callers within 6 m (TaxiHaloSystem); 8 m here gives the cursor a little slack.
        private const float kSpotMeters = 8f;

        /// <summary>"6 hours", or less right after loading.</summary>
        private static string MemoryHours()
        {
            float hours = TaxiCallsSystem.CoveredFrames() / TaxiCallsSystem.FramesPerGameMinute / 60f;
            if (hours < 1f)
                return $"{hours * 60f:0} min";
            return System.Math.Round(hours) == 1.0 ? "1 hour" : $"{hours:0} hours";
        }

        /// <summary>The entity itself or the first of its owners that matches (a few steps up at most).</summary>
        private Entity FindUp(Entity entity, System.Func<Entity, bool> match)
        {
            for (int i = 0; i < 4 && entity != Entity.Null && EntityManager.Exists(entity); i++)
            {
                if (match(entity))
                    return entity;
                if (!EntityManager.HasComponent<Owner>(entity))
                    break;
                entity = EntityManager.GetComponentData<Owner>(entity).m_Owner;
            }
            return Entity.Null;
        }

        private void ShowDepot(Entity depot, TaxiStats.Depot d)
        {
            int pct = (int)System.Math.Round(d.Use * 100f);
            string kind = d.CallKind ? "Taxi depot with a call centre" : "Stand-only taxi depot";
            AddLine($"{kind}: {d.Out} / {d.Fleet} taxis out ({pct}%)", TooltipColor.Info);

            if (d.CallCentreBuilt && !d.HasCallCentre)
                AddLine("Call centre not working: phone calls aren't answered from here", TooltipColor.Warning);

            if (d.Out > 0)
            {
                string jobs = $"Carrying passengers {d.Carrying} · to callers {d.ToCaller} · stands {d.AtStands} · returning {d.Returning}";
                if (d.Other > 0)
                    jobs += $" · between jobs {d.Other}";
                AddLine(jobs, TooltipColor.Info);
            }

            if (TaxiStats.DepotStands.TryGetValue(depot, out var map) && map.Count > 0)
                AddLine(map.Count == 1 ? "Working 1 taxi stand now (line on the map)" : $"Working {map.Count} taxi stands now (lines on the map)", TooltipColor.Info);

            if (d.Fleet > 0 && d.Free == 0)
                AddLine("No taxi free: every taxi is carrying someone or on its way to a pickup", TooltipColor.Warning);
            else if (d.Fleet > 0 && d.Use >= 0.95f)
                AddLine($"Whole fleet out, {d.Free} free for new work", TooltipColor.Info);
            else if (d.Fleet > 0 && d.Use < 0.25f)
                AddLine("Most of its taxis are parked at the depot", TooltipColor.Info);
        }

        private void ShowStand(Entity stand, TaxiStats.Stand s)
        {
            int minutes = (int)System.Math.Round(TaxiStats.WaitMinutes(s.AverageWait));
            TooltipColor color = minutes >= TaxiInfoview.LongWaitMinutes ? TooltipColor.Error
                : minutes >= TaxiInfoview.LongWaitMinutes / 2f ? TooltipColor.Warning : TooltipColor.Info;
            string waiting = s.Waiting == 1 ? "1 person waiting" : $"{s.Waiting} people waiting";
            AddLine($"Taxi stand: {waiting} · recent waits average about {minutes} min", color);

            AddLine($"Taxis: {s.TaxisQueued} at the stand, {s.TaxisComing} on the way", TooltipColor.Info);
            int depots = 0;
            foreach (var kv in TaxiStats.DepotStands)
                if (kv.Value.ContainsKey(stand))
                    depots++;
            if (depots > 0)
                AddLine(depots == 1 ? "Taxis here from 1 depot (line on the map)" : $"Taxis here from {depots} depots (lines on the map)", TooltipColor.Info);
            if (s.Waiting > 0 && s.TaxisQueued == 0 && s.TaxisComing == 0)
                AddLine("People waiting, no taxi on the way", TooltipColor.Warning);
            else if (s.Waiting == 0 && s.TaxisQueued >= 2)
                AddLine("Taxis waiting, nobody to pick up", TooltipColor.Info);
        }

        private void AddLine(string text, TooltipColor color)
        {
            // Reuse tooltip widgets between frames; each needs its own path.
            if (m_Used == m_Lines.Count)
                m_Lines.Add(new StringTooltip { path = $"TaxiPlannerLine{m_Lines.Count}" });

            StringTooltip line = m_Lines[m_Used++];
            line.value = LocalizedString.Value(text);
            line.color = color;
            AddMouseTooltip(line);
        }
    }
}
