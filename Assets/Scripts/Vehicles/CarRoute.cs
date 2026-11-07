using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// A closed loop for cars to drive along: a centripetal Catmull-Rom spline through
    /// <see cref="points"/> (local X/Z; Y is ignored, the loop lies on this transform's plane).
    /// It is baked into a polyline with a speed limit per sample, from the curvature, so cars slow
    /// down for the turns. Only the server reads it (CarDriver); clients just see the cars move.
    /// TownSceneBuilder places one on each avenue with the points from the town plan
    /// (<c>TownPlan.carRoutes</c>): right-hand traffic, with a U-turn before each dead end.
    /// </summary>
    public class CarRoute : MonoBehaviour
    {
        [Tooltip("Control points of the closed loop, in local space (X along the street, Z across it).")]
        [SerializeField] Vector3[] points =
        {
            new(-30f, 0f, -1.9f), new(30f, 0f, -1.9f), new(36f, 0f, -2.3f), new(39.6f, 0f, 0f),
            new(36f, 0f, 2.3f), new(30f, 0f, 1.9f), new(-30f, 0f, 1.9f), new(-36f, 0f, 2.3f),
            new(-39.6f, 0f, 0f), new(-36f, 0f, -2.3f),
        };
        [Tooltip("Sideways acceleration a car allows itself in turns (m/s²); sets the speed limit in curves.")]
        [SerializeField] float lateralAcceleration = 2.5f;
        [SerializeField] float sampleSpacing = 0.25f;

        readonly List<Vector3> samples = new();   // local space
        readonly List<float> distances = new();
        readonly List<float> limits = new();

        public float Length { get; private set; }

        void Awake() => Bake();

        void OnValidate() => samples.Clear();

        /// <summary>Replaces the control points (local X/Z) and re-bakes the loop.</summary>
        public void SetPoints(Vector3[] newPoints)
        {
            points = newPoints;
            Bake();
        }

        /// <summary>World position at <paramref name="distance"/> metres along the loop (wraps).</summary>
        public Vector3 PositionAt(float distance) => transform.TransformPoint(LocalAt(distance));

        /// <summary>
        /// The pose of a car whose centre is at <paramref name="distance"/>: facing along the chord
        /// between its axles, so the body turns like a car's, not like a train's.
        /// </summary>
        public Pose PoseAt(float distance, float wheelbase)
        {
            Vector3 pos = PositionAt(distance);
            Vector3 dir = PositionAt(distance + wheelbase / 2f) - PositionAt(distance - wheelbase / 2f);
            dir = Vector3.ProjectOnPlane(dir, transform.up);
            return new Pose(pos, dir.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dir, transform.up) : transform.rotation);
        }

        /// <summary>Lowest speed limit (m/s) between <paramref name="from"/> and <paramref name="from"/> + <paramref name="ahead"/>.</summary>
        public float SpeedLimit(float from, float ahead)
        {
            EnsureBaked();
            float limit = float.MaxValue;
            for (float d = 0f; d <= ahead; d += sampleSpacing)
                limit = Mathf.Min(limit, limits[Index(from + d)]);
            return limit;
        }

        /// <summary>Wraps a distance into [0, Length).</summary>
        public float Wrap(float distance)
        {
            EnsureBaked();
            return Length > 0f ? Mathf.Repeat(distance, Length) : 0f;
        }

        Vector3 LocalAt(float distance)
        {
            EnsureBaked();
            int i = Index(distance);
            int j = (i + 1) % samples.Count;
            float d = Wrap(distance);
            float segEnd = j == 0 ? Length : distances[j];
            float t = Mathf.InverseLerp(distances[i], segEnd, d);
            return Vector3.Lerp(samples[i], samples[j], t);
        }

        int Index(float distance)
        {
            float d = Wrap(distance);
            int lo = 0, hi = distances.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (distances[mid] <= d) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        void EnsureBaked()
        {
            if (samples.Count == 0) Bake();
        }

        void Bake()
        {
            samples.Clear(); distances.Clear(); limits.Clear();
            Length = 0f;
            int n = points.Length;
            if (n < 3) return;

            for (int i = 0; i < n; i++)
            {
                Vector3 p0 = Flat(points[(i - 1 + n) % n]), p1 = Flat(points[i]),
                        p2 = Flat(points[(i + 1) % n]), p3 = Flat(points[(i + 2) % n]);
                int steps = Mathf.Max(4, Mathf.CeilToInt(Vector3.Distance(p1, p2) / sampleSpacing));
                for (int s = 0; s < steps; s++)
                {
                    Vector3 p = CatmullRom(p0, p1, p2, p3, s / (float)steps);
                    if (samples.Count > 0) Length += Vector3.Distance(samples[^1], p);
                    samples.Add(p);
                    distances.Add(Length);
                }
            }
            Length += Vector3.Distance(samples[^1], samples[0]);

            // Speed limit from the turning radius over 2 m of road: v = sqrt(a * r).
            for (int i = 0; i < samples.Count; i++)
            {
                Vector3 a = LocalAt(distances[i] - 1f), b = samples[i], c = LocalAt(distances[i] + 1f);
                float angle = Vector3.Angle(b - a, c - b) * Mathf.Deg2Rad;
                float radius = angle > 1e-4f ? 2f / angle : 1e4f;
                limits.Add(Mathf.Sqrt(lateralAcceleration * radius));
            }
        }

        static Vector3 Flat(Vector3 p) => new(p.x, 0f, p.z);

        // Centripetal Catmull-Rom (alpha 0.5): no cusps or loops with unevenly spaced points.
        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t0 = 0f;
            float t1 = t0 + Mathf.Sqrt(Mathf.Max(Vector3.Distance(p0, p1), 1e-4f));
            float t2 = t1 + Mathf.Sqrt(Mathf.Max(Vector3.Distance(p1, p2), 1e-4f));
            float t3 = t2 + Mathf.Sqrt(Mathf.Max(Vector3.Distance(p2, p3), 1e-4f));
            float u = Mathf.Lerp(t1, t2, t);
            Vector3 a1 = (t1 - u) / (t1 - t0) * p0 + (u - t0) / (t1 - t0) * p1;
            Vector3 a2 = (t2 - u) / (t2 - t1) * p1 + (u - t1) / (t2 - t1) * p2;
            Vector3 a3 = (t3 - u) / (t3 - t2) * p2 + (u - t2) / (t3 - t2) * p3;
            Vector3 b1 = (t2 - u) / (t2 - t0) * a1 + (u - t0) / (t2 - t0) * a2;
            Vector3 b2 = (t3 - u) / (t3 - t1) * a2 + (u - t1) / (t3 - t1) * a3;
            return (t2 - u) / (t2 - t1) * b1 + (u - t1) / (t2 - t1) * b2;
        }

        void OnDrawGizmos()
        {
            Bake();
            if (samples.Count < 2) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            for (int i = 0; i < samples.Count; i++)
            {
                float slow = Mathf.InverseLerp(2f, 8f, limits[i]);
                Gizmos.color = Color.Lerp(Color.red, Color.cyan, slow);
                Gizmos.DrawLine(samples[i] + Vector3.up * 0.1f, samples[(i + 1) % samples.Count] + Vector3.up * 0.1f);
            }
        }
    }
}
