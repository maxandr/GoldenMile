using GoldenMile.Items;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Puts searchable street trash bins (<see cref="TrashBin"/>: 0-3 empty cans, then empty for a
    /// while) into the town scene: beside every <see cref="LampsPerBin"/>-th street lamp of the plan and
    /// next to every can recycler. Each is an in-scene placed NetworkObject (hashed by
    /// TownSceneBuilder) with the town's TrashBin mesh (Town.fbx, Art/Blender/add_cans_recycler.py;
    /// the mouth faces +Z) and a capsule collider. Called by TownSceneBuilder after the items exist.
    /// </summary>
    static class TrashBinBuilder
    {
        const string TownModelPath = "Assets/Art/Town/Town.fbx";
        const string ModelName = "TrashBin";
        const int LampsPerBin = 3;
        // From the lamp, along the sidewalk (m).
        const float BesideLamp = 1.3f;

        public static int AddBins(TownPlan plan, System.Collections.Generic.IEnumerable<CanRecycler> recyclers)
        {
            var model = FindModel();
            var can = AssetDatabase.LoadAssetAtPath<ItemData>(ItemPrefabBuilder.EmptyCanPath);
            if (model.mesh == null || can == null)
            {
                Debug.LogWarning($"[GoldenMile] No trash bins: {ModelName} mesh in Town.fbx or {ItemPrefabBuilder.EmptyCanPath} is missing.");
                return 0;
            }
            var root = new GameObject("TrashBins").transform;
            int n = 0, lamp = 0;
            foreach (var prop in plan.props)
            {
                if (prop.kind != PropKind.StreetLamp || lamp++ % LampsPerBin != 0) continue;
                var rot = Quaternion.Euler(0f, prop.yaw, 0f);
                AddBin(root, model, can, prop.position + rot * Vector3.right * BesideLamp, rot, n++);
            }
            foreach (var r in recyclers)
            {
                if (r == null) continue;
                Transform t = r.transform;
                AddBin(root, model, can, t.position - t.right * 0.9f, t.rotation, n++);
            }
            return n;
        }

        static void AddBin(Transform root, (Mesh mesh, Material[] mats) model, ItemData can, Vector3 at, Quaternion rotation, int index)
        {
            at.y = RecyclerBuilder.Ground(at, TownPlan.SidewalkHeight);
            var go = new GameObject($"TrashBin_{index:000}");
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(at, rotation);

            var m = new GameObject("Model");
            m.transform.SetParent(go.transform, false);
            Bounds b = model.mesh.bounds;
            m.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
            m.AddComponent<MeshFilter>().sharedMesh = model.mesh;
            m.AddComponent<MeshRenderer>().sharedMaterials = DrinkPrefabBuilder.TownMaterials(model.mats);

            var col = go.AddComponent<CapsuleCollider>();
            col.radius = Mathf.Min(b.extents.x, b.extents.z) * 0.95f;
            col.height = b.size.y;
            col.center = new Vector3(0f, b.size.y / 2f, 0f);

            go.AddComponent<NetworkObject>();
            var bin = go.AddComponent<TrashBin>();
            var so = new SerializedObject(bin);
            so.FindProperty("loot").objectReferenceValue = can;
            so.FindProperty("mouth").vector3Value = new Vector3(0f, b.size.y * 0.9f, b.extents.z * 0.8f);
            so.FindProperty("range").floatValue = 1.6f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static (Mesh mesh, Material[] mats) FindModel()
        {
            var town = AssetDatabase.LoadAssetAtPath<GameObject>(TownModelPath);
            if (town == null) return default;
            foreach (var t in town.GetComponentsInChildren<Transform>(true))
                if (t.name == ModelName && t.TryGetComponent(out MeshFilter mf) && t.TryGetComponent(out MeshRenderer mr))
                    return (mf.sharedMesh, mr.sharedMaterials);
            return default;
        }
    }
}
