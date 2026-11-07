using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Orbit camera that follows a target and pulls in when walls are in the way
    /// (needed inside the bar). Mouse / right stick to look, Esc frees the cursor,
    /// a click locks it again. Without a target (not in a game yet) the cursor stays free.
    /// </summary>
    public class ThirdPersonCamera : MonoBehaviour
    {
        [SerializeField] InputActionAsset actions;
        [SerializeField] Transform target;
        [SerializeField] Vector3 pivotOffset = new Vector3(0f, 1.6f, 0f);
        [SerializeField] float distance = 4.5f;
        [SerializeField] float minDistance = 0.4f;
        [SerializeField] float mouseSensitivity = 0.12f;
        [SerializeField] float stickSensitivity = 180f;
        [SerializeField] float minPitch = -35f, maxPitch = 70f;
        [SerializeField] float collisionRadius = 0.25f;
        [SerializeField] LayerMask collisionMask = ~0;

        InputAction look;
        float yaw, pitch = 12f, currentDistance;

        public void SetYaw(float value) => yaw = value;

        /// <summary>Starts following <paramref name="newTarget"/> from behind; null stops and frees the cursor.</summary>
        public void SetTarget(Transform newTarget)
        {
            target = newTarget;
            currentDistance = distance;
            if (target != null) yaw = target.eulerAngles.y;
            LockCursor(target != null);
        }

        void Awake()
        {
            look = actions.FindActionMap("Player", true).FindAction("Look", true);
            currentDistance = distance;
            if (target != null) yaw = target.eulerAngles.y;
        }

        void OnEnable() => LockCursor(target != null);

        static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        void LateUpdate()
        {
            if (target == null) return;

            var kb = Keyboard.current; var mouse = Mouse.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) LockCursor(false);
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked) LockCursor(true);

            Vector2 delta = look.ReadValue<Vector2>();
            bool fromMouse = look.activeControl != null && look.activeControl.device is Pointer;
            if (fromMouse)
            {
                if (Cursor.lockState != CursorLockMode.Locked) delta = Vector2.zero;
                delta *= mouseSensitivity;
            }
            else delta *= stickSensitivity * Time.deltaTime;

            yaw += delta.x;
            pitch = Mathf.Clamp(pitch - delta.y, minPitch, maxPitch);

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 pivot = target.position + pivotOffset;
            Vector3 dir = rot * Vector3.back;

            float wanted = distance;
            if (Physics.SphereCast(pivot, collisionRadius, dir, out RaycastHit hit, distance, collisionMask, QueryTriggerInteraction.Ignore)
                && hit.transform.root != target.root)
                wanted = Mathf.Max(minDistance, hit.distance - 0.05f);

            currentDistance = wanted < currentDistance ? wanted : Mathf.Lerp(currentDistance, wanted, 6f * Time.deltaTime);
            transform.SetPositionAndRotation(pivot + dir * currentDistance, rot);
        }
    }
}
