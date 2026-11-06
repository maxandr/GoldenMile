using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Local (not networked) third-person movement: walk, sprint, jump.
    /// Reads the Player map of InputSystem_Actions; moves relative to the camera.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class ThirdPersonPlayer : MonoBehaviour
    {
        [SerializeField] InputActionAsset actions;
        [SerializeField] Transform cameraTransform;
        [SerializeField] float walkSpeed = 4f;
        [SerializeField] float sprintSpeed = 7.5f;
        [SerializeField] float acceleration = 12f;
        [SerializeField] float turnSpeed = 720f;
        [SerializeField] float jumpHeight = 1.1f;
        [SerializeField] float gravity = -20f;

        CharacterController controller;
        InputAction move, jump, sprint;
        Vector3 planarVelocity;
        float verticalVelocity;

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
            var map = actions.FindActionMap("Player", true);
            move = map.FindAction("Move", true);
            jump = map.FindAction("Jump", true);
            sprint = map.FindAction("Sprint", true);
        }

        void OnEnable() => actions.FindActionMap("Player", true).Enable();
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
            planarVelocity = Vector3.MoveTowards(planarVelocity, wish, acceleration * walkSpeed * dt);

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
        }
    }
}
