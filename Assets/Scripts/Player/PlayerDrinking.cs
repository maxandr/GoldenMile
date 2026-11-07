using GoldenMile.Drinks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Drinking. The owner presses Interact (E) to drink: the upper-body Drink
    /// layer of the Animator plays the Drink clip (bool Drinking, replicated by NetworkAnimator;
    /// the legs keep walking), and when the clip ends the server is asked to apply the drink
    /// (<see cref="PlayerVitals.Drink"/> with the <see cref="DrinkData"/> in the drink field;
    /// ADR 0001: vitals are server-authoritative).
    /// What being drunk does afterwards is <see cref="PlayerDrunkenness"/>'s job.
    /// A knockdown cancels the drink (nothing is drunk).
    /// </summary>
    public class PlayerDrinking : NetworkBehaviour
    {
        [SerializeField] InputActionAsset actions;
        [SerializeField] Animator animator;
        [SerializeField] PlayerKnockdown knockdown;
        [SerializeField] PlayerVitals vitals;

        [Tooltip("Length of the Drink clip (s); PlayerPrefabBuilder sets it from the clip.")]
        [SerializeField] float drinkDuration = 4.8f;
        [Tooltip("The Drinking bool is cleared this long before the clip ends, so the layer blends out as the arm comes down.")]
        [SerializeField] float blendOut = 0.3f;

        [Tooltip("What Interact (E) drinks. The server applies its own copy of this field, so the client cannot pick the numbers.")]
        [SerializeField] DrinkData drink;

        static readonly int DrinkingId = Animator.StringToHash("Drinking");
        static readonly int EmptyStateId = Animator.StringToHash("Empty");
        const string DrinkLayer = "Drink";

        InputAction interact;
        float drinkTimer; // > 0 while drinking (owner)
        double lastServerDrink = double.NegativeInfinity;

        public bool IsDrinking => drinkTimer > 0f;

        void Awake()
        {
            interact = actions.FindActionMap("Player", true).FindAction("Interact", true);
        }

        void Update()
        {
            if (!IsSpawned || !IsOwner) return;

            if (knockdown != null && knockdown.IsKnockedDown)
            {
                if (IsDrinking) Cancel();
                return;
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Cheat: T drinks instantly, without the animation (editor and development builds only).
            var kb = Keyboard.current;
            if (kb != null && kb.tKey.wasPressedThisFrame) CheatDrinkRpc();
#endif

            if (!IsDrinking)
            {
                // WasPressedThisFrame ignores the Hold interaction on Interact: a tap is enough.
                if (interact.WasPressedThisFrame())
                {
                    drinkTimer = drinkDuration;
                    animator.SetBool(DrinkingId, true);
                }
                return;
            }

            drinkTimer -= Time.deltaTime;
            if (drinkTimer <= blendOut) animator.SetBool(DrinkingId, false);
            if (drinkTimer <= 0f)
            {
                drinkTimer = 0f;
                DrinkRpc();
            }
        }

        void Cancel()
        {
            drinkTimer = 0f;
            animator.SetBool(DrinkingId, false);
            int layer = animator.GetLayerIndex(DrinkLayer);
            if (layer >= 0) animator.Play(EmptyStateId, layer, 0f);
        }

        [Rpc(SendTo.Server)]
        void DrinkRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            // A client cannot drink faster than the animation allows.
            double now = NetworkManager.ServerTime.Time;
            if (now - lastServerDrink < drinkDuration * 0.8f) return;
            lastServerDrink = now;
            if (drink == null) { Debug.LogWarning("[PlayerDrinking] No DrinkData set; nothing to drink.", this); return; }
            vitals.Drink(drink.Alcohol, drink.Volume);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>Cheat (T): applies the drink at once, with no animation and no rate limit.</summary>
        [Rpc(SendTo.Server)]
        void CheatDrinkRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (drink == null) { Debug.LogWarning("[PlayerDrinking] No DrinkData set; nothing to drink.", this); return; }
            vitals.Drink(drink.Alcohol, drink.Volume);
        }
#endif
    }
}
