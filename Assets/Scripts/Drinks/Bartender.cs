using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Drinks
{
    /// <summary>
    /// The bartender behind the counter. E orders a drink: the server spawns
    /// <see cref="drinkPrefab"/> (a mug of beer) at <see cref="serveSpot"/> on the counter, and
    /// anyone can then drink it (<see cref="DrinkPickup"/>). One drink on the counter at a time:
    /// he serves the next one once it has been drunk.
    /// An in-scene placed NetworkObject (TownSceneBuilder puts it on the scene's Bartender), so the
    /// players' requests can name it; it never moves, so it has no NetworkTransform.
    /// </summary>
    public class Bartender : Interactable
    {
        [SerializeField] DrinkPickup drinkPrefab;
        [Tooltip("Where the drink is put down, on the counter in front of him.")]
        [SerializeField] Transform serveSpot;

        readonly NetworkVariable<bool> serving = new();
        DrinkPickup served; // server

        public override Vector3 InteractPoint => transform.position + Vector3.up * 1.3f;

        public override string Prompt => "Order " + (drinkPrefab != null && drinkPrefab.Drink != null ? drinkPrefab.Drink.DisplayName : "a drink");

        public override bool CanInteract(GameObject player) => drinkPrefab != null && !serving.Value;

        public override void Interact(GameObject player)
        {
            if (served != null && served.IsSpawned) return;
            Transform at = serveSpot != null ? serveSpot : transform;
            served = Instantiate(drinkPrefab, at.position, at.rotation);
            served.NetworkObject.Spawn(destroyWithScene: true);
            serving.Value = true;
        }

        void Update()
        {
            // The drink was drunk (despawned): ready for the next order.
            if (IsServer && serving.Value && (served == null || !served.IsSpawned))
            {
                served = null;
                serving.Value = false;
            }
        }
    }
}
