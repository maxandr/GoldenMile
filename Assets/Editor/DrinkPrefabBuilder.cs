using GoldenMile.Drinks;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds the networked mug of beer the bartender serves, Assets/Prefabs/Drinks/BeerMug.prefab,
    /// and adds it to the network prefab list:
    ///   root  NetworkObject, DrinkPickup (Beer.asset); no NetworkTransform: it stands still and
    ///         its spawn position is sent with the spawn
    ///   child the mesh of the town's BeerMug_01, the mugs on the bar tables (Town.fbx; pivot at
    ///         the bottom centre).
    /// GoldenMile > Build Drink Prefabs; TownSceneBuilder calls it too (after the town materials exist).
    /// </summary>
    static class DrinkPrefabBuilder
    {
        public const string MugPrefabPath = "Assets/Prefabs/Drinks/BeerMug.prefab";
        const string OldCanPrefabPath = "Assets/Prefabs/Drinks/BeerCan.prefab";
        const string TownModelPath = "Assets/Art/Town/Town.fbx";
        const string TownMaterialDir = "Assets/Art/Town/Materials";
        const string MugModelName = "BeerMug_01";
        const string BeerPath = "Assets/Data/Drinks/Beer.asset";
        const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";

        [MenuItem("GoldenMile/Build Drink Prefabs")]
        public static DrinkPickup Build()
        {
            if (!AddMugModel(null, out _))
            {
                Debug.LogError($"[GoldenMile] No {MugModelName} in {TownModelPath}; no beer mug prefab.");
                return null;
            }

            var beer = AssetDatabase.LoadAssetAtPath<DrinkData>(BeerPath);
            if (beer == null) Debug.LogWarning($"[GoldenMile] {BeerPath} is missing; the mug holds nothing.");

            // The bartender used to serve a can: the prefab is renamed, so it keeps its GUID and
            // whatever already points at it (the network prefab list, the scene's bartenders).
            if (AssetDatabase.LoadAssetAtPath<GameObject>(OldCanPrefabPath) != null)
            {
                string error = AssetDatabase.MoveAsset(OldCanPrefabPath, MugPrefabPath);
                if (!string.IsNullOrEmpty(error)) Debug.LogWarning($"[GoldenMile] Could not rename {OldCanPrefabPath}: {error}");
            }

            var root = new GameObject("BeerMug");
            try
            {
                AddMugModel(root.transform, out _);
                root.AddComponent<NetworkObject>();
                var pickup = root.AddComponent<DrinkPickup>();
                var so = new SerializedObject(pickup);
                so.FindProperty("drink").objectReferenceValue = beer;
                so.FindProperty("range").floatValue = 1.4f;
                so.ApplyModifiedPropertiesWithoutUndo();

                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(MugPrefabPath));
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, MugPrefabPath);

                var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
                if (list != null && !list.Contains(prefab))
                {
                    list.Add(new NetworkPrefab { Prefab = prefab });
                    EditorUtility.SetDirty(list);
                }
                AssetDatabase.SaveAssets();
                Debug.Log("[GoldenMile] Drink prefab built: " + MugPrefabPath);
                return prefab.GetComponent<DrinkPickup>();
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Adds the mug's mesh (from the town model) as a child <paramref name="name"/> of <paramref name="parent"/>,
        /// with its bottom centre at the parent's origin. With a null parent it only checks that the
        /// mesh exists. <paramref name="height"/> is the mug's height in metres.
        /// </summary>
        public static bool AddMugModel(Transform parent, out float height, string name = "Mug")
        {
            height = 0f;
            var town = AssetDatabase.LoadAssetAtPath<GameObject>(TownModelPath);
            if (town == null) return false;
            Transform source = null;
            foreach (var t in town.GetComponentsInChildren<Transform>(true))
                if (t.name == MugModelName) { source = t; break; }
            if (source == null || !source.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null
                || !source.TryGetComponent(out MeshRenderer mr)) return false;

            var b = mf.sharedMesh.bounds;
            height = b.size.y;
            if (parent == null) return true;

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = TownMaterials(mr.sharedMaterials);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return true;
        }

        /// <summary>
        /// The town's materials by their asset (TownSceneBuilder recreates them; while it runs the
        /// model can still hand out the old, deleted ones, which would save as missing).
        /// </summary>
        public static Material[] TownMaterials(Material[] mats)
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
    }
}
