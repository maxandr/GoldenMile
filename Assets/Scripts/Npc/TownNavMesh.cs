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
            NavMeshBuilder.CollectSources(town, ~0, NavMeshCollectGeometry.PhysicsColliders, 0,
                new List<NavMeshBuildMarkup>(), sources);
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
    }
}
