using System.Collections.Generic;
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
        public static readonly Color Outside = new(0.07f, 0.1f, 0.09f);
        public static readonly Color Park = new(0.24f, 0.42f, 0.2f);
        public static readonly Color Water = new(0.08f, 0.22f, 0.3f);
        public static readonly Color Wood = new(0.45f, 0.32f, 0.2f);

        public static Texture2D Render(TownPlan plan, float pixelsPerMetre = 3f, bool readable = false)
        {
            Bounds b = plan.bounds;
            int w = Mathf.Max(8, Mathf.CeilToInt(b.size.x * pixelsPerMetre));
            int h = Mathf.Max(8, Mathf.CeilToInt(b.size.z * pixelsPerMetre));
            var pixels = new Color32[w * h];
            bool shaped = plan.outline.points is { Length: >= 3 };
            Color32 background = shaped ? Outside : Ground;
            for (int i = 0; i < pixels.Length; i++) pixels[i] = background;

            // Any flat polygon, either direction (scanlines through the middle of each pixel row).
            var crossings = new List<float>();
            void Polygon(IReadOnlyList<Vector3> points, Color color)
            {
                Color32 c = color;
                float minZ = float.MaxValue, maxZ = float.MinValue;
                foreach (Vector3 p in points) { minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
                int row0 = Mathf.Clamp(Mathf.FloorToInt((minZ - b.min.z) * pixelsPerMetre), 0, h);
                int row1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - b.min.z) * pixelsPerMetre), 0, h);
                for (int y = row0; y < row1; y++)
                {
                    float z = b.min.z + (y + 0.5f) / pixelsPerMetre;
                    crossings.Clear();
                    for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
                    {
                        Vector3 p = points[i], q = points[j];
                        if ((p.z > z) != (q.z > z)) crossings.Add(p.x + (q.x - p.x) * (z - p.z) / (q.z - p.z));
                    }
                    crossings.Sort();
                    for (int k = 0; k + 1 < crossings.Count; k += 2)
                    {
                        int x0 = Mathf.Clamp(Mathf.RoundToInt((crossings[k] - b.min.x) * pixelsPerMetre), 0, w);
                        int x1 = Mathf.Clamp(Mathf.RoundToInt((crossings[k + 1] - b.min.x) * pixelsPerMetre), 0, w);
                        for (int x = x0; x < x1; x++) pixels[y * w + x] = c;
                    }
                }
            }

            // A strip along a street, half-width across it.
            void Strip(StreetSegment s, float half, Color color)
            {
                Vector3[] line = s.Points;
                Vector3[] mitres = PolyLine.Mitres(line, false);
                for (int i = 0; i + 1 < line.Length; i++)
                    Polygon(new[]
                    {
                        line[i] + mitres[i] * half, line[i + 1] + mitres[i + 1] * half,
                        line[i + 1] - mitres[i + 1] * half, line[i] - mitres[i] * half,
                    }, color);
            }

            if (shaped) Polygon(plan.outline.points, Ground);
            foreach (var park in plan.parks) Polygon(park.points, Park);
            if (plan.HasIsland)
            {
                Polygon(plan.island.pond, Water);
                Polygon(plan.island.IslandOutline(), Park);
                foreach (CoursePiece piece in plan.island.pieces) Polygon(piece.Footprint(), Wood);
            }

            foreach (var s in plan.streets) Strip(s, TownPlan.SidewalkHalfWidth, Sidewalk);
            for (int j = 0; j < plan.junctions.Count; j++) Polygon(plan.JunctionOutline(j, TownPlan.SidewalkHalfWidth), Sidewalk);
            foreach (var s in plan.streets) Strip(s, TownPlan.RoadHalfWidth, Road);
            for (int j = 0; j < plan.junctions.Count; j++) Polygon(plan.JunctionOutline(j, TownPlan.RoadHalfWidth), Road);

            foreach (var house in plan.houses) Polygon(house.outline, Building);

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
                Polygon(new[]
                {
                    lot.position + r * new Vector3(-size.x / 2f, 0f, 0f), lot.position + r * new Vector3(size.x / 2f, 0f, 0f),
                    lot.position + r * new Vector3(size.x / 2f, 0f, -size.y), lot.position + r * new Vector3(-size.x / 2f, 0f, -size.y),
                }, color);
            }

            foreach (var wall in plan.walls)
            {
                Vector3 dir = (wall.b - wall.a).normalized;
                Vector3 across = Vector3.Cross(Vector3.up, dir) * 0.6f;
                Polygon(new[] { wall.a - dir * 0.6f - across, wall.a - dir * 0.6f + across, wall.b + dir * 0.6f + across, wall.b + dir * 0.6f - across }, Wall);
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "TownMap", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(pixels);
            tex.Apply(false, !readable);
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
