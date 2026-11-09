using Unity.Netcode;
using UnityEngine;
using GoldenMile.Town;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Server side: when a game is hosted, computes the lanes (<see cref="TrafficNetwork"/>) from the
    /// town plan and spawns <see cref="carCount"/> cars at free spots on them (cycling through the
    /// prefabs). Sits on the NetworkManager; the prefabs come from VehiclePrefabBuilder and must be
    /// in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class TrafficSpawner : MonoBehaviour
    {
        [SerializeField] GameObject[] prefabs;
        [SerializeField, Min(0)] int carCount = 4;

        NetworkManager network;

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.OnServerStarted += SpawnAll;
        }

        void OnDestroy()
        {
            if (network != null) network.OnServerStarted -= SpawnAll;
        }

        void SpawnAll()
        {
            if (prefabs == null || prefabs.Length == 0 || carCount == 0)
            {
                Debug.LogWarning("[TrafficSpawner] No car prefabs or traffic disabled.");
                return;
            }
            var town = TownLayout.Current;
            if (town == null)
            {
                Debug.LogWarning("[TrafficSpawner] No town plan for traffic.");
                return;
            }
            float spacing = 3f;
            foreach (var prefab in prefabs)
                if (prefab != null && prefab.TryGetComponent(out CarDriver car))
                    spacing = Mathf.Max(spacing, car.HalfLength * 2f + 2f);

            var lanes = new TrafficNetwork(town.Plan);
            for (int i = 0; i < carCount; i++)
            {
                var prefab = prefabs[i % prefabs.Length];
                if (prefab == null || !prefab.TryGetComponent(out CarDriver template)) continue;
                if (!lanes.TrySpawn(spacing, out var lane, out float s))
                {
                    Debug.LogWarning("[TrafficSpawner] No free spot for a car.");
                    continue;
                }
                Vector3 direction = lane.TangentAt(s);
                Vector3 position = lane.PointAt(s) + direction * (template.Wheelbase / 2f);
                var go = Instantiate(prefab, position, Quaternion.LookRotation(direction));
                go.GetComponent<CarDriver>().PlaceOn(lanes, lane, s);
                go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
                Physics.SyncTransforms();
            }
        }
    }
}
