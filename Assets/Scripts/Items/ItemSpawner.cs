using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Items
{
    /// <summary>
    /// Server side: when a game is hosted, spawns the world prefab of every <see cref="ItemSpawnPoint"/>
    /// in the loaded scenes, resting where it lies (<see cref="ItemPickup.ServerPlace"/>) until something
    /// moves it. Sits on the NetworkManager (TownSceneBuilder adds it); the world prefabs must be in
    /// the network prefab list (ItemPrefabBuilder adds them).
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class ItemSpawner : MonoBehaviour
    {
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
            int count = 0;
            foreach (var point in FindObjectsByType<ItemSpawnPoint>(FindObjectsInactive.Exclude))
            {
                var prefab = point.Item != null ? point.Item.WorldPrefab : null;
                if (prefab == null) continue;
                var pickup = Instantiate(prefab, point.transform.position, point.transform.rotation);
                pickup.ServerPlace();
                pickup.NetworkObject.Spawn(true);
                count++;
            }
            Debug.Log($"[ItemSpawner] Spawned {count} items.");
        }
    }
}
