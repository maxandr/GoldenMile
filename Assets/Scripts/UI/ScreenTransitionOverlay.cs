using GoldenMile.Player;
using UnityEngine;

namespace GoldenMile.UI
{
    /// <summary>
    /// Temporary fullscreen old-TV transition (IMGUI) for the local player: on vanish the black closes in from top
    /// and bottom leaving a white line, the line shrinks to a glowing dot, the dot fades and the screen stays black;
    /// appear is the reverse. Driven by <see cref="PlayerLaw.LocalScreenTransition"/>. Draws above all other GUI.
    /// If no appear follows a vanish within <see cref="StuckTimeout"/> seconds it fades back in on its own.
    /// </summary>
    public class ScreenTransitionOverlay : MonoBehaviour
    {
        const float StuckTimeout = 5f;
        const float SplitEnd = 0.45f, LineEnd = 0.8f; // phases of the progress 0 (open) .. 1 (black)

        enum Mode { Idle, Playing, Black }

        Mode mode;
        float progress;     // 0 = normal view, 1 = black
        float direction;    // +1 vanishing, -1 appearing
        float duration = 0.8f;
        float blackSince;
        Texture2D glow;       // radial falloff, for the dot
        Texture2D lineGlow;   // vertical falloff, for the line
        Texture2D scanlines;  // alternating transparent and dark rows

        void OnEnable() => PlayerLaw.LocalScreenTransition += OnTransition;

        void OnDisable()
        {
            PlayerLaw.LocalScreenTransition -= OnTransition;
            mode = Mode.Idle;
        }

        void OnDestroy()
        {
            if (glow != null) Destroy(glow);
            if (lineGlow != null) Destroy(lineGlow);
            if (scanlines != null) Destroy(scanlines);
        }

        void OnTransition(bool appear, float seconds)
        {
            duration = Mathf.Max(0.05f, seconds);
            direction = appear ? -1f : 1f;
            if (mode == Mode.Idle) progress = appear ? 1f : 0f;
            else if (mode == Mode.Black) progress = 1f;
            mode = Mode.Playing;
        }

        void Update()
        {
            if (mode == Mode.Playing)
            {
                progress = Mathf.Clamp01(progress + direction * Time.unscaledDeltaTime / duration);
                if (progress >= 1f) { mode = Mode.Black; blackSince = Time.unscaledTime; }
                else if (progress <= 0f) mode = Mode.Idle;
            }
            else if (mode == Mode.Black && Time.unscaledTime - blackSince > StuckTimeout)
            {
                direction = -1f; // the appear never came: do not leave the player on black
                mode = Mode.Playing;
            }
        }

        void OnGUI()
        {
            GUI.depth = -10000; // set for every event: the draw order is decided by the depth of the layout pass
            if (mode == Mode.Idle || Event.current.type != EventType.Repaint) return;
            GUI.matrix = Matrix4x4.identity;
            EnsureTextures();

            float w = Screen.width, h = Screen.height, mid = h * 0.5f;
            if (mode == Mode.Black || progress >= 1f) { Fill(new Rect(0, 0, w, h), Color.black); return; }

            // Brightness flicker.
            float flicker = 0.85f + 0.15f * Mathf.PerlinNoise(Time.unscaledTime * 45f, 3.7f);
            Color white = new(flicker, flicker, flicker, 1f);

            if (progress < SplitEnd)
            {
                float k = Ease(progress / SplitEnd);
                float bar = k * mid;
                Fill(new Rect(0, 0, w, bar), Color.black);
                Fill(new Rect(0, h - bar, w, bar), Color.black);
                // Washed-out picture in the open part, scanlines over it.
                Fill(new Rect(0, bar, w, h - 2f * bar), new Color(1f, 1f, 1f, 0.25f * k));
                Scan(new Rect(0, bar, w, h - 2f * bar), 0.35f);
                float thick = Mathf.Lerp(0f, 5f, k);
                Line(w, mid, thick, white, 1f);
            }
            else
            {
                Fill(new Rect(0, 0, w, h), Color.black);
                if (progress < LineEnd)
                {
                    float u = Ease((progress - SplitEnd) / (LineEnd - SplitEnd));
                    float len = Mathf.Lerp(w, 10f, u);
                    Line(len, mid, Mathf.Lerp(5f, 10f, u), white, 1f);
                }
                else
                {
                    float fade = 1f - (progress - LineEnd) / (1f - LineEnd);
                    Dot(mid, 10f, white, fade);
                }
            }
        }

        /// <summary>A bright horizontal line of the given length centred on the screen, with a soft halo.</summary>
        void Line(float length, float y, float thickness, Color c, float a)
        {
            float x = (Screen.width - length) * 0.5f;
            Color halo = new(c.r, c.g, c.b, 0.55f * a);
            GUI.color = halo;
            GUI.DrawTexture(new Rect(x, y - thickness * 3f, length, thickness * 6f), lineGlow);
            GUI.color = new Color(c.r, c.g, c.b, a);
            GUI.DrawTexture(new Rect(x, y - thickness * 0.5f, length, Mathf.Max(1f, thickness)), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        /// <summary>A glowing dot at the screen centre.</summary>
        void Dot(float y, float size, Color c, float a)
        {
            float x = Screen.width * 0.5f;
            GUI.color = new Color(c.r, c.g, c.b, a);
            GUI.DrawTexture(new Rect(x - size * 2.5f, y - size * 2.5f, size * 5f, size * 5f), glow);
            GUI.DrawTexture(new Rect(x - size * 0.5f, y - size * 0.5f, size, size), glow);
            GUI.color = Color.white;
        }

        void Scan(Rect r, float alpha)
        {
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTextureWithTexCoords(r, scanlines, new Rect(0f, 0f, 1f, r.height * 0.5f));
            GUI.color = Color.white;
        }

        static void Fill(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        static float Ease(float t) => t * t * (3f - 2f * Mathf.Clamp01(t));

        void EnsureTextures()
        {
            if (glow != null) return;
            const int n = 64;
            glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Sqrt((x - n / 2f + 0.5f) * (x - n / 2f + 0.5f) + (y - n / 2f + 0.5f) * (y - n / 2f + 0.5f)) / (n / 2f);
                    float a = Mathf.Clamp01(1f - d);
                    glow.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            glow.Apply();

            lineGlow = new Texture2D(1, 32, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 32; y++)
            {
                float a = Mathf.Clamp01(1f - Mathf.Abs((y + 0.5f) / 16f - 1f));
                lineGlow.SetPixel(0, y, new Color(1f, 1f, 1f, a * a));
            }
            lineGlow.Apply();

            scanlines = new Texture2D(1, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
            scanlines.SetPixel(0, 0, new Color(0f, 0f, 0f, 0f));
            scanlines.SetPixel(0, 1, new Color(0f, 0f, 0f, 1f));
            scanlines.Apply();
        }
    }
}
