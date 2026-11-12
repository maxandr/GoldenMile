using System.Collections.Generic;
using GoldenMile.Town;
using GoldenMile.Town.Walls;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    public enum EntranceKind { House, Bar, Hospital, Prison }

    /// <summary>A door the townsfolk come out of and go into (server only).</summary>
    public sealed class Entrance
    {
        public EntranceKind kind;
        /// <summary>The middle of the doorway (a house door's sill, a lot's front).</summary>
        public Vector3 door;
        /// <summary>Out of the building, horizontal.</summary>
        public Vector3 outward;
        /// <summary>On the sidewalk in front of it, at the foot of the stoop.</summary>
        public Vector3 street;
        /// <summary>A bar's: a spot inside, by the counter.</summary>
        public Vector3 inside;
        /// <summary>A house door that opens, with a vestibule (generated towns); null: people just appear and vanish at the door.</summary>
        public HouseDoor houseDoor;
        /// <summary>Someone is going through it until then (Time.time).</summary>
        public float busyUntil;

        public bool IsBusy => Time.time < busyUntil;
    }

    /// <summary>
    /// The doors of the town, gathered on the server once its NavMesh is built: every house door that
    /// opens (<see cref="HouseDoor.All"/>: generated towns build them from the plan on every machine),
    /// or the house lots of a town without them, and the bars, the hospital and the prison of the plan.
    /// Only doors whose street spot can be walked to from <c>origin</c> are kept.
    /// </summary>
    public static class TownEntrances
    {
        /// <summary>How far in front of a doorway its street spot is (past the stoop's 1.12 m steps).</summary>
        public const float StreetDistance = 1.7f;

        public static List<Entrance> Build(TownPlan plan, Vector3 origin)
        {
            var result = new List<Entrance>();
            var sidewalk = Pedestrians.Filter();
            var anywhere = new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas };
            var path = new NavMeshPath();

            bool Reachable(Vector3 to, NavMeshQueryFilter filter) => TownNavMesh.CanWalk(origin, to, filter, path);

            bool OnSidewalk(Vector3 near, out Vector3 point)
            {
                point = near;
                if (!NavMesh.SamplePosition(near, out var hit, 2.5f, sidewalk) || !Reachable(hit.position, sidewalk)) return false;
                point = hit.position;
                return true;
            }

            foreach (HouseDoor door in HouseDoor.All)
            {
                Vector3 outward = Flat(door.Outward);
                if (!OnSidewalk(door.Sill + outward * StreetDistance, out Vector3 street)) continue;
                result.Add(new Entrance { kind = EntranceKind.House, door = door.Sill, outward = outward, street = street, houseDoor = door });
            }

            for (int i = 0; i < plan.lots.Count; i++)
            {
                // The island bar is out of the townsfolk's reach (a basin and a course for players).
                if (plan.HasIsland && i == plan.island.bar) continue;
                Lot lot = plan.lots[i];
                Vector3 outward = Flat(lot.Facing);
                EntranceKind kind;
                switch (lot.kind)
                {
                    case LotKind.Bar: kind = EntranceKind.Bar; break;
                    case LotKind.Hospital: kind = EntranceKind.Hospital; break;
                    case LotKind.Prison: kind = EntranceKind.Prison; break;
                    // A town without doors that open: the house lots' fronts.
                    case LotKind.House when HouseDoor.All.Count == 0: kind = EntranceKind.House; break;
                    default: continue;
                }
                if (!OnSidewalk(lot.position + outward * StreetDistance, out Vector3 street)) continue;
                var entrance = new Entrance { kind = kind, door = lot.position, outward = outward, street = street };
                if (kind == EntranceKind.Bar)
                {
                    // Behind the front, about the middle of the room (the bar module is 19 m deep).
                    if (!NavMesh.SamplePosition(lot.position - outward * 6f, out var hit, 4f, anywhere) || !Reachable(hit.position, anywhere)) continue;
                    entrance.inside = hit.position;
                }
                result.Add(entrance);
            }
            return result;
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }
    }
}
