using System;
using System.Collections.Generic;
using GoldenMile.Town.Walls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GoldenMile.Town
{
    /// <summary>
    /// Turns a <see cref="TownPlan"/> into GameObjects: kit modules on the plots and sidewalks,
    /// generated meshes for the streets, the ground and the boundary walls (UVs in metres, like
    /// the Blender town, so the palette materials tile the same). Works in the editor (TownSceneBuilder
    /// bakes the scene) and at runtime, so a generated town can later be assembled on every client.
    /// </summary>
    public static class TownAssembler
    {
        public class Result
        {
            public GameObject root;
            /// <summary>The bar instances, in plan order; <see cref="spawnBar"/> is the one the players start at.</summary>
            public readonly List<GameObject> bars = new();
            public GameObject spawnBar;
            /// <summary>The island bar's instance (placed with the other bars, not under <see cref="island"/>), or null.</summary>
            public GameObject islandBar;
            /// <summary>The "Island" root (<see cref="IslandAssembler.RootName"/>) when the plan has an island bar, else null.</summary>
            public GameObject island;
            /// <summary>The hospital and prison instances, in plan order.</summary>
            public readonly List<GameObject> civic = new();
            /// <summary>Meshes created here (the editor saves them as assets).</summary>
            public readonly List<Mesh> meshes = new();
        }

        /// <param name="spawn">Instantiates a module under a parent; null uses Object.Instantiate (the editor passes PrefabUtility.InstantiatePrefab).</param>
        /// <param name="wallKit">What the plan's <see cref="TownPlan.houses"/> are built from (a town without them needs none).</param>
        public static Result Build(TownPlan plan, TownKit kit, Transform parent, Func<GameObject, Transform, GameObject> spawn = null, WallKit wallKit = null)
        {
            spawn ??= (prefab, p) => Object.Instantiate(prefab, p);
            var result = new Result { root = new GameObject("Town") };
            Transform root = result.root.transform;
            root.SetParent(parent, false);

            Transform Folder(string name, Transform under)
            {
                var t = new GameObject(name).transform;
                t.SetParent(under, false);
                return t;
            }
            Transform buildings = Folder("Buildings", root);
            Transform barsFolder = Folder("Bars", buildings), housesFolder = Folder("Houses", buildings), endsFolder = Folder("EndBlocks", buildings);
            Transform civicFolder = Folder("Civic", buildings);
            Transform propsFolder = Folder("StreetProps", root);

            GameObject Place(GameObject prefab, Transform under, Vector3 pos, float yaw)
            {
                if (prefab == null) return null;
                var go = spawn(prefab, under);
                go.transform.SetLocalPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
                return go;
            }

            for (int i = 0; i < plan.lots.Count; i++)
            {
                Lot lot = plan.lots[i];
                switch (lot.kind)
                {
                    case LotKind.Bar:
                        var bar = Place(lot.IsIrishPub && kit.irishBar != null ? kit.irishBar : kit.bar,
                            barsFolder, lot.position, lot.yaw);
                        if (bar == null) break;
                        bar.name = $"Bar_{result.bars.Count + 1}";
                        result.bars.Add(bar);
                        if (i == plan.spawnBar) result.spawnBar = bar;
                        if (plan.HasIsland && i == plan.island.bar) result.islandBar = bar;
                        break;
                    case LotKind.House:
                        Place(Pick(kit.houses, lot.variant), housesFolder, lot.position, lot.yaw);
                        break;
                    case LotKind.EndBlock:
                        Place(Pick(kit.endBlocks, lot.variant), endsFolder, lot.position, lot.yaw);
                        break;
                    case LotKind.Hospital:
                    case LotKind.Prison:
                        var civic = Place(lot.kind == LotKind.Hospital ? kit.hospital : kit.prison, civicFolder, lot.position, lot.yaw);
                        if (civic != null) result.civic.Add(civic);
                        break;
                }
            }

            if (plan.houses.Count > 0 && wallKit != null)
            {
                Transform lineHouses = Folder("LineHouses", buildings);
                for (int i = 0; i < plan.houses.Count; i++)
                {
                    var house = new GameObject($"House_{i:000}", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
                    house.transform.SetParent(lineHouses, false);
                    house.AddComponent<TownHouse>().Set(plan.houses[i], wallKit);
                }
            }

            foreach (var prop in plan.props)
            {
                GameObject prefab = prop.kind switch
                {
                    PropKind.StreetLamp => kit.streetLamp,
                    PropKind.Tree => kit.tree,
                    _ => kit.hydrant,
                };
                Place(prefab, propsFolder, prop.position, prop.yaw);
            }

            BuildGround(plan, kit, root, result);
            BuildStreets(plan, kit, root, result);
            BuildWalls(plan, kit, root, result);
            if (plan.HasIsland) result.island = IslandAssembler.Build(plan, kit, root, result);
            return result;
        }

        static GameObject Pick(GameObject[] list, int variant) =>
            list == null || list.Length == 0 ? null : list[Mathf.Abs(variant) % list.Length];

        internal static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material[] materials)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
            return go;
        }

        static void BuildGround(TownPlan plan, TownKit kit, Transform root, Result result)
        {
            var mb = new MeshBuilder();
            Bounds b = plan.bounds;
            b.Expand(new Vector3(40f, 0f, 40f));
            if (plan.HasIsland)
            {
                BuildGroundWithHole(plan, kit, root, result, b);
                return;
            }
            mb.Slab(kit.grass, Vector3.zero, Vector3.forward, b.min.z, b.max.z, b.min.x, b.max.x, 0f, topOnly: true);
            var mesh = mb.ToMesh("Ground");
            result.meshes.Add(mesh);
            var go = MeshObject("Ground", root, mesh, mb.Materials);
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(b.center.x, -0.5f, b.center.z);
            box.size = new Vector3(b.size.x, 1f, b.size.z);
        }

        /// <summary>
        /// The ground with the island's basin cut out: four box strips round the basin's bounding rectangle (plus 2 m)
        /// and a ring mesh (one wedge per basin vertex) between the rectangle and the basin edge.
        /// </summary>
        static void BuildGroundWithHole(TownPlan plan, TownKit kit, Transform root, Result result, Bounds b)
        {
            const float margin = 2f;
            IslandPlan island = plan.island;
            Vector3[] pond = island.pond;
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity, minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            foreach (Vector3 p in pond)
            {
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }
            minX = Mathf.Max(minX - margin, b.min.x + 0.1f); maxX = Mathf.Min(maxX + margin, b.max.x - 0.1f);
            minZ = Mathf.Max(minZ - margin, b.min.z + 0.1f); maxZ = Mathf.Min(maxZ + margin, b.max.z - 0.1f);

            var mb = new MeshBuilder();
            var go = new GameObject("Ground");
            go.transform.SetParent(root, false);
            void Strip(float x0, float x1, float z0, float z1)
            {
                mb.Slab(kit.grass, Vector3.zero, Vector3.forward, z0, z1, x0, x1, 0f, topOnly: true);
                var box = go.AddComponent<BoxCollider>();
                box.center = new Vector3((x0 + x1) * 0.5f, -0.5f, (z0 + z1) * 0.5f);
                box.size = new Vector3(x1 - x0, 1f, z1 - z0);
            }
            Strip(b.min.x, minX, b.min.z, b.max.z);
            Strip(maxX, b.max.x, b.min.z, b.max.z);
            Strip(minX, maxX, b.min.z, minZ);
            Strip(minX, maxX, maxZ, b.max.z);
            Mesh mesh = mb.ToMesh("Ground");
            result.meshes.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mb.Materials;

            // The ring: wedge k runs from the ray at angle k to the ray at angle k + 1 round the island centre.
            Vector3 centre = new(island.center.x, 0f, island.center.z);
            int n = pond.Length;
            Vector3 RectHit(Vector3 direction)
            {
                float tx = direction.x > 1e-6f ? (maxX - centre.x) / direction.x : direction.x < -1e-6f ? (minX - centre.x) / direction.x : float.PositiveInfinity;
                float tz = direction.z > 1e-6f ? (maxZ - centre.z) / direction.z : direction.z < -1e-6f ? (minZ - centre.z) / direction.z : float.PositiveInfinity;
                return centre + direction * Mathf.Min(tx, tz);
            }
            var corners = new[] { new Vector3(maxX, 0f, minZ), new Vector3(maxX, 0f, maxZ), new Vector3(minX, 0f, maxZ), new Vector3(minX, 0f, minZ) };
            var ring = new MeshBuilder();
            for (int k = 0; k < n; k++)
            {
                int next = (k + 1) % n;
                var wedge = new List<Vector3> { new(pond[k].x, 0f, pond[k].z), RectHit(island.PondDirection(k)) };
                float a0 = Mathf.PI * 2f * k / n, a1 = Mathf.PI * 2f * (k + 1) / n;
                foreach (Vector3 corner in corners)
                {
                    float angle = Mathf.Atan2(corner.z - centre.z, corner.x - centre.x);
                    if (angle < 0f) angle += Mathf.PI * 2f;
                    if (angle > a0 + 1e-4f && angle < a1 - 1e-4f) wedge.Add(corner);
                }
                wedge.Add(RectHit(island.PondDirection(next)));
                wedge.Add(new Vector3(pond[next].x, 0f, pond[next].z));
                Polygon(ring, kit.grass, Distinct(wedge), 0f);
            }
            Mesh ringMesh = ring.ToMesh("GroundRing");
            result.meshes.Add(ringMesh);
            GameObject ringGo = MeshObject("GroundRing", go.transform, ringMesh, ring.Materials);
            ringGo.AddComponent<MeshCollider>().sharedMesh = ringMesh;
        }

        /// <summary>A band along a line,<paramref name="c0"/>..<paramref name="c1"/> to its right, with its sides unless <paramref name="topOnly"/>.</summary>
        static void Band(MeshBuilder mb, Material mat, IReadOnlyList<Vector3> line, float c0, float c1, float top, bool topOnly = false)
        {
            Vector3[] mitres = PolyLine.Mitres(line, false);
            Vector3 up = Vector3.up * top;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                Vector3 a0 = line[i] + mitres[i] * c0, a1 = line[i] + mitres[i] * c1;
                Vector3 b0 = line[i + 1] + mitres[i + 1] * c0, b1 = line[i + 1] + mitres[i + 1] * c1;
                mb.Quad(mat, a0 + up, b0 + up, b1 + up, a1 + up);
                if (topOnly) continue;
                mb.Side(mat, a1, b1, top);
                mb.Side(mat, b0, a0, top);
            }
            if (topOnly) return;
            mb.Side(mat, line[0] + mitres[0] * c0, line[0] + mitres[0] * c1, top);
            mb.Side(mat, line[^1] + mitres[^1] * c1, line[^1] + mitres[^1] * c0, top);
        }

        static void Polygon(MeshBuilder mb, Material mat, List<Vector3> points, float top)
        {
            Vector3 up = Vector3.up * top;
            List<int> triangles = PolyLine.Triangulate(points);
            for (int i = 0; i + 2 < triangles.Count; i += 3)
                mb.Triangle(mat, points[triangles[i]] + up, points[triangles[i + 1]] + up, points[triangles[i + 2]] + up, Vector3.up);
        }

        static void BuildStreets(TownPlan plan, TownKit kit, Transform root, Result result)
        {
            const float R = TownPlan.RoadHalfWidth, C = TownPlan.CurbHalfWidth, S = TownPlan.SidewalkHalfWidth;
            var mb = new MeshBuilder();

            for (int s = 0; s < plan.streets.Count; s++)
            {
                Vector3[] points = plan.streets[s].Points;
                float length = PolyLine.Length(points);
                float t0 = plan.SetbackAt(s, true), t1 = length - plan.SetbackAt(s, false);
                if (t1 <= t0) continue;
                List<Vector3> line = PolyLine.Slice(points, t0, t1);
                Band(mb, kit.asphalt, line, -R, R, TownPlan.RoadHeight, topOnly: true);
                Band(mb, kit.curb, line, R, C, TownPlan.CurbHeight);
                Band(mb, kit.curb, line, -C, -R, TownPlan.CurbHeight);
                Band(mb, kit.sidewalk, line, C, S, TownPlan.SidewalkHeight);
                Band(mb, kit.sidewalk, line, -S, -C, TownPlan.SidewalkHeight);
                // Dashed centre line: 2 m dash, 2 m gap.
                for (float t = t0 + 1f; t + 2f <= t1 - 1f; t += 4f)
                    Band(mb, kit.laneLine, PolyLine.Slice(points, t, t + 2f), -0.08f, 0.08f, TownPlan.RoadHeight + 0.01f, topOnly: true);
            }

            for (int j = 0; j < plan.junctions.Count; j++)
            {
                Vector3 center = plan.junctions[j].position;
                var arms = plan.ArmsAt(j);
                Polygon(mb, kit.asphalt, plan.JunctionOutline(j, R), TownPlan.RoadHeight);
                for (int i = 0; i < arms.Count; i++)
                {
                    JunctionArm arm = arms[i], next = arms[(i + 1) % arms.Count];
                    Vector3 right = PolyLine.RightOf(arm.direction), nextRight = PolyLine.RightOf(next.direction);

                    // Zebra crossing over the arm.
                    float z0 = arm.setback - (S - R) + TownPlan.ZebraInset, z1 = arm.setback - TownPlan.ZebraInset;
                    for (float c = -R + 0.5f; c + 0.45f <= R - 0.3f; c += 0.9f)
                        mb.Slab(kit.laneLine, center, arm.direction, z0, z1, c, c + 0.45f, TownPlan.RoadHeight + 0.01f, topOnly: true);

                    // The corner of sidewalk between this arm and the next one round, on the arm's left.
                    Vector3 end = center + arm.direction * arm.setback, nextEnd = center + next.direction * next.setback;
                    Vector3 innerCorner = TownPlan.CornerBetween(center, arm, next, R), outerCorner = TownPlan.CornerBetween(center, arm, next, S);
                    var corner = new List<Vector3> { end - right * R, end - right * S, outerCorner, nextEnd + nextRight * S, nextEnd + nextRight * R, innerCorner };
                    Polygon(mb, kit.sidewalk, Distinct(corner), TownPlan.SidewalkHeight);
                    mb.Side(kit.curb, nextEnd + nextRight * R, innerCorner, TownPlan.SidewalkHeight);
                    mb.Side(kit.curb, innerCorner, end - right * R, TownPlan.SidewalkHeight);
                    mb.Side(kit.sidewalk, end - right * S, outerCorner, TownPlan.SidewalkHeight);
                    mb.Side(kit.sidewalk, outerCorner, nextEnd + nextRight * S, TownPlan.SidewalkHeight);
                }
            }

            var mesh = mb.ToMesh("Streets");
            result.meshes.Add(mesh);
            var go = MeshObject("Streets", root, mesh, mb.Materials);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        static List<Vector3> Distinct(List<Vector3> points)
        {
            var result = new List<Vector3>(points.Count);
            foreach (Vector3 p in points)
                if (result.Count == 0 || (p - result[^1]).sqrMagnitude > 1e-4f) result.Add(p);
            while (result.Count > 1 && (result[0] - result[^1]).sqrMagnitude <= 1e-4f) result.RemoveAt(result.Count - 1);
            return result;
        }

        static void BuildWalls(TownPlan plan, TownKit kit, Transform root, Result result)
        {
            if (plan.walls.Count == 0) return;
            var mb = new MeshBuilder();
            var folder = new GameObject("Walls").transform;
            folder.SetParent(root, false);
            const float half = 0.25f;
            foreach (var w in plan.walls)
            {
                Vector3 dir = w.b - w.a;
                float len = dir.magnitude;
                dir /= len;
                mb.Slab(kit.wall, w.a, dir, -half, len + half, -half, half, w.height);
                var col = new GameObject("WallCollider");
                col.transform.SetParent(folder, false);
                col.transform.SetLocalPositionAndRotation((w.a + w.b) / 2f + Vector3.up * (w.height / 2f), Quaternion.LookRotation(dir));
                col.AddComponent<BoxCollider>().size = new Vector3(half * 2f, w.height, len + half * 2f);
            }
            var mesh = mb.ToMesh("Walls");
            result.meshes.Add(mesh);
            MeshObject("WallMesh", folder, mesh, mb.Materials);
        }
    }
}
