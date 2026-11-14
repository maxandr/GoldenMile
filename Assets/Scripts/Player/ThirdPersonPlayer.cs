using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Third-person movement of the local player: walk, sprint, jump (with coyote time after walking off an edge).
    /// Reads the Player map of InputSystem_Actions; moves relative to the camera.
    /// Drives the character Animator (Speed, Grounded, VerticalSpeed; see CharacterSetup) if one is set.
    /// Other components slow it down through <see cref="SpeedMultiplier"/> (e.g. PlayerDrunkenness).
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
        [Tooltip("Grace time after walking off an edge during which a jump still works (coyote time).")]
        [SerializeField] float coyoteTime = 0.12f;
        [SerializeField] float gravity = -20f;
        /// <summary>
        /// Multiplies walking and sprinting speed (1 = normal). Set from outside by effects such as
        /// PlayerDrunkenness; the animation still plays the normal walk / run, just slower.
        /// </summary>
        public float SpeedMultiplier { get; set; } = 1f;

        /// <summary>
        /// Sideways veer of the walking direction, as a fraction of the input direction (0 = straight,
        /// ±0.3 = drifts noticeably right / left). Speed is kept. Set from outside (e.g. PlayerDrunkenness).
        /// </summary>
        public float SidewaysDrift { get; set; }

        /// <summary>
        /// True in first person (set by PlayerCamera): the body turns with the camera instead of
        /// towards the movement direction, so sideways / backwards input strafes.
        /// </summary>
        public bool FaceCamera { get; set; }

        /// <summary>
        /// While true the body stands still: no walking or jumping (it still turns with the camera in
        /// first person). Set from outside by activities that hold the player in place (e.g. PlayerDarts).
        /// </summary>
        public bool MovementLocked { get; set; }

        /// <summary>
        /// Set before the component is first enabled to drive the body without input or camera (an AI player):
        /// the Player action map is then never touched, and <see cref="IMovementDriver.Move"/> is a world direction.
        /// </summary>
        public IMovementDriver Driver { get; set; }

        CharacterController controller;
        InputAction move, jump, sprint;
        bool jumpPressed; // set by the Jump action, used (or dropped) by the next Update
        bool jumpedSinceGrounded; // the coyote-time jump is spent until the next landing
        Vector3 planarVelocity;
        float verticalVelocity, airTime, gait;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int VerticalSpeedId = Animator.StringToHash("VerticalSpeed");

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
            jumpPressed = jumpedSinceGrounded = false;
            if (Driver != null) return;
            jump.performed += OnJump;
            actions.FindActionMap("Player", true).Enable();
        }

        void OnDisable()
        {
            if (Driver != null) return;
            jump.performed -= OnJump;
            actions.FindActionMap("Player", true).Disable();
        }

        /// <summary>Stops all motion (after a teleport, e.g. a respawn from the water).</summary>
        public void ResetVelocity()
        {
            planarVelocity = Vector3.zero;
            verticalVelocity = airTime = 0f;
            jumpPressed = jumpedSinceGrounded = false;
        }

        void OnJump(InputAction.CallbackContext _) { if (!InputCapture.Buttons) jumpPressed = true; }

        void Update()
        {
            float dt = Time.deltaTime;
            Vector2 input;
            Vector3 forward = Vector3.forward, right = Vector3.right;
            bool sprinting;
            if (Driver != null)
            {
                // World directions: x east, y north.
                Vector3 m = Driver.Move;
                input = MovementLocked ? Vector2.zero : Vector2.ClampMagnitude(new Vector2(m.x, m.z), 1f);
                sprinting = Driver.Sprint;
                if (Driver.TakeJump()) jumpPressed = true;
            }
            else
            {
                input = MovementLocked ? Vector2.zero : Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1f);
                sprinting = sprint.IsPressed();
            }

            if (Driver == null && cameraTransform != null)
            {
                forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
                right = Vector3.Cross(Vector3.up, forward);
            }

            float speedFactor = Mathf.Max(SpeedMultiplier, 0.01f);
            // gait: the top speed, ramped between walk and sprint so the switch is gradual
            // (starting and stopping still use the quick acceleration). Back to walk when idle.
            float targetGait = sprinting && input.sqrMagnitude > 0.01f ? sprintSpeed : walkSpeed;
            gait = Mathf.MoveTowards(gait, targetGait, (targetGait > gait ? sprintAcceleration : sprintDeceleration) * dt);
            Vector3 dir = forward * input.y + right * input.x;
            if (SidewaysDrift != 0f && dir.sqrMagnitude > 0.0001f)
            {
                float len = dir.magnitude;
                dir = (dir + Vector3.Cross(Vector3.up, dir) * SidewaysDrift).normalized * len;
            }
            Vector3 wish = dir * (gait * speedFactor);
            planarVelocity = Vector3.MoveTowards(planarVelocity, wish, acceleration * dt);

            if (FaceCamera && Driver == null && cameraTransform != null)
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
                jumpedSinceGrounded = false;
            }
            // Coyote time: a jump still works for a moment after walking off an edge (once per airtime).
            bool canJump = controller.isGrounded || (airTime < coyoteTime && !jumpedSinceGrounded);
            if (jumpPressed && canJump && !MovementLocked)
            {
                verticalVelocity = Mathf.Sqrt(2f * jumpHeight * -gravity);
                jumpedSinceGrounded = true;
            }
            jumpPressed = false; // a press in the air does not jump on landing
            verticalVelocity += gravity * dt;

            controller.Move((planarVelocity + Vector3.up * verticalVelocity) * dt);

            airTime = controller.isGrounded ? 0f : airTime + dt;
            if (animator != null)
            {
                Vector3 v = controller.velocity; v.y = 0f;
                // The blend tree's thresholds are the normal speeds: undo the slow-down so a
                // slowed walk still plays the walk clip, not a walk / idle mix.
                animator.SetFloat(SpeedId, v.magnitude / speedFactor, speedDampTime, dt);
                // Rising means a jump; walking off an edge counts only after fallDelay.
                bool rising = verticalVelocity > 0f;
                animator.SetBool(GroundedId, !rising && airTime < fallDelay);
                animator.SetFloat(VerticalSpeedId, verticalVelocity);
            }
        }
    }
}

namespace GoldenMile.Player
{
    /// <summary>What drives a <see cref="ThirdPersonPlayer"/> instead of input and camera (an AI player).</summary>
    public interface IMovementDriver
    {
        /// <summary>Wished walking direction in world space (y ignored), length 0..1.</summary>
        Vector3 Move { get; }
        /// <summary>Held sprint.</summary>
        bool Sprint { get; }
        /// <summary>A jump press since the last call (cleared by the call).</summary>
        bool TakeJump();
    }
}
