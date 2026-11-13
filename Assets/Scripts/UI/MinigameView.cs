using System;
using GoldenMile.Minigames;
using UnityEngine;

namespace GoldenMile.UI
{
    /// <summary>
    /// IMGUI picture of one <see cref="IMinigame"/> inside <see cref="MinigameHud"/>'s round widget.
    /// The hud owns input, timing, the drunk swim/doubling and the centre text; a view only draws
    /// the game around the widget centre (GUI.matrix is already centred and scaled). Also holds the
    /// shared helpers for baking antialiased ring textures.
    /// </summary>
    public abstract class MinigameView : IDisposable
    {
        public const float Size = 190f;     // widget diameter at 720p, GUI units
        protected const int TextureSize = 256;

        protected static readonly Color RimColor = new(0.62f, 0.36f, 0.36f);
        protected static readonly Color BandColor = new(0.33f, 0.09f, 0.11f);
        protected static readonly Color ZoneColor = new(0.35f, 0.82f, 0.42f);
        public static readonly Color HitColor = new(0.85f, 1f, 0.55f);
        public static readonly Color LostColor = new(0.85f, 0.15f, 0.12f);
        protected static readonly Color CentreColor = new(0f, 0f, 0f, 0.6f);

        public abstract IMinigame Game { get; }
        /// <summary>Short name shown under the widget.</summary>
        public abstract string Title { get; }
        /// <summary>One line under the title saying what to do; the hud puts the Hit key in place of {hit}.</summary>
        public abstract string Hint { get; }
        /// <summary>False hides the key / result label the hud draws over the widget centre while playing.</summary>
        public virtual bool ShowsKey => true;

        /// <summary>Draws the game centred on (0, 0) with radius <paramref name="r"/>; GUI.color carries the copy's alpha.</summary>
        public abstract void Draw(float r);

        public virtual void Dispose() { }

        protected static Texture2D CreateTexture() =>
            new(TextureSize, TextureSize, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            };

        /// <summary>
        /// Fills <paramref name="texture"/> pixel by pixel. <paramref name="shade"/> gets the distance
        /// from the centre (0..1 of the radius), the angle (degrees clockwise from the top) and the
        /// size of one pixel in the same units, and returns the pixel colour.
        /// </summary>
        protected static void Paint(Texture2D texture, Func<float, float, float, Color> shade)
        {
            var pixels = new Color32[TextureSize * TextureSize];
            float half = TextureSize * 0.5f, px = 1f / half;
            for (int y = 0; y < TextureSize; y++)
            for (int x = 0; x < TextureSize; x++)
            {
                float dx = (x + 0.5f - half) / half, dy = (y + 0.5f - half) / half;
                float angle = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                if (angle < 0f) angle += 360f;
                pixels[y * TextureSize + x] = shade(Mathf.Sqrt(dx * dx + dy * dy), angle, px);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
        }

        /// <summary>Antialiased coverage of a pixel <paramref name="edgeDistance"/> inside an edge.</summary>
        protected static float Coverage(float edgeDistance, float pixel) => Mathf.Clamp01(edgeDistance / pixel + 0.5f);

        /// <summary>Coverage of a ring band between radii <paramref name="inner"/> and <paramref name="outer"/>.</summary>
        protected static float BandCoverage(float d, float inner, float outer, float pixel) =>
            Mathf.Min(Coverage(outer - d, pixel), Coverage(d - inner, pixel));

        /// <summary>Alpha-composites <paramref name="top"/> (scaled by coverage) over <paramref name="under"/>.</summary>
        protected static Color Blend(Color top, Color under, float cover)
        {
            float a = top.a * cover;
            float outA = a + under.a * (1f - a);
            if (outA <= 0f) return Color.clear;
            Color rgb = (top * a + under * under.a * (1f - a)) / outA;
            rgb.a = outA;
            return rgb;
        }

        /// <summary>Draws a white quad in the current GUI space, rotated <paramref name="degrees"/> clockwise about the widget centre.</summary>
        protected static void DrawRotated(Rect rect, float degrees, Color color)
        {
            Matrix4x4 m = GUI.matrix;
            Color c = GUI.color;
            GUI.matrix = m * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, degrees));   // clockwise on screen (y down)
            GUI.color = new Color(color.r, color.g, color.b, color.a * c.a);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = c;
            GUI.matrix = m;
        }
    }
}
