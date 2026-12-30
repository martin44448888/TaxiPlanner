using System.Collections.Generic;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine.Scripting;
using Color = Game.Objects.Color;

namespace TaxiPlanner
{
    /// <summary>
    /// While the Taxi Planner info view is open: reads the taxi numbers about once a second (TaxiStats) and puts
    /// the colors on depots and stands every frame right after the game's own ObjectColorSystem, so ours are
    /// what gets rendered. Read-only for the simulation, like the rest of the mod.
    /// </summary>
    public partial class TaxiColorSystem : GameSystemBase
    {
        private const float kRefreshSeconds = 1f;

        private ToolSystem m_ToolSystem;
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_DepotQuery;
        private EntityQuery m_StandQuery;
        private EntityQuery m_TaxiQuery;
        private EntityQuery m_StandColorQuery;
        private EntityQuery m_TaxiColorQuery;
        private EntityQuery m_BuildingQuery;
        private EntityQuery m_ExtensionQuery;
        private EntityQuery m_SubObjectQuery;

        private NativeParallelHashMap<Entity, Color> m_Colors;
        // Depots without the call centre upgrade, for painting their taxis turquoise (filled from TaxiStats).
        private NativeParallelHashSet<Entity> m_StandOnlyDepots;
        private bool m_HasColors;
        private JobHandle m_ApplyHandle;
        private float m_LastRefresh = -100f;
        private byte m_CallIndex = 255, m_StandDepotIndex = 255, m_StandIndex = 255;
        private bool m_WasOpen;
        // Short-term memory of the ticked rows, reset whenever a city is loaded.
        private int m_RestoreFrames;
        private bool m_RestoreCall, m_RestoreStandDepot, m_RestoreStand, m_RestoreCalls, m_RestoreSuggest, m_RestoreTaxis, m_RestoreStandTaxis, m_RestoreMarkers;
        private int m_SessionCall = -1, m_SessionStandDepot = -1, m_SessionStand = -1, m_SessionCalls = -1, m_SessionSuggest = -1, m_SessionTaxis = -1, m_SessionStandTaxis = -1, m_SessionMarkers = -1;

        /// <summary>The "Taxi stands" row is ticked (for the halos).</summary>
        public static bool StandsShown { get; private set; }
        /// <summary>The "Phone calls" row is ticked (for the dots).</summary>
        public static bool CallsShown { get; private set; }
        /// <summary>The "Suggested stand spots" row is ticked (off by default).</summary>
        public static bool SuggestShown { get; private set; }

        // When the city was last checked for a taxi depot.
        private float m_LastLockCheck = -100f;

        private bool m_MenuPlaced;
        private int m_PlaceAgainIn = -1;

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Colors = new NativeParallelHashMap<Entity, Color>(1024, Allocator.Persistent);
            m_StandOnlyDepots = new NativeParallelHashSet<Entity>(64, Allocator.Persistent);
            m_DepotQuery = GetEntityQuery(TaxiStats.DepotQueryDesc);
            m_StandQuery = GetEntityQuery(TaxiStats.StandQueryDesc);
            m_TaxiQuery = GetEntityQuery(TaxiStats.TaxiQueryDesc);
            // Taxi stands are small objects on the road (the sign), colored like the game colors transit stops.
            m_TaxiColorQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Vehicles.Taxi>(), ComponentType.ReadWrite<Color>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Hidden>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_StandColorQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Routes.TaxiStand>(), ComponentType.ReadWrite<Color>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Hidden>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_BuildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadWrite<Color>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Hidden>(), ComponentType.ReadOnly<Deleted>(),
                },
            });
            m_ExtensionQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadWrite<Color>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Hidden>(), ComponentType.ReadOnly<Deleted>() },
            });
            m_SubObjectQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadWrite<Color>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Hidden>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Vehicles.Vehicle>(),
                    ComponentType.ReadOnly<Game.Creatures.Creature>(), ComponentType.ReadOnly<Building>(),
                    ComponentType.ReadOnly<Game.Objects.UtilityObject>(), ComponentType.ReadOnly<Game.Objects.Tree>(),
                },
            });
        }

        [Preserve]
        protected override void OnDestroy()
        {
            m_ApplyHandle.Complete();
            if (m_Colors.IsCreated)
                m_Colors.Dispose();
            if (m_StandOnlyDepots.IsCreated)
                m_StandOnlyDepots.Dispose();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            TaxiStats.Clear();
            m_SessionCall = m_SessionStandDepot = m_SessionStand = m_SessionCalls = m_SessionSuggest = m_SessionTaxis = m_SessionStandTaxis = m_SessionMarkers = -1;
            m_LastLockCheck = -100f;
            TaxiSuggest.Clear();
            if (m_MenuPlaced)
                return;
            m_MenuPlaced = true;
            TaxiInfoview.PlaceInMenu(World.GetOrCreateSystemManaged<InfoviewInitializeSystem>().infoviews);
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            // The author's other info views place themselves when loading completes too (Honest Demand Bars
            // 45 frames later), and don't know this view; line everything up again after them.
            m_PlaceAgainIn = 90;
        }

        [Preserve]
        protected override void OnUpdate()
        {
            if (m_PlaceAgainIn >= 0 && m_PlaceAgainIn-- == 0)
            {
                if (TaxiInfoview.PlaceInMenu(World.GetOrCreateSystemManaged<InfoviewInitializeSystem>().infoviews))
                    RefreshInfoviewMenu();
            }

            if (TaxiInfoview.Infoview != null && m_ToolSystem.activeInfoview == TaxiInfoview.Infoview)
                UpdateDepotCheck();

            if (TaxiInfoview.Infoview == null || m_ToolSystem.activeInfoview != TaxiInfoview.Infoview || TaxiInfoview.CallDepotMode == null)
            {
                m_LastRefresh = -100f;
                m_WasOpen = false;
                StandsShown = false;
                CallsShown = false;
                SuggestShown = false;
                return;
            }

            // Opening an info view switches all its rows on: restore what the player had ticked this session.
            if (!m_WasOpen)
            {
                m_WasOpen = true;
                m_LastRefresh = -100f;
                TaxiStats.ForceRefreshNext();
                // The game switches all rows on as the view opens, sometimes a frame after this runs: keep putting
                // back what the player had ticked for a few frames.
                m_RestoreFrames = 5;
                m_RestoreCall = m_SessionCall != 0;
                m_RestoreStandDepot = m_SessionStandDepot != 0;
                m_RestoreStand = m_SessionStand != 0;
                m_RestoreCalls = m_SessionCalls != 0;
                m_RestoreSuggest = m_SessionSuggest == 1; // off until the player ticks it
                m_RestoreTaxis = m_SessionTaxis != 0;     // on unless the player unticks it
                m_RestoreStandTaxis = m_SessionStandTaxis != 0;
                m_RestoreMarkers = m_SessionMarkers != 0;
            }
            if (m_RestoreFrames > 0)
            {
                m_RestoreFrames--;
                SetActive(TaxiInfoview.CallDepotMode, m_RestoreCall, TaxiInfoview.CallDepotModePriority);
                SetActive(TaxiInfoview.StandDepotMode, m_RestoreStandDepot, TaxiInfoview.StandDepotModePriority);
                SetActive(TaxiInfoview.StandMode, m_RestoreStand, TaxiInfoview.StandModePriority);
                SetActive(TaxiInfoview.CallsMode, m_RestoreCalls, TaxiInfoview.CallsModePriority);
                SetActive(TaxiInfoview.SuggestMode, m_RestoreSuggest, TaxiInfoview.SuggestModePriority);
                SetActive(TaxiInfoview.TaxisMode, m_RestoreTaxis, TaxiInfoview.TaxisModePriority);
                SetActive(TaxiInfoview.StandTaxisMode, m_RestoreStandTaxis, TaxiInfoview.StandTaxisModePriority);
                SetActive(TaxiInfoview.MarkersMode, m_RestoreMarkers, TaxiInfoview.MarkersModePriority);
            }

            bool callOn = TryGetActive(TaxiInfoview.CallDepotMode, out InfomodeActive callActive);
            bool standDepotOn = TryGetActive(TaxiInfoview.StandDepotMode, out InfomodeActive standDepotActive);
            bool standOn = TryGetActive(TaxiInfoview.StandMode, out InfomodeActive standActive);
            m_SessionCall = callOn ? 1 : 0;
            m_SessionStandDepot = standDepotOn ? 1 : 0;
            m_SessionStand = standOn ? 1 : 0;
            StandsShown = standOn;
            bool callsOn = TryGetActive(TaxiInfoview.CallsMode, out _);
            m_SessionCalls = callsOn ? 1 : 0;
            CallsShown = callsOn;
            bool suggestOn = TryGetActive(TaxiInfoview.SuggestMode, out _);
            m_SessionSuggest = suggestOn ? 1 : 0;
            SuggestShown = suggestOn;
            bool taxisOn = TryGetActive(TaxiInfoview.TaxisMode, out InfomodeActive taxisActive);
            m_SessionTaxis = taxisOn ? 1 : 0;
            bool standTaxisOn = TryGetActive(TaxiInfoview.StandTaxisMode, out InfomodeActive standTaxisActive);
            m_SessionStandTaxis = standTaxisOn ? 1 : 0;
            m_SessionMarkers = TryGetActive(TaxiInfoview.MarkersMode, out _) ? 1 : 0;
            byte callIndex = callOn ? (byte)callActive.m_Index : (byte)255;
            byte standDepotIndex = standDepotOn ? (byte)standDepotActive.m_Index : (byte)255;
            byte standIndex = standOn ? (byte)standActive.m_Index : (byte)255;

            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - m_LastRefresh >= kRefreshSeconds || callIndex != m_CallIndex || standDepotIndex != m_StandDepotIndex || standIndex != m_StandIndex)
            {
                m_LastRefresh = now;
                m_CallIndex = callIndex;
                m_StandDepotIndex = standDepotIndex;
                m_StandIndex = standIndex;
                Refresh(callOn, standDepotOn, standOn);
            }
            if (m_HasColors && (callOn || standDepotOn || standOn))
                ScheduleApply();
            // Taxis on the road: painted every frame (they move, appear and leave). Yellow, and taxis from
            // stand-only depots turquoise when that row is ticked too.
            if (taxisOn || standTaxisOn)
            {
                m_ApplyHandle.Complete(); // the last paint job reads the set
                m_StandOnlyDepots.Clear();
                foreach (var kv in TaxiStats.Depots)
                    if (!kv.Value.CallKind)
                        m_StandOnlyDepots.Add(kv.Key);
                Dependency = new PaintTaxisJob
                {
                    m_ColorType = GetComponentTypeHandle<Color>(false),
                    m_TaxiType = GetComponentTypeHandle<Game.Vehicles.Taxi>(true),
                    m_OwnerType = GetComponentTypeHandle<Owner>(true),
                    m_StandOnlyDepots = m_StandOnlyDepots,
                    m_Yellow = new Color((byte)taxisActive.m_Index, 255),
                    m_Turquoise = new Color((byte)standTaxisActive.m_Index, 255),
                    m_PaintYellow = taxisOn,
                    m_PaintTurquoise = standTaxisOn,
                }.ScheduleParallel(m_TaxiColorQuery, Dependency);
                m_ApplyHandle = Dependency;
            }
        }

        /// <summary>True once the city has a taxi depot of its own (checked every couple of seconds).</summary>
        public static bool HasDepot { get; private set; } = true;

        /// <summary>Every couple of seconds: is there a taxi depot in the city? (For the "build a depot" note.)</summary>
        private void UpdateDepotCheck()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - m_LastLockCheck < 2f)
                return;
            m_LastLockCheck = now;

            bool hasDepot = false;
            using (NativeArray<Entity> depots = m_DepotQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity depot in depots)
                {
                    Entity prefab = EntityManager.GetComponentData<PrefabRef>(depot).m_Prefab;
                    if (EntityManager.HasComponent<TransportDepotData>(prefab)
                        && EntityManager.GetComponentData<TransportDepotData>(prefab).m_TransportType == TransportType.Taxi)
                    {
                        hasDepot = true;
                        break;
                    }
                }
            }
            HasDepot = hasDepot;
        }

        private bool TryGetActive(InfomodePrefab mode, out InfomodeActive active)
        {
            active = default;
            if (mode == null)
                return false;
            Entity entity = m_PrefabSystem.GetEntity(mode);
            if (!EntityManager.HasComponent<InfomodeActive>(entity))
                return false;
            active = EntityManager.GetComponentData<InfomodeActive>(entity);
            return true;
        }

        private void SetActive(InfomodePrefab mode, bool on, int priority)
        {
            if (mode != null && TryGetActive(mode, out _) != on)
                m_ToolSystem.SetInfomodeActive(mode, on, priority);
        }

        /// <summary>Recounts depots and stands and works out their colors. Main thread, once a second, only while the view is open.</summary>
        private void Refresh(bool callOn, bool standDepotOn, bool standOn)
        {
            m_ApplyHandle.Complete(); // the copy jobs read the table
            m_Colors.Clear();
            TaxiStats.RefreshIfStale(EntityManager, m_DepotQuery, m_StandQuery, m_TaxiQuery);

            foreach (var kv in TaxiStats.Depots)
            {
                bool call = kv.Value.CallKind;
                if (call ? !callOn : !standDepotOn)
                    continue;
                byte value = (byte)math.clamp((int)math.round(kv.Value.Use * 255f), 0, 255);
                m_Colors.TryAdd(kv.Key, new Color(call ? m_CallIndex : m_StandDepotIndex, value));
            }
            if (standOn)
            {
                foreach (var kv in TaxiStats.Stands)
                {
                    float minutes = TaxiStats.WaitMinutes(kv.Value.AverageWait);
                    byte value = (byte)math.clamp((int)math.round(minutes / TaxiInfoview.LongWaitMinutes * 255f), 0, 255);
                    m_Colors.TryAdd(kv.Key, new Color(m_StandIndex, value));
                }
            }
            m_HasColors = true;
        }

        /// <summary>Puts the cached colors on buildings, then on their extensions and sub-objects.</summary>
        private void ScheduleApply()
        {
            JobHandle handle = new ApplyJob
            {
                m_EntityType = GetEntityTypeHandle(),
                m_ColorType = GetComponentTypeHandle<Color>(false),
                m_Cached = m_Colors,
            }.ScheduleParallel(m_BuildingQuery, Dependency);
            handle = new ApplyJob
            {
                m_EntityType = GetEntityTypeHandle(),
                m_ColorType = GetComponentTypeHandle<Color>(false),
                m_Cached = m_Colors,
            }.ScheduleParallel(m_StandColorQuery, handle);

            CopyOwnerColorJob extensionsJob = new CopyOwnerColorJob
            {
                m_EntityType = GetEntityTypeHandle(),
                m_OwnerType = GetComponentTypeHandle<Owner>(true),
                m_OwnerData = GetComponentLookup<Owner>(true),
                m_BuildingData = GetComponentLookup<Building>(true),
                m_VehicleData = GetComponentLookup<Game.Vehicles.Vehicle>(true),
                m_Cached = m_Colors,
                m_ColorData = GetComponentLookup<Color>(false),
                m_StopAtBuilding = false,
            };
            handle = extensionsJob.ScheduleParallel(m_ExtensionQuery, handle);
            CopyOwnerColorJob subObjectsJob = extensionsJob;
            subObjectsJob.m_StopAtBuilding = true;
            Dependency = subObjectsJob.ScheduleParallel(m_SubObjectQuery, handle);
            m_ApplyHandle = Dependency;
        }

        /// <summary>Asks the game to send the info view list to the menu again (as Education Planner does).</summary>
        private void RefreshInfoviewMenu()
        {
            try
            {
                Game.UI.InGame.InfoviewsUISystem ui = World.GetExistingSystemManaged<Game.UI.InGame.InfoviewsUISystem>();
                System.Reflection.FieldInfo field = typeof(Game.UI.InGame.InfoviewsUISystem)
                    .GetField("m_Infoviews", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (ui != null && field != null && field.GetValue(ui) is Colossal.UI.Binding.RawValueBinding binding)
                    binding.Update();
            }
            catch (System.Exception e)
            {
                Mod.log.Warn($"Could not refresh the info view menu: {e.Message}");
            }
        }

        /// <summary>
        /// Paints taxis: turquoise for taxis from a stand-only depot (one without the call centre upgrade, the same
        /// test as everywhere else in the mod) when that row is ticked, yellow for the rest when the taxis row is ticked.
        /// Taxis from outside the city count as yellow.
        /// </summary>
        [BurstCompile]
        private struct PaintTaxisJob : IJobChunk
        {
            public ComponentTypeHandle<Color> m_ColorType;
            [ReadOnly] public ComponentTypeHandle<Game.Vehicles.Taxi> m_TaxiType;
            [ReadOnly] public ComponentTypeHandle<Owner> m_OwnerType;
            [ReadOnly] public NativeParallelHashSet<Entity> m_StandOnlyDepots;
            public Color m_Yellow;
            public Color m_Turquoise;
            public bool m_PaintYellow;
            public bool m_PaintTurquoise;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Color> colors = chunk.GetNativeArray(ref m_ColorType);
                NativeArray<Game.Vehicles.Taxi> taxis = chunk.GetNativeArray(ref m_TaxiType);
                NativeArray<Owner> owners = chunk.GetNativeArray(ref m_OwnerType);
                for (int i = 0; i < colors.Length; i++)
                {
                    bool standOnly = false;
                    if (owners.Length != 0 && (taxis[i].m_State & Game.Vehicles.TaxiFlags.FromOutside) == 0)
                        standOnly = m_StandOnlyDepots.Contains(owners[i].m_Owner);
                    Color c;
                    if (standOnly && m_PaintTurquoise)
                        c = m_Turquoise;
                    else if (m_PaintYellow)
                        c = m_Yellow;
                    else
                        continue;
                    c.m_SubColor = colors[i].m_SubColor;
                    colors[i] = c;
                }
            }
        }

        [BurstCompile]
        private struct ApplyJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            public ComponentTypeHandle<Color> m_ColorType;
            [ReadOnly] public NativeParallelHashMap<Entity, Color> m_Cached;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Color> colors = chunk.GetNativeArray(ref m_ColorType);
                for (int i = 0; i < entities.Length; i++)
                {
                    if (m_Cached.TryGetValue(entities[i], out Color color))
                    {
                        color.m_SubColor = colors[i].m_SubColor;
                        colors[i] = color;
                    }
                }
            }
        }

        /// <summary>Gives extensions and sub-objects their building's new color, as ObjectColorSystem does.</summary>
        [BurstCompile]
        private struct CopyOwnerColorJob : IJobChunk
        {
            [ReadOnly] public EntityTypeHandle m_EntityType;
            [ReadOnly] public ComponentTypeHandle<Owner> m_OwnerType;
            [ReadOnly] public ComponentLookup<Owner> m_OwnerData;
            [ReadOnly] public ComponentLookup<Building> m_BuildingData;
            [ReadOnly] public ComponentLookup<Game.Vehicles.Vehicle> m_VehicleData;
            [ReadOnly] public NativeParallelHashMap<Entity, Color> m_Cached;
            [NativeDisableParallelForRestriction] public ComponentLookup<Color> m_ColorData;
            public bool m_StopAtBuilding;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
            {
                NativeArray<Entity> entities = chunk.GetNativeArray(m_EntityType);
                NativeArray<Owner> owners = chunk.GetNativeArray(ref m_OwnerType);
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity owner = owners[i].m_Owner;
                    // A part of a taxi stand (stands aren't buildings) takes the stand's color.
                    if (!m_BuildingData.HasComponent(owner) && m_Cached.TryGetValue(owner, out Color standColor))
                    {
                        standColor.m_SubColor = m_ColorData[entities[i]].m_SubColor;
                        m_ColorData[entities[i]] = standColor;
                        continue;
                    }
                    while (m_OwnerData.HasComponent(owner)
                           && !(m_StopAtBuilding && m_BuildingData.HasComponent(owner))
                           && !m_VehicleData.HasComponent(owner))
                    {
                        owner = m_OwnerData[owner].m_Owner;
                    }
                    // Any building owner, as the game's ObjectColorSystem does: a part whose nearest building is a
                    // sub-building (not in our table) takes the sub-building's color, which it got just before.
                    if (m_BuildingData.HasComponent(owner) && m_ColorData.HasComponent(owner))
                        m_ColorData[entities[i]] = m_ColorData[owner];
                }
            }
        }
    }
}
