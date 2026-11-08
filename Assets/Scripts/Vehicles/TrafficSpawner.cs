using Unity.Netcode;
using UnityEngine;
using GoldenMile.Town;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Server side: when a game is hosted, bakes the vehicle NavMesh (<see cref="TrafficNavigation"/>)
    /// from the town and spawns <see cref="carCount"/> cars at free spots on the street network
    /// (cycling through the prefabs). Sits on the NetworkManager; the prefabs come from
    /// VehiclePrefabBuilder and must be in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class TrafficSpawner : MonoBehaviour
    {
        [SerializeField] GameObject[] prefabs;
        [SerializeField, Min(0)] int carCount = 4;

        NetworkManager network;
        TrafficNavigation navigation;

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.OnServerStarted += SpawnAll;
            network.OnServerStopped += StopTraffic;
        }

        void OnDestroy()
        {
            if (network != null)
            {
                network.OnServerStarted -= SpawnAll;
                network.OnServerStopped -= StopTraffic;
            }
            StopTraffic(false);
        }

        void StopTraffic(bool wasHost)
        {
            navigation?.Dispose();
            navigation = null;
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
                Debug.LogWarning("[TrafficSpawner] No town geometry for vehicle navigation.");
                return;
            }
            float clearance = 1f, spacing = 3f;
            foreach (var prefab in prefabs)
                if (prefab != null && prefab.TryGetComponent(out CarDriver car))
                {
                    clearance = Mathf.Max(clearance, car.Clearance);
                    spacing = Mathf.Max(spacing, car.HalfLength * 2f + 1f);
                }
            navigation?.Dispose();
            navigation = new TrafficNavigation(town.transform, clearance);
            // Start from the middle of a crossing: that is surely on the street network (the
            // players' spawn is on a sidewalk, which is not on the cars' NavMesh).
            var plan = town.Plan;
            Vector3 start = plan.junctions.Count > 0 ? plan.junctions[0].position : plan.spawnPoint;
            if (!navigation.Sample(start, out var origin))
            {
                Debug.LogWarning("[TrafficSpawner] No vehicle NavMesh on the streets; no traffic.");
                return;
            }
            for (int i = 0; i < carCount; i++)
            {
                var prefab = prefabs[i % prefabs.Length];
                if (prefab == null) continue;
                if (!navigation.TrySpawn(origin, spacing, out var pose))
                {
                    Debug.LogWarning("[TrafficSpawner] No free reachable position for a car.");
                    continue;
                }
                var go = Instantiate(prefab, pose.position, pose.rotation);
                if (go.TryGetComponent(out CarDriver d)) d.Navigation = navigation;
                go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
                Physics.SyncTransforms();
            }
        }
    }
}
