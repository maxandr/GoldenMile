using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// The player as something a tractor beam can carry off (<see cref="IAbductable"/>) and as
    /// someone who can pull others out of one (<see cref="IRescuer"/>).
    /// The server decides (the saucer calls <see cref="ServerSeize"/> and so on) and replicates one
    /// <see cref="Abduction"/> value; the owner, who moves the player (ADR 0001), floats the body up
    /// under the carrier from it with the walking switched off and plays the Abducted state.
    /// Aboard the carrier the body is hidden on every machine and the owner keeps it at the carrier,
    /// so the camera rides along. Let go, the owner gets the body back: out of the beam it drops to its
    /// feet, from higher up it falls as a ragdoll (<see cref="PlayerKnockdown"/>).
    /// </summary>
    public class PlayerAbduction : NetworkBehaviour, IAbductable, IRescuer
    {
        [SerializeField] ThirdPersonPlayer movement;
        [SerializeField] CharacterController controller;
        [SerializeField] PlayerKnockdown knockdown;
        [SerializeField] Animator animator;
        [Tooltip("Seconds after being let go during which no beam takes this player again.")]
        [SerializeField] float immunity = 45f;
        [Tooltip("Let go higher than this above the ground (m), the player falls as a ragdoll.")]
        [SerializeField] float ragdollHeight = 1.6f;
        [Tooltip("Fall damage (fraction of the health bar) per metre dropped above ragdollHeight.")]
        [SerializeField] float fallDamagePerMetre = 0.06f;
        [SerializeField] float maxFallDamage = 0.6f;
        [Tooltip("How fast the body turns in the beam (degrees per second).")]
        [SerializeField] float spin = 50f;
        [Tooltip("How long the pull plays after freeing someone (PullFree, CharacterSetup).")]
        [SerializeField] float pullDuration = 1.2f;

        static readonly int AbductedId = Animator.StringToHash("Abducted");
        static readonly int PullingId = Animator.StringToHash("Pulling");

        readonly NetworkVariable<Abduction> state = new();

        bool floating;          // owner: the beam has the body, the walking is off
        float immuneUntil;      // server
        float pullUntil;        // owner
        Renderer[] hidden;
        PlayerLaw law;
        readonly RaycastHit[] groundHits = new RaycastHit[16];

        public Abduction.Phase Phase => state.Value.phase;

        // ---------------------------------------------------------------- IAbductable (server)

        // A jailed or arrested player stays where the law put them (no flying out of the yard).
        public bool CanBeAbducted =>
            IsSpawned && Phase == Abduction.Phase.None && Time.time >= immuneUntil && !knockdown.IsKnockedDown
            && (law == null || !(law.IsJailed || law.IsArresting));

        public void ServerSeize(NetworkObject carrier, in TractorLift lift)
        {
            if (!IsServer || !IsSpawned) return;
            state.Value = Abduction.Seized(carrier, lift, transform.position.y);
        }

        public bool ServerTakeAboard()
        {
            if (!IsServer || !IsSpawned || Phase != Abduction.Phase.Held) return false;
            state.Value = state.Value.Boarded();
            return true;
        }

        public void ServerRelease()
        {
            if (!IsServer || !IsSpawned || Phase == Abduction.Phase.None) return;
            // Let go from up in the air (the saucer drops its passenger from a few metres): the fall hurts.
            float fall = HeightAboveGround() - ragdollHeight;
            if (fall > 0f && TryGetComponent(out PlayerVitals vitals))
                vitals.Damage(Mathf.Min(fall * fallDamagePerMetre, maxFallDamage));
            immuneUntil = Time.time + immunity;
            state.Value = default;
        }

        // ---------------------------------------------------------------- IRescuer

        public void ServerPulledFree() => PulledFreeRpc();

        [Rpc(SendTo.Owner)]
        void PulledFreeRpc()
        {
            pullUntil = Time.time + pullDuration;
            animator.SetBool(PullingId, true);
        }

        // ---------------------------------------------------------------- everyone

        public override void OnNetworkSpawn()
        {
            TryGetComponent(out law);
            if (IsServer) Abductables.All.Add(this);
            state.OnValueChanged += OnStateChanged;
            ShowBody(Phase != Abduction.Phase.Aboard);
        }

        public override void OnNetworkDespawn()
        {
            Abductables.All.Remove(this);
            state.OnValueChanged -= OnStateChanged;
            ShowBody(true);
            floating = false;
        }

        void OnStateChanged(Abduction previous, Abduction current)
        {
            ShowBody(current.phase != Abduction.Phase.Aboard);
            if (!this.IsLocalHuman()) return;
            if (previous.phase == Abduction.Phase.None && current.phase == Abduction.Phase.Held)
                GameMessages.Post("A tractor beam has you! Someone has to pull you free.");
            else if (previous.phase == Abduction.Phase.Aboard && current.phase == Abduction.Phase.None)
                GameMessages.Post("The aliens are done with you.");
            else if (previous.phase == Abduction.Phase.Held && current.phase == Abduction.Phase.None)
                GameMessages.Post("Pulled free!");
        }

        /// <summary>Aboard the carrier nothing of the body shows (held items and the mug included).</summary>
        void ShowBody(bool show)
        {
            if (!show && hidden == null)
            {
                var all = GetComponentsInChildren<Renderer>();
                hidden = System.Array.FindAll(all, r => r.enabled);
                foreach (var r in hidden) r.enabled = false;
            }
            else if (show && hidden != null)
            {
                foreach (var r in hidden)
                    if (r != null) r.enabled = true;
                hidden = null;
            }
        }

        // ---------------------------------------------------------------- owner

        void Update()
        {
            if (!IsSpawned || !IsOwner) return;

            if (pullUntil > 0f && Time.time >= pullUntil)
            {
                pullUntil = 0f;
                animator.SetBool(PullingId, false);
            }

            Abduction a = state.Value;
            if (a.phase == Abduction.Phase.None)
            {
                if (floating) Land();
                return;
            }
            // Seized in the very moment of a knockdown: the ragdoll finishes first.
            if (!floating && knockdown.IsKnockedDown && a.phase == Abduction.Phase.Held) return;
            if (!floating) Float();

            if (!a.TryPosition(NetworkManager, transform.position, Time.deltaTime, out Vector3 position)) return;
            Quaternion rotation = Quaternion.AngleAxis(spin * Time.deltaTime, Vector3.up) * transform.rotation;
            transform.SetPositionAndRotation(position, rotation);
        }

        /// <summary>The beam has the body: no walking, no gravity, no collisions; the owner moves the root itself.</summary>
        void Float()
        {
            floating = true;
            movement.enabled = false;
            controller.enabled = false;
            animator.SetBool(AbductedId, true);
        }

        /// <summary>Let go: the body is the player's again, wherever it now is.</summary>
        void Land()
        {
            floating = false;
            animator.SetBool(AbductedId, false);
            controller.enabled = true;
            movement.enabled = true;
            if (HeightAboveGround() > ragdollHeight)
                knockdown.KnockDown(Vector3.down);
        }

        float HeightAboveGround() => transform.position.y - GroundHeight();

        float GroundHeight()
        {
            Vector3 from = transform.position + Vector3.up * 0.5f;
            int n = Physics.RaycastNonAlloc(from, Vector3.down, groundHits, 100f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
                if (!groundHits[i].collider.transform.IsChildOf(transform) && groundHits[i].point.y > best)
                    best = groundHits[i].point.y;
            return float.IsNegativeInfinity(best) ? transform.position.y : best;
        }
    }
}
