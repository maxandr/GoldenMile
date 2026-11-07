using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Something a player can use with Interact (E): the bartender, a mug of beer, later doors,
    /// toilets and so on. The local player's <c>PlayerInteractor</c> picks the one it is looking
    /// at within <see cref="Range"/>, shows <see cref="Prompt"/> and, on E, asks the server, which
    /// re-checks <see cref="CanInteract"/> and calls <see cref="Interact"/>. Player code sees
    /// interactables only through this class, so it does not depend on what they are.
    /// It is a NetworkBehaviour so the request can name it (NetworkBehaviourReference); spawned
    /// instances register themselves in <see cref="All"/>.
    /// </summary>
    public abstract class Interactable : NetworkBehaviour
    {
        static readonly List<Interactable> all = new();

        /// <summary>Every spawned interactable, on every instance.</summary>
        public static IReadOnlyList<Interactable> All => all;

        [Tooltip("How close (horizontally, m) the player's feet must be to InteractPoint.")]
        [SerializeField] protected float range = 1.6f;

        public float Range => range;

        /// <summary>The point the player looks at and walks up to.</summary>
        public virtual Vector3 InteractPoint => transform.position;

        /// <summary>What E does, shown by the HUD ("Order Beer").</summary>
        public abstract string Prompt { get; }

        /// <summary>Whether <paramref name="player"/> may use it now. Runs on the owner (to show the
        /// prompt) and again on the server (which decides), so it may only read replicated state.</summary>
        public virtual bool CanInteract(GameObject player) => true;

        /// <summary>Server only: <paramref name="player"/> used it (already checked).</summary>
        public abstract void Interact(GameObject player);

        public override void OnNetworkSpawn()
        {
            if (!all.Contains(this)) all.Add(this);
        }

        public override void OnNetworkDespawn() => all.Remove(this);

        public override void OnDestroy()
        {
            all.Remove(this);
            base.OnDestroy();
        }
    }
}
