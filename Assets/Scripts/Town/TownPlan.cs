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
    /// boundary, car routes and the spawn point. <see cref="TownPlanner"/> computes it from a seed;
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
        public const float LaneOffset = 1.9f;

        public int seed;
        public Bounds bounds;
        public List<StreetSegment> streets = new();
        public List<Junction> junctions = new();
        public List<Lot> lots = new();
        public List<Prop> props = new();
        public List<Wall> walls = new();
        /// <summary>Closed loops for cars (world X/Z points, right-hand traffic).</summary>
        public List<Vector3[]> carRoutes = new();
        public Vector3 spawnPoint;
        public float spawnYaw;
        /// <summary>Index in <see cref="lots"/> of the bar the players start in front of.</summary>
        public int spawnBar = -1;
    }
}
