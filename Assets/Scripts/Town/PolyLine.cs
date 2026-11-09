using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Town
{
    /// <summary>
    /// Flat geometry on polylines and polygons in the XZ plane, seen from above with x to the right and
    /// z up: "right of travel" is Cross(up, direction), a positive signed area runs counter-clockwise.
    /// Plain deterministic code, shared by the planner, the assembler and the map.
    /// </summary>
    public static class PolyLine
    {
        public static float Length(IReadOnlyList<Vector3> points)
        {
            float length = 0f;
            for (int i = 0; i + 1 < points.Count; i++) length += Flat(points[i + 1] - points[i]).magnitude;
            return length;
        }

        public static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
        public static Vector3 RightOf(Vector3 direction) => Vector3.Cross(Vector3.up, direction).normalized;

        /// <summary>The point <paramref name="s"/> metres along an open polyline (clamped to its ends) and the direction there.</summary>
        public static Vector3 At(IReadOnlyList<Vector3> points, float s, out Vector3 direction)
        {
            for (int i = 0; i + 1 < points.Count; i++)
            {
                Vector3 segment = points[i + 1] - points[i];
                float length = segment.magnitude;
                if (length < 1e-5f) continue;
                direction = segment / length;
                if (s <= length || i + 2 == points.Count) return points[i] + direction * Mathf.Clamp(s, 0f, length);
                s -= length;
            }
            direction = Vector3.forward;
            return points.Count > 0 ? points[0] : Vector3.zero;
        }

        /// <summary>The part of an open polyline from <paramref name="from"/> to <paramref name="to"/> metres along it.</summary>
        public static List<Vector3> Slice(IReadOnlyList<Vector3> points, float from, float to)
        {
            var result = new List<Vector3> { At(points, from, out _) };
            float along = 0f;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                along += Vector3.Distance(points[i], points[i + 1]);
                if (along > from + 1e-3f && along < to - 1e-3f) result.Add(points[i + 1]);
            }
            result.Add(At(points, to, out _));
            return result;
        }

        /// <summary>Which way and how far each point moves when the line is offset by one metre to its right, with mitred joints.</summary>
        public static Vector3[] Mitres(IReadOnlyList<Vector3> points, bool closed, float maxMitre = 3f)
        {
            int n = points.Count;
            var result = new Vector3[n];
            if (n < 2) return result;
            Vector3 Normal(int a, int b) => RightOf(Flat(points[b] - points[a]));
            for (int i = 0; i < n; i++)
            {
                bool hasPrevious = closed || i > 0, hasNext = closed || i < n - 1;
                if (!hasPrevious) { result[i] = Normal(i, i + 1); continue; }
                if (!hasNext) { result[i] = Normal(i - 1, i); continue; }
                Vector3 before = Normal((i + n - 1) % n, i), after = Normal(i, (i + 1) % n);
                Vector3 mitre = (before + after) / Mathf.Max(1f + Vector3.Dot(before, after), 1e-3f);
                result[i] = Vector3.ClampMagnitude(mitre, maxMitre);
            }
            return result;
        }

        /// <summary>
        /// The line offset by <paramref name="distance"/> metres to the right of travel (negative: left),
        /// without the loops that an offset grows at corners sharper than it is far.
        /// </summary>
        public static List<Vector3> Offset(IReadOnlyList<Vector3> points, float distance, bool closed)
        {
            Vector3[] mitres = Mitres(points, closed);
            var result = new List<Vector3>(points.Count);
            for (int i = 0; i < points.Count; i++) result.Add(points[i] + mitres[i] * distance);
            return RemoveLoops(result, closed);
        }

        /// <summary>Cuts off every loop where the line crosses itself; a closed polygon keeps its largest part.</summary>
        public static List<Vector3> RemoveLoops(List<Vector3> points, bool closed)
        {
            for (int guard = points.Count * 2; guard > 0; guard--)
            {
                if (!FindCrossing(points, closed, out int i, out int j, out Vector3 at)) break;
                // Segments i and j cross: the loop is the points i+1..j.
                var loop = new List<Vector3> { at };
                for (int k = i + 1; k <= j; k++) loop.Add(points[k]);
                var rest = new List<Vector3>();
                for (int k = 0; k <= i; k++) rest.Add(points[k]);
                rest.Add(at);
                for (int k = j + 1; k < points.Count; k++) rest.Add(points[k]);
                points = closed && Mathf.Abs(SignedArea(loop)) > Mathf.Abs(SignedArea(rest)) ? loop : rest;
            }
            return RemoveRepeats(points, closed);
        }

        static List<Vector3> RemoveRepeats(List<Vector3> points, bool closed)
        {
            const float gap = 0.02f;
            var result = new List<Vector3>(points.Count);
            foreach (Vector3 p in points)
                if (result.Count == 0 || Flat(p - result[^1]).magnitude > gap) result.Add(p);
            if (closed)
                while (result.Count > 1 && Flat(result[0] - result[^1]).magnitude <= gap) result.RemoveAt(result.Count - 1);
            return result;
        }

        static bool FindCrossing(List<Vector3> points, bool closed, out int first, out int second, out Vector3 at)
        {
            int segments = closed ? points.Count : points.Count - 1;
            for (first = 0; first < segments; first++)
            {
                Vector3 a = points[first], b = points[(first + 1) % points.Count];
                for (second = first + 2; second < segments; second++)
                {
                    if (closed && first == 0 && second == segments - 1) continue; // neighbours round the closure
                    if (Crossing(a, b, points[second], points[(second + 1) % points.Count], out at)) return true;
                }
            }
            first = second = 0;
            at = default;
            return false;
        }

        /// <summary>Do the segments a-b and c-d cross (touching at an end does not count)?</summary>
        public static bool Crossing(Vector3 a, Vector3 b, Vector3 c, Vector3 d, out Vector3 at)
        {
            at = default;
            float rx = b.x - a.x, rz = b.z - a.z, sx = d.x - c.x, sz = d.z - c.z;
            float cross = rx * sz - rz * sx;
            if (Mathf.Abs(cross) < 1e-6f) return false;
            float t = ((c.x - a.x) * sz - (c.z - a.z) * sx) / cross;
            float u = ((c.x - a.x) * rz - (c.z - a.z) * rx) / cross;
            if (t <= 1e-4f || t >= 1f - 1e-4f || u <= 1e-4f || u >= 1f - 1e-4f) return false;
            at = a + (b - a) * t;
            return true;
        }

        public static float SignedArea(IReadOnlyList<Vector3> polygon)
        {
            float area = 0f;
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector3 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
                area += a.x * b.z - b.x * a.z;
            }
            return area / 2f;
        }

        public static bool Contains(IReadOnlyList<Vector3> polygon, Vector3 point)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector3 a = polygon[i], b = polygon[j];
                if ((a.z > point.z) != (b.z > point.z) && point.x < (b.x - a.x) * (point.z - a.z) / (b.z - a.z) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        public static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            float dx = b.x - a.x, dz = b.z - a.z;
            float lengthSq = dx * dx + dz * dz;
            float t = lengthSq > 1e-8f ? Mathf.Clamp01(((p.x - a.x) * dx + (p.z - a.z) * dz) / lengthSq) : 0f;
            float ex = p.x - (a.x + dx * t), ez = p.z - (a.z + dz * t);
            return Mathf.Sqrt(ex * ex + ez * ez);
        }

        public static float Distance(IReadOnlyList<Vector3> line, Vector3 point, bool closed = false)
        {
            float best = float.PositiveInfinity;
            int segments = closed ? line.Count : line.Count - 1;
            for (int i = 0; i < segments; i++)
                best = Mathf.Min(best, DistanceToSegment(point, line[i], line[(i + 1) % line.Count]));
            return best;
        }

        /// <summary>Does any edge of the polygons cross, or does one lie inside the other?</summary>
        public static bool Overlap(IReadOnlyList<Vector3> a, IReadOnlyList<Vector3> b)
        {
            for (int i = 0; i < a.Count; i++)
                for (int j = 0; j < b.Count; j++)
                    if (Crossing(a[i], a[(i + 1) % a.Count], b[j], b[(j + 1) % b.Count], out _)) return true;
            return a.Count > 0 && b.Count > 0 && (Contains(a, b[0]) || Contains(b, a[0]));
        }

        public static bool IsSimple(List<Vector3> polygon) => !FindCrossing(polygon, true, out _, out _, out _);

        /// <summary>Triangle indices of a simple polygon of either direction (ear clipping).</summary>
        public static List<int> Triangulate(IReadOnlyList<Vector3> polygon)
        {
            var triangles = new List<int>();
            var left = new List<int>(polygon.Count);
            for (int i = 0; i < polygon.Count; i++) left.Add(i);
            float sign = SignedArea(polygon) >= 0f ? 1f : -1f;
            float Turn(int a, int b, int c) =>
                sign * ((polygon[b].x - polygon[a].x) * (polygon[c].z - polygon[b].z) - (polygon[b].z - polygon[a].z) * (polygon[c].x - polygon[b].x));

            for (int guard = polygon.Count * polygon.Count, at = 0; left.Count > 3 && guard > 0; guard--)
            {
                int n = left.Count;
                int a = left[(at + n - 1) % n], b = left[at % n], c = left[(at + 1) % n];
                bool ear = Turn(a, b, c) > 0f;
                for (int k = 0; ear && k < n; k++)
                {
                    int q = left[k];
                    if (q == a || q == b || q == c) continue;
                    if (Turn(a, b, q) >= 0f && Turn(b, c, q) >= 0f && Turn(c, a, q) >= 0f) ear = false;
                }
                if (!ear) { at = (at + 1) % n; continue; }
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
                left.RemoveAt(at % n);
                at %= left.Count;
            }
            for (int i = 1; i < left.Count - 1; i++)
            {
                triangles.Add(left[0]); triangles.Add(left[i]); triangles.Add(left[i + 1]);
            }
            return triangles;
        }
    }
}
