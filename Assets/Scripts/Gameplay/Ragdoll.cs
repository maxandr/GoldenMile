using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>Ragdoll pose sent by whoever simulates it: hips world position, world rotation of each body.</summary>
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

    /// <summary>
    /// Ragdoll of a humanoid character: the bodies (Rigidbody + Collider + CharacterJoint on the
    /// main bones, built by RagdollBuilder in the editor) and the local mechanics around them.
    /// Shared by the player (PlayerKnockdown, owner simulates) and the hooligans (Hooligan, server
    /// simulates). Knows nothing about networking (RagdollPose is only the wire format) or about
    /// why the character falls.
    ///
    /// Three ways the bones are driven:
    ///   animated   Animator on, bodies kinematic, colliders off (the normal state);
    ///   simulated  Animator off, physics moves the bodies (only on the instance that simulates);
    ///   posed      Animator off, bodies kinematic, bones follow poses from elsewhere (ApplyPose).
    /// Going back to animation blends from the last ragdoll pose over a short time.
    /// Bones are rigid: joints use tight projection (0.01 m) while simulated, and while posed every body except the hips is held at its bind
    /// local position, so the head never pulls away from the neck.
    /// </summary>
    public class Ragdoll : MonoBehaviour
    {
        [SerializeField] Animator animator;
        [Tooltip("Ragdoll bodies, parents before children; the first one is the hips.")]
        [SerializeField] Rigidbody[] bodies;

        Collider[] colliders;
        Vector3[] bindLocalPositions; // bind localPosition of each body in its parent (the hips' is unused)
        bool posed;                   // StartPosed: Animator off, bones follow ApplyPose
        Transform head;
        Vector3 hipsForwardLocal;

        // Blend back to animation.
        Transform[] bones;
        Quaternion[] snapshotLocal;
        Vector3 snapshotHipsPosition;
        Quaternion snapshotHipsRotation;
        float blendDuration, blendElapsed;
        bool blending;

        public Transform Hips => bodies[0].transform;
        public int BodyCount => bodies.Length;
        public bool Simulated { get; private set; }
        public Vector3 HipsVelocity => Simulated ? bodies[0].linearVelocity : Vector3.zero;

        /// <summary>True when the character lies on its back (belly up).</summary>
        public bool FaceUp => (Hips.rotation * hipsForwardLocal).y > 0f;

        /// <summary>Direction from the hips to the head, flattened onto the ground.</summary>
        public Vector3 HeadDirection
        {
            get
            {
                Vector3 d = head != null ? head.position - Hips.position : Hips.rotation * Vector3.up;
                d.y = 0f;
                return d.sqrMagnitude > 1e-4f ? d.normalized : transform.forward;
            }
        }

        void Awake()
        {
            colliders = new Collider[bodies.Length];
            bindLocalPositions = new Vector3[bodies.Length];
            for (int i = 0; i < bodies.Length; i++)
            {
                colliders[i] = bodies[i].GetComponent<Collider>();
                bindLocalPositions[i] = bodies[i].transform.localPosition;
                // Old prefabs were built with the default projection (0.1 m): tighten it here too.
                if (bodies[i].TryGetComponent(out CharacterJoint joint))
                {
                    joint.enableProjection = true;
                    joint.projectionDistance = 0.01f;
                    joint.projectionAngle = 30f;
                    joint.enablePreprocessing = false;
                }
            }
            if (animator != null && animator.isHuman) head = animator.GetBoneTransform(HumanBodyBones.Head);
            // The prefab is built in the bind pose, facing the root's forward.
            hipsForwardLocal = Quaternion.Inverse(Hips.rotation) * transform.forward;
            bones = Hips.GetComponentsInChildren<Transform>();
            snapshotLocal = new Quaternion[bones.Length];
            // Keep the controller's state while the Animator is off, so NetworkAnimator keeps
            // reading a valid state during the ragdoll.
            if (animator != null) animator.keepAnimatorStateOnDisable = true;
            SetSimulated(false);
        }

        /// <summary>Physics on (Animator off) or off (bodies kinematic, colliders off).</summary>
        public void SetSimulated(bool on)
        {
            Simulated = on;
            posed = false;
            if (on && animator != null) animator.enabled = false;
            for (int i = 0; i < bodies.Length; i++)
            {
                bodies[i].isKinematic = !on;
                if (colliders[i] != null) colliders[i].enabled = on;
            }
            if (on) blending = false;
        }

        /// <summary>Stops animating without simulating: the bones are posed with ApplyPose.</summary>
        public void StartPosed()
        {
            SetSimulated(false);
            blending = false;
            posed = true;
            if (animator != null) animator.enabled = false;
        }

        /// <summary>Throws the simulated ragdoll: every body gets about this velocity and some spin.</summary>
        public void Launch(Vector3 velocity)
        {
            foreach (var rb in bodies)
            {
                rb.linearVelocity = velocity * Random.Range(0.85f, 1.1f);
                rb.angularVelocity = Random.insideUnitSphere * 4f;
            }
        }

        /// <summary>
        /// Colliders on or off without simulating, e.g. so that cars still see a body that is
        /// getting up (the bodies stay kinematic and follow the animation).
        /// </summary>
        public void SetCollidersEnabled(bool on)
        {
            foreach (var c in colliders)
                if (c != null) c.enabled = on;
        }

        /// <summary>Turns collisions between the ragdoll and the given colliders off (or back on).</summary>
        public void IgnoreCollisions(Collider[] others, bool ignore)
        {
            if (others == null) return;
            foreach (var mine in colliders)
            {
                if (mine == null) continue;
                foreach (var other in others)
                    if (other != null) Physics.IgnoreCollision(mine, other, ignore);
            }
        }

        /// <summary>World rotations of the bodies (same order as ApplyPose expects).</summary>
        public void ReadPose(Quaternion[] rotations)
        {
            for (int i = 0; i < bodies.Length; i++) rotations[i] = bodies[i].transform.rotation;
        }

        /// <summary>Moves the bones towards a pose (hips world position + body world rotations); t = 1 snaps.</summary>
        public void ApplyPose(Vector3 hipsPosition, Quaternion[] rotations, float t)
        {
            Hips.position = Vector3.Lerp(Hips.position, hipsPosition, t);
            int n = Mathf.Min(rotations.Length, bodies.Length);
            for (int i = 0; i < n; i++)
            {
                Transform b = bodies[i].transform;
                b.rotation = Quaternion.Slerp(b.rotation, rotations[i], t);
            }
            RestoreBindPositions();
        }

        /// <summary>Remembers the current pose as the start of the blend back to animation.</summary>
        public void CaptureSnapshot()
        {
            snapshotHipsPosition = Hips.position;
            snapshotHipsRotation = Hips.rotation;
            for (int i = 0; i < bones.Length; i++) snapshotLocal[i] = bones[i].localRotation;
        }

        /// <summary>
        /// Turns the Animator back on and blends from the captured snapshot to what it plays.
        /// The hips blend in world space, so moving the root meanwhile does not move the body.
        /// </summary>
        public void BlendToAnimation(float duration)
        {
            SetSimulated(false);
            if (animator != null) animator.enabled = true;
            blendDuration = Mathf.Max(0.01f, duration);
            blendElapsed = 0f;
            blending = true;
        }

        /// <summary>
        /// Puts every body (except the hips) back at its bind position in its parent: the bones are
        /// rigid, so joints may only rotate them, never stretch (the head pulling away from the neck).
        /// </summary>
        void RestoreBindPositions()
        {
            for (int i = 1; i < bodies.Length; i++) bodies[i].transform.localPosition = bindLocalPositions[i];
        }

        void LateUpdate()
        {
            // Runs after the Animator has written this frame's pose.
            // Posed from elsewhere: keep the bones rigid. Not while simulated: teleporting live bodies every
            // frame keeps them awake and fighting the joints (twitching on the ground); tight projection holds them.
            if (posed) RestoreBindPositions();
            if (!blending) return;
            blendElapsed += Time.deltaTime;
            float w = Mathf.Clamp01(blendElapsed / blendDuration);
            w = w * w * (3f - 2f * w);
            Hips.SetPositionAndRotation(Vector3.Lerp(snapshotHipsPosition, Hips.position, w),
                Quaternion.Slerp(snapshotHipsRotation, Hips.rotation, w));
            for (int i = 1; i < bones.Length; i++)
                bones[i].localRotation = Quaternion.Slerp(snapshotLocal[i], bones[i].localRotation, w);
            if (w >= 1f) blending = false;
        }
    }
}
