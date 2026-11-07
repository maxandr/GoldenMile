using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GoldenMile.Player
{
    /// <summary>
    /// How a drunk person sees: a global post-processing Volume over the scene's own one, whose
    /// weight follows the local player's intoxication (0 = sober, nothing changes; 1 = fully drunk,
    /// every effect at full strength). The image sways and swims (animated lens distortion),
    /// colours split at the edges (chromatic aberration), the distance goes blurry (Gaussian depth
    /// of field), lights glare (bloom), the edges darken and the hue drifts. Very drunk, the eyes
    /// see double (<see cref="DoubleVisionPass"/>, a full-screen pass enqueued on game cameras).
    /// Purely local: each client only sees its own player's state. G (cheat) turns it off and on.
    /// Creates itself on start, so no scene needs to contain it.
    /// </summary>
    public class DrunkVision : MonoBehaviour
    {
        const float BlendTime = 2f;       // seconds from sober to fully drunk view (and back)
        const float Priority = 100f;      // above the scene's Global Volume

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject(nameof(DrunkVision)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<DrunkVision>();
        }

        Volume volume;
        VolumeProfile profile;
        LensDistortion lens;
        ChromaticAberration chroma;
        DepthOfField dof;
        Bloom bloom;
        Vignette vignette;
        ColorAdjustments color;
        MotionBlur motion;

        PlayerVitals vitals;
        float drunk;
        bool cheatOff;
        float cheatLabelUntil;

        /// <summary>Current strength of the effect, 0..1 (shown as 0..100%).</summary>
        public float Strength => drunk;

        // Double vision: only when very drunk, from DoubleFrom to DoubleFull of the smoothed intoxication.
        const float DoubleFrom = 0.55f, DoubleFull = 0.9f;
        const float DoubleMaxShift = 0.022f;   // UV each copy moves from the centre at full strength

        Material doubleMaterial;
        DoubleVisionPass doublePass;
        float doubleAmount;

        InputAction toggleAction;   // Cheats/ToggleDrunkVision (G) of the project-wide actions

        void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += EnqueueDoubleVision;
            toggleAction = InputSystem.actions?.FindAction("Cheats/ToggleDrunkVision");
            if (toggleAction == null) return;
            toggleAction.performed += OnToggle;
            toggleAction.Enable();
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= EnqueueDoubleVision;
            if (toggleAction != null) toggleAction.performed -= OnToggle;
        }

        void OnToggle(InputAction.CallbackContext _)
        {
            cheatOff = !cheatOff;
            cheatLabelUntil = Time.unscaledTime + 2f;
        }

        void EnqueueDoubleVision(ScriptableRenderContext context, Camera cam)
        {
            if (doublePass == null || doubleAmount <= 0.001f || cam.cameraType != CameraType.Game) return;
            if (!cam.TryGetComponent(out UniversalAdditionalCameraData data) || data.scriptableRenderer == null) return;
            data.scriptableRenderer.EnqueuePass(doublePass);
        }

        void Awake()
        {
            var shader = Resources.Load<Shader>("DrunkDoubleVision");
            if (shader != null && shader.isSupported)
            {
                doubleMaterial = CoreUtils.CreateEngineMaterial(shader);
                doublePass = new DoubleVisionPass(doubleMaterial);
            }
            else Debug.LogWarning("DrunkVision: shader Resources/DrunkDoubleVision is missing, no double vision.");

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "DrunkVision";

            lens = profile.Add<LensDistortion>(true);
            lens.scale.Override(0.88f);   // crops a little so the warped edges never show the border

            chroma = profile.Add<ChromaticAberration>(true);

            dof = profile.Add<DepthOfField>(true);
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(1.5f);
            dof.gaussianEnd.Override(14f);
            dof.gaussianMaxRadius.Override(1.5f);
            dof.highQualitySampling.Override(true);

            bloom = profile.Add<Bloom>(true);
            bloom.intensity.Override(2.6f);
            bloom.scatter.Override(0.8f);

            vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.3f);    // barely above the scene's 0.28
            vignette.smoothness.Override(0.6f);

            color = profile.Add<ColorAdjustments>(true);
            color.saturation.Override(30f);

            motion = profile.Add<MotionBlur>(true);
            motion.intensity.Override(0.6f);

            volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = Priority;
            volume.sharedProfile = profile;
            volume.weight = 0f;
        }

        void OnDestroy()
        {
            if (profile != null) Destroy(profile);
            CoreUtils.Destroy(doubleMaterial);
        }

        void Update()
        {
            float target = 0f;
            if (!cheatOff && FindVitals()) target = vitals.Intoxication;
            drunk = Mathf.MoveTowards(drunk, target, Time.unscaledDeltaTime / BlendTime);

            volume.weight = drunk;
            volume.enabled = drunk > 0.001f;
            if (volume.enabled) Animate(Time.time);
            AnimateDoubleVision(Time.time);
        }

        /// <summary>
        /// The two images drift apart and now and then almost come together, as if the eyes keep
        /// trying to focus; a little vertical slip makes it look less like a clean stereo split.
        /// </summary>
        void AnimateDoubleVision(float t)
        {
            float x = Mathf.Clamp01((drunk - DoubleFrom) / (DoubleFull - DoubleFrom));
            doubleAmount = x * x * (3f - 2f * x);
            if (doublePass == null || doubleAmount <= 0.001f) return;

            float apart = Mathf.Clamp01(0.6f + 0.35f * Mathf.Sin(t * 0.8f) + 0.2f * Mathf.Sin(t * 2.3f + 0.5f));
            float shift = DoubleMaxShift * doubleAmount * apart;
            var offset = new Vector2(shift, shift * 0.25f * Mathf.Sin(t * 0.57f));
            doublePass.Set(offset, doubleAmount);
        }

        bool FindVitals()
        {
            var local = PlayerNetwork.Local;
            if (local == null) { vitals = null; return false; }
            if (vitals == null || vitals.gameObject != local.gameObject) vitals = local.GetComponent<PlayerVitals>();
            return vitals != null;
        }

        /// <summary>
        /// The sway: a few slow sines at unrelated frequencies, so it never repeats visibly.
        /// It gets faster as well as stronger the drunker the player is.
        /// </summary>
        void Animate(float t)
        {
            float speed = Mathf.Lerp(0.7f, 1.5f, drunk);
            float a = t * speed;

            lens.intensity.Override(0.3f + 0.35f * Mathf.Sin(a * 0.9f));
            lens.xMultiplier.Override(0.6f + 0.4f * Mathf.Sin(a * 0.53f));
            lens.yMultiplier.Override(0.6f + 0.4f * Mathf.Cos(a * 0.71f));
            lens.center.Override(new Vector2(0.5f + 0.09f * Mathf.Sin(a * 0.37f), 0.5f + 0.06f * Mathf.Sin(a * 0.61f + 1f)));

            chroma.intensity.Override(0.6f + 0.4f * Mathf.Sin(a * 1.7f));
            color.hueShift.Override(10f * Mathf.Sin(a * 0.23f));
            vignette.center.Override(new Vector2(0.5f + 0.03f * Mathf.Sin(a * 0.41f), 0.5f));
        }

        void OnGUI()
        {
            if (Time.unscaledTime > cheatLabelUntil) return;
            float s = Mathf.Max(1f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            string text = cheatOff ? "Drunk vision: OFF (G)" : $"Drunk vision: ON (G), {Mathf.RoundToInt(vitals != null ? vitals.Intoxication * 100f : 0f)}%";
            GUI.Label(new Rect(Screen.width / s / 2f - 110, 10, 220, 24), text, GUI.skin.box);
        }
    }
}
