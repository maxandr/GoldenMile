using UnityEngine;

namespace GoldenMile.Darts
{
    /// <summary>
    /// The standard dartboard: 20 sectors, single / double / treble rings, outer and inner bull.
    /// Pure maths shared by the scoring (<see cref="Dartboard"/>, on the server) and the face
    /// texture (DartsBuilder), so what is painted is what scores. Distances are in "board
    /// millimetres": the face disc's radius is <see cref="FaceRadiusMm"/>, whatever its real size.
    /// A dart's result is packed into a small int <c>code</c> (0 = miss), which is what the board
    /// replicates.
    /// </summary>
    public static class DartboardLayout
    {
        /// <summary>Sector numbers clockwise from the top.</summary>
        public static readonly int[] Sectors = { 20, 1, 18, 4, 13, 6, 10, 15, 2, 17, 3, 19, 7, 16, 8, 11, 14, 9, 12, 5 };

        // Regulation radii (mm).
        public const float InnerBullMm = 6.35f, OuterBullMm = 15.9f;
        public const float TrebleInnerMm = 99f, TrebleOuterMm = 107f;
        public const float DoubleInnerMm = 162f, DoubleOuterMm = 170f;
        /// <summary>The whole face including the black number ring.</summary>
        public const float FaceRadiusMm = 225.5f;

        /// <summary>
        /// Sector index (into <see cref="Sectors"/>) of a point on the face; x to the right and y up
        /// as the player sees the board.
        /// </summary>
        public static int SectorIndex(Vector2 p)
        {
            // Clockwise angle from the top; sector 0 (20) is centred on it.
            float angle = Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg;
            if (angle < 0f) angle += 360f;
            return Mathf.FloorToInt((angle + 9f) / 18f) % 20;
        }

        /// <summary>The result of a dart at <paramref name="p"/> (board mm, x right, y up).</summary>
        public static int Code(Vector2 p)
        {
            float r = p.magnitude;
            if (r <= InnerBullMm) return Pack(25, 2);
            if (r <= OuterBullMm) return Pack(25, 1);
            if (r > DoubleOuterMm) return 0;
            int value = Sectors[SectorIndex(p)];
            if (r >= DoubleInnerMm) return Pack(value, 2);
            if (r >= TrebleInnerMm && r <= TrebleOuterMm) return Pack(value, 3);
            return Pack(value, 1);
        }

        /// <summary>Value (1..20, 25 for the bull) and multiplier (1..3) into one code (0 = miss).</summary>
        public static int Pack(int value, int multiplier) => value * 4 + multiplier;

        public static int Points(int code) => code <= 0 ? 0 : (code / 4) * (code % 4);

        /// <summary>"T20", "D16", "7", "25", "BULL", "MISS".</summary>
        public static string Label(int code)
        {
            if (code <= 0) return "MISS";
            int value = code / 4, mult = code % 4;
            if (value == 25) return mult == 2 ? "BULL" : "25";
            return mult switch { 3 => "T" + value, 2 => "D" + value, _ => value.ToString() };
        }

        /// <summary>Whether sector <paramref name="index"/> has a dark single bed (red rings) or a light one (green rings).</summary>
        public static bool IsDarkSector(int index) => index % 2 == 0;
    }
}
