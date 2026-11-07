using System;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// Thin network layer of the player prefab. Movement and animation are owner-authoritative
    /// (NetworkTransform and NetworkAnimator in Owner mode), so only the owning client runs the
    /// input-driven components; everyone else just shows the replicated result.
    /// Announces the local player so the camera can follow it.
    /// </summary>
    public class PlayerNetwork : NetworkBehaviour
    {
        [Tooltip("Components that only the owner runs (input, movement). Keep them disabled in the prefab.")]
        [SerializeField] Behaviour[] ownerOnly;

        /// <summary>Raised when this client's own player spawns / despawns.</summary>
        public static event Action<PlayerNetwork> LocalPlayerSpawned;
        public static event Action<PlayerNetwork> LocalPlayerDespawned;

        public static PlayerNetwork Local { get; private set; }

        public override void OnNetworkSpawn()
        {
            name = $"Player {OwnerClientId}" + (IsOwner ? " (local)" : "");
            if (!IsOwner) return;

            foreach (var b in ownerOnly) b.enabled = true;
            Local = this;
            LocalPlayerSpawned?.Invoke(this);
        }

        public override void OnNetworkDespawn()
        {
            if (Local != this) return;

            foreach (var b in ownerOnly) b.enabled = false;
            Local = null;
            LocalPlayerDespawned?.Invoke(this);
        }
    }
}
