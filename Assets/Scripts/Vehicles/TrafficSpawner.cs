using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Server side: when a game is hosted, spawns one networked copy of each car prefab on each of
    /// the <see cref="routes"/>, spread evenly along it. Sits on the NetworkManager (TownSceneBuilder
    /// adds it, one route per avenue); the prefabs come from VehiclePrefabBuilder and must be in
    /// the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class TrafficSpawner : MonoBehaviour
    {
        [SerializeField] GameObject[] prefabs;
        [SerializeField] CarRoute[] routes;
        [Tooltip("Where along each route the first car starts (m).")]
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
            if (routes == null || routes.Length == 0 || prefabs == null || prefabs.Length == 0)
            {
                Debug.LogWarning("[TrafficSpawner] No routes or no car prefabs; no traffic.");
                return;
            }
            for (int r = 0; r < routes.Length; r++)
            {
                CarRoute route = routes[r];
                if (route == null) continue;
                for (int i = 0; i < prefabs.Length; i++)
                {
                    if (prefabs[i] == null) continue;
                    // Stagger the routes so the cars on parallel avenues don't drive in step.
                    float distance = route.Wrap(startDistance + route.Length * (i + r / (float)routes.Length) / prefabs.Length);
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
}
