using System;
using GoldenMile.Gameplay;
using GoldenMile.Networking;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// The player as someone the police can catch (<see cref="ILawbreaker"/>; registered in
    /// <see cref="Lawbreakers.All"/> on every peer). The server runs the arrest, the owner moves the body
    /// (ADR 0001: movement is owner-authoritative, so the owner teleports itself).
    ///
    /// One transition (arrest, sentence served, bail) goes: the server says Vanish to everyone
    /// (<see cref="CrtEffect"/>; the owner locks its movement and raises <see cref="LocalScreenTransition"/>) ->
    /// after the effect the owner is told the destination and teleports itself -> it confirms (a knocked-down
    /// owner waits for the get-up first, so a hit during the arrest only delays it) -> a moment later the server
    /// says Appear to everyone and sets the jailed state -> after the effect the movement is free again.
    /// A transition asked for during another one is queued (a bail-out) or ignored (a second arrest).
    /// Replicated: the jailed flag, the server time the sentence ends, the arresting flag.
    /// </summary>
    public class PlayerLaw : NetworkBehaviour, ILawbreaker
    {
        [SerializeField] CharacterController controller;
        [SerializeField] NetworkTransform networkTransform;
        [SerializeField] ThirdPersonPlayer movement;
        [SerializeField] PlayerKnockdown knockdown;
        [SerializeField] PlayerAbduction abduction;
        [SerializeField] PlayerPee pee;
        [SerializeField] PlayerWallet wallet;

        /// <summary>Seconds between the vanish ending and the teleport order (a margin over the effect).</summary>
        const float VanishMargin = 0.1f;
        /// <summary>Seconds after the owner has arrived before the others see it appear (the position must have synced).</summary>
        const float SyncMargin = 0.25f;
        /// <summary>The server does not wait longer than this for the owner's confirmation.</summary>
        const float TeleportTimeout = 6f;

        /// <summary>
        /// Raised on the OWNER when its own picture starts to switch off (false) or on (true), with the length in
        /// seconds: the HUD draws the full-screen CRT overlay from it.
        /// </summary>
        public static event Action<bool, float> LocalScreenTransition;

        readonly NetworkVariable<bool> jailed = new();
        readonly NetworkVariable<bool> arresting = new();
        readonly NetworkVariable<double> sentenceEnd = new();

        // Server: the transition in progress.
        enum Stage { None, Vanishing, AwaitTeleport, Appearing, Settling }
        Stage stage;
        float stageEnd;
        Vector3 destination;
        float destinationYaw;
        bool destinationJail;
        float destinationSentence;
        string destinationMessage;
        bool queuedRelease;
        Vector3 queuedPosition;
        float queuedYaw;
        // Server: where they walk out.
        Vector3 releasePosition;
        float releaseYaw;

        // Owner.
        bool hasPendingTeleport;
        Vector3 pendingPosition;
        float pendingYaw;
        float movementLockedUntil;
        bool lockedMovement;

        // Every peer.
        bool vanished;

        // ---------------------------------------------------------------- ILawbreaker

        public ulong ClientId => TryGetComponent(out PlayerNetwork net) ? net.PlayerId : OwnerClientId;
        public bool IsPeeing => pee != null && pee.IsPeeing;
        public bool IsJailed => jailed.Value;
        public bool IsArresting => arresting.Value;
        public float ServerFreedAt { get; private set; } = float.NegativeInfinity;
        public IWallet Wallet => wallet;

        public bool CanBeArrested =>
            IsSpawned && !jailed.Value && !arresting.Value
            && (knockdown == null || !knockdown.IsKnockedDown)
            && (abduction == null || abduction.Phase == Abduction.Phase.None);

        public float JailSecondsLeft
        {
            get
            {
                if (!IsSpawned || !jailed.Value || NetworkManager == null) return 0f;
                return Mathf.Max(0f, (float)(sentenceEnd.Value - NetworkManager.ServerTime.Time));
            }
        }

        public void ServerTell(string text)
        {
            if (!IsServer || !IsSpawned || string.IsNullOrEmpty(text)) return;
            TellRpc(text);
        }

        public void ServerArrest(Vector3 cell, float cellYaw, Vector3 release, float releaseYaw, float sentenceSeconds)
        {
            if (!IsServer || !IsSpawned || stage != Stage.None || !CanBeArrested) return;
            if (pee != null) pee.ServerStop();
            releasePosition = release;
            this.releaseYaw = releaseYaw;
            Begin(cell, cellYaw, true, Mathf.Max(1f, sentenceSeconds), null);
        }

        public bool ServerRelease(Vector3 at, float yaw)
        {
            if (!IsServer || !IsSpawned) return false;
            if (stage != Stage.None)
            {
                // Only a bail asked for while an arrest settles waits its turn; any other running transition
                // (the sentence served, a release already on its way) makes this one pointless.
                if (stage != Stage.Settling || !destinationJail || queuedRelease) return false;
                queuedRelease = true;
                queuedPosition = at;
                queuedYaw = yaw;
                return true;
            }
            if (!jailed.Value) return false;
            Begin(at, yaw, false, 0f, null);
            return true;
        }

        // ---------------------------------------------------------------- persistence (server)

        /// <summary>Server: a returning player who was in prison picks the sentence up where it stood.</summary>
        public void ServerRestoreSentence(float secondsLeft, Vector3 release, float releaseYaw)
        {
            if (!IsServer || !IsSpawned || secondsLeft <= 0f) return;
            releasePosition = release;
            this.releaseYaw = releaseYaw;
            jailed.Value = true;
            sentenceEnd.Value = NetworkManager.ServerTime.Time + secondsLeft;
        }

        /// <summary>Server: what to keep when the player leaves; an arrest on its way counts as done.</summary>
        public void ServerFillReturnData(PlayerReturnData data)
        {
            if (stage != Stage.None)
            {
                data.position = destination;
                data.rotation = Quaternion.Euler(0f, destinationYaw, 0f);
                if (destinationJail)
                {
                    data.jailSecondsLeft = destinationSentence;
                    data.releasePosition = releasePosition;
                    data.releaseYaw = releaseYaw;
                }
            }
            else if (jailed.Value)
            {
                data.jailSecondsLeft = Mathf.Max(1f, JailSecondsLeft);
                data.releasePosition = releasePosition;
                data.releaseYaw = releaseYaw;
            }
        }

        // ---------------------------------------------------------------- lifecycle

        public override void OnNetworkSpawn()
        {
            if (!Lawbreakers.All.Contains(this)) Lawbreakers.All.Add(this);
        }

        public override void OnNetworkDespawn()
        {
            Lawbreakers.All.Remove(this);
            stage = Stage.None;
            hasPendingTeleport = false;
            if (vanished)
            {
                vanished = false;
                CrtEffect.Appear(transform, 0f, silent: true); // snaps the body back
                if (this.IsLocalHuman()) LocalScreenTransition?.Invoke(true, 0f);
            }
            movementLockedUntil = 0f;
            Unlock();
        }

        public override void OnDestroy()
        {
            Lawbreakers.All.Remove(this);
            base.OnDestroy();
        }

        // ---------------------------------------------------------------- server: the transition

        void Begin(Vector3 position, float yaw, bool jail, float sentence, string message)
        {
            destination = position;
            destinationYaw = yaw;
            destinationJail = jail;
            destinationSentence = sentence;
            destinationMessage = message;
            arresting.Value = true;
            stage = Stage.Vanishing;
            stageEnd = Time.time + CrtEffect.Duration + VanishMargin;
            VanishRpc();
        }

        void Update()
        {
            if (!IsSpawned) return;
            if (IsServer) ServerUpdate();
            if (IsOwner) OwnerUpdate();
        }

        void ServerUpdate()
        {
            switch (stage)
            {
                case Stage.None:
                    if (jailed.Value && NetworkManager.ServerTime.Time >= sentenceEnd.Value)
                    {
                        Begin(releasePosition, releaseYaw, false, 0f, "Sentence served. You're free.");
                    }
                    break;

                case Stage.Vanishing:
                    if (Time.time < stageEnd) break;
                    stage = Stage.AwaitTeleport;
                    stageEnd = Time.time + TeleportTimeout;
                    TeleportRpc(destination, destinationYaw);
                    break;

                case Stage.AwaitTeleport:
                    if (Time.time >= stageEnd) ArrivedOnServer();
                    break;

                case Stage.Appearing:
                    if (Time.time < stageEnd) break;
                    jailed.Value = destinationJail;
                    if (!destinationJail) ServerFreedAt = Time.time;
                    if (destinationJail) sentenceEnd.Value = NetworkManager.ServerTime.Time + destinationSentence;
                    AppearRpc();
                    if (!string.IsNullOrEmpty(destinationMessage)) TellRpc(destinationMessage);
                    stage = Stage.Settling;
                    stageEnd = Time.time + CrtEffect.Duration;
                    break;

                case Stage.Settling:
                    if (Time.time < stageEnd) break;
                    arresting.Value = false;
                    stage = Stage.None;
                    if (queuedRelease)
                    {
                        queuedRelease = false;
                        Begin(queuedPosition, queuedYaw, false, 0f, null);
                    }
                    break;
            }
        }

        void ArrivedOnServer()
        {
            if (stage != Stage.AwaitTeleport) return;
            stage = Stage.Appearing;
            stageEnd = Time.time + SyncMargin;
        }

        // ---------------------------------------------------------------- RPCs

        [Rpc(SendTo.Owner)]
        void TellRpc(string text) { if (this.IsLocalHuman()) GameMessages.Post(text); }

        [Rpc(SendTo.Everyone)]
        void VanishRpc()
        {
            vanished = true;
            CrtEffect.Vanish(transform);
            if (IsOwner)
            {
                movementLockedUntil = float.MaxValue;
                if (this.IsLocalHuman()) LocalScreenTransition?.Invoke(false, CrtEffect.Duration);
            }
        }

        [Rpc(SendTo.Owner)]
        void TeleportRpc(Vector3 position, float yaw)
        {
            pendingPosition = position;
            pendingYaw = yaw;
            hasPendingTeleport = true;
        }

        [Rpc(SendTo.Server)]
        void TeleportedRpc(RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            ArrivedOnServer();
        }

        [Rpc(SendTo.Everyone)]
        void AppearRpc()
        {
            vanished = false;
            CrtEffect.Appear(transform);
            if (IsOwner)
            {
                movementLockedUntil = Time.time + CrtEffect.Duration;
                if (this.IsLocalHuman()) LocalScreenTransition?.Invoke(true, CrtEffect.Duration);
            }
        }

        // ---------------------------------------------------------------- owner

        void OwnerUpdate()
        {
            if (hasPendingTeleport && (knockdown == null || !knockdown.IsKnockedDown))
            {
                hasPendingTeleport = false;
                Teleport(pendingPosition, pendingYaw);
                TeleportedRpc();
            }

            // Hold the walking off from the vanish until the picture is back (PlayerPee may unlock it in between).
            if (Time.time < movementLockedUntil) Lock(); else Unlock();
        }

        void Teleport(Vector3 position, float yaw)
        {
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            bool cc = controller != null && controller.enabled;
            if (controller != null) controller.enabled = false;
            if (networkTransform != null) networkTransform.Teleport(position, rotation, transform.localScale);
            transform.SetPositionAndRotation(position, rotation);
            if (controller != null) controller.enabled = cc;
            if (movement != null) movement.ResetVelocity();
        }

        void Lock()
        {
            // Claim the lock only when nobody holds it (darts, peeing): release then frees only what we took.
            if (movement == null || movement.MovementLocked) return;
            movement.MovementLocked = true;
            lockedMovement = true;
        }

        void Unlock()
        {
            if (!lockedMovement) return;
            if (movement != null) movement.MovementLocked = false;
            lockedMovement = false;
        }
    }
}
