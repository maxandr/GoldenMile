using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Server: where the players are, for everything that lives only round them (the "life zone"):
    /// townsfolk, cars, hooligans and the game events. Nothing is kept alive beyond the fog: whatever is
    /// further than <see cref="CullRadius"/> from every player is removed by whoever spawned it, and new
    /// things appear between <see cref="SpawnMin"/> and <see cref="SpawnMax"/> from a player, out of sight.
    /// The positions are gathered once per frame from the connected clients' player objects.
    /// </summary>
    public static class PlayerPresence
    {
        /// <summary>Further than this (m) from every player: out of the life zone (the 180 m far plane is fogged well before).</summary>
        public const float CullRadius = 130f;
        /// <summary>Things appear at least this far (m) from every player, and at most <see cref="SpawnMax"/> from one.</summary>
        public const float SpawnMin = 55f, SpawnMax = 110f;

        static readonly List<Vector3> positions = new();
        static int frame = -1;

        /// <summary>Server: the players' positions this frame (empty when there is no server or nobody is spawned).</summary>
        public static IReadOnlyList<Vector3> Positions
        {
            get
            {
                if (frame == Time.frameCount) return positions;
                frame = Time.frameCount;
                positions.Clear();
                NetworkManager network = NetworkManager.Singleton;
                if (network == null || !network.IsServer) return positions;
                foreach (NetworkClient client in network.ConnectedClientsList)
                    if (client.PlayerObject != null) positions.Add(client.PlayerObject.transform.position);
                return positions;
            }
        }

        public static int Count => Positions.Count;

        /// <summary>Horizontal distance (m) to the nearest player; float.MaxValue with none.</summary>
        public static float Nearest(Vector3 point)
        {
            float best = float.MaxValue;
            foreach (Vector3 p in Positions)
            {
                float dx = p.x - point.x, dz = p.z - point.z;
                float d = dx * dx + dz * dz;
                if (d < best) best = d;
            }
            return best == float.MaxValue ? best : Mathf.Sqrt(best);
        }

        public static bool AnyWithin(Vector3 point, float radius) => Nearest(point) <= radius;

        /// <summary>Inside the life zone: within <see cref="CullRadius"/> of some player.</summary>
        public static bool InZone(Vector3 point) => Nearest(point) <= CullRadius;

        /// <summary>A random player's position; false with none.</summary>
        public static bool TryRandom(out Vector3 position)
        {
            IReadOnlyList<Vector3> all = Positions;
            position = all.Count > 0 ? all[Random.Range(0, all.Count)] : default;
            return all.Count > 0;
        }

        /// <summary>A spot fit for something to appear at: within <paramref name="max"/> of some player and no closer than <paramref name="min"/> to any.</summary>
        public static bool IsSpawnSpot(Vector3 point, float min = SpawnMin, float max = SpawnMax)
        {
            float d = Nearest(point);
            return d >= min && d <= max;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            positions.Clear();
            frame = -1;
        }
    }
}
