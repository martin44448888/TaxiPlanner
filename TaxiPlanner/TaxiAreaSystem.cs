using Colossal.UI.Binding;
using Game;
using Game.Input;
using Game.Tools;
using Game.UI;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Scripting;

namespace TaxiPlanner
{
    /// <summary>
    /// Box selection in the Taxi Planner view: hold the box key (Ctrl by default; Shift or Alt in the options) and the
    /// left mouse button, and drag over part of the city. The box is drawn on the ground while dragging; when the button is let
    /// go, a small pane shows the taxi numbers inside it (phone calls answered and given up, waits, stands, depots)
    /// with a verdict line. The numbers keep updating while the pane is open. Read-only, nothing saved.
    /// </summary>
    public partial class TaxiAreaSystem : UISystemBase
    {
        public const string kGroup = "TaxiPlanner";
        private const float kMinBoxPixels = 12f;   // a smaller drag is a click, not a box
        private const float kRefreshSeconds = 1f;

        /// <summary>The box corners on the ground (A, B, C, D around), while dragging or while the pane is open.</summary>
        public static readonly float3[] Corners = new float3[4];
        public static bool HasBox { get; private set; }
        public static bool Dragging { get; private set; }

        private ToolSystem m_ToolSystem;
        private ToolRaycastSystem m_ToolRaycastSystem;
        private ValueBinding<bool> m_NoDepot;
        private RawValueBinding m_AreaBinding;
        private bool m_PaneOpen;
        private bool m_WasHeld;
        // Esc closes the pane: the game closes the info view on the same key press, so the view is opened again.
        private int m_ReopenView;
        // Right click (press and let go without moving much) also closes the pane; a right drag is the camera's.
        private Vector2 m_RightStart;
        private bool m_RightDown;
        private Vector2 m_DragStart;
        private float m_GroundY;
        private float m_LastRefresh = -100f;
        private AreaStats m_Stats;
        // The city-wide pane above the map legend, while the view is open.
        private RawValueBinding m_CityBinding;
        private AreaStats m_CityStats;
        private bool m_CityShown;
        private float m_LastCityRefresh = -100f;
        // The list of taxi stands below the map legend, worst first.
        private RawValueBinding m_StandListBinding;
        private NameSystem m_NameSystem;
        private readonly System.Collections.Generic.Dictionary<Unity.Entities.Entity, string> m_StandNames =
            new System.Collections.Generic.Dictionary<Unity.Entities.Entity, string>();
        private readonly System.Collections.Generic.List<StandRow> m_StandRows = new System.Collections.Generic.List<StandRow>();
        private Unity.Entities.EntityQuery m_DepotQuery, m_StandQuery, m_TaxiQuery;
        // The list of taxi depots below the stand list, worst first within each kind.
        private RawValueBinding m_DepotListBinding;
        private readonly System.Collections.Generic.List<DepotRow> m_DepotRows = new System.Collections.Generic.List<DepotRow>();
        private readonly System.Collections.Generic.Dictionary<Unity.Entities.Entity, string> m_DepotNames =
            new System.Collections.Generic.Dictionary<Unity.Entities.Entity, string>();
        /// <summary>The depot or stand under the mouse in the panel's lists (lines to its stands or depots are drawn).</summary>
        public static Unity.Entities.Entity ListHover { get; private set; }

        private struct DepotRow
        {
            public Unity.Entities.Entity Entity;
            public string Name;
            public bool CallCentre;
            public int Fleet, Out, Free, Stands, Status; // Status: 0 taxis to spare, 1 few free, 2 none free or not working
        }

        private struct StandRow
        {
            public Unity.Entities.Entity Entity;
            public string Name;
            public int Waiting, TaxisAt, TaxisComing, WaitMinutes, Status; // Status: 0 fine, 1 slow, 2 falling behind
        }

        private struct AreaStats
        {
            public int Calls, Served, GaveUp;
            public float ServedWaitMinutes, LongestServedMinutes;
            public int WaitingNow, ComingNow, NoTaxiNow;
            public float LongestNowMinutes;
            public int Stands, StandWaiting, StandTaxis;
            public float StandAvgWaitMinutes;
            public int CallDepots, CallFleet, CallOut, StandDepots, StandFleet, StandOut;
            public string MemoryLabel;
        }

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_ToolRaycastSystem = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            AddBinding(m_NoDepot = new ValueBinding<bool>(kGroup, "noDepot", false));
            AddBinding(m_AreaBinding = new RawValueBinding(kGroup, "area", WriteArea));
            AddBinding(new TriggerBinding(kGroup, "closeArea", ClosePane));
            AddBinding(m_CityBinding = new RawValueBinding(kGroup, "city", WriteCity));
            AddBinding(m_StandListBinding = new RawValueBinding(kGroup, "standList", WriteStandList));
            AddBinding(m_DepotListBinding = new RawValueBinding(kGroup, "depotList", WriteDepotList));
            AddBinding(new TriggerBinding<Unity.Entities.Entity>(kGroup, "hoverEntity", e => ListHover = e));
            m_NameSystem = World.GetOrCreateSystemManaged<NameSystem>();
            // Made through the EntityManager, not GetEntityQuery, so they don't decide whether this system runs
            // (it must run with no taxis at all, for the hotkey and the no-depot note).
            m_DepotQuery = EntityManager.CreateEntityQuery(TaxiStats.DepotQueryDesc);
            m_StandQuery = EntityManager.CreateEntityQuery(TaxiStats.StandQueryDesc);
            m_TaxiQuery = EntityManager.CreateEntityQuery(TaxiStats.TaxiQueryDesc);
        }

        private void ClosePane()
        {
            m_PaneOpen = false;
            HasBox = false;
            Dragging = false;
            m_AreaBinding.Update();
        }

        [Preserve]
        protected override void OnUpdate()
        {
            // The view's own key: open it, or close it if it's open.
            if (Mod.ToggleViewAction != null && Mod.ToggleViewAction.WasPressedThisFrame() && TaxiInfoview.Infoview != null)
                m_ToolSystem.infoview = m_ToolSystem.activeInfoview == TaxiInfoview.Infoview ? null : TaxiInfoview.Infoview;

            if (m_ReopenView > 0)
            {
                m_ReopenView--;
                if (m_ToolSystem.activeInfoview == null && TaxiInfoview.Infoview != null)
                {
                    m_ToolSystem.infoview = TaxiInfoview.Infoview;
                    m_ReopenView = 0;
                }
            }

            bool viewOpen = TaxiInfoview.Infoview != null && m_ToolSystem.activeInfoview == TaxiInfoview.Infoview;
            // A note in the view when the city has no taxi depot yet.
            m_NoDepot.Update(viewOpen && !TaxiColorSystem.HasDepot);
            // City-wide numbers for the pane above the legend, every couple of seconds while the view is open.
            if (viewOpen)
            {
                float t = UnityEngine.Time.realtimeSinceStartup;
                if (!m_CityShown || t - m_LastCityRefresh >= 2f)
                {
                    m_LastCityRefresh = t;
                    // First open of a session: the depot and stand numbers may not have been counted yet, so the
                    // stand list would stay empty until the next refresh. Count them now (no-op if fresh).
                    TaxiStats.RefreshIfStale(EntityManager, m_DepotQuery, m_StandQuery, m_TaxiQuery);
                    m_CityShown = true;
                    m_CityStats = Count(true);
                    m_CityBinding.Update();
                    BuildStandRows();
                    m_StandListBinding.Update();
                    BuildDepotRows();
                    m_DepotListBinding.Update();
                }
            }
            else if (m_CityShown)
            {
                m_CityShown = false;
                m_CityBinding.Update();
                m_StandRows.Clear();
                m_StandNames.Clear();
                m_StandListBinding.Update();
                m_DepotRows.Clear();
                m_DepotNames.Clear();
                m_DepotListBinding.Update();
                ListHover = Unity.Entities.Entity.Null;
            }

            if (!viewOpen)
            {
                if (m_PaneOpen || HasBox)
                {
                    // Esc with the pane open: the game may already have closed the view this frame. The player meant
                    // the pane, so the view is opened again.
                    UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
                    if (m_PaneOpen && kb != null && kb.escapeKey.wasPressedThisFrame)
                        m_ReopenView = 5;
                    ClosePane();
                }
                return;
            }

            // The mouse and the chosen key are read straight from the devices: the game's own input actions
            // didn't report a mouse button held together with a keyboard key.
            bool held = BoxKeyHeld() && UnityEngine.InputSystem.Mouse.current != null && UnityEngine.InputSystem.Mouse.current.leftButton.isPressed;
            Vector3 mouse = InputManager.instance.mousePosition;
            if (!Dragging && held && !m_WasHeld && !InputManager.instance.mouseOverUI)
            {
                if (TryGround(out float3 start))
                {
                    Dragging = true;
                    m_DragStart = new Vector2(mouse.x, mouse.y);
                    m_GroundY = start.y;
                }
            }
            m_WasHeld = held;
            if (Dragging)
            {
                HasBox = SetCorners(m_DragStart, new Vector2(mouse.x, mouse.y));
                if (!(UnityEngine.InputSystem.Mouse.current != null && UnityEngine.InputSystem.Mouse.current.leftButton.isPressed))
                {
                    Dragging = false;
                    bool big = math.abs(mouse.x - m_DragStart.x) >= kMinBoxPixels && math.abs(mouse.y - m_DragStart.y) >= kMinBoxPixels;
                    if (big && HasBox)
                    {
                        m_PaneOpen = true;
                        m_LastRefresh = -100f;
                    }
                    else if (!m_PaneOpen)
                    {
                        HasBox = false;
                    }
                }
            }

            if (m_PaneOpen && !Dragging && CloseKeyUsed())
            {
                ClosePane();
                return;
            }

            if (m_PaneOpen && !Dragging)
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now - m_LastRefresh >= kRefreshSeconds)
                {
                    m_LastRefresh = now;
                    m_Stats = Count(false);
                    m_AreaBinding.Update();
                }
            }
        }

        /// <summary>Esc, or a right click (not a right drag) on the city: the player wants the pane gone.</summary>
        private bool CloseKeyUsed()
        {
            UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                // The game closes the info view on this key press too; open it again on the next frames.
                m_ReopenView = 5;
                return true;
            }
            UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null)
                return false;
            Vector3 at = InputManager.instance.mousePosition;
            if (mouse.rightButton.wasPressedThisFrame && !InputManager.instance.mouseOverUI)
            {
                m_RightDown = true;
                m_RightStart = new Vector2(at.x, at.y);
            }
            if (m_RightDown && mouse.rightButton.wasReleasedThisFrame)
            {
                m_RightDown = false;
                return math.abs(at.x - m_RightStart.x) < kMinBoxPixels && math.abs(at.y - m_RightStart.y) < kMinBoxPixels;
            }
            return false;
        }

        /// <summary>The key picked in the options (Ctrl by default), either side of the keyboard.</summary>
        private static bool BoxKeyHeld()
        {
            UnityEngine.InputSystem.Keyboard kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null)
                return false;
            switch (Mod.Settings != null ? Mod.Settings.BoxSelectKey : TaxiPlannerSettings.BoxKey.Ctrl)
            {
                case TaxiPlannerSettings.BoxKey.Shift: return kb.shiftKey.isPressed;
                case TaxiPlannerSettings.BoxKey.Alt: return kb.altKey.isPressed;
                default: return kb.ctrlKey.isPressed;
            }
        }

        /// <summary>
        /// The ground height for the box: the ground under the mouse when the drag starts, or (over trees and other
        /// things the game's mouse check skips) the point the camera looks at, which is always on the ground.
        /// </summary>
        private bool TryGround(out float3 point)
        {
            point = default;
            if (m_ToolRaycastSystem.GetRaycastResult(out Game.Common.RaycastResult result))
            {
                point = result.m_Hit.m_HitPosition;
                return true;
            }
            Game.Rendering.CameraUpdateSystem cameras = World.GetExistingSystemManaged<Game.Rendering.CameraUpdateSystem>();
            if (cameras != null && cameras.activeCameraController != null)
            {
                Vector3 pivot = cameras.activeCameraController.pivot;
                point = new float3(pivot.x, pivot.y, pivot.z);
                return true;
            }
            return false;
        }

        /// <summary>The screen rectangle's corners laid on the ground (a level plane at the drag start's height).</summary>
        private bool SetCorners(Vector2 a, Vector2 b)
        {
            Camera camera = Camera.main;
            if (camera == null)
                return false;
            Vector2[] screen = { new Vector2(a.x, a.y), new Vector2(b.x, a.y), new Vector2(b.x, b.y), new Vector2(a.x, b.y) };
            Plane ground = new Plane(Vector3.up, new Vector3(0f, m_GroundY, 0f));
            for (int i = 0; i < 4; i++)
            {
                Ray ray = camera.ScreenPointToRay(new Vector3(screen[i].x, screen[i].y, 0f));
                if (!ground.Raycast(ray, out float distance) || distance > 20000f)
                    return false;
                Vector3 p = ray.GetPoint(distance);
                Corners[i] = new float3(p.x, p.y, p.z);
            }
            return true;
        }

        /// <summary>Inside the box (a convex four-sided shape on the ground), looking from above.</summary>
        public static bool Inside(float3 p)
        {
            int sign = 0;
            for (int i = 0; i < 4; i++)
            {
                float2 a = Corners[i].xz;
                float2 b = Corners[(i + 1) % 4].xz;
                float cross = (b.x - a.x) * (p.z - a.y) - (b.y - a.y) * (p.x - a.x);
                int s = cross > 0f ? 1 : cross < 0f ? -1 : 0;
                if (s == 0)
                    continue;
                if (sign == 0)
                    sign = s;
                else if (s != sign)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Every taxi stand, worst first: falling behind (people waiting with no taxi at the stand), then slow
        /// (a long recent wait), then fine; within each, the longest recent wait first.
        /// </summary>
        private void BuildStandRows()
        {
            m_StandRows.Clear();
            foreach (var kv in TaxiStats.Stands)
            {
                TaxiStats.Stand s = kv.Value;
                int wait = (int)math.round(TaxiStats.WaitMinutes(s.AverageWait));
                int status = s.Waiting > 0 && s.TaxisQueued == 0 ? 2 : (wait >= kWaitSlow ? 1 : 0);
                m_StandRows.Add(new StandRow
                {
                    Entity = kv.Key,
                    Name = StandName(kv.Key),
                    Waiting = s.Waiting,
                    TaxisAt = s.TaxisQueued,
                    TaxisComing = s.TaxisComing,
                    WaitMinutes = wait,
                    Status = status,
                });
            }
            m_StandRows.Sort((a, b) =>
            {
                int c = b.Status.CompareTo(a.Status);
                if (c != 0) return c;
                c = b.Waiting.CompareTo(a.Waiting);
                if (c != 0) return c;
                return b.WaitMinutes.CompareTo(a.WaitMinutes);
            });
        }

        private void BuildDepotRows()
        {
            m_DepotRows.Clear();
            foreach (var kv in TaxiStats.Depots)
            {
                TaxiStats.Depot d = kv.Value;
                int free = d.Free;
                int status;
                if (d.Fleet <= 0)
                    status = 2;                                          // not working
                else if (free == 0)
                    status = 2;                                          // every taxi busy: no one free for new work
                else if (free <= System.Math.Max(1, (int)System.Math.Ceiling(d.Fleet * kFewFreeShare)))
                    status = 1;                                          // only a few free
                else
                    status = 0;
                m_DepotRows.Add(new DepotRow
                {
                    Entity = kv.Key,
                    Name = DepotName(kv.Key),
                    CallCentre = d.CallKind,
                    Fleet = d.Fleet,
                    Out = d.Out,
                    Free = free,
                    Stands = TaxiStats.DepotStands.TryGetValue(kv.Key, out var map) ? map.Count : 0,
                    Status = status,
                });
            }
            // Call-centre depots first (like the legend), then worst first, then the busiest.
            m_DepotRows.Sort((a, b) =>
            {
                int c = b.CallCentre.CompareTo(a.CallCentre);
                if (c != 0) return c;
                c = b.Status.CompareTo(a.Status);
                if (c != 0) return c;
                return a.Free.CompareTo(b.Free);
            });
        }

        /// <summary>A depot with this share of its fleet free, or less, has only a few taxis to spare.</summary>
        private const float kFewFreeShare = 0.15f;

        private string DepotName(Unity.Entities.Entity depot)
        {
            if (m_DepotNames.TryGetValue(depot, out string cached))
                return cached;
            string name = null;
            if (m_NameSystem.TryGetCustomName(depot, out string custom) && !string.IsNullOrEmpty(custom))
                name = custom;
            if (name == null)
                name = BuildingName(depot);
            if (string.IsNullOrEmpty(name))
                name = "Taxi depot";
            m_DepotNames[depot] = name;
            return name;
        }

        private void WriteDepotList(IJsonWriter writer)
        {
            writer.ArrayBegin(m_DepotRows.Count);
            foreach (DepotRow r in m_DepotRows)
            {
                writer.TypeBegin("TaxiPlanner.DepotRow");
                writer.PropertyName("entity"); writer.Write(r.Entity);
                writer.PropertyName("name"); writer.Write(r.Name);
                writer.PropertyName("callCentre"); writer.Write(r.CallCentre);
                writer.PropertyName("fleet"); writer.Write(r.Fleet);
                writer.PropertyName("out"); writer.Write(r.Out);
                writer.PropertyName("free"); writer.Write(r.Free);
                writer.PropertyName("stands"); writer.Write(r.Stands);
                writer.PropertyName("status"); writer.Write(r.Status);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        /// <summary>
        /// The stand's own name if the player gave it one, otherwise the street it's on. A stand built into an asset
        /// (a bus terminal, say) sits on the asset's hidden path, whose "name" is an untranslated text key: then it's
        /// named after the building it belongs to.
        /// </summary>
        private string StandName(Unity.Entities.Entity stand)
        {
            if (m_StandNames.TryGetValue(stand, out string cached))
                return cached;
            string name = null;
            if (m_NameSystem.TryGetCustomName(stand, out string custom) && !string.IsNullOrEmpty(custom))
                name = custom;
            Unity.Entities.Entity edge = Unity.Entities.Entity.Null;
            if (name == null && EntityManager.HasComponent<Game.Objects.Attached>(stand))
            {
                edge = EntityManager.GetComponentData<Game.Objects.Attached>(stand).m_Parent;
                if (edge != Unity.Entities.Entity.Null && EntityManager.HasComponent<Game.Net.Aggregated>(edge))
                {
                    Unity.Entities.Entity street = EntityManager.GetComponentData<Game.Net.Aggregated>(edge).m_Aggregate;
                    if (street != Unity.Entities.Entity.Null)
                        name = ReadableName(m_NameSystem.GetRenderedLabelName(street));
                }
            }
            if (name == null)
                name = BuildingName(stand) ?? BuildingName(edge);
            if (string.IsNullOrEmpty(name))
                name = "Taxi stand";
            m_StandNames[stand] = name;
            return name;
        }

        /// <summary>The name of the building an entity belongs to (a few owners up), or null.</summary>
        private string BuildingName(Unity.Entities.Entity entity)
        {
            for (int i = 0; i < 4 && entity != Unity.Entities.Entity.Null && EntityManager.Exists(entity); i++)
            {
                if (EntityManager.HasComponent<Game.Buildings.Building>(entity))
                    return ReadableName(m_NameSystem.GetRenderedLabelName(entity));
                if (!EntityManager.HasComponent<Game.Common.Owner>(entity))
                    break;
                entity = EntityManager.GetComponentData<Game.Common.Owner>(entity).m_Owner;
            }
            return null;
        }

        /// <summary>A name players can read, or null for an untranslated text key like "Assets.NAME[...]".</summary>
        private static string ReadableName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.StartsWith("Assets.") || name.Contains("NAME["))
                return null;
            return name;
        }

        private void WriteStandList(IJsonWriter writer)
        {
            writer.ArrayBegin(m_StandRows.Count);
            foreach (StandRow r in m_StandRows)
            {
                writer.TypeBegin("TaxiPlanner.StandRow");
                writer.PropertyName("entity"); writer.Write(r.Entity);
                writer.PropertyName("name"); writer.Write(r.Name);
                writer.PropertyName("waiting"); writer.Write(r.Waiting);
                writer.PropertyName("taxis"); writer.Write(r.TaxisAt);
                writer.PropertyName("coming"); writer.Write(r.TaxisComing);
                writer.PropertyName("wait"); writer.Write(r.WaitMinutes);
                writer.PropertyName("status"); writer.Write(r.Status);
                writer.TypeEnd();
            }
            writer.ArrayEnd();
        }

        /// <summary>Counts inside the box, or the whole city.</summary>
        private AreaStats Count(bool wholeCity)
        {
            AreaStats st = default;
            float perMinute = TaxiCallsSystem.FramesPerGameMinute;

            foreach (TaxiCallsSystem.Call call in TaxiCallsSystem.Finished)
            {
                if (TaxiCallsSystem.Fade(call) <= 0f || (!wholeCity && !Inside(call.Position)))
                    continue;
                st.Calls++;
                if (call.EverServed)
                {
                    st.Served++;
                    float wait = (call.End - call.Start) / perMinute;
                    st.ServedWaitMinutes += wait;
                    st.LongestServedMinutes = math.max(st.LongestServedMinutes, wait);
                }
                else
                {
                    st.GaveUp++;
                }
            }
            if (st.Served > 0)
                st.ServedWaitMinutes /= st.Served;

            foreach (var kv in TaxiCallsSystem.Waiting)
            {
                if (!wholeCity && !Inside(kv.Value.Position))
                    continue;
                st.WaitingNow++;
                if (kv.Value.TaxiComing)
                    st.ComingNow++;
                else
                    st.NoTaxiNow++;
                st.LongestNowMinutes = math.max(st.LongestNowMinutes, (TaxiCallsSystem.Frame - kv.Value.Start) / perMinute);
            }

            float standWait = 0f;
            foreach (var kv in TaxiStats.Stands)
            {
                if (!wholeCity && !Inside(kv.Value.Position))
                    continue;
                st.Stands++;
                st.StandWaiting += kv.Value.Waiting;
                st.StandTaxis += kv.Value.TaxisQueued;
                standWait += TaxiStats.WaitMinutes(kv.Value.AverageWait);
            }
            if (st.Stands > 0)
                st.StandAvgWaitMinutes = standWait / st.Stands;

            foreach (var kv in TaxiStats.Depots)
            {
                if (!wholeCity && !Inside(kv.Value.Position))
                    continue;
                if (kv.Value.CallKind)
                {
                    st.CallDepots++;
                    st.CallFleet += kv.Value.Fleet;
                    st.CallOut += kv.Value.Out;
                }
                else
                {
                    st.StandDepots++;
                    st.StandFleet += kv.Value.Fleet;
                    st.StandOut += kv.Value.Out;
                }
            }

            float hours = TaxiCallsSystem.CoveredFrames() / perMinute / 60f;
            st.MemoryLabel = hours < 1f ? $"{hours * 60f:0} min" : (math.round(hours) == 1f ? "1 hour" : $"{hours:0} hours");
            return st;
        }

        // Verdict limits (tune with real numbers): share of callers giving up, and average wait of those picked up.
        private const float kGiveUpBad = 0.30f, kGiveUpSlow = 0.15f;
        private const float kWaitBad = 45f, kWaitSlow = 20f;
        private const int kMinCalls = 5;

        /// <summary>0 = good (green), 1 = slow (orange), 2 = poor (red), -1 = too few calls to say.</summary>
        private int Verdict(AreaStats st, out string text)
        {
            if (st.Calls < kMinCalls)
            {
                text = st.Calls == 0 ? "Phone calls: none here yet" : $"Phone calls: only {st.Calls} so far, let the game run a while";
                return -1;
            }
            float gaveUp = (float)st.GaveUp / st.Calls;
            int inTen = (int)math.round(gaveUp * 10f);
            if (gaveUp >= kGiveUpBad || st.ServedWaitMinutes >= kWaitBad)
            {
                text = gaveUp >= kGiveUpBad
                    ? $"Phone calls underserved: about {inTen} in 10 callers give up"
                    : $"Phone calls underserved: callers wait {st.ServedWaitMinutes:0} min on average";
                return 2;
            }
            if (gaveUp >= kGiveUpSlow || st.ServedWaitMinutes >= kWaitSlow)
            {
                text = st.ServedWaitMinutes >= kWaitSlow
                    ? $"Phone calls slow: callers wait {st.ServedWaitMinutes:0} min on average"
                    : $"Phone calls slow: about {inTen} in 10 callers give up";
                return 1;
            }
            text = $"Phone calls well served: {st.Served * 100 / st.Calls}% get a taxi, average wait {st.ServedWaitMinutes:0} min";
            return 0;
        }

        /// <summary>The stands' own verdict (same colors), or -1 when there are no stands in the box.</summary>
        private int StandVerdict(AreaStats st, out string text)
        {
            text = "";
            if (st.Stands == 0)
                return -1;
            string stands = st.Stands == 1 ? "the stand" : "stands";
            bool depotsFull = st.StandFleet > 0 && st.StandOut >= st.StandFleet;
            string full = depotsFull ? "; the stand-only depot here has all its taxis out" : "";
            if (st.StandAvgWaitMinutes >= kWaitBad)
            {
                text = $"Stands underserved: recent waits at {stands} average {st.StandAvgWaitMinutes:0} min{full}";
                return 2;
            }
            if (st.StandAvgWaitMinutes >= kWaitSlow)
            {
                text = $"Stands slow: recent waits at {stands} average {st.StandAvgWaitMinutes:0} min{full}";
                return 1;
            }
            text = $"Stands well served: recent waits average {st.StandAvgWaitMinutes:0} min";
            return 0;
        }

        private void WriteArea(IJsonWriter writer)
        {
            if (!m_PaneOpen)
            {
                writer.WriteNull();
                return;
            }
            WriteStats(writer, m_Stats);
        }

        private void WriteCity(IJsonWriter writer)
        {
            if (!m_CityShown)
            {
                writer.WriteNull();
                return;
            }
            WriteStats(writer, m_CityStats);
        }

        private void WriteStats(IJsonWriter writer, AreaStats st)
        {
            int verdict = Verdict(st, out string verdictText);
            writer.TypeBegin("TaxiPlanner.Area");
            writer.PropertyName("verdict"); writer.Write(verdict);
            writer.PropertyName("verdictText"); writer.Write(verdictText);
            int standVerdict = StandVerdict(st, out string standText);
            writer.PropertyName("standVerdict"); writer.Write(standVerdict);
            writer.PropertyName("standVerdictText"); writer.Write(standText);
            writer.PropertyName("memory"); writer.Write(st.MemoryLabel ?? "");
            writer.PropertyName("calls"); writer.Write(st.Calls);
            writer.PropertyName("served"); writer.Write(st.Served);
            writer.PropertyName("gaveUp"); writer.Write(st.GaveUp);
            writer.PropertyName("servedWait"); writer.Write((int)math.round(st.ServedWaitMinutes));
            writer.PropertyName("longestServed"); writer.Write((int)math.round(st.LongestServedMinutes));
            writer.PropertyName("waitingNow"); writer.Write(st.WaitingNow);
            writer.PropertyName("comingNow"); writer.Write(st.ComingNow);
            writer.PropertyName("noTaxiNow"); writer.Write(st.NoTaxiNow);
            writer.PropertyName("longestNow"); writer.Write((int)math.round(st.LongestNowMinutes));
            writer.PropertyName("stands"); writer.Write(st.Stands);
            writer.PropertyName("standWaiting"); writer.Write(st.StandWaiting);
            writer.PropertyName("standTaxis"); writer.Write(st.StandTaxis);
            writer.PropertyName("standWait"); writer.Write((int)math.round(st.StandAvgWaitMinutes));
            writer.PropertyName("callDepots"); writer.Write(st.CallDepots);
            writer.PropertyName("callFleet"); writer.Write(st.CallFleet);
            writer.PropertyName("callOut"); writer.Write(st.CallOut);
            writer.PropertyName("standDepots"); writer.Write(st.StandDepots);
            writer.PropertyName("standFleet"); writer.Write(st.StandFleet);
            writer.PropertyName("standOut"); writer.Write(st.StandOut);
            writer.TypeEnd();
        }
    }
}
