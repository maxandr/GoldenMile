using System;
using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// Thin network layer of the player prefab. Movement and animation are owner-authoritative
    /// (NetworkTransform and NetworkAnimator in Owner mode), so only the owning client runs the
    /// input-driven components; everyone else just shows the replicated result.
    /// Announces the local player so the camera can follow it.
    ///
    /// A player can also be a bot (an AI player, see <c>GoldenMile.Bots</c>): the same prefab spawned by the
    /// server and owned by it, marked with <see cref="ServerMakeBot"/> before it spawns. On the host a bot is
    /// owned like the host's own player, so input, the camera, the HUD and local messages must check
    /// <see cref="IsLocalHuman"/> rather than IsOwner; the owner-side simulation (movement, knockdown,
    /// drinking, darts) still runs for it. Players are told apart by <see cref="PlayerId"/>.
    /// </summary>
    public class PlayerNetwork : NetworkBehaviour
    {
        [Tooltip("Components that only the owner runs (input, movement). Keep them disabled in the prefab.")]
        [SerializeField] Behaviour[] ownerOnly;

        /// <summary>Raised when this client's own player spawns / despawns.</summary>
        public static event Action<PlayerNetwork> LocalPlayerSpawned;
        public static event Action<PlayerNetwork> LocalPlayerDespawned;

        public static PlayerNetwork Local { get; private set; }

        static readonly List<PlayerNetwork> all = new();
        /// <summary>Every spawned player, humans and bots, on every peer.</summary>
        public static IReadOnlyList<PlayerNetwork> All => all;

        // 0 = a human; 1, 2, ... = bot number. Set by the server before the spawn, so every peer has it in OnNetworkSpawn.
        readonly NetworkVariable<int> botNumber = new();

        public bool IsBot => botNumber.Value > 0;
        public int BotNumber => botNumber.Value;
        /// <summary>This peer's own human player: the one that reads input, owns the camera and gets messages.</summary>
        public bool IsLocalHuman => IsOwner && !IsBot;
        /// <summary>Who this player is (<see cref="PlayerIds"/>): the client id of a human, the bot id of a bot.</summary>
        public ulong PlayerId => IsBot ? PlayerIds.Bot(botNumber.Value) : OwnerClientId;
        /// <summary>A name to show: "Player 1", or the bot's.</summary>
        public string DisplayName => IsBot ? BotNames.Of(botNumber.Value) : $"Player {OwnerClientId + 1}";

        /// <summary>Server, before Spawn: this instance is bot number <paramref name="number"/> (1, 2, ...).</summary>
        public void ServerMakeBot(int number) => botNumber.Value = Mathf.Max(1, number);

        /// <summary>Server: a bot says <paramref name="text"/> to everyone (a HUD message "Name: text").</summary>
        public void ServerSay(string text)
        {
            if (IsServer && IsSpawned && !string.IsNullOrEmpty(text)) SayRpc(text);
        }

        [Rpc(SendTo.Everyone)]
        void SayRpc(string text)
        {
            GameMessages.Post($"{DisplayName}: {text}");
        }

        public override void OnNetworkSpawn()
        {
            if (!all.Contains(this)) all.Add(this);
            name = IsBot ? $"Bot {botNumber.Value} ({DisplayName})" : $"Player {OwnerClientId}" + (IsOwner ? " (local)" : "");
            if (!IsOwner) return;

            // A bot's owner-side simulation runs too, but nothing that reads this peer's input (IHumanOnly).
            foreach (var b in ownerOnly)
                if (b != null && (!IsBot || b is not IHumanOnly)) b.enabled = true;
            if (IsBot) return;
            Local = this;
            LocalPlayerSpawned?.Invoke(this);
        }

        public override void OnNetworkDespawn()
        {
            all.Remove(this);
            if (IsBot && IsOwner)
                foreach (var b in ownerOnly) if (b != null) b.enabled = false;
            if (Local != this) return;

            foreach (var b in ownerOnly) b.enabled = false;
            Local = null;
            LocalPlayerDespawned?.Invoke(this);
        }

        public override void OnDestroy()
        {
            all.Remove(this);
            base.OnDestroy();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => all.Clear();
    }

    /// <summary>
    /// An owner-only component that reads this peer's own input (a cheat key): a bot never enables it.
    /// </summary>
    public interface IHumanOnly { }

    public static class PlayerControl
    {
        /// <summary>
        /// Whether <paramref name="b"/> (a component of a player) belongs to this peer's own human player: owned here
        /// and not a bot. Input, camera, HUD messages and screen effects need this, not IsOwner.
        /// </summary>
        public static bool IsLocalHuman(this NetworkBehaviour b) =>
            b.IsOwner && !(b.TryGetComponent(out PlayerNetwork net) && net.IsBot);

        /// <summary>Whether <paramref name="c"/> is part of a bot.</summary>
        public static bool IsBot(this Component c) => c.TryGetComponent(out PlayerNetwork net) && net.IsBot;
    }

    /// <summary>The names the bots go by.</summary>
    public static class BotNames
    {
        static readonly string[] names = { "Paddy", "Siobhan", "Declan", "Fiona", "Seamus", "Niamh", "Liam", "Aoife" };

        public static string Of(int number) => number <= 0 ? "Player" : names[(number - 1) % names.Length];
    }
}
