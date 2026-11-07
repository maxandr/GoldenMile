using GoldenMile.Networking;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Solo game only: the mouse wheel speeds game time up or slows it down (Time.timeScale),
    /// a click on the wheel resets it to 1. Outside a solo game time always runs at 1, since
    /// in an online game every client has to run at the same speed.
    /// Creates itself on start, so no scene needs to contain it.
    /// </summary>
    public class SoloTimeScale : MonoBehaviour
    {
        const float Step = 1.25f;      // per wheel notch
        const float Min = 0.05f, Max = 10f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject(nameof(SoloTimeScale)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<SoloTimeScale>();
        }

        // Cheats/TimeScale (mouse wheel) and Cheats/TimeScaleReset (wheel click), project-wide actions.
        InputAction scaleAction, resetAction;

        void OnEnable()
        {
            scaleAction = InputSystem.actions?.FindAction("Cheats/TimeScale");
            resetAction = InputSystem.actions?.FindAction("Cheats/TimeScaleReset");
            if (scaleAction != null) { scaleAction.performed += OnScroll; scaleAction.Enable(); }
            if (resetAction != null) { resetAction.performed += OnReset; resetAction.Enable(); }
        }

        void OnDisable()
        {
            if (scaleAction != null) scaleAction.performed -= OnScroll;
            if (resetAction != null) resetAction.performed -= OnReset;
        }

        // Online every client has to run at the same speed: keep 1 if a game stops being solo.
        void Update()
        {
            if (!Connection.Service.IsSolo && Time.timeScale != 1f) Time.timeScale = 1f;
        }

        void OnReset(InputAction.CallbackContext _)
        {
            if (Connection.Service.IsSolo) Time.timeScale = 1f;
        }

        void OnScroll(InputAction.CallbackContext ctx)
        {
            if (!Connection.Service.IsSolo) return;
            // Only the sign: wheel values per notch differ between platforms.
            float scroll = ctx.ReadValue<float>();
            if (scroll == 0f) return;
            float scale = Time.timeScale * (scroll > 0f ? Step : 1f / Step);
            // Snap back to exactly 1 when passing it, so the wheel can find normal speed again.
            if (Mathf.Abs(scale - 1f) < 0.01f) scale = 1f;
            Time.timeScale = Mathf.Clamp(scale, Min, Max);
        }

        void OnGUI()
        {
            if (!Connection.Service.IsSolo || Time.timeScale == 1f) return;
            float s = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            GUI.Label(new Rect(Screen.width / s - 130, 10, 120, 24), $"Time x{Time.timeScale:0.##}", GUI.skin.box);
        }

        void OnDestroy() => Time.timeScale = 1f;
    }
}
