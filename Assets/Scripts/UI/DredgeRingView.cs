using GoldenMile.Minigames;
using UnityEngine;

namespace GoldenMile.UI
{
    /// <summary>
    /// <see cref="DredgeRing"/> in <see cref="MinigameHud"/>: a two-lane ring with maroon obstacle
    /// blocks turning under a fixed white grab marker at the top, which sits on its current lane and
    /// blinks red after a knock. A bar under the ring shows progress, dots the knocks left.
    /// </summary>
    public class DredgeRingView : MinigameView
    {
        // Lane radii as fractions of the widget radius, outer lane first.
        static readonly float[] LaneOuter = { 0.935f, 0.775f };
        static readonly float[] LaneInner = { 0.805f, 0.645f };
        const float RingOuter = 0.98f, RingInner = 0.60f;   // the light frame round and between the lanes
        const float HoleEdge = 0.02f;
        // Green (safe) lanes in a light frame, obstacles are dark holes cut into them.
        static readonly Color LaneColor = new(0.24f, 0.62f, 0.32f);
        static readonly Color HoleColor = new(0.07f, 0.02f, 0.03f);
        static readonly Color HoleEdgeColor = new(0.18f, 0.05f, 0.06f);

        readonly DredgeRing game;
        Texture2D ring;
        int drawnVersion = -1;

        public DredgeRingView(DredgeRing game) => this.game = game;

        public override IMinigame Game => game;
        public override string Title => "Dredge";
        public override string Hint => "{hit}: switch lane, dodge the holes";

        public override void Dispose()
        {
            if (ring != null) Object.Destroy(ring);
        }

        public override void Draw(float r)
        {
            if (drawnVersion != game.Version) Bake();

            // The ring turns; the texture is baked in ring space.
            Matrix4x4 m = GUI.matrix;
            GUI.matrix = m * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, game.Rotation));
            GUI.DrawTexture(new Rect(-r, -r, 2f * r, 2f * r), ring, ScaleMode.StretchToFill, true);
            GUI.matrix = m;

            // Grab marker on its lane: a diamond, blinking red during the grace after a knock.
            bool knocked = game.GraceLeft > 0f && Mathf.Repeat(Time.unscaledTime * 8f, 1f) < 0.5f;
            Color marker = game.State == MinigameOutcome.Lost || knocked ? LostColor : Color.white;
            float laneMid = (LaneOuter[game.Lane] + LaneInner[game.Lane]) * 0.5f * r;
            float diamond = (LaneOuter[game.Lane] - LaneInner[game.Lane]) * r * 0.75f;
            GUI.matrix = m * Matrix4x4.Translate(new Vector3(0f, -laneMid, 0f));
            DrawRotated(new Rect(-diamond * 0.5f, -diamond * 0.5f, diamond, diamond), 45f, marker);
            GUI.matrix = m;
            // A tick above the ring marks the grab point.
            DrawRotated(new Rect(-1.5f, -r - 7f, 3f, 7f), 0f, Color.white);

            // Progress and knocks left.
            float barWidth = r * 1.2f;
            var bar = new Rect(-barWidth * 0.5f, r + 6f, barWidth, 4f);
            DrawRotated(bar, 0f, new Color(0f, 0f, 0f, 0.6f));
            DrawRotated(new Rect(bar.x, bar.y, bar.width * game.Progress, bar.height), 0f, ZoneColor);
            for (int i = 0; i < DredgeRing.MaxHits; i++)
            {
                var dot = new Rect(bar.xMax + 5f + i * 7f, bar.y - 1f, 5f, 5f);
                DrawRotated(dot, 0f, i < DredgeRing.MaxHits - game.Hits ? Color.white : new Color(1f, 1f, 1f, 0.2f));
            }
        }

        void Bake()
        {
            drawnVersion = game.Version;
            ring ??= CreateTexture();
            bool lost = game.State == MinigameOutcome.Lost;
            float centre = RingInner;

            Paint(ring, (d, angle, px) =>
            {
                Color col = Color.clear;
                if (d < centre) col = Blend(CentreColor, col, Coverage(centre - d, px));
                // Light frame round and between the lanes.
                float rimCover = BandCoverage(d, RingInner, RingOuter, px);
                if (rimCover > 0f) col = Blend(RimColor, col, rimCover);

                for (int lane = 0; lane < DredgeRing.LaneCount; lane++)
                {
                    float o = LaneOuter[lane], i = LaneInner[lane];
                    float cover = BandCoverage(d, i, o, px);
                    if (cover <= 0f) continue;
                    Color band = LaneColor;
                    foreach (var obstacle in game.Obstacles)
                    {
                        if (obstacle.Lane != lane || !obstacle.Contains(angle)) continue;
                        // A dark hole with a slightly lighter lip.
                        float into = DredgeRing.Wrap(angle - obstacle.Start) * Mathf.Deg2Rad * d;
                        float toEnd = (obstacle.Width - DredgeRing.Wrap(angle - obstacle.Start)) * Mathf.Deg2Rad * d;
                        bool edge = into < HoleEdge || toEnd < HoleEdge || d > o - HoleEdge || d < i + HoleEdge;
                        band = edge ? HoleEdgeColor : HoleColor;
                        break;
                    }
                    if (lost) band = Color.Lerp(band, LostColor, 0.4f);
                    col = Blend(band, col, cover);
                }
                return col;
            });
        }
    }
}
