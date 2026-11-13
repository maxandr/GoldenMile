using System;
using System.Collections.Generic;

namespace GoldenMile.Minigames
{
    /// <summary>
    /// Rules of the dredge minigame: a ring of two lanes (0 = outer, 1 = inner) with obstacles turns
    /// under a fixed grab marker at the top. The marker rides one lane; Hit switches it to the other.
    /// Progress fills over <see cref="Duration"/> seconds; running into an obstacle knocks progress
    /// back by <see cref="HitPenalty"/> and gives <see cref="Grace"/> seconds before the next knock.
    /// Full progress → won; <see cref="MaxHits"/> knocks → lost.
    /// <para>
    /// Always passable: obstacles follow one another round the ring with a stretch of at least
    /// <see cref="MinGap"/> where both lanes are clear between any two, so at every angle at least one
    /// lane is open and even at <see cref="EndSpeed"/> there is ≥ 0.27 s to switch. Obstacles come
    /// from the seed; angles are degrees clockwise from the top in ring space, 0..360.
    /// </para>
    /// </summary>
    public class DredgeRing : IMinigame
    {
        public const int LaneCount = 2;
        public const float Duration = 12f;            // seconds of clean dredging to win
        public const float StartSpeed = 85f;          // ring speed at no progress, degrees per second
        public const float EndSpeed = 130f;           // ring speed at full progress
        public const float MinObstacle = 20f, MaxObstacle = 45f;   // obstacle width range, degrees
        public const float MinGap = 35f, MaxGap = 65f;             // clear stretch between obstacles
        public const float StartClearTime = 0.5f;     // seconds before the first obstacle reaches the marker
        public const float SpinUpTime = 1f;           // seconds the ring takes to speed up from rest at the start
        public const float HitPenalty = 0.15f;        // progress lost per knock
        public const float Grace = 0.8f;              // seconds without knocks after one
        public const int MaxHits = 3;

        public struct Obstacle
        {
            public int Lane;
            public float Start;   // degrees, ring space
            public float Width;   // degrees

            public bool Contains(float angle) => Wrap(angle - Start) < Width;
        }

        readonly List<Obstacle> obstacles = new();

        public MinigameOutcome State { get; private set; } = MinigameOutcome.Playing;
        public int Version { get; private set; }
        /// <summary>Degrees the ring has turned clockwise; a ring angle a shows at screen angle a + Rotation.</summary>
        public float Rotation { get; private set; }
        /// <summary>The lane the marker rides, 0 = outer, 1 = inner.</summary>
        public int Lane { get; private set; }
        /// <summary>0..1; won at 1.</summary>
        public float Progress { get; private set; }
        public int Hits { get; private set; }
        /// <summary>Seconds left of the grace after a knock (0 when none).</summary>
        public float GraceLeft { get; private set; }
        /// <summary>Seconds since the round started.</summary>
        public float Elapsed { get; private set; }
        /// <summary>Ring speed, degrees per second: grows with progress, ramped up from rest over SpinUpTime.</summary>
        public float Speed => (StartSpeed + (EndSpeed - StartSpeed) * Progress) * Math.Min(1f, Elapsed / SpinUpTime);
        /// <summary>The ring angle under the fixed marker at the top.</summary>
        public float MarkerAngle => Wrap(-Rotation);
        public IReadOnlyList<Obstacle> Obstacles => obstacles;

        public DredgeRing(int seed)
        {
            var rng = new Random(seed);
            // The marker starts at ring angle 0 and meets angles 360, 359, … first (the ring turns
            // clockwise), so the arc it covers in StartClearTime ends the layout. That arc is bounded
            // by the progress-grown speed reached by then times the spun-up distance (t²/2S, then t - S/2), and the layout starts MinGap after 0 so the lap seam stays clear.
            float t = StartClearTime;
            float topSpeed = StartSpeed + (EndSpeed - StartSpeed) * Math.Min(1f, t / Duration);
            float spunUp = t <= SpinUpTime ? t * t / (2f * SpinUpTime) : t - SpinUpTime * 0.5f;
            float startClear = topSpeed * spunUp + 1f;   // +1° so an edge never touches the marker early
            float cursor = MinGap;
            while (true)
            {
                float width = MinObstacle + (float)rng.NextDouble() * (MaxObstacle - MinObstacle);
                if (cursor + width > 360f - startClear) break;
                obstacles.Add(new Obstacle { Start = cursor, Width = width });
                cursor += width + MinGap + (float)rng.NextDouble() * (MaxGap - MinGap);
            }

            // Lanes: split evenly (the odd one to a random lane) and shuffled, so both lanes always
            // have obstacles and the player has to switch.
            var lanes = new int[obstacles.Count];
            int first = rng.Next(LaneCount);
            for (int i = 0; i < lanes.Length; i++) lanes[i] = (first + i) % LaneCount;
            for (int i = lanes.Length - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (lanes[i], lanes[j]) = (lanes[j], lanes[i]);
            }
            for (int i = 0; i < obstacles.Count; i++)
            {
                var o = obstacles[i];
                o.Lane = lanes[i];
                obstacles[i] = o;
            }
        }

        /// <summary>True if <paramref name="lane"/> is blocked at ring angle <paramref name="angle"/>.</summary>
        public bool Blocked(int lane, float angle)
        {
            foreach (var o in obstacles)
                if (o.Lane == lane && o.Contains(angle)) return true;
            return false;
        }

        public void Tick(float deltaTime)
        {
            if (State != MinigameOutcome.Playing) return;
            Elapsed += deltaTime;
            Rotation = Wrap(Rotation + Speed * deltaTime);
            GraceLeft = Math.Max(0f, GraceLeft - deltaTime);

            if (GraceLeft <= 0f && Blocked(Lane, MarkerAngle))
            {
                Hits++;
                Progress = Math.Max(0f, Progress - HitPenalty);
                GraceLeft = Grace;
                Version++;
                if (Hits >= MaxHits) { Finish(MinigameOutcome.Lost); return; }
            }

            Progress = Math.Min(1f, Progress + deltaTime / Duration);
            if (Progress >= 1f) Finish(MinigameOutcome.Won);
        }

        /// <summary>Switches the marker to the other lane. Returns true (a switch always happens).</summary>
        public bool Press()
        {
            if (State != MinigameOutcome.Playing) return false;
            Lane = 1 - Lane;
            Version++;
            return true;
        }

        void Finish(MinigameOutcome outcome)
        {
            State = outcome;
            Version++;
        }

        public static float Wrap(float angle)
        {
            angle %= 360f;
            return angle < 0f ? angle + 360f : angle;
        }
    }
}
