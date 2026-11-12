using System;
using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Town
{
    public enum CoursePieceKind { Deck, Plank, Post, Crate, Barrel, Ramp, Step }

    /// <summary>
    /// One thing to stand on in the island bar's obstacle course. <see cref="center"/> is the middle of the
    /// standable top face (world), <see cref="size"/> is x across, y thickness (Post/Barrel: height, Step: from the
    /// basin floor to the tread), z along travel (Post/Barrel: x is the diameter). The rotation is
    /// <c>Quaternion.Euler(pitch, yaw, roll)</c>; a Ramp rises along its travel when <see cref="pitch"/> is negative.
    /// </summary>
    [Serializable]
    public struct CoursePiece
    {
        public CoursePieceKind kind;
        public Vector3 center;
        public Vector3 size;
        public float yaw, pitch, roll;

        public readonly bool IsRound => kind is CoursePieceKind.Post or CoursePieceKind.Barrel;
        public readonly Quaternion Rotation => Quaternion.Euler(pitch, yaw, roll);
        public readonly Vector3 Forward => new(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
        public readonly Vector3 Right => new(Mathf.Cos(yaw * Mathf.Deg2Rad), 0f, -Mathf.Sin(yaw * Mathf.Deg2Rad));

        /// <summary>How much a Ramp climbs from its low to its high end (0 for the others).</summary>
        public readonly float Rise => kind == CoursePieceKind.Ramp ? -size.z * Mathf.Sin(pitch * Mathf.Deg2Rad) : 0f;
        /// <summary>The height where travel enters the piece (a Ramp: its low end).</summary>
        public readonly float EntryTop => center.y - Rise * 0.5f;
        /// <summary>The height where travel leaves the piece (a Ramp: its high end).</summary>
        public readonly float ExitTop => center.y + Rise * 0.5f;
        public readonly float HighestTop => Mathf.Max(EntryTop, ExitTop);

        /// <summary>Half the length along <see cref="Forward"/> that the piece covers seen from above.</summary>
        public readonly float HalfLength => IsRound ? size.x * 0.5f : size.z * 0.5f * (kind == CoursePieceKind.Ramp ? Mathf.Cos(pitch * Mathf.Deg2Rad) : 1f);

        /// <summary>The outline seen from above, counter-clockwise (a round piece: a 12-gon), y = 0.</summary>
        public readonly Vector3[] Footprint()
        {
            Vector3 c = new(center.x, 0f, center.z);
            if (IsRound)
            {
                var ring = new Vector3[12];
                for (int i = 0; i < ring.Length; i++)
                {
                    float a = i * Mathf.PI * 2f / ring.Length;
                    ring[i] = c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (size.x * 0.5f);
                }
                return ring;
            }
            Vector3 r = Right * (size.x * 0.5f), f = Forward * HalfLength;
            return new[] { c - r - f, c + r - f, c + r + f, c - r + f };
        }
    }

    /// <summary>A spot where a player is put back: world position (y on the surface) and the way they face.</summary>
    [Serializable]
    public struct CoursePoint
    {
        public Vector3 position;
        public float yaw;
    }

    /// <summary>
    /// The island bar of a generated town: a sunken basin in one block, a round island with the bar and a
    /// stepping-stone course through the water (<see cref="IslandCourse.Design"/>). All Y values are world heights;
    /// the street is at 0.
    /// </summary>
    [Serializable]
    public class IslandPlan
    {
        /// <summary>Unity never keeps a serializable class field null, so "no island" is an explicit flag.</summary>
        public bool exists;
        /// <summary>Index in <see cref="TownPlan.lots"/>.</summary>
        public int bar = -1;
        /// <summary>Island centre, y = 0.</summary>
        public Vector3 center;
        /// <summary>Island wall radius.</summary>
        public float radius;
        /// <summary>Basin edge, counter-clockwise; vertex k lies on the ray at 360 degrees * k / N from <see cref="center"/>.</summary>
        public Vector3[] pond;
        public float waterLevel = -IslandCourse.WaterBelowGround;
        public float bottom = -(IslandCourse.WaterBelowGround + IslandCourse.Depth);
        /// <summary>The bank point at the top of the start stairs (the railing gap), y = 0.</summary>
        public Vector3 gate;
        /// <summary>Respawn: on the pier.</summary>
        public CoursePoint start;
        public CoursePoint[] checkpoints;
        /// <summary>On the bank outside the gate.</summary>
        public CoursePoint exit;
        /// <summary>In course order, stairs included (kind Step): start stairs down, pier ... landing, island stairs up.</summary>
        public List<CoursePiece> pieces = new();
        /// <summary>x, z = pole foot, y = lamp base height.</summary>
        public Vector3[] lanterns;
        /// <summary>An open polyline along the bank, the gate gap left out.</summary>
        public Vector3[] railing;
        /// <summary>Index of the piece that follows the long sprint jump, -1 when none.</summary>
        public int sprintPiece = -1;

        /// <summary>The unit direction from the centre to <see cref="pond"/> vertex <paramref name="k"/>.</summary>
        public Vector3 PondDirection(int k)
        {
            float a = Mathf.PI * 2f * k / pond.Length;
            return new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        }

        /// <summary>The island wall sampled at the same angles as <see cref="pond"/> (same vertex count).</summary>
        public Vector3[] IslandOutline()
        {
            var outline = new Vector3[pond.Length];
            for (int k = 0; k < outline.Length; k++) outline[k] = center + PondDirection(k) * radius;
            return outline;
        }

        public bool InPond(Vector3 p) => pond != null && PolyLine.Contains(pond, p);
    }
}
