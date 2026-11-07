using GoldenMile.Gameplay;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// A car (any <see cref="IKnockdownSource"/>) that hits the player knocks them down: the
    /// character goes ragdoll, lies until it comes to rest, then gets up with a Mixamo get-up
    /// animation (GetUpBack / GetUpFront, chosen by whether it lies on its back or its belly)
    /// blended from the ragdoll pose.
    ///
    /// Owner-authoritative like the rest of the player (ADR 0001): the owner detects the hit
    /// against the cars as it sees them, simulates the ragdoll and decides when to get up.
    /// Everyone else does not simulate: they get the hit (KnockdownRpc), then the ragdoll pose
    /// ~20 times a second (PoseRpc, unreliable) and finally the get-up (GetUpRpc). During the
    /// ragdoll the owner keeps the root under the hips, so NetworkTransform carries the position
    /// and the camera follows the body; at get-up it teleports the root to where the get-up
    /// animation must start.
    /// </summary>
    public class PlayerKnockdown : NetworkBehaviour
    {
        [SerializeField] Ragdoll ragdoll;
        [SerializeField] Animator animator;
        [SerializeField] ThirdPersonPlayer movement;
        [SerializeField] CharacterController controller;
        [SerializeField] NetworkTransform networkTransform;
        [SerializeField] RootMotionRelay rootMotion;

        [Header("Hit")]
        [Tooltip("A car slower than this (m/s) only bumps into the player.")]
        [SerializeField] float minHitSpeed = 2f;
        [Tooltip("Launch velocity = car velocity * this, plus the extras below.")]
        [SerializeField] float carVelocityTransfer = 1.15f;
        [SerializeField] float sidewaysPush = 0.3f;
        [SerializeField] float upwardBase = 1.5f, upwardPerSpeed = 0.2f;
        [Tooltip("Seconds after getting up during which cars cannot knock the player down again.")]
        [SerializeField] float recoverGrace = 1.5f;

        [Header("Down")]
        [SerializeField] float minDownTime = 0.8f;
        [SerializeField] float maxDownTime = 6f;
        [Tooltip("The ragdoll is at rest when the hips move slower than this (m/s)...")]
        [SerializeField] float restSpeed = 0.6f;
        [Tooltip("...for this long (s).")]
        [SerializeField] float restTime = 0.25f;
        [SerializeField] float poseSendRate = 20f;

        [Header("Get up")]
        [SerializeField] float getUpBlend = 0.5f;

        enum Phase { Standing, Down, GettingUp }

        Phase phase;
        float phaseTime, restTimer, sendTimer, graceUntil;
        Quaternion[] sendBuffer;
        Vector3 remoteHips;
        Quaternion[] remoteRotations;
        bool hasRemotePose;
        Collider[] hitBy; // the car that knocked us down: no collisions with it while down
        readonly Collider[] overlap = new Collider[16];
        readonly RaycastHit[] groundHits = new RaycastHit[16];

        static readonly int GetUpBackId = Animator.StringToHash("GetUpBack");
        static readonly int GetUpFrontId = Animator.StringToHash("GetUpFront");
        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int VerticalSpeedId = Animator.StringToHash("VerticalSpeed");

        /// <summary>True from the hit until the character stands again.</summary>
        public bool IsKnockedDown => phase != Phase.Standing;

        PlayerVitals vitals;

        void Awake()
        {
            vitals = GetComponent<PlayerVitals>();
            sendBuffer = new Quaternion[ragdoll.BodyCount];
        }

        void Update()
        {
            if (!IsSpawned) return;
            phaseTime += Time.deltaTime;
            if (IsOwner) OwnerUpdate();
        }

        void LateUpdate()
        {
            if (!IsSpawned || phase != Phase.Down) return;
            if (IsOwner)
            {
                KeepRootUnderHips();
                sendTimer -= Time.deltaTime;
                if (sendTimer <= 0f)
                {
                    sendTimer = 1f / poseSendRate;
                    ragdoll.ReadPose(sendBuffer);
                    PoseRpc(new RagdollPose { Hips = ragdoll.Hips.position, Rotations = sendBuffer });
                }
            }
            else if (hasRemotePose)
            {
                ragdoll.ApplyPose(remoteHips, remoteRotations, 1f - Mathf.Exp(-25f * Time.deltaTime));
            }
        }

        // ---------------------------------------------------------------- owner

        void OwnerUpdate()
        {
            switch (phase)
            {
                case Phase.Standing:
                    if (Time.time >= graceUntil && controller.enabled && TryGetHit(out Vector3 launch, out var source))
                    {
                        // The car drives on over the body; colliding with it would press the body
                        // into the road. The hit itself is the launch velocity.
                        hitBy = source.transform.GetComponentsInChildren<Collider>();
                        EnterDown(true, launch);
                        ragdoll.IgnoreCollisions(hitBy, true);
                        KnockdownRpc(launch);
                        if (vitals != null) vitals.ReportHit(source.Velocity.magnitude);
                    }
                    break;

                case Phase.Down:
                    restTimer = ragdoll.HipsVelocity.magnitude < restSpeed ? restTimer + Time.deltaTime : 0f;
                    if ((phaseTime > minDownTime && restTimer > restTime) || phaseTime > maxDownTime)
                        OwnerGetUp();
                    break;
            }
        }

        // ---------------------------------------------------------------- get-up states (GetUpState)

        /// <summary>The Animator entered GetUpBack / GetUpFront: the owner lets the clip's root motion move the root.</summary>
        public void OnGetUpStateEnter()
        {
            if (IsOwner) rootMotion.Active = true;
        }

        /// <summary>The Animator has left the get-up state (its transition to Locomotion is done): standing again.</summary>
        public void OnGetUpStateExit()
        {
            if (phase != Phase.GettingUp) return;
            SetPhase(Phase.Standing);
            if (!IsOwner) return;
            rootMotion.Active = false;
            ragdoll.SetCollidersEnabled(false);
            controller.enabled = true;
            movement.enabled = true;
            graceUntil = Time.time + recoverGrace;
        }

        /// <summary>
        /// Owner: knocked down by a blow (a cue swing, <see cref="PlayerHits"/>) at <paramref name="launch"/>.
        /// Ignored while already down, just after getting up, or with movement disabled (e.g. a teleport).
        /// </summary>
        public void KnockDown(Vector3 launch)
        {
            if (!IsOwner || phase != Phase.Standing || !controller.enabled || Time.time < graceUntil) return;
            hitBy = null;
            EnterDown(true, launch);
            KnockdownRpc(launch);
        }

        /// <summary>Is a knockdown source (a car) moving towards the player fast enough overlapping them?</summary>
        bool TryGetHit(out Vector3 launch, out IKnockdownSource hitBySource)
        {
            launch = default;
            hitBySource = null;
            Vector3 up = Vector3.up;
            Vector3 p = transform.position + controller.center;
            float half = Mathf.Max(0f, controller.height / 2f - controller.radius);
            float r = controller.radius + 0.1f;
            int n = Physics.OverlapCapsuleNonAlloc(p - up * half, p + up * half, r, overlap, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var source = overlap[i].GetComponentInParent<IKnockdownSource>();
                if (source == null) continue;
                Vector3 v = source.Velocity;
                float speed = v.magnitude;
                Vector3 away = transform.position - source.transform.position;
                away.y = 0f;
                if (speed < minHitSpeed || Vector3.Dot(v, away) <= 0f) continue;

                // Along the car, plus a push out to the side it hit us on, plus a lift.
                Vector3 side = Vector3.ProjectOnPlane(away, v.normalized);
                side.y = 0f;
                side = side.sqrMagnitude > 1e-4f ? side.normalized : Vector3.zero;
                launch = v * carVelocityTransfer + side * (sidewaysPush * speed) + up * (upwardBase + upwardPerSpeed * speed);
                hitBySource = source;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The root (CharacterController, NetworkTransform, camera target) follows the hips across
        /// the ground; the hips are put back where physics had them, so the body does not move.
        /// </summary>
        void KeepRootUnderHips()
        {
            Transform hips = ragdoll.Hips;
            Vector3 hp = hips.position;
            Quaternion hr = hips.rotation;
            transform.position = new Vector3(hp.x, GroundHeight(hp, hp.y - 0.2f), hp.z);
            hips.SetPositionAndRotation(hp, hr);
        }

        void OwnerGetUp()
        {
            ragdoll.IgnoreCollisions(hitBy, false);
            hitBy = null;
            int state = ragdoll.FaceUp ? GetUpBackId : GetUpFrontId;
            ragdoll.CaptureSnapshot();
            Vector3 bodyHips = ragdoll.Hips.position;
            Vector3 bodyDirection = ragdoll.HeadDirection;

            // Pose the character in the first frame of the get-up, see where its hips and head
            // are relative to the root, and move the root so that they match the lying body.
            ragdoll.SetSimulated(false);
            animator.enabled = true;
            ResetLocomotionParameters();
            animator.Play(state, 0, 0f);
            animator.Update(0f);
            Vector3 animHips = ragdoll.Hips.position;
            Vector3 animDirection = ragdoll.HeadDirection;

            Quaternion turn = Quaternion.AngleAxis(Vector3.SignedAngle(animDirection, bodyDirection, Vector3.up), Vector3.up);
            Quaternion rotation = turn * transform.rotation;
            Vector3 offset = bodyHips - (transform.position + turn * (animHips - transform.position));
            Vector3 position = transform.position + new Vector3(offset.x, 0f, offset.z);
            position.y = GroundHeight(position, transform.position.y);

            networkTransform.Teleport(position, rotation, transform.localScale);
            transform.SetPositionAndRotation(position, rotation);

            ragdoll.BlendToAnimation(getUpBlend);
            // The CharacterController stays off while root motion moves the root, so the
            // (kinematic, animated) ragdoll colliders are what cars see and brake for.
            ragdoll.SetCollidersEnabled(true);
            SetPhase(Phase.GettingUp);
            GetUpRpc(state);
        }

        void ResetLocomotionParameters()
        {
            animator.SetFloat(SpeedId, 0f);
            animator.SetBool(GroundedId, true);
            animator.SetFloat(VerticalSpeedId, 0f);
        }

        /// <summary>Height of the ground under a point, ignoring this player's own colliders.</summary>
        float GroundHeight(Vector3 point, float fallback)
        {
            int n = Physics.RaycastNonAlloc(point + Vector3.up * 1.5f, Vector3.down, groundHits, 5f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity, bestDistance = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (groundHits[i].collider.transform.IsChildOf(transform)) continue;
                if (groundHits[i].distance < bestDistance)
                {
                    bestDistance = groundHits[i].distance;
                    best = groundHits[i].point.y;
                }
            }
            return float.IsNegativeInfinity(best) ? fallback : best;
        }

        // ---------------------------------------------------------------- everyone

        void EnterDown(bool simulate, Vector3 launch)
        {
            SetPhase(Phase.Down);
            restTimer = sendTimer = 0f;
            hasRemotePose = false;
            if (simulate)
            {
                movement.enabled = false;
                controller.enabled = false;
                ragdoll.SetSimulated(true);
                ragdoll.Launch(launch);
            }
            else
            {
                ragdoll.StartPosed();
            }
        }

        void SetPhase(Phase value)
        {
            phase = value;
            phaseTime = 0f;
        }

        [Rpc(SendTo.NotMe)]
        void KnockdownRpc(Vector3 launch)
        {
            EnterDown(false, launch);
        }

        [Rpc(SendTo.NotMe, Delivery = RpcDelivery.Unreliable)]
        void PoseRpc(RagdollPose pose)
        {
            if (phase != Phase.Down || pose.Rotations == null) return;
            remoteHips = pose.Hips;
            remoteRotations = pose.Rotations;
            if (!hasRemotePose)
            {
                hasRemotePose = true;
                ragdoll.ApplyPose(remoteHips, remoteRotations, 1f);
            }
        }

        [Rpc(SendTo.NotMe)]
        void GetUpRpc(int state)
        {
            // Missed the knockdown (joined late): blend from whatever pose is showing.
            if (phase == Phase.Standing) ragdoll.StartPosed();
            ragdoll.CaptureSnapshot();
            ragdoll.BlendToAnimation(getUpBlend);
            ResetLocomotionParameters();
            animator.Play(state, 0, 0f);
            SetPhase(Phase.GettingUp);
        }

        public override void OnNetworkDespawn()
        {
            phase = Phase.Standing;
        }
    }

    /// <summary>Ragdoll pose sent by the owner: hips world position, world rotation of each body.</summary>
    public struct RagdollPose : INetworkSerializable
    {
        public Vector3 Hips;
        public Quaternion[] Rotations;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Hips);
            int n = Rotations?.Length ?? 0;
            serializer.SerializeValue(ref n);
            if (serializer.IsReader) Rotations = new Quaternion[n];
            for (int i = 0; i < n; i++) serializer.SerializeValue(ref Rotations[i]);
        }
    }
}
