using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// The impact of a blow on a character's body, on every client: the bone that was hit and the
    /// bones above it up to the hips are knocked away from the blow and spring back (a damped
    /// spring per bone added on top of the animation after it runs), and the torso and head bend
    /// away too, so even a hit on an arm jolts the whole upper body. Works on any humanoid: the
    /// players, the townsfolk, the bartender.
    /// The server decides the blow (<see cref="Impact.Strike"/>) and sends where it landed and how
    /// hard (<see cref="ServerReact"/>); every client plays the same flinch on its own pose. While the
    /// Animator is off (a knocked-down ragdoll) it does nothing: physics moves the bones then.
    /// </summary>
    public class HitReaction : NetworkBehaviour
    {
        [SerializeField] Animator animator;
        [Tooltip("Kick of the hit bone (degrees per second per m/s of impulse).")]
        [SerializeField] float strength = 35f;
        [Tooltip("How much of the kick each bone further up the chain gets.")]
        [SerializeField] float chainFalloff = 0.65f;
        [Tooltip("Share of the kick the spine, chest, neck and head always get (the body bends away).")]
        [SerializeField] float torsoShare = 0.55f;
        [SerializeField] float stiffness = 140f, damping = 13f;
        [Tooltip("Largest angle a bone is knocked by (degrees).")]
        [SerializeField] float maxAngle = 50f;

        static readonly HumanBodyBones[] Torso =
            { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head };

        sealed class Spring
        {
            public Transform bone;
            public Vector3 angle, velocity; // world rotation vector, degrees
        }

        readonly List<Spring> springs = new();
        Renderer[] renderers;

        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        }

        /// <summary>
        /// Server: a blow of <paramref name="impulse"/> landed at <paramref name="point"/>; every client
        /// flinches. <paramref name="clientDelay"/>: how much later than the server the clients see what
        /// struck (a thrown item they show interpolated a little behind); the host has no such lag.
        /// </summary>
        public void ServerReact(Vector3 point, Vector3 impulse, float clientDelay = 0f)
        {
            if (!IsServer || !IsSpawned || impulse.sqrMagnitude < 1e-4f) return;
            ReactRpc(point, impulse, clientDelay);
        }

        [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
        void ReactRpc(Vector3 point, Vector3 impulse, float clientDelay)
        {
            if (IsServer || clientDelay <= 0f) React(point, impulse);
            else pending.Add((Time.time + clientDelay, point, impulse));
        }

        readonly List<(float at, Vector3 point, Vector3 impulse)> pending = new();

        void Update()
        {
            for (int i = pending.Count - 1; i >= 0; i--)
                if (Time.time >= pending[i].at) { React(pending[i].point, pending[i].impulse); pending.RemoveAt(i); }
        }

        /// <summary>This client: knock the bones near <paramref name="point"/> away along <paramref name="impulse"/>.</summary>
        public void React(Vector3 point, Vector3 impulse)
        {
            if (animator == null || !animator.isHuman || !animator.enabled) return;
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform hit = animator.GetBoneTransform(HumanoidBones.Nearest(animator, point));
            float w = 1f;
            for (Transform b = hit; b != null && b != hips && b != animator.transform; b = b.parent)
            {
                Kick(b, point, impulse, w);
                w *= chainFalloff;
            }
            // The torso bends away from the blow wherever it landed.
            Vector3 flat = Vector3.ProjectOnPlane(impulse, Vector3.up);
            foreach (var t in Torso)
            {
                Transform b = animator.GetBoneTransform(t);
                if (b == null) continue;
                Vector3 axis = Vector3.Cross(Vector3.up, flat);
                Add(b, axis * (strength * torsoShare / Torso.Length * 2f));
            }
        }

        void Kick(Transform bone, Vector3 point, Vector3 impulse, float weight)
        {
            Vector3 lever = point - bone.position;
            if (lever.sqrMagnitude < 1e-6f) lever = Vector3.up * 0.1f;
            // The rotation that pushes the point along the impulse.
            Vector3 axis = Vector3.Cross(lever.normalized, impulse);
            Add(bone, axis * (strength * weight));
        }

        void Add(Transform bone, Vector3 angularVelocity)
        {
            foreach (var s in springs)
                if (s.bone == bone) { s.velocity += angularVelocity; return; }
            springs.Add(new Spring { bone = bone, velocity = angularVelocity });
        }

        void LateUpdate()
        {
            if (springs.Count == 0) return;
            float dt = Mathf.Min(Time.deltaTime, 1f / 30f);
            bool apply = animator != null && animator.enabled && Visible();
            for (int i = springs.Count - 1; i >= 0; i--)
            {
                var s = springs[i];
                s.velocity += (-stiffness * s.angle - damping * s.velocity) * dt;
                s.angle += s.velocity * dt;
                if (s.angle.magnitude > maxAngle) s.angle = s.angle.normalized * maxAngle;
                if (s.bone == null || (s.angle.sqrMagnitude < 0.01f && s.velocity.sqrMagnitude < 1f)) { springs.RemoveAt(i); continue; }
                // On top of this frame's animated pose (the Animator rewrote the bone before LateUpdate).
                if (apply) s.bone.rotation = Quaternion.AngleAxis(s.angle.magnitude, s.angle.normalized) * s.bone.rotation;
            }
        }

        // Off screen the Animator does not rewrite the bones (CullUpdateTransforms), so adding to them would pile up.
        bool Visible()
        {
            foreach (var r in renderers)
                if (r != null && r.isVisible) return true;
            return false;
        }
    }
}
