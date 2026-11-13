using System.Collections.Generic;
using GoldenMile.Town;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace GoldenMile.Player
{
    /// <summary>
    /// Camera of the local player. First person by default: the camera sits at the eyes (the
    /// Animator's head bone, so walking and drunk sway move the view), the head is hidden, and the
    /// body turns with the view (<see cref="ThirdPersonPlayer.FaceCamera"/>). V switches to an orbit
    /// view behind the player. While the player can't move (knocked down, getting up) the camera
    /// always orbits the head, so the ragdoll is seen from outside, and the look input still turns it.
    /// The orbit pulls in when walls are in the way (needed inside the bar).
    /// Mouse / right stick to look, Esc frees the cursor, a click locks it again.
    /// Without a target (not in a game yet) the cursor stays free.
    /// </summary>
    public class PlayerCamera : MonoBehaviour
    {
        [SerializeField] InputActionAsset actions;
        [SerializeField] Transform target;
        [SerializeField] bool firstPerson = true;
        [SerializeField] float mouseSensitivity = 0.12f;
        [SerializeField] float stickSensitivity = 180f;

        [Header("First person")]
        [Tooltip("Eye position relative to the head bone, in the view's yaw frame (up, forward).")]
        [SerializeField] Vector3 eyeOffset = new Vector3(0f, 0.1f, 0.12f);
        [Tooltip("Eye height when the target has no humanoid Animator.")]
        [SerializeField] float fallbackEyeHeight = 1.65f;
        [Tooltip("How fast the eyes follow the head bone (1/s): removes jitter, keeps the sway.")]
        [SerializeField] float headFollow = 18f;
        [SerializeField] float minPitchFirstPerson = -80f, maxPitchFirstPerson = 80f;

        [Header("Orbit")]
        [SerializeField] Vector3 pivotOffset = new Vector3(0f, 1.6f, 0f);
        [SerializeField] float distance = 4.5f;
        [SerializeField] float minDistance = 0.4f;
        [SerializeField] float minPitch = -35f, maxPitch = 70f;
        [SerializeField] float collisionRadius = 0.25f;
        [SerializeField] LayerMask collisionMask = ~0;
        [Tooltip("How far bar interiors, the people in them and loose items are drawn (m; TownKit.InteriorLayer).")]
        [SerializeField] float interiorDrawDistance = 60f;

        InputAction look, toggleView, releaseCursor, lockCursor;
        Camera cam;
        float baseFov;
        float yaw, pitch, currentDistance;
        bool wasFirstPerson;

        ThirdPersonPlayer movement;
        Transform head;
        Vector3 eyeLocal;
        bool headHidden;
        // The model's head as its own mesh (<Model>Head, Art/Blender/split_head.py) and its own shadow mode.
        readonly List<(Renderer renderer, ShadowCastingMode shadows)> headRenderers = new();

        /// <summary>Suffix of the renderer that holds a character's head (split_head.py).</summary>
        public const string HeadRendererSuffix = "Head";

        public void SetYaw(float value) => yaw = value;
        public void SetPitch(float value) => pitch = value;

        /// <summary>First person even if V chose the orbit view (e.g. while playing darts).</summary>
        public bool ForceFirstPerson { get; set; }

        /// <summary>First person: the eyes stop following the head bone (no animation sway), e.g. to aim steadily.</summary>
        public bool HoldEyes { get; set; }

        /// <summary>Multiplies the field of view (smoothly); below 1 zooms in. 1 = normal.</summary>
        public float FovScale { get; set; } = 1f;

        /// <summary>The camera this component moves.</summary>
        public Camera Camera => cam;

        /// <summary>True while following a player.</summary>
        public bool HasTarget => target != null;

        /// <summary>The camera stays where it is and ignores the look input (<see cref="DebugFreeCam"/>).</summary>
        public bool Frozen { get; set; }

        /// <summary>Beyond this many metres the Interior layer is not drawn.</summary>
        public float InteriorDrawDistance => interiorDrawDistance;

        /// <summary>Starts following <paramref name="newTarget"/> facing its way; null stops and frees the cursor.</summary>
        public void SetTarget(Transform newTarget)
        {
            HideHead(false);
            if (movement != null) movement.FaceCamera = false;

            target = newTarget;
            movement = null; head = null;
            headRenderers.Clear();
            currentDistance = distance;
            pitch = 0f;
            wasFirstPerson = false;
            if (target != null)
            {
                yaw = target.eulerAngles.y;
                movement = target.GetComponent<ThirdPersonPlayer>();
                var animator = target.GetComponentInChildren<Animator>();
                if (animator != null && animator.isHuman) head = animator.GetBoneTransform(HumanBodyBones.Head);
                foreach (var r in target.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (r.name.EndsWith(HeadRendererSuffix)) headRenderers.Add((r, r.shadowCastingMode));
            }
            LockCursor(target != null);
        }

        void Awake()
        {
            cam = GetComponent<Camera>();
            if (cam != null)
            {
                baseFov = cam.fieldOfView;
                int interior = LayerMask.NameToLayer(TownKit.InteriorLayer);
                if (interior >= 0)
                {
                    var distances = new float[32];
                    distances[interior] = interiorDrawDistance;
                    cam.layerCullDistances = distances;
                    cam.layerCullSpherical = true;
                }
                if (!TryGetComponent(out DistantLights _)) gameObject.AddComponent<DistantLights>();
            }
            var cameraMap = actions.FindActionMap("Camera", true);
            look = cameraMap.FindAction("Look", true);
            toggleView = cameraMap.FindAction("ToggleView", true);
            releaseCursor = cameraMap.FindAction("ReleaseCursor", true);
            lockCursor = cameraMap.FindAction("LockCursor", true);
            currentDistance = distance;
            if (target != null) SetTarget(target);
        }

        void OnEnable()
        {
            LockCursor(target != null);
            toggleView.performed += OnToggleView;
            releaseCursor.performed += OnReleaseCursor;
            lockCursor.performed += OnLockCursor;
            // Its own map (Look lives here too): ThirdPersonPlayer disables the Player map while the
            // body can't move, and the camera must still turn then (knocked down, getting up, abducted).
            actions.FindActionMap("Camera", true).Enable();
        }

        void OnDisable()
        {
            toggleView.performed -= OnToggleView;
            releaseCursor.performed -= OnReleaseCursor;
            lockCursor.performed -= OnLockCursor;
            HideHead(false);
        }

        void OnToggleView(InputAction.CallbackContext _) { if (target != null) firstPerson = !firstPerson; }
        void OnReleaseCursor(InputAction.CallbackContext _) { if (target != null) LockCursor(false); }
        void OnLockCursor(InputAction.CallbackContext _) { if (target != null) LockCursor(true); }

        static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        void LateUpdate()
        {
            if (target == null || Frozen) return;

            Vector2 delta = look.ReadValue<Vector2>();
            bool fromMouse = look.activeControl != null && look.activeControl.device is Pointer;
            if (InputCapture.Look) delta = Vector2.zero;
            else if (fromMouse)
            {
                if (Cursor.lockState != CursorLockMode.Locked) delta = Vector2.zero;
                delta *= mouseSensitivity;
            }
            else delta *= stickSensitivity * Time.deltaTime;
            delta *= FovScale; // zoomed in: finer aim

            // First person only while the player controls the body; a ragdoll is watched from outside.
            bool canMove = movement == null || movement.enabled;
            bool fp = (firstPerson || ForceFirstPerson) && canMove;
            if (movement != null) movement.FaceCamera = fp;

            yaw += delta.x;
            pitch = fp
                ? Mathf.Clamp(pitch - delta.y, minPitchFirstPerson, maxPitchFirstPerson)
                : Mathf.Clamp(pitch - delta.y, minPitch, maxPitch);

            if (fp) FirstPersonView();
            else OrbitView(wasFirstPerson);
            wasFirstPerson = fp;

            if (cam != null)
                cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, baseFov * FovScale, 1f - Mathf.Exp(-8f * Time.deltaTime));
        }

        void FirstPersonView()
        {
            HideHead(true);
            Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);

            // The head bone relative to the root, in the body's frame; smoothed against animation jitter.
            Vector3 local = head != null
                ? Quaternion.Inverse(target.rotation) * (head.position - target.position)
                : new Vector3(0f, fallbackEyeHeight, 0f);
            if (!wasFirstPerson) eyeLocal = local;
            else if (!HoldEyes) eyeLocal = Vector3.Lerp(eyeLocal, local, 1f - Mathf.Exp(-headFollow * Time.deltaTime));

            // Placed in the view's yaw frame, not the body's: the body turns a frame later.
            Vector3 eye = target.position + yawRot * (eyeLocal + eyeOffset);
            transform.SetPositionAndRotation(eye, Quaternion.Euler(pitch, yaw, 0f));
        }

        void OrbitView(bool fromFirstPerson)
        {
            HideHead(false);
            // Coming out of first person (a knockdown, or V): pull back from the head instead of jumping.
            if (fromFirstPerson) currentDistance = minDistance;

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            // Follow the head when lying down: the root may be far from the body during the get-up.
            bool canMove = movement == null || movement.enabled;
            Vector3 pivot = !canMove && head != null ? head.position + Vector3.up * 0.3f : target.position + pivotOffset;
            Vector3 dir = rot * Vector3.back;

            float wanted = distance;
            if (Physics.SphereCast(pivot, collisionRadius, dir, out RaycastHit hit, distance, collisionMask, QueryTriggerInteraction.Ignore)
                && hit.transform.root != target.root)
                wanted = Mathf.Max(minDistance, hit.distance - 0.05f);

            currentDistance = wanted < currentDistance ? wanted : Mathf.Lerp(currentDistance, wanted, 6f * Time.deltaTime);
            transform.SetPositionAndRotation(pivot + dir * currentDistance, rot);
        }

        /// <summary>
        /// First person: the head (its own renderer, see <see cref="HeadRendererSuffix"/>) is drawn as
        /// shadow only, so the camera doesn't see the inside of it but the player's shadow keeps its head.
        /// Only on this client: other players see the head as usual.
        /// </summary>
        void HideHead(bool hide)
        {
            if (headHidden == hide) return;
            headHidden = hide;
            foreach (var (r, shadows) in headRenderers)
                if (r != null) r.shadowCastingMode = hide ? ShadowCastingMode.ShadowsOnly : shadows;
        }
    }
}
