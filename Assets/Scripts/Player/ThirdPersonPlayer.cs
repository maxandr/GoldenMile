using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Third-person movement of the local player: walk, sprint, jump.
    /// Reads the Player map of InputSystem_Actions; moves relative to the camera.
    /// Drives the character Animator (Speed, Grounded, VerticalSpeed; see CharacterSetup) if one is set.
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
        [SerializeField] float walkSpeed = 2f;
        [SerializeField] float sprintSpeed = 5.5f;
        [SerializeField] float acceleration = 30f;
        [Tooltip("Airborne time before the Fall animation starts, so steps and slopes don't trigger it.")]
        [SerializeField] float fallDelay = 0.15f;
        [SerializeField] float turnSpeed = 720f;
        [SerializeField] float jumpHeight = 1.1f;
        [SerializeField] float gravity = -20f;

        CharacterController controller;
        InputAction move, jump, sprint;
        Vector3 planarVelocity;
        float verticalVelocity, airTime;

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

            Vector3 wish = (forward * input.y + right * input.x) * (sprint.IsPressed() ? sprintSpeed : walkSpeed);
            planarVelocity = Vector3.MoveTowards(planarVelocity, wish, acceleration * dt);

            if (wish.sqrMagnitude > 0.01f)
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
                animator.SetFloat(SpeedId, v.magnitude, 0.1f, dt);
                // Rising means a jump; walking off an edge counts only after fallDelay.
                bool rising = verticalVelocity > 0f;
                animator.SetBool(GroundedId, !rising && airTime < fallDelay);
                animator.SetFloat(VerticalSpeedId, verticalVelocity);
            }
        }
    }
}
