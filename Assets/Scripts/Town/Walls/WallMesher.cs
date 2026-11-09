using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace GoldenMile.Town.Walls
{
    /// <summary>How a wall is made up; together with its paths and seed this fully decides its geometry.</summary>
    [Serializable]
    public class WallSpec
    {
        [Range(1, 12)] public int floors = 4;
        [Tooltip("Metres per bay. Bays share out each stretch of wall evenly, so the real width is at least this.")]
        [Min(3f)] public float bayWidth = 3.7f;
        [Tooltip("Index in WallKit.bricks.")]
        [Min(0)] public int brick;
        [Tooltip("Chance that a bay of a storey has no window.")]
        [Range(0f, 1f)] public float blankChance = 0.1f;
        public int seed = 1;
    }

    /// <summary>The result of <see cref="WallMesher.Build"/>, in the same space as the input points.</summary>
    public sealed class WallGeometry
    {
        public Mesh mesh;
        public Material[] materials;
        /// <summary>Plain faces to walk along: the wall a little in front of its details, roof, door steps.</summary>
        public Mesh collision;
        public readonly List<Vector3> lamps = new();
    }

    /// <summary>
    /// Turns wall paths into a mesh. The brick body and the mouldings are swept along the path with mitred
    /// corners, so two walls meet at any angle; windows and doors are kit meshes set into evenly shared
    /// bays and bent along the path. Plain runtime code with no editor API and no UnityEngine.Random: the
    /// same input always gives the same wall, so generated towns can build walls on every client.
    /// </summary>
    public static class WallMesher
    {
        public const float GroundHeight = 4f, FloorHeight = 3f;
        const float Parapet = 1.1f, Thickness = 0.3f;
        /// <summary>No bay comes closer than this to a corner or an open end (the corner pillar).</summary>
        const float EndMargin = 0.35f;
        /// <summary>The walkable wall face stands this far in front of the brick, over plinth and sills.</summary>
        const float CollisionOffset = 0.15f;
        /// <summary>Half the width of a window's or door's panels, and how far they may be from the curve: the glass stands 3 cm in front of the wall.</summary>
        const float PanelHalfWidth = 0.65f, MaxPanelSag = 0.03f;

        struct Bay
        {
            public WallPath.Run run;
            public float s;
            public bool door;
            /// <summary>Straight enough here for a window or a door (<see cref="IsFlatEnough"/>); a tighter bend stays plain brick.</summary>
            public bool flat;
        }

        /// <param name="doors">Points near which the ground floor has a door (each takes the nearest bay that is straight enough).</param>
        public static WallGeometry Build(IReadOnlyList<WallPath> paths, WallSpec spec, IReadOnlyList<Vector3> doors, WallKit kit)
        {
            var random = new Random(spec.seed);
            var visual = new MeshBuilder();
            var solid = new MeshBuilder();
            var result = new WallGeometry();

            int floors = Mathf.Max(1, spec.floors);
            float eaves = GroundHeight + (floors - 1) * FloorHeight;
            float top = eaves + Parapet;
            Material brick = kit.bricks[Mathf.Clamp(spec.brick, 0, kit.bricks.Length - 1)];

            var bays = LayOutBays(paths, spec.bayWidth);
            MarkDoors(bays, doors);

            foreach (WallPath path in paths)
            {
                float y = path.BaseY;
                foreach (WallPath.Run run in path.runs)
                {
                    Sweep(visual, brick, run, y, path.IsClosed
                        ? new[] { P(0f, 0f), P(0f, top), P(-Thickness, top), P(-Thickness, top - 0.05f) }
                        : new[] { P(0f, 0f), P(0f, top), P(-Thickness, top), P(-Thickness, 0f) });
                    Sweep(solid, null, run, y, path.IsClosed
                        ? new[] { P(CollisionOffset, 0f), P(CollisionOffset, top), P(0f, top) }
                        : new[] { P(CollisionOffset, 0f), P(CollisionOffset, top), P(-Thickness, top), P(-Thickness, 0f) });

                    Band(visual, kit.stone, run, y, 0f, 0.62f, 0.1f);
                    if (floors > 1) Band(visual, kit.stone, run, y, GroundHeight - 0.12f, GroundHeight + 0.1f, 0.15f);
                    Sweep(visual, kit.trim, run, y, new[]
                    {
                        P(0f, eaves - 0.05f), P(0.1f, eaves - 0.05f), P(0.1f, eaves + 0.25f),
                        P(0.4f, eaves + 0.35f), P(0.4f, eaves + 0.55f), P(0f, eaves + 0.55f),
                    });
                    Sweep(visual, kit.stone, run, y, new[]
                    {
                        P(0f, top), P(0.06f, top), P(0.06f, top + 0.14f),
                        P(-Thickness - 0.06f, top + 0.14f), P(-Thickness - 0.06f, top),
                    });
                }
                if (path.IsClosed)
                {
                    Roof(visual, kit.roof, path, y + top - 0.05f);
                    Roof(solid, null, path, y + top);
                }
                Corners(visual, kit.corner, path, y, eaves);
            }

            var cache = new Dictionary<Mesh, MeshData>();
            foreach (Bay bay in bays)
            {
                float y = bay.run.points[0].y;
                for (int floor = 0; floor < floors; floor++)
                {
                    float level = y + (floor == 0 ? 0f : GroundHeight + (floor - 1) * FloorHeight);
                    // Draw for every bay and storey, so moving a door does not reshuffle the other windows.
                    double blank = random.NextDouble();
                    WallSection window = Pick(floor == 0 ? kit.groundWindows : kit.upperWindows, random);
                    WallSection door = Pick(kit.doors, random);
                    WallSection section = !bay.flat ? null : floor == 0 && bay.door ? door : blank < spec.blankChance ? null : window;
                    if (section?.mesh == null) continue;

                    Place(visual, section.mesh, InWallBrick(section, kit, brick), bay, level, cache);
                    if (section.collision != null)
                        Place(solid, section.collision, new Material[section.collision.subMeshCount], bay, level, cache);
                    if (section.hasLamp) result.lamps.Add(Bend(bay, section.lamp, level, out _));
                }
            }

            result.mesh = visual.ToMesh("SplineWall");
            result.materials = visual.Materials;
            result.collision = solid.ToMesh("SplineWallCollision");
            return result;
        }

        static Vector2 P(float offset, float height) => new(offset, height);

        static List<Bay> LayOutBays(IReadOnlyList<WallPath> paths, float bayWidth)
        {
            var bays = new List<Bay>();
            foreach (WallPath path in paths)
                foreach (WallPath.Run run in path.runs)
                {
                    if (run.blind) continue;
                    float margin = run.isLoop ? 0f : EndMargin;
                    float usable = run.Length - 2f * margin;
                    int count = Mathf.FloorToInt(usable / Mathf.Max(bayWidth, 1f));
                    for (int i = 0; i < count; i++)
                    {
                        float s = margin + (i + 0.5f) * usable / count;
                        bays.Add(new Bay { run = run, s = s, flat = IsFlatEnough(run, s) });
                    }
                }
            return bays;
        }

        /// <summary>
        /// Windows and doors are flat panels with few vertices, so bent along a curve they follow its
        /// chord: on a tight bend the wall comes through them. Measures how far the path strays
        /// from the straight line across a panel.
        /// </summary>
        static bool IsFlatEnough(WallPath.Run run, float s)
        {
            const int samples = 8;
            run.Sample(s - PanelHalfWidth, out Vector3 a, out _);
            run.Sample(s + PanelHalfWidth, out Vector3 b, out _);
            Vector3 chord = (b - a).normalized;
            for (int i = 1; i < samples; i++)
            {
                run.Sample(s - PanelHalfWidth + 2f * PanelHalfWidth * i / samples, out Vector3 p, out _);
                if (Vector3.Cross(p - a, chord).magnitude > MaxPanelSag) return false;
            }
            return true;
        }

        static void MarkDoors(List<Bay> bays, IReadOnlyList<Vector3> doors)
        {
            if (doors == null) return;
            foreach (Vector3 point in doors)
            {
                int best = DoorBay(bays, point);
                if (best < 0) continue;
                Bay bay = bays[best];
                bay.door = true;
                bays[best] = bay;
            }
        }

        static int DoorBay(List<Bay> bays, Vector3 point)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < bays.Count; i++)
            {
                if (!bays[i].flat) continue;
                bays[i].run.Sample(bays[i].s, out Vector3 p, out _);
                float d = (p - point).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = i; }
            }
            return best;
        }

        /// <summary>
        /// Where <see cref="Build"/> will put the doors asked for at <paramref name="doors"/>: the
        /// middle of each one's bay on the wall line (a door with no straight bay is left out). Asking
        /// for doors at these points again gives the same bays.
        /// </summary>
        public static List<Vector3> DoorPlaces(IReadOnlyList<WallPath> paths, float bayWidth, IReadOnlyList<Vector3> doors)
        {
            var places = new List<Vector3>();
            if (doors == null) return places;
            var bays = LayOutBays(paths, bayWidth);
            foreach (Vector3 point in doors)
            {
                int best = DoorBay(bays, point);
                if (best < 0) continue;
                bays[best].run.Sample(bays[best].s, out Vector3 p, out _);
                if (!places.Contains(p)) places.Add(p);
            }
            return places;
        }

        static WallSection Pick(WallSection[] sections, Random random)
        {
            double r = random.NextDouble();
            if (sections == null || sections.Length == 0) return null;
            double total = 0d;
            foreach (var s in sections) total += s.weight;
            r *= total;
            foreach (var s in sections)
            {
                r -= s.weight;
                if (r < 0d) return s;
            }
            return sections[^1];
        }

        /// <summary>A moulding: a plain box section from the wall's face out to <paramref name="depth"/>.</summary>
        static void Band(MeshBuilder mb, Material mat, WallPath.Run run, float y, float from, float to, float depth) =>
            Sweep(mb, mat, run, y, new[] { P(0f, from), P(depth, from), P(depth, to), P(0f, to) });

        /// <summary>
        /// Sweeps a profile (offset outward, height) along a run. The profile runs anticlockwise with
        /// the outside on the right: up the outer face, inward over the top.
        /// </summary>
        static void Sweep(MeshBuilder mb, Material mat, WallPath.Run run, float y, Vector2[] profile)
        {
            Vector3 Point(int i, Vector2 p) => run.points[i] + run.mitres[i] * p.x + Vector3.up * (y - run.points[i].y + p.y);

            for (int j = 0; j < profile.Length - 1; j++)
            {
                Vector2 p = profile[j], q = profile[j + 1];
                Vector2 side = new Vector2(q.y - p.y, p.x - q.x).normalized; // (outward, up)
                bool flat = Mathf.Abs(side.y) > 0.5f;
                Vector2 Uv(float s, Vector2 c) => new(s, flat ? c.x : c.y);
                for (int i = 0; i < run.points.Length - 1; i++)
                {
                    Vector3 n0 = run.normals[i] * side.x + Vector3.up * side.y;
                    Vector3 n1 = run.normals[i + 1] * side.x + Vector3.up * side.y;
                    float s0 = run.distances[i], s1 = run.distances[i + 1];
                    mb.Quad(mat, Point(i, p), Point(i, q), Point(i + 1, q), Point(i + 1, p), n0, n1,
                        Uv(s0, p), Uv(s0, q), Uv(s1, q), Uv(s1, p));
                }
            }

            if (run.isLoop) return;
            // Ends: hidden under the next run or the pillar at a corner, seen at the open end of a wall.
            Cap(mb, mat, run, 0, y, profile, run.points[0] - run.points[1]);
            int last = run.points.Length - 1;
            Cap(mb, mat, run, last, y, profile, run.points[last] - run.points[last - 1]);
        }

        static void Cap(MeshBuilder mb, Material mat, WallPath.Run run, int i, float y, Vector2[] profile, Vector3 facing)
        {
            Vector3 Point(Vector2 p) => run.points[i] + run.mitres[i] * p.x + Vector3.up * (y - run.points[i].y + p.y);
            for (int j = 1; j < profile.Length - 1; j++)
                mb.Triangle(mat, Point(profile[0]), Point(profile[j]), Point(profile[j + 1]), facing.normalized);
        }

        /// <summary>A flat lid over a closed outline (any simple polygon: ear clipping).</summary>
        static void Roof(MeshBuilder mb, Material mat, WallPath path, float height)
        {
            var points = new List<Vector3>(path.outline.Count);
            foreach (Vector3 p in path.outline) points.Add(new Vector3(p.x, height, p.z));
            var left = new List<int>(points.Count);
            for (int i = 0; i < points.Count; i++) left.Add(i);

            static float Turn(Vector3 a, Vector3 b, Vector3 c) => (b.x - a.x) * (c.z - b.z) - (b.z - a.z) * (c.x - b.x);

            int guard = points.Count * points.Count;
            int at = 0;
            while (left.Count > 3 && guard-- > 0)
            {
                int n = left.Count;
                Vector3 a = points[left[(at + n - 1) % n]], b = points[left[at % n]], c = points[left[(at + 1) % n]];
                bool ear = Turn(a, b, c) > 0f;
                for (int k = 0; ear && k < n; k++)
                {
                    Vector3 q = points[left[k]];
                    if (q == a || q == b || q == c) continue;
                    if (Turn(a, b, q) >= 0f && Turn(b, c, q) >= 0f && Turn(c, a, q) >= 0f) ear = false;
                }
                if (!ear) { at = (at + 1) % n; continue; }
                mb.Triangle(mat, a, b, c, Vector3.up);
                left.RemoveAt(at % n);
                at %= left.Count;
            }
            // Three left, or an outline that crosses itself: fan out what remains rather than leave a hole.
            for (int i = 1; i < left.Count - 1; i++)
                mb.Triangle(mat, points[left[0]], points[left[i]], points[left[i + 1]], Vector3.up);
        }

        static void Corners(MeshBuilder mb, WallSection corner, WallPath path, float y, float height)
        {
            if (corner?.mesh == null) return;
            MeshData data = MeshData.Of(corner.mesh);
            void Pillar(Vector3 point, Vector3 facing)
            {
                // Walls doubling straight back on themselves have no mitre to face.
                Quaternion rotation = facing.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(facing.normalized, Vector3.up) : Quaternion.identity;
                var points = new Vector3[data.vertices.Length];
                var normals = new Vector3[data.vertices.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    Vector3 v = data.vertices[i];
                    points[i] = new Vector3(point.x, y, point.z) + rotation * new Vector3(v.x, v.y * height, v.z);
                    normals[i] = rotation * data.normals[i];
                }
                mb.Triangles(points, normals, data.uvs, corner.materials, data.triangles);
            }

            for (int r = 0; r < path.runs.Count; r++)
            {
                WallPath.Run run = path.runs[r];
                if (run.isLoop) continue;
                Pillar(run.points[0], run.mitres[0]);
                if (!path.IsClosed && r == path.runs.Count - 1) Pillar(run.points[^1], run.mitres[^1]);
            }
        }

        /// <summary>A point of a section's mesh on the wall: local -x runs along the path, +z is outward.</summary>
        static Vector3 Bend(Bay bay, Vector3 local, float level, out Vector3 normal)
        {
            bay.run.Sample(bay.s - local.x, out Vector3 point, out normal);
            return new Vector3(point.x, level + local.y, point.z) + normal * local.z;
        }

        static void Place(MeshBuilder mb, Mesh mesh, IReadOnlyList<Material> materials, Bay bay, float level, Dictionary<Mesh, MeshData> cache)
        {
            MeshData data = Data(mesh, cache);
            var points = new Vector3[data.vertices.Length];
            var normals = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = Bend(bay, data.vertices[i], level, out Vector3 outward);
                Vector3 along = Vector3.Cross(outward, Vector3.up);
                Vector3 n = data.normals[i];
                normals[i] = along * -n.x + Vector3.up * n.y + outward * n.z;
            }
            mb.Triangles(points, normals, data.uvs, materials, data.triangles);
        }

        /// <summary>Sections are modelled in the first brick; on the wall their brick parts are the wall's own.</summary>
        static Material[] InWallBrick(WallSection section, WallKit kit, Material brick)
        {
            var materials = (Material[])section.materials.Clone();
            for (int i = 0; i < materials.Length; i++)
                if (materials[i] == kit.bricks[0]) materials[i] = brick;
            return materials;
        }

        static MeshData Data(Mesh mesh, Dictionary<Mesh, MeshData> cache)
        {
            if (!cache.TryGetValue(mesh, out MeshData data)) cache[mesh] = data = MeshData.Of(mesh);
            return data;
        }

        /// <summary>A kit mesh's arrays; reading them from a Mesh allocates each time.</summary>
        sealed class MeshData
        {
            public Vector3[] vertices, normals;
            public Vector2[] uvs;
            public int[][] triangles;

            public static MeshData Of(Mesh mesh)
            {
                var data = new MeshData
                {
                    vertices = mesh.vertices,
                    normals = mesh.normals,
                    uvs = mesh.uv,
                    triangles = new int[mesh.subMeshCount][],
                };
                if (data.uvs.Length != data.vertices.Length) data.uvs = new Vector2[data.vertices.Length];
                for (int s = 0; s < data.triangles.Length; s++) data.triangles[s] = mesh.GetTriangles(s);
                return data;
            }
        }
    }
}
