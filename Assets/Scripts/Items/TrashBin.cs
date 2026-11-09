using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Items
{
    /// <summary>
    /// A street trash bin. E ("Search the bin") finds <see cref="minFound"/>..<see cref="maxFound"/>
    /// of <see cref="loot"/> (empty cans) and puts them into the player's <see cref="IItemHolder"/>;
    /// what does not fit falls out on top of the bin. Then the bin is empty for
    /// <see cref="refillSeconds"/> (replicated as a server time, so every client shows it). The server
    /// rolls the dice and tells the searcher what was found (<see cref="GameMessages"/>).
    /// An in-scene placed NetworkObject (TrashBinBuilder, called by TownSceneBuilder).
    /// </summary>
    public class TrashBin : Interactable
    {
        [SerializeField] ItemData loot;
        [SerializeField] int minFound = 0;
        [SerializeField] int maxFound = 3;
        [Tooltip("After a search the bin has nothing for this long (s).")]
        [SerializeField] float refillSeconds = 90f;
        [Tooltip("Where the player looks and walks up to: the mouth, relative to the bin.")]
        [SerializeField] Vector3 mouth = new(0f, 0.85f, 0.25f);

        readonly NetworkVariable<double> searchableAt = new();

        void Awake() => NavBlocker.Block(gameObject);

        public override Vector3 InteractPoint => transform.TransformPoint(mouth);

        bool Searchable => NetworkManager == null || NetworkManager.ServerTime.Time >= searchableAt.Value;

        public override string Prompt => Searchable ? "Search the bin" : "The bin is empty";

        // Shown even when empty (the prompt says so); the server ignores a search of an empty bin.
        public override bool CanInteract(GameObject player) => loot != null && player.TryGetComponent(out IItemHolder _);

        public override void Interact(GameObject player)
        {
            if (!Searchable || !player.TryGetComponent(out IItemHolder holder)) return;
            searchableAt.Value = NetworkManager.ServerTime.Time + refillSeconds;

            int found = Random.Range(minFound, maxFound + 1);
            for (int i = 0; i < found; i++)
            {
                if (holder.TryAdd(loot) || loot.WorldPrefab == null) continue;
                var pickup = Instantiate(loot.WorldPrefab, transform.TransformPoint(mouth) + Vector3.up * (0.2f + 0.1f * i), Random.rotation);
                pickup.NetworkObject.Spawn(true);
                pickup.ServerLaunch(Vector3.up * 1.5f + Random.insideUnitSphere * 0.5f, transform, NetworkManager.ServerClientId);
            }

            ulong client = player.TryGetComponent(out NetworkObject no) ? no.OwnerClientId : NetworkManager.ServerClientId;
            FoundRpc(found, RpcTarget.Single(client, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void FoundRpc(int found, RpcParams rpcParams)
        {
            string name = loot != null ? loot.DisplayName.ToLowerInvariant() : "item";
            GameMessages.Post(found == 0 ? "Nothing but rubbish" : $"Found {found} {name}{(found > 1 ? "s" : "")}");
        }
    }
}
