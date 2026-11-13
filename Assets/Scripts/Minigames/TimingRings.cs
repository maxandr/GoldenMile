using System;

namespace GoldenMile.Minigames
{
    /// <summary>
    /// Rules of the timing-rings minigame.
    /// An arrow runs clockwise round the current ring; the player presses Hit while it is over a
    /// green zone. All zones of a ring hit → the next ring (if any); all rings → won.
    /// A press outside an unhit zone, or running out of laps on a ring, loses. Zones are placed
    /// from the seed, so the same seed always gives the same rings. Angles are degrees clockwise
    /// from the top, 0..360.
    /// </summary>
    public class TimingRings : IMinigame
    {
        public const int RingCount = 1;
        public const int ZonesPerRing = 4;

        public struct Zone
        {
            public float Start;   // degrees, clockwise from the top
            public float Width;   // degrees
            public bool Hit;

            public bool Contains(float angle) => angle >= Start && angle <= Start + Width;
        }

        /// <summary>Arrow speed per ring, degrees per second (outer ring first).</summary>
        public static readonly float[] Speeds = { 90f };
        /// <summary>Zone width per ring, degrees.</summary>
        public static readonly float[] ZoneWidths = { 28f };
        /// <summary>Laps the arrow makes on a ring before the attempt is lost.</summary>
        public const float LapsPerRing = 3f;

        const float FirstZoneFrom = 40f;   // keeps the first zone away from the arrow's start
        const float LastZoneTo = 345f;     // and the last one away from the end of the lap
        const float MinGap = 20f;          // least degrees between two zones of a ring

        readonly Zone[,] zones = new Zone[RingCount, ZonesPerRing];
        float travelled;   // degrees the arrow has run on the current ring

        public int Ring { get; private set; }
        public float Angle => travelled % 360f;
        public MinigameOutcome State { get; private set; } = MinigameOutcome.Playing;
        /// <summary>Laps left on the current ring, LapsPerRing..0.</summary>
        public float LapsLeft => Math.Max(0f, LapsPerRing - travelled / 360f);
        /// <summary>Bumped on every change of a zone, ring or outcome (for redrawing caches).</summary>
        public int Version { get; private set; }

        public TimingRings(int seed)
        {
            var rng = new Random(seed);
            for (int ring = 0; ring < RingCount; ring++)
            {
                // One zone somewhere in each equal sector of the lap, never closer than MinGap.
                float w = ZoneWidths[ring];
                float sector = (LastZoneTo - FirstZoneFrom) / ZonesPerRing;
                float slack = Math.Max(0f, sector - w - MinGap);
                for (int i = 0; i < ZonesPerRing; i++)
                {
                    float start = FirstZoneFrom + i * sector + (float)rng.NextDouble() * slack;
                    zones[ring, i] = new Zone { Start = start, Width = w };
                }
            }
        }

        public Zone GetZone(int ring, int index) => zones[ring, index];

        public void Tick(float deltaTime)
        {
            if (State != MinigameOutcome.Playing) return;
            travelled += Speeds[Ring] * deltaTime;
            if (travelled >= LapsPerRing * 360f) Finish(MinigameOutcome.Lost);
        }

        /// <summary>The player pressed Hit. Returns true if it hit a zone.</summary>
        public bool Press()
        {
            if (State != MinigameOutcome.Playing) return false;
            float angle = Angle;
            for (int i = 0; i < ZonesPerRing; i++)
            {
                if (zones[Ring, i].Hit || !zones[Ring, i].Contains(angle)) continue;
                zones[Ring, i].Hit = true;
                Version++;
                if (RingDone(Ring)) NextRing();
                return true;
            }
            Finish(MinigameOutcome.Lost);
            return false;
        }

        bool RingDone(int ring)
        {
            for (int i = 0; i < ZonesPerRing; i++) if (!zones[ring, i].Hit) return false;
            return true;
        }

        void NextRing()
        {
            if (Ring + 1 >= RingCount) { Finish(MinigameOutcome.Won); return; }
            Ring++;
            travelled = 0f;
        }

        void Finish(MinigameOutcome outcome)
        {
            State = outcome;
            Version++;
        }
    }
}
