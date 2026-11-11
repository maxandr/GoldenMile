using System.Collections.Generic;
using GoldenMile.Town;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace GoldenMile.Player
{
    /// <summary>
    /// Debug free camera (F8, cheat; like Unreal's Eject). The player's body stands still and the
    /// player's real camera freezes where it was and stops drawing; the screen shows a second,
    /// free-flying camera that still culls with the real camera's frustum (<see cref="Camera.cullingMatrix"/>)
    /// and the same layer distances, so you see exactly what the real camera draws and what it
    /// skips: whatever is outside its frustum, the Interior layer beyond
    /// <see cref="PlayerCamera.InteriorDrawDistance"/> (done by hand with forceRenderingOff, because
    /// Unity measures layerCullDistances from the camera that renders) and, through
    /// <see cref="DistantLights"/>, the lights beyond its draw distance (those follow the real camera
    /// anyway). The real frustum and the two distance rings are drawn over the picture. Purely local:
    /// nothing is networked, the server and the other players are not affected.
    /// WASD to fly, Jump / Crouch up and down, Sprint faster, F8 again returns to the body.
    /// Creates itself on start, so no scene needs to contain it.
    /// </summary>
    public class DebugFreeCam : MonoBehaviour
    {
        const float Speed = 8f, FastFactor = 4f;
        const float MouseSensitivity = 0.12f, StickSensitivity = 180f;
        const float InteriorInterval = 0.1f, RefreshInterval = 2f;
        const int RingSegments = 96;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject(nameof(DebugFreeCam)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<DebugFreeCam>();
        }

        // Cheats/DetachCamera (F8), the Player map's movement and the Camera map's look, project-wide actions.
        InputAction toggleAction, moveAction, lookAction, upAction, downAction, sprintAction;

        PlayerCamera real;
        Camera realCam, free;
        int realMask;
        DistantLights lights;
        ThirdPersonPlayer body;
        bool bodyWasLocked;
        float yaw, pitch, groundY;

        readonly List<Renderer> interior = new();
        int interiorLayer;
        float nextInterior, nextRefresh;

        void OnEnable()
        {
            var actions = InputSystem.actions;
            if (actions == null) return;
            toggleAction = actions.FindAction("Cheats/DetachCamera");
            moveAction = actions.FindAction("Player/Move");
            lookAction = actions.FindAction("Camera/Look");
            upAction = actions.FindAction("Player/Jump");
            downAction = actions.FindAction("Player/Crouch");
            sprintAction = actions.FindAction("Player/Sprint");
            if (toggleAction == null) return;
            toggleAction.performed += OnToggle;
            toggleAction.Enable();
        }

        void OnDisable()
        {
            if (toggleAction != null) toggleAction.performed -= OnToggle;
            if (free != null) Exit();
        }

        void OnToggle(InputAction.CallbackContext _)
        {
            if (free == null) Enter(); else Exit();
        }

        void Enter()
        {
            real = FindFirstObjectByType<PlayerCamera>();
            if (real == null || !real.HasTarget || real.Camera == null) return;
            if (moveAction == null || lookAction == null || upAction == null || downAction == null || sprintAction == null) return;
            realCam = real.Camera;
            realMask = realCam.cullingMask;
            lights = realCam.GetComponent<DistantLights>();

            moveAction.Enable(); lookAction.Enable(); upAction.Enable(); downAction.Enable(); sprintAction.Enable();

            // The body stays where it is, the real camera stops following it and draws nothing.
            real.Frozen = true;
            body = PlayerNetwork.Local != null ? PlayerNetwork.Local.GetComponent<ThirdPersonPlayer>() : null;
            if (body != null) { bodyWasLocked = body.MovementLocked; body.MovementLocked = true; }

            Transform rt = realCam.transform;
            var go = new GameObject("DebugFreeCam");
            go.transform.SetPositionAndRotation(rt.position - rt.forward * 3f + Vector3.up * 0.5f, rt.rotation);
            free = go.AddComponent<Camera>();
            free.CopyFrom(realCam);
            free.cullingMask = realMask;
            free.layerCullDistances = new float[32];   // the real camera's rings are done by hand
            free.layerCullSpherical = false;
            free.depth = realCam.depth + 1f;
            free.targetTexture = null;
            var data = go.AddComponent<UniversalAdditionalCameraData>();
            if (realCam.TryGetComponent(out UniversalAdditionalCameraData src))
            {
                data.renderPostProcessing = src.renderPostProcessing;
                data.antialiasing = src.antialiasing;
                data.renderShadows = src.renderShadows;
                data.volumeLayerMask = src.volumeLayerMask;
            }
            realCam.cullingMask = 0;

            Vector3 angles = rt.eulerAngles;
            yaw = angles.y;
            pitch = angles.x > 180f ? angles.x - 360f : angles.x;

            groundY = Physics.Raycast(rt.position, Vector3.down, out RaycastHit hit, 5f, ~0, QueryTriggerInteraction.Ignore)
                ? hit.point.y : rt.position.y - 1.6f;

            interiorLayer = LayerMask.NameToLayer(TownKit.InteriorLayer);
            nextRefresh = 0f; nextInterior = 0f;
        }

        void Exit()
        {
            if (realCam != null) realCam.cullingMask = realMask;
            if (real != null) real.Frozen = false;
            if (body != null) body.MovementLocked = bodyWasLocked;
            foreach (var r in interior) if (r != null) r.forceRenderingOff = false;
            interior.Clear();
            if (free != null) Destroy(free.gameObject);
            free = null; body = null;
        }

        void Update()
        {
            if (free == null) return;
            if (real == null || realCam == null || !real.HasTarget) { Exit(); return; }

            float dt = Time.unscaledDeltaTime;
            Vector2 delta = lookAction.ReadValue<Vector2>();
            if (lookAction.activeControl != null && lookAction.activeControl.device is Pointer)
                delta = Cursor.lockState != CursorLockMode.Locked ? Vector2.zero : delta * MouseSensitivity;
            else delta *= StickSensitivity * dt;
            yaw += delta.x;
            pitch = Mathf.Clamp(pitch - delta.y, -89f, 89f);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);

            Vector2 move = moveAction.ReadValue<Vector2>();
            float vertical = (upAction.IsPressed() ? 1f : 0f) - (downAction.IsPressed() ? 1f : 0f);
            Vector3 dir = rot * new Vector3(move.x, 0f, move.y) + Vector3.up * vertical;
            float speed = Speed * (sprintAction.IsPressed() ? FastFactor : 1f);
            free.transform.SetPositionAndRotation(free.transform.position + dir * (speed * dt), rot);
        }

        void LateUpdate()
        {
            if (free == null || realCam == null) return;

            // Culls as the real camera does: everything outside its frustum is skipped.
            free.cullingMatrix = realCam.projectionMatrix * realCam.worldToCameraMatrix;

            if (interiorLayer < 0 || Time.unscaledTime < nextInterior) return;
            nextInterior = Time.unscaledTime + InteriorInterval;
            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + RefreshInterval;
                foreach (var r in interior) if (r != null) r.forceRenderingOff = false;
                interior.Clear();
                foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                    if (r.gameObject.layer == interiorLayer) interior.Add(r);
            }

            Vector3 origin = realCam.transform.position;
            float limit = real.InteriorDrawDistance;
            limit *= limit;
            foreach (var r in interior)
                if (r != null) r.forceRenderingOff = (r.transform.position - origin).sqrMagnitude > limit;
        }

        // ---- overlay: the real camera's frustum and distance rings, over the free picture ----

        static readonly Color FrustumColor = new(0.3f, 1f, 0.4f, 0.9f);
        static readonly Color InteriorColor = new(1f, 0.55f, 0.1f, 0.9f);
        static readonly Color LightsColor = new(1f, 0.95f, 0.2f, 0.9f);

        void OnGUI()
        {
            if (free == null || realCam == null || Event.current.type != EventType.Repaint) return;

            DrawFrustum();
            Vector3 centre = realCam.transform.position;
            DrawRing(centre, real.InteriorDrawDistance, InteriorColor);
            if (lights != null) DrawRing(centre, lights.DrawDistance, LightsColor);

            float s = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            var area = new Rect(Screen.width / s / 2f - 230, 10, 460, 24);
            GUI.Label(area, "FREE CAM (F8 back): WASD, Jump/Crouch up/down, Sprint fast", GUI.skin.box);
            GUI.contentColor = FrustumColor; GUI.Label(new Rect(area.x, 38, 460, 20), "green: frustum of the real camera (far plane)");
            GUI.contentColor = InteriorColor; GUI.Label(new Rect(area.x, 56, 460, 20), $"orange: interiors drawn within {real.InteriorDrawDistance:0} m");
            if (lights != null)
            {
                GUI.contentColor = LightsColor; GUI.Label(new Rect(area.x, 74, 460, 20), $"yellow: point lights on within {lights.DrawDistance:0} m");
            }
            GUI.contentColor = Color.white;
            GUI.matrix = Matrix4x4.identity;
        }

        void DrawFrustum()
        {
            float far = realCam.farClipPlane;
            Vector3 eye = realCam.transform.position;
            Vector3 a = realCam.ViewportToWorldPoint(new Vector3(0f, 0f, far));
            Vector3 b = realCam.ViewportToWorldPoint(new Vector3(1f, 0f, far));
            Vector3 c = realCam.ViewportToWorldPoint(new Vector3(1f, 1f, far));
            Vector3 d = realCam.ViewportToWorldPoint(new Vector3(0f, 1f, far));
            Line(eye, a, FrustumColor); Line(eye, b, FrustumColor);
            Line(eye, c, FrustumColor); Line(eye, d, FrustumColor);
            Line(a, b, FrustumColor); Line(b, c, FrustumColor);
            Line(c, d, FrustumColor); Line(d, a, FrustumColor);
        }

        void DrawRing(Vector3 centre, float radius, Color color)
        {
            Vector3 prev = new Vector3(centre.x + radius, groundY + 0.05f, centre.z);
            for (int i = 1; i <= RingSegments; i++)
            {
                float a = i * Mathf.PI * 2f / RingSegments;
                var p = new Vector3(centre.x + Mathf.Cos(a) * radius, groundY + 0.05f, centre.z + Mathf.Sin(a) * radius);
                Line(prev, p, color);
                prev = p;
            }
        }

        // A world-space segment as a thin rotated rect (IMGUI draws the same in every render pipeline).
        void Line(Vector3 from, Vector3 to, Color color)
        {
            Vector3 sa = free.WorldToScreenPoint(from), sb = free.WorldToScreenPoint(to);
            if (sa.z <= 0.05f || sb.z <= 0.05f) return;
            var p = new Vector2(sa.x, Screen.height - sa.y);
            var q = new Vector2(sb.x, Screen.height - sb.y);
            Vector2 delta = q - p;
            float length = delta.magnitude;
            if (length < 0.5f || length > 20000f) return;

            Matrix4x4 saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, p);
            GUI.color = color;
            GUI.DrawTexture(new Rect(p.x, p.y - 1f, length, 2f), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.matrix = saved;
        }
    }
}
