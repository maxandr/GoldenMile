using System;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// The player's vitals, each 0..1: health, intoxication and how full the bladder is.
    /// Server-authoritative (ADR 0001: anything that is not movement goes through the server):
    /// the server changes them and replicates them in NetworkVariables, which every client
    /// reads (the HUD for its own player; later, effects on other players, e.g. a drunk sway).
    /// Over time the bladder fills and intoxication wears off; health regenerates slowly.
    /// Game code changes the values on the server through <see cref="Damage"/>,
    /// <see cref="Drink"/> and <see cref="Relieve"/>; the owner reports car hits with
    /// <see cref="ReportHit"/>.
    /// </summary>
    public class PlayerVitals : NetworkBehaviour, GoldenMile.Gameplay.IIntoxicated
    {
        [Header("Over time (per minute, fraction of the bar)")]
        [Tooltip("Bladder filling per minute even without drinking.")]
        [SerializeField] float bladderFillPerMinute = 0.05f;
        [Tooltip("Intoxication wearing off per minute.")]
        [SerializeField] float soberUpPerMinute = 0.1f;
        [Tooltip("Health regeneration per minute.")]
        [SerializeField] float healthRegenPerMinute = 0.05f;

        [Header("Car hits")]
        [Tooltip("Damage of a hit = car speed (m/s) * this.")]
        [SerializeField] float hitDamagePerSpeed = 0.03f;
        [SerializeField] float maxHitDamage = 0.6f;

        [Tooltip("The server sends a value only after it changed by at least this much (saves traffic; the bars cannot show less).")]
        [SerializeField] float sendStep = 0.002f;

        readonly NetworkVariable<float> health = new(1f);
        readonly NetworkVariable<float> intoxication = new(0f);
        readonly NetworkVariable<float> bladder = new(0f);

        // Server only: the exact values; the NetworkVariables follow them in sendStep steps.
        float serverHealth = 1f, serverIntoxication, serverBladder;

        public float Health => health.Value;
        public float Intoxication => intoxication.Value;
        public float Bladder => bladder.Value;

        /// <summary>Raised on every instance when a replicated value changes.</summary>
        public event Action Changed;

        // IIntoxicated: what NPCs (the anti-alcohol patrol) see of the player.
        PlayerKnockdown knockdown;
        public bool IsDown => knockdown != null && knockdown.IsKnockedDown;
        public ulong ClientId => TryGetComponent(out PlayerNetwork net) ? net.PlayerId : OwnerClientId;

        public override void OnNetworkSpawn()
        {
            knockdown = GetComponent<PlayerKnockdown>();
            GoldenMile.Gameplay.Intoxicated.All.Add(this);
            health.OnValueChanged += OnValueChanged;
            intoxication.OnValueChanged += OnValueChanged;
            bladder.OnValueChanged += OnValueChanged;
            if (IsServer)
            {
                serverHealth = health.Value;
                serverIntoxication = intoxication.Value;
                serverBladder = bladder.Value;
            }
        }

        public override void OnNetworkDespawn()
        {
            GoldenMile.Gameplay.Intoxicated.All.Remove(this);
            health.OnValueChanged -= OnValueChanged;
            intoxication.OnValueChanged -= OnValueChanged;
            bladder.OnValueChanged -= OnValueChanged;
        }

        void OnValueChanged(float previous, float current) => Changed?.Invoke();

        void Update()
        {
            if (!IsSpawned || !IsServer) return;
            float minutes = Time.deltaTime / 60f;
            serverBladder = Clamp(serverBladder + bladderFillPerMinute * minutes);
            serverIntoxication = Clamp(serverIntoxication - soberUpPerMinute * minutes);
            serverHealth = Clamp(serverHealth + healthRegenPerMinute * minutes);
            Push();
        }

        // ---------------------------------------------------------------- server API

        /// <summary>Server: takes away this fraction of the health bar.</summary>
        public void Damage(float amount)
        {
            if (!IsServer) throw new InvalidOperationException("PlayerVitals.Damage runs on the server.");
            serverHealth = Clamp(serverHealth - amount);
            Push();
        }

        /// <summary>Server: a drink raises intoxication by <paramref name="alcohol"/> and fills the
        /// bladder by <paramref name="volume"/> (both fractions of the bar).</summary>
        public void Drink(float alcohol, float volume)
        {
            if (!IsServer) throw new InvalidOperationException("PlayerVitals.Drink runs on the server.");
            serverIntoxication = Clamp(serverIntoxication + alcohol);
            serverBladder = Clamp(serverBladder + volume);
            Push();
        }

        /// <summary>Server: sobers up completely (intoxication back to 0).</summary>
        public void SoberUp()
        {
            if (!IsServer) throw new InvalidOperationException("PlayerVitals.SoberUp runs on the server.");
            serverIntoxication = 0f;
            Push();
        }

        /// <summary>Server: empties the bladder by this fraction of the bar (all of it by default);
        /// <see cref="PlayerPee"/> drains it a little each frame.</summary>
        public void Relieve(float amount = 1f)
        {
            if (!IsServer) throw new InvalidOperationException("PlayerVitals.Relieve runs on the server.");
            serverBladder = Clamp(serverBladder - amount);
            Push();
        }

        /// <summary>Server: the exact values, for keeping while the player is away.</summary>
        public float ServerHealth => serverHealth;
        public float ServerIntoxication => serverIntoxication;
        public float ServerBladder => serverBladder;

        /// <summary>Server: the values a returning player left with.</summary>
        public void ServerRestore(float newHealth, float newIntoxication, float newBladder)
        {
            if (!IsServer) throw new InvalidOperationException("PlayerVitals.ServerRestore runs on the server.");
            serverHealth = health.Value = Clamp(newHealth);
            serverIntoxication = intoxication.Value = Clamp(newIntoxication);
            serverBladder = bladder.Value = Clamp(newBladder);
        }

        // ---------------------------------------------------------------- owner

        /// <summary>Owner: a car hit us at this speed (m/s). The owner detects knockdowns
        /// (PlayerKnockdown), the server applies the damage.</summary>
        public void ReportHit(float carSpeed) => ReportHitRpc(carSpeed);

        [Rpc(SendTo.Server)]
        void ReportHitRpc(float carSpeed, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            Damage(Mathf.Min(Mathf.Max(0f, carSpeed) * hitDamagePerSpeed, maxHitDamage));
        }

        // ---------------------------------------------------------------- helpers

        void Push()
        {
            Send(health, serverHealth);
            Send(intoxication, serverIntoxication);
            Send(bladder, serverBladder);
        }

        void Send(NetworkVariable<float> variable, float value)
        {
            // Always send the ends exactly, so a full / empty bar reads as full / empty.
            bool atEnd = value <= 0f || value >= 1f;
            if (Mathf.Abs(variable.Value - value) >= sendStep || (atEnd && variable.Value != value))
                variable.Value = value;
        }

        static float Clamp(float v) => Mathf.Clamp01(v);
    }
}
