using GoldenMile.Npc;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds the anti-alcohol patrol granny, Assets/Prefabs/Townsfolk/PatrolGrandma.prefab (in the network
    /// prefab list), from the Grandma model: the networked NPC body (NpcPrefabBuilder.AddNetworkedBody),
    /// <see cref="GrandmaPatrol"/>, HitReaction, PatrolGrandma.controller (CharacterSetup), her shoulder bag
    /// hidden (Grandma_Bag, Art/Blender/fix_grandma_bag.py) and her kit, measured on the model:
    ///   - the cane (Art/Blender/make_cane.py → Assets/Art/Characters/Grandma/Cane.fbx) in the right fist
    ///     (RightHandGrip as on the player), turned by <see cref="CaneGrip"/>;
    ///   - the "no alcohol" badge (a crossed-out bottle, painted here into PatrolKit/NoAlcohol_Emblem.png)
    ///     on the left of the chest, and a red armband with the same emblem on the left upper arm.
    /// GoldenMile > Build Patrol Grandma; TownSceneBuilder calls it too.
    /// </summary>
    static class GrandmaPatrolBuilder
    {
        const string Name = "PatrolGrandma";
        const string ModelName = "Grandma";
        const string KitDir = "Assets/Art/Characters/Grandma/PatrolKit";
        const string CanePath = "Assets/Art/Characters/Grandma/Cane.fbx";
        const string EmblemPath = KitDir + "/NoAlcohol_Emblem.png";

        // Speeds (m/s): patrolling (between the old shuffle and a walk), the shuffle and walk clips' places
        // in the blend tree, and the chase.
        const float PatrolSpeed = 0.65f, ShuffleSpeed = 0.35f, WalkSpeed = 0.9f, ChaseSpeed = 2.4f;
        const float BadgeRadius = 0.05f, ArmbandWidth = 0.055f;

        static readonly Color Red = new(0.82f, 0.1f, 0.12f);

        [MenuItem("GoldenMile/Build Patrol Grandma")]
        public static GameObject Build()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterSetup.TownsfolkModelPath(ModelName));
            if (model == null)
            {
                Debug.LogWarning($"[GoldenMile] {CharacterSetup.TownsfolkModelPath(ModelName)} is missing; no patrol grannies.");
                return null;
            }
            System.IO.Directory.CreateDirectory(KitDir);
            var caneModel = SetupCane();
            var emblem = EmblemMaterial();
            var disc = SaveMesh(DiscMesh(32), "EmblemDisc");
            var tube = SaveMesh(TubeMesh(32), "ArmbandTube");
            var bandMat = SaveMaterial("M_Armband", Red, 0.25f);

            var root = new GameObject(Name);
            try
            {
                var agent = NpcPrefabBuilder.AddNetworkedBody(root, Name, model, null, PatrolSpeed, out var animator);
                animator.runtimeAnimatorController = CharacterSetup.BuildPatrolController(animator.humanScale, ShuffleSpeed, WalkSpeed, ChaseSpeed);

                // No bag: the cane is in her hand instead.
                foreach (var smr in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr.name.EndsWith("_Bag")) smr.gameObject.SetActive(false);
                var body = System.Array.Find(animator.GetComponentsInChildren<SkinnedMeshRenderer>(), r => r.name == ModelName);

                AddCane(root, animator, caneModel);
                if (body != null)
                {
                    AddBadge(animator, body, disc, emblem);
                    AddArmband(animator, body, tube, bandMat, disc, emblem);
                }
                else Debug.LogWarning("[GrandmaPatrolBuilder] No Grandma body mesh; no badge or armband.");

                var patrol = root.AddComponent<GrandmaPatrol>();
                var so = new SerializedObject(patrol);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("patrolSpeed").floatValue = PatrolSpeed;
                so.FindProperty("chaseSpeed").floatValue = ChaseSpeed;
                // The blow lands at the clip's impact frame plus half the 0.08 s blend into it.
                so.FindProperty("impactTime").floatValue = CharacterSetup.CaneStrikeImpactTime + 0.04f;
                so.FindProperty("swingDuration").floatValue = CharacterSetup.CaneStrikeDuration;
                so.ApplyModifiedPropertiesWithoutUndo();
                agent.speed = PatrolSpeed;

                NpcPrefabBuilder.AddHitReaction(root, animator);

                var prefab = NpcPrefabBuilder.SavePrefab(root, Name);
                Debug.Log($"[GoldenMile] Patrol granny built: {AssetDatabase.GetAssetPath(prefab)}");
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // ---------------------------------------------------------------- cane

        static GameObject SetupCane()
        {
            var importer = AssetImporter.GetAtPath(CanePath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[GrandmaPatrolBuilder] {CanePath} is missing (run Art/Blender/make_cane.py); the grannies go without canes.");
                return null;
            }
            bool changed = false;
            foreach (var (name, color, smooth, metal) in new[]
                     {
                         ("Cane_Wood", new Color(0.42f, 0.24f, 0.11f), 0.35f, 0f),
                         ("Cane_Rubber", new Color(0.07f, 0.07f, 0.07f), 0.15f, 0f),
                         ("Cane_Brass", new Color(0.86f, 0.64f, 0.25f), 0.6f, 0.8f),
                     })
            {
                var mat = SaveMaterial(name, color, smooth, metal);
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), name);
                if (importer.GetExternalObjectMap().TryGetValue(id, out var current) && current == mat) continue;
                importer.AddRemap(id, mat);
                changed = true;
            }
            if (importer.importAnimation || importer.animationType != ModelImporterAnimationType.None)
            {
                importer.importAnimation = false;
                importer.animationType = ModelImporterAnimationType.None;
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<GameObject>(CanePath);
        }

        static void AddCane(GameObject root, Animator animator, GameObject caneModel)
        {
            if (caneModel == null) return;
            var grip = PlayerPrefabBuilder.AddGrip(animator, true);
            if (grip == null) return;
            var holder = new GameObject("Cane").transform;
            holder.SetParent(grip, false);
            var cane = (GameObject)PrefabUtility.InstantiatePrefab(caneModel);
            cane.transform.SetParent(holder, false);
            foreach (var c in cane.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);

            var caneGrip = root.AddComponent<CaneGrip>();
            var so = new SerializedObject(caneGrip);
            so.FindProperty("animator").objectReferenceValue = animator;
            so.FindProperty("cane").objectReferenceValue = holder;
            so.FindProperty("length").floatValue = CaneLength(caneModel);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>From the grip (the model's origin) down to the rubber tip.</summary>
        static float CaneLength(GameObject caneModel)
        {
            float length = 0.58f;
            foreach (var mf in caneModel.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null) length = Mathf.Max(0.1f, -mf.sharedMesh.bounds.min.y);
            return length;
        }

        // ---------------------------------------------------------------- badge and armband

        /// <summary>The badge on the left of her chest, on the cardigan's surface, under the Chest bone.</summary>
        static void AddBadge(Animator animator, SkinnedMeshRenderer body, Mesh disc, Material emblem)
        {
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest) ?? animator.GetBoneTransform(HumanBodyBones.Spine);
            Transform neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            Transform root = animator.transform.parent;
            if (chest == null || neck == null) return;
            float y = Mathf.Lerp(chest.position.y, neck.position.y, 0.35f);
            // Her left is the root's -X (she faces +Z).
            Vector3 from = root.TransformPoint(new Vector3(-0.075f, root.InverseTransformPoint(new Vector3(0, y, 0)).y, 1f));
            if (!SurfaceHit(body, new Ray(from, -root.forward), out var hit))
            {
                Debug.LogWarning("[GrandmaPatrolBuilder] The badge ray missed the body.");
                return;
            }
            var badge = Disc("NoAlcoholBadge", disc, emblem, BadgeRadius);
            badge.SetPositionAndRotation(hit.point + hit.normal * 0.004f, Quaternion.LookRotation(Vector3.Lerp(hit.normal, root.forward, 0.5f).normalized, Vector3.up));
            badge.SetParent(chest, true);
        }

        /// <summary>A red band round the left upper arm, just above the middle, with the emblem on its outer side.</summary>
        static void AddArmband(Animator animator, SkinnedMeshRenderer body, Mesh tube, Material bandMat, Mesh disc, Material emblem)
        {
            Transform upper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm), lower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            if (upper == null || lower == null) return;
            Vector3 axis = (lower.position - upper.position).normalized;
            Vector3 mid = Vector3.Lerp(upper.position, lower.position, 0.5f);
            // Radius: the farthest surface from the bone around the arm (rays from outside towards it).
            Vector3 side = Vector3.Cross(axis, Vector3.forward).normalized;
            float radius = 0f;
            for (int i = 0; i < 12; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(i * 30f, axis) * side;
                if (SurfaceHit(body, new Ray(mid + dir * 0.3f, -dir), out var hit))
                    radius = Mathf.Max(radius, Vector3.ProjectOnPlane(hit.point - mid, axis).magnitude);
            }
            if (radius <= 0f) { Debug.LogWarning("[GrandmaPatrolBuilder] The armband rays missed the arm."); return; }
            radius += 0.006f;

            var band = new GameObject("Armband").transform;
            band.gameObject.AddComponent<MeshFilter>().sharedMesh = tube;
            band.gameObject.AddComponent<MeshRenderer>().sharedMaterial = bandMat;
            // The tube runs along its Y; scale its unit radius and height.
            band.SetPositionAndRotation(mid, Quaternion.FromToRotation(Vector3.up, axis));
            band.localScale = new Vector3(radius, ArmbandWidth, radius);
            band.SetParent(upper, true);

            // The emblem on the side that faces outwards when the arm hangs (up in the T-pose).
            Vector3 outward = Vector3.ProjectOnPlane(Vector3.up, axis).normalized;
            var patch = Disc("NoAlcoholPatch", disc, emblem, ArmbandWidth * 0.48f);
            // Top of the emblem towards the shoulder, so it stands upright on the hanging arm.
            patch.SetPositionAndRotation(mid + outward * (radius + 0.003f), Quaternion.LookRotation(outward, -axis));
            patch.SetParent(upper, true);
        }

        static Transform Disc(string name, Mesh disc, Material mat, float radius)
        {
            var t = new GameObject(name).transform;
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = disc;
            t.gameObject.AddComponent<MeshRenderer>().sharedMaterial = mat;
            t.localScale = new Vector3(radius, radius, radius);
            return t;
        }

        /// <summary>Where <paramref name="ray"/> meets the body as it is posed now (a baked copy of the skinned mesh).</summary>
        static bool SurfaceHit(SkinnedMeshRenderer body, Ray ray, out RaycastHit hit)
        {
            var mesh = new Mesh();
            body.BakeMesh(mesh, true);
            var go = new GameObject("__surface") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetPositionAndRotation(body.transform.position, body.transform.rotation);
            var collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            Physics.SyncTransforms();
            bool ok = collider.Raycast(ray, out hit, 5f);
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(mesh);
            return ok;
        }

        // ---------------------------------------------------------------- assets

        static Material SaveMaterial(string name, Color color, float smoothness, float metallic = 0f)
        {
            string path = $"{KitDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Material EmblemMaterial()
        {
            var tex = PaintEmblem();
            var mat = SaveMaterial("M_NoAlcohol", Color.white, 0.3f);
            mat.SetTexture("_BaseMap", tex);
            // Cut out round the disc's edge (the texture is transparent outside the badge).
            mat.SetFloat("_AlphaClip", 1f);
            mat.SetFloat("_Cutoff", 0.5f);
            mat.EnableKeyword("_ALPHATEST_ON");
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            return mat;
        }

        /// <summary>
        /// The emblem, 256 px: a brown beer bottle on white in a red ring, crossed out by a red bar
        /// (top left to bottom right); transparent outside the ring. Distance-based, so the edges are smooth.
        /// </summary>
        static Texture2D PaintEmblem()
        {
            const int size = 256;
            var px = new Color[size * size];
            Color white = new(0.97f, 0.95f, 0.9f), bottle = new(0.35f, 0.2f, 0.08f), label = new(0.95f, 0.8f, 0.3f);
            for (int j = 0; j < size; j++)
            for (int i = 0; i < size; i++)
            {
                // Pixel units, centred, y up.
                float x = i + 0.5f - size / 2f, y = j + 0.5f - size / 2f;
                float r = Mathf.Sqrt(x * x + y * y);
                Color c = white;
                // Bottle: body, shoulders, neck, cap.
                float dBottle = Mathf.Min(
                    RoundRect(x, y + 22f, 30f, 52f, 12f),
                    Mathf.Min(RoundRect(x, y - 44f, 10f, 26f, 4f), RoundRect(x, y - 30f, 20f, 12f, 10f)));
                c = Color.Lerp(c, bottle, Cover(dBottle));
                c = Color.Lerp(c, label, Cover(RoundRect(x, y + 18f, 30.5f, 16f, 2f)));
                c = Color.Lerp(c, new Color(0.55f, 0.55f, 0.55f), Cover(RoundRect(x, y - 72f, 12f, 4f, 2f)));
                // Red ring and the bar across.
                float ring = Mathf.Abs(r - 108f) - 14f;
                float bar = Mathf.Max(Mathf.Abs((x + y) / Mathf.Sqrt(2f)) - 12f, r - 100f);
                c = Color.Lerp(c, Red, Cover(Mathf.Min(ring, bar)));
                c.a = Cover(r - 122f);
                px[j * size + i] = c;
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.SetPixels(px);
            tex.Apply();
            System.IO.File.WriteAllBytes(EmblemPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(EmblemPath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(EmblemPath);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(EmblemPath);
        }

        /// <summary>Coverage (0..1) of a pixel at signed distance <paramref name="d"/> (negative inside).</summary>
        static float Cover(float d) => Mathf.Clamp01(0.5f - d);

        /// <summary>Signed distance to a rounded rectangle of half-size (hx, hy) centred on the origin.</summary>
        static float RoundRect(float x, float y, float hx, float hy, float radius)
        {
            float qx = Mathf.Abs(x) - hx + radius, qy = Mathf.Abs(y) - hy + radius;
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        static Mesh SaveMesh(Mesh mesh, string name)
        {
            string path = $"{KitDir}/{name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            mesh.name = name;
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            EditorUtility.CopySerialized(mesh, existing);
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        /// <summary>A badge of radius 1 facing +Z: the emblem on the front (z = 0.12), a thin rim and a plain back at z = 0.</summary>
        static Mesh DiscMesh(int seg)
        {
            const float t = 0.12f;
            var v = new System.Collections.Generic.List<Vector3>();
            var n = new System.Collections.Generic.List<Vector3>();
            var uv = new System.Collections.Generic.List<Vector2>();
            var tri = new System.Collections.Generic.List<int>();
            void Fan(float z, Vector3 normal, bool flip)
            {
                int c = v.Count;
                v.Add(new Vector3(0, 0, z)); n.Add(normal); uv.Add(new Vector2(0.5f, 0.5f));
                for (int i = 0; i <= seg; i++)
                {
                    float a = i * Mathf.PI * 2f / seg;
                    // Mirror u on the front so the emblem reads right way round from +Z.
                    float x = Mathf.Cos(a), y = Mathf.Sin(a);
                    v.Add(new Vector3(x, y, z)); n.Add(normal); uv.Add(new Vector2(0.5f - x * 0.5f * (flip ? -1f : 1f), 0.5f + y * 0.5f));
                }
                for (int i = 0; i < seg; i++)
                {
                    if (flip) { tri.Add(c); tri.Add(c + 2 + i); tri.Add(c + 1 + i); }
                    else { tri.Add(c); tri.Add(c + 1 + i); tri.Add(c + 2 + i); }
                }
            }
            Fan(t, Vector3.forward, false);
            Fan(0f, Vector3.back, true);
            int rim = v.Count;
            for (int i = 0; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                v.Add(d); n.Add(d); uv.Add(new Vector2(0.02f, 0.5f));
                v.Add(d + new Vector3(0, 0, t)); n.Add(d); uv.Add(new Vector2(0.02f, 0.5f));
            }
            for (int i = 0; i < seg; i++)
            {
                int a = rim + i * 2, b = a + 2;
                tri.Add(a); tri.Add(b); tri.Add(a + 1);
                tri.Add(b); tri.Add(b + 1); tri.Add(a + 1);
            }
            var mesh = new Mesh();
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv); mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>An open band of radius 1 and height 1 along Y (centred), with an inner wall.</summary>
        static Mesh TubeMesh(int seg)
        {
            var v = new System.Collections.Generic.List<Vector3>();
            var n = new System.Collections.Generic.List<Vector3>();
            var tri = new System.Collections.Generic.List<int>();
            const float inner = 0.85f;
            for (int wall = 0; wall < 2; wall++)
            {
                float r = wall == 0 ? 1f : inner;
                int start = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = i * Mathf.PI * 2f / seg;
                    var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    v.Add(d * r + Vector3.down * 0.5f); n.Add(wall == 0 ? d : -d);
                    v.Add(d * r + Vector3.up * 0.5f); n.Add(wall == 0 ? d : -d);
                }
                for (int i = 0; i < seg; i++)
                {
                    int a = start + i * 2, b = a + 2;
                    if (wall == 0) { tri.Add(a); tri.Add(a + 1); tri.Add(b); tri.Add(b); tri.Add(a + 1); tri.Add(b + 1); }
                    else { tri.Add(a); tri.Add(b); tri.Add(a + 1); tri.Add(b); tri.Add(b + 1); tri.Add(a + 1); }
                }
            }
            // Rims joining the walls at both edges.
            for (int edge = 0; edge < 2; edge++)
            {
                float y = edge == 0 ? -0.5f : 0.5f;
                Vector3 normal = edge == 0 ? Vector3.down : Vector3.up;
                int start = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = i * Mathf.PI * 2f / seg;
                    var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    v.Add(d + Vector3.up * y); n.Add(normal);
                    v.Add(d * inner + Vector3.up * y); n.Add(normal);
                }
                for (int i = 0; i < seg; i++)
                {
                    int a = start + i * 2, b = a + 2;
                    if (edge == 1) { tri.Add(a); tri.Add(a + 1); tri.Add(b); tri.Add(b); tri.Add(a + 1); tri.Add(b + 1); }
                    else { tri.Add(a); tri.Add(b); tri.Add(a + 1); tri.Add(b); tri.Add(b + 1); tri.Add(a + 1); }
                }
            }
            var mesh = new Mesh();
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
