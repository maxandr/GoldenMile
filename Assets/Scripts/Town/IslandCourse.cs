using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Town
{
    /// <summary>
    /// Designs the island bar: a pond in a block's inner part, an island in its middle and a course of stepping
    /// stones from stairs at the bank, round the island, to stairs up its wall. Pure and deterministic
    /// (<see cref="System.Random"/> only), so a seed gives the same island on every machine.
    /// </summary>
    public static class IslandCourse
    {
        public const float IslandRadius = 15f;
        /// <summary>How far the bar's front stands inside the island wall.</summary>
        public const float ApronDepth = 3.5f;
        /// <summary>Ledge between the block front and the basin edge.</summary>
        public const float Bank = 2.5f;
        /// <summary>Least width of the water ring round the island.</summary>
        public const float MinWater = 6f;
        public const float WaterBelowGround = 4.2f;
        /// <summary>Water depth over the basin floor.</summary>
        public const float Depth = 1.8f;
        public const float RailingHeight = 1.7f;
        public const float StepRise = (WaterBelowGround - PierTop) / StepCount;
        public const float StepTread = 0.4f;
        public const float StairWidth = 1.6f;
        public const float MaxGap = 2.8f;
        public const float SprintGap = 3f;
        public const float MaxRise = 0.8f;
        /// <summary>Every standable top is at least this far below the ground, so nobody hops onto the course from the bank.</summary>
        public const float MinWallDrop = 1.6f;
        /// <summary>Most degrees the course may sweep round the island.</summary>
        public const float MaxSweep = 300f;
        public const float MinBlockRadius = IslandRadius + MinWater + Bank;
        public const int PondSegments = 48;

        const int StepCount = 11;
        const float PierTop = 1f;      // above the water
        const float StairInset = 0.85f; // step centre from the wall: half the width plus a little air
        const float PierInset = 1.65f;
        const float LandingRadius = IslandRadius + 1.6f;
        const float Tolerance = 0.002f;
        const float WallClearance = 0.03f;
        const float BlendLength = 22f; // how far along the course the path takes to move from the bank to the ring and on to the landing

        enum Profile { Bank, Course, IslandStairs }

        struct Spec
        {
            public CoursePieceKind kind;
            public Vector3 size;
            public float top;       // above the water (a Ramp: its low end)
            public float gap, lateral, yawJitter, pitch, pitchJitter, rollJitter;
            public Profile profile;
            public float inset;     // from the basin wall (Profile.Bank)
            public int tag;         // 1 checkpoint 1, 2 checkpoint 2, 3 pier, 4 landing
            public bool sprint;
            public float nominal;   // distance along the course to the piece's middle if it were a straight line
        }

        // ------------------------------------------------------------------ design

        /// <summary>
        /// Plans the island for a block: <paramref name="blockFront"/> is the closed outline of the block's usable
        /// ground and <paramref name="centre"/> a point well inside it. Returns null (and a reason) when the block cannot hold it;
        /// the caller may try again with another <paramref name="rng"/>. The bar module (faces +Z, pivot at the middle of its front)
        /// goes to <paramref name="barPosition"/> turned by <paramref name="barYaw"/>.
        /// </summary>
        public static IslandPlan Design(IReadOnlyList<Vector3> blockFront, Vector3 centre, System.Random rng,
            out Vector3 barPosition, out float barYaw, out string failure)
        {
            barPosition = default;
            barYaw = 0f;
            failure = null;
            if (blockFront == null || blockFront.Count < 3) { failure = "block outline too short"; return null; }
            centre.y = 0f;
            var front = new List<Vector3>(blockFront.Count);
            foreach (Vector3 p in blockFront) front.Add(new Vector3(p.x, 0f, p.z));

            Vector3[] pond = BuildPond(front, centre, out failure);
            if (pond == null) return null;

            var layout = new Layout(pond, centre);
            // The course starts where the basin edge comes close to the block front, and goes either way round.
            float minRadius = float.PositiveInfinity;
            for (int k = 0; k < pond.Length; k++) minRadius = Mathf.Min(minRadius, (pond[k] - centre).magnitude);
            var near = new List<int>();
            for (int k = 0; k < pond.Length; k++)
                if ((pond[k] - centre).magnitude <= minRadius + 3f) near.Add(k);
            int startVertex = near[rng.Next(near.Count)];
            layout.theta0 = (startVertex + ((float)rng.NextDouble() - 0.5f) * 0.6f) * Mathf.PI * 2f / pond.Length;
            layout.sign = rng.Next(2) == 0 ? 1f : -1f;
            int sub = rng.Next();

            (bool crates, bool ramp)[] variants = { (true, true), (true, false), (false, false) };
            foreach ((bool crates, bool ramp) in variants)
            {
                IslandPlan plan = Try(layout, new System.Random(sub), crates, ramp, out barPosition, out barYaw, out string why);
                if (plan != null) return plan;
                failure = why;
            }
            return null;
        }

        static IslandPlan Try(Layout layout, System.Random rng, bool crates, bool ramp,
            out Vector3 barPosition, out float barYaw, out string failure)
        {
            barPosition = default;
            barYaw = 0f;
            List<Spec> specs = BuildSpecs(rng, crates, ramp, out int sprintIndex, out layout.pierEnd, out layout.landing);
            if (!layout.PlaceAll(specs, out List<CoursePiece> pieces, out float sweepRadians, out failure)) return null;
            float sweep = sweepRadians * Mathf.Rad2Deg;
            if (sweep > MaxSweep) { failure = $"the course sweeps {sweep:F0} degrees"; return null; }

            Vector3 c = layout.centre;
            var plan = new IslandPlan
            {
                exists = true,
                center = c,
                radius = IslandRadius,
                pond = layout.pond,
                waterLevel = -WaterBelowGround,
                bottom = -(WaterBelowGround + Depth),
                pieces = pieces,
                sprintPiece = sprintIndex,
            };
            Vector3 outward = Dir(layout.theta0);
            plan.gate = c + outward * layout.Rp(layout.theta0);
            plan.exit = new CoursePoint { position = plan.gate + outward, yaw = YawOf(outward) };

            var checkpoints = new List<CoursePoint>();
            for (int i = 0; i < specs.Count; i++)
            {
                CoursePiece p = pieces[i];
                var point = new CoursePoint { position = p.center, yaw = p.yaw };
                if (specs[i].tag == 3) plan.start = point;
                else if (specs[i].tag is 1 or 2) { checkpoints.Add(point); }
            }
            plan.checkpoints = checkpoints.ToArray();

            Vector3 top = Dir(layout.theta0 + layout.sign * sweepRadians);
            barYaw = YawOf(top);
            barPosition = c + top * (IslandRadius - ApronDepth);
            plan.lanterns = BuildLanterns(plan);
            plan.railing = BuildRailing(plan);

            List<string> errors = Validate(plan);
            if (errors.Count > 0) { failure = errors[0]; return null; }
            failure = null;
            return plan;
        }

        static float YawOf(Vector3 direction) => Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        static Vector3 Dir(float theta) => new(Mathf.Cos(theta), 0f, Mathf.Sin(theta));

        // ------------------------------------------------------------------ basin outline

        static Vector3[] BuildPond(List<Vector3> front, Vector3 centre, out string failure)
        {
            failure = null;
            if (!PolyLine.Contains(front, centre)) { failure = "the centre is outside the block"; return null; }
            int n = PondSegments;
            var reach = new float[n];
            for (int k = 0; k < n; k++)
            {
                float a = Mathf.PI * 2f * k / n;
                reach[k] = RayDistance(front, centre, Dir(a)) - Bank;
            }
            var radius = new float[n];
            for (int k = 0; k < n; k++)
            {
                float r = reach[k];
                for (int d = -2; d <= 2; d++) r = Mathf.Min(r, reach[(k + d + n) % n]);
                float a = Mathf.PI * 2f * k / n;
                // The ledge must be a full Bank wide measured at right angles to the front, not along the ray.
                while (r > 0f && PolyLine.Distance(front, centre + Dir(a) * r, true) < Bank - 0.01f) r -= 0.25f;
                radius[k] = r;
            }
            var pond = new List<Vector3>(n);
            float least = float.PositiveInfinity;
            for (int k = 0; k < n; k++)
            {
                least = Mathf.Min(least, radius[k]);
                pond.Add(centre + Dir(Mathf.PI * 2f * k / n) * radius[k]);
            }
            if (least < IslandRadius + MinWater) { failure = $"the block is too small, the basin reaches {least:F1} m"; return null; }
            if (!PolyLine.IsSimple(pond)) { failure = "the basin outline crosses itself"; return null; }
            return pond.ToArray();
        }

        /// <summary>Distance from <paramref name="origin"/> along the unit <paramref name="direction"/> to the polygon's nearest edge.</summary>
        static float RayDistance(IReadOnlyList<Vector3> polygon, Vector3 origin, Vector3 direction)
        {
            float best = float.PositiveInfinity;
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector3 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
                float ex = b.x - a.x, ez = b.z - a.z;
                float den = direction.x * ez - direction.z * ex;
                if (Mathf.Abs(den) < 1e-8f) continue;
                float t = ((a.x - origin.x) * ez - (a.z - origin.z) * ex) / den;
                float u = ((a.x - origin.x) * direction.z - (a.z - origin.z) * direction.x) / den;
                if (t > 1e-4f && u >= 0f && u <= 1f) best = Mathf.Min(best, t);
            }
            return best;
        }

        // ------------------------------------------------------------------ the piece list

        static List<Spec> BuildSpecs(System.Random rng, bool crates, bool ramp, out int sprintIndex, out float pierEnd, out float landing)
        {
            float Jit(float amount) => ((float)rng.NextDouble() * 2f - 1f) * amount;
            var list = new List<Spec>();
            void Add(CoursePieceKind kind, Vector3 size, float top, float gap, float lateral = 0f, float yawJitter = 0f,
                float pitch = 0f, float pitchJitter = 0f, float rollJitter = 0f, Profile profile = Profile.Course,
                float inset = 0f, int tag = 0, bool sprint = false)
            {
                if (kind is CoursePieceKind.Step or CoursePieceKind.Post) size.y = top + Depth; // solid down to the floor
                list.Add(new Spec
                {
                    kind = kind, size = size, top = top, gap = gap, lateral = lateral, yawJitter = yawJitter, pitch = pitch,
                    pitchJitter = pitchJitter, rollJitter = rollJitter, profile = profile, inset = inset, tag = tag, sprint = sprint,
                });
            }

            // Start stairs, from the gate down to the pier.
            for (int j = StepCount; j >= 1; j--)
                Add(CoursePieceKind.Step, new Vector3(StairWidth, 0f, StepTread), PierTop + StepRise * j, 0f,
                    profile: Profile.Bank, inset: StairInset);
            Add(CoursePieceKind.Deck, new Vector3(3f, 0.2f, 5f), PierTop, 0f, profile: Profile.Bank, inset: PierInset, tag: 3);

            Add(CoursePieceKind.Plank, new Vector3(0.45f, 0.12f, 4f), 1.2f, 2f, yawJitter: Jit(2f));

            float[] postTop = { 1.4f, 1.7f, 1.4f, 1.7f }, postV = { -0.7f, -0.1f, 0.5f, 0.7f }, postGap = { 2.4f, 1.85f, 1.85f, 1.6f };
            for (int i = 0; i < 4; i++)
            {
                float d = 0.6f + (float)rng.NextDouble() * 0.1f;
                Add(CoursePieceKind.Post, new Vector3(d, 0f, d), postTop[i], postGap[i], postV[i]);
            }

            if (crates)
            {
                Add(CoursePieceKind.Crate, Vector3.one, 1.9f, 2f, 0.3f, Jit(8f));
                Add(CoursePieceKind.Crate, Vector3.one, 2.4f, 0f, 0.3f, Jit(8f));
                Add(CoursePieceKind.Crate, Vector3.one, 1.8f, 1.8f, -0.3f, Jit(8f));
            }

            float[] barrelTop = { 0.6f, 0.5f, 0.7f, 0.6f }, barrelV = { 0.6f, 0f, -0.6f, 0f }, barrelGap = { 2.15f, 1.9f, 1.9f, 2f };
            for (int i = 0; i < 4; i++)
                Add(CoursePieceKind.Barrel, new Vector3(0.8f, 1.2f, 0.8f), barrelTop[i], barrelGap[i], barrelV[i], Jit(180f),
                    pitchJitter: Jit(3f), rollJitter: Jit(3f));

            Add(CoursePieceKind.Deck, new Vector3(3f, 0.15f, 3f), 1.2f, 2f, tag: 1);

            float deckTop = 1.2f;
            if (ramp)
            {
                const float pitch = -15f, length = 4f;
                Add(CoursePieceKind.Ramp, new Vector3(1.2f, 0.12f, length), 1.2f, 2f, pitch: pitch);
                deckTop = 1.2f + length * Mathf.Sin(-pitch * Mathf.Deg2Rad);
                Add(CoursePieceKind.Deck, new Vector3(3f, 0.15f, 3f), deckTop, 0f);
            }

            float[] bridgeTop = { 2f, 1.8f, 2.1f, 1.9f }, bridgeV = { 0.35f, -0.35f, 0.35f, -0.35f }, bridgeGap = { 1.65f, 1.4f, 1.5f, 1.5f };
            for (int i = 0; i < 4; i++)
                Add(CoursePieceKind.Plank, new Vector3(1.4f, 0.12f, 1.3f), bridgeTop[i], bridgeGap[i], bridgeV[i] + Jit(0.1f), Jit(4f));

            Add(CoursePieceKind.Deck, new Vector3(3f, 0.15f, 3f), 2f, 1.9f, tag: 2);
            Add(CoursePieceKind.Plank, new Vector3(0.45f, 0.12f, 4f), 1.7f, SprintGap, yawJitter: Jit(1.5f), sprint: true);
            Add(CoursePieceKind.Deck, new Vector3(3f, 0.2f, 4f), PierTop, 1.8f, tag: 4);

            for (int j = 1; j <= StepCount; j++)
                Add(CoursePieceKind.Step, new Vector3(StairWidth, 0f, StepTread), PierTop + StepRise * j, 0f, profile: Profile.IslandStairs);

            float along = 0f;
            sprintIndex = -1;
            pierEnd = landing = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                Spec s = list[i];
                float length = s.kind is CoursePieceKind.Post or CoursePieceKind.Barrel ? s.size.x
                    : s.kind == CoursePieceKind.Ramp ? s.size.z * Mathf.Cos(s.pitch * Mathf.Deg2Rad) : s.size.z;
                s.nominal = along + s.gap + length * 0.5f;
                along = s.nominal + length * 0.5f;
                if (s.tag == 3) pierEnd = along;
                if (s.tag == 4) landing = s.nominal;
                if (s.sprint) sprintIndex = i;
                list[i] = s;
            }
            return list;
        }

        // ------------------------------------------------------------------ laying the pieces on the path

        sealed class Layout
        {
            public readonly Vector3[] pond;
            public readonly Vector3 centre;
            public float theta0, sign;
            public float pierEnd, landing;

            public Layout(Vector3[] pond, Vector3 centre) { this.pond = pond; this.centre = centre; }

            /// <summary>Distance from the centre to the basin edge at angle <paramref name="theta"/>.</summary>
            public float Rp(float theta) => RayDistance(pond, centre, Dir(theta));

            /// <summary>The nearest basin edge within <paramref name="span"/> metres either side along the arc.</summary>
            float SafeRp(float theta, float span)
            {
                float r = Rp(theta), da = span / Mathf.Max(r, 5f);
                for (int m = -2; m <= 2; m++) r = Mathf.Min(r, Rp(theta + m * da * 0.5f));
                return r;
            }

            float RingMiddle(float theta)
            {
                float local = Rp(theta) - IslandRadius, sum = 0f;
                for (int m = -2; m <= 2; m++) sum += Rp(theta + m * 8f * Mathf.Deg2Rad * 0.5f) - IslandRadius;
                float mid = Mathf.Clamp(sum / 5f * 0.5f, 3f, 7f);
                return IslandRadius + Mathf.Clamp(mid, 3f, Mathf.Max(3f, local - 3f));
            }

            static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

            float Radius(in Spec s, float theta)
            {
                switch (s.profile)
                {
                    case Profile.Bank: return SafeRp(theta, s.size.z * 0.5f + 0.6f) - s.inset;
                    case Profile.IslandStairs: return IslandRadius + StairInset;
                }
                float bank = SafeRp(theta, 3.5f) - PierInset;
                float inward = Smooth((s.nominal - pierEnd) / BlendLength), landed = Smooth((s.nominal - (landing - BlendLength)) / BlendLength);
                return Mathf.Lerp(Mathf.Lerp(bank, RingMiddle(theta), inward), LandingRadius, landed);
            }

            Vector3 Base(in Spec s, float phi) => centre + Dir(theta0 + sign * phi) * Radius(s, theta0 + sign * phi);

            CoursePiece PlaceAt(in Spec s, float phi, out float radius)
            {
                CoursePiece piece = PlaceOnce(s, phi, out radius);
                if (s.profile != Profile.Bank) return piece;
                // A piece against the basin wall is pulled inward until its corners are clear of the wall.
                Spec pulled = s;
                for (int it = 0; it < 5; it++)
                {
                    float clearance = float.PositiveInfinity;
                    foreach (Vector3 v in piece.Footprint())
                    {
                        float d = PolyLine.Distance(pond, v, true);
                        clearance = Mathf.Min(clearance, PolyLine.Contains(pond, v) ? d : -d);
                    }
                    if (clearance >= WallClearance) break;
                    pulled.inset += WallClearance - clearance;
                    piece = PlaceOnce(pulled, phi, out radius);
                }
                return piece;
            }

            CoursePiece PlaceOnce(in Spec s, float phi, out float radius)
            {
                const float eps = 0.01f;
                Vector3 tangent = (Base(s, phi + eps) - Base(s, phi - eps)).normalized;
                Vector3 right = PolyLine.RightOf(tangent);
                Vector3 position = Base(s, phi) + right * s.lateral;
                radius = (position - centre).magnitude;
                float rise = s.kind == CoursePieceKind.Ramp ? -s.size.z * Mathf.Sin(s.pitch * Mathf.Deg2Rad) : 0f;
                position.y = -WaterBelowGround + s.top + rise * 0.5f;
                return new CoursePiece
                {
                    kind = s.kind, center = position, size = s.size, yaw = YawOf(tangent) + s.yawJitter,
                    pitch = s.pitch + s.pitchJitter, roll = s.rollJitter,
                };
            }

            public bool PlaceAll(List<Spec> specs, out List<CoursePiece> pieces, out float lastPhi, out string failure)
            {
                pieces = new List<CoursePiece>(specs.Count);
                failure = null;
                lastPhi = 0f;
                float phi = 0f;
                for (int i = 0; i < specs.Count; i++)
                {
                    Spec s = specs[i];
                    CoursePiece candidate;
                    float radius;
                    if (i == 0) candidate = PlaceAt(s, 0f, out radius);
                    else
                    {
                        CoursePiece previous = pieces[i - 1];
                        candidate = PlaceAt(s, phi, out radius);
                        phi += (s.gap + previous.HalfLength + candidate.HalfLength) / Mathf.Max(radius, 5f);
                        float error = 0f;
                        for (int it = 0; it < 16; it++)
                        {
                            candidate = PlaceAt(s, phi, out radius);
                            error = s.gap - EdgeGap(previous, candidate);
                            if (Mathf.Abs(error) < Tolerance) break;
                            phi = Mathf.Max(phi + error / Mathf.Max(radius, 5f), lastPhi);
                        }
                        if (error > 0.05f) { failure = $"piece {i} ({s.kind}) does not settle ({error:F2} m off) phi={phi:F3} last={lastPhi:F3} r={radius:F1} prev={previous.center} cand={candidate.center} nominal={s.nominal:F1}"; return false; }
                    }
                    pieces.Add(candidate);
                    lastPhi = phi;
                }
                return true;
            }
        }

        // ------------------------------------------------------------------ gaps and checks

        /// <summary>
        /// The clear distance between two pieces seen from above: the widest separation along the line between their centres
        /// and along each of their own axes (so pieces side by side along one axis touch at 0). Negative: they overlap.
        /// </summary>
        public static float EdgeGap(in CoursePiece a, in CoursePiece b)
        {
            Vector3 d = new(b.center.x - a.center.x, 0f, b.center.z - a.center.z);
            float distance = d.magnitude;
            if (distance < 1e-4f) return -(a.HalfLength + b.HalfLength);
            float best = Separation(a, b, d, d / distance);
            if (!a.IsRound) { best = Mathf.Max(best, Separation(a, b, d, a.Forward)); best = Mathf.Max(best, Separation(a, b, d, a.Right)); }
            if (!b.IsRound) { best = Mathf.Max(best, Separation(a, b, d, b.Forward)); best = Mathf.Max(best, Separation(a, b, d, b.Right)); }
            return best;
        }

        static float Separation(in CoursePiece a, in CoursePiece b, Vector3 d, Vector3 axis) =>
            Mathf.Abs(Vector3.Dot(d, axis)) - Support(a, axis) - Support(b, axis);

        /// <summary>Half the width of the piece along the horizontal unit <paramref name="axis"/>.</summary>
        static float Support(in CoursePiece p, Vector3 axis)
        {
            if (p.IsRound) return p.size.x * 0.5f;
            return Mathf.Abs(Vector3.Dot(axis, p.Right)) * p.size.x * 0.5f + Mathf.Abs(Vector3.Dot(axis, p.Forward)) * p.HalfLength;
        }

        /// <summary>What is wrong with the island's course; an empty list when it can be played.</summary>
        public static List<string> Validate(IslandPlan island)
        {
            var errors = new List<string>();
            if (island == null || !island.exists) { errors.Add("no island"); return errors; }
            if (island.pond == null || island.pond.Length < 8) { errors.Add("no basin outline"); return errors; }
            List<CoursePiece> pieces = island.pieces;
            if (pieces == null || pieces.Count < 2) { errors.Add("no course"); return errors; }

            float ground = 0f;
            var footprints = new Vector3[pieces.Count][];
            for (int i = 0; i < pieces.Count; i++)
            {
                CoursePiece p = pieces[i];
                bool step = p.kind == CoursePieceKind.Step;
                footprints[i] = p.Footprint();
                string name = $"piece {i} ({p.kind})";
                if (!step && p.HighestTop > ground - MinWallDrop + 0.001f)
                    errors.Add($"{name} is {ground - p.HighestTop:F2} m below the ground, less than {MinWallDrop}");

                float slack = step ? 0.05f : 0f;
                foreach (Vector3 v in footprints[i])
                {
                    bool inside = PolyLine.Contains(island.pond, v) || (step && PolyLine.Distance(island.pond, v, true) <= slack);
                    if (!inside) { errors.Add($"{name} reaches over the basin edge"); break; }
                    if ((v - island.center).magnitude < island.radius - slack) { errors.Add($"{name} overlaps the island"); break; }
                }

                if (i == 0) continue;
                CoursePiece q = pieces[i - 1];
                float gap = EdgeGap(q, p), limit = i == island.sprintPiece ? SprintGap : MaxGap;
                if (gap > limit + 0.02f) errors.Add($"gap before {name} is {gap:F2} m, over {limit}");
                if (gap < -0.15f) errors.Add($"{name} overlaps the piece before it by {-gap:F2} m");
                if (p.EntryTop - q.ExitTop > MaxRise + 0.001f) errors.Add($"{name} is {p.EntryTop - q.ExitTop:F2} m above the piece before it");
            }

            for (int i = 0; i < pieces.Count; i++)
                for (int j = i + 2; j < pieces.Count; j++)
                    if (PolyLine.Overlap(footprints[i], footprints[j]))
                        errors.Add($"piece {i} ({pieces[i].kind}) overlaps piece {j} ({pieces[j].kind})");

            if (island.checkpoints == null || island.checkpoints.Length == 0) errors.Add("no checkpoints");
            return errors;
        }

        // ------------------------------------------------------------------ lanterns and railing

        static Vector3[] BuildLanterns(IslandPlan island)
        {
            var result = new List<Vector3>();
            List<CoursePiece> pieces = island.pieces;
            bool Free(Vector3 q, int owner)
            {
                if (!PolyLine.Contains(island.pond, q) || PolyLine.Distance(island.pond, q, true) < 0.6f) return false;
                if ((q - island.center).magnitude < island.radius + 0.6f) return false;
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (i == owner) continue;
                    Vector3[] fp = pieces[i].Footprint();
                    if (PolyLine.Contains(fp, q) || PolyLine.Distance(fp, q, true) < 0.5f) return false;
                }
                return true;
            }

            float since = 0f;
            for (int i = 0; i < pieces.Count; i++)
            {
                CoursePiece p = pieces[i];
                if (p.kind == CoursePieceKind.Step) continue;
                Vector3 outward = new Vector3(p.center.x - island.center.x, 0f, p.center.z - island.center.z).normalized;
                if (i > 0) since += Vector3.Distance(Flat(pieces[i - 1].center), Flat(p.center));
                if (p.kind == CoursePieceKind.Deck)
                {
                    float side = Vector3.Dot(p.Right, outward) >= 0f ? 1f : -1f;
                    for (int attempt = 0; attempt < 2; attempt++, side = -side)
                    {
                        Vector3 q = Flat(p.center) + p.Right * (side * (p.size.x * 0.5f - 0.25f)) + p.Forward * (p.HalfLength - 0.25f);
                        if (!Free(q, i)) continue;
                        result.Add(new Vector3(q.x, p.center.y, q.z));
                        since = 0f;
                        break;
                    }
                }
                else if (since >= 12f)
                {
                    foreach (float distance in new[] { 2.2f, 1.6f })
                    {
                        Vector3 q = Flat(p.center) + outward * distance;
                        if (!Free(q, i)) continue;
                        result.Add(new Vector3(q.x, p.HighestTop, q.z));
                        since = 0f;
                        break;
                    }
                }
            }
            return result.ToArray();
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        /// <summary>The basin edge pushed 0.4 m outward, from one side of the gate round to the other.</summary>
        static Vector3[] BuildRailing(IslandPlan island)
        {
            const float gateHalfWidth = 1.2f;
            List<Vector3> loop = PolyLine.Offset(island.pond, 0.4f, true);
            if (loop.Count < 3) return System.Array.Empty<Vector3>();
            float total = 0f, gateAt = 0f, nearest = float.PositiveInfinity;
            for (int i = 0; i < loop.Count; i++)
            {
                Vector3 a = loop[i], b = loop[(i + 1) % loop.Count];
                float distance = PolyLine.DistanceToSegment(island.gate, a, b);
                if (distance < nearest)
                {
                    nearest = distance;
                    float length = Flat(b - a).magnitude;
                    float t = length > 1e-5f ? Mathf.Clamp01(Vector3.Dot(Flat(island.gate - a), Flat(b - a)) / (length * length)) : 0f;
                    gateAt = total + t * length;
                }
                total += Flat(b - a).magnitude;
            }
            var doubled = new List<Vector3>(loop.Count * 2 + 2);
            for (int round = 0; round < 2; round++) doubled.AddRange(loop);
            doubled.Add(loop[0]);
            doubled.Insert(loop.Count, loop[0]); // close the first lap exactly where the second begins
            return PolyLine.Slice(doubled, gateAt + gateHalfWidth, gateAt + total - gateHalfWidth).ToArray();
        }
    }
}
