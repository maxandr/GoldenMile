using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace GoldenMile.Town
{
    /// <summary>Size and contents of the planned town.</summary>
    [Serializable]
    public class TownPlanSettings
    {
        [Tooltip("Parallel main streets (along X). Blocks lie between them, a row of plots outside the outer ones.")]
        public int avenues = 3;
        [Tooltip("Pieces each avenue is cut into by cross streets (along Z); cross streets = segments - 1.")]
        public int segments = 2;
        [Tooltip("Plots per row between a cross street and the next cross street or dead end.")]
        public int lotsPerRow = 5;
        public int bars = 5;
        [Tooltip("Hospitals and prisons; each takes CivicLots plots side by side in one row.")]
        public int hospitals = 1;
        public int prisons = 1;
        [Tooltip("Number of house / end block modules in the kit (variants are picked from these).")]
        public int houseVariants = 9;
        public int endBlockVariants = 2;
        [Tooltip("Street lamps on each side of a street, every this many metres (staggered between the sides).")]
        public float lampSpacing = 16f;
        public float hydrantChance = 0.15f;

        public const float LotWidth = 12f;
        /// <summary>Plots a hospital or prison module covers (it is 35.5 m wide, at most 22 m deep).</summary>
        public const int CivicLots = 3;
        /// <summary>End block module: 44 m long (fills a block between two avenues' sidewalks), 10.1 m deep.</summary>
        public const float EndBlockLength = 44f;
        public const float EndBlockDepth = 10.1f;
        public const float WallHeight = 4f;
    }

    /// <summary>
    /// Computes a <see cref="TownPlan"/>: a grid of avenues (along X) with dead ends closed by end
    /// blocks, cut by cross streets (along Z). Between two avenues is a block: two rows of plots
    /// back to back, closed at the cross streets by end blocks; outside the outer avenues is one
    /// row facing in. The seed picks where the hospital and prison go (three plots each, apart),
    /// which plots are bars (spread apart, away from those), the house variants, the hydrants and
    /// the start bar, so the same seed always gives the same town.
    /// </summary>
    public static class TownPlanner
    {
        const float S = TownPlan.SidewalkHalfWidth;

        public static TownPlan Plan(TownPlanSettings settings, int seed)
        {
            var rng = new Random(seed);
            var plan = new TownPlan { seed = seed };
            int m = Mathf.Max(1, settings.avenues);
            int k = Mathf.Max(1, settings.segments);
            int n = Mathf.Max(1, settings.lotsPerRow);

            const float margin = 0.5f;
            float rowSpan = n * TownPlanSettings.LotWidth;
            // A segment: dead end or cross street (half street + end block) on each side, plots between.
            float deadEndSide = margin;
            float crossSide = S + TownPlanSettings.EndBlockDepth + margin;
            float segmentLength(int s) => rowSpan + (s == 0 ? deadEndSide : crossSide) + (s == k - 1 ? deadEndSide : crossSide);
            float length = 0f;
            for (int s = 0; s < k; s++) length += segmentLength(s);

            float pitch = 2f * S + TownPlanSettings.EndBlockLength;
            float xW = -length / 2f, xE = length / 2f;
            var avenueZ = new float[m];
            for (int j = 0; j < m; j++) avenueZ[j] = (j - (m - 1) / 2f) * pitch;
            var crossX = new float[k - 1];
            float x = xW;
            for (int s = 0; s < k - 1; s++) { x += segmentLength(s); crossX[s] = x; }

            float zS = avenueZ[0] - S - TownPlanSettings.EndBlockLength / 2f;
            float zN = avenueZ[m - 1] + S + TownPlanSettings.EndBlockLength / 2f;
            float bx0 = xW - TownPlanSettings.EndBlockDepth, bx1 = xE + TownPlanSettings.EndBlockDepth;
            plan.bounds = new Bounds(new Vector3((bx0 + bx1) / 2f, 0f, (zS + zN) / 2f), new Vector3(bx1 - bx0, 0f, zN - zS));

            // Streets and junctions.
            foreach (float z in avenueZ)
            {
                float from = xW;
                foreach (float cx in crossX)
                {
                    plan.streets.Add(new StreetSegment { a = new Vector3(from, 0f, z), b = new Vector3(cx, 0f, z) });
                    from = cx;
                }
                plan.streets.Add(new StreetSegment { a = new Vector3(from, 0f, z), b = new Vector3(xE, 0f, z) });
            }
            foreach (float cx in crossX)
            {
                for (int j = 0; j < m - 1; j++)
                    plan.streets.Add(new StreetSegment { a = new Vector3(cx, 0f, avenueZ[j]), b = new Vector3(cx, 0f, avenueZ[j + 1]) });
                for (int j = 0; j < m; j++)
                    plan.junctions.Add(new Junction { position = new Vector3(cx, 0f, avenueZ[j]) });
            }

            // Plots. Rows along each avenue: a row on its north side faces south (yaw 180), on its south side north (yaw 0).
            void Row(float z, int side, float x0, float x1)
            {
                int count = Mathf.FloorToInt((x1 - x0 - margin * 2f + 0.01f) / TownPlanSettings.LotWidth);
                float start = (x0 + x1) / 2f - count * TownPlanSettings.LotWidth / 2f + TownPlanSettings.LotWidth / 2f;
                for (int i = 0; i < count; i++)
                    plan.lots.Add(new Lot
                    {
                        kind = LotKind.House,
                        position = new Vector3(start + i * TownPlanSettings.LotWidth, 0f, z + side * TownPlan.BuildingLine),
                        yaw = side > 0 ? 180f : 0f,
                    });
            }
            for (int j = 0; j < m; j++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    bool outer = (j == 0 && side < 0) || (j == m - 1 && side > 0);
                    if (outer || k == 1) { Row(avenueZ[j], side, xW, xE); continue; }
                    float from = xW;
                    for (int s = 0; s < k; s++)
                    {
                        float to = s < k - 1 ? crossX[s] : xE;
                        float a = s == 0 ? from : from + S + TownPlanSettings.EndBlockDepth;
                        float b = s == k - 1 ? to : to - S - TownPlanSettings.EndBlockDepth;
                        Row(avenueZ[j], side, a, b);
                        from = to;
                    }
                }
            }

            // End blocks: across each avenue's dead ends, and closing each block at the cross streets.
            void EndBlock(Vector3 front, float yaw) =>
                plan.lots.Add(new Lot { kind = LotKind.EndBlock, variant = rng.Next(Mathf.Max(1, settings.endBlockVariants)), position = front, yaw = yaw });
            foreach (float z in avenueZ)
            {
                EndBlock(new Vector3(xW, 0f, z), 90f);
                EndBlock(new Vector3(xE, 0f, z), -90f);
            }
            foreach (float cx in crossX)
                for (int j = 0; j < m - 1; j++)
                {
                    float zc = (avenueZ[j] + avenueZ[j + 1]) / 2f;
                    EndBlock(new Vector3(cx - S, 0f, zc), 90f);
                    EndBlock(new Vector3(cx + S, 0f, zc), -90f);
                }

            PickCivic(plan, settings, rng);
            PickBars(plan, settings, rng);
            PickHouses(plan, settings, rng);

            // Boundary walls behind everything.
            void WallLine(Vector3 a, Vector3 b) => plan.walls.Add(new Wall { a = a, b = b, height = TownPlanSettings.WallHeight });
            WallLine(new Vector3(bx0, 0f, zS), new Vector3(bx1, 0f, zS));
            WallLine(new Vector3(bx1, 0f, zS), new Vector3(bx1, 0f, zN));
            WallLine(new Vector3(bx1, 0f, zN), new Vector3(bx0, 0f, zN));
            WallLine(new Vector3(bx0, 0f, zN), new Vector3(bx0, 0f, zS));

            AddStreetFurniture(plan, settings, rng);

            // Players start on the sidewalk in front of a random bar (cars keep to the road), looking at it.
            var bars = new List<int>();
            for (int i = 0; i < plan.lots.Count; i++) if (plan.lots[i].kind == LotKind.Bar) bars.Add(i);
            if (bars.Count > 0)
            {
                plan.spawnBar = bars[rng.Next(bars.Count)];
                Lot bar = plan.lots[plan.spawnBar];
                bar.variant = 1;
                plan.lots[plan.spawnBar] = bar;
                plan.spawnPoint = bar.position + bar.Facing * 1.6f + Vector3.up * TownPlan.SidewalkHeight;
                plan.spawnYaw = bar.yaw + 180f;
            }
            return plan;
        }

        /// <summary>
        /// Hospitals and prisons: each replaces <see cref="TownPlanSettings.CivicLots"/> neighbouring
        /// house plots of one row (one lot in their middle, the others removed). The first goes on a
        /// random run of plots, the next ones as far as possible from those already placed.
        /// </summary>
        static void PickCivic(TownPlan plan, TownPlanSettings settings, Random rng)
        {
            const int n = TownPlanSettings.CivicLots;
            var kinds = new List<LotKind>();
            for (int i = 0; i < settings.hospitals; i++) kinds.Add(LotKind.Hospital);
            for (int i = 0; i < settings.prisons; i++) kinds.Add(LotKind.Prison);

            // Plots i..i+n-1 are houses next to each other in one row (same facing, one plot apart).
            bool Run(int i)
            {
                if (i + n > plan.lots.Count) return false;
                for (int j = i; j < i + n; j++)
                {
                    Lot lot = plan.lots[j];
                    if (lot.kind != LotKind.House) return false;
                    if (j == i) continue;
                    Lot prev = plan.lots[j - 1];
                    if (!Mathf.Approximately(lot.yaw, prev.yaw)) return false;
                    if (Mathf.Abs(Vector3.Distance(lot.position, prev.position) - TownPlanSettings.LotWidth) > 0.01f) return false;
                }
                return true;
            }

            var placed = new List<Vector3>();
            foreach (LotKind kind in kinds)
            {
                var runs = new List<int>();
                for (int i = 0; i < plan.lots.Count; i++) if (Run(i)) runs.Add(i);
                if (runs.Count == 0) break;
                int best = runs[rng.Next(runs.Count)];
                if (placed.Count > 0)
                {
                    float bestScore = -1f;
                    foreach (int i in runs)
                    {
                        Vector3 mid = plan.lots[i + n / 2].position;
                        float d = float.MaxValue;
                        foreach (var p in placed) d = Mathf.Min(d, Vector3.Distance(mid, p));
                        float score = d * (0.85f + 0.15f * (float)rng.NextDouble());
                        if (score > bestScore) { bestScore = score; best = i; }
                    }
                }
                Lot civic = plan.lots[best + n / 2];
                civic.kind = kind;
                civic.position = (plan.lots[best].position + plan.lots[best + n - 1].position) / 2f;
                plan.lots[best + n / 2] = civic;
                for (int j = best + n - 1; j >= best; j--)
                    if (j != best + n / 2) plan.lots.RemoveAt(j);
                placed.Add(civic.position);
            }
        }

        /// <summary>
        /// Bars go on plots far from each other and from the civic buildings: farthest-point
        /// sampling from a random first plot.
        /// </summary>
        static void PickBars(TownPlan plan, TownPlanSettings settings, Random rng)
        {
            var houses = new List<int>();
            var civic = new List<Vector3>();
            for (int i = 0; i < plan.lots.Count; i++)
            {
                if (plan.lots[i].kind == LotKind.House) houses.Add(i);
                else if (plan.lots[i].IsCivic) civic.Add(plan.lots[i].position);
            }
            var chosen = new List<int>();
            if (houses.Count == 0) return;
            chosen.Add(houses[rng.Next(houses.Count)]);
            while (chosen.Count < Mathf.Min(settings.bars, houses.Count))
            {
                int best = -1; float bestScore = -1f;
                foreach (int i in houses)
                {
                    if (chosen.Contains(i)) continue;
                    float d = float.MaxValue;
                    foreach (int c in chosen) d = Mathf.Min(d, Vector3.Distance(plan.lots[i].position, plan.lots[c].position));
                    foreach (var c in civic) d = Mathf.Min(d, Vector3.Distance(plan.lots[i].position, c));
                    // A little noise so equally good plots are picked by the seed, not by list order.
                    float score = d * (0.85f + 0.15f * (float)rng.NextDouble());
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                chosen.Add(best);
            }
            foreach (int i in chosen)
            {
                Lot lot = plan.lots[i];
                lot.kind = LotKind.Bar;
                plan.lots[i] = lot;
            }
        }

        /// <summary>Random house variants, never the same as the neighbour on the left.</summary>
        static void PickHouses(TownPlan plan, TownPlanSettings settings, Random rng)
        {
            int variants = Mathf.Max(1, settings.houseVariants);
            int previous = -1;
            for (int i = 0; i < plan.lots.Count; i++)
            {
                Lot lot = plan.lots[i];
                if (lot.kind != LotKind.House) { previous = -1; continue; }
                int v = rng.Next(variants);
                if (variants > 1 && v == previous) v = (v + 1 + rng.Next(variants - 1)) % variants;
                lot.variant = v;
                previous = v;
                plan.lots[i] = lot;
            }
        }

        internal static void AddStreetFurniture(TownPlan plan, TownPlanSettings settings, Random rng)
        {
            var bars = new List<Vector3>();
            var civic = new List<Lot>();
            foreach (var lot in plan.lots)
            {
                if (lot.kind == LotKind.Bar) bars.Add(lot.position);
                else if (lot.IsCivic) civic.Add(lot);
            }
            if (plan.HasIsland) bars.Add(plan.island.gate);

            bool NearJunction(Vector3 p)
            {
                for (int j = 0; j < plan.junctions.Count; j++)
                {
                    Vector3 center = plan.junctions[j].position;
                    float reach = S + 1f;
                    foreach (var arm in plan.ArmsAt(j)) reach = Mathf.Max(reach, arm.setback + 1f);
                    // The corner of a right-angled junction reaches S + 1 along both axes of its arms.
                    if (PolyLine.Flat(p - center).magnitude < reach * 1.42f && PolyLine.Contains(plan.JunctionOutline(j, S + 1f), p)) return true;
                }
                return false;
            }
            bool NearBar(Vector3 p)
            {
                foreach (var b in bars) if (Vector3.Distance(p, b) < 7.5f) return true;
                // Keep the hospital's canopy and the prison's gate clear.
                foreach (var c in civic)
                {
                    Vector3 local = Quaternion.Inverse(c.Rotation) * (p - c.position);
                    if (Mathf.Abs(local.x) < 6.5f && local.z > -1f && local.z < 4f) return true;
                }
                return false;
            }
            // A line house's doors are where its walls have them (TownHouse.PlaceDoors); keep the
            // stoop (about 1.5 m to either side) and a tree's crown off them.
            var doors = new List<Vector3>();
            if (plan.houses != null)
                foreach (var house in plan.houses)
                    if (house.doors != null) doors.AddRange(house.doors);
            bool NearDoor(Vector3 p)
            {
                foreach (var d in doors) if (PolyLine.Flat(p - d).sqrMagnitude < 4.5f * 4.5f) return true;
                return false;
            }
            bool Blocked(Vector3 p) => NearJunction(p) || NearBar(p) || NearDoor(p);

            foreach (var seg in plan.streets)
            {
                Vector3[] line = seg.Points;
                float len = PolyLine.Length(line);
                Vector3 Beside(float d, float distance, out Vector3 across)
                {
                    Vector3 point = PolyLine.At(line, d, out Vector3 dir);
                    across = PolyLine.RightOf(dir);
                    return point + across * distance;
                }
                for (int side = -1; side <= 1; side += 2)
                {
                    float offset = side > 0 ? 0f : settings.lampSpacing / 2f;
                    for (float d = 3f + offset; d < len - 3f; d += settings.lampSpacing)
                    {
                        Vector3 lamp = Beside(d, side * 4.7f, out Vector3 across);
                        float yaw = Quaternion.LookRotation(-across * side).eulerAngles.y; // facing the road
                        if (!Blocked(lamp))
                            plan.props.Add(new Prop { kind = PropKind.StreetLamp, position = lamp, yaw = yaw });
                        float treeAt = d + settings.lampSpacing / 2f;
                        Vector3 tree = Beside(treeAt, side * 5.6f, out _);
                        if (treeAt < len - 3f && !Blocked(tree))
                            plan.props.Add(new Prop { kind = PropKind.Tree, position = tree, yaw = (float)rng.NextDouble() * 360f });
                        if (rng.NextDouble() < settings.hydrantChance)
                        {
                            Vector3 hydrant = Beside(d + 3f, side * 5f, out _);
                            if (!Blocked(hydrant))
                                plan.props.Add(new Prop { kind = PropKind.Hydrant, position = hydrant, yaw = yaw });
                        }
                    }
                }
            }
            for (int i = 0; i < plan.props.Count; i++)
            {
                Prop p = plan.props[i];
                p.position.y = TownPlan.SidewalkHeight;
                plan.props[i] = p;
            }
        }

    }
}
