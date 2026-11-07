using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Networking
{
    /// <summary>
    /// Server-side connection approval: refuses players beyond <see cref="Connection.MaxPlayers"/>
    /// and decides where each player object spawns (around a spawn point, facing a target).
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

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.ConnectionApprovalCallback = Approve;
        }

        void OnDestroy()
        {
            if (network != null && network.ConnectionApprovalCallback == Approve)
                network.ConnectionApprovalCallback = null;
        }

        void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            int index = network.ConnectedClientsIds.Count;
            if (index >= Connection.MaxPlayers)
            {
                response.Approved = false;
                response.Reason = "The game is full.";
                return;
            }

            response.Approved = true;
            response.CreatePlayerObject = true;
            response.Position = SlotPosition(index, out Quaternion rotation);
            response.Rotation = rotation;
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
