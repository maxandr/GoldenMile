using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Server side: when a game is hosted, spawns one networked copy of each car prefab on the
    /// <see cref="route"/>, spread evenly along it. Sits on the NetworkManager (TownSceneBuilder adds
    /// it); the prefabs come from VehiclePrefabBuilder and must be in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class TrafficSpawner : MonoBehaviour
    {
        [SerializeField] GameObject[] prefabs;
        [SerializeField] CarRoute route;
        [Tooltip("Where along the route the first car starts (m).")]
        [SerializeField] float startDistance = 20f;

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
            if (route == null || prefabs == null || prefabs.Length == 0)
            {
                Debug.LogWarning("[TrafficSpawner] No route or no car prefabs; no traffic.");
                return;
            }
            for (int i = 0; i < prefabs.Length; i++)
            {
                if (prefabs[i] == null) continue;
                float distance = route.Wrap(startDistance + route.Length * i / prefabs.Length);
                var driver = prefabs[i].GetComponent<CarDriver>();
                Pose pose = route.PoseAt(distance, driver != null ? driver.Wheelbase : 2f);
                var go = Instantiate(prefabs[i], pose.position, pose.rotation);
                if (go.TryGetComponent(out CarDriver d))
                {
                    d.Route = route;
                    d.Distance = distance;
                }
                go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            }
        }
    }
}
