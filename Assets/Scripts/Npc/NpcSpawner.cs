using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Server side: when a game is hosted, builds the town's NavMesh from its colliders and
    /// spawns <see cref="count"/> networked townsfolk (the prefabs in turn) at random reachable spots around
    /// <see cref="center"/>. Clients get the NPCs through NGO and never need the NavMesh.
    /// Sits on the NetworkManager (TownSceneBuilder adds it); the prefabs come from NpcPrefabBuilder
    /// and must be in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class NpcSpawner : MonoBehaviour
    {
        [SerializeField] GameObject[] prefabs;
        [Tooltip("Root of the town geometry; its colliders become the NavMesh.")]
        [SerializeField] Transform town;
        [Tooltip("Centre of the area the NPCs spawn and wander in.")]
        [SerializeField] Transform center;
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

            Vector3 origin = center != null ? center.position : transform.position;
            if (!NavMesh.SamplePosition(origin, out var hit, 5f,
                    new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas }))
            {
                Debug.LogWarning("[NpcSpawner] No NavMesh near the NPC centre; no townsfolk spawned.");
                return;
            }
            origin = hit.position;

            var valid = new List<GameObject>();
            foreach (var p in prefabs) if (p != null) valid.Add(p);
            if (valid.Count == 0) return;

            for (int i = 0; i < count; i++)
            {
                var prefab = valid[i % valid.Count];
                NpcWander.TryRandomPoint(origin, radius, origin, out Vector3 pos);
                var go = Instantiate(prefab, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                if (go.TryGetComponent(out NpcWander wander))
                {
                    wander.Home = origin;
                    wander.WanderRadius = radius;
                }
                go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            }

            SpawnSquads(origin);
        }

        /// <summary>The anti-alcohol patrol: <see cref="squadCount"/> squads, each in a little huddle somewhere in town.</summary>
        void SpawnSquads(Vector3 origin)
        {
            if (patrolPrefab == null) return;
            for (int s = 0; s < squadCount; s++)
            {
                NpcWander.TryRandomPoint(origin, radius, origin, out Vector3 at);
                var squad = new PatrolSquad { Center = origin, Radius = radius };
                float heading = Random.Range(0f, 360f);
                for (int i = 0; i < squadSize; i++)
                {
                    Vector3 pos = at;
                    if (i > 0 && NavMesh.SamplePosition(at + Quaternion.Euler(0f, heading + i * 90f, 0f) * Vector3.forward * 1.2f, out var hit, 2f,
                            new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas }))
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
            if (town == null)
            {
                Debug.LogWarning("[NpcSpawner] No town set; no NavMesh, no townsfolk.");
                return false;
            }

            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(town, ~0, NavMeshCollectGeometry.PhysicsColliders, 0,
                new List<NavMeshBuildMarkup>(), sources);
            var bounds = new Bounds(town.position, Vector3.zero);
            foreach (var c in town.GetComponentsInChildren<Collider>()) bounds.Encapsulate(c.bounds);
            bounds.Expand(2f);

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
