using GoldenMile.Gameplay;
using UnityEngine;

namespace GoldenMile.Drinks
{
    /// <summary>
    /// A served drink standing somewhere (a mug of beer on the bar counter). Networked,
    /// spawned by the server (<see cref="Bartender"/>). E drinks it: the server hands its
    /// <see cref="DrinkData"/> to the player's <see cref="IDrinker"/> and despawns the mug.
    /// Prefab: Assets/Prefabs/Drinks/BeerMug.prefab (DrinkPrefabBuilder).
    /// </summary>
    public class DrinkPickup : Interactable
    {
        [SerializeField] DrinkData drink;

        public DrinkData Drink => drink;

        public override Vector3 InteractPoint => transform.position + Vector3.up * 0.09f;

        public override string Prompt => "Drink " + (drink != null ? drink.DisplayName : "");

        public override bool CanInteract(GameObject player) =>
            drink != null && player.TryGetComponent(out IDrinker drinker) && drinker.CanDrink;

        public override void Interact(GameObject player)
        {
            if (!IsSpawned) return;
            if (!player.TryGetComponent(out IDrinker drinker) || !drinker.TryStartDrinking(drink)) return;
            NetworkObject.Despawn();
        }
    }
}
