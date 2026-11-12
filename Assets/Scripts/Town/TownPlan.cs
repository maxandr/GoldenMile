using System;
using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Town
{
    public enum LotKind { House, Bar, EndBlock, Hospital, Prison }

    public enum PropKind { StreetLamp, Tree, Hydrant }

    /// <summary>
    /// A building plot. <see cref="position"/> is the middle of the building's front on the
    /// building line (ground level); <see cref="yaw"/> turns the module (which faces +Z, towards
    /// its street) to face the street. <see cref="variant"/> picks the module from the kit's list.
    /// A hospital or prison lot stands for <see cref="TownPlanSettings.CivicLots"/> plots side by side.
    /// </summary>
    [Serializable]
    public struct Lot
    {
        public LotKind kind;
        public int variant;
        public Vector3 position;
        public float yaw;

        public Quaternion Rotation => Quaternion.Euler(0f, yaw, 0f);
        public Vector3 Facing => Rotation * Vector3.forward;
        public bool IsCivic => kind is LotKind.Hospital or LotKind.Prison;
        public bool IsIrishPub => kind == LotKind.Bar && variant == 1;
    }

    [Serializable]
    public struct Prop
    {
        public PropKind kind;
        public Vector3 position;
        public float yaw;
    }

    /// <summary>
    /// A piece of street between two junctions or a junction and a dead end (centre line): straight from
    /// <see cref="a"/> to <see cref="b"/>, or through <see cref="bends"/> on the way.
    /// </summary>
    [Serializable]
    public struct StreetSegment
    {
        public Vector3 a, b;
        public Vector3[] bends;

        /// <summary>The whole centre line, from <see cref="a"/> to <see cref="b"/>.</summary>
        public Vector3[] Points
        {
            get
            {
                int count = bends?.Length ?? 0;
                var points = new Vector3[count + 2];
                points[0] = a;
                if (count > 0) bends.CopyTo(points, 1);
                points[^1] = b;
                return points;
            }
        }
    }

    /// <summary>Where streets meet. Which way they leave is found from the streets themselves (<see cref="TownPlan.ArmsAt"/>).</summary>
    [Serializable]
    public struct Junction
    {
        public Vector3 position;
    }

    /// <summary>A street leaving a junction.</summary>
    public struct JunctionArm
    {
        public int street;
        /// <summary>The street's <see cref="StreetSegment.a"/> end is at this junction.</summary>
        public bool atStart;
        public Vector3 direction;
        /// <summary>How far from the junction's centre the ordinary street starts; the crossing is just inside this.</summary>
        public float setback;
    }

    [Serializable]
    public struct Wall
    {
        public Vector3 a, b;
        public float height;
    }

    /// <summary>A flat closed outline (it does not repeat its first point).</summary>
    [Serializable]
    public struct Outline
    {
        public Vector3[] points;
    }

    /// <summary>
    /// A house built along a line (<see cref="Walls.WallMesher"/>): <see cref="outline"/> is closed, its first
    /// <see cref="frontPoints"/> points run along the street. Only that side has windows and doors.
    /// </summary>
    [Serializable]
    public struct HousePlan
    {
        public Vector3[] outline;
        public int frontPoints;
        public int floors;
        public int brick;
        public int seed;
        public Vector3[] doors;
    }

    /// <summary>A walkable box on the street level, turned by <see cref="yaw"/> degrees about Y.</summary>
    public struct PedestrianArea
    {
        public Vector3 center;
        public Vector3 size;
        public float yaw;

        public Quaternion Rotation => Quaternion.Euler(0f, yaw, 0f);
    }

    /// <summary>
    /// Everything the town is made of, as data: streets, building plots, street furniture, the
    /// boundary and the spawn point. A planner computes it from a seed;
    /// <see cref="TownAssembler"/> turns it into GameObjects from a <see cref="TownKit"/>.
    /// Keeping the plan separate from the geometry is what lets the town later be generated at
    /// runtime from a seed shared over the network (Docs/Decisions/0009-modular-town.md).
    /// </summary>
    [Serializable]
    public class TownPlan
    {
        // Street cross-section, measured from the original Blender street (metres from the centre line).
        public const float RoadHalfWidth = 4f;
        public const float CurbHalfWidth = 4.25f;
        public const float SidewalkHalfWidth = 7.6f;
        public const float BuildingLine = 6.45f;
        public const float RoadHeight = 0.02f;
        public const float CurbHeight = 0.17f;
        public const float SidewalkHeight = 0.15f;
        /// <summary>Zebra crossings start and end this far inside the junction's arm (from the road's corner and the sidewalk's edge).</summary>
        public const float ZebraInset = 0.6f;
        /// <summary>How far from the curb people walk on the sidewalk, so nobody's body hangs over the road.</summary>
        public const float CurbClearance = 0.3f;
        const float MaxSetback = 24f;
        /// <summary>Most degrees of the outside of a turn one sidewalk box covers (<see cref="PedestrianAreas"/>).</summary>
        const float MaxCornerSlice = 20f;

        public int seed;
        public Bounds bounds;
        public List<StreetSegment> streets = new();
        public List<Junction> junctions = new();
        public List<Lot> lots = new();
        public List<HousePlan> houses = new();
        public List<Outline> parks = new();
        public List<Prop> props = new();
        public List<Wall> walls = new();
        /// <summary>The boundary of a town that is not a rectangle; no points: the town fills <see cref="bounds"/>.</summary>
        public Outline outline;
        /// <summary>
        /// Whether <paramref name="point"/> is inside the boundary wall (the play area), at least <paramref name="margin"/> m
        /// from it. Height is ignored.
        /// </summary>
        public bool IsInside(Vector3 point, float margin = 0f)
        {
            if (outline.points is { Length: >= 3 })
                return PolyLine.Contains(outline.points, point) && PolyLine.Distance(outline.points, point, true) >= margin;
            return point.x >= bounds.min.x + margin && point.x <= bounds.max.x - margin
                && point.z >= bounds.min.z + margin && point.z <= bounds.max.z - margin;
        }

        /// <summary>A random point on a street or its sidewalks (not on a stoop or in a yard): up to <paramref name="reach"/> m from a street's centre line.</summary>
        public Vector3 RandomStreetPoint(System.Random rng, float reach)
        {
            StreetSegment street = streets[rng.Next(streets.Count)];
            Vector3[] line = street.Points;
            Vector3 p = PolyLine.At(line, (float)rng.NextDouble() * PolyLine.Length(line), out Vector3 direction);
            float side = ((float)rng.NextDouble() * 2f - 1f) * reach;
            return p + PolyLine.RightOf(direction) * side;
        }

        public Vector3 spawnPoint;
        public float spawnYaw;
        /// <summary>Index in <see cref="lots"/> of the bar the players start in front of.</summary>
        public int spawnBar = -1;
        /// <summary>The island bar (a sunken basin with a stepping-stone course); see <see cref="HasIsland"/>.</summary>
        public IslandPlan island = new();
        public bool HasIsland => island != null && island.exists;

        [NonSerialized] List<JunctionArm>[] arms;
        [NonSerialized] float[] setbackA, setbackB;

        /// <summary>Is there a junction at this point of a street's centre line?</summary>
        public bool IsJunction(Vector3 point) => JunctionAt(point) >= 0;

        public int JunctionAt(Vector3 point)
        {
            for (int i = 0; i < junctions.Count; i++)
                if ((junctions[i].position - point).sqrMagnitude < 0.01f) return i;
            return -1;
        }

        /// <summary>The streets leaving a junction, counter-clockwise seen from above.</summary>
        public IReadOnlyList<JunctionArm> ArmsAt(int junction)
        {
            ComputeArms();
            return arms[junction];
        }

        /// <summary>How far along the street, from its a or b end, the ordinary street starts (0 at a dead end).</summary>
        public float SetbackAt(int street, bool atStart)
        {
            ComputeArms();
            return atStart ? setbackA[street] : setbackB[street];
        }

        void ComputeArms()
        {
            if (arms != null) return;
            arms = new List<JunctionArm>[junctions.Count];
            setbackA = new float[streets.Count];
            setbackB = new float[streets.Count];
            for (int j = 0; j < arms.Length; j++) arms[j] = new List<JunctionArm>();
            for (int s = 0; s < streets.Count; s++)
            {
                Vector3[] points = streets[s].Points;
                int ja = JunctionAt(points[0]), jb = JunctionAt(points[^1]);
                if (ja >= 0) arms[ja].Add(new JunctionArm { street = s, atStart = true, direction = (points[1] - points[0]).normalized });
                if (jb >= 0) arms[jb].Add(new JunctionArm { street = s, atStart = false, direction = (points[^2] - points[^1]).normalized });
            }
            foreach (var list in arms)
            {
                list.Sort((p, q) => Angle(p.direction).CompareTo(Angle(q.direction)));
                int n = list.Count;
                for (int i = 0; i < n; i++)
                {
                    // Far enough out that the sidewalks of neighbouring streets do not run into each other.
                    float previous = Between(list[(i + n - 1) % n].direction, list[i].direction, n);
                    float next = Between(list[i].direction, list[(i + 1) % n].direction, n);
                    JunctionArm arm = list[i];
                    arm.setback = Mathf.Max(SidewalkHalfWidth, ClearOf(previous), ClearOf(next));
                    list[i] = arm;
                    if (arm.atStart) setbackA[arm.street] = arm.setback;
                    else setbackB[arm.street] = arm.setback;
                }
            }
        }

        static float Angle(Vector3 direction) => Mathf.Atan2(direction.z, direction.x);

        /// <summary>The angle (degrees) going counter-clockwise from one street's direction to the next one's.</summary>
        static float Between(Vector3 from, Vector3 to, int armCount)
        {
            if (armCount < 2) return 360f;
            return Mathf.Repeat((Angle(to) - Angle(from)) * Mathf.Rad2Deg, 360f);
        }

        static float ClearOf(float angle) =>
            angle >= 180f || angle < 1f ? 0f : Mathf.Min(SidewalkHalfWidth / Mathf.Tan(angle * 0.5f * Mathf.Deg2Rad), MaxSetback);

        /// <summary>Where two neighbouring streets' edges, each <paramref name="width"/> from their centre lines, meet: the left of the first, the right of the second.</summary>
        public static Vector3 CornerBetween(Vector3 center, JunctionArm first, JunctionArm second, float width)
        {
            Vector3 n0 = -PolyLine.RightOf(first.direction), n1 = PolyLine.RightOf(second.direction);
            return center + (n0 + n1) * (width / Mathf.Max(1f + Vector3.Dot(n0, n1), 0.2f));
        }

        /// <summary>The outline of a junction at the given half-width of its streets, counter-clockwise.</summary>
        public List<Vector3> JunctionOutline(int junction, float width)
        {
            var result = new List<Vector3>();
            var list = ArmsAt(junction);
            Vector3 center = junctions[junction].position;
            for (int i = 0; i < list.Count; i++)
            {
                JunctionArm arm = list[i];
                Vector3 right = PolyLine.RightOf(arm.direction);
                result.Add(center + arm.direction * arm.setback + right * width);
                result.Add(center + arm.direction * arm.setback - right * width);
                result.Add(CornerBetween(center, arm, list[(i + 1) % list.Count], width));
            }
            return result;
        }

        /// <summary>
        /// Where people may walk outdoors: the sidewalks, their corners at the junctions and the zebra
        /// crossings joining them, as flat boxes (y = 0, overlapping where they join).
        /// Buildings standing on them are not cut out.
        /// </summary>
        public List<PedestrianArea> PedestrianAreas()
        {
            const float R = RoadHalfWidth, S = SidewalkHalfWidth, Inner = CurbHalfWidth + CurbClearance;
            var areas = new List<PedestrianArea>();

            void Add(Vector3 origin, Vector3 dir, float t0, float t1, float c0, float c1)
            {
                if (t1 <= t0) return;
                Vector3 right = PolyLine.RightOf(dir);
                areas.Add(new PedestrianArea
                {
                    center = PolyLine.Flat(origin + dir * ((t0 + t1) / 2f) + right * ((c0 + c1) / 2f)),
                    size = new Vector3(c1 - c0, 0f, t1 - t0),
                    yaw = Quaternion.LookRotation(dir).eulerAngles.y,
                });
            }

            for (int s = 0; s < streets.Count; s++)
            {
                Vector3[] points = streets[s].Points;
                float length = PolyLine.Length(points);
                List<Vector3> line = PolyLine.Slice(points, SetbackAt(s, true), length - SetbackAt(s, false));
                for (int i = 0; i + 1 < line.Count; i++)
                {
                    Vector3 dir = line[i + 1] - line[i];
                    float len = dir.magnitude;
                    if (len < 1e-3f) continue;
                    dir /= len;
                    // A little longer than the piece, to close the wedge between pieces at a bend.
                    float extra = line.Count > 2 ? 0.5f : 0f;
                    Add(line[i], dir, -extra, len + extra, Inner, S);
                    Add(line[i], dir, -extra, len + extra, -S, -Inner);
                }
            }

            for (int j = 0; j < junctions.Count; j++)
            {
                var list = ArmsAt(j);
                Vector3 center = junctions[j].position;
                for (int i = 0; i < list.Count; i++)
                {
                    JunctionArm arm = list[i], next = list[(i + 1) % list.Count];
                    Add(center, arm.direction, arm.setback - (S - R) + ZebraInset, arm.setback - ZebraInset, -Inner - 0.1f, Inner + 0.1f);

                    float angle = Between(arm.direction, next.direction, list.Count);
                    float start = angle < 178f ? Inner / Mathf.Tan(angle * 0.5f * Mathf.Deg2Rad) : 0f;
                    Add(center, arm.direction, start, arm.setback, -S, -Inner);
                    Add(center, next.direction, start, next.setback, Inner, S);
                    if (angle <= 182f) continue;

                    // The outside of a turn: the sector between the ends of the two sidewalks, filled slice by
                    // slice. One box along the line halfway between them leaves the sector's sides uncovered near
                    // the curb on a sharp turn (it starts Inner out along that line, the sides come nearer), and
                    // that gap cuts the sidewalk in two for the townsfolk.
                    float turn = angle - 180f;
                    Vector3 from = -PolyLine.RightOf(arm.direction);
                    float sign = Vector3.Dot(Quaternion.AngleAxis(turn * 0.5f, Vector3.up) * from, arm.direction + next.direction) <= 0f ? 1f : -1f;
                    int slices = Mathf.CeilToInt(turn / MaxCornerSlice);
                    float half = turn / slices * 0.5f;
                    float cos = Mathf.Cos(half * Mathf.Deg2Rad), wide = S * Mathf.Sin(half * Mathf.Deg2Rad) + 0.5f;
                    for (int k = 0; k < slices; k++)
                    {
                        Vector3 middle = Quaternion.AngleAxis(sign * (2 * k + 1) * half, Vector3.up) * from;
                        Add(center, middle, Inner * cos, S / cos, -wide, wide);
                    }
                }
            }
            return areas;
        }

        /// <summary>Can every street be driven and walked to from every other, so that no bar is cut off?</summary>
        public bool AllStreetsConnected()
        {
            if (streets.Count == 0) return false;
            var parent = new int[junctions.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int x)
            {
                while (parent[x] != x) x = parent[x] = parent[parent[x]];
                return x;
            }
            foreach (var street in streets)
            {
                int a = JunctionAt(street.a), b = JunctionAt(street.b);
                if (a >= 0 && b >= 0) parent[Find(a)] = Find(b);
            }
            for (int i = 1; i < parent.Length; i++)
                if (Find(i) != Find(0)) return false;
            return true;
        }
    }
}
