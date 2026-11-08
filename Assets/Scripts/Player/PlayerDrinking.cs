using GoldenMile.Drinks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Drinking a served drink. The player takes a drink with E (a <see cref="DrinkPickup"/>, a can of beer,
    /// through <see cref="PlayerInteractor"/>); the server hands it over here
    /// (<see cref="IDrinker.TryStartDrinking"/>) and remembers it, then tells the owner to drink:
    /// the upper-body Drink layer of the Animator plays the Drink clip (bool Drinking, replicated
    /// by NetworkAnimator; the legs keep walking), with the can in the left hand on every client.
    /// When the clip ends the owner tells the server, which applies the drink it handed over
    /// (<see cref="PlayerVitals.Drink"/>; ADR 0001: vitals are server-authoritative, the client
    /// cannot pick the numbers) and gives the player what is left (the empty can, <see cref="DrinkData.Empty"/>). What being drunk does afterwards is <see cref="PlayerDrunkenness"/>'s job.
    /// A knockdown cancels the drink (the can is lost, nothing is drunk).
    /// </summary>
    public class PlayerDrinking : NetworkBehaviour, IDrinker
    {
        [SerializeField] Animator animator;
        [SerializeField] PlayerKnockdown knockdown;
        [SerializeField] PlayerVitals vitals;
        [Tooltip("Gets what is left of a drink (DrinkData.Empty: the empty can).")]
        [SerializeField] PlayerInventory inventory;
        [Tooltip("The can in the left hand, shown while the Drink layer plays (on every client).")]
        [SerializeField] GameObject heldMug;

        [Tooltip("Length of the Drink clip (s); PlayerPrefabBuilder sets it from the clip.")]
        [SerializeField] float drinkDuration = 4.8f;
        [Tooltip("The Drinking bool is cleared this long before the clip ends, so the layer blends out as the arm comes down.")]
        [SerializeField] float blendOut = 0.3f;

        [Tooltip("What the T cheat drinks (editor and development builds).")]
        [SerializeField] DrinkData cheatDrink;

        static readonly int DrinkingId = Animator.StringToHash("Drinking");
        static readonly int EmptyStateId = Animator.StringToHash("Empty");
        const string DrinkLayer = "Drink";

        // True from the moment the server hands a drink over until it is drunk or lost.
        readonly NetworkVariable<bool> holding = new();
        DrinkData handedOver; // server
        float drinkTimer;     // > 0 while drinking (owner)
        int drinkLayer = -1;

        public bool IsDrinking => holding.Value || drinkTimer > 0f;

        public bool CanDrink => IsSpawned && !IsDrinking && (knockdown == null || !knockdown.IsKnockedDown);

        void Awake()
        {
            drinkLayer = animator.GetLayerIndex(DrinkLayer);
            if (heldMug != null) heldMug.SetActive(false);
        }

        public bool TryStartDrinking(DrinkData drink)
        {
            if (!IsServer || drink == null || !CanDrink) return false;
            handedOver = drink;
            holding.Value = true;
            StartDrinkingRpc();
            return true;
        }

        [Rpc(SendTo.Owner)]
        void StartDrinkingRpc()
        {
            if (knockdown != null && knockdown.IsKnockedDown) { DroppedRpc(); return; }
            drinkTimer = drinkDuration;
            animator.SetBool(DrinkingId, true);
        }

        void Update()
        {
            if (!IsSpawned) return;
            if (IsOwner) UpdateOwner();
        }

        void LateUpdate()
        {
            // Everyone: the mug is in the hand while the Drink layer is not at rest.
            if (heldMug == null || drinkLayer < 0) return;
            bool show = animator.GetCurrentAnimatorStateInfo(drinkLayer).shortNameHash != EmptyStateId
                        || (animator.IsInTransition(drinkLayer) && animator.GetNextAnimatorStateInfo(drinkLayer).shortNameHash != EmptyStateId);
            if (heldMug.activeSelf != show) heldMug.SetActive(show);
        }

        void UpdateOwner()
        {
            if (drinkTimer <= 0f) return;

            if (knockdown != null && knockdown.IsKnockedDown)
            {
                Cancel();
                DroppedRpc();
                return;
            }

            drinkTimer -= Time.deltaTime;
            if (drinkTimer <= blendOut) animator.SetBool(DrinkingId, false);
            if (drinkTimer <= 0f)
            {
                drinkTimer = 0f;
                FinishedRpc();
            }
        }

        void Cancel()
        {
            drinkTimer = 0f;
            animator.SetBool(DrinkingId, false);
            if (drinkLayer >= 0) animator.Play(EmptyStateId, drinkLayer, 0f);
        }

        /// <summary>The owner drank it to the end: apply the drink the server handed over.</summary>
        [Rpc(SendTo.Server)]
        void FinishedRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId || handedOver == null) return;
            vitals.Drink(handedOver.Alcohol, handedOver.Volume);
            if (handedOver.Empty != null && inventory != null) inventory.ServerGive(handedOver.Empty);
            handedOver = null;
            holding.Value = false;
        }

        /// <summary>The owner was knocked down while drinking: the drink is lost.</summary>
        [Rpc(SendTo.Server)]
        void DroppedRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            handedOver = null;
            holding.Value = false;
        }

        public override void OnNetworkSpawn()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!IsOwner) return;
            cheatAction = InputSystem.actions?.FindAction("Cheats/InstantDrink");
            if (cheatAction == null) return;
            cheatAction.performed += OnCheatDrink;
            cheatAction.Enable();
#endif
        }

        public override void OnNetworkDespawn()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (cheatAction != null) cheatAction.performed -= OnCheatDrink;
            cheatAction = null;
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        InputAction cheatAction;   // Cheats/InstantDrink (T) of the project-wide actions, owner only

        void OnCheatDrink(InputAction.CallbackContext _) => CheatDrinkRpc();

        /// <summary>Cheat (T): applies <see cref="cheatDrink"/> at once, with no animation and no rate limit.
        /// It loops: pressed at full intoxication it sobers up to 0 instead.</summary>
        [Rpc(SendTo.Server)]
        void CheatDrinkRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (vitals.Intoxication >= 1f) { vitals.SoberUp(); return; }
            if (cheatDrink == null) { Debug.LogWarning("[PlayerDrinking] No cheat drink set.", this); return; }
            vitals.Drink(cheatDrink.Alcohol, cheatDrink.Volume);
        }
#endif
    }
}
