using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GoldenMile.Town
{
    /// <summary>
    /// Builds the island bar's surroundings from an <see cref="IslandPlan"/>: the sunken basin with its water, the
    /// island, the apron in front of the bar, the stepping-stone course, lanterns and the railing along the bank.
    /// Runtime-compatible (no editor code, no UnityEngine.Random); <see cref="TownAssembler"/> calls it and cuts the
    /// hole for the basin out of the ground.
    /// </summary>
    public static class IslandAssembler
    {
        public const string RootName = "Island";

        const float PostDiameter = 0.16f;
        const float RailPost = 0.1f;
        const float RailSpacing = 1.5f;
        const float BarSpan = 12.6f; // OrganicTownPlanner.BarSpan: the apron is a little wider
        const float ApronMargin = 1f;

        /// <summary>Builds everything under a new "Island" child of <paramref name="root"/>.</summary>
        public static GameObject Build(TownPlan plan, TownKit kit, Transform root, TownAssembler.Result result)
        {
            IslandPlan island = plan.island;
            var top = new GameObject(RootName);
            top.transform.SetParent(root, false);

            BuildPond(island, kit, top.transform, result);
            BuildWater(island, kit, top.transform, result);
            BuildIslandGround(island, kit, top.transform, result);
            if (island.bar >= 0 && island.bar < plan.lots.Count) BuildApron(island, plan.lots[island.bar], kit, top.transform, result);
            BuildCourse(island, kit, top.transform);
            BuildLanterns(island, kit, top.transform);
            BuildRailing(island, kit, top.transform, result);
            return top;
        }

        static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material[] materials) =>
            TownAssembler.MeshObject(name, parent, mesh, materials);

        static Vector3 AtY(Vector3 v, float y) => new(v.x, y, v.z);

        // ------------------------------------------------------------------ basin, water, island

        static void BuildPond(IslandPlan island, TownKit kit, Transform parent, TownAssembler.Result result)
        {
            var mb = new MeshBuilder();
            Vector3[] outline = island.IslandOutline();
            Vector3[] pond = island.pond;
            float bottom = island.bottom, height = -bottom;
            for (int k = 0; k < pond.Length; k++)
            {
                int n = (k + 1) % pond.Length;
                Vector3 a = AtY(pond[k], bottom), b = AtY(pond[n], bottom);
                mb.Side(kit.stone, b, a, height); // faces the island
                mb.Triangle(kit.sand, AtY(outline[k], bottom), a, b, Vector3.up);
                mb.Triangle(kit.sand, AtY(outline[k], bottom), b, AtY(outline[n], bottom), Vector3.up);
            }
            Mesh mesh = mb.ToMesh("Pond");
            result.meshes.Add(mesh);
            GameObject go = MeshObject("Pond", parent, mesh, mb.Materials);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        static void BuildWater(IslandPlan island, TownKit kit, Transform parent, TownAssembler.Result result)
        {
            var mb = new MeshBuilder();
            Vector3[] outline = island.IslandOutline();
            Vector3[] pond = island.pond;
            float y = island.waterLevel;
            for (int k = 0; k < pond.Length; k++)
            {
                int n = (k + 1) % pond.Length;
                mb.Triangle(kit.water, AtY(outline[k], y), AtY(pond[k], y), AtY(pond[n], y), Vector3.up);
                mb.Triangle(kit.water, AtY(outline[k], y), AtY(pond[n], y), AtY(outline[n], y), Vector3.up);
            }
            Mesh mesh = mb.ToMesh("Water");
            result.meshes.Add(mesh);
            GameObject go = MeshObject("Water", parent, mesh, mb.Materials); // no collider: players sink and are put back
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        static void BuildIslandGround(IslandPlan island, TownKit kit, Transform parent, TownAssembler.Result result)
        {
            var mb = new MeshBuilder();
            Vector3[] outline = island.IslandOutline();
            float height = -island.bottom;
            Vector3 centre = AtY(island.center, 0f);
            for (int k = 0; k < outline.Length; k++)
            {
                int n = (k + 1) % outline.Length;
                mb.Side(kit.stone, AtY(outline[k], island.bottom), AtY(outline[n], island.bottom), height); // faces the water
                mb.Triangle(kit.grass, centre, AtY(outline[k], 0f), AtY(outline[n], 0f), Vector3.up);
            }
            Mesh mesh = mb.ToMesh("IslandGround");
            result.meshes.Add(mesh);
            GameObject go = MeshObject("IslandGround", parent, mesh, mb.Materials);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        /// <summary>The sidewalk slab from just behind the bar front to the island edge, a little wider than the bar.</summary>
        static void BuildApron(IslandPlan island, Lot bar, TownKit kit, Transform parent, TownAssembler.Result result)
        {
            const float behind = 1.15f, thickness = 1f;
            float half = BarSpan * 0.5f + ApronMargin;
            // The island wall is a circle: the slab ends where it reaches the wall at the slab's outer corners.
            float frontOffset = Vector3.Distance(AtY(bar.position, 0f), AtY(island.center, 0f));
            float reach = Mathf.Sqrt(Mathf.Max(0f, island.radius * island.radius - half * half)) - frontOffset - 0.05f;
            float t1 = Mathf.Max(reach, 0.5f);

            var mb = new MeshBuilder();
            mb.Slab(kit.sidewalk, Vector3.zero, Vector3.forward, -behind, t1, -half, half, TownPlan.SidewalkHeight);
            Mesh mesh = mb.ToMesh("Apron");
            result.meshes.Add(mesh);
            GameObject go = MeshObject("Apron", parent, mesh, mb.Materials);
            go.transform.SetPositionAndRotation(AtY(bar.position, 0f), Quaternion.Euler(0f, bar.yaw, 0f));
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, TownPlan.SidewalkHeight - thickness * 0.5f, (t1 - behind) * 0.5f);
            box.size = new Vector3(half * 2f, thickness, t1 + behind);
        }

        // ------------------------------------------------------------------ course

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 centre, Vector3 scale, Quaternion rotation, Material mat, bool collider)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(centre, rotation);
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            go.isStatic = true;
            var col = go.GetComponent<Collider>();
            if (!collider) Discard(col);
            else if (type == PrimitiveType.Cylinder)
            {
                // A capsule collider would round the top off: a convex hull of the cylinder keeps it flat.
                Discard(col);
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
                mc.convex = true;
            }
            return go;
        }

        static void Discard(Object o)
        {
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
        }

        /// <summary>A thin post from <paramref name="bottom"/> up to <paramref name="top"/> (no collider).</summary>
        static void Support(Transform parent, Vector3 pos, float top, float bottom, float diameter, Material mat) =>
            Prim(PrimitiveType.Cylinder, "Support", parent, new Vector3(pos.x, (top + bottom) * 0.5f, pos.z),
                new Vector3(diameter, (top - bottom) * 0.5f, diameter), Quaternion.identity, mat, false);

        static void BuildCourse(IslandPlan island, TownKit kit, Transform parent)
        {
            var folder = new GameObject("Course").transform;
            folder.SetParent(parent, false);
            for (int i = 0; i < island.pieces.Count; i++)
            {
                CoursePiece p = island.pieces[i];
                Quaternion rot = p.Rotation;
                Vector3 down = rot * Vector3.down;
                string name = $"{p.kind}_{i:00}";
                switch (p.kind)
                {
                    case CoursePieceKind.Post:
                    case CoursePieceKind.Barrel:
                    {
                        float h = p.size.y;
                        Prim(PrimitiveType.Cylinder, name, folder, p.center + down * (h * 0.5f), new Vector3(p.size.x, h * 0.5f, p.size.x), rot,
                            p.kind == CoursePieceKind.Post ? kit.woodDark : kit.wood, true);
                        break;
                    }
                    default:
                    {
                        Material mat = p.kind switch
                        {
                            CoursePieceKind.Step => kit.stone,
                            CoursePieceKind.Crate => kit.wood,
                            _ => kit.woodFloor,
                        };
                        Prim(PrimitiveType.Cube, name, folder, p.center + down * (p.size.y * 0.5f), p.size, rot, mat, true);
                        AddSupports(island, kit, folder, p);
                        break;
                    }
                }
            }
        }

        static void AddSupports(IslandPlan island, TownKit kit, Transform folder, CoursePiece p)
        {
            float under = p.center.y - p.size.y;
            Vector3 c = AtY(p.center, 0f);
            switch (p.kind)
            {
                case CoursePieceKind.Plank:
                {
                    float iz = Mathf.Max(0f, p.HalfLength - 0.25f);
                    Support(folder, c - p.Forward * iz, under, island.bottom, PostDiameter, kit.woodDark);
                    Support(folder, c + p.Forward * iz, under, island.bottom, PostDiameter, kit.woodDark);
                    break;
                }
                case CoursePieceKind.Deck:
                {
                    float ix = Mathf.Max(0f, p.size.x * 0.5f - 0.2f), iz = Mathf.Max(0f, p.HalfLength - 0.25f);
                    foreach (float sx in new[] { -1f, 1f })
                        foreach (float sz in new[] { -1f, 1f })
                            Support(folder, c + p.Right * (sx * ix) + p.Forward * (sz * iz), under, island.bottom, PostDiameter, kit.woodDark);
                    break;
                }
                case CoursePieceKind.Crate:
                    Support(folder, c, under, island.bottom, 0.3f, kit.woodDark);
                    break;
            }
        }

        // ------------------------------------------------------------------ lanterns

        static void BuildLanterns(IslandPlan island, TownKit kit, Transform parent)
        {
            if (island.lanterns == null || island.lanterns.Length == 0) return;
            var folder = new GameObject("Lanterns").transform;
            folder.SetParent(parent, false);
            const float height = 1.7f;
            foreach (Vector3 l in island.lanterns)
            {
                float bottom = island.bottom;
                Prim(PrimitiveType.Cylinder, "LanternPole", folder, new Vector3(l.x, (l.y + height + bottom) * 0.5f, l.z),
                    new Vector3(0.1f, (l.y + height - bottom) * 0.5f, 0.1f), Quaternion.identity, kit.woodDark, false);
                var lamp = Prim(PrimitiveType.Cube, "LanternLamp", folder, new Vector3(l.x, l.y + height + 0.12f, l.z),
                    Vector3.one * 0.24f, Quaternion.identity, kit.lampGlow, false);
                lamp.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                var light = new GameObject("LanternLight").AddComponent<Light>();
                light.transform.SetParent(folder, false);
                light.transform.position = lamp.transform.position;
                light.type = LightType.Point;
                light.range = 8f;
                light.color = new Color(1f, 0.72f, 0.4f);
                light.intensity = 2f;
                light.shadows = LightShadows.None;
                DistantLights.Register(light);
            }
        }

        // ------------------------------------------------------------------ railing

        static void BuildRailing(IslandPlan island, TownKit kit, Transform parent, TownAssembler.Result result)
        {
            Vector3[] line = island.railing;
            if (line == null || line.Length < 2) return;
            var mb = new MeshBuilder();
            var colliders = new List<(Vector3 centre, Quaternion rotation, float length)>();
            float height = IslandCourse.RailingHeight;
            float sinceLast = RailSpacing;
            for (int i = 0; i < line.Length; i++)
            {
                Vector3 a = AtY(line[i], 0f);
                if (i == 0 || i == line.Length - 1 || sinceLast >= RailSpacing - 0.01f)
                {
                    Box(mb, kit.woodDark, a + Vector3.up * (height * 0.5f), Vector3.forward, RailPost * 0.5f, height * 0.5f, RailPost * 0.5f);
                    sinceLast = 0f;
                }
                if (i + 1 >= line.Length) break;
                Vector3 b = AtY(line[i + 1], 0f), d = b - a;
                float length = d.magnitude;
                if (length < 1e-3f) continue;
                d /= length;
                foreach (float y in new[] { height * 0.5f, height - 0.1f })
                    Box(mb, kit.woodDark, (a + b) * 0.5f + Vector3.up * y, d, 0.03f, 0.03f, length * 0.5f);
                colliders.Add(((a + b) * 0.5f + Vector3.up * (height * 0.5f), Quaternion.LookRotation(d), length));
                sinceLast += length;
            }
            Mesh mesh = mb.ToMesh("Railing");
            result.meshes.Add(mesh);
            GameObject go = MeshObject("Railing", parent, mesh, mb.Materials);
            for (int i = 0; i < colliders.Count; i++)
            {
                var col = new GameObject("RailingCollider");
                col.transform.SetParent(go.transform, false);
                col.transform.SetPositionAndRotation(colliders[i].centre, colliders[i].rotation);
                col.AddComponent<BoxCollider>().size = new Vector3(RailPost, height, colliders[i].length);
            }
        }

        /// <summary>A closed box: <paramref name="forward"/> is horizontal, the half extents are across, up and along it.</summary>
        static void Box(MeshBuilder mb, Material mat, Vector3 centre, Vector3 forward, float hx, float hy, float hz)
        {
            Vector3 r = PolyLine.RightOf(forward) * hx, u = Vector3.up * hy, f = forward * hz;
            Vector3 V(float sx, float sy, float sz) => centre + r * sx + u * sy + f * sz;
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(n, (a + c) * 0.5f - centre) < 0f) mb.Quad(mat, a, d, c, b);
                else mb.Quad(mat, a, b, c, d);
            }
            foreach (float s in new[] { -1f, 1f })
            {
                Face(V(s, -1, -1), V(s, 1, -1), V(s, 1, 1), V(s, -1, 1));
                Face(V(-1, s, -1), V(-1, s, 1), V(1, s, 1), V(1, s, -1));
                Face(V(-1, -1, s), V(1, -1, s), V(1, 1, s), V(-1, 1, s));
            }
        }
    }
}
