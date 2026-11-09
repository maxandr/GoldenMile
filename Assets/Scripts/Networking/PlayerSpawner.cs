using System.Collections.Generic;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Networking
{
    /// <summary>
    /// Server-side connection approval: refuses players beyond <see cref="Connection.MaxPlayers"/> and
    /// clients with another town, and decides where each player object spawns (around a spawn point,
    /// facing a target; where they left, for a player coming back). Keeps what players leave behind,
    /// by the player key of their <see cref="JoinTicket"/>, for as long as this application runs.
    /// Needs NetworkConfig.ConnectionApproval on the same NetworkManager.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class PlayerSpawner : MonoBehaviour
    {
        [SerializeField] Transform spawnPoint;
        [Tooltip("Players spawn facing this point (optional).")]
        [SerializeField] Transform lookAt;
        [Tooltip("Distance between neighbouring spawn slots, in metres.")]
        [SerializeField] float spacing = 1.2f;

        NetworkManager network;
        readonly Dictionary<ulong, string> keys = new();
        readonly Dictionary<string, PlayerReturnData> left = new();

        public static PlayerSpawner Instance { get; private set; }

        void Awake()
        {
            Instance = this;
            network = GetComponent<NetworkManager>();
            network.ConnectionApprovalCallback = Approve;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (network != null && network.ConnectionApprovalCallback == Approve)
                network.ConnectionApprovalCallback = null;
        }

        void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            // Without a ticket (a test starting the NetworkManager directly) the player just has no way back.
            bool hasTicket = JoinTicket.TryDecode(request.Payload, out string key, out int townSeed);
            int ownSeed = TownLayout.Current != null && TownLayout.Current.Plan != null ? TownLayout.Current.Plan.seed : 0;
            if (hasTicket && townSeed != ownSeed)
            {
                response.Approved = false;
                response.Reason = "This game is in another town: update the game.";
                return;
            }

            // Back before the server noticed the old connection is dead: that one saves the player and goes.
            if (hasTicket)
                foreach (var pair in new List<KeyValuePair<ulong, string>>(keys))
                    if (pair.Value == key && pair.Key != request.ClientNetworkId && network.ConnectedClients.ContainsKey(pair.Key))
                        network.DisconnectClient(pair.Key);

            int index = network.ConnectedClientsIds.Count;
            if (index >= Connection.MaxPlayers)
            {
                response.Approved = false;
                response.Reason = "The game is full.";
                return;
            }

            if (hasTicket) keys[request.ClientNetworkId] = key;
            response.Approved = true;
            response.CreatePlayerObject = true;
            if (hasTicket && left.TryGetValue(key, out PlayerReturnData returning))
            {
                response.Position = returning.position;
                response.Rotation = returning.rotation;
                return;
            }
            response.Position = SlotPosition(index, out Quaternion rotation);
            response.Rotation = rotation;
        }

        /// <summary>Server: keeps what this client's player had, for when the same player returns.</summary>
        public void Keep(ulong clientId, PlayerReturnData data)
        {
            if (keys.TryGetValue(clientId, out string key)) left[key] = data;
        }

        /// <summary>Server: what this client's player left behind last time, if anything; it is theirs again now.</summary>
        public bool TryTakeBack(ulong clientId, out PlayerReturnData data)
        {
            data = null;
            return keys.TryGetValue(clientId, out string key) && left.Remove(key, out data);
        }

        /// <summary>Slots in a row across the spawn point: 0, +1, -1, +2, ...</summary>
        Vector3 SlotPosition(int index, out Quaternion rotation)
        {
            Vector3 origin = spawnPoint != null ? spawnPoint.position : Vector3.zero;
            rotation = spawnPoint != null ? Quaternion.Euler(0f, spawnPoint.eulerAngles.y, 0f) : Quaternion.identity;
            if (lookAt != null)
            {
                Vector3 dir = lookAt.position - origin; dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f) rotation = Quaternion.LookRotation(dir);
            }

            int side = (index + 1) / 2 * (index % 2 == 1 ? 1 : -1);
            return origin + rotation * Vector3.right * (side * spacing) + Vector3.up * 0.1f;
        }
    }
}
