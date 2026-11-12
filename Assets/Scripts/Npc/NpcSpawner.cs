using System.Collections.Generic;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Server side: when a game is hosted, builds the town's NavMesh from its colliders, starts the
    /// <see cref="TownsfolkDirector"/> (townsfolk come and go round the players) and the
    /// <see cref="HooliganDirector"/>. The police and the patrol squads are game events
    /// (<see cref="PoliceEvent"/>, <see cref="PatrolEvent"/>) that start near the players once the NavMesh exists.
    /// The sidewalks and zebras are their own NavMesh area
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
