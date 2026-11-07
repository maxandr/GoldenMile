using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Darts
{
    /// <summary>Where a thrown dart ended up (<see cref="DartFlight.Simulate"/>).</summary>
    public struct DartHit
    {
        /// <summary>Seconds from the throw to the hit.</summary>
        public float time;
        /// <summary>Where the tip stopped (world).</summary>
        public Vector3 point;
        /// <summary>It stuck in the board's face (then <see cref="facePoint"/> is valid).</summary>
        public bool onBoard;
        /// <summary>On the face, in board millimetres (x right, y up as the player sees it).</summary>
        public Vector2 facePoint;
        /// <summary>It hit nothing within <see cref="DartFlight.MaxTime"/>.</summary>
        public bool lost;
        /// <summary>It stuck into a character (<see cref="DartBody"/>); then the fields below are valid.</summary>
        public DartBody body;
        /// <summary>The humanoid bone it sticks to.</summary>
        public HumanBodyBones bone;
        /// <summary>Tip and direction of the stuck dart relative to the bone's position and rotation (unscaled).</summary>
        public Vector3 boneLocalPoint, boneLocalDirection;
    }

    /// <summary>
    /// The flight of a dart: a plain ballistic arc (no drag), so every client draws the same
    /// curve from the same origin and velocity. The server <see cref="Simulate"/>s it once to
    /// find where it lands; the clients only animate along <see cref="Position"/> to that point.
    /// </summary>
    public static class DartFlight
    {
        public const float Gravity = 9.81f;
        public const float MaxTime = 3f;
        const float Step = 1f / 120f;

        static readonly RaycastHit[] hits = new RaycastHit[16];

        public static Vector3 Position(Vector3 origin, Vector3 velocity, float t) =>
            origin + velocity * t + 0.5f * Gravity * t * t * Vector3.down;

        public static Vector3 Velocity(Vector3 velocity, float t) => velocity + Gravity * t * Vector3.down;

        /// <summary>
        /// Flies the dart until it crosses the board's face (inside its radius) or hits a collider.
        /// Colliders under <paramref name="ignore"/> (the thrower) and triggers are passed through.
        /// A character's colliders are only its hull: entering one starts testing the dart against
        /// the character's real mesh (<see cref="DartBody"/>), and it sticks where it meets the surface.
        /// </summary>
        public static DartHit Simulate(Vector3 origin, Vector3 velocity, Dartboard board, Transform ignore)
        {
            Vector3 prev = origin;
            List<DartBody> bodies = null;          // characters whose hull the dart has entered
            HashSet<NetworkObject> notBodies = null; // networked objects that turned out not to be characters
            for (float t = Step; t <= MaxTime; t += Step)
            {
                Vector3 next = Position(origin, velocity, t);
                Vector3 seg = next - prev;
                float len = seg.magnitude;

                // The face first: it is a plane in front of the board's own collider.
                float faceFraction = float.MaxValue;
                Vector2 facePoint = default;
                if (board != null && board.CrossesFace(prev, next, out float f, out facePoint)) faceFraction = f;

                float hitFraction = float.MaxValue;
                Vector3 hitPoint = default;
                if (len > 1e-5f)
                {
                    int n = Physics.RaycastNonAlloc(prev, seg / len, hits, len, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < n; i++)
                    {
                        var col = hits[i].collider;
                        if (ignore != null && col.transform.IsChildOf(ignore)) continue;
                        if (IsBodyHull(col, ref bodies, ref notBodies)) continue;
                        float frac = hits[i].distance / len;
                        if (frac < hitFraction) { hitFraction = frac; hitPoint = hits[i].point; }
                    }
                }

                float bodyFraction = float.MaxValue;
                Vector3 bodyPoint = default;
                DartBody bodyHit = null;
                if (bodies != null)
                    foreach (var b in bodies)
                        if (b.Intersect(prev, next, out float bf, out Vector3 bp) && bf < bodyFraction) { bodyFraction = bf; bodyPoint = bp; bodyHit = b; }

                if (bodyHit != null && bodyFraction <= faceFraction && bodyFraction <= hitFraction)
                    return StuckInBody(bodyHit, bodyPoint, seg.normalized, t - Step + bodyFraction * Step);
                if (faceFraction <= hitFraction && faceFraction <= 1f)
                    return new DartHit { time = t - Step + faceFraction * Step, point = Vector3.Lerp(prev, next, faceFraction), onBoard = true, facePoint = facePoint };
                if (hitFraction <= 1f)
                    return new DartHit { time = t - Step + hitFraction * Step, point = hitPoint };
                prev = next;
            }
            return new DartHit { time = MaxTime, point = prev, lost = true };
        }

        /// <summary>Whether <paramref name="col"/> belongs to a character; a new one is added to <paramref name="bodies"/> (its mesh baked now).</summary>
        static bool IsBodyHull(Collider col, ref List<DartBody> bodies, ref HashSet<NetworkObject> notBodies)
        {
            var no = col.GetComponentInParent<NetworkObject>();
            if (no == null || (notBodies != null && notBodies.Contains(no))) return false;
            if (bodies != null)
                foreach (var b in bodies)
                    if (b.NetworkObject == no) return true;
            var body = DartBody.Of(col);
            if (body == null) { (notBodies ??= new HashSet<NetworkObject>()).Add(no); return false; }
            (bodies ??= new List<DartBody>()).Add(body);
            return true;
        }

        static DartHit StuckInBody(DartBody body, Vector3 point, Vector3 direction, float time)
        {
            var bone = GoldenMile.Gameplay.HumanoidBones.Nearest(body.Animator, point);
            Transform t = body.Animator.GetBoneTransform(bone);
            return new DartHit
            {
                time = time, point = point, body = body, bone = bone,
                // In the bone's position and rotation only (not its scale, which a first-person view shrinks).
                boneLocalPoint = Quaternion.Inverse(t.rotation) * (point - t.position),
                boneLocalDirection = Quaternion.Inverse(t.rotation) * direction,
            };
        }

        /// <summary>
        /// The velocity that sends a dart from <paramref name="origin"/> to <paramref name="target"/>
        /// at <paramref name="speed"/> on the low arc (straight at it if it is out of reach).
        /// </summary>
        public static Vector3 Aim(Vector3 origin, Vector3 target, float speed)
        {
            Vector3 d = target - origin;
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            float x = flat.magnitude, y = d.y;
            if (x < 1e-3f) return d.normalized * speed;
            float v2 = speed * speed;
            float disc = v2 * v2 - Gravity * (Gravity * x * x + 2f * y * v2);
            if (disc < 0f) return d.normalized * speed;
            float angle = Mathf.Atan((v2 - Mathf.Sqrt(disc)) / (Gravity * x));
            return (flat / x) * (Mathf.Cos(angle) * speed) + Vector3.up * (Mathf.Sin(angle) * speed);
        }
    }
}
