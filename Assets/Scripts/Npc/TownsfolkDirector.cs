using System;
using System.Collections.Generic;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEngine;
using Random = UnityEngine.Random;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Server: keeps the town's streets alive around the players, not over the whole town
    /// (Docs/Decisions/0007-townsfolk-lifecycle.md). About <see cref="perPlayer"/> townsfolk per player
    /// (at most <see cref="maxTownsfolk"/>) are kept within <see cref="activeRadius"/> of someone:
    /// when there are fewer, one comes out of a house door <see cref="spawnMin"/>..<see cref="spawnMax"/>
    /// away from a player; whoever has been further than <see cref="cullRadius"/> from every player
    /// for <see cref="cullDelay"/> seconds (beyond the fog) is dropped. At the start of a game some
    /// are already out walking round the spawn. Each one's life is a <see cref="Townsperson"/>.
    /// Sits on the NetworkManager (TownSceneBuilder adds it); NpcSpawner starts it once the NavMesh is
    /// built. The prefabs come from NpcPrefabBuilder and must be in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class TownsfolkDirector : MonoBehaviour
    {
        [SerializeField] GameObject[] prefabs;
        [Tooltip("Townsfolk out at once, all players together.")]
        [SerializeField, Min(0)] int maxTownsfolk = 40;
        [Tooltip("Townsfolk kept round each player.")]
        [SerializeField, Min(0)] int perPlayer = 16;
        [Tooltip("Townsfolk this close to a player count as theirs (m).")]
        [SerializeField] float activeRadius = 90f;
        [Tooltip("New ones come out of doors this far from a player (m, min and max).")]
        [SerializeField] float spawnMin = 15f, spawnMax = 80f;
        [Tooltip("Further than this from every player (m) for cullDelay seconds: dropped, out of sight beyond the fog.")]
        [SerializeField] float cullRadius = 130f;
        [SerializeField] float cullDelay = 5f;
        [Tooltip("At most one new townsperson per this many seconds.")]
        [SerializeField] float spawnInterval = 1.2f;
        [Tooltip("Share of the target that is already out walking when the game starts.")]
        [SerializeField, Range(0f, 1f)] float initialShare = 0.6f;

        [Header("Errands")]
        [Tooltip("How far a townsperson goes for an errand (m).")]
        public float errandRange = 120f;
        public float strollWeight = 55f, barWeight = 35f, civicWeight = 10f;

        public float ErrandWeightTotal => strollWeight + barWeight + civicWeight;

        NetworkManager network;
        List<Entrance> entrances = new();
        readonly List<Townsperson> alive = new();
        readonly List<Vector3> players = new();
        bool running;
        float nextTick, nextSpawn;
        int prefabTurn;

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.OnServerStopped += OnServerStopped;
        }

        void OnDestroy()
        {
            if (network != null) network.OnServerStopped -= OnServerStopped;
        }

        void OnServerStopped(bool wasHost)
        {
            running = false;
            alive.Clear();
            entrances.Clear();
        }

        /// <summary>Server, once the NavMesh is built: gathers the doors and puts the first townsfolk on the sidewalks round <paramref name="origin"/>.</summary>
        public void Begin(TownPlan plan, Vector3 origin)
        {
            if (prefabs == null || prefabs.Length == 0) return;
            entrances = TownEntrances.Build(plan, origin);
            int houses = entrances.FindAll(e => e.kind == EntranceKind.House).Count;
            Debug.Log($"[TownsfolkDirector] {entrances.Count} entrances ({houses} house doors); up to {maxTownsfolk} townsfolk, {perPlayer} per player.");
            running = true;

            int initial = Mathf.RoundToInt(Mathf.Min(perPlayer, maxTownsfolk) * initialShare);
            for (int i = 0; i < initial; i++)
            {
                Vector2 r = Random.insideUnitCircle.normalized * Random.Range(spawnMin + 10f, spawnMax);
                if (NpcWander.TryRandomPoint(origin + new Vector3(r.x, 0f, r.y), 15f, origin, out Vector3 at))
                    Spawn(at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), null);
            }
        }

        void Update()
        {
            if (!running || !network.IsServer || Time.time < nextTick) return;
            nextTick = Time.time + 0.5f;

            players.Clear();
            foreach (NetworkClient client in network.ConnectedClientsList)
                if (client.PlayerObject != null) players.Add(client.PlayerObject.transform.position);
            if (players.Count == 0) return;

            int near = 0;
            for (int i = alive.Count - 1; i >= 0; i--)
            {
                Townsperson t = alive[i];
                if (t == null) { alive.RemoveAt(i); continue; }
                float nearest = NearestPlayer(t.transform.position);
                if (nearest <= activeRadius) near++;
                if (nearest <= cullRadius || t.Phase != Townsperson.Doorway.None) { t.FarSince = -1f; continue; }
                if (t.FarSince < 0f) t.FarSince = Time.time;
                else if (Time.time - t.FarSince >= cullDelay) t.NetworkObject.Despawn();
            }

            int target = Mathf.Min(maxTownsfolk, perPlayer * players.Count);
            if (near >= target || alive.Count >= maxTownsfolk || Time.time < nextSpawn) return;
            if (SpawnAtDoor(players[Random.Range(0, players.Count)])) nextSpawn = Time.time + spawnInterval;
        }

        bool SpawnAtDoor(Vector3 player)
        {
            Entrance from = PickEntrance(player, spawnMax, e => e.kind == EntranceKind.House && !e.IsBusy, spawnMin);
            if (from == null) return false;
            if (from.houseDoor != null)
            {
                Vector3 inside = from.houseDoor.Sill - from.outward;
                return Spawn(inside, Quaternion.LookRotation(from.outward), from);
            }
            // A door that does not open: they appear on the sidewalk in front of it.
            return Spawn(from.street, Quaternion.LookRotation(from.outward), null);
        }

        bool Spawn(Vector3 position, Quaternion rotation, Entrance from)
        {
            GameObject prefab = prefabs[prefabTurn++ % prefabs.Length];
            if (prefab == null) return false;
            var go = Instantiate(prefab, position, rotation);
            if (!go.TryGetComponent(out Townsperson person))
            {
                Debug.LogWarning($"[TownsfolkDirector] {prefab.name} has no Townsperson; rebuild the NPC prefabs.");
                Destroy(go);
                return false;
            }
            person.Prepare(this, from);
            go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            alive.Add(person);
            return true;
        }

        /// <summary>A Townsperson that has left the game.</summary>
        public void Forget(Townsperson person) => alive.Remove(person);

        public bool AnyPlayerWithin(Vector3 point, float radius) => NearestPlayer(point) <= radius;

        float NearestPlayer(Vector3 point)
        {
            float best = float.MaxValue;
            foreach (Vector3 p in players)
            {
                float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(point.x, point.z));
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>A random entrance that <paramref name="match"/>es, between <paramref name="min"/> and <paramref name="max"/> metres (straight line) from <paramref name="near"/>; the nearest one if none is that close.</summary>
        public Entrance PickEntrance(Vector3 near, float max, Predicate<Entrance> match, float min = 0f)
        {
            Entrance pick = null, nearest = null;
            int seen = 0;
            float nearestDistance = float.MaxValue;
            foreach (Entrance e in entrances)
            {
                if (!match(e)) continue;
                float d = Vector2.Distance(new Vector2(e.street.x, e.street.z), new Vector2(near.x, near.z));
                if (d < nearestDistance && d >= min) { nearestDistance = d; nearest = e; }
                if (d < min || d > max) continue;
                // Reservoir sampling: each one in range equally likely.
                if (Random.Range(0, ++seen) == 0) pick = e;
            }
            return pick ?? (min > 0f ? null : nearest);
        }
    }
}
