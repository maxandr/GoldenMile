using GoldenMile.Minigames;
using UnityEngine;

namespace GoldenMile.UI
{
    /// <summary>
    /// <see cref="TimingRings"/> in <see cref="MinigameHud"/>: maroon ring(s) with green zones and an
    /// arrow running clockwise round the active one.
    /// </summary>
    public class TimingRingsView : MinigameView
    {
        // Ring radii as fractions of the widget radius, outer ring first (one per TimingRings ring).
        static readonly float[] Outer = { 0.98f, 0.70f };
        static readonly float[] Inner = { 0.74f, 0.52f };
        const float RimWidth = 0.035f;

        readonly TimingRings game;
        Texture2D rings;
        int drawnVersion = -1;

        public TimingRingsView(TimingRings game) => this.game = game;

        public override IMinigame Game => game;
        public override string Title => "Timing rings";
        public override string Hint => "{hit} when the arrow is on green";

        public override void Dispose()
        {
            if (rings != null) Object.Destroy(rings);
        }

        public override void Draw(float r)
        {
            if (drawnVersion != game.Version) Bake();
            GUI.DrawTexture(new Rect(-r, -r, 2f * r, 2f * r), rings, ScaleMode.StretchToFill, true);
            if (game.State != MinigameOutcome.Playing) return;

            // The arrow: a needle across the active band with a head pointing along the run.
            float outer = Outer[game.Ring] * r, inner = Inner[game.Ring] * r;
            DrawRotated(new Rect(-2f, -outer - 4f, 4f, outer - inner + 8f), game.Angle, Color.white);
            float mid = (outer + inner) * 0.5f;
            DrawRotated(new Rect(0f, -mid - 2f, 9f, 4f), game.Angle, Color.white);
        }

        void Bake()
        {
            drawnVersion = game.Version;
            rings ??= CreateTexture();
            bool lost = game.State == MinigameOutcome.Lost;
            float hole = Inner[TimingRings.RingCount - 1] - RimWidth;

            Paint(rings, (d, angle, px) =>
            {
                Color col = Color.clear;
                if (d < hole) col = Blend(CentreColor, col, Coverage(hole - d, px));
                for (int ring = 0; ring < TimingRings.RingCount; ring++)
                {
                    float o = Outer[ring], i = Inner[ring];
                    float cover = BandCoverage(d, i, o, px);
                    if (cover <= 0f) continue;
                    bool rim = d > o - RimWidth || d < i + RimWidth;
                    Color band = rim ? RimColor : BandColor;
                    if (!rim)
                    {
                        for (int z = 0; z < TimingRings.ZonesPerRing; z++)
                        {
                            var zone = game.GetZone(ring, z);
                            if (zone.Contains(angle)) band = zone.Hit ? HitColor : ZoneColor;
                        }
                    }
                    if (lost && ring == game.Ring) band = Color.Lerp(band, LostColor, 0.5f);
                    // Rings not being played are dimmer.
                    bool active = ring == game.Ring || game.State != MinigameOutcome.Playing;
                    if (!active) band = Color.Lerp(band, Color.black, 0.45f);
                    band.a = 1f;
                    col = Blend(band, col, cover);
                }
                return col;
            });
        }
    }
}
