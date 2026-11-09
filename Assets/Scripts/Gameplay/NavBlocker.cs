using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Makes a fixed street object (trash bin, can recycler) a hole in the NPCs' NavMesh. These are
    /// in-scene NetworkObjects outside the town root, so the NavMesh the server builds from the town's
    /// colliders does not see them and walkers went straight through. A carving
    /// <see cref="NavMeshObstacle"/> shaped like the object's collider cuts them out (once, they never move).
    /// </summary>
    public static class NavBlocker
    {
        public static void Block(GameObject go)
        {
            if (go.TryGetComponent(out NavMeshObstacle _) || !go.TryGetComponent(out Collider col)) return;
            var obstacle = go.AddComponent<NavMeshObstacle>();
            switch (col)
            {
                case CapsuleCollider c:
                    obstacle.shape = NavMeshObstacleShape.Capsule;
                    obstacle.center = c.center;
                    obstacle.radius = c.radius;
                    obstacle.height = c.height;
                    break;
                case BoxCollider b:
                    obstacle.shape = NavMeshObstacleShape.Box;
                    obstacle.center = b.center;
                    obstacle.size = b.size;
                    break;
                default:
                    Bounds w = col.bounds;
                    obstacle.shape = NavMeshObstacleShape.Box;
                    obstacle.center = go.transform.InverseTransformPoint(w.center);
                    obstacle.size = w.size;
                    break;
            }
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;
        }
    }
}
