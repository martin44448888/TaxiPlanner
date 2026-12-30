using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Creatures;
using Game.Pathfind;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.Scripting;

namespace TaxiPlanner
{
    /// <summary>
    /// The mod's memory of phone calls for a taxi. About every in-game minute it looks for people standing at the
    /// curb waiting for a taxi they phoned for (the game's own test, as in ResidentAISystem: their lane has the
    /// ParkingSpace and Taxi flags) and keeps a dot where each of them waited. A dot stays solid while the person
    /// waits, red with no taxi on its way, white once one is coming. When they're gone (picked up, or gave up),
    /// the dot stays behind and fades out over a few in-game hours, so busy spots build up into a cluster.
    ///
    /// Read-only: nothing in the game is changed. The memory is not saved: it starts empty when a city loads.
    /// </summary>
    public partial class TaxiCallsSystem : GameSystemBase
    {
        public struct Call
        {
            public float3 Position;
            public uint Start;      // simulation frame they started waiting
            public uint End;        // frame they were gone; 0 while still waiting
            public bool TaxiComing; // a taxi has been sent to them (last we saw)
            public bool EverServed; // a taxi was sent to them at some point
        }

        public const float FramesPerGameMinute = TimeSystem.kTicksPerDay / (24f * 60f);
        /// <summary>How long a finished call's dot takes to fade out completely.</summary>
        public const float FadeHours = 6f;
        /// <summary>A caller still without a taxi after this long (in-game minutes) shows red instead of orange.</summary>
        public const float NoTaxiAlarmMinutes = 10f;
        public static uint FadeFrames => (uint)(FadeHours * 60f * FramesPerGameMinute);
        private const uint kEveryFrames = 128;        // about 0.7 in-game minutes
        public const int MaxFinished = 20000;       // oldest finished calls are dropped beyond this (a big city makes 4,000+ in 6 hours)

        /// <summary>Waiting now, by person.</summary>
        public static readonly Dictionary<Entity, Call> Waiting = new Dictionary<Entity, Call>();
        /// <summary>Finished calls, oldest first.</summary>
        public static readonly List<Call> Finished = new List<Call>();
        /// <summary>The simulation frame of the last look.</summary>
        public static uint Frame { get; private set; }
        /// <summary>Frame when the memory started (city loaded), for "in the last N hours".</summary>
        public static uint MemoryStart { get; private set; }

        private SimulationSystem m_SimulationSystem;
        private EntityQuery m_Query;
        private uint m_LastFrame;
        private readonly HashSet<Entity> m_Seen = new HashSet<Entity>();
        private readonly List<Entity> m_Gone = new List<Entity>();

        [Preserve]
        protected override void OnCreate()
        {
            base.OnCreate();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Query = GetEntityQuery(
                ComponentType.ReadOnly<RideNeeder>(),
                ComponentType.ReadOnly<Game.Creatures.Resident>(),
                ComponentType.ReadOnly<HumanCurrentLane>(),
                ComponentType.ReadOnly<Game.Objects.Transform>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
        }

        protected override void OnGamePreload(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            Waiting.Clear();
            Finished.Clear();
            m_LastFrame = 0;
            MemoryStart = 0;
        }

        [Preserve]
        protected override void OnUpdate()
        {
            uint frame = m_SimulationSystem.frameIndex;
            if (m_LastFrame != 0 && frame - m_LastFrame < kEveryFrames)
                return;
            m_LastFrame = frame;
            Frame = frame;
            if (MemoryStart == 0)
                MemoryStart = frame;

            EntityManager em = EntityManager;
            m_Seen.Clear();
            using (NativeArray<Entity> people = m_Query.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity p in people)
                {
                    HumanCurrentLane lane = em.GetComponentData<HumanCurrentLane>(p);
                    if ((lane.m_Flags & (CreatureLaneFlags.ParkingSpace | CreatureLaneFlags.Taxi)) != (CreatureLaneFlags.ParkingSpace | CreatureLaneFlags.Taxi))
                        continue;
                    m_Seen.Add(p);

                    Entity request = em.GetComponentData<RideNeeder>(p).m_RideRequest;
                    bool coming = request != Entity.Null && em.Exists(request) && em.HasComponent<Dispatched>(request);
                    if (!Waiting.TryGetValue(p, out Call call))
                    {
                        call = new Call
                        {
                            Position = em.GetComponentData<Game.Objects.Transform>(p).m_Position,
                            Start = frame,
                        };
                    }
                    call.TaxiComing = coming;
                    call.EverServed |= coming;
                    Waiting[p] = call;
                }
            }

            // Gone since the last look: picked up, or gave up and found another way.
            m_Gone.Clear();
            foreach (var kv in Waiting)
            {
                if (!m_Seen.Contains(kv.Key))
                    m_Gone.Add(kv.Key);
            }
            foreach (Entity p in m_Gone)
            {
                Call call = Waiting[p];
                call.End = frame;
                Finished.Add(call);
                Waiting.Remove(p);
            }

            // Forget dots that have faded out, and the oldest beyond the cap.
            uint fade = FadeFrames;
            int drop = 0;
            while (drop < Finished.Count && frame - Finished[drop].End > fade)
                drop++;
            drop = math.max(drop, Finished.Count - MaxFinished);
            if (drop > 0)
                Finished.RemoveRange(0, drop);
        }

        /// <summary>
        /// How far back (in frames) the kept calls reach: the memory window, or less when a very busy city has filled
        /// the cap and the oldest calls were dropped early.
        /// </summary>
        public static uint CoveredFrames()
        {
            uint covered = math.min(Frame - MemoryStart, FadeFrames);
            if (Finished.Count >= MaxFinished && Finished.Count > 0)
                covered = math.min(covered, Frame - Finished[0].End);
            return covered;
        }

        /// <summary>How visible a finished call's dot still is: 1 just after, 0 when faded out.</summary>
        public static float Fade(in Call call)
        {
            if (call.End == 0)
                return 1f;
            return math.saturate(1f - (float)(Frame - call.End) / FadeFrames);
        }
    }
}
