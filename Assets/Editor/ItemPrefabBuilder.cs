using System.Collections.Generic;
using System.IO;
using System.Linq;
using GoldenMile.Items;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds the items that can be picked up (the bar's pool cue and pool balls) from the town's
    /// meshes (Town.fbx: PoolCue, PoolBall_01..11, one mesh and colour per ball):
    ///   Assets/Data/Items/*.asset            ItemData (name, HUD colour, use, timings from the
    ///                                        Mixamo clips in CharacterSetup) and ItemDatabase.asset
    ///   Assets/Prefabs/Items/*.prefab        world prefabs: NetworkObject, Rigidbody + NetworkRigidbody,
    ///                                        NetworkTransform (server), collider, ItemPickup; root at
    ///                                        the item's centre, a cue lies along its +Y. In the network
    ///                                        prefab list.
    ///   Assets/Prefabs/Items/Held/*.prefab   the model in the hand: grip at the origin, along +Y.
    /// <see cref="AddSpawnPoints"/> (TownSceneBuilder) swaps a bar's static cues and balls for
    /// <see cref="ItemSpawnPoint"/>s, so the server spawns the real items there.
    /// GoldenMile > Build Item Prefabs; TownSceneBuilder calls it too.
    /// </summary>
    static class ItemPrefabBuilder
    {
        const string TownModelPath = "Assets/Art/Town/Town.fbx";
        const string TownMaterialDir = "Assets/Art/Town/Materials";
        const string DataDir = "Assets/Data/Items";
        const string PrefabDir = "Assets/Prefabs/Items";
        const string HeldDir = PrefabDir + "/Held";
        public const string DatabasePath = DataDir + "/ItemDatabase.asset";
        const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";

        const string CueMesh = "PoolCue";
        const string BallMeshPrefix = "PoolBall_";
        const string EmptyCanMesh = "BeerCan_Crushed";
        // The hooligans' club (Art/Blender/make_stick.py): grip at the origin, running along +Y.
        const string StickPath = "Assets/Art/Items/Stick.fbx";
        const string StickMaterialDir = "Assets/Art/Items/Materials";
        public const string StickWorldPath = PrefabDir + "/Stick.prefab";
        public const string EmptyCanPath = DataDir + "/EmptyCan.asset";
        // Where the right fist holds the cue, from its butt (m).
        const float CueGripFromButt = 0.3f;
        const float HeldBallScale = 1.6f;
        // The blow lands this much after the clip's impact frame: the Item layer blends into the swing
        // first (CharacterSetup: 0.06-0.08 s), which holds the arm back.
        const float SwingBlendIn = 0.06f;

        static Dictionary<string, ItemData> byMesh;

        [MenuItem("GoldenMile/Build Item Prefabs")]
        public static ItemDatabase Build()
        {
            var town = AssetDatabase.LoadAssetAtPath<GameObject>(TownModelPath);
            if (town == null) { Debug.LogError($"[GoldenMile] {TownModelPath} is missing; no items."); return null; }
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(HeldDir);

            var sources = new Dictionary<string, (Mesh mesh, Material[] mats)>();
            foreach (var t in town.GetComponentsInChildren<Transform>(true))
                if (t.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null && t.TryGetComponent(out MeshRenderer mr)
                    && (mf.sharedMesh.name == CueMesh || mf.sharedMesh.name == EmptyCanMesh || mf.sharedMesh.name.StartsWith(BallMeshPrefix)) && !sources.ContainsKey(mf.sharedMesh.name))
                    sources[mf.sharedMesh.name] = (mf.sharedMesh, TownMaterials(mr.sharedMaterials));

            byMesh = new Dictionary<string, ItemData>();
            var items = new List<ItemData>();
            if (sources.TryGetValue(CueMesh, out var cue))
                items.Add(byMesh[CueMesh] = BuildCue(cue.mesh, cue.mats));
            else Debug.LogWarning($"[GoldenMile] No {CueMesh} mesh in {TownModelPath}.");
            foreach (var name in sources.Keys.Where(n => n.StartsWith(BallMeshPrefix)).OrderBy(n => n))
                items.Add(byMesh[name] = BuildBall(name, sources[name].mesh, sources[name].mats));
            if (sources.TryGetValue(EmptyCanMesh, out var can))
                items.Add(BuildEmptyCan(can.mesh, can.mats));
            else Debug.LogWarning($"[GoldenMile] No {EmptyCanMesh} mesh in {TownModelPath} (Art/Blender/add_cans_recycler.py); no empty cans.");

            // Last, so the ids of the items before it stay as they were. Not in the bars: hooligans drop it.
            var stick = BuildStick();
            if (stick != null) items.Add(stick);

            var db = AssetDatabase.LoadAssetAtPath<ItemDatabase>(DatabasePath);
            if (db == null) { db = ScriptableObject.CreateInstance<ItemDatabase>(); AssetDatabase.CreateAsset(db, DatabasePath); }
            var so = new SerializedObject(db);
            var list = so.FindProperty("items");
            list.arraySize = items.Count;
            for (int i = 0; i < items.Count; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
            ReloadPrefabs();
            Debug.Log($"[GoldenMile] Item prefabs built: {items.Count} items in {DatabasePath}");
            return db;
        }

        /// <summary>
        /// Reimports the built prefabs from disk. TownSceneBuilder recreates the town materials just
        /// before; prefab assets saved meanwhile keep pointing at the destroyed material objects in
        /// memory (the cue in the hand showed magenta) although the file names the right material.
        /// </summary>
        static void ReloadPrefabs()
        {
            foreach (var path in AssetDatabase.FindAssets("t:Prefab", new[] { PrefabDir }).Select(AssetDatabase.GUIDToAssetPath))
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.sharedMaterials.Any(m => m == null)) Debug.LogError($"[GoldenMile] {path}: a material is missing.");
            }
        }

        // ------------------------------------------------------------------ cue

        /// <summary>The cue's axis (butt → tip), its butt, tip and centre in mesh space: the longest extent, the butt being the thicker end.</summary>
        static (Vector3 axis, Vector3 butt, Vector3 tip, Vector3 centre, float length) CueAxis(Mesh mesh)
        {
            var v = mesh.vertices;
            Vector3 c = mesh.bounds.center;
            // The farthest vertex from the centre, then the farthest from that: the two ends.
            Vector3 a = v.OrderByDescending(p => (p - c).sqrMagnitude).First();
            Vector3 b = v.OrderByDescending(p => (p - a).sqrMagnitude).First();
            Vector3 axis = (b - a).normalized;
            float length = Vector3.Distance(a, b);
            // Thickness near each end: the spread of the vertices off the axis within 15 cm of it.
            float Thick(Vector3 end) => v.Where(p => Vector3.Distance(p, end) < 0.15f)
                .Select(p => Vector3.ProjectOnPlane(p - end, axis).magnitude).DefaultIfEmpty(0f).Max();
            if (Thick(a) < Thick(b)) { (a, b) = (b, a); axis = -axis; }
            return (axis, a, b, (a + b) * 0.5f, length);
        }

        static ItemData BuildCue(Mesh mesh, Material[] mats)
        {
            var (axis, butt, _, centre, length) = CueAxis(mesh);
            Quaternion toUp = Quaternion.FromToRotation(axis, Vector3.up);

            var item = LoadOrCreate("PoolCue");
            // World prefab: centred, along +Y.
            var world = BuildWorld("PoolCue", item, mesh, mats, toUp, -(toUp * centre), 0.55f, root =>
            {
                var col = root.AddComponent<CapsuleCollider>();
                col.direction = 1;
                col.height = length;
                col.radius = 0.018f;
            }, range: 1.7f);
            // In the hand: the grip at the origin.
            var held = BuildHeld("PoolCue_Held", mesh, mats, toUp, -(toUp * butt) - Vector3.up * CueGripFromButt);

            SetItem(item, "Cue", new Color(0.62f, 0.42f, 0.22f), ItemUse.Melee, world, held,
                CharacterSetup.SwingDuration, CharacterSetup.SwingImpactTime + SwingBlendIn, damage: 0.15f);
            var so = new SerializedObject(item);
            so.FindProperty("twoHanded").boolValue = false; // the one-handed axe clips
            so.FindProperty("gripFromButt").floatValue = CueGripFromButt;
            so.FindProperty("buttOverhang").floatValue = 0.1f;
            so.ApplyModifiedPropertiesWithoutUndo();
            return item;
        }

        // ------------------------------------------------------------------ stick

        /// <summary>
        /// The hooligans' stick, from Stick.fbx (one mesh, grip in the middle of the tape at the origin, the
        /// club along +Y): a one-handed melee item swung with the cue's clips. Null if the model is missing.
        /// </summary>
        static ItemData BuildStick()
        {
            var importer = AssetImporter.GetAtPath(StickPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogWarning($"[GoldenMile] {StickPath} is missing (run Art/Blender/make_stick.py); no stick item.");
                return null;
            }
            Directory.CreateDirectory(StickMaterialDir);
            bool changed = false;
            foreach (var (name, colour, smooth) in new[]
                     {
                         ("Stick_Wood", new Color(0.42f, 0.26f, 0.13f), 0.3f),
                         ("Stick_WoodDark", new Color(0.20f, 0.11f, 0.05f), 0.3f),
                         ("Stick_Tape", new Color(0.04f, 0.04f, 0.045f), 0.15f),
                     })
            {
                var mat = SaveMaterial(StickMaterialDir, name, colour, smooth);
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

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(StickPath);
            var mf = model != null ? model.GetComponentInChildren<MeshFilter>() : null;
            var mr = mf != null ? mf.GetComponent<MeshRenderer>() : null;
            if (mf == null || mf.sharedMesh == null || mr == null)
            {
                Debug.LogWarning($"[GoldenMile] {StickPath} has no mesh; no stick item.");
                return null;
            }
            Mesh mesh = mf.sharedMesh;
            Material[] mats = mr.sharedMaterials;
            Vector3 centre = mesh.bounds.center;
            float length = mesh.bounds.size.y;

            var item = LoadOrCreate("Stick");
            // World prefab: centred, the club along +Y.
            var world = BuildWorld("Stick", item, mesh, mats, Quaternion.identity, -centre, 0.6f, root =>
            {
                var col = root.AddComponent<CapsuleCollider>();
                col.direction = 1;
                col.height = length;
                col.radius = 0.025f;
            }, range: 1.6f);
            // In the hand: the grip at the origin, like the cue.
            var held = BuildHeld("Stick", mesh, mats, Quaternion.identity, Vector3.zero);

            SetItem(item, "Stick", new Color(0.45f, 0.28f, 0.14f), ItemUse.Melee, world, held,
                CharacterSetup.SwingDuration, CharacterSetup.SwingImpactTime + SwingBlendIn, damage: 0.1f);
            var so = new SerializedObject(item);
            so.FindProperty("maxStack").intValue = 1;
            so.FindProperty("reach").floatValue = 1.6f;
            so.FindProperty("knockdownSpeed").floatValue = 3f;
            so.FindProperty("twoHanded").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(item);
            return item;
        }

        static Material SaveMaterial(string dir, string name, Color colour, float smoothness)
        {
            string path = $"{dir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", colour);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ------------------------------------------------------------------ balls

        static ItemData BuildBall(string meshName, Mesh mesh, Material[] mats)
        {
            Vector3 centre = mesh.bounds.center;
            float radius = (mesh.bounds.extents.x + mesh.bounds.extents.y + mesh.bounds.extents.z) / 3f;
            var item = LoadOrCreate(meshName);
            var world = BuildWorld(meshName, item, mesh, mats, Quaternion.identity, -centre, 0.17f, root =>
            {
                var col = root.AddComponent<SphereCollider>();
                col.radius = radius;
            }, range: 1.6f);
            // In the hand a little bigger than on the table: a real ball vanishes in the cartoon fist.
            var held = BuildHeld(meshName + "_Held", mesh, mats, Quaternion.identity, -centre, HeldBallScale);
            Color colour = mats.Length > 0 && mats[0] != null && mats[0].HasProperty("_BaseColor") ? mats[0].GetColor("_BaseColor") : Color.white;
            SetItem(item, "Ball", colour, ItemUse.Throw, world, held,
                CharacterSetup.ThrowDuration, CharacterSetup.ThrowReleaseTime, damage: 0.1f);
            return item;
        }

        // ------------------------------------------------------------------ empty can

        /// <summary>
        /// The empty (crushed) beer can: found in trash bins and as litter, worth $1 at a CanRecycler,
        /// and throwable like a ball (it barely hurts).
        /// </summary>
        static ItemData BuildEmptyCan(Mesh mesh, Material[] mats)
        {
            Vector3 centre = mesh.bounds.center;
            Vector3 ext = mesh.bounds.extents;
            var item = AssetDatabase.LoadAssetAtPath<ItemData>(EmptyCanPath);
            if (item == null) { item = ScriptableObject.CreateInstance<ItemData>(); AssetDatabase.CreateAsset(item, EmptyCanPath); }
            var world = BuildWorld("EmptyCan", item, mesh, mats, Quaternion.identity, -centre, 0.05f, root =>
            {
                var col = root.AddComponent<CapsuleCollider>();
                col.direction = 1;
                col.radius = Mathf.Max(ext.x, ext.z) * 0.85f;
                col.height = Mathf.Max(ext.y * 2f, col.radius * 2f);
            }, range: 1.5f);
            var held = BuildHeld("EmptyCan_Held", mesh, mats, Quaternion.identity, -centre, HeldBallScale);
            SetItem(item, "Empty Can", new Color(0.96f, 0.66f, 0.12f), ItemUse.Throw, world, held,
                CharacterSetup.ThrowDuration, CharacterSetup.ThrowReleaseTime, damage: 0.02f);
            return item;
        }

        // ------------------------------------------------------------------ shared

        static ItemData LoadOrCreate(string name)
        {
            string path = $"{DataDir}/{name}.asset";
            var item = AssetDatabase.LoadAssetAtPath<ItemData>(path);
            if (item == null) { item = ScriptableObject.CreateInstance<ItemData>(); AssetDatabase.CreateAsset(item, path); }
            return item;
        }

        static void SetItem(ItemData item, string displayName, Color colour, ItemUse use, ItemPickup world, GameObject held,
            float duration, float actionTime, float damage)
        {
            var so = new SerializedObject(item);
            so.FindProperty("displayName").stringValue = displayName;
            so.FindProperty("hudColor").colorValue = colour;
            so.FindProperty("use").enumValueIndex = (int)use;
            so.FindProperty("worldPrefab").objectReferenceValue = world;
            so.FindProperty("heldPrefab").objectReferenceValue = held;
            so.FindProperty("useDuration").floatValue = duration;
            so.FindProperty("actionTime").floatValue = actionTime;
            so.FindProperty("damage").floatValue = damage;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(item);
        }

        static ItemPickup BuildWorld(string name, ItemData item, Mesh mesh, Material[] mats, Quaternion modelRotation, Vector3 modelPosition,
            float mass, System.Action<GameObject> addCollider, float range)
        {
            var root = new GameObject(name);
            try
            {
                AddModel(root.transform, mesh, mats, modelRotation, modelPosition, shadows: true);
                addCollider(root);

                var rb = root.AddComponent<Rigidbody>();
                rb.mass = mass;
                rb.linearDamping = 0.15f;
                rb.angularDamping = 0.4f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

                root.AddComponent<NetworkObject>();
                var nt = root.AddComponent<NetworkTransform>();
                nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
                nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                nt.Interpolate = true;
                root.AddComponent<NetworkRigidbody>();

                var pickup = root.AddComponent<ItemPickup>();
                var so = new SerializedObject(pickup);
                so.FindProperty("item").objectReferenceValue = item;
                so.FindProperty("range").floatValue = range;
                so.ApplyModifiedPropertiesWithoutUndo();

                string path = $"{PrefabDir}/{name}.prefab";
                GoldenMile.Town.TownKit.SetInteriorLayer(root);
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
                if (list != null && !list.Contains(prefab))
                {
                    list.Add(new NetworkPrefab { Prefab = prefab });
                    EditorUtility.SetDirty(list);
                }
                return prefab.GetComponent<ItemPickup>();
            }
            finally { Object.DestroyImmediate(root); }
        }

        static GameObject BuildHeld(string name, Mesh mesh, Material[] mats, Quaternion modelRotation, Vector3 modelPosition, float scale = 1f)
        {
            var root = new GameObject(name);
            try
            {
                AddModel(root.transform, mesh, mats, modelRotation, modelPosition, shadows: true);
                root.transform.GetChild(0).localPosition *= scale;
                root.transform.GetChild(0).localScale = Vector3.one * scale;
                return PrefabUtility.SaveAsPrefabAsset(root, $"{HeldDir}/{name}.prefab");
            }
            finally { Object.DestroyImmediate(root); }
        }

        static void AddModel(Transform parent, Mesh mesh, Material[] mats, Quaternion rotation, Vector3 position, bool shadows)
        {
            var go = new GameObject("Model");
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(position, rotation);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = mats;
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>The town's materials by their asset (TownKitBuilder makes them; the model may still hand out its own).</summary>
        static Material[] TownMaterials(Material[] mats)
        {
            mats = (Material[])mats.Clone();
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                var asset = AssetDatabase.LoadAssetAtPath<Material>($"{TownMaterialDir}/{mats[i].name}.mat");
                if (asset != null) mats[i] = asset;
            }
            return mats;
        }

        // ------------------------------------------------------------------ scene

        /// <summary>
        /// Replaces the static cues and balls of a bar module instance with item spawn points (the
        /// static ones are deactivated: a prefab override), so the server spawns real items there.
        /// Call <see cref="Build"/> first.
        /// </summary>
        public static int AddSpawnPoints(Transform bar)
        {
            if (byMesh == null) Build();
            Transform holder = null;
            int count = 0;
            foreach (var t in bar.GetComponentsInChildren<Transform>(true))
            {
                if (!t.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
                if (!byMesh.TryGetValue(mf.sharedMesh.name, out var item) || item == null) continue;

                Vector3 position;
                Quaternion rotation;
                if (mf.sharedMesh.name == CueMesh)
                {
                    var (axis, _, _, centre, _) = CueAxis(mf.sharedMesh);
                    position = t.TransformPoint(centre);
                    rotation = t.rotation * Quaternion.FromToRotation(Vector3.up, axis);
                }
                else
                {
                    position = t.TransformPoint(mf.sharedMesh.bounds.center);
                    rotation = t.rotation;
                }

                if (holder == null)
                {
                    holder = new GameObject("ItemSpawnPoints").transform;
                    holder.SetParent(bar, false);
                }
                var point = new GameObject("Spawn_" + t.name).AddComponent<ItemSpawnPoint>();
                point.transform.SetParent(holder, true);
                point.transform.SetPositionAndRotation(position, rotation);
                point.Set(item);
                t.gameObject.SetActive(false);
                count++;
            }
            return count;
        }
    }
}
