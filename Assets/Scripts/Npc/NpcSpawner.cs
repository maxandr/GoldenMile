using System.Collections.Generic;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Server side: when a game is hosted, builds the town's NavMesh from its colliders, starts the
    /// <see cref="TownsfolkDirector"/> (townsfolk come and go round the players) and spawns the
    /// anti-alcohol patrol and the police (lone officers, <see cref="PolicePatrol"/>). The sidewalks and zebras are their own NavMesh area
    /// (<see cref="Pedestrians"/>), marked from the town plan; everything is reachable from
    /// <see cref="center"/>. Clients get the NPCs through NGO and never need the NavMesh.
    /// Sits on the NetworkManager (TownSceneBuilder adds it).
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class NpcSpawner : MonoBehaviour
    {
        [Tooltip("Root of the town geometry; its colliders become the NavMesh.")]
        [SerializeField] Transform town;
        [Tooltip("A spot on a sidewalk: everywhere the NPCs go can be walked to from here.")]
        [SerializeField] Transform center;
        [Tooltip("How far from the middle of the town the patrol spawns and walks.")]
        [SerializeField] float radius = 25f;

        [Header("Anti-alcohol patrol")]
        [Tooltip("The patrol granny (GrandmaPatrol); several make a squad.")]
        [SerializeField] GameObject patrolPrefab;
        [SerializeField, Min(0)] int squadCount = 3;
        [SerializeField, Min(1)] int squadSize = 4;

        [Header("Police")]
        [Tooltip("Police officers (PolicePatrol), each walking a beat alone; the prefabs are used in turn.")]
        [SerializeField] GameObject[] policePrefabs;
        [SerializeField, Min(0)] int policeCount = 4;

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

            TownPlan plan = town.GetComponent<TownLayout>().Plan;
            // The townsfolk come and go round the players.
            if (TryGetComponent(out TownsfolkDirector townsfolk)) townsfolk.Begin(plan, origin);
            // Hooligan gangs roam the sidewalks round the players too.
            if (TryGetComponent(out HooliganDirector hooligans)) hooligans.Begin(origin);

            // The patrol's spots are picked over the whole town, not around the players' start.
            Vector3 middle = plan.bounds.center;
            middle.y = origin.y;
            SpawnSquads(middle, origin);
            SpawnPolice(middle, origin);
        }

        /// <summary>The police: <see cref="policeCount"/> officers, each alone on a beat over the whole town.</summary>
        void SpawnPolice(Vector3 middle, Vector3 origin)
        {
            if (policePrefabs == null || policePrefabs.Length == 0) return;
            for (int i = 0; i < policeCount; i++)
            {
                GameObject prefab = policePrefabs[i % policePrefabs.Length];
                if (prefab == null) continue;
                NpcWander.TryRandomPoint(middle, radius, origin, out Vector3 at);
                var go = Instantiate(prefab, at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                go.GetComponent<PolicePatrol>().Assign(middle, radius);
                go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            }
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

            var data = TownNavMesh.Build(town, layout.Plan, agentRadius, agentHeight, agentClimb, agentSlope);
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
