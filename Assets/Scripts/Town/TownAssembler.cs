using System;
using System.Collections.Generic;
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

            foreach (var seg in plan.streets)
            {
                Vector3 dir = seg.b - seg.a;
                float len = dir.magnitude;
                dir /= len;
                float t0 = plan.IsJunction(seg.a) ? S : 0f;
                float t1 = plan.IsJunction(seg.b) ? len - S : len;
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
                            mb.Slab(kit.laneLine, p, d, R + TownPlan.ZebraInset, S - TownPlan.ZebraInset, c, c + 0.45f, TownPlan.RoadHeight + 0.01f, topOnly: true);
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
    }
}
