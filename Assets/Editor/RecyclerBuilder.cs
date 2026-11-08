using GoldenMile.Items;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Puts a can recycling machine (<see cref="CanRecycler"/>) on the sidewalk in front of a bar,
    /// beside the door, and a few empty cans lying around it (<see cref="ItemSpawnPoint"/>s).
    /// The machine is an in-scene placed NetworkObject (hashed by TownSceneBuilder) with the
    /// town's CanRecycler mesh (Town.fbx, Art/Blender/add_cans_recycler.py; front with the slot
    /// along +Z) and a box collider; it takes the EmptyCan item (ItemPrefabBuilder) for $1 each.
    /// Called by TownSceneBuilder for every bar, after ItemPrefabBuilder.Build.
    /// </summary>
    static class RecyclerBuilder
    {
        const string TownModelPath = "Assets/Art/Town/Town.fbx";
        const string ModelName = "CanRecycler";
        // From the bar's pivot (middle of its front on the building line), in the bar's axes.
        const float FromFacade = 0.55f;
        const float FromCorner = 1.3f;
        const int LitterPerBar = 3;

        public static CanRecycler AddRecycler(Transform bar, int seed)
        {
            var source = FindModel();
            var can = AssetDatabase.LoadAssetAtPath<ItemData>(ItemPrefabBuilder.EmptyCanPath);
            if (source.mesh == null || can == null)
            {
                Debug.LogWarning($"[GoldenMile] No can recycler at {bar.name}: {ModelName} mesh in Town.fbx or {ItemPrefabBuilder.EmptyCanPath} is missing.");
                return null;
            }

            // The bar's width from its renderers, in its own axes.
            float halfWidth = 4f;
            var rs = bar.GetComponentsInChildren<Renderer>();
            if (rs.Length > 0)
            {
                float minX = float.MaxValue, maxX = float.MinValue;
                foreach (var r in rs)
                {
                    Bounds b = r.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                        float x = bar.InverseTransformPoint(corner).x;
                        minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                    }
                }
                halfWidth = Mathf.Min(-minX, maxX);
            }

            var go = new GameObject("CanRecycler_" + bar.name);
            Vector3 at = bar.TransformPoint(new Vector3(halfWidth - FromCorner, 0f, FromFacade));
            at.y = Ground(at, bar.position.y + TownPlan.SidewalkHeight);
            go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(bar.forward));
            go.isStatic = false;

            var model = new GameObject("Model");
            model.transform.SetParent(go.transform, false);
            Bounds mb = source.mesh.bounds;
            model.transform.localPosition = new Vector3(-mb.center.x, -mb.min.y, -mb.center.z);
            model.AddComponent<MeshFilter>().sharedMesh = source.mesh;
            var mr = model.AddComponent<MeshRenderer>();
            mr.sharedMaterials = DrinkPrefabBuilder.TownMaterials(source.mats);

            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(mb.size.x * 0.9f, mb.size.y, mb.size.z * 0.9f);
            box.center = new Vector3(0f, mb.size.y / 2f, 0f);

            go.AddComponent<NetworkObject>();
            var recycler = go.AddComponent<CanRecycler>();
            var so = new SerializedObject(recycler);
            so.FindProperty("accepted").objectReferenceValue = can;
            so.FindProperty("slot").vector3Value = new Vector3(0f, 1.1f, mb.extents.z + 0.05f);
            so.FindProperty("range").floatValue = 1.8f;
            so.ApplyModifiedPropertiesWithoutUndo();

            AddLitter(bar, go.transform, can, halfWidth, seed);
            return recycler;
        }

        /// <summary>A few empty cans dropped on the sidewalk in front of the bar.</summary>
        static void AddLitter(Transform bar, Transform recycler, ItemData can, float halfWidth, int seed)
        {
            if (can.WorldPrefab == null) return;
            var col = can.WorldPrefab.GetComponent<CapsuleCollider>();
            float lift = col != null ? col.height / 2f : 0.05f;
            var rng = new System.Random(seed);
            var holder = new GameObject("LitterSpawnPoints").transform;
            holder.SetParent(bar, true);
            for (int i = 0; i < LitterPerBar; i++)
            {
                float x = (float)(rng.NextDouble() * 2 - 1) * (halfWidth - 1f);
                float z = 0.6f + (float)rng.NextDouble() * 1.2f;
                Vector3 at = bar.TransformPoint(new Vector3(x, 0f, z));
                at.y = Ground(at, bar.position.y + TownPlan.SidewalkHeight) + lift;
                var point = new GameObject("Spawn_EmptyCan_" + i).AddComponent<ItemSpawnPoint>();
                point.transform.SetParent(holder, true);
                point.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f));
                point.Set(can);
            }
        }

        /// <summary>The height of the ground under <paramref name="at"/> (the town's colliders), or <paramref name="fallback"/>.</summary>
        public static float Ground(Vector3 at, float fallback)
        {
            Physics.SyncTransforms();
            var ray = new Ray(at + Vector3.up * 3f, Vector3.down);
            float best = float.NegativeInfinity;
            foreach (var h in Physics.RaycastAll(ray, 6f, ~0, QueryTriggerInteraction.Ignore))
                if (h.point.y > best && h.normal.y > 0.7f) best = h.point.y;
            return float.IsNegativeInfinity(best) || best > fallback + 0.6f ? fallback : best;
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
