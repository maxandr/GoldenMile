using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace GoldenMile.Town
{
    /// <summary>What a generated town should contain and how wild it may look.</summary>
    [Serializable]
    public class OrganicTownSettings
    {
        [Min(4)] public int blocks = 14;
        [Tooltip("Total number of bars. With the island bar on, one of them is the island bar (needs at least 2 bars).")]
        [Min(1)] public int bars = 8;
        [Tooltip("Make one of the bars an island in a sunken pond with a jumping course (needs a big block).")]
        public bool islandBar = true;
        [Min(0)] public int hospitals = 1;
        [Min(0)] public int prisons = 3;
        [Min(0)] public int parks = 1;
        [Tooltip("Metres between the streets of a block, on average.")]
        [Min(60f)] public float blockSize = 70f;
        [Tooltip("How far (m) the street grid is pushed out of straight. Above about 22 few layouts have sensible junctions.")]
        [Range(0f, 28f)] public float warp = 15f;
        [Range(0f, 1f)] public float curvedStreets = 0.5f;
        [Tooltip("Share of the blocks that merge with a neighbour into one big block.")]
        [Range(0f, 0.5f)] public float mergedBlocks = 0.18f;
        [Min(1)] public int minFloors = 2;
        [Min(1)] public int maxFloors = 5;
        [Tooltip("Number of bricks in the wall kit (WallKit.bricks).")]
        [Min(1)] public int brickVariants = 3;
    }

    /// <summary>
    /// Computes an irregular <see cref="TownPlan"/> from a seed: a lattice pushed out of shape and turned,
    /// of which only an uneven blob of blocks is kept; some blocks merge, some streets curve. The bars,
    /// hospital and prison (kit modules, straight fronts) are placed where their footprints fit;
    /// everything else along the streets is filled with <see cref="HousePlan"/>s built along the
    /// building line, so they follow any curve and corner. A block is only ever made by a street
    /// going round it and removing a street between two blocks cannot cut a street network in
    /// two, so every bar can be reached from every other (also checked at the end).
    /// The same seed and settings always give the same town.
    /// </summary>
    public static class OrganicTownPlanner
    {
        const int Attempts = 200;

        /// <param name="failure">Why no town could be made; null when one was.</param>
        public static TownPlan Plan(OrganicTownSettings settings, int seed, out string failure)
        {
            failure = null;
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                var builder = new Attempt(settings, seed, new Random(unchecked(seed * 7919 + attempt * 104729)));
                TownPlan plan = builder.Run();
                if (plan != null) return plan;
                failure = builder.Failure;
            }
            failure = $"no town after {Attempts} attempts, the last because: {failure}";
            return null;
        }

        /// <summary>One try at a town; a layout that breaks a rule is thrown away for the next try.</summary>
        sealed class Attempt
        {
            const int Grid = 12;
            const float B = TownPlan.BuildingLine;
            /// <summary>The first metres of a street from a junction are straight, so its crossing and corners are.</summary>
            const float Stub = 18f;
            const float CurveStep = 6f;
            const float DissolveTurn = 35f;
            const float MinArmAngle = 52f, MinCornerAngle = 65f;
            const float MinStreetLength = 22f;
            const float MinBlockRadius = 17f;
            /// <summary>Room behind the outer streets, deep enough for a prison; the boundary wall stands there.</summary>
            const float WallBehind = 26f;
            const float MinBarSpacing = 40f;
            const float PartyGap = 0.15f;
            const float CornerTurn = 25f;

            readonly OrganicTownSettings settings;
            readonly Random rng;
            readonly TownPlan plan;
            public string Failure { get; private set; }

            readonly bool[,] mask = new bool[Grid, Grid];
            readonly Vector3[,] lattice = new Vector3[Grid + 1, Grid + 1];
            readonly List<Vector3[]> streetLines = new();
            readonly List<Block> blockList = new();
            readonly List<Site> sites = new();
            readonly List<(Vector3[] outline, Bounds box)> solids = new();

            IslandPlan islandDesign;
            Vector3 islandBarPosition;
            float islandBarYaw;

            sealed class Block
            {
                public List<Vector3> center, front, unrolled;
                public float perimeter, maxDepth = 14f;
                public bool outer, park, island;
                public readonly List<Vector2> reserved = new();
                public readonly List<Vector2> corners = new(); // x: where, y: half the stretch no cut may fall in
            }

            struct Site
            {
                public Block block;
                public float at, span;
                public Vector3 middle, facing;
                public Vector3[] footprint;
            }

            public Attempt(OrganicTownSettings settings, int seed, Random rng)
            {
                this.settings = settings;
                this.rng = rng;
                plan = new TownPlan { seed = seed };
            }

            float Range(float a, float b) => a + (b - a) * (float)rng.NextDouble();

            bool Fail(string why)
            {
                Failure = why;
                return false;
            }

            public TownPlan Run()
            {
                MakeLattice();
                if (!GrowMask()) return null;
                if (!MakeStreets()) return null;
                if (!MakeBlocks()) return null;
                if (!MakeBoundary()) return null;
                if (!ChooseIsland()) return null;
                ChooseParks();
                if (!PlaceModules()) return null;
                foreach (Block block in blockList) if (!block.park && !block.island) FillWithHouses(block);
                TownPlanner.AddStreetFurniture(plan, new TownPlanSettings(), rng);
                PlantParks();
                PlantIsland();
                ChooseSpawn();
                if (!plan.AllStreetsConnected()) { Fail("the streets are not all connected"); return null; }
                return plan;
            }

            // ------------------------------------------------------------ lattice and shape

            void MakeLattice()
            {
                float size = settings.blockSize;
                var xs = new float[Grid + 1];
                var zs = new float[Grid + 1];
                for (int i = 1; i <= Grid; i++)
                {
                    xs[i] = xs[i - 1] + size * Range(0.82f, 1.2f);
                    zs[i] = zs[i - 1] + size * Range(0.82f, 1.2f);
                }
                float cx = xs[Grid / 2], cz = zs[Grid / 2];

                float a = Range(0f, 6.28f), b = Range(0f, 6.28f), c = Range(0f, 6.28f), d = Range(0f, 6.28f);
                float long1 = size * Range(1.1f, 1.6f), long2 = size * Range(0.55f, 0.75f);
                float turn = Range(0f, 360f) * Mathf.Deg2Rad;
                float cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
                float warp = settings.warp;
                for (int i = 0; i <= Grid; i++)
                    for (int j = 0; j <= Grid; j++)
                    {
                        float x = xs[i] - cx, z = zs[j] - cz;
                        float wx = warp * Mathf.Sin(z / long1 + a) + 0.45f * warp * Mathf.Sin(x / long2 + c);
                        float wz = warp * Mathf.Sin(x / long1 + b) + 0.45f * warp * Mathf.Sin(z / long2 + d);
                        x += wx + Range(-0.3f, 0.3f) * warp;
                        z += wz + Range(-0.3f, 0.3f) * warp;
                        lattice[i, j] = new Vector3(x * cos - z * sin, 0f, x * sin + z * cos);
                    }
            }

            /// <summary>An uneven blob of blocks around the middle of the lattice, not a rectangle.</summary>
            bool GrowMask()
            {
                int middle = Grid / 2;
                mask[middle, middle] = true;
                int count = 1;
                float radius = Mathf.Sqrt(settings.blocks / Mathf.PI);
                float p1 = Range(0f, 6.28f), p2 = Range(0f, 6.28f);
                float Reach(float angle) => radius * (1f + 0.5f * Mathf.Sin(2f * angle + p1) + 0.35f * Mathf.Sin(3f * angle + p2));

                while (count < settings.blocks)
                {
                    int bestI = -1, bestJ = -1;
                    float best = float.NegativeInfinity;
                    for (int i = 1; i < Grid - 1; i++)
                        for (int j = 1; j < Grid - 1; j++)
                        {
                            if (mask[i, j] || !TouchesMask(i, j) || MakesPinch(i, j)) continue;
                            float x = i - middle, z = j - middle;
                            float score = Reach(Mathf.Atan2(z, x)) - Mathf.Sqrt(x * x + z * z) + Range(0f, 0.7f);
                            if (score > best) { best = score; bestI = i; bestJ = j; }
                        }
                    if (bestI < 0) return Fail("the blob of blocks ran out of room");
                    mask[bestI, bestJ] = true;
                    count++;
                }
                FillHoles();

                int minI = Grid, maxI = 0, minJ = Grid, maxJ = 0;
                count = 0;
                for (int i = 0; i < Grid; i++)
                    for (int j = 0; j < Grid; j++)
                    {
                        if (!mask[i, j]) continue;
                        count++;
                        minI = Mathf.Min(minI, i); maxI = Mathf.Max(maxI, i);
                        minJ = Mathf.Min(minJ, j); maxJ = Mathf.Max(maxJ, j);
                    }
                float fill = count / (float)((maxI - minI + 1) * (maxJ - minJ + 1));
                return fill <= 0.8f || Fail("the town came out too rectangular");
            }

            bool In(int i, int j) => i >= 0 && j >= 0 && i < Grid && j < Grid && mask[i, j];
            bool TouchesMask(int i, int j) => In(i - 1, j) || In(i + 1, j) || In(i, j - 1) || In(i, j + 1);

            /// <summary>Two blocks touching only at a corner would make the town's edge pass through one junction twice.</summary>
            bool MakesPinch(int i, int j)
            {
                for (int di = -1; di <= 1; di += 2)
                    for (int dj = -1; dj <= 1; dj += 2)
                        if (In(i + di, j + dj) && !In(i + di, j) && !In(i, j + dj)) return true;
                return false;
            }

            void FillHoles()
            {
                var outside = new bool[Grid, Grid];
                var stack = new Stack<(int, int)>();
                for (int i = 0; i < Grid; i++)
                {
                    stack.Push((i, 0)); stack.Push((i, Grid - 1));
                    stack.Push((0, i)); stack.Push((Grid - 1, i));
                }
                while (stack.Count > 0)
                {
                    var (i, j) = stack.Pop();
                    if (i < 0 || j < 0 || i >= Grid || j >= Grid || outside[i, j] || mask[i, j]) continue;
                    outside[i, j] = true;
                    stack.Push((i + 1, j)); stack.Push((i - 1, j));
                    stack.Push((i, j + 1)); stack.Push((i, j - 1));
                }
                for (int i = 0; i < Grid; i++)
                    for (int j = 0; j < Grid; j++)
                        if (!outside[i, j]) mask[i, j] = true;
            }

            // ------------------------------------------------------------ streets

            sealed class Edge
            {
                public int u, v, cellA, cellB = -1;
                public bool removed, used;
                public int Other(int node) => node == u ? v : u;
            }

            int Node(int i, int j) => i * (Grid + 1) + j;
            Vector3 NodePoint(int node) => lattice[node / (Grid + 1), node % (Grid + 1)];

            bool MakeStreets()
            {
                var edges = new List<Edge>();
                var byKey = new Dictionary<long, Edge>();
                var cellId = 0;
                void Side(int a, int b, int cell)
                {
                    long key = Mathf.Min(a, b) * 100000L + Mathf.Max(a, b);
                    if (byKey.TryGetValue(key, out Edge known)) { known.cellB = cell; return; }
                    var edge = new Edge { u = a, v = b, cellA = cell };
                    byKey[key] = edge;
                    edges.Add(edge);
                }
                for (int i = 0; i < Grid; i++)
                    for (int j = 0; j < Grid; j++)
                    {
                        if (!mask[i, j]) continue;
                        Side(Node(i, j), Node(i + 1, j), cellId);
                        Side(Node(i + 1, j), Node(i + 1, j + 1), cellId);
                        Side(Node(i + 1, j + 1), Node(i, j + 1), cellId);
                        Side(Node(i, j + 1), Node(i, j), cellId);
                        cellId++;
                    }

                var around = new Dictionary<int, List<Edge>>();
                foreach (Edge edge in edges)
                {
                    if (!around.TryGetValue(edge.u, out var atU)) around[edge.u] = atU = new List<Edge>();
                    if (!around.TryGetValue(edge.v, out var atV)) around[edge.v] = atV = new List<Edge>();
                    atU.Add(edge);
                    atV.Add(edge);
                }

                MergeBlocks(edges, around, cellId);

                var junctionNodes = new SortedSet<int>();
                foreach (var pair in around)
                    if (pair.Value.Count > 0 && !Dissolves(pair.Key, pair.Value)) junctionNodes.Add(pair.Key);
                foreach (int node in junctionNodes)
                    plan.junctions.Add(new Junction { position = NodePoint(node) });

                // A street runs from junction to junction, through the nodes that are only a slight bend.
                foreach (int start in junctionNodes)
                    foreach (Edge first in around[start])
                    {
                        if (first.used) continue;
                        var points = new List<Vector3>();
                        var bends = new List<int>();
                        Edge edge = first;
                        int from = start;
                        while (true)
                        {
                            edge.used = true;
                            int to = edge.Other(from);
                            AppendEdge(points, NodePoint(from), NodePoint(to));
                            if (junctionNodes.Contains(to)) break;
                            bends.Add(points.Count - 1);
                            Edge next = around[to][0] == edge ? around[to][1] : around[to][0];
                            from = to;
                            edge = next;
                        }
                        RoundBends(points, bends);
                        var bendPoints = new Vector3[points.Count - 2];
                        points.CopyTo(1, bendPoints, 0, bendPoints.Length);
                        plan.streets.Add(new StreetSegment { a = points[0], b = points[^1], bends = bendPoints });
                        streetLines.Add(points.ToArray());
                    }

                return CheckStreets();
            }

            void MergeBlocks(List<Edge> edges, Dictionary<int, List<Edge>> around, int cells)
            {
                var inner = new List<Edge>();
                foreach (Edge edge in edges) if (edge.cellB >= 0) inner.Add(edge);
                Shuffle(inner);
                var merged = new HashSet<int>();
                int left = Mathf.RoundToInt(cells * settings.mergedBlocks);
                foreach (Edge edge in inner)
                {
                    if (left <= 0) break;
                    if (merged.Contains(edge.cellA) || merged.Contains(edge.cellB)) continue;
                    if (around[edge.u].Count <= 2 || around[edge.v].Count <= 2) continue;
                    merged.Add(edge.cellA);
                    merged.Add(edge.cellB);
                    edge.removed = true;
                    around[edge.u].Remove(edge);
                    around[edge.v].Remove(edge);
                    left--;
                }
            }

            void Shuffle<T>(List<T> list)
            {
                for (int i = list.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (list[i], list[j]) = (list[j], list[i]);
                }
            }

            bool Dissolves(int node, List<Edge> at)
            {
                if (at.Count != 2) return false;
                Vector3 p = NodePoint(node);
                Vector3 one = NodePoint(at[0].Other(node)) - p, two = NodePoint(at[1].Other(node)) - p;
                return Vector3.Angle(one, -two) < DissolveTurn;
            }

            /// <summary>The line of a lattice edge: straight, or with a gentle swing between its straight ends.</summary>
            void AppendEdge(List<Vector3> points, Vector3 from, Vector3 to)
            {
                if (points.Count == 0) points.Add(from);
                Vector3 chord = to - from;
                float length = chord.magnitude;
                Vector3 direction = chord / length;
                float middle = length - 2f * Stub;
                if (middle >= 30f && rng.NextDouble() < settings.curvedStreets)
                {
                    float swing = middle * Range(0.05f, 0.085f) * (rng.Next(2) == 0 ? 1f : -1f);
                    Vector3 side = PolyLine.RightOf(direction);
                    // The rng is drawn the same whichever way the edge is walked: the walk order is fixed by the seed anyway.
                    int steps = Mathf.Max(2, Mathf.RoundToInt(middle / CurveStep));
                    for (int i = 0; i <= steps; i++)
                    {
                        float u = i / (float)steps;
                        float sin = Mathf.Sin(u * Mathf.PI);
                        points.Add(from + direction * (Stub + u * middle) + side * (swing * sin * sin));
                    }
                }
                points.Add(to);
            }

            /// <summary>Replaces each slight corner at a dissolved node by a short curve.</summary>
            static void RoundBends(List<Vector3> points, List<int> bends)
            {
                const float Reach = 14f;
                const int Steps = 5;
                for (int b = bends.Count - 1; b >= 0; b--)
                {
                    int at = bends[b];
                    Vector3 corner = points[at];
                    Vector3 before = points[at - 1], after = points[at + 1];
                    float reachBefore = Mathf.Min(Reach, Vector3.Distance(corner, before) * 0.8f);
                    float reachAfter = Mathf.Min(Reach, Vector3.Distance(corner, after) * 0.8f);
                    Vector3 p0 = corner + (before - corner).normalized * reachBefore;
                    Vector3 p2 = corner + (after - corner).normalized * reachAfter;
                    var curve = new List<Vector3>();
                    for (int i = 0; i <= Steps; i++)
                    {
                        float t = i / (float)Steps, u = 1f - t;
                        curve.Add(u * u * p0 + 2f * u * t * corner + t * t * p2);
                    }
                    points.RemoveAt(at);
                    points.InsertRange(at, curve);
                }
            }

            bool CheckStreets()
            {
                for (int j = 0; j < plan.junctions.Count; j++)
                {
                    var arms = plan.ArmsAt(j);
                    if (arms.Count < 2) return Fail("a dead end");
                    for (int i = 0; i < arms.Count; i++)
                    {
                        Vector3 one = arms[i].direction, two = arms[(i + 1) % arms.Count].direction;
                        float angle = Mathf.Repeat(Mathf.Atan2(two.z, two.x) * Mathf.Rad2Deg - Mathf.Atan2(one.z, one.x) * Mathf.Rad2Deg, 360f);
                        if (angle < (arms.Count == 2 ? MinCornerAngle : MinArmAngle)) return Fail("a junction with too sharp an angle");
                    }
                }
                for (int s = 0; s < plan.streets.Count; s++)
                    if (PolyLine.Length(streetLines[s]) - plan.SetbackAt(s, true) - plan.SetbackAt(s, false) < MinStreetLength)
                        return Fail("a street too short");
                return true;
            }

            // ------------------------------------------------------------ blocks

            bool MakeBlocks()
            {
                var seen = new HashSet<int>();
                int outerCount = 0;
                for (int s = 0; s < plan.streets.Count; s++)
                    for (int direction = 0; direction < 2; direction++)
                    {
                        int halfEdge = s * 2 + direction;
                        if (seen.Contains(halfEdge)) continue;
                        Block block = WalkBlock(halfEdge, seen);
                        if (block == null) return Fail("a block could not be walked round");
                        outerCount += block.outer ? 1 : 0;
                        blockList.Add(block);
                    }
                if (outerCount != 1) return Fail("the town's edge is not one line");
                foreach (Block block in blockList)
                {
                    if (block.outer) continue;
                    float radius = InnerRadius(block.front);
                    if (radius < MinBlockRadius) return Fail("a block too narrow");
                    block.maxDepth = Mathf.Min(block.maxDepth, radius - 1.5f);
                }
                return true;
            }

            /// <summary>Follows the streets round one block, always taking the next street on the left.</summary>
            Block WalkBlock(int start, HashSet<int> seen)
            {
                var center = new List<Vector3>();
                int halfEdge = start;
                for (int guard = plan.streets.Count * 2 + 1; guard > 0; guard--)
                {
                    seen.Add(halfEdge);
                    int street = halfEdge / 2;
                    bool forward = halfEdge % 2 == 0;
                    Vector3[] line = streetLines[street];
                    for (int i = 0; i < line.Length - 1; i++) center.Add(forward ? line[i] : line[line.Length - 1 - i]);

                    int junction = plan.JunctionAt(forward ? line[^1] : line[0]);
                    var arms = plan.ArmsAt(junction);
                    int back = -1;
                    for (int i = 0; i < arms.Count; i++)
                        if (arms[i].street == street && arms[i].atStart != forward) back = i;
                    JunctionArm next = arms[(back + arms.Count - 1) % arms.Count];
                    halfEdge = next.street * 2 + (next.atStart ? 0 : 1);
                    if (halfEdge == start) return Finish(center);
                }
                return null;
            }

            static Block Finish(List<Vector3> center)
            {
                var block = new Block { center = center, outer = PolyLine.SignedArea(center) < 0f };
                block.front = PolyLine.Offset(center, -B, true);
                block.perimeter = PolyLine.Length(block.front) + Vector3.Distance(block.front[^1], block.front[0]);
                block.unrolled = new List<Vector3>(block.front.Count * 2 + 1);
                block.unrolled.AddRange(block.front);
                block.unrolled.AddRange(block.front);
                block.unrolled.Add(block.front[0]);
                FindCorners(block);
                return block;
            }

            static void FindCorners(Block block)
            {
                List<Vector3> front = block.front;
                float along = 0f;
                for (int i = 0; i < front.Count; i++)
                {
                    Vector3 before = front[(i + front.Count - 1) % front.Count], at = front[i], after = front[(i + 1) % front.Count];
                    if (i > 0) along += Vector3.Distance(before, at);
                    float turn = Vector3.SignedAngle(at - before, after - at, Vector3.up);
                    if (Mathf.Abs(turn) < CornerTurn) continue;
                    // SignedAngle is clockwise from above, so a turn to the left (into the block) is negative.
                    float inner = 180f + turn;
                    float stretch = turn < 0f ? block.maxDepth / Mathf.Tan(Mathf.Max(inner, 30f) * 0.5f * Mathf.Deg2Rad) + 2f : 2.5f;
                    block.corners.Add(new Vector2(along, Mathf.Min(stretch, 26f)));
                }
            }

            /// <summary>The widest circle inside a polygon (4 m grid, then refined to 1 m): its radius and middle.</summary>
            static float InnerCircle(List<Vector3> polygon, out Vector3 centre)
            {
                float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                foreach (Vector3 p in polygon)
                {
                    minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                    minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
                }
                float best = 0f;
                centre = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);
                const float Step = 4f;
                for (float x = minX; x <= maxX; x += Step)
                    for (float z = minZ; z <= maxZ; z += Step)
                    {
                        var p = new Vector3(x, 0f, z);
                        if (!PolyLine.Contains(polygon, p)) continue;
                        float d = PolyLine.Distance(polygon, p, true);
                        if (d > best) { best = d; centre = p; }
                    }
                Vector3 coarse = centre;
                for (float x = coarse.x - Step; x <= coarse.x + Step; x += 1f)
                    for (float z = coarse.z - Step; z <= coarse.z + Step; z += 1f)
                    {
                        var p = new Vector3(x, 0f, z);
                        if (!PolyLine.Contains(polygon, p)) continue;
                        float d = PolyLine.Distance(polygon, p, true);
                        if (d > best) { best = d; centre = p; }
                    }
                return best;
            }

            static float InnerRadius(List<Vector3> polygon)
            {
                float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                foreach (Vector3 p in polygon)
                {
                    minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                    minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
                }
                float best = 0f;
                const float Step = 4f;
                for (float x = minX; x <= maxX; x += Step)
                    for (float z = minZ; z <= maxZ; z += Step)
                    {
                        var p = new Vector3(x, 0f, z);
                        if (PolyLine.Contains(polygon, p)) best = Mathf.Max(best, PolyLine.Distance(polygon, p, true));
                    }
                return best;
            }

            /// <summary>
            /// The boundary wall: everything within <see cref="WallBehind"/> of the building line of a street,
            /// with notches narrower than <c>CloseNotches</c> closed, traced on a grid of
            /// <c>Cell</c> metres (an offset of the streets' outline grows loops at every curve and bend).
            /// </summary>
            bool MakeBoundary()
            {
                const float Cell = 2f, CloseNotches = 16f;
                float reach = B + WallBehind;
                var box = new Bounds(streetLines[0][0], Vector3.zero);
                foreach (Vector3[] line in streetLines) foreach (Vector3 p in line) box.Encapsulate(p);
                box.Expand(2f * (reach + CloseNotches + 2f * Cell));
                int w = Mathf.CeilToInt(box.size.x / Cell), h = Mathf.CeilToInt(box.size.z / Cell);
                Vector3 Centre(int x, int z) => new(box.min.x + (x + 0.5f) * Cell, 0f, box.min.z + (z + 0.5f) * Cell);

                // Distance to the nearest street, then to the nearest cell outside the grown town.
                var toStreet = new float[w * h];
                for (int i = 0; i < toStreet.Length; i++) toStreet[i] = float.MaxValue;
                foreach (Vector3[] line in streetLines)
                    for (int i = 0; i + 1 < line.Length; i++)
                        for (float s = 0f, len = Vector3.Distance(line[i], line[i + 1]); s <= len; s += Cell * 0.5f)
                        {
                            Vector3 p = Vector3.Lerp(line[i], line[i + 1], len > 0f ? s / len : 0f);
                            int x = Mathf.FloorToInt((p.x - box.min.x) / Cell), z = Mathf.FloorToInt((p.z - box.min.z) / Cell);
                            toStreet[z * w + x] = 0f;
                        }
                Chamfer(toStreet, w, h, Cell);
                var toOutside = new float[w * h];
                for (int i = 0; i < toOutside.Length; i++) toOutside[i] = toStreet[i] < reach + CloseNotches ? float.MaxValue : 0f;
                Chamfer(toOutside, w, h, Cell);
                var inside = new bool[w * h];
                for (int i = 0; i < inside.Length; i++) inside[i] = toOutside[i] > CloseNotches;

                List<Vector3> loop = Trace(inside, w, h, Centre, Cell);
                if (loop == null) return Fail("no boundary round the town");
                List<Vector3> outline = null;
                for (float tolerance = 3f; tolerance >= 0.9f; tolerance -= 0.7f)
                {
                    outline = Simplify(loop, tolerance);
                    if (PolyLine.IsSimple(outline)) break;
                }
                foreach (Vector3[] line in streetLines)
                    foreach (Vector3 p in line)
                        if (!PolyLine.Contains(outline, p) || PolyLine.Distance(outline, p, true) < B + 2f) return Fail("the boundary cuts a street");

                plan.outline = new Outline { points = outline.ToArray() };
                for (int i = 0; i < outline.Count; i++)
                    plan.walls.Add(new Wall { a = outline[i], b = outline[(i + 1) % outline.Count], height = TownPlanSettings.WallHeight });

                var bounds = new Bounds(outline[0], Vector3.zero);
                foreach (Vector3 p in outline) bounds.Encapsulate(p);
                bounds.Expand(new Vector3(2f, 0f, 2f));
                plan.bounds = bounds;
                return true;
            }

            /// <summary>Two-pass chamfer distance transform: each cell's distance (m) to the nearest zero cell.</summary>
            static void Chamfer(float[] d, int w, int h, float cell)
            {
                float straight = cell, diagonal = cell * 1.41421f;
                void Relax(int i, int x, int z, float step)
                {
                    if (x < 0 || z < 0 || x >= w || z >= h) return;
                    float v = d[z * w + x] + step;
                    if (v < d[i]) d[i] = v;
                }
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = z * w + x;
                        Relax(i, x - 1, z, straight); Relax(i, x, z - 1, straight);
                        Relax(i, x - 1, z - 1, diagonal); Relax(i, x + 1, z - 1, diagonal);
                    }
                for (int z = h - 1; z >= 0; z--)
                    for (int x = w - 1; x >= 0; x--)
                    {
                        int i = z * w + x;
                        Relax(i, x + 1, z, straight); Relax(i, x, z + 1, straight);
                        Relax(i, x + 1, z + 1, diagonal); Relax(i, x - 1, z + 1, diagonal);
                    }
            }

            /// <summary>The longest loop of cell edges between inside and outside, counter-clockwise, through the edges' middles.</summary>
            static List<Vector3> Trace(bool[] inside, int w, int h, System.Func<int, int, Vector3> centre, float cell)
            {
                bool In(int x, int z) => x >= 0 && z >= 0 && x < w && z < h && inside[z * w + x];
                // Directed edges with the inside on their left, keyed by their start corner.
                var next = new Dictionary<long, List<long>>();
                long Corner(int x, int z) => (long)z * (w + 1) + x;
                void Edge(int x0, int z0, int x1, int z1)
                {
                    long a = Corner(x0, z0);
                    if (!next.TryGetValue(a, out var list)) next[a] = list = new List<long>();
                    list.Add(Corner(x1, z1));
                }
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                    {
                        if (!In(x, z)) continue;
                        if (!In(x, z - 1)) Edge(x, z, x + 1, z);
                        if (!In(x + 1, z)) Edge(x + 1, z, x + 1, z + 1);
                        if (!In(x, z + 1)) Edge(x + 1, z + 1, x, z + 1);
                        if (!In(x - 1, z)) Edge(x, z + 1, x, z);
                    }

                List<long> best = null;
                var starts = new List<long>(next.Keys);
                starts.Sort();
                foreach (long start in starts)
                {
                    if (!next.TryGetValue(start, out var first) || first.Count == 0) continue;
                    var loop = new List<long> { start };
                    long at = start;
                    for (int guard = 0; guard < w * h * 4; guard++)
                    {
                        if (!next.TryGetValue(at, out var options) || options.Count == 0) break;
                        long to = options[^1];
                        options.RemoveAt(options.Count - 1);
                        if (to == start) break;
                        loop.Add(to);
                        at = to;
                    }
                    if (best == null || loop.Count > best.Count) best = loop;
                }
                if (best == null || best.Count < 8) return null;

                Vector3 origin = centre(0, 0) - new Vector3(cell, 0f, cell) * 0.5f;
                var points = new List<Vector3>(best.Count);
                foreach (long c in best) points.Add(origin + new Vector3(c % (w + 1) * cell, 0f, c / (w + 1) * cell));
                // Cut the staircase: the middle of each edge.
                var smooth = new List<Vector3>(points.Count);
                for (int i = 0; i < points.Count; i++) smooth.Add((points[i] + points[(i + 1) % points.Count]) / 2f);
                if (PolyLine.SignedArea(smooth) < 0f) smooth.Reverse();
                return smooth;
            }

            /// <summary>Douglas-Peucker on a closed loop, split at its two farthest-apart points.</summary>
            static List<Vector3> Simplify(List<Vector3> loop, float tolerance)
            {
                int far = 0;
                float farthest = 0f;
                for (int i = 0; i < loop.Count; i++)
                {
                    float d = (loop[i] - loop[0]).sqrMagnitude;
                    if (d > farthest) { farthest = d; far = i; }
                }
                var keep = new bool[loop.Count];
                keep[0] = keep[far] = true;
                void Run(int from, int to)
                {
                    int n = loop.Count;
                    int span = (to - from + n) % n;
                    if (span < 2) return;
                    int index = -1;
                    float worst = tolerance;
                    for (int k = 1; k < span; k++)
                    {
                        int i = (from + k) % n;
                        float d = PolyLine.DistanceToSegment(loop[i], loop[from], loop[to]);
                        if (d > worst) { worst = d; index = i; }
                    }
                    if (index < 0) return;
                    keep[index] = true;
                    Run(from, index);
                    Run(index, to);
                }
                Run(0, far);
                Run(far, 0);
                var result = new List<Vector3>();
                for (int i = 0; i < loop.Count; i++) if (keep[i]) result.Add(loop[i]);
                return result;
            }

            // ------------------------------------------------------------ bars, hospital, prison

            void ChooseParks()
            {
                var inner = new List<Block>();
                foreach (Block block in blockList) if (!block.outer && !block.island) inner.Add(block);
                Shuffle(inner);
                for (int i = 0; i < settings.parks && i < inner.Count; i++) inner[i].park = true;
            }

            /// <summary>
            /// Picks the block for the island bar: the biggest ones first (with some chance), the first one
            /// <see cref="IslandCourse.Design"/> can lay a course in. Draws nothing when the island is off.
            /// </summary>
            bool ChooseIsland()
            {
                if (!settings.islandBar || settings.bars < 2) return true;
                var candidates = new List<(Block block, Vector3 centre, float key)>();
                foreach (Block block in blockList)
                {
                    if (block.outer) continue;
                    float radius = InnerCircle(block.front, out Vector3 centre);
                    if (radius < IslandCourse.MinBlockRadius) continue;
                    candidates.Add((block, centre, radius * Range(0.8f, 1f)));
                }
                candidates.Sort((a, b) => b.key.CompareTo(a.key));
                foreach (var (block, centre, _) in candidates)
                    for (int tries = 0; tries < 4; tries++)
                    {
                        IslandPlan design = IslandCourse.Design(block.front, centre, new Random(rng.Next()),
                            out Vector3 barPosition, out float barYaw, out _);
                        if (design == null) continue;
                        design.exists = true;
                        block.island = true;
                        islandDesign = design;
                        islandBarPosition = barPosition;
                        islandBarYaw = barYaw;
                        return true;
                    }
                return Fail("no block big enough for the island bar");
            }

            float DistanceToStreets(Vector3 point)
            {
                float best = float.PositiveInfinity;
                foreach (Vector3[] line in streetLines) best = Mathf.Min(best, PolyLine.Distance(line, point));
                return best;
            }

            bool PlaceModules()
            {
                const float CivicSpan = 37f, CivicDepth = 22.5f, BarSpan = 12.6f, BarDepth = 21f;
                List<Site> civic = FindSites(CivicSpan, CivicDepth, 1.2f);
                List<Site> bars = FindSites(BarSpan, BarDepth, 0.45f);

                var placed = new List<Vector3>();
                int streetBars = settings.bars - (islandDesign != null ? 1 : 0);
                // Prisons first, spread over the town: each takes the site farthest from the other prisons,
                // keeping a spacing derived from the town size (relaxed when the town has no such room).
                var prisonSpots = new List<Vector3>();
                float prisonSpacing = PrisonSpacing();
                for (int i = 0; i < settings.prisons; i++)
                {
                    bool taken = false;
                    for (float spacing = prisonSpacing; !taken; spacing = spacing > 1f ? spacing * 0.5f : 0f)
                    {
                        taken = Take(civic, LotKind.Prison, prisonSpots, spacing);
                        if (spacing <= 0f) break;
                    }
                    if (!taken) return Fail($"room for only {i} prisons");
                }
                placed.AddRange(prisonSpots);
                for (int i = 0; i < settings.hospitals; i++)
                    if (!Take(civic, LotKind.Hospital, placed, 0f)) return Fail("no room for a Hospital");
                if (islandDesign != null) placed.Add(islandBarPosition);
                for (int i = 0; i < streetBars; i++)
                    if (!Take(bars, LotKind.Bar, placed, MinBarSpacing)) return Fail($"room for only {i} bars");
                if (islandDesign != null)
                {
                    plan.lots.Add(new Lot { kind = LotKind.Bar, variant = 0, position = islandBarPosition, yaw = islandBarYaw });
                    islandDesign.bar = plan.lots.Count - 1;
                    plan.island = islandDesign;
                }
                return true;
            }

            /// <summary>Minimum distance between two prisons: a fraction of the town's larger extent.</summary>
            float PrisonSpacing()
            {
                var box = new Bounds(plan.outline.points[0], Vector3.zero);
                foreach (Vector3 p in plan.outline.points) box.Encapsulate(p);
                return Mathf.Max(box.size.x, box.size.z) * 0.3f;
            }

            List<Site> FindSites(float span, float depth, float maxSag)
            {
                var found = new List<Site>();
                foreach (Block block in blockList)
                {
                    if (block.park || block.island) continue;
                    for (float at = 0f; at < block.perimeter; at += 3f)
                        if (TrySite(block, at, span, depth, maxSag, out Site site)) found.Add(site);
                }
                return found;
            }

            bool TrySite(Block block, float at, float span, float depth, float maxSag, out Site site)
            {
                site = default;
                Vector3 a = PolyLine.At(block.unrolled, at, out _), b = PolyLine.At(block.unrolled, at + span, out _);
                Vector3 chord = b - a;
                if (chord.magnitude < span - 0.8f) return false; // round a corner
                foreach (Vector3 p in PolyLine.Slice(block.unrolled, at, at + span))
                    if (PolyLine.DistanceToSegment(p, a, b) > maxSag) return false;

                Vector3 facing = PolyLine.RightOf(chord);
                Vector3 back = -facing;
                // Everywhere on the footprint keeps clear of other streets by that street's houses too.
                float required = B + block.maxDepth + 1f;
                foreach (Vector3 corner in new[] { a, b, (a + b) / 2f })
                    foreach (float z in new[] { depth * 0.5f, depth })
                    {
                        float need = Mathf.Min(B + z, required) - 0.6f;
                        Vector3 point = corner + back * z;
                        if (DistanceToStreets(point) < need || !PolyLine.Contains(plan.outline.points, point)) return false;
                    }

                site = new Site
                {
                    block = block,
                    at = at,
                    span = span,
                    middle = (a + b) / 2f,
                    facing = facing,
                    footprint = new[] { a, b, b + back * depth, a + back * depth },
                };
                return true;
            }

            bool Take(List<Site> candidates, LotKind kind, List<Vector3> placed, float minSpacing)
            {
                int best = -1;
                float bestScore = float.NegativeInfinity;
                for (int i = 0; i < candidates.Count; i++)
                {
                    Site site = candidates[i];
                    if (!IsFree(site)) continue;
                    float distance = float.MaxValue;
                    foreach (Vector3 p in placed) distance = Mathf.Min(distance, Vector3.Distance(p, site.middle));
                    if (distance < minSpacing) continue;
                    float score = placed.Count == 0 ? Range(0f, 1f) : distance * Range(0.85f, 1f);
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                if (best < 0) return false;

                Site chosen = candidates[best];
                sites.Add(chosen);
                placed.Add(chosen.middle);
                chosen.block.reserved.Add(new Vector2(chosen.at - 0.4f, chosen.at + chosen.span + 0.4f));
                AddSolid(chosen.footprint);
                plan.lots.Add(new Lot
                {
                    kind = kind,
                    position = chosen.middle,
                    yaw = Quaternion.LookRotation(chosen.facing).eulerAngles.y,
                });
                return true;
            }

            bool IsFree(Site site)
            {
                foreach (Site other in sites)
                    if (PolyLine.Overlap(site.footprint, other.footprint)) return false;
                return true;
            }

            void AddSolid(Vector3[] outline)
            {
                var box = new Bounds(outline[0], Vector3.zero);
                foreach (Vector3 p in outline) box.Encapsulate(p);
                box.Expand(new Vector3(0.1f, 1f, 0.1f));
                solids.Add((outline, box));
            }

            // ------------------------------------------------------------ houses

            void FillWithHouses(Block block)
            {
                float p = block.perimeter;
                var arcs = new List<Vector2>();
                if (block.reserved.Count == 0)
                {
                    float start = Range(0f, p);
                    for (int guard = 0; guard < 64 && SkipCorners(block, start) != start; guard++) start = SkipCorners(block, start);
                    arcs.Add(new Vector2(start, start + p));
                }
                else
                {
                    block.reserved.Sort((a, b) => a.x.CompareTo(b.x));
                    for (int i = 0; i < block.reserved.Count; i++)
                    {
                        float from = block.reserved[i].y;
                        float to = i + 1 < block.reserved.Count ? block.reserved[i + 1].x : block.reserved[0].x + p;
                        if (to - from > 0f) arcs.Add(new Vector2(from, to));
                    }
                }
                foreach (Vector2 arc in arcs) FillArc(block, arc.x, arc.y);
            }

            void FillArc(Block block, float from, float to)
            {
                float at = from;
                while (to - at > 3f)
                {
                    float width = Range(14f, 26f);
                    if (to - at < width + 9f) { AddHouse(block, at, to); return; }
                    float cut = SkipCorners(block, at + width);
                    if (to - cut < 7f) { AddHouse(block, at, to); return; }
                    AddHouse(block, at, cut);
                    at = cut;
                }
            }

            /// <summary>A cut through a corner's stretch moves past it: the corner's house wraps round the corner.</summary>
            static float SkipCorners(Block block, float at)
            {
                float wrapped = Mathf.Repeat(at, block.perimeter);
                foreach (Vector2 corner in block.corners)
                {
                    float d = Mathf.DeltaAngle(wrapped / block.perimeter * 360f, corner.x / block.perimeter * 360f) / 360f * block.perimeter;
                    if (Mathf.Abs(d) < corner.y) return at + d + corner.y + 0.01f;
                }
                return at;
            }

            void AddHouse(Block block, float from, float to)
            {
                List<Vector3> front = PolyLine.Slice(block.unrolled, from + PartyGap, to - PartyGap);
                float length = PolyLine.Length(front);
                if (length < 4.5f) return;
                float depth = Mathf.Min(Range(10.5f, 14f), block.maxDepth);

                foreach (float factor in new[] { 1f, 0.75f, 0.55f, 0.4f })
                {
                    Vector3[] outline = Outline(front, depth * factor);
                    if (outline == null || !Fits(outline)) continue;
                    AddSolid(outline);
                    var doors = new List<Vector3> { PolyLine.At(front, length * Range(0.35f, 0.65f), out _) };
                    if (length > 30f) doors.Add(PolyLine.At(front, length * Range(0.8f, 0.9f), out _));
                    var house = new HousePlan
                    {
                        outline = outline,
                        frontPoints = front.Count,
                        floors = rng.Next(settings.minFloors, Mathf.Max(settings.minFloors, settings.maxFloors) + 1),
                        brick = rng.Next(settings.brickVariants),
                        seed = rng.Next(),
                        doors = doors.ToArray(),
                    };
                    // Where the walls will really have them, so the street furniture keeps off the stoops.
                    house.doors = TownHouse.PlaceDoors(house);
                    plan.houses.Add(house);
                    return;
                }
            }

            /// <summary>The front, then back along the same line further into the block.</summary>
            static Vector3[] Outline(List<Vector3> front, float depth)
            {
                List<Vector3> back = PolyLine.Offset(front, -depth, false);
                if (back.Count < 2) return null;
                var outline = new List<Vector3>(front);
                for (int i = back.Count - 1; i >= 0; i--) outline.Add(back[i]);
                return PolyLine.IsSimple(outline) ? outline.ToArray() : null;
            }

            bool Fits(Vector3[] outline)
            {
                var box = new Bounds(outline[0], Vector3.zero);
                foreach (Vector3 p in outline) box.Encapsulate(p);
                box.Expand(new Vector3(0.1f, 1f, 0.1f));
                foreach (var solid in solids)
                    if (solid.box.Intersects(box) && PolyLine.Overlap(outline, solid.outline)) return false;
                foreach (Vector3 p in outline)
                    if (DistanceToStreets(p) < B - 0.35f || !PolyLine.Contains(plan.outline.points, p)) return false;
                return true;
            }

            // ------------------------------------------------------------ the rest

            void PlantParks()
            {
                foreach (Block block in blockList)
                {
                    if (!block.park) continue;
                    plan.parks.Add(new Outline { points = block.front.ToArray() });
                    Bounds box = new(block.front[0], Vector3.zero);
                    foreach (Vector3 p in block.front) box.Encapsulate(p);
                    int trees = Mathf.Min(40, Mathf.RoundToInt(Mathf.Abs(PolyLine.SignedArea(block.front)) / 120f));
                    for (int i = 0, tries = 0; i < trees && tries < 800; tries++)
                    {
                        var at = new Vector3(Range(box.min.x, box.max.x), 0f, Range(box.min.z, box.max.z));
                        if (!PolyLine.Contains(block.front, at) || PolyLine.Distance(block.front, at, true) < 1f) continue;
                        plan.props.Add(new Prop { kind = PropKind.Tree, position = at, yaw = Range(0f, 360f) });
                        i++;
                    }
                }
            }

            /// <summary>Trees on the island behind the bar, and a street lamp at each front corner of its apron.</summary>
            void PlantIsland()
            {
                if (!plan.HasIsland) return;
                IslandPlan island = plan.island;
                Lot bar = plan.lots[island.bar];
                Vector3 facing = bar.Facing, right = bar.Rotation * Vector3.right;
                const float BarHalfWidth = 6.3f, BarDepth = 21f, Margin = 1.5f;
                var trees = new List<Vector3>();
                for (int tries = 0; trees.Count < 5 && tries < 400; tries++)
                {
                    float angle = Range(0f, Mathf.PI * 2f), reach = Mathf.Sqrt(Range(0f, 1f)) * (island.radius - 1.5f);
                    Vector3 at = island.center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * reach;
                    Vector3 local = at - bar.position;
                    float x = Vector3.Dot(local, right), z = Vector3.Dot(local, facing);
                    bool inBar = Mathf.Abs(x) < BarHalfWidth + Margin && z > -BarDepth - Margin && z < Margin;
                    if (z > 0f || inBar) continue; // the back half of the island only
                    bool crowded = false;
                    foreach (Vector3 other in trees) if ((other - at).magnitude < 3f) crowded = true;
                    if (crowded) continue;
                    trees.Add(at);
                    plan.props.Add(new Prop { kind = PropKind.Tree, position = at, yaw = Range(0f, 360f) });
                }
                foreach (float side in new[] { -1f, 1f })
                    plan.props.Add(new Prop
                    {
                        kind = PropKind.StreetLamp,
                        position = bar.position + right * (side * (BarHalfWidth + 1f)) + facing * 0.5f + Vector3.up * TownPlan.SidewalkHeight,
                        yaw = bar.yaw,
                    });
            }

            /// <summary>Players start on the sidewalk in front of a random bar, the Irish pub, looking at it.</summary>
            void ChooseSpawn()
            {
                var bars = new List<int>();
                for (int i = 0; i < plan.lots.Count; i++)
                    if (plan.lots[i].kind == LotKind.Bar && !(plan.HasIsland && i == plan.island.bar)) bars.Add(i);
                plan.spawnBar = bars[rng.Next(bars.Count)];
                Lot bar = plan.lots[plan.spawnBar];
                bar.variant = 1;
                plan.lots[plan.spawnBar] = bar;
                plan.spawnPoint = bar.position + bar.Facing * 1.6f + Vector3.up * TownPlan.SidewalkHeight;
                plan.spawnYaw = bar.yaw + 180f;
            }
        }
    }
}
