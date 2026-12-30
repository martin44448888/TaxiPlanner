using System.Collections.Generic;
using Unity.Mathematics;

namespace TaxiPlanner
{
    /// <summary>
    /// Finds piles of phone-call dots with no taxi stand nearby: places where a stand would likely catch people
    /// who now phone for a taxi. Worked out from the dots in TaxiCallsSystem and the stands in TaxiStats, about
    /// once a second while the view is open.
    /// </summary>
    public static class TaxiSuggest
    {
        public struct Spot
        {
            public float3 Position;      // middle of where the callers stood
            public int Calls;            // dots in the pile (waiting now, and fading ones)
            public int NoTaxi;           // of those, people no taxi was ever sent to
            public float AverageWaitMinutes;
            public bool HasStand;        // a stand within reach of the line (kLineMeters)
            public float3 StandPosition; // nearest stand
            public float StandMeters;    // distance to it
        }

        private const float kCell = 150f;          // grid used to find piles
        private const float kMinWeight = 12f;      // dots needed (faded ones count less) to suggest a stand
        public const float NearStandMeters = 300f; // a stand closer than this: no suggestion
        public const float LineMeters = 2000f;     // draw the line to the nearest stand up to this far
        public const float RingDiameter = 60f;

        public static readonly List<Spot> Spots = new List<Spot>();
        private static float s_LastRefresh = -100f;

        private struct Cell
        {
            public float Weight;
            public float3 WeightedPos;
            public int Calls;
            public int NoTaxi;
            public float WaitFrames;
        }

        private static readonly Dictionary<int2, Cell> s_Cells = new Dictionary<int2, Cell>();

        public static void Clear()
        {
            Spots.Clear();
            s_LastRefresh = -100f;
        }

        public static void RefreshIfStale()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - s_LastRefresh < 1f)
                return;
            s_LastRefresh = now;

            s_Cells.Clear();
            foreach (var kv in TaxiCallsSystem.Waiting)
                Add(kv.Value);
            foreach (TaxiCallsSystem.Call call in TaxiCallsSystem.Finished)
                Add(call);

            Spots.Clear();
            foreach (var kv in s_Cells)
            {
                // The pile is this cell and its neighbours; suggest once per pile, at the cell holding the most.
                Cell block = Block(kv.Key, out bool isPeak);
                if (!isPeak || block.Weight < kMinWeight)
                    continue;
                float3 centre = block.WeightedPos / block.Weight;

                float best = float.MaxValue;
                float3 bestPos = default;
                foreach (var st in TaxiStats.Stands)
                {
                    float d = math.distance(st.Value.Position.xz, centre.xz);
                    if (d < best)
                    {
                        best = d;
                        bestPos = st.Value.Position;
                    }
                }
                if (best < NearStandMeters)
                    continue;

                Spots.Add(new Spot
                {
                    Position = centre,
                    Calls = block.Calls,
                    NoTaxi = block.NoTaxi,
                    AverageWaitMinutes = block.Calls > 0 ? block.WaitFrames / block.Calls / TaxiCallsSystem.FramesPerGameMinute : 0f,
                    HasStand = best <= LineMeters,
                    StandPosition = bestPos,
                    StandMeters = best,
                });
            }

            // One ring per pile: drop a spot close to a busier one.
            Spots.Sort((a, b) => b.Calls.CompareTo(a.Calls));
            for (int i = Spots.Count - 1; i > 0; i--)
            {
                for (int j = 0; j < i; j++)
                {
                    if (math.distance(Spots[i].Position.xz, Spots[j].Position.xz) < NearStandMeters)
                    {
                        Spots.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        private static void Add(in TaxiCallsSystem.Call call)
        {
            float w = TaxiCallsSystem.Fade(call);
            if (w <= 0f)
                return;
            int2 key = (int2)math.floor(call.Position.xz / kCell);
            s_Cells.TryGetValue(key, out Cell c);
            c.Weight += w;
            c.WeightedPos += call.Position * w;
            c.Calls++;
            if (!call.EverServed)
                c.NoTaxi++;
            uint end = call.End != 0 ? call.End : TaxiCallsSystem.Frame;
            c.WaitFrames += end - call.Start;
            s_Cells[key] = c;
        }

        /// <summary>The 3x3 block around a cell, and whether this cell holds the most of any cell in it.</summary>
        private static Cell Block(int2 key, out bool isPeak)
        {
            Cell sum = default;
            float mine = s_Cells[key].Weight;
            isPeak = true;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    int2 k = key + new int2(dx, dy);
                    if (!s_Cells.TryGetValue(k, out Cell c))
                        continue;
                    sum.Weight += c.Weight;
                    sum.WeightedPos += c.WeightedPos;
                    sum.Calls += c.Calls;
                    sum.NoTaxi += c.NoTaxi;
                    sum.WaitFrames += c.WaitFrames;
                    // Ties go to the lower key, so one pile never gets two rings side by side.
                    if (!k.Equals(key) && (c.Weight > mine || (c.Weight == mine && (k.x < key.x || (k.x == key.x && k.y < key.y)))))
                        isPeak = false;
                }
            }
            return sum;
        }
    }
}
