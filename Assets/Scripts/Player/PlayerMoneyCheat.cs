using Unity.Netcode;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

namespace GoldenMile.Player
{
    /// <summary>
    /// Cheat (editor and development builds only), owner-only: Cheats/MoneyUp (+ or =) adds $10 to the wallet,
    /// Cheats/MoneyDown (- ) takes $10 (never below zero). The owner asks, the server changes the money
    /// (wallets are server-authoritative, ADR 0001).
    /// </summary>
    public class PlayerMoneyCheat : NetworkBehaviour
    {
        [SerializeField] PlayerWallet wallet;

        const int Step = 10;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        InputAction up, down;

        public override void OnNetworkSpawn()
        {
            if (!this.IsLocalHuman()) return;
            up = InputSystem.actions?.FindAction("Cheats/MoneyUp");
            down = InputSystem.actions?.FindAction("Cheats/MoneyDown");
            if (up == null || down == null)
            {
                Debug.LogWarning("PlayerMoneyCheat: actions Cheats/MoneyUp and Cheats/MoneyDown are missing.");
                up = down = null;
                return;
            }
            up.performed += OnUp;
            down.performed += OnDown;
            up.Enable();
            down.Enable();
        }

        public override void OnNetworkDespawn()
        {
            if (up != null) up.performed -= OnUp;
            if (down != null) down.performed -= OnDown;
            up = down = null;
        }

        void OnUp(InputAction.CallbackContext _) => ChangeRpc(Step);
        void OnDown(InputAction.CallbackContext _) => ChangeRpc(-Step);
#endif

        [Rpc(SendTo.Server)]
        void ChangeRpc(int amount, RpcParams rpcParams = default)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (rpcParams.Receive.SenderClientId != OwnerClientId || wallet == null) return;
            wallet.Add(amount); // PlayerWallet.Add keeps the money at 0 or more
#endif
        }
    }
}
