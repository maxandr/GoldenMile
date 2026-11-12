using GoldenMile.Gameplay;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Server: sidewalk spots round the players for the game events that bring walkers into town
    /// (<see cref="PatrolEvent"/>, <see cref="PoliceEvent"/>), and where to send them again.
    /// </summary>
    public static class SidewalkSpots
    {
        /// <summary>
        /// A sidewalk spot out of sight of every player yet within reach of one (<see cref="PlayerPresence.IsSpawnSpot"/>),
        /// walkable from where that player is. False when there is no NavMesh yet, no player, or no such spot found.
        /// </summary>
        public static bool TryFindSpawn(out Vector3 spot)
        {
            spot = default;
            if (!PlayerPresence.TryRandom(out Vector3 player)) return false;
            var filter = Pedestrians.Filter();
            if (!NavMesh.SamplePosition(player, out NavMeshHit origin, 25f, filter)) return false;

            var path = new NavMeshPath();
            for (int i = 0; i < 8; i++)
            {
                Vector2 dir = Random.insideUnitCircle.normalized;
                float distance = Random.Range(PlayerPresence.SpawnMin + 5f, PlayerPresence.SpawnMax - 5f);
                Vector3 candidate = player + new Vector3(dir.x, 0f, dir.y) * distance;
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3f, filter)) continue;
                if (!PlayerPresence.IsSpawnSpot(hit.position)) continue;
                if (!NavMesh.CalculatePath(origin.position, hit.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                spot = hit.position;
                return true;
            }
            return false;
        }

        /// <summary>The position of the player nearest to <paramref name="point"/>; false with none.</summary>
        public static bool TryNearestPlayer(Vector3 point, out Vector3 player)
        {
            player = default;
            float best = float.MaxValue;
            foreach (Vector3 p in PlayerPresence.Positions)
            {
                float dx = p.x - point.x, dz = p.z - point.z;
                float d = dx * dx + dz * dz;
                if (d < best) { best = d; player = p; }
            }
            return best != float.MaxValue;
        }

        /// <summary>
        /// A sidewalk spot reachable from <paramref name="from"/> and away from the players, in the direction
        /// <paramref name="from"/> lies from the nearest one; false if none found (e.g. the edge of town).
        /// </summary>
        public static bool TryFindAway(Vector3 from, out Vector3 spot)
        {
            spot = from;
            Vector3 dir = Vector3.forward;
            if (TryNearestPlayer(from, out Vector3 player))
            {
                Vector3 away = from - player;
                away.y = 0f;
                if (away.sqrMagnitude > 0.01f) dir = away.normalized;
            }
            else
            {
                Vector2 r = Random.insideUnitCircle.normalized;
                dir = new Vector3(r.x, 0f, r.y);
            }
            foreach (float distance in new[] { 120f, 80f, 50f })
                if (NpcWander.TryRandomPoint(from + dir * distance, 30f, from, out spot)) return true;
            spot = from;
            return false;
        }
    }
}
