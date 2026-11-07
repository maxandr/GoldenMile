using System.Collections.Generic;
using GoldenMile.Vehicles;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Builds a networked prefab for each car (VehicleSetup.Vehicles) in
    /// Assets/Prefabs/Vehicles/{name}.prefab and adds it to the network prefab list:
    ///   root  NetworkObject, NetworkTransform (Server), kinematic Rigidbody, BoxCollider,
    ///         CarDriver (server drives it along the CarRoute), CarWheels (spins the wheels everywhere)
    ///   child the car model (Body + Wheel_FL/FR/RL/RR).
    /// GoldenMile > Build Vehicle Prefabs; TownSceneBuilder calls it too.
    /// </summary>
    static class VehiclePrefabBuilder
    {
        const string PrefabDir = "Assets/Prefabs/Vehicles";
        const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";

        [MenuItem("GoldenMile/Build Vehicle Prefabs")]
        public static GameObject[] Build()
        {
            VehicleSetup.SetupMaterials();
            System.IO.Directory.CreateDirectory(PrefabDir);
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            var result = new List<GameObject>();
            foreach (string name in VehicleSetup.Vehicles)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(VehicleSetup.ModelPath(name));
                if (model == null)
                {
                    Debug.LogWarning($"[GoldenMile] {VehicleSetup.ModelPath(name)} is missing; no {name}.");
                    continue;
                }
                var prefab = BuildOne(name, model);
                if (prefab == null) continue;
                result.Add(prefab);
                if (list != null && !list.Contains(prefab))
                {
                    list.Add(new NetworkPrefab { Prefab = prefab });
                    EditorUtility.SetDirty(list);
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[GoldenMile] Vehicle prefabs built: {result.Count} in {PrefabDir}");
            return result.ToArray();
        }

        static GameObject BuildOne(string name, GameObject model)
        {
            var root = new GameObject(name);
            try
            {
                var car = (GameObject)PrefabUtility.InstantiatePrefab(model);
                car.name = name + "Model";
                car.transform.SetParent(root.transform, false);

                Transform Wheel(string n)
                {
                    foreach (var t in car.GetComponentsInChildren<Transform>())
                        if (t.name == n) return t;
                    return null;
                }
                Transform fl = Wheel("Wheel_FL"), fr = Wheel("Wheel_FR"), rl = Wheel("Wheel_RL"), rr = Wheel("Wheel_RR");
                if (fl == null || fr == null || rl == null || rr == null)
                {
                    Debug.LogError($"[GoldenMile] {name}: Wheel_FL/FR/RL/RR not found in the model; rerun prepare_meshy_vehicle.py.");
                    return null;
                }
                float wheelbase = Mathf.Abs(fl.position.z - rl.position.z);

                Transform body = Wheel(name + "_Body");
                var bounds = body != null && body.TryGetComponent(out Renderer br) ? br.bounds : new Bounds(Vector3.up, Vector3.one * 2f);

                root.AddComponent<NetworkObject>();
                var nt = root.AddComponent<NetworkTransform>();
                nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
                nt.SyncPositionX = nt.SyncPositionY = nt.SyncPositionZ = true;
                nt.SyncRotAngleX = nt.SyncRotAngleZ = false;
                nt.SyncRotAngleY = true;
                nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                nt.Interpolate = true;

                // Kinematic: the car is moved by CarDriver, it only pushes nothing and blocks players.
                var rb = root.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                rb.interpolation = RigidbodyInterpolation.None;

                // Body box from the bottom of the body to the roof (not the luggage), lifted off the road.
                var box = root.AddComponent<BoxCollider>();
                float bottom = 0.2f, top = Mathf.Min(bounds.max.y, 1.65f);
                box.center = new Vector3(bounds.center.x, (bottom + top) / 2f, bounds.center.z);
                box.size = new Vector3(bounds.size.x, top - bottom, bounds.size.z);

                var driver = root.AddComponent<CarDriver>();
                var so = new SerializedObject(driver);
                so.FindProperty("wheelbase").floatValue = wheelbase;
                so.FindProperty("halfSize").vector2Value = new Vector2(bounds.extents.x, bounds.extents.z);
                so.ApplyModifiedPropertiesWithoutUndo();

                var wheels = root.AddComponent<CarWheels>();
                so = new SerializedObject(wheels);
                var front = so.FindProperty("frontWheels");
                front.arraySize = 2;
                front.GetArrayElementAtIndex(0).objectReferenceValue = fl;
                front.GetArrayElementAtIndex(1).objectReferenceValue = fr;
                var rear = so.FindProperty("rearWheels");
                rear.arraySize = 2;
                rear.GetArrayElementAtIndex(0).objectReferenceValue = rl;
                rear.GetArrayElementAtIndex(1).objectReferenceValue = rr;
                so.FindProperty("wheelbase").floatValue = wheelbase;
                so.ApplyModifiedPropertiesWithoutUndo();

                return PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/{name}.prefab");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
