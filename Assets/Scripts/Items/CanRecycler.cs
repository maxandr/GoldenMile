using GoldenMile.Gameplay;
using UnityEngine;

namespace GoldenMile.Items
{
    /// <summary>
    /// A can recycling machine on the sidewalk by every bar. E ("Recycle N cans") takes every
    /// <see cref="accepted"/> item (the empty can) out of the player's <see cref="IItemHolder"/>
    /// and pays <see cref="pricePerItem"/> dollars apiece into the player's <see cref="IWallet"/>.
    /// The server decides (it re-checks <see cref="CanInteract"/>); the prompt reads only
    /// replicated state. An in-scene placed NetworkObject (RecyclerBuilder, called by
    /// TownSceneBuilder); it never moves, so it has no NetworkTransform.
    /// </summary>
    public class CanRecycler : Interactable
    {
        [Tooltip("The item the machine takes (the empty can).")]
        [SerializeField] ItemData accepted;
        [Tooltip("Dollars paid for one item.")]
        [SerializeField] int pricePerItem = 1;
        [Tooltip("Where the player looks and walks up to: the slot, relative to the machine.")]
        [SerializeField] Vector3 slot = new(0f, 1.1f, 0.35f);

        void Awake() => NavBlocker.Block(gameObject);

        public override Vector3 InteractPoint => transform.TransformPoint(slot);

        public override string Prompt
        {
            get
            {
                var local = Unity.Netcode.NetworkManager.Singleton != null ? Unity.Netcode.NetworkManager.Singleton.LocalClient?.PlayerObject : null;
                int n = local != null && local.TryGetComponent(out IItemHolder holder) ? holder.CountOf(accepted) : 0;
                string name = accepted != null ? accepted.DisplayName : "item";
                return $"Recycle {n} × {name}  (+${n * pricePerItem})";
            }
        }

        public override bool CanInteract(GameObject player) =>
            accepted != null && player.TryGetComponent(out IWallet _)
            && player.TryGetComponent(out IItemHolder holder) && holder.CountOf(accepted) > 0;

        public override void Interact(GameObject player)
        {
            if (!player.TryGetComponent(out IItemHolder holder) || !player.TryGetComponent(out IWallet wallet)) return;
            int n = holder.RemoveAll(accepted);
            if (n > 0) wallet.Add(n * pricePerItem);
        }
    }
}
