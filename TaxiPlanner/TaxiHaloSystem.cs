using Colossal.Mathematics;
using Game;
using Game.Rendering;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine.Scripting;
using Color = UnityEngine.Color;

namespace TaxiPlanner
{
    /// <summary>
    /// Draws on the ground while the Taxi Planner view is open, like the game draws service ranges:
    /// - Taxi stands (row ticked): a halo colored by the average wait (yellow to red), larger the more people wait.
    /// - Phone calls (row ticked): a column for each person phoning for a taxi (orange: just phoned, red: still no taxi after
    ///   10 in-game minutes, green: one is coming; taller the longer they've waited), and where people phoned earlier, fading green dots
    ///   (served) and red crosses (gave up). Where dots pile up with no stand near, a dashed
    ///   white ring with a plus suggests a stand, with a dashed line to the nearest existing stand.
    /// Drawing only; nothing in the simulation is touched.
    /// </summary>
    public partial class TaxiHaloSystem : GameSystemBase
    {
        // Halo size in metres: a stand with nobody waiting still shows, a crowd grows it.
        private const float kMinDiameter = 40f;
        private const float kPerSqrtWaiting = 14f;
        private const float kMaxDiameter = 220f;

        private OverlayRenderSystem m_OverlayRenderSystem;
        private Game.Tools.ToolSystem m_ToolSystem;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_OverlayRenderSystem = World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            m_ToolSystem = World.GetOrCreateSystemManaged<Game.Tools.ToolSystem>();
        }

        /// <summary>
        /// The depot or stand to draw links for: the one under the mouse in the panel's lists, else on the map,
        /// else the selected one. Null when the view is closed or none of them is a depot or stand.
        /// </summary>
        private Unity.Entities.Entity LinkFocus()
        {
            if (TaxiInfoview.Infoview == null || m_ToolSystem.activeInfoview != TaxiInfoview.Infoview)
                return Unity.Entities.Entity.Null;
            Unity.Entities.Entity[] candidates = { TaxiAreaSystem.ListHover, TaxiTooltipSystem.MapHover, m_ToolSystem.selected };
            foreach (Unity.Entities.Entity e in candidates)
                if (e != Unity.Entities.Entity.Null && (TaxiStats.Depots.ContainsKey(e) || TaxiStats.Stands.ContainsKey(e)))
                    return e;
            return Unity.Entities.Entity.Null;
        }

        // Phone-call dots, in metres on the ground: big enough to see zoomed out, and close ones run together.
        public const float kCallDot = 14f;
        public const int kMaxDrawnMarks = 6000;
        // Columns for people waiting now (metres): 10 m to start, 1 m more per in-game minute, up to 50 m.
        // The game's cylinder takes a radius (GuideLinesSystem draws a water source column with radius r and a
        // circle of diameter 2r around it).
        private const float kColumnRadius = 1.2f;
        private const float kColumnMin = 10f;
        private const float kColumnPerMinute = 1f;
        private const float kColumnMax = 50f;

        [Preserve]
        protected override void OnUpdate()
        {
            bool stands = TaxiColorSystem.StandsShown && TaxiStats.Stands.Count > 0;
            bool calls = TaxiColorSystem.CallsShown;
            if (!calls)
                Columns.Clear();
            bool box = TaxiAreaSystem.HasBox;
            bool suggest = TaxiColorSystem.SuggestShown;
            Unity.Entities.Entity focus = LinkFocus();
            bool around = calls && TaxiTooltipSystem.CallHover;
            if (!stands && !calls && !box && !suggest && focus == Unity.Entities.Entity.Null)
                return;

            OverlayRenderSystem.Buffer buffer = m_OverlayRenderSystem.GetBuffer(out JobHandle dependencies);
            dependencies.Complete();

            if (calls)
                DrawCalls(buffer);
            if (stands)
                DrawStands(buffer);
            if (suggest)
                DrawSuggestions(buffer);
            if (box)
                DrawBox(buffer);
            if (focus != Unity.Entities.Entity.Null)
                DrawLinks(buffer, focus);
            if (around)
                DrawAroundRing(buffer, TaxiTooltipSystem.CallHoverAt);

            m_OverlayRenderSystem.AddBufferWriter(default);
        }

        /// <summary>
        /// Which stands a depot's taxis are working now, or which depots a stand's taxis come from: a dashed line
        /// from depot to stand in the depot's legend color (blue: call centre, teal: stand-only), thicker the more
        /// taxis. Taxis carrying a passenger from a stand no longer belong to it, so only taxis queued at or driving
        /// to a stand count.
        /// </summary>
        private void DrawLinks(OverlayRenderSystem.Buffer buffer, Unity.Entities.Entity focus)
        {
            bool isDepot = TaxiStats.Depots.ContainsKey(focus);
            // Lines are drawn in metres on the ground, so they're made wider the farther away the camera is:
            // a line across the whole map stays visible zoomed out, and stays thin up close.
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            float3 eye = cam != null ? (float3)cam.transform.position : float3.zero;
            float3 focusPos = isDepot ? TaxiStats.Depots[focus].Position : TaxiStats.Stands[focus].Position;
            float baseWidth = cam != null
                ? math.clamp(math.distance(eye, focusPos) * kLinkWidthPerMeter, kLinkMinWidth, kLinkMaxBaseWidth)
                : kLinkMinWidth;
            foreach (var kv in TaxiStats.DepotStands)
            {
                if (isDepot && kv.Key != focus)
                    continue;
                if (!TaxiStats.Depots.TryGetValue(kv.Key, out TaxiStats.Depot depot))
                    continue;
                Color c = depot.CallKind ? TaxiInfoview.HalfOut : TaxiInfoview.StandHalfOut;
                c.a = 0.9f;
                foreach (var link in kv.Value)
                {
                    if (!isDepot && link.Key != focus)
                        continue;
                    if (!TaxiStats.Stands.TryGetValue(link.Key, out TaxiStats.Stand stand))
                        continue;
                    float3 from = depot.Position;
                    float3 to = stand.Position;
                    float length = math.distance(from.xz, to.xz);
                    if (length < 1f)
                        continue;
                    // Thicker the more taxis, up to two and a half times.
                    float width = baseWidth * math.min(2.5f, 1f + kLinkPerTaxi * (link.Value - 1));
                    buffer.DrawDashedLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected,
                        new Line3.Segment(from, to), width, width * 3.5f, width * 2f);
                    // A ring at the stand end, so it's clear which way the line goes.
                    Color clear = c; clear.a = 0f;
                    buffer.DrawCircle(c, clear, baseWidth * 0.8f, OverlayRenderSystem.StyleFlags.Projected, new float2(0f, 1f),
                        to, math.max(kLinkRing, baseWidth * 7f));
                }
            }
        }

        // Link lines in metres: 2 m wide up close, about 1 m wider per 400 m of camera distance (up to 20 m),
        // and 35% thicker for each extra taxi on the link.
        private const float kLinkMinWidth = 2f;
        private const float kLinkWidthPerMeter = 0.0025f;
        private const float kLinkMaxBaseWidth = 20f;
        private const float kLinkPerTaxi = 0.35f;
        private const float kLinkRing = 24f;

        private void DrawStands(OverlayRenderSystem.Buffer buffer)
        {
            foreach (var kv in TaxiStats.Stands)
            {
                TaxiStats.Stand s = kv.Value;
                if (s.Position.Equals(float3.zero))
                    continue;
                float t = math.saturate(TaxiStats.WaitMinutes(s.AverageWait) / TaxiInfoview.LongWaitMinutes);
                Color color = WaitColor(t);
                float diameter = math.min(kMaxDiameter, kMinDiameter + kPerSqrtWaiting * math.sqrt(math.max(0, s.Waiting)));

                Color fill = color;
                fill.a = 0.35f;
                Color outline = color;
                outline.a = 0.9f;
                buffer.DrawCircle(outline, fill, diameter * 0.04f, OverlayRenderSystem.StyleFlags.Projected,
                    new float2(0f, 1f), s.Position, diameter);
            }
        }

        /// <summary>Faded dots of finished calls first, then the people waiting now on top.</summary>
        private void DrawCalls(OverlayRenderSystem.Buffer buffer)
        {
            // Only the newest marks are drawn (the counts in the panes use them all): a big city keeps thousands.
            int first = math.max(0, TaxiCallsSystem.Finished.Count - kMaxDrawnMarks);
            for (int i = first; i < TaxiCallsSystem.Finished.Count; i++)
            {
                TaxiCallsSystem.Call call = TaxiCallsSystem.Finished[i];
                float fade = TaxiCallsSystem.Fade(call);
                if (fade <= 0f)
                    continue;
                float alpha = 0.15f + 0.45f * fade;
                if (call.EverServed)
                {
                    // Served: a green dot.
                    Color c = TaxiInfoview.CallServed;
                    c.a = alpha;
                    buffer.DrawCircle(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected, new float2(0f, 1f), call.Position, kCallDot * 0.85f);
                }
                else
                {
                    // Gave up with no taxi ever sent: a red cross, a lost customer.
                    Color c = TaxiInfoview.CallNoTaxi;
                    c.a = math.min(1f, alpha + 0.2f);
                    float arm = kCallDot * 0.45f;
                    float3 p = call.Position;
                    buffer.DrawLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected,
                        new Line3.Segment(p + new float3(-arm, 0f, -arm), p + new float3(arm, 0f, arm)), 3f, new float2(1f, 1f));
                    buffer.DrawLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected,
                        new Line3.Segment(p + new float3(-arm, 0f, arm), p + new float3(arm, 0f, -arm)), 3f, new float2(1f, 1f));
                }
            }
            // People waiting now: one column per spot at the curb, so it shows when the camera is tilted too.
            // Callers standing together (a family, a crowd at a station) share one column instead of drawing columns
            // inside each other: it's as tall as the longest wait there, as alarming as the worst caller, and a bit
            // thicker the more people.
            GroupWaiting();
            for (int i = 0; i < Columns.Count; i++)
            {
                ColumnSpot spot = Columns[i];
                // Green: a taxi is coming. Orange: just phoned, the dispatcher is still finding a taxi (normal for a
                // few minutes). Red: still no taxi after a while, a real problem.
                Color c = spot.Worst == 2 ? TaxiInfoview.CallNoTaxi : spot.Worst == 1 ? TaxiInfoview.CallMid : TaxiInfoview.CallServed;
                c.a = 0.8f;
                float height = spot.Height;
                float radius = spot.Radius;
                // The game's cylinder is placed by its middle (GuideLinesSystem lowers water source columns by half
                // their height), so lift it by half to stand on the street.
                float3 middle = spot.Position;
                middle.y += height * 0.5f;
                buffer.DrawCustomMesh(c, middle, height, radius, OverlayRenderSystem.CustomMeshType.Cylinder);
                // A cap on top: a lighter disc with a thin dark rim, so the flat-colored column reads as a tube.
                float3 top = spot.Position;
                top.y += height;
                Color rim = new Color(c.r * 0.45f, c.g * 0.45f, c.b * 0.45f, 0.95f);
                Color cap = Color.Lerp(c, Color.white, 0.35f);
                cap.a = 0.95f;
                buffer.DrawCircle(rim, cap, radius * 0.35f, (OverlayRenderSystem.StyleFlags)0, new float2(0f, 1f), top, radius * 2f);
                buffer.DrawCircle(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected, new float2(0f, 1f), spot.Position, kCallDot * 0.6f);
            }
        }

        // Callers within this distance of each other share a column.
        private const float kSpotMeters = 6f;

        public struct ColumnSpot
        {
            public float3 Position;
            public int Count;
            public float LongestMinutes;
            public int Worst; // 0 taxi coming, 1 just phoned, 2 no taxi after the alarm time
            public float Height => math.min(kColumnMax, kColumnMin + LongestMinutes * kColumnPerMinute);
            public float Radius => math.min(kColumnRadius * 2.5f, kColumnRadius * (1f + 0.3f * (math.sqrt(Count) - 1f)));
        }

        /// <summary>The phone-call columns drawn this frame (empty when that row is off), for the hover text.</summary>
        public static readonly System.Collections.Generic.List<ColumnSpot> Columns = new System.Collections.Generic.List<ColumnSpot>();
        private static System.Collections.Generic.List<ColumnSpot> m_Spots => Columns;
        private readonly System.Collections.Generic.Dictionary<int2, int> m_SpotCells = new System.Collections.Generic.Dictionary<int2, int>();

        /// <summary>Groups the people waiting now into spots: a grid of kSpotMeters cells, checking the neighbours too.</summary>
        private void GroupWaiting()
        {
            m_Spots.Clear();
            m_SpotCells.Clear();
            foreach (var kv in TaxiCallsSystem.Waiting)
            {
                TaxiCallsSystem.Call call = kv.Value;
                float minutes = (TaxiCallsSystem.Frame - call.Start) / TaxiCallsSystem.FramesPerGameMinute;
                int state = call.TaxiComing ? 0 : minutes < TaxiCallsSystem.NoTaxiAlarmMinutes ? 1 : 2;
                int2 cell = (int2)math.floor(call.Position.xz / kSpotMeters);
                int found = -1;
                for (int dx = -1; dx <= 1 && found < 0; dx++)
                    for (int dz = -1; dz <= 1 && found < 0; dz++)
                        if (m_SpotCells.TryGetValue(cell + new int2(dx, dz), out int idx)
                            && math.distance(m_Spots[idx].Position.xz, call.Position.xz) <= kSpotMeters)
                            found = idx;
                if (found < 0)
                {
                    m_Spots.Add(new ColumnSpot { Position = call.Position, Count = 1, LongestMinutes = minutes, Worst = state });
                    if (!m_SpotCells.ContainsKey(cell))
                        m_SpotCells[cell] = m_Spots.Count - 1;
                }
                else
                {
                    ColumnSpot s = m_Spots[found];
                    s.Count++;
                    s.LongestMinutes = math.max(s.LongestMinutes, minutes);
                    s.Worst = math.max(s.Worst, state);
                    m_Spots[found] = s;
                }
            }
        }

        /// <summary>A dashed white ring with a plus where a stand could catch callers, and a dashed line to the nearest stand.</summary>
        /// <summary>
        /// A thin dashed white ring, 100 m out from the phone call under the mouse: the area the hover text's
        /// "within 100 m" numbers count. A little wider when zoomed out, so it stays visible.
        /// </summary>
        private void DrawAroundRing(OverlayRenderSystem.Buffer buffer, float3 centre)
        {
            UnityEngine.Camera cam = UnityEngine.Camera.main;
            float width = cam != null
                ? math.clamp(math.distance((float3)cam.transform.position, centre) * 0.0015f, 1.5f, 6f)
                : 2f;
            Color white = new Color(1f, 1f, 1f, 0.85f);
            float r = TaxiTooltipSystem.kAroundMeters;
            // A circle as eight arcs (cubic Bezier, k = 4/3 tan(angle/4)).
            const int arcs = 8;
            float step = 2f * math.PI / arcs;
            float k = 4f / 3f * math.tan(step / 4f) * r;
            for (int q = 0; q < arcs; q++)
            {
                float a0 = q * step;
                float a1 = a0 + step;
                float3 p0 = centre + new float3(math.cos(a0), 0f, math.sin(a0)) * r;
                float3 p3 = centre + new float3(math.cos(a1), 0f, math.sin(a1)) * r;
                float3 t0 = new float3(-math.sin(a0), 0f, math.cos(a0)) * k;
                float3 t1 = new float3(-math.sin(a1), 0f, math.cos(a1)) * k;
                buffer.DrawDashedCurve(white, white, 0f, OverlayRenderSystem.StyleFlags.Projected,
                    new Bezier4x3(p0, p0 + t0, p3 - t1, p3), width, width * 4f, width * 3f);
            }
        }

        private void DrawSuggestions(OverlayRenderSystem.Buffer buffer)
        {
            TaxiSuggest.RefreshIfStale();
            Color white = new Color(1f, 1f, 1f, 0.95f);
            foreach (TaxiSuggest.Spot spot in TaxiSuggest.Spots)
            {
                float r = TaxiSuggest.RingDiameter * 0.5f;
                float3 c = spot.Position;
                // A circle as four quarter arcs (cubic Bezier, k = 0.5523).
                float k = 0.5523f * r;
                for (int q = 0; q < 4; q++)
                {
                    float a0 = q * math.PI * 0.5f;
                    float a1 = a0 + math.PI * 0.5f;
                    float3 p0 = c + new float3(math.cos(a0), 0f, math.sin(a0)) * r;
                    float3 p3 = c + new float3(math.cos(a1), 0f, math.sin(a1)) * r;
                    float3 t0 = new float3(-math.sin(a0), 0f, math.cos(a0)) * k;
                    float3 t1 = new float3(-math.sin(a1), 0f, math.cos(a1)) * k;
                    buffer.DrawDashedCurve(white, white, 0f, OverlayRenderSystem.StyleFlags.Projected,
                        new Bezier4x3(p0, p0 + t0, p3 - t1, p3), 4f, 8f, 6f);
                }
                float arm = r * 0.45f;
                buffer.DrawLine(white, white, 0f, OverlayRenderSystem.StyleFlags.Projected,
                    new Line3.Segment(c - new float3(arm, 0f, 0f), c + new float3(arm, 0f, 0f)), 4f, new float2(1f, 1f));
                buffer.DrawLine(white, white, 0f, OverlayRenderSystem.StyleFlags.Projected,
                    new Line3.Segment(c - new float3(0f, 0f, arm), c + new float3(0f, 0f, arm)), 4f, new float2(1f, 1f));

                if (spot.HasStand)
                {
                    float3 dir = math.normalizesafe(spot.StandPosition - c);
                    float3 from = c + dir * r;
                    float3 to = spot.StandPosition - dir * (kMinDiameter * 0.5f);
                    Color line = new Color(1f, 1f, 1f, 0.7f);
                    buffer.DrawDashedLine(line, line, 0f, OverlayRenderSystem.StyleFlags.Projected,
                        new Line3.Segment(from, to), 3f, 12f, 10f);
                }
            }
        }

        /// <summary>The box being dragged (dashed) or counted (solid), laid on the ground.</summary>
        private void DrawBox(OverlayRenderSystem.Buffer buffer)
        {
            Color c = new Color(0.31f, 0.70f, 0.91f, 0.95f);
            for (int i = 0; i < 4; i++)
            {
                Line3.Segment side = new Line3.Segment(TaxiAreaSystem.Corners[i], TaxiAreaSystem.Corners[(i + 1) % 4]);
                if (TaxiAreaSystem.Dragging)
                    buffer.DrawDashedLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected, side, 5f, 16f, 10f);
                else
                    buffer.DrawLine(c, c, 0f, OverlayRenderSystem.StyleFlags.Projected, side, 5f, new float2(1f, 1f));
            }
        }

        /// <summary>The stand row's colors: yellow, orange, red, as the legend blends them.</summary>
        public static Color WaitColor(float t)
        {
            return t < 0.5f
                ? Color.Lerp(TaxiInfoview.ShortWait, TaxiInfoview.MidWait, t * 2f)
                : Color.Lerp(TaxiInfoview.MidWait, TaxiInfoview.LongWait, (t - 0.5f) * 2f);
        }
    }
}
