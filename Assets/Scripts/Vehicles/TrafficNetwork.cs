using System.Collections.Generic;
using GoldenMile.Town;
using UnityEngine;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// One-way path for cars: a street lane, or a connector across a junction or round a dead end
    /// (<see cref="Zone"/> is set on connectors only). Distances along it (s) are metres from its start.
    /// </summary>
    public sealed class TrafficLane
    {
        public readonly Vector3[] Points;
        readonly float[] distances;
        public readonly float Length;
        /// <summary>Where a car can go from the end of this lane.</summary>
        public readonly List<TrafficLane> Next = new();
        /// <summary>Cars whose rear axle is on this lane (server's driving state).</summary>
        public readonly List<CarDriver> Cars = new();

        public TrafficZone Zone;
        /// <summary>Connector only: the street lane it leads to.</summary>
        public TrafficLane Exit;
        /// <summary>Street lane only: the other lane of the same street.</summary>
        public TrafficLane Opposite;
        /// <summary>Connector only: connectors of the same zone that may not be driven at the same time.</summary>
        public readonly HashSet<TrafficLane> Conflicts = new();
        /// <summary>Tightest radius of the lane (m).</summary>
        public float MinRadius = float.PositiveInfinity;
        /// <summary>Connector round a dead end: not followed, the car turns in three legs.</summary>
        public bool IsTurnaround;
        /// <summary>Turnaround only: the end of the street's centre line.</summary>
        public Vector3 StreetEnd;

        public bool IsConnector => Zone != null;

        public TrafficLane(params Vector3[] points)
        {
            Points = points;
            distances = new float[points.Length];
            for (int i = 1; i < points.Length; i++)
                distances[i] = distances[i - 1] + Vector3.Distance(points[i - 1], points[i]);
            Length = distances[^1];
        }

        public Vector3 PointAt(float s)
        {
            int i = SegmentAt(s);
            float span = distances[i + 1] - distances[i];
            return Vector3.Lerp(Points[i], Points[i + 1], span > 0f ? (s - distances[i]) / span : 0f);
        }

        public Vector3 TangentAt(float s)
        {
            int i = SegmentAt(s);
            return (Points[i + 1] - Points[i]).normalized;
        }

        /// <summary>The distance along the lane nearest to a point; <paramref name="overrun"/> &gt; 0 if the point is past the end.</summary>
        public float Project(Vector3 point, out float overrun)
        {
            float best = float.PositiveInfinity, result = 0f;
            for (int i = 0; i < Points.Length - 1; i++)
            {
                Vector3 a = Points[i], ab = Points[i + 1] - a;
                ab.y = 0f;
                Vector3 ap = point - a;
                ap.y = 0f;
                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
                float d = (ap - ab * t).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                result = Mathf.Lerp(distances[i], distances[i + 1], t);
            }
            Vector3 toEnd = point - Points[^1];
            toEnd.y = 0f;
            overrun = Vector3.Dot(toEnd, TangentAt(Length));
            return result;
        }

        int SegmentAt(float s)
        {
            int i = 0;
            while (i < Points.Length - 2 && s > distances[i + 1]) i++;
            return i;
        }
    }

    /// <summary>
    /// A junction or dead end: who may drive which connector now. First come, first served; a car
    /// also waits for those ahead of it in the queue whose connector conflicts with its own, so
    /// nobody starves. Connectors that do not touch (opposite straights, opposite right turns) run together.
    /// </summary>
    public sealed class TrafficZone
    {
        readonly List<(object car, TrafficLane path)> holders = new();
        readonly List<(object car, TrafficLane path)> waiting = new();

        /// <summary>Joins the queue if needed; true once the car may enter (it then holds the zone until <see cref="Release"/>).</summary>
        public bool TryEnter(object car, TrafficLane path)
        {
            foreach (var h in holders)
            {
                if (h.car == car) return true;
                if (h.path.Conflicts.Contains(path)) { Enqueue(car, path); return false; }
            }
            foreach (var w in waiting)
            {
                if (w.car == car) break;
                if (w.path.Conflicts.Contains(path)) { Enqueue(car, path); return false; }
            }
            Withdraw(car);
            holders.Add((car, path));
            return true;
        }

        /// <summary>Leaves the queue (the way out is full): the car does not hold up the others meanwhile.</summary>
        public void Withdraw(object car) => waiting.RemoveAll(w => w.car == car);

        public void Release(object car)
        {
            holders.RemoveAll(h => h.car == car);
            Withdraw(car);
        }

        void Enqueue(object car, TrafficLane path)
        {
            foreach (var w in waiting)
                if (w.car == car) return;
            waiting.Add((car, path));
        }
    }

    /// <summary>
    /// The lanes cars drive on, computed from the town plan: a right-hand lane each way on every
    /// street, connectors for every way through every junction and a turnaround at every dead end.
    /// Plain data derived from the plan, so it follows whatever town the seed generates.
    /// </summary>
    public sealed class TrafficNetwork
    {
        /// <summary>Middle of a lane from the street's centre line: the middle of its half of the road.</summary>
        const float LaneOffset = TownPlan.RoadHalfWidth / 2f;
        /// <summary>A lane ends this far from a dead end, leaving room for a three-point turn.</summary>
        const float TurnaroundLength = 12f;
        /// <summary>Connectors whose centre lines come closer than this (m) cannot be driven together.</summary>
        const float ConflictGap = 2.6f;
        const int CurveSteps = 12;

        readonly List<TrafficLane> streetLanes = new();
        readonly System.Random random;

        public IReadOnlyList<TrafficLane> StreetLanes => streetLanes;

        public TrafficNetwork(TownPlan plan)
        {
            random = new System.Random(plan.seed);
            var incoming = new Dictionary<int, List<TrafficLane>>();
            var outgoing = new Dictionary<int, List<TrafficLane>>();
            for (int i = 0; i < plan.junctions.Count; i++)
            {
                incoming[i] = new List<TrafficLane>();
                outgoing[i] = new List<TrafficLane>();
            }

            for (int s = 0; s < plan.streets.Count; s++)
            {
                StreetSegment street = plan.streets[s];
                int ja = plan.JunctionAt(street.a), jb = plan.JunctionAt(street.b);
                float startAtA = ja >= 0 ? plan.SetbackAt(s, true) : TurnaroundLength;
                float startAtB = jb >= 0 ? plan.SetbackAt(s, false) : TurnaroundLength;
                Vector3[] line = street.Points;
                var forward = StreetLane(line, startAtA, startAtB);
                System.Array.Reverse(line);
                var backward = StreetLane(line, startAtB, startAtA);
                forward.Opposite = backward;
                backward.Opposite = forward;
                streetLanes.Add(forward);
                streetLanes.Add(backward);
                if (jb >= 0) { incoming[jb].Add(forward); outgoing[jb].Add(backward); }
                else Turnaround(forward, backward, street.b);
                if (ja >= 0) { incoming[ja].Add(backward); outgoing[ja].Add(forward); }
                else Turnaround(backward, forward, street.a);
            }

            for (int i = 0; i < plan.junctions.Count; i++)
                ConnectJunction(incoming[i], outgoing[i]);
        }

        /// <summary>Picks where to go from the end of a lane; straight on is as likely as both turns together.</summary>
        public TrafficLane Choose(TrafficLane lane)
        {
            float total = 0f;
            foreach (var next in lane.Next) total += Weight(lane, next);
            float pick = (float)random.NextDouble() * total;
            foreach (var next in lane.Next)
            {
                pick -= Weight(lane, next);
                if (pick <= 0f) return next;
            }
            return lane.Next[^1];
        }

        /// <summary>A random free spot on a street lane, at least <paramref name="spacing"/> from the other cars on it.</summary>
        public bool TrySpawn(float spacing, out TrafficLane lane, out float s) => TrySpawn(spacing, null, out lane, out s);

        /// <summary>As above, and only at a spot <paramref name="accept"/> (a world position on the lane; null: any) allows.</summary>
        public bool TrySpawn(float spacing, System.Predicate<Vector3> accept, out TrafficLane lane, out float s)
        {
            for (int i = 0; i < 200; i++)
            {
                lane = streetLanes[random.Next(streetLanes.Count)];
                s = 4f + (float)random.NextDouble() * Mathf.Max(0f, lane.Length - 16f);
                if (accept != null && !accept(lane.PointAt(s))) continue;
                bool free = true;
                foreach (var car in lane.Cars)
                    if (Mathf.Abs(car.LaneDistance - s) < spacing) { free = false; break; }
                if (free) return true;
            }
            lane = null;
            s = 0f;
            return false;
        }

        static float Weight(TrafficLane from, TrafficLane connector) =>
            float.IsInfinity(connector.MinRadius) ? 2f : 1f;

        /// <summary>The right-hand lane along a centre line, from <paramref name="start"/> metres after its beginning to <paramref name="end"/> before its end.</summary>
        static TrafficLane StreetLane(IReadOnlyList<Vector3> line, float start, float end)
        {
            List<Vector3> part = PolyLine.Slice(line, start, PolyLine.Length(line) - end);
            Vector3[] mitres = PolyLine.Mitres(part, false);
            var points = new Vector3[part.Count];
            for (int i = 0; i < points.Length; i++) points[i] = part[i] + mitres[i] * LaneOffset + Vector3.up * TownPlan.RoadHeight;
            return new TrafficLane(points);
        }

        static void Turnaround(TrafficLane into, TrafficLane outOf, Vector3 streetEnd)
        {
            var connector = new TrafficLane(into.Points[^1], outOf.Points[0])
            {
                Zone = new TrafficZone(),
                Exit = outOf,
                IsTurnaround = true,
                StreetEnd = streetEnd,
                MinRadius = 1f, // arrive at walking pace
            };
            connector.Conflicts.Add(connector); // one at a time
            connector.Next.Add(outOf);
            into.Next.Add(connector);
        }

        static void ConnectJunction(List<TrafficLane> incoming, List<TrafficLane> outgoing)
        {
            var zone = new TrafficZone();
            var connectors = new List<TrafficLane>();
            foreach (var from in incoming)
                foreach (var to in outgoing)
                {
                    if (to == from.Opposite) continue; // no U-turns at a junction
                    var connector = Connector(from, to);
                    connector.Zone = zone;
                    connector.Exit = to;
                    connector.Next.Add(to);
                    from.Next.Add(connector);
                    connectors.Add(connector);
                }
            for (int i = 0; i < connectors.Count; i++)
                for (int j = i + 1; j < connectors.Count; j++)
                    if (Closest(connectors[i], connectors[j]) < ConflictGap)
                    {
                        connectors[i].Conflicts.Add(connectors[j]);
                        connectors[j].Conflicts.Add(connectors[i]);
                    }
        }

        /// <summary>Straight, or a quadratic curve with its control point where the two lanes' lines meet.</summary>
        static TrafficLane Connector(TrafficLane from, TrafficLane to)
        {
            Vector3 p0 = from.Points[^1], p2 = to.Points[0];
            Vector3 dirIn = from.TangentAt(from.Length), dirOut = to.TangentAt(0f);
            Vector3 acrossOut = Vector3.Cross(Vector3.up, dirOut);
            float denominator = Vector3.Dot(dirIn, acrossOut);
            if (Mathf.Abs(denominator) < 0.01f) return new TrafficLane(p0, p2);

            Vector3 control = p0 + dirIn * (Vector3.Dot(p2 - p0, acrossOut) / denominator);
            var points = new Vector3[CurveSteps + 1];
            for (int i = 0; i <= CurveSteps; i++)
            {
                float t = i / (float)CurveSteps, u = 1f - t;
                points[i] = u * u * p0 + 2f * u * t * control + t * t * p2;
            }
            // The tightest point of such a symmetric curve is its middle.
            Vector3 first = 2f * (0.5f * (p2 - p0));
            Vector3 second = 2f * (p0 - 2f * control + p2);
            float speed = first.magnitude;
            float area = Vector3.Cross(first, second).magnitude;
            return new TrafficLane(points) { MinRadius = area > 1e-4f ? speed * speed * speed / area : float.PositiveInfinity };
        }

        static float Closest(TrafficLane a, TrafficLane b)
        {
            float best = float.PositiveInfinity;
            const float step = 0.5f;
            for (float sa = 0f; sa <= a.Length; sa += step)
            {
                Vector3 pa = a.PointAt(sa);
                for (float sb = 0f; sb <= b.Length; sb += step)
                    best = Mathf.Min(best, (pa - b.PointAt(sb)).sqrMagnitude);
            }
            return Mathf.Sqrt(best);
        }
    }
}
