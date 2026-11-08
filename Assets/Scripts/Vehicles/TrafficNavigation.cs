using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// The cars' NavMesh: a runtime agent type of its own, baked by the server from the town's
    /// colliders for the session (TrafficSpawner owns it). It only gives paths: CarDriver steers
    /// along them itself. Everything above road level is marked not walkable and the climb is
    /// lower than the curb, so the sidewalks are not on it: cars stay on the roads and the open
    /// ground.
    /// </summary>
    public sealed class TrafficNavigation : IDisposable
    {
        /// <summary>Highest step a car takes (m). The curb is 0.13-0.15 m above the road.</summary>
        const float Climb = 0.08f;
        /// <summary>Fine enough voxels to tell the curb step from the road.</summary>
        const float VoxelSize = 0.1f;
        /// <summary>Surfaces higher than this (m) are not for cars; the road is at 0.02, the sidewalk at 0.15.</summary>
        const float MaxSurface = 0.09f;
        const int NotWalkable = 1;

        NavMeshData data;
        NavMeshDataInstance instance;
        readonly NavMeshBuildSettings settings;
        readonly Bounds bounds;
        readonly System.Random random = new(7391);
        public int AgentType => settings.agentTypeID;
        public NavMeshQueryFilter Filter => new() { agentTypeID = AgentType, areaMask = NavMesh.AllAreas };
        public bool Valid => instance.valid;

        /// <param name="radius">How far the middle of a car keeps from the curbs and walls (m).</param>
        public TrafficNavigation(Transform town, float radius)
        {
            settings = NavMesh.CreateSettings();
            settings.agentRadius = radius;
            settings.agentHeight = 2f;
            settings.agentClimb = Climb;
            settings.agentSlope = 18f;
            settings.overrideVoxelSize = true;
            settings.voxelSize = VoxelSize;
            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(town, ~0, NavMeshCollectGeometry.PhysicsColliders, 0,
                new List<NavMeshBuildMarkup>(), sources);
            bounds = new Bounds(town.position, Vector3.zero);
            foreach (var collider in town.GetComponentsInChildren<Collider>())
                if (!collider.isTrigger) bounds.Encapsulate(collider.bounds);
            bounds.Expand(2f);
            // Nothing above road level is for cars: the sidewalks (the curb is a step, but their
            // corners at the crossings join the road), floors, roofs. Only the road (0.02 m) and
            // the open ground (0 m) stay walkable.
            sources.Add(new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.ModifierBox,
                area = NotWalkable,
                transform = Matrix4x4.Translate(new Vector3(bounds.center.x, (MaxSurface + bounds.max.y + 1f) / 2f, bounds.center.z)),
                size = new Vector3(bounds.size.x, bounds.max.y + 1f - MaxSurface, bounds.size.z),
            });
            data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (data != null) instance = NavMesh.AddNavMeshData(data);
        }

        public bool Sample(Vector3 position, out Vector3 result, float maxDistance = 4f)
        {
            result = position;
            if (!instance.valid || !NavMesh.SamplePosition(position, out var hit, maxDistance, Filter)) return false;
            result = hit.position;
            return true;
        }

        /// <summary>Moves from <paramref name="from"/> towards <paramref name="to"/> on the mesh; stops at its edge.</summary>
        public bool Raycast(Vector3 from, Vector3 to, out NavMeshHit hit) => NavMesh.Raycast(from, to, out hit, Filter);

        /// <summary>
        /// A complete path from <paramref name="from"/> to a random point at least 15 m away;
        /// with <paramref name="forward"/>, preferably one that sets off ahead (within 75°).
        /// </summary>
        public bool TryDestination(Vector3 from, NavMeshPath path, Vector3 forward = default)
        {
            Vector3 fallback = default;
            bool haveFallback = false;
            for (int i = 0; i < 20; i++)
            {
                var candidate = new Vector3(Mathf.Lerp(bounds.min.x, bounds.max.x, (float)random.NextDouble()),
                    from.y, Mathf.Lerp(bounds.min.z, bounds.max.z, (float)random.NextDouble()));
                if (!Sample(candidate, out var point) || Mathf.Abs(point.y - from.y) > 1f
                    || Vector3.Distance(point, from) < 15f) continue;
                if (!NavMesh.CalculatePath(from, point, Filter, path)
                    || path.status != NavMeshPathStatus.PathComplete) continue;
                if (forward == default || Vector3.Angle(forward, Departure(path.corners)) < 75f) return true;
                if (!haveFallback) { fallback = point; haveFallback = true; }
            }
            return haveFallback && NavMesh.CalculatePath(from, fallback, Filter, path)
                   && path.status == NavMeshPathStatus.PathComplete;
        }

        /// <summary>Which way a path sets off: towards its first point at least 3 m away.</summary>
        public static Vector3 Departure(Vector3[] corners)
        {
            for (int i = 1; i < corners.Length; i++)
            {
                Vector3 d = corners[i] - corners[0];
                d.y = 0f;
                if (d.sqrMagnitude > 9f || i == corners.Length - 1) return d;
            }
            return Vector3.zero;
        }

        /// <summary>
        /// A free spot connected to <paramref name="origin"/>, no car within <paramref name="spacing"/>,
        /// facing along a path out of it.
        /// </summary>
        public bool TrySpawn(Vector3 origin, float spacing, out Pose pose)
        {
            pose = default;
            var path = new NavMeshPath();
            for (int i = 0; i < 80; i++)
            {
                var candidate = new Vector3(Mathf.Lerp(bounds.min.x, bounds.max.x, (float)random.NextDouble()),
                    origin.y, Mathf.Lerp(bounds.min.z, bounds.max.z, (float)random.NextDouble()));
                if (!Sample(candidate, out var point) || Mathf.Abs(point.y - origin.y) > 1f) continue;
                if (!NavMesh.CalculatePath(origin, point, Filter, path)
                    || path.status != NavMeshPathStatus.PathComplete) continue;
                bool occupied = false;
                foreach (var collider in Physics.OverlapSphere(point + Vector3.up, spacing, ~0, QueryTriggerInteraction.Ignore))
                    if (collider.GetComponentInParent<CarDriver>() != null) { occupied = true; break; }
                if (occupied || !TryDestination(point, path)) continue;
                var corners = path.corners;
                if (corners.Length < 2) continue;
                Vector3 direction = corners[1] - point;
                direction.y = 0f;
                if (direction.sqrMagnitude < 0.001f) continue;
                pose = new Pose(point, Quaternion.LookRotation(direction));
                return true;
            }
            return false;
        }

        public void Dispose()
        {
            if (instance.valid) instance.Remove();
            if (data != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(data);
                else UnityEngine.Object.DestroyImmediate(data);
            }
            data = null;
            NavMesh.RemoveSettings(AgentType);
        }
    }
}
