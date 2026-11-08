using System.Collections.Generic;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Server side: when a game is hosted, builds the town's NavMesh from its colliders and
    /// spawns <see cref="count"/> networked townsfolk (the prefabs in turn) at random spots on the
    /// sidewalks, reachable from <see cref="center"/>. The sidewalks and zebras are their own NavMesh
    /// area (<see cref="Pedestrians"/>), marked from the town plan. Clients get the NPCs through NGO
    /// and never need the NavMesh.
    /// Sits on the NetworkManager (TownSceneBuilder adds it); the prefabs come from NpcPrefabBuilder
    /// and must be in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class NpcSpawner : MonoBehaviour
    {
        [SerializeField] GameObject[] prefabs;
        [Tooltip("Root of the town geometry; its colliders become the NavMesh.")]
        [SerializeField] Transform town;
        [Tooltip("A spot on a sidewalk: everywhere the NPCs go can be walked to from here.")]
        [SerializeField] Transform center;
        [Tooltip("How far from the middle of the town the NPCs spawn and wander.")]
        [SerializeField] float radius = 25f;
        [Tooltip("How many townsfolk to spawn in total; the prefabs are taken in turn.")]
        [SerializeField, Min(0)] int count = 30;

        [Header("Anti-alcohol patrol")]
        [Tooltip("The patrol granny (GrandmaPatrol); several make a squad.")]
        [SerializeField] GameObject patrolPrefab;
        [SerializeField, Min(0)] int squadCount = 3;
        [SerializeField, Min(1)] int squadSize = 4;

        [Header("NavMesh agent")]
        [SerializeField] float agentRadius = 0.3f;
        [SerializeField] float agentHeight = 1.7f;
        [SerializeField] float agentClimb = 0.35f;
        [SerializeField] float agentSlope = 40f;
        [Tooltip("NavMesh path search budget per frame. Unity's default (100) leaves a whole town of walkers queueing for seconds.")]
        [SerializeField, Min(100)] int pathfindingIterations = 1000;

        NetworkManager network;
        NavMeshDataInstance navMesh;

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.OnServerStarted += SpawnAll;
        }

        void OnDestroy()
        {
            if (network != null) network.OnServerStarted -= SpawnAll;
            if (navMesh.valid) navMesh.Remove();
        }

        void SpawnAll()
        {
            if (!BuildNavMesh()) return;
            NavMesh.pathfindingIterationsPerFrame = pathfindingIterations;

            Vector3 origin = center != null ? center.position : transform.position;
            if (!NavMesh.SamplePosition(origin, out var hit, 5f, Pedestrians.Filter()))
            {
                Debug.LogWarning("[NpcSpawner] No sidewalk near the NPC centre; no townsfolk spawned.");
                return;
            }
            origin = hit.position;

            // Spots are picked over the whole town, not around the players' start.
            Vector3 middle = town.GetComponent<TownLayout>().Plan.bounds.center;
            middle.y = origin.y;

            var valid = new List<GameObject>();
            foreach (var p in prefabs) if (p != null) valid.Add(p);
            if (valid.Count == 0) return;

            for (int i = 0; i < count; i++)
            {
                var prefab = valid[i % valid.Count];
                NpcWander.TryRandomPoint(middle, radius, origin, out Vector3 pos);
                var go = Instantiate(prefab, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                if (go.TryGetComponent(out NpcWander wander))
                {
                    wander.Home = middle;
                    wander.WanderRadius = radius;
                }
                go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            }

            SpawnSquads(middle, origin);
        }

        /// <summary>The anti-alcohol patrol: <see cref="squadCount"/> squads, each in a little huddle somewhere in town.</summary>
        void SpawnSquads(Vector3 middle, Vector3 origin)
        {
            if (patrolPrefab == null) return;
            for (int s = 0; s < squadCount; s++)
            {
                NpcWander.TryRandomPoint(middle, radius, origin, out Vector3 at);
                var squad = new PatrolSquad { Center = middle, Radius = radius };
                float heading = Random.Range(0f, 360f);
                for (int i = 0; i < squadSize; i++)
                {
                    Vector3 pos = at;
                    if (i > 0 && NavMesh.SamplePosition(at + Quaternion.Euler(0f, heading + i * 90f, 0f) * Vector3.forward * 1.2f, out var hit, 2f, Pedestrians.Filter()))
                        pos = hit.position;
                    var go = Instantiate(patrolPrefab, pos, Quaternion.Euler(0f, heading, 0f));
                    go.GetComponent<GrandmaPatrol>().Join(squad);
                    go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
                }
            }
        }

        /// <summary>Bakes the NavMesh from the town's colliders once per session (it takes a moment).</summary>
        bool BuildNavMesh()
        {
            if (navMesh.valid) return true;
            if (town == null || !town.TryGetComponent(out TownLayout layout))
            {
                Debug.LogWarning("[NpcSpawner] No town with a TownLayout set; no NavMesh, no townsfolk.");
                return false;
            }

            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(town, ~0, NavMeshCollectGeometry.PhysicsColliders, 0,
                new List<NavMeshBuildMarkup>(), sources);
            var bounds = new Bounds(town.position, Vector3.zero);
            foreach (var c in town.GetComponentsInChildren<Collider>()) bounds.Encapsulate(c.bounds);
            bounds.Expand(2f);

            // The sidewalks and zebras, at street level only (not the floors and roofs above them).
            foreach (Bounds area in layout.Plan.PedestrianAreas())
                sources.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.ModifierBox,
                    area = Pedestrians.Area,
                    transform = Matrix4x4.Translate(area.center),
                    size = new Vector3(area.size.x, 1f, area.size.z),
                });

            // Default agent type, sized to the characters so they fit through the bar door.
            var settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = agentRadius;
            settings.agentHeight = agentHeight;
            settings.agentClimb = agentClimb;
            settings.agentSlope = agentSlope;

            var data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (data == null)
            {
                Debug.LogWarning("[NpcSpawner] NavMesh build failed.");
                return false;
            }
            navMesh = NavMesh.AddNavMeshData(data);
            return navMesh.valid;
        }
    }
}
