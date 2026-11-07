using UnityEngine;

namespace GoldenMile.Town
{
    /// <summary>
    /// Draws a <see cref="TownPlan"/> into a top-down texture (north = +Z up): ground, sidewalks,
    /// roads, building footprints, bars, the hospital and the prison highlighted. Pixel (0,0) is <c>plan.bounds.min</c>;
    /// use <see cref="Uv"/> to place markers. Pure function of the plan, so a generated town
    /// gets its map for free.
    /// </summary>
    public static class TownMapTexture
    {
        // Module footprints (width along the front x depth behind it), measured on the Blender modules.
        static readonly Vector2 HouseSize = new(11.5f, 11.2f);
        static readonly Vector2 BarSize = new(11.5f, 20.6f);
        static readonly Vector2 EndBlockSize = new(44f, 10.1f);
        static readonly Vector2 HospitalSize = new(35.5f, 20f);
        static readonly Vector2 PrisonSize = new(35.5f, 22f);

        public static readonly Color Ground = new(0.16f, 0.22f, 0.16f);
        public static readonly Color Sidewalk = new(0.55f, 0.53f, 0.5f);
        public static readonly Color Road = new(0.22f, 0.22f, 0.26f);
        public static readonly Color Building = new(0.42f, 0.27f, 0.22f);
        public static readonly Color EndBlock = new(0.33f, 0.22f, 0.2f);
        public static readonly Color Bar = new(0.85f, 0.55f, 0.15f);
        public static readonly Color Hospital = new(0.8f, 0.82f, 0.86f);
        public static readonly Color Prison = new(0.38f, 0.4f, 0.44f);
        public static readonly Color Wall = new(0.1f, 0.08f, 0.08f);

        public static Texture2D Render(TownPlan plan, float pixelsPerMetre = 3f)
        {
            Bounds b = plan.bounds;
            int w = Mathf.Max(8, Mathf.CeilToInt(b.size.x * pixelsPerMetre));
            int h = Mathf.Max(8, Mathf.CeilToInt(b.size.z * pixelsPerMetre));
            var pixels = new Color32[w * h];
            Color32 ground = Ground;
            for (int i = 0; i < pixels.Length; i++) pixels[i] = ground;

            void Rect(float x0, float z0, float x1, float z1, Color color)
            {
                int px0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(x0, x1) - b.min.x) * pixelsPerMetre), 0, w);
                int px1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(x0, x1) - b.min.x) * pixelsPerMetre), 0, w);
                int pz0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(z0, z1) - b.min.z) * pixelsPerMetre), 0, h);
                int pz1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(z0, z1) - b.min.z) * pixelsPerMetre), 0, h);
                Color32 c = color;
                for (int y = pz0; y < pz1; y++)
                for (int x = px0; x < px1; x++)
                    pixels[y * w + x] = c;
            }

            // A strip along a street segment, half-width across it.
            void Strip(StreetSegment s, float half, Color color)
            {
                Vector3 dir = (s.b - s.a).normalized;
                Vector3 across = Vector3.Cross(Vector3.up, dir) * half;
                Vector3 p0 = s.a - across, p1 = s.b + across;
                Rect(p0.x, p0.z, p1.x, p1.z, color);
            }

            foreach (var s in plan.streets) Strip(s, TownPlan.SidewalkHalfWidth, Sidewalk);
            foreach (var j in plan.junctions)
            {
                const float S = TownPlan.SidewalkHalfWidth;
                Rect(j.position.x - S, j.position.z - S, j.position.x + S, j.position.z + S, Sidewalk);
            }
            foreach (var s in plan.streets) Strip(s, TownPlan.RoadHalfWidth, Road);

            foreach (var lot in plan.lots)
            {
                Vector2 size = lot.kind switch
                {
                    LotKind.Bar => BarSize,
                    LotKind.EndBlock => EndBlockSize,
                    LotKind.Hospital => HospitalSize,
                    LotKind.Prison => PrisonSize,
                    _ => HouseSize,
                };
                Color color = lot.kind switch
                {
                    LotKind.Bar => Bar,
                    LotKind.EndBlock => EndBlock,
                    LotKind.Hospital => Hospital,
                    LotKind.Prison => Prison,
                    _ => Building,
                };
                // Footprint in the module frame: front on z = 0, depth behind it (-Z), centred on x.
                Quaternion r = lot.Rotation;
                Vector3 a = lot.position + r * new Vector3(-size.x / 2f, 0f, 0f);
                Vector3 c = lot.position + r * new Vector3(size.x / 2f, 0f, -size.y);
                Rect(a.x, a.z, c.x, c.z, color);
            }

            foreach (var wall in plan.walls)
            {
                Vector3 dir = (wall.b - wall.a).normalized;
                Vector3 across = Vector3.Cross(Vector3.up, dir) * 0.6f;
                Vector3 p0 = wall.a - across, p1 = wall.b + across;
                Rect(p0.x, p0.z, p1.x, p1.z, Wall);
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "TownMap", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>A world position as 0..1 on the map (x right, y up = +Z).</summary>
        public static Vector2 Uv(TownPlan plan, Vector3 world)
        {
            Bounds b = plan.bounds;
            return new Vector2((world.x - b.min.x) / b.size.x, (world.z - b.min.z) / b.size.z);
        }
    }
}
