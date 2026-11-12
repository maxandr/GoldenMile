using System.Collections.Generic;
using GoldenMile.Town;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// The town's NavMesh, built from its colliders, with the sidewalks and zebras marked from the plan
    /// as their own area (<see cref="Pedestrians"/>). The server builds it when a game starts
    /// (<see cref="NpcSpawner"/>); the town generator builds the same one to check the town can be walked.
    /// </summary>
    public static class TownNavMesh
    {
        public static NavMeshData Build(Transform town, TownPlan plan, float agentRadius, float agentHeight, float agentClimb, float agentSlope)
        {
            var sources = new List<NavMeshBuildSource>();
            // The island bar's basin, course and railing (its subtree) are for players only: Not Walkable,
            // so the basin floor never becomes NavMesh. The bar itself is a separate module outside this subtree.
            var markups = new List<NavMeshBuildMarkup>();
            Transform island = town.Find(IslandAssembler.RootName);
            if (island != null)
                markups.Add(new NavMeshBuildMarkup
                {
                    root = island,
                    overrideArea = true,
                    area = NavMesh.GetAreaFromName("Not Walkable"),
                    applyToChildren = true,
                });
            NavMeshBuilder.CollectSources(town, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);
            var bounds = new Bounds(town.position, Vector3.zero);
            foreach (var c in town.GetComponentsInChildren<Collider>()) bounds.Encapsulate(c.bounds);
            bounds.Expand(2f);

            // The sidewalks and zebras, at street level only (not the floors and roofs above them).
            foreach (PedestrianArea area in plan.PedestrianAreas())
                sources.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.ModifierBox,
                    area = Pedestrians.Area,
                    transform = Matrix4x4.TRS(area.center, area.Rotation, Vector3.one),
                    size = new Vector3(area.size.x, 1f, area.size.z),
                });

            // Default agent type, sized to the characters so they fit through the bar door.
            var settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = agentRadius;
            settings.agentHeight = agentHeight;
            settings.agentClimb = agentClimb;
            settings.agentSlope = agentSlope;
            return NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
        }

        /// <summary>
        /// Can <paramref name="to"/> be walked to from <paramref name="from"/> on the loaded NavMesh? One
        /// <see cref="NavMesh.CalculatePath(Vector3, Vector3, NavMeshQueryFilter, NavMeshPath)"/> is not
        /// enough across a whole town: its search has a fixed node budget (a few thousand polygons) and gives up
        /// with a partial path on a long walk even when the way is open. So a partial path is followed
        /// on from its end, leg by leg, as long as each leg ends nearer the goal; a place that is really
        /// cut off stops that at once (the first leg already ends at the nearest point that can be reached).
        /// </summary>
        public static bool CanWalk(Vector3 from, Vector3 to, NavMeshQueryFilter filter, NavMeshPath path, int maxLegs = 32)
        {
            Vector3 at = from;
            for (int leg = 0; leg < maxLegs; leg++)
            {
                if (!NavMesh.CalculatePath(at, to, filter, path)) return false;
                if (path.status == NavMeshPathStatus.PathComplete) return true;
                if (path.status == NavMeshPathStatus.PathInvalid || path.corners.Length == 0) return false;
                Vector3 end = path.corners[path.corners.Length - 1];
                if (Vector3.Distance(end, to) > Vector3.Distance(at, to) - 0.5f) return false; // no nearer: cut off
                at = end;
            }
            return false;
        }
    }
}
