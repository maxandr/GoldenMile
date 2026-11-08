using System;
using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Town
{
    public enum LotKind { House, Bar, EndBlock, Hospital, Prison }

    public enum PropKind { StreetLamp, Tree, Hydrant }

    /// <summary>
    /// A building plot. <see cref="position"/> is the middle of the building's front on the
    /// building line (ground level); <see cref="yaw"/> turns the module (which faces +Z, towards
    /// its street) to face the street. <see cref="variant"/> picks the module from the kit's list.
    /// A hospital or prison lot stands for <see cref="TownPlanSettings.CivicLots"/> plots side by side.
    /// </summary>
    [Serializable]
    public struct Lot
    {
        public LotKind kind;
        public int variant;
        public Vector3 position;
        public float yaw;

        public Quaternion Rotation => Quaternion.Euler(0f, yaw, 0f);
        public Vector3 Facing => Rotation * Vector3.forward;
        public bool IsCivic => kind is LotKind.Hospital or LotKind.Prison;
        public bool IsIrishPub => kind == LotKind.Bar && variant == 1;
    }

    [Serializable]
    public struct Prop
    {
        public PropKind kind;
        public Vector3 position;
        public float yaw;
    }

    /// <summary>A straight piece of street between two junctions or a junction and a dead end (centre line).</summary>
    [Serializable]
    public struct StreetSegment
    {
        public Vector3 a, b;
    }

    /// <summary>A crossing of two streets; <see cref="arms"/> says which way streets leave it (E, N, W, S bits).</summary>
    [Serializable]
    public struct Junction
    {
        public const int East = 1, North = 2, West = 4, South = 8;
        public Vector3 position;
        public int arms;
    }

    [Serializable]
    public struct Wall
    {
        public Vector3 a, b;
        public float height;
    }

    /// <summary>
    /// Everything the town is made of, as data: streets, building plots, street furniture, the
    /// boundary and the spawn point. <see cref="TownPlanner"/> computes it from a seed;
    /// <see cref="TownAssembler"/> turns it into GameObjects from a <see cref="TownKit"/>.
    /// Keeping the plan separate from the geometry is what lets the town later be generated at
    /// runtime from a seed shared over the network (Docs/Decisions/0002-modular-town.md).
    /// </summary>
    [Serializable]
    public class TownPlan
    {
        // Street cross-section, measured from the original Blender street (metres from the centre line).
        public const float RoadHalfWidth = 4f;
        public const float CurbHalfWidth = 4.25f;
        public const float SidewalkHalfWidth = 7.6f;
        public const float BuildingLine = 6.45f;
        public const float RoadHeight = 0.02f;
        public const float CurbHeight = 0.17f;
        public const float SidewalkHeight = 0.15f;
        /// <summary>Zebra crossings start and end this far inside the junction's arm (from the road's corner and the sidewalk's edge).</summary>
        public const float ZebraInset = 0.6f;
        /// <summary>How far from the curb people walk on the sidewalk, so nobody's body hangs over the road.</summary>
        public const float CurbClearance = 0.3f;

        public int seed;
        public Bounds bounds;
        public List<StreetSegment> streets = new();
        public List<Junction> junctions = new();
        public List<Lot> lots = new();
        public List<Prop> props = new();
        public List<Wall> walls = new();
        public Vector3 spawnPoint;
        public float spawnYaw;
        /// <summary>Index in <see cref="lots"/> of the bar the players start in front of.</summary>
        public int spawnBar = -1;

        /// <summary>Is there a junction at this point of a street's centre line?</summary>
        public bool IsJunction(Vector3 point)
        {
            foreach (var j in junctions)
                if ((j.position - point).sqrMagnitude < 0.01f) return true;
            return false;
        }

        /// <summary>
        /// Where people may walk outdoors: the sidewalks, their corners at the junctions and the zebra
        /// crossings joining them, as flat axis-aligned boxes (y = 0, overlapping where they join).
        /// Buildings standing on them are not cut out.
        /// </summary>
        public List<Bounds> PedestrianAreas()
        {
            const float R = RoadHalfWidth, S = SidewalkHalfWidth, Inner = CurbHalfWidth + CurbClearance;
            var areas = new List<Bounds>();

            void Add(Vector3 origin, Vector3 dir, float t0, float t1, float c0, float c1)
            {
                Vector3 right = Vector3.Cross(Vector3.up, dir);
                var box = new Bounds(origin + dir * t0 + right * c0, Vector3.zero);
                box.Encapsulate(origin + dir * t1 + right * c1);
                areas.Add(box);
            }

            foreach (var seg in streets)
            {
                Vector3 dir = seg.b - seg.a;
                float len = dir.magnitude;
                dir /= len;
                float t0 = IsJunction(seg.a) ? S : 0f;
                float t1 = IsJunction(seg.b) ? len - S : len;
                if (t1 <= t0) continue;
                Add(seg.a, dir, t0, t1, Inner, S);
                Add(seg.a, dir, t0, t1, -S, -Inner);
            }

            var dirs = new[] { Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
            var bits = new[] { Junction.East, Junction.North, Junction.West, Junction.South };
            foreach (var j in junctions)
                for (int i = 0; i < 4; i++)
                {
                    Vector3 d = dirs[i];
                    Add(j.position, d, Inner, S, Inner, S); // the corner to the right of this arm
                    if ((j.arms & bits[i]) != 0)
                        Add(j.position, d, R + ZebraInset, S - ZebraInset, -Inner - 0.1f, Inner + 0.1f); // the zebra, into the corners on both sides
                    else
                        Add(j.position, d, Inner, S, -Inner, Inner); // no street this way: sidewalk right across
                }
            return areas;
        }
    }
}
