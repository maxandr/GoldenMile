using UnityEngine;
using UnityEngine.Rendering;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// The worker of <see cref="CrtEffect"/>, added (hidden) to a character root. One number drives everything:
    /// <c>progress</c> 0 = the character as it was, 1 = gone. It moves towards 0 or 1 at 1/duration per second, so
    /// a Vanish and an Appear called on top of each other simply reverse from where the picture is.
    /// 0..0.45 the body squashes to a line (and goes white); 0.45..0.75 the line shrinks to a dot; 0.75..1 the dot
    /// fades. When back at 0 the original state is restored and the component removes itself.
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(1000)]
    internal sealed class CrtEffectRunner : MonoBehaviour
    {
        const float SquashEnd = 0.45f, LineEnd = 0.75f;
        const float LineHeight = 0.02f, LineWidth = 1.25f;
        const float FlashAt = 0.55f;   // tint beyond this swaps to the unlit white material
        const float DotSize = 0.2f;

        Transform model;
        Renderer[] renderers;
        bool[] wasEnabled;
        Material[][] originalMaterials;
        bool[] flashed;
        Vector3 originalScale, originalPosition;
        Quaternion originalRotation;
        Vector3 centerInModel;   // body mid-point in the model's local space (original scale)
        Vector3 centerInRoot;    // the same in the root's local space (where the dot sits)
        bool captured;

        float progress, target;
        float speed = 1f / CrtEffect.Duration;
        bool hidden;

        GameObject dot;
        Transform dotTransform;
        MeshRenderer dotRenderer;
        Light dotLight;
        MaterialPropertyBlock dotBlock;
        MaterialPropertyBlock tintBlock;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        static Material flashMaterial, dotMaterial;
        static Texture2D glow;

        /// <summary>Starts (or reverses) the transition; <paramref name="vanish"/> false = appear.</summary>
        public void Go(bool vanish, float duration, bool silent = false)
        {
            hideFlags |= HideFlags.HideInInspector;
            if (!captured) Capture(vanish ? 0f : 1f);
            float to = vanish ? 1f : 0f;
            if (Mathf.Approximately(target, to)) return; // already going / gone / back that way
            target = to;
            hidden = false;
            speed = duration > 0.01f ? 1f / duration : 1000f;
            if (!silent) PlaySound(vanish);
            enabled = true;
        }

        // ---------------------------------------------------------------- capture / restore

        void Capture(float startProgress)
        {
            captured = true;
            var animator = GetComponentInChildren<Animator>();
            model = animator != null ? animator.transform : null;

            var all = GetComponentsInChildren<Renderer>(true);
            int n = 0;
            foreach (var r in all) if (r is MeshRenderer || r is SkinnedMeshRenderer) n++;
            renderers = new Renderer[n];
            n = 0;
            foreach (var r in all) if (r is MeshRenderer || r is SkinnedMeshRenderer) renderers[n++] = r;
            wasEnabled = new bool[n];
            originalMaterials = new Material[n][];
            flashed = new bool[n];

            Bounds bounds = default;
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                wasEnabled[i] = renderers[i].enabled;
                originalMaterials[i] = renderers[i].sharedMaterials;
                if (!wasEnabled[i]) continue;
                if (!any) { bounds = renderers[i].bounds; any = true; }
                else bounds.Encapsulate(renderers[i].bounds);
            }
            Vector3 centerWorld = any ? bounds.center : transform.position + Vector3.up;
            if (model != null)
            {
                originalScale = model.localScale;
                originalPosition = model.localPosition;
                originalRotation = model.localRotation;
                centerInModel = model.InverseTransformPoint(centerWorld);
            }
            centerInRoot = transform.InverseTransformPoint(centerWorld);
            progress = target = startProgress;
            hidden = startProgress >= 1f;
        }

        void Restore()
        {
            if (model != null)
            {
                model.localScale = originalScale;
                model.localPosition = originalPosition;
            }
            if (renderers != null)
            {
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r == null) continue;
                    r.SetPropertyBlock(null);
                    if (flashed[i] && originalMaterials[i] != null) r.sharedMaterials = originalMaterials[i];
                    flashed[i] = false;
                    r.enabled = wasEnabled[i];
                }
            }
            DestroyDot();
        }

        void OnDestroy()
        {
            // Destroyed mid-effect (or removed after finishing): leave nothing behind.
            if (captured) Restore();
        }

        // ---------------------------------------------------------------- update

        void LateUpdate()
        {
            if (!captured) { enabled = false; return; }
            if (!Mathf.Approximately(progress, target))
            {
                progress = Mathf.MoveTowards(progress, target, speed * Time.deltaTime);
                Apply(progress);
                if (Mathf.Approximately(progress, target)) Settle();
            }
            else if (hidden)
            {
                // Hidden: keep it so even if another script switches renderers on.
                for (int i = 0; i < renderers.Length; i++)
                    if (renderers[i] != null && renderers[i].enabled) renderers[i].enabled = false;
            }
        }

        void Settle()
        {
            if (target <= 0f)
            {
                // Back: original state restored; the idle runner stays on the root for the next time.
                Restore();
                captured = false;
                enabled = false;
                return;
            }
            // Gone: the model is back at its own scale but invisible, so nothing else sees a squashed rig.
            hidden = true;
            if (model != null)
            {
                model.localScale = originalScale;
                model.localPosition = originalPosition;
            }
            DestroyDot();
        }

        void Apply(float p)
        {
            float squash = 1f, width = 1f, tint = 0f, dotAlpha = 0f, dotSize = 0f;
            bool visible = true;
            if (p <= SquashEnd)
            {
                float t = Smooth(p / SquashEnd);
                squash = Mathf.Lerp(1f, LineHeight, t);
                width = Mathf.Lerp(1f, LineWidth, t);
                tint = Mathf.Clamp01(p / SquashEnd * 1.1f);
            }
            else if (p <= LineEnd)
            {
                float u = (p - SquashEnd) / (LineEnd - SquashEnd);
                squash = LineHeight;
                width = Mathf.Lerp(LineWidth, 0f, Smooth(u));
                tint = 1f;
                dotAlpha = 1f;
                dotSize = Mathf.Lerp(0.15f, 1f, u) * DotSize;
            }
            else
            {
                float u = (p - LineEnd) / (1f - LineEnd);
                visible = false;
                tint = 1f;
                dotAlpha = 1f - u * u;
                dotSize = Mathf.Lerp(1f, 0.45f, u) * DotSize;
            }

            // Thin horizontal flicker, like scanlines on a dying tube.
            float flicker = 1f + 0.18f * Mathf.Sin(p * 140f) * tint;

            if (model != null)
            {
                Vector3 s = new Vector3(Mathf.Max(width, 0.0001f), Mathf.Max(squash, 0.0001f), Mathf.Max(width, 0.0001f));
                model.localScale = Vector3.Scale(originalScale, s);
                // Keep the body's mid-height where it was: the centre moves by (1 - s) of its offset from the pivot.
                Vector3 offset = Vector3.Scale(Vector3.Scale(centerInModel, originalScale), Vector3.one - s);
                model.localPosition = originalPosition + originalRotation * offset;
            }

            ApplyTint(tint, flicker, visible);
            ApplyDot(dotAlpha, dotSize, flicker);
        }

        void ApplyTint(float tint, float flicker, bool visible)
        {
            tintBlock ??= new MaterialPropertyBlock();
            bool flash = tint >= FlashAt;
            float bright = 1f + 3f * Mathf.Clamp01(tint / FlashAt);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                if (!wasEnabled[i] || !visible) { r.enabled = false; continue; }
                r.enabled = true;

                if (tint <= 0f)
                {
                    r.SetPropertyBlock(null);
                }
                else if (!flash)
                {
                    // Over-exposed, washed towards white (the Lit shader's own colour and emission slots).
                    tintBlock.Clear();
                    var c = new Color(bright, bright, bright, 1f);
                    tintBlock.SetColor(BaseColorId, c);
                    tintBlock.SetColor(ColorId, c);
                    tintBlock.SetColor(EmissionId, c * tint);
                    r.SetPropertyBlock(tintBlock);
                }
                else
                {
                    // A pure white, unlit glow (beyond 1 so it blooms).
                    if (!flashed[i])
                    {
                        var mats = new Material[originalMaterials[i].Length];
                        var flashMat = FlashMaterial();
                        for (int m = 0; m < mats.Length; m++) mats[m] = flashMat;
                        r.sharedMaterials = mats;
                        flashed[i] = true;
                    }
                    tintBlock.Clear();
                    float k = 4f * flicker;
                    tintBlock.SetColor(BaseColorId, new Color(k, k, k, 1f));
                    r.SetPropertyBlock(tintBlock);
                }

                if (!flash && flashed[i])
                {
                    r.sharedMaterials = originalMaterials[i];
                    flashed[i] = false;
                }
            }
        }

        // ---------------------------------------------------------------- the dot

        void ApplyDot(float alpha, float size, float flicker)
        {
            if (alpha <= 0.001f)
            {
                if (dot != null && dot.activeSelf) dot.SetActive(false);
                return;
            }
            if (dot == null) CreateDot();
            if (!dot.activeSelf) dot.SetActive(true);

            Vector3 pos = transform.TransformPoint(centerInRoot);
            Camera cam = Camera.main;
            Quaternion rot = dotTransform.rotation;
            if (cam != null)
            {
                Vector3 toCam = cam.transform.position - pos;
                if (toCam.sqrMagnitude > 1e-6f) rot = Quaternion.LookRotation(-toCam.normalized, cam.transform.up);
            }
            dotTransform.SetPositionAndRotation(pos, rot);
            // Distance-compensated a little, so the dot stays a dot from across the street.
            float distance = cam != null ? Vector3.Distance(cam.transform.position, pos) : 5f;
            float s = size * Mathf.Clamp(0.6f + distance * 0.12f, 1f, 4f);
            dotTransform.localScale = new Vector3(s, s, 1f);

            dotBlock ??= new MaterialPropertyBlock();
            dotBlock.SetColor(BaseColorId, new Color(0.85f, 0.95f, 1f, 1f) * (alpha * flicker * 3f));
            dotRenderer.SetPropertyBlock(dotBlock);
            dotLight.intensity = 3f * alpha;
        }

        void CreateDot()
        {
            dot = new GameObject("CrtDot") { hideFlags = HideFlags.DontSave };
            dotTransform = dot.transform;
            dot.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            dotRenderer = dot.AddComponent<MeshRenderer>();
            dotRenderer.sharedMaterial = DotMaterial();
            dotRenderer.shadowCastingMode = ShadowCastingMode.Off;
            dotRenderer.receiveShadows = false;
            dotLight = dot.AddComponent<Light>();
            dotLight.type = LightType.Point;
            dotLight.color = new Color(0.8f, 0.92f, 1f);
            dotLight.range = 4f;
            dotLight.shadows = LightShadows.None;
        }

        void DestroyDot()
        {
            if (dot != null) Destroy(dot);
            dot = null;
        }

        // ---------------------------------------------------------------- sound

        void PlaySound(bool vanish)
        {
            var bank = SoundBank.Instance;
            var clip = bank != null ? (vanish ? bank.crtSwitchOff : bank.crtSwitchOn) : null;
            if (clip == null) return;
            Vector3 at = captured ? transform.TransformPoint(centerInRoot) : transform.position;
            AudioSource.PlayClipAtPoint(clip, at, 0.8f);
        }

        // ---------------------------------------------------------------- shared assets

        static float Smooth(float t) => t * t * (3f - 2f * t);

        static Material FlashMaterial()
        {
            if (flashMaterial != null) return flashMaterial;
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            flashMaterial = new Material(shader) { name = "CrtFlash", hideFlags = HideFlags.DontSave };
            flashMaterial.SetColor(BaseColorId, Color.white);
            return flashMaterial;
        }

        static Material DotMaterial()
        {
            if (dotMaterial != null) return dotMaterial;
            if (glow == null)
            {
                const int Size = 64;
                glow = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                var px = new Color32[Size * Size];
                for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float dx = (x + 0.5f) / Size * 2f - 1f, dy = (y + 0.5f) / Size * 2f - 1f;
                    float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    float a = Mathf.Pow(1f - d, 2.2f);       // a hot core with a soft halo
                    byte v = (byte)(Mathf.Clamp01(a) * 255f);
                    px[y * Size + x] = new Color32(v, v, v, v);
                }
                glow.SetPixels32(px);
                glow.Apply(false, true);
            }
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            dotMaterial = new Material(shader) { name = "CrtDot", hideFlags = HideFlags.DontSave };
            dotMaterial.SetTexture("_BaseMap", glow);
            dotMaterial.SetColor(BaseColorId, Color.white);
            dotMaterial.SetFloat("_Surface", 1f);
            dotMaterial.SetFloat("_Blend", 2f);
            dotMaterial.SetFloat("_Cull", 0f);
            dotMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            dotMaterial.SetFloat("_DstBlend", (float)BlendMode.One);
            dotMaterial.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            dotMaterial.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            dotMaterial.SetFloat("_ZWrite", 0f);
            dotMaterial.SetOverrideTag("RenderType", "Transparent");
            dotMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            dotMaterial.renderQueue = (int)RenderQueue.Transparent;
            return dotMaterial;
        }
    }
}
