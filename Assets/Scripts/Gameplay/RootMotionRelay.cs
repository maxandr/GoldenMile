using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Sits next to a character's Animator (on the model, a child of the root) and, while
    /// <see cref="Active"/>, moves the root by the animation's root motion instead of
    /// the model. Otherwise root motion is dropped (movement comes from the CharacterController or
    /// NavMeshAgent, or a remote copy's NetworkTransform).
    /// Used while getting up after a knockdown (PlayerKnockdown, Hooligan), so the body ends standing on the root.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class RootMotionRelay : MonoBehaviour
    {
        [SerializeField] Transform target;

        Animator animator;

        public bool Active { get; set; }

        void Awake() => animator = GetComponent<Animator>();

        void OnAnimatorMove()
        {
            if (!Active || target == null) return;
            // Across the ground only, and only turning about the vertical.
            Vector3 move = animator.deltaPosition;
            move.y = 0f;
            float yaw = animator.deltaRotation.eulerAngles.y;
            target.SetPositionAndRotation(target.position + move, Quaternion.Euler(0f, yaw, 0f) * target.rotation);
        }
    }
}
