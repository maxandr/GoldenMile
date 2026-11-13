using System;

namespace GoldenMile.Minigames
{
    /// <summary>
    /// Touch your nose: a crosshair drifts over a face on its own and the player steers it
    /// (<see cref="Steer"/>); one Hit taps — on the nose wins, anywhere else loses, and so does not
    /// tapping within <see cref="TimeLimit"/>. Drunkenness (0..1, fixed for the round) makes the
    /// drift stronger, delays the steering (so corrections overshoot) and makes its strength surge
    /// and sag. Positions are fractions of the widget radius, y down. Seeded: same seed, same round.
    /// </summary>
    public class NoseTap : IAimedMinigame
    {
        public const float TimeLimit = 8f;          // seconds to tap
        public const float NoseRadius = 0.13f;
        public const float Bounds = 0.95f;          // the crosshair stays inside this circle
        const float StartDistance = 0.5f;           // the crosshair starts at least this far from the nose

        const float DriftSober = 0.08f, DriftDrunk = 0.6f;       // drift speed, radius / second
        const float DriftEase = 3f;                             // how fast the drift turns to a new heading, 1/s
        const float LagSober = 0.03f, LagDrunk = 0.3f;           // steering delay (time constant), seconds
        const float SurgeDrunk = 0.5f;                          // steering strength swings ± this when fully drunk

        readonly Random random;
        readonly float drunk;
        float driftX, driftY, driftToX, driftToY, driftTimer;
        float surge, surgeTo, surgeTimer;
        float pendingX, pendingY;                   // steering not yet applied (the delay)

        public MinigameOutcome State { get; private set; } = MinigameOutcome.Playing;
        public int Version { get; private set; }
        public float AimX { get; private set; }
        public float AimY { get; private set; }
        public float NoseX { get; }
        public float NoseY { get; }
        public float Elapsed { get; private set; }
        public float Intoxication => drunk;
        public bool OnNose => Distance(AimX - NoseX, AimY - NoseY) <= NoseRadius;

        public NoseTap(int seed, float intoxication)
        {
            random = new Random(seed);
            drunk = Math.Clamp(intoxication, 0f, 1f);
            NoseX = Range(-0.06f, 0.06f);
            NoseY = 0.1f + Range(-0.05f, 0.05f);
            do
            {
                float angle = Range(0f, 2f * MathF.PI), radius = Range(0.3f, 0.85f);
                AimX = MathF.Sin(angle) * radius;
                AimY = -MathF.Cos(angle) * radius;
            } while (Distance(AimX - NoseX, AimY - NoseY) < StartDistance);
            NewDriftHeading();
            driftX = driftToX;
            driftY = driftToY;
        }

        /// <summary>Player steering this frame, in radius units (added after the drunk delay).</summary>
        public void Steer(float dx, float dy)
        {
            if (State != MinigameOutcome.Playing) return;
            pendingX += dx;
            pendingY += dy;
        }

        public void Tick(float deltaTime)
        {
            if (State != MinigameOutcome.Playing || deltaTime <= 0f) return;
            Elapsed += deltaTime;

            // Drift: a heading that eases toward a new random one every 0.4..1 s.
            driftTimer -= deltaTime;
            if (driftTimer <= 0f) NewDriftHeading();
            float ease = 1f - MathF.Exp(-DriftEase * deltaTime);
            driftX += (driftToX - driftX) * ease;
            driftY += (driftToY - driftY) * ease;
            float drift = DriftSober + DriftDrunk * drunk;
            AimX += driftX * drift * deltaTime;
            AimY += driftY * drift * deltaTime;

            // Steering: released from the pending buffer with a delay, at a surging strength.
            surgeTimer -= deltaTime;
            if (surgeTimer <= 0f) { surgeTo = Range(-1f, 1f); surgeTimer = Range(0.3f, 0.8f); }
            surge += (surgeTo - surge) * (1f - MathF.Exp(-4f * deltaTime));
            float release = 1f - MathF.Exp(-deltaTime / (LagSober + LagDrunk * drunk));
            float strength = 1f + SurgeDrunk * drunk * surge;
            AimX += pendingX * release * strength;
            AimY += pendingY * release * strength;
            pendingX -= pendingX * release;
            pendingY -= pendingY * release;

            float d = Distance(AimX, AimY);
            if (d > Bounds) { AimX *= Bounds / d; AimY *= Bounds / d; }

            if (Elapsed >= TimeLimit) End(MinigameOutcome.Lost);
        }

        public bool Press()
        {
            if (State != MinigameOutcome.Playing) return false;
            bool hit = OnNose;
            End(hit ? MinigameOutcome.Won : MinigameOutcome.Lost);
            return hit;
        }

        void End(MinigameOutcome outcome)
        {
            State = outcome;
            Version++;
        }

        void NewDriftHeading()
        {
            float angle = Range(0f, 2f * MathF.PI), strength = Range(0.5f, 1f);
            driftToX = MathF.Sin(angle) * strength;
            driftToY = MathF.Cos(angle) * strength;
            driftTimer = Range(0.4f, 1f);
        }

        float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);
        static float Distance(float x, float y) => MathF.Sqrt(x * x + y * y);
    }
}
