using GoldenMile.Drinks;
using GoldenMile.Items;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds the networked can of beer the bartender serves, Assets/Prefabs/Drinks/BeerCan.prefab,
    /// and adds it to the network prefab list:
    ///   root  NetworkObject, DrinkPickup (Beer.asset); no NetworkTransform: it stands still and
    ///         its spawn position is sent with the spawn
    ///   child the mesh of the town's BeerCan (Town.fbx, Art/Blender/add_cans_recycler.py; pivot at
    ///         the bottom centre).
    /// Beer.asset leaves an empty can (ItemPrefabBuilder's EmptyCan item) in the drinker's inventory.
    /// GoldenMile > Build Drink Prefabs; TownSceneBuilder calls it too (after the town materials and the items exist).
    /// </summary>
    static class DrinkPrefabBuilder
    {
        public const string CanPrefabPath = "Assets/Prefabs/Drinks/BeerCan.prefab";
        const string OldMugPrefabPath = "Assets/Prefabs/Drinks/BeerMug.prefab";
        const string TownModelPath = "Assets/Art/Town/Town.fbx";
        const string TownMaterialDir = "Assets/Art/Town/Materials";
        const string CanModelName = "BeerCan";
        const string BeerPath = "Assets/Data/Drinks/Beer.asset";
        const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";

        [MenuItem("GoldenMile/Build Drink Prefabs")]
        public static DrinkPickup Build()
        {
            if (!AddCanModel(null, out _))
            {
                Debug.LogError($"[GoldenMile] No {CanModelName} in {TownModelPath} (run Art/Blender/add_cans_recycler.py and export); no beer can prefab.");
                return null;
            }

            var beer = AssetDatabase.LoadAssetAtPath<DrinkData>(BeerPath);
            if (beer == null) Debug.LogWarning($"[GoldenMile] {BeerPath} is missing; the can holds nothing.");
            else
            {
                var beerSo = new SerializedObject(beer);
                var empty = AssetDatabase.LoadAssetAtPath<ItemData>(ItemPrefabBuilder.EmptyCanPath);
                if (empty == null) Debug.LogWarning($"[GoldenMile] {ItemPrefabBuilder.EmptyCanPath} is missing (Build Item Prefabs); beer leaves no empty can.");
                beerSo.FindProperty("empty").objectReferenceValue = empty;
                beerSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(beer);
            }

            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            // The bartender used to serve a mug.
            var oldMug = AssetDatabase.LoadAssetAtPath<GameObject>(OldMugPrefabPath);
            if (oldMug != null)
            {
                if (list != null && list.Contains(oldMug)) { list.Remove(new NetworkPrefab { Prefab = oldMug }); EditorUtility.SetDirty(list); }
                AssetDatabase.DeleteAsset(OldMugPrefabPath);
            }

            var root = new GameObject("BeerCan");
            try
            {
                AddCanModel(root.transform, out _);
                root.AddComponent<NetworkObject>();
                var pickup = root.AddComponent<DrinkPickup>();
                var so = new SerializedObject(pickup);
                so.FindProperty("drink").objectReferenceValue = beer;
                so.FindProperty("range").floatValue = 1.4f;
                so.ApplyModifiedPropertiesWithoutUndo();

                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CanPrefabPath));
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, CanPrefabPath);

                if (list != null && !list.Contains(prefab))
                {
                    list.Add(new NetworkPrefab { Prefab = prefab });
                    EditorUtility.SetDirty(list);
                }
                AssetDatabase.SaveAssets();
                Debug.Log("[GoldenMile] Drink prefab built: " + CanPrefabPath);
                return prefab.GetComponent<DrinkPickup>();
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Adds the can's mesh (from the town model) as a child <paramref name="name"/> of <paramref name="parent"/>,
        /// with its bottom centre at the parent's origin. With a null parent it only checks that the
        /// mesh exists. <paramref name="height"/> is the can's height in metres.
        /// </summary>
        public static bool AddCanModel(Transform parent, out float height, string name = "Can")
        {
            height = 0f;
            var town = AssetDatabase.LoadAssetAtPath<GameObject>(TownModelPath);
            if (town == null) return false;
            Transform source = null;
            foreach (var t in town.GetComponentsInChildren<Transform>(true))
                if (t.name == CanModelName) { source = t; break; }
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
