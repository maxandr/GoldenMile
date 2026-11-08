using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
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
            /// <summary>The hospital and prison instances, in plan order.</summary>
            public readonly List<GameObject> civic = new();
            /// <summary>Meshes created here (the editor saves them as assets).</summary>
            public readonly List<Mesh> meshes = new();
        }

        /// <param name="spawn">Instantiates a module under a parent; null uses Object.Instantiate (the editor passes PrefabUtility.InstantiatePrefab).</param>
        public static Result Build(TownPlan plan, TownKit kit, Transform parent, Func<GameObject, Transform, GameObject> spawn = null)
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
            return result;
        }

        static GameObject Pick(GameObject[] list, int variant) =>
            list == null || list.Length == 0 ? null : list[Mathf.Abs(variant) % list.Length];

        static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material[] materials)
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
            mb.Slab(kit.grass, Vector3.zero, Vector3.forward, b.min.z, b.max.z, b.min.x, b.max.x, 0f, topOnly: true);
            var mesh = mb.ToMesh("Ground");
            result.meshes.Add(mesh);
            var go = MeshObject("Ground", root, mesh, mb.Materials);
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(b.center.x, -0.5f, b.center.z);
            box.size = new Vector3(b.size.x, 1f, b.size.z);
        }

        static void BuildStreets(TownPlan plan, TownKit kit, Transform root, Result result)
        {
            const float R = TownPlan.RoadHalfWidth, C = TownPlan.CurbHalfWidth, S = TownPlan.SidewalkHalfWidth;
            var mb = new MeshBuilder();

            bool IsJunction(Vector3 p)
            {
                foreach (var j in plan.junctions)
                    if ((j.position - p).sqrMagnitude < 0.01f) return true;
                return false;
            }

            foreach (var seg in plan.streets)
            {
                Vector3 dir = seg.b - seg.a;
                float len = dir.magnitude;
                dir /= len;
                float t0 = IsJunction(seg.a) ? S : 0f;
                float t1 = IsJunction(seg.b) ? len - S : len;
                if (t1 <= t0) continue;
                mb.Slab(kit.asphalt, seg.a, dir, t0, t1, -R, R, TownPlan.RoadHeight, topOnly: true);
                for (int side = -1; side <= 1; side += 2)
                {
                    mb.Slab(kit.curb, seg.a, dir, t0, t1, Mathf.Min(side * R, side * C), Mathf.Max(side * R, side * C), TownPlan.CurbHeight);
                    mb.Slab(kit.sidewalk, seg.a, dir, t0, t1, Mathf.Min(side * C, side * S), Mathf.Max(side * C, side * S), TownPlan.SidewalkHeight);
                }
                // Dashed centre line: 2 m dash, 2 m gap.
                for (float t = t0 + 1f; t + 2f <= t1 - 1f; t += 4f)
                    mb.Slab(kit.laneLine, seg.a, dir, t, t + 2f, -0.08f, 0.08f, TownPlan.RoadHeight + 0.01f, topOnly: true);
            }

            var dirs = new[] { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
            var bits = new[] { Junction.East, Junction.North, Junction.West, Junction.South };
            foreach (var j in plan.junctions)
            {
                Vector3 p = j.position;
                mb.Slab(kit.asphalt, p, Vector3.forward, -R, R, -R, R, TownPlan.RoadHeight, topOnly: true);
                for (int i = 0; i < 4; i++)
                {
                    Vector3 d = dirs[i];
                    if ((j.arms & bits[i]) != 0)
                    {
                        mb.Slab(kit.asphalt, p, d, R, S, -R, R, TownPlan.RoadHeight, topOnly: true);
                        // Zebra crossing over the arm.
                        for (float c = -R + 0.5f; c + 0.45f <= R - 0.3f; c += 0.9f)
                            mb.Slab(kit.laneLine, p, d, R + 0.6f, S - 0.6f, c, c + 0.45f, TownPlan.RoadHeight + 0.01f, topOnly: true);
                    }
                    else
                    {
                        mb.Slab(kit.curb, p, d, R, C, -R, R, TownPlan.CurbHeight);
                        mb.Slab(kit.sidewalk, p, d, C, S, -R, R, TownPlan.SidewalkHeight);
                    }
                    // The corner to the right of this arm.
                    mb.Slab(kit.sidewalk, p, d, R, S, R, S, TownPlan.SidewalkHeight);
                }
            }

            var mesh = mb.ToMesh("Streets");
            result.meshes.Add(mesh);
            var go = MeshObject("Streets", root, mesh, mb.Materials);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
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

        /// <summary>Collects quads per material into one mesh with a submesh per material.</summary>
        class MeshBuilder
        {
            readonly List<Vector3> vertices = new();
            readonly List<Vector3> normals = new();
            readonly List<Vector2> uvs = new();
            readonly List<Material> materials = new();
            readonly List<List<int>> triangles = new();

            public Material[] Materials => materials.ToArray();

            /// <summary>
            /// A box standing on y = 0 in the frame of a line from <paramref name="origin"/> along
            /// <paramref name="dir"/>: <paramref name="t0"/>..<paramref name="t1"/> along it,
            /// <paramref name="c0"/>..<paramref name="c1"/> to its right, <paramref name="top"/> high.
            /// With <paramref name="topOnly"/> just the top face.
            /// </summary>
            public void Slab(Material mat, Vector3 origin, Vector3 dir, float t0, float t1, float c0, float c1, float top, bool topOnly = false)
            {
                Vector3 right = Vector3.Cross(Vector3.up, dir);
                Vector3 P(float t, float c, float y) => origin + dir * t + right * c + Vector3.up * y;
                Quad(mat, P(t0, c0, top), P(t1, c0, top), P(t1, c1, top), P(t0, c1, top));
                if (topOnly) return;
                Side(mat, P(t0, c1, 0f), P(t1, c1, 0f), top);
                Side(mat, P(t1, c1, 0f), P(t1, c0, 0f), top);
                Side(mat, P(t1, c0, 0f), P(t0, c0, 0f), top);
                Side(mat, P(t0, c0, 0f), P(t0, c1, 0f), top);
            }

            /// <summary>A vertical face from <paramref name="a"/> to <paramref name="b"/>, facing to the right of a→b.</summary>
            void Side(Material mat, Vector3 a, Vector3 b, float height)
            {
                Vector3 up = Vector3.up * height;
                Quad(mat, a, a + up, b + up, b);
            }

            /// <summary>A quad, clockwise seen from the front. UVs: planar, in metres.</summary>
            void Quad(Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                if (n.sqrMagnitude < 0.5f) return;
                int sub = materials.IndexOf(mat);
                if (sub < 0) { sub = materials.Count; materials.Add(mat); triangles.Add(new List<int>()); }
                Vector3 tangent = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.Cross(Vector3.up, n).normalized;
                Vector2 Uv(Vector3 p) => Mathf.Abs(n.y) > 0.5f ? new Vector2(p.x, p.z) : new Vector2(Vector3.Dot(p, tangent), p.y);
                int i = vertices.Count;
                foreach (var p in new[] { a, b, c, d })
                {
                    vertices.Add(p);
                    normals.Add(n);
                    uvs.Add(Uv(p));
                }
                var tris = triangles[sub];
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
                tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.subMeshCount = triangles.Count;
                for (int s = 0; s < triangles.Count; s++) mesh.SetTriangles(triangles[s], s);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }
        }
    }
}
