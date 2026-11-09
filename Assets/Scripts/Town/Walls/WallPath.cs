using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Town.Walls
{
    /// <summary>
    /// The line a wall follows, as plain data: a flat polyline cut at its sharp corners into runs.
    /// It knows nothing of where the points came from (a spline drawn in the editor now, a
    /// <see cref="TownPlan"/> later). The outside of the wall is always to the right of the direction
    /// of travel: a closed path is turned to run counter-clockwise seen from above.
    /// </summary>
    public sealed class WallPath
    {
        /// <summary>A turn sharper than this is a corner; gentler ones are a curve, shaded smooth.</summary>
        const float CornerAngle = 25f;
        /// <summary>Limits the spike of a mitre at a very sharp corner, in multiples of the offset.</summary>
        const float MaxMitre = 3f;

        /// <summary>A stretch of wall between two corners or ends. A whole circle is one looping run.</summary>
        public sealed class Run
        {
            public Vector3[] points;
            /// <summary>Smooth outward normal at each point (the face's own at the run's ends, for a hard corner).</summary>
            public Vector3[] normals;
            /// <summary>Which way and how far to offset each point so that offset lines meet at corners.</summary>
            public Vector3[] mitres;
            /// <summary>Distance along the run at each point.</summary>
            public float[] distances;
            public bool isLoop;
            /// <summary>Plain brick: no windows or doors on this run (a side nobody sees).</summary>
            public bool blind;

            public float Length => distances[^1];

            public void Sample(float s, out Vector3 position, out Vector3 normal)
            {
                if (isLoop) s = Mathf.Repeat(s, Length);
                int lo = 0, hi = distances.Length - 1;
                while (hi - lo > 1)
                {
                    int mid = (lo + hi) / 2;
                    if (distances[mid] <= s) lo = mid; else hi = mid;
                }
                float t = (s - distances[lo]) / (distances[hi] - distances[lo]); // past the ends: carries straight on
                position = points[lo] + (points[hi] - points[lo]) * t;
                normal = Vector3.LerpUnclamped(normals[lo], normals[hi], Mathf.Clamp01(t)).normalized;
            }
        }

        public readonly List<Run> runs = new();
        public bool IsClosed { get; private set; }
        /// <summary>The path's corners and ends in order, without repeats (the outline of a closed path).</summary>
        public readonly List<Vector3> outline = new();
        public float BaseY { get; private set; }

        /// <param name="points">The polyline; flattened to the height of its first point. A closed one does not repeat its first point.</param>
        /// <param name="flip">Open path only: the outside is to the left of the given direction.</param>
        public static WallPath From(IReadOnlyList<Vector3> points, bool closed, bool flip = false)
        {
            var path = new WallPath { IsClosed = closed };
            if (points.Count == 0) return path;
            path.BaseY = points[0].y;

            var pts = Simplify(points, closed, path.BaseY);
            if (pts.Count < (closed ? 3 : 2)) return path;
            if (closed ? SignedArea(pts) < 0f : flip) pts.Reverse();

            int n = pts.Count;
            Vector3 Dir(int a, int b) => (pts[b % n] - pts[a % n]).normalized;
            var corners = new List<int>();
            for (int i = closed ? 0 : 1; i < (closed ? n : n - 1); i++)
                if (Vector3.Angle(Dir(i + n - 1, i), Dir(i, i + 1)) > CornerAngle) corners.Add(i);

            if (!closed)
            {
                int from = 0;
                foreach (int c in corners) { path.AddRun(pts, from, c, false); from = c; }
                path.AddRun(pts, from, n - 1, false);
            }
            else if (corners.Count == 0)
            {
                path.AddRun(pts, 0, n, true);
            }
            else
            {
                for (int k = 0; k < corners.Count; k++)
                {
                    int to = k + 1 < corners.Count ? corners[k + 1] : corners[0] + n;
                    path.AddRun(pts, corners[k], to, false);
                }
            }
            path.Finish();
            return path;
        }

        void AddRun(List<Vector3> pts, int from, int to, bool loop)
        {
            int count = to - from + 1;
            var run = new Run
            {
                points = new Vector3[count],
                normals = new Vector3[count],
                mitres = new Vector3[count],
                distances = new float[count],
                isLoop = loop,
            };
            for (int i = 0; i < count; i++)
            {
                run.points[i] = pts[(from + i) % pts.Count];
                if (i > 0) run.distances[i] = run.distances[i - 1] + Vector3.Distance(run.points[i - 1], run.points[i]);
            }
            runs.Add(run);
        }

        static Vector3 SegmentNormal(Vector3 a, Vector3 b) => Vector3.Cross(Vector3.up, b - a).normalized;

        static Vector3 Mitre(Vector3 n0, Vector3 n1)
        {
            Vector3 m = (n0 + n1) / Mathf.Max(1f + Vector3.Dot(n0, n1), 1e-3f);
            return Vector3.ClampMagnitude(m, MaxMitre);
        }

        void Finish()
        {
            for (int r = 0; r < runs.Count; r++)
            {
                Run run = runs[r];
                int last = run.points.Length - 1;
                for (int i = 1; i < last; i++)
                {
                    Vector3 n0 = SegmentNormal(run.points[i - 1], run.points[i]);
                    Vector3 n1 = SegmentNormal(run.points[i], run.points[i + 1]);
                    run.normals[i] = (n0 + n1).normalized;
                    run.mitres[i] = Mitre(n0, n1);
                }
                Vector3 first = SegmentNormal(run.points[0], run.points[1]);
                Vector3 end = SegmentNormal(run.points[last - 1], run.points[last]);
                run.normals[0] = first;
                run.normals[last] = end;

                if (run.isLoop)
                {
                    run.normals[0] = run.normals[last] = (first + end).normalized;
                    run.mitres[0] = run.mitres[last] = Mitre(end, first);
                    continue;
                }
                bool hasPrevious = IsClosed || r > 0, hasNext = IsClosed || r < runs.Count - 1;
                if (hasPrevious)
                {
                    Run previous = runs[(r + runs.Count - 1) % runs.Count];
                    int p = previous.points.Length - 1;
                    run.mitres[0] = Mitre(SegmentNormal(previous.points[p - 1], previous.points[p]), first);
                }
                else run.mitres[0] = first;
                if (hasNext)
                {
                    Run next = runs[(r + 1) % runs.Count];
                    run.mitres[last] = Mitre(end, SegmentNormal(next.points[0], next.points[1]));
                }
                else run.mitres[last] = end;
            }

            foreach (Run run in runs)
                for (int i = 0; i < run.points.Length - 1; i++) outline.Add(run.points[i]);
            if (!IsClosed && runs.Count > 0) outline.Add(runs[^1].points[^1]);
        }

        /// <summary>Flattens, and removes points that repeat or lie on a straight line.</summary>
        static List<Vector3> Simplify(IReadOnlyList<Vector3> points, bool closed, float y)
        {
            const float minGap = 0.01f, straight = 0.2f;
            var result = new List<Vector3>(points.Count);
            foreach (Vector3 p in points)
            {
                var flat = new Vector3(p.x, y, p.z);
                if (result.Count == 0 || Vector3.Distance(result[^1], flat) > minGap) result.Add(flat);
            }
            if (closed) while (result.Count > 1 && Vector3.Distance(result[0], result[^1]) <= minGap) result.RemoveAt(result.Count - 1);

            for (int i = result.Count - 1; i >= 0 && result.Count > 2; i--)
            {
                if (!closed && (i == 0 || i == result.Count - 1)) continue;
                Vector3 before = result[(i + result.Count - 1) % result.Count];
                Vector3 after = result[(i + 1) % result.Count];
                if (Vector3.Angle(result[i] - before, after - result[i]) < straight) result.RemoveAt(i);
            }
            return result;
        }

        /// <summary>Positive when the polygon runs counter-clockwise seen from above (x right, z up).</summary>
        static float SignedArea(List<Vector3> pts)
        {
            float area = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 a = pts[i], b = pts[(i + 1) % pts.Count];
                area += a.x * b.z - b.x * a.z;
            }
            return area / 2f;
        }
    }
}
