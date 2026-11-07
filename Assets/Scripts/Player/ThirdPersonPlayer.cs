using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Third-person movement of the local player: walk, sprint, jump.
    /// Reads the Player map of InputSystem_Actions; moves relative to the camera.
    /// Drives the character Animator (Speed, Grounded, VerticalSpeed, Drunk; see CharacterSetup) if one is set.
    /// <see cref="Intoxication"/> (set from outside, by PlayerDrinking) picks the drunk walk / idle:
    /// it is rounded down to one of <see cref="DrunkLevels"/>, so the blend tree plays one clip at a
    /// time (two different walk cycles blended together trip over their feet), and slows walking.
    /// Knows nothing about networking: on a networked player only the owner enables it
    /// (PlayerNetwork), and NetworkTransform / NetworkAnimator replicate the result.
    /// Only plain parameters are used (no triggers) so NetworkAnimator can sync them.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class ThirdPersonPlayer : MonoBehaviour
    {
        [SerializeField] InputActionAsset actions;
        [SerializeField] Transform cameraTransform;
        [SerializeField] Animator animator;
        [Tooltip("Must equal CharacterSetup.WalkSpeed: the blend tree shows the plain walk at this Speed.")]
        [SerializeField] float walkSpeed = 2.5f;
        [Tooltip("Must equal CharacterSetup.RunSpeed: the blend tree shows the plain run at this Speed.")]
        [SerializeField] float sprintSpeed = 5.5f;
        [Tooltip("Starting, stopping and turning (m/s²).")]
        [SerializeField] float acceleration = 60f;
        [Tooltip("Speeding up from walk to sprint (m/s²): lower means a longer, smoother run-up.")]
        [SerializeField] float sprintAcceleration = 6f;
        [Tooltip("Slowing down from sprint to walk (m/s²).")]
        [SerializeField] float sprintDeceleration = 8f;
        [Tooltip("Damping time of the animator's Speed parameter (s); kept short so starting off doesn't linger in the idle / walk mix.")]
        [SerializeField] float speedDampTime = 0.05f;
        [Tooltip("Airborne time before the Fall animation starts, so steps and slopes don't trigger it.")]
        [SerializeField] float fallDelay = 0.15f;
        [SerializeField] float turnSpeed = 720f;
        [SerializeField] float jumpHeight = 1.1f;
        [SerializeField] float gravity = -20f;
        [Tooltip("Speed multiplier when fully drunk (walking and sprinting).")]
        [SerializeField] float drunkSpeedFactor = 0.7f;
        [Tooltip("Seconds to blend from one drunk level to the next.")]
        [SerializeField] float drunkBlendTime = 1.5f;

        /// <summary>
        /// Intoxication thresholds of the drunk walks WalkDrunk0..3; the Mariner blend trees put
        /// those clips at these values of the Drunk parameter (CharacterSetup).
        /// </summary>
        public static readonly float[] DrunkLevels = { 0.15f, 0.35f, 0.6f, 0.85f };

        /// <summary>0..1, how drunk the character is.</summary>
        public float Intoxication { get; set; }

        /// <summary>
        /// True in first person (set by PlayerCamera): the body turns with the camera instead of
        /// towards the movement direction, so sideways / backwards input strafes.
        /// </summary>
        public bool FaceCamera { get; set; }

        CharacterController controller;
        InputAction move, jump, sprint;
        Vector3 planarVelocity;
        float verticalVelocity, airTime, drunk, gait;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int VerticalSpeedId = Animator.StringToHash("VerticalSpeed");
        static readonly int DrunkId = Animator.StringToHash("Drunk");

        /// <summary>The highest drunk level reached at this intoxication (0 when sober).</summary>
        public static float DrunkLevel(float intoxication)
        {
            float level = 0f;
            foreach (float l in DrunkLevels) if (intoxication >= l) level = l;
            return level;
        }

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
            if (animator == null) animator = GetComponentInChildren<Animator>();
            var map = actions.FindActionMap("Player", true);
            move = map.FindAction("Move", true);
            jump = map.FindAction("Jump", true);
            sprint = map.FindAction("Sprint", true);
        }

        void OnEnable()
        {
            // Start from rest (e.g. after getting up from a knockdown).
            planarVelocity = Vector3.zero;
            verticalVelocity = airTime = 0f;
            gait = walkSpeed;
            actions.FindActionMap("Player", true).Enable();
        }
        void OnDisable() => actions.FindActionMap("Player", true).Disable();

        void Update()
        {
            float dt = Time.deltaTime;
            Vector2 input = Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1f);

            Vector3 forward = Vector3.forward, right = Vector3.right;
            if (cameraTransform != null)
            {
                forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
                right = Vector3.Cross(Vector3.up, forward);
            }

            drunk = Mathf.MoveTowards(drunk, DrunkLevel(Intoxication), dt / drunkBlendTime);
            float speedFactor = Mathf.Lerp(1f, drunkSpeedFactor, drunk);
            // gait: the top speed, ramped between walk and sprint so the switch is gradual
            // (starting and stopping still use the quick acceleration). Back to walk when idle.
            float targetGait = sprint.IsPressed() && input.sqrMagnitude > 0.01f ? sprintSpeed : walkSpeed;
            gait = Mathf.MoveTowards(gait, targetGait, (targetGait > gait ? sprintAcceleration : sprintDeceleration) * dt);
            Vector3 wish = (forward * input.y + right * input.x) * (gait * speedFactor);
            planarVelocity = Vector3.MoveTowards(planarVelocity, wish, acceleration * dt);

            if (FaceCamera && cameraTransform != null)
            {
                // First person: the body always looks where the camera looks; movement strafes.
                transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            }
            else if (wish.sqrMagnitude > 0.01f)
            {
                Quaternion target = Quaternion.LookRotation(wish, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * dt);
            }

            if (controller.isGrounded)
            {
                verticalVelocity = -2f;
                if (jump.WasPressedThisFrame()) verticalVelocity = Mathf.Sqrt(2f * jumpHeight * -gravity);
            }
            verticalVelocity += gravity * dt;

            controller.Move((planarVelocity + Vector3.up * verticalVelocity) * dt);

            airTime = controller.isGrounded ? 0f : airTime + dt;
            if (animator != null)
            {
                Vector3 v = controller.velocity; v.y = 0f;
                // The blend tree's thresholds are the sober speeds: undo the drunk slow-down so a
                // drunk walk still plays the walk clip, not a walk / idle mix.
                animator.SetFloat(SpeedId, v.magnitude / speedFactor, speedDampTime, dt);
                animator.SetFloat(DrunkId, drunk);
                // Rising means a jump; walking off an edge counts only after fallDelay.
                bool rising = verticalVelocity > 0f;
                animator.SetBool(GroundedId, !rising && airTime < fallDelay);
                animator.SetFloat(VerticalSpeedId, verticalVelocity);
            }
        }
    }
}
