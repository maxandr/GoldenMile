using GoldenMile.Minigames;
using UnityEngine;

namespace GoldenMile.UI
{
    /// <summary>
    /// <see cref="NoseTap"/> in <see cref="MinigameHud"/>: a nose ringed in
    /// green (no face round it), the drifting crosshair over it and the time left as an arc round the rim.
    /// </summary>
    public class NoseTapView : MinigameView
    {
        static readonly Color NoseColor = new(0.86f, 0.55f, 0.46f);
        const float DiscRadius = 0.98f;
        const float RimWidth = 0.035f;
        const int TimerSegments = 60;

        readonly NoseTap game;
        Texture2D picture;
        int drawnVersion = -1;

        public NoseTapView(NoseTap game) => this.game = game;

        public override IMinigame Game => game;
        public override string Title => "Touch your nose";
        public override string Hint => "Aim, {hit} on the nose";
        public override bool ShowsKey => false;

        public override void Dispose()
        {
            if (picture != null) Object.Destroy(picture);
        }

        public override void Draw(float r)
        {
            if (drawnVersion != game.Version) Bake();
            GUI.DrawTexture(new Rect(-r, -r, 2f * r, 2f * r), picture, ScaleMode.StretchToFill, true);

            // Time left: rim segments disappearing clockwise from the top.
            if (game.State == MinigameOutcome.Playing)
            {
                float left = 1f - game.Elapsed / NoseTap.TimeLimit;
                int shown = Mathf.CeilToInt(left * TimerSegments);
                Color timer = left > 0.25f ? Color.white : LostColor;
                for (int i = 0; i < shown; i++)
                    DrawRotated(new Rect(-1.5f, -r, 3f, RimWidth * r * 1.6f), 360f * i / TimerSegments, timer);
            }

            // The crosshair: a gap in the middle so the nose under it stays visible.
            float x = game.AimX * r, y = game.AimY * r;
            const float gap = 4f, arm = 10f, w = 2f;
            Color c = game.State == MinigameOutcome.Lost ? LostColor
                : game.State == MinigameOutcome.Won ? HitColor : Color.white;
            Bar(new Rect(x - gap - arm, y - w * 0.5f, arm, w), c);
            Bar(new Rect(x + gap, y - w * 0.5f, arm, w), c);
            Bar(new Rect(x - w * 0.5f, y - gap - arm, w, arm), c);
            Bar(new Rect(x - w * 0.5f, y + gap, w, arm), c);
            Bar(new Rect(x - 1f, y - 1f, 2f, 2f), c);
        }

        static void Bar(Rect rect, Color color)
        {
            Color saved = GUI.color;
            // A dark outline first so the crosshair reads on skin and on the dark rim alike.
            GUI.color = new Color(0f, 0f, 0f, 0.6f * saved.a);
            GUI.DrawTexture(new Rect(rect.x - 1f, rect.y - 1f, rect.width + 2f, rect.height + 2f), Texture2D.whiteTexture);
            GUI.color = new Color(color.r, color.g, color.b, color.a * saved.a);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = saved;
        }

        void Bake()
        {
            drawnVersion = game.Version;
            picture ??= CreateTexture();
            var state = game.State;
            float noseX = game.NoseX, noseY = game.NoseY;

            Paint(picture, (d, angle, px) =>
            {
                // Back to x right, y down (Paint's angle is clockwise from the top of the screen).
                float a = angle * Mathf.Deg2Rad;
                float x = d * Mathf.Sin(a), y = -d * Mathf.Cos(a);

                Color col = Color.clear;
                col = Blend(CentreColor, col, Coverage(DiscRadius - RimWidth - d, px));
                col = Blend(RimColor, col, BandCoverage(d, DiscRadius - RimWidth, DiscRadius, px));


                Color nose = state switch
                {
                    MinigameOutcome.Won => Color.Lerp(NoseColor, HitColor, 0.6f),
                    MinigameOutcome.Lost => Color.Lerp(NoseColor, LostColor, 0.5f),
                    _ => NoseColor,
                };
                col = Blend(nose, col, Ellipse(x - noseX, y - noseY, 0.09f, 0.11f, px));
                // The target: a thin green ring of the hit radius.
                float nd = Mathf.Sqrt((x - noseX) * (x - noseX) + (y - noseY) * (y - noseY));
                Color ring = state == MinigameOutcome.Lost ? LostColor : ZoneColor;
                col = Blend(ring, col, BandCoverage(nd, NoseTap.NoseRadius - 0.012f, NoseTap.NoseRadius + 0.012f, px) * 0.85f);
                return col;
            });
        }

        /// <summary>Antialiased coverage of an axis-aligned ellipse centred on (0, 0).</summary>
        static float Ellipse(float x, float y, float rx, float ry, float px)
        {
            float q = Mathf.Sqrt(x * x / (rx * rx) + y * y / (ry * ry));
            return Coverage((1f - q) * Mathf.Min(rx, ry), px);
        }
    }
}
