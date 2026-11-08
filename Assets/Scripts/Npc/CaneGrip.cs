using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// How a patrol granny holds her cane (every client, purely visual). Walking or standing, it hangs
    /// from the fist straight down, whatever the hand does in the clip, leaning forward just enough
    /// that the rubber tip stays on the ground, the crook forward. Shaking it or striking (the Alerted /
    /// Swinging bools, which NetworkAnimator replicates), it is turned out past the thumb like a club and
    /// follows the hand. Turns the cane's holder under the hand grip (GrandmaPatrolBuilder); the cane
    /// model's shaft runs down its -Y from the grip, the crook curls towards -Z.
    /// </summary>
    public class CaneGrip : MonoBehaviour
    {
        [SerializeField] Animator animator;
        [SerializeField] Transform cane;
        [Tooltip("From the grip to the tip (m).")]
        [SerializeField] float length = 0.58f;
        [Tooltip("Lean (degrees) when the hand is high enough for the cane to hang straight.")]
        [SerializeField] float minLean = 6f;
        [Tooltip("Local rotation under the grip while brandishing / striking: the shaft out past the thumb.")]
        [SerializeField] Vector3 strikeEuler = new(180f, 0f, 0f);
        [Tooltip("How fast she switches between the two (1/s).")]
        [SerializeField] float switchSpeed = 7f;

        static readonly int AlertedId = Animator.StringToHash("Alerted");
        static readonly int SwingingId = Animator.StringToHash("Swinging");

        float brandish;

        void LateUpdate()
        {
            if (animator == null || cane == null || animator.runtimeAnimatorController == null) return;
            bool up = animator.GetBool(SwingingId) || animator.GetBool(AlertedId);
            brandish = Mathf.MoveTowards(brandish, up ? 1f : 0f, switchSpeed * Time.deltaTime);

            // Hanging: straight down from the fist, leaning forward so the tip does not sink into the ground.
            Vector3 forward = transform.forward;
            float height = cane.position.y - transform.position.y;
            float lean = height < length ? Mathf.Acos(Mathf.Clamp01(height / length)) * Mathf.Rad2Deg : 0f;
            lean = Mathf.Max(lean, minLean);
            // (A positive turn about right would swing the tip backwards.)
            Vector3 shaft = Quaternion.AngleAxis(-lean, transform.right) * Vector3.down;
            Quaternion hanging = Quaternion.LookRotation(-Vector3.ProjectOnPlane(forward, shaft).normalized, -shaft);

            Quaternion club = cane.parent.rotation * Quaternion.Euler(strikeEuler);
            cane.rotation = Quaternion.Slerp(hanging, club, Mathf.SmoothStep(0f, 1f, brandish));
        }
    }
}
