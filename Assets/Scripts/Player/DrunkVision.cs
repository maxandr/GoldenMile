using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GoldenMile.Player
{
    /// <summary>
    /// How a drunk person sees: a global post-processing Volume over the scene's own one, whose
    /// weight follows the local player's intoxication (0 = sober, nothing changes; 1 = fully drunk,
    /// every effect at full strength). Colours split at the edges (chromatic aberration), the
    /// distance goes blurry (Gaussian depth of field), lights glare (bloom), the edges darken and the
    /// hue drifts. The image swims and, very drunk, splits in two in <see cref="DrunkScreenPass"/>,
    /// a full-screen pass enqueued on game cameras: it never samples outside the frame, unlike URP's
    /// Lens Distortion and Motion Blur, which smeared the screen edges and are not used.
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
        ChromaticAberration chroma;
        DepthOfField dof;
        Bloom bloom;
        Vignette vignette;
        ColorAdjustments color;

        PlayerVitals vitals;
        float drunk;
        bool cheatOff;
        float cheatLabelUntil;

        /// <summary>Current strength of the effect, 0..1 (shown as 0..100%).</summary>
        public float Strength => drunk;

        /// <summary>The running instance (it creates itself on start); null before that.</summary>
        public static DrunkVision Instance { get; private set; }

        // What the screen pass shows this frame (all zero when sober), for screen-space UI that
        // should swim and double like the 3D view: see WarpScreenPoint.
        float shownWarp, shownDoubleAmount;
        Vector2 shownDoubleOffset;

        /// <summary>0 = one image, 1 = only the two double-vision copies (this frame).</summary>
        public float DoubleAmount => shownDoubleAmount;

        /// <summary>
        /// Where a point of an undistorted screen (GUI pixels, y down) appears in the drunk view,
        /// the inverse of the DrunkScreen shader's mapping. <paramref name="copy"/> is 0 for the
        /// centre image, -1 / +1 for the two double-vision copies. UI drawn on top of the frame uses
        /// it to swim, breathe and double exactly like the world under it.
        /// </summary>
        public Vector2 WarpScreenPoint(Vector2 guiPoint, int copy)
        {
            if (shownWarp <= 0f && shownDoubleAmount <= 0f) return guiPoint;
            float w = Screen.width, h = Screen.height;
            // GUI pixels to texture UV (y up), the shader's space.
            var p = new Vector2(guiPoint.x / w, 1f - guiPoint.y / h);
            // The copy shifted by -offset shows what is at p + offset, and the other way round.
            p -= copy * shownDoubleOffset;

            float t = swimTime;
            float shift = Mathf.Max(Mathf.Abs(shownDoubleOffset.x), Mathf.Abs(shownDoubleOffset.y));
            float zoom = (0.5f - shift) / (0.5f + shownWarp);
            zoom *= 1f - 0.6f * shownWarp * (1f + Mathf.Sin(t * 0.9f));
            var warped = new Vector2(0.5f, 0.5f) + (p - new Vector2(0.5f, 0.5f)) / zoom;

            var sway = new Vector2(Mathf.Sin(t * 0.53f), Mathf.Sin(t * 0.71f + 1f)) * 0.6f;
            // The wave depends on the output position; evaluating it at the warped point is close enough.
            var wave = new Vector2(Mathf.Sin(warped.y * 5f + t * 1.3f), Mathf.Sin(warped.x * 4f + t * 1.1f)) * 0.4f;
            var uv = warped - shownWarp * (sway + wave);
            return new Vector2(uv.x * w, (1f - uv.y) * h);
        }

        /// <summary>The on-screen scale of UI under the drunk view's zoom (1 when sober).</summary>
        public float ScreenScale
        {
            get
            {
                if (shownWarp <= 0f && shownDoubleAmount <= 0f) return 1f;
                float shift = Mathf.Max(Mathf.Abs(shownDoubleOffset.x), Mathf.Abs(shownDoubleOffset.y));
                float zoom = (0.5f - shift) / (0.5f + shownWarp);
                zoom *= 1f - 0.6f * shownWarp * (1f + Mathf.Sin(swimTime * 0.9f));
                return 1f / zoom;
            }
        }

        const float MaxWarp = 0.025f;          // UV the swimming image moves at full strength
        // Double vision: only when very drunk, from DoubleFrom to DoubleFull of the smoothed intoxication.
        const float DoubleFrom = 0.55f, DoubleFull = 0.9f;
        const float DoubleMaxShift = 0.022f;   // UV each copy moves from the centre at full strength

        Material screenMaterial;
        DrunkScreenPass screenPass;
        float swimTime;                        // animation clock, runs faster the drunker

        InputAction toggleAction;   // Cheats/ToggleDrunkVision (G) of the project-wide actions

        void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += EnqueueScreenPass;
            toggleAction = InputSystem.actions?.FindAction("Cheats/ToggleDrunkVision");
            if (toggleAction == null) return;
            toggleAction.performed += OnToggle;
            toggleAction.Enable();
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= EnqueueScreenPass;
            if (toggleAction != null) toggleAction.performed -= OnToggle;
        }

        void OnToggle(InputAction.CallbackContext _)
        {
            cheatOff = !cheatOff;
            cheatLabelUntil = Time.unscaledTime + 2f;
        }

        void EnqueueScreenPass(ScriptableRenderContext context, Camera cam)
        {
            if (screenPass == null || drunk <= 0.001f || cam.cameraType != CameraType.Game) return;
            if (!cam.TryGetComponent(out UniversalAdditionalCameraData data) || data.scriptableRenderer == null) return;
            data.scriptableRenderer.EnqueuePass(screenPass);
        }

        void Awake()
        {
            Instance = this;
            var shader = Resources.Load<Shader>("DrunkScreen");
            if (shader != null && shader.isSupported)
            {
                screenMaterial = CoreUtils.CreateEngineMaterial(shader);
                screenPass = new DrunkScreenPass(screenMaterial);
            }
            else Debug.LogWarning("DrunkVision: shader Resources/DrunkScreen is missing, no swimming or double vision.");

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "DrunkVision";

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

            volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = Priority;
            volume.sharedProfile = profile;
            volume.weight = 0f;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (profile != null) Destroy(profile);
            CoreUtils.Destroy(screenMaterial);
        }

        void Update()
        {
            float target = 0f;
            if (!cheatOff && FindVitals()) target = vitals.Intoxication;
            drunk = Mathf.MoveTowards(drunk, target, Time.unscaledDeltaTime / BlendTime);

            volume.weight = drunk;
            volume.enabled = drunk > 0.001f;
            if (!volume.enabled)
            {
                shownWarp = shownDoubleAmount = 0f;
                shownDoubleOffset = Vector2.zero;
                return;
            }
            swimTime += Time.deltaTime * Mathf.Lerp(0.7f, 1.5f, drunk);
            Animate(swimTime);
            AnimateScreen(swimTime);
        }

        /// <summary>
        /// The two images drift apart and now and then almost come together, as if the eyes keep
        /// trying to focus; a little vertical slip makes it look less like a clean stereo split.
        /// </summary>
        void AnimateScreen(float t)
        {
            if (screenPass == null) return;
            float x = Mathf.Clamp01((drunk - DoubleFrom) / (DoubleFull - DoubleFrom));
            float doubleAmount = x * x * (3f - 2f * x);

            float apart = Mathf.Clamp01(0.6f + 0.35f * Mathf.Sin(t * 0.8f) + 0.2f * Mathf.Sin(t * 2.3f + 0.5f));
            float shift = DoubleMaxShift * doubleAmount * apart;
            var offset = new Vector2(shift, shift * 0.25f * Mathf.Sin(t * 0.57f));
            screenPass.Set(MaxWarp * drunk, t, offset, doubleAmount);
            shownWarp = MaxWarp * drunk;
            shownDoubleOffset = offset;
            shownDoubleAmount = doubleAmount;
        }

        bool FindVitals()
        {
            var local = PlayerNetwork.Local;
            if (local == null) { vitals = null; return false; }
            if (vitals == null || vitals.gameObject != local.gameObject) vitals = local.GetComponent<PlayerVitals>();
            return vitals != null;
        }

        /// <summary>Slow sines at unrelated frequencies for the Volume effects, so nothing repeats visibly.</summary>
        void Animate(float a)
        {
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
