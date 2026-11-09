using System;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// The player's money in whole dollars. Server-authoritative (ADR 0001): only the server
    /// changes it (<see cref="Add"/>, e.g. the can recycler pays for cans); every client reads the
    /// replicated value (the HUD shows the local player's in the top-right corner).
    /// </summary>
    public class PlayerWallet : NetworkBehaviour, IWallet
    {
        [Tooltip("Dollars a player starts the game with.")]
        [SerializeField] int startMoney = 100;

        readonly NetworkVariable<int> money = new();

        public int Money => money.Value;

        /// <summary>Raised on every instance when the money changes: (old, new).</summary>
        public event Action<int, int> Changed;

        public override void OnNetworkSpawn()
        {
            money.OnValueChanged += OnMoneyChanged;
            if (IsServer) money.Value = startMoney;
        }

        public override void OnNetworkDespawn() => money.OnValueChanged -= OnMoneyChanged;

        void OnMoneyChanged(int previous, int current) => Changed?.Invoke(previous, current);

        /// <summary>Server: the money a returning player left with.</summary>
        public void ServerSet(int amount)
        {
            if (!IsServer) { Debug.LogWarning("[PlayerWallet] ServerSet is server-only.", this); return; }
            money.Value = Mathf.Max(0, amount);
        }

        public void Add(int amount)
        {
            if (!IsServer) { Debug.LogWarning("[PlayerWallet] Add is server-only.", this); return; }
            money.Value = Mathf.Max(0, money.Value + amount);
        }
    }
}
