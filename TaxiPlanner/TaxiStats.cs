using System.Collections.Generic;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;

namespace TaxiPlanner
{
    /// <summary>
    /// Reads the game's own taxi data, about once a second, into two small tables: one per taxi depot and one per
    /// taxi stand. Read-only: nothing in the simulation is changed and nothing is stored in the save.
    ///
    /// Where the numbers come from (1.6.4f1):
    /// - Depot fleet size: the depot's vehicle capacity (with upgrades) times its efficiency, the way
    ///   TransportDepotAISystem works it out. Taxis out: the depot's own taxis that aren't parked in it.
    /// - Call centre: TransportDepotFlags.HasDispatchCenter, which the game turns off when the depot stops working.
    /// - What a taxi is doing: its TaxiFlags (Transporting, Returning, Dispatched to a caller) and its CurrentRoute
    ///   (a taxi working a stand has the stand there, from the moment it takes the job).
    /// - Stand: WaitingPassengers (people waiting now, and the game's own average wait), and the taxis queued.
    /// </summary>
    public static class TaxiStats
    {
        public struct Depot
        {
            public bool HasCallCentre;   // working dispatch centre (phone calls answered)
            public bool CallCentreBuilt; // the upgrade is there, even if the depot isn't working
            /// <summary>
            /// Which kind of depot it is, for colors, lists and lines: one with the call centre upgrade built counts
            /// as a call-centre depot even while it's switched off or not working (the game clears its working flag
            /// then, which would make it look like a stand-only depot).
            /// </summary>
            public bool CallKind => CallCentreBuilt;
            public int Fleet;            // taxis it can run now
            public int Out;              // taxis out of the depot
            public int Carrying;         // with passengers aboard
            public int ToCaller;         // driving to someone who phoned
            public int AtStands;         // on a stand's queue or driving to a stand
            public int Returning;        // heading back to the depot
            public int Other;            // out, between jobs
            public int IdleAtStands;     // on a stand's queue (or driving to one) where nobody is waiting
            /// <summary>
            /// Taxis free for a new job: parked at the depot, driving home empty, between jobs, or sitting at a stand
            /// with nobody to pick up. Zero means every taxi is carrying someone or on its way to a pickup.
            /// </summary>
            public int Free => System.Math.Max(0, Fleet - Out) + Returning + Other + IdleAtStands;
            public Unity.Mathematics.float3 Position;
            public float Use => Fleet > 0 ? (float)Out / Fleet : (Out > 0 ? 1f : 0f);
        }

        public struct Stand
        {
            public int Waiting;          // people waiting now
            public int AverageWait;      // the game's average, in its own wait units (see WaitMinutes)
            public int TaxisQueued;      // taxis at the stand: boarding, or lined up within 30 m
            public int TaxisComing;      // taxis driving there
            public bool AsksForTaxis;    // TaxiStandFlags.RequireVehicles
            public Unity.Mathematics.float3 Position;
        }

        public static readonly Dictionary<Entity, Depot> Depots = new Dictionary<Entity, Depot>();
        public static readonly Dictionary<Entity, Stand> Stands = new Dictionary<Entity, Stand>();
        /// <summary>For each depot: the stands its taxis are queued at or driving to now, and how many taxis at each.</summary>
        public static readonly Dictionary<Entity, Dictionary<Entity, int>> DepotStands = new Dictionary<Entity, Dictionary<Entity, int>>();

        private static float s_LastRefresh = -100f;
        /// <summary>A taxi assigned to a stand and this close to it is in the stand's line.</summary>
        private const float kInLineMeters = 30f; // about five taxis lined up behind the sign
        private const float kRefreshSeconds = 1f;

        /// <summary>
        /// The game's waiting time (WaitingPassengers.m_AverageWaitingTime) counts in steps of 80 simulation frames
        /// (ResidentAISystem: the cim's timer grows by 1.5 every 16 frames and is turned into wait time at 2/15),
        /// and a day is 262144 frames, so one unit is 80 / 262144 of a day: about 0.44 in-game minutes.
        /// </summary>
        public static float WaitMinutes(int units) => units * 80f * 1440f / 262144f;

        public static EntityQueryDesc DepotQueryDesc => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Buildings.TransportDepot>(), ComponentType.ReadOnly<PrefabRef>() },
            None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Objects.OutsideConnection>() },
        };

        public static EntityQueryDesc StandQueryDesc => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<TaxiStand>() },
            None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
        };

        public static EntityQueryDesc TaxiQueryDesc => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Game.Vehicles.Taxi>() },
            None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
        };

        public static void ForceRefreshNext() => s_LastRefresh = -100f;

        public static void Clear()
        {
            Depots.Clear();
            Stands.Clear();
            DepotStands.Clear();
            s_LastRefresh = -100f;
        }

        /// <summary>Recounts if the tables are older than a second. Main thread.</summary>
        public static void RefreshIfStale(EntityManager em, EntityQuery depotQuery, EntityQuery standQuery, EntityQuery taxiQuery)
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - s_LastRefresh < kRefreshSeconds)
                return;
            s_LastRefresh = now;
            Refresh(em, depotQuery, standQuery, taxiQuery);
        }

        private static void Refresh(EntityManager em, EntityQuery depotQuery, EntityQuery standQuery, EntityQuery taxiQuery)
        {
            Depots.Clear();
            Stands.Clear();
            DepotStands.Clear();

            // Stands first, so the taxi pass can count the ones queued at each.
            using (NativeArray<Entity> stands = standQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity stand in stands)
                {
                    Stand s = default;
                    TaxiStand ts = em.GetComponentData<TaxiStand>(stand);
                    s.AsksForTaxis = (ts.m_Flags & TaxiStandFlags.RequireVehicles) != 0;
                    if (em.HasComponent<Game.Objects.Transform>(stand))
                        s.Position = em.GetComponentData<Game.Objects.Transform>(stand).m_Position;
                    if (em.HasComponent<WaitingPassengers>(stand))
                    {
                        WaitingPassengers wp = em.GetComponentData<WaitingPassengers>(stand);
                        s.Waiting = System.Math.Max(0, wp.m_Count);
                        s.AverageWait = wp.m_AverageWaitingTime;
                    }
                    Stands[stand] = s;
                }
            }

            // Taxi depots in the city (not outside connections).
            using (NativeArray<Entity> depots = depotQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity depot in depots)
                {
                    Entity prefab = em.GetComponentData<PrefabRef>(depot).m_Prefab;
                    if (!em.HasComponent<TransportDepotData>(prefab))
                        continue;
                    TransportDepotData data = em.GetComponentData<TransportDepotData>(prefab);
                    if (data.m_TransportType != TransportType.Taxi)
                        continue;
                    if (em.HasBuffer<InstalledUpgrade>(depot))
                        UpgradeUtils.CombineStats(em, ref data, em.GetBuffer<InstalledUpgrade>(depot, true));

                    float efficiency = 1f;
                    if (em.HasBuffer<Efficiency>(depot))
                    {
                        DynamicBuffer<Efficiency> eff = em.GetBuffer<Efficiency>(depot, true);
                        efficiency = System.Math.Min(EfficiencyOf(eff, false), EfficiencyOf(eff, true));
                    }

                    Game.Buildings.TransportDepot td = em.GetComponentData<Game.Buildings.TransportDepot>(depot);
                    Depot d = default;
                    d.CallCentreBuilt = data.m_DispatchCenter;
                    d.HasCallCentre = (td.m_Flags & TransportDepotFlags.HasDispatchCenter) != 0;
                    d.Fleet = BuildingUtils.GetVehicleCapacity(efficiency, data.m_VehicleCapacity);
                    if (em.HasComponent<Game.Objects.Transform>(depot))
                        d.Position = em.GetComponentData<Game.Objects.Transform>(depot).m_Position;

                    if (em.HasBuffer<OwnedVehicle>(depot))
                    {
                        DynamicBuffer<OwnedVehicle> owned = em.GetBuffer<OwnedVehicle>(depot, true);
                        for (int i = 0; i < owned.Length; i++)
                        {
                            Entity taxi = owned[i].m_Vehicle;
                            if (!em.HasComponent<Game.Vehicles.Taxi>(taxi) || em.HasComponent<ParkedCar>(taxi))
                                continue;
                            d.Out++;
                            switch (Job(em, taxi, out Entity atStand))
                            {
                                case TaxiJob.Carrying: d.Carrying++; break;
                                // Stand-only depots too: vanilla never sends their taxis to phone calls, but Bike Ghosts
                                // sends an idle stand taxi to a caller near the stand, whatever depot it's from.
                                case TaxiJob.ToCaller: d.ToCaller++; break;
                                case TaxiJob.AtStand: case TaxiJob.ToStand:
                                    d.AtStands++;
                                    if (atStand != Entity.Null && Stands.TryGetValue(atStand, out Stand served))
                                    {
                                        if (served.Waiting == 0)
                                            d.IdleAtStands++;
                                        if (!DepotStands.TryGetValue(depot, out Dictionary<Entity, int> map))
                                            DepotStands[depot] = map = new Dictionary<Entity, int>();
                                        map.TryGetValue(atStand, out int n);
                                        map[atStand] = n + 1;
                                    }
                                    break;
                                case TaxiJob.Returning: d.Returning++; break;
                                default: d.Other++; break;
                            }
                        }
                    }
                    Depots[depot] = d;
                }
            }

            // Every taxi on the road (ours and from outside): which stand it is queued at or driving to.
            using (NativeArray<Entity> taxis = taxiQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity taxi in taxis)
                {
                    if (em.HasComponent<ParkedCar>(taxi))
                        continue;
                    TaxiJob job = Job(em, taxi, out Entity stand);
                    if (stand == Entity.Null || !Stands.TryGetValue(stand, out Stand s))
                        continue;
                    if (job == TaxiJob.AtStand)
                        s.TaxisQueued++;
                    else if (job == TaxiJob.ToStand)
                    {
                        // Only the first taxi in a stand's line is "boarding"; the ones lined up behind it are
                        // still driving there as far as the game is concerned. Within 30 m of the stand counts as in line.
                        bool near = em.HasComponent<Game.Objects.Transform>(taxi)
                            && Unity.Mathematics.math.distance(em.GetComponentData<Game.Objects.Transform>(taxi).m_Position.xz, s.Position.xz) <= kInLineMeters;
                        if (near)
                            s.TaxisQueued++;
                        else
                            s.TaxisComing++;
                    }
                    else
                        continue;
                    Stands[stand] = s;
                }
            }
        }

        /// <summary>
        /// BuildingUtils.GetEfficiency / GetImmediateEfficiency, written out (same result): the product of the
        /// building's efficiency factors, or only the immediate ones (disabled, budget).
        /// </summary>
        private static float EfficiencyOf(DynamicBuffer<Efficiency> buffer, bool immediateOnly)
        {
            float product = 1f;
            for (int i = 0; i < buffer.Length; i++)
            {
                Efficiency item = buffer[i];
                if (immediateOnly && !(item.m_Factor <= EfficiencyFactor.Disabled || item.m_Factor == EfficiencyFactor.ServiceBudget))
                    continue;
                product *= System.Math.Max(0f, item.m_Efficiency);
            }
            if (!(product > 0f))
                return 0f;
            return System.Math.Max(0.01f, (float)System.Math.Round(100f * product) / 100f);
        }

        public enum TaxiJob { Other, Carrying, ToCaller, ToStand, AtStand, Returning }

        /// <summary>What a taxi on the road is doing, and the stand it belongs to now, if any.</summary>
        public static TaxiJob Job(EntityManager em, Entity taxi, out Entity stand)
        {
            stand = Entity.Null;
            Game.Vehicles.Taxi t = em.GetComponentData<Game.Vehicles.Taxi>(taxi);
            if ((t.m_State & TaxiFlags.Transporting) != 0)
                return TaxiJob.Carrying;
            if ((t.m_State & TaxiFlags.Returning) != 0)
                return TaxiJob.Returning;

            // Working a stand: the stand is its current route, set as soon as it takes the job (TaxiAISystem
            // SelectDispatch). Boarding = parked at the stand waiting for passengers; otherwise still driving there.
            if (em.HasComponent<CurrentRoute>(taxi))
            {
                Entity route = em.GetComponentData<CurrentRoute>(taxi).m_Route;
                if (route != Entity.Null && em.HasComponent<TaxiStand>(route))
                {
                    stand = route;
                    return (t.m_State & TaxiFlags.Boarding) != 0 ? TaxiJob.AtStand : TaxiJob.ToStand;
                }
            }

            // Answering a phone call: Dispatched while driving to the caller, Arriving when close.
            // (Taxi.m_TargetRequest is the taxi's own "looking for work" request, not its job.)
            if ((t.m_State & (TaxiFlags.Dispatched | TaxiFlags.Arriving | TaxiFlags.Boarding)) != 0)
                return TaxiJob.ToCaller;
            return TaxiJob.Other;
        }
    }
}
