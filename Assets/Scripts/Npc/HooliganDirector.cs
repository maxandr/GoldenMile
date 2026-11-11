using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Server: keeps gangs of hooligans (<see cref="HooliganGang"/>) on the sidewalks round the players.
    /// Up to <see cref="maxGangs"/> (about <see cref="gangsPerPlayer"/> per player) are out at a time;
    /// a new one appears on a sidewalk <see cref="spawnDistance"/> metres from a player (and never
    /// closer than the minimum to anyone), a random <see cref="respawnDelay"/> after the last. A gang
    /// whose members are all further than <see cref="despawnDistance"/> from every player for
    /// <see cref="despawnAfter"/> seconds is removed, unless it is after someone.
    /// Sits on the NetworkManager (TownSceneBuilder adds it); NpcSpawner starts it once the NavMesh is
    /// built. The prefabs must be in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class HooliganDirector : MonoBehaviour
    {
        [Tooltip("Hooligan prefabs (Hooligan); mixed at random within a gang.")]
        [SerializeField] GameObject[] hooliganPrefabs;
        [SerializeField, Min(0)] int gangsPerPlayer = 1;
        [SerializeField, Min(0)] int maxGangs = 3;
        [Tooltip("Members per gang (min, max, inclusive).")]
        [SerializeField] Vector2Int gangSize = new(1, 4);
        [Tooltip("A new gang appears this far from a random player (m, min and max); never closer than min to any player.")]
        [SerializeField] Vector2 spawnDistance = new(45f, 80f);
        [Tooltip("A gang further than this from every player (m) for despawnAfter seconds is removed.")]
        [SerializeField] float despawnDistance = 110f;
        [SerializeField] float despawnAfter = 6f;
        [Tooltip("Seconds between one gang appearing and the next (min, max).")]
        [SerializeField] Vector2 respawnDelay = new(30f, 90f);
        [Tooltip("How far from where it appeared a gang roams (m).")]
        [SerializeField] float wanderRadius = 60f;

        sealed class Entry
        {
            public HooliganGang gang;
            public float farSince = -1f;
        }

        NetworkManager network;
        readonly List<Entry> gangs = new();
        readonly List<Vector3> players = new();
        bool running;
        Vector3 origin;
        float nextTick, nextSpawn;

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
            gangs.Clear();
        }

        /// <summary>Server, once the NavMesh is built: starts bringing gangs out; <paramref name="origin"/> is a sidewalk spot every point is reachable from.</summary>
        public void Begin(Vector3 origin)
        {
            if (hooliganPrefabs == null || hooliganPrefabs.Length == 0) return;
            this.origin = origin;
            running = true;
            gangs.Clear();
            nextSpawn = Time.time + 3f;
        }

        void Update()
        {
            if (!running || !network.IsServer || Time.time < nextTick) return;
            nextTick = Time.time + 0.5f;

            players.Clear();
            foreach (var x in Intoxicated.All)
                if (!Intoxicated.IsGone(x)) players.Add(x.transform.position);
            if (players.Count == 0) return;

            for (int i = gangs.Count - 1; i >= 0; i--)
            {
                Entry e = gangs[i];
                e.gang.Members.RemoveAll(m => m == null);
                if (e.gang.Members.Count == 0) { gangs.RemoveAt(i); continue; }
                if (e.gang.HasTarget || NearestMember(e.gang) <= despawnDistance) { e.farSince = -1f; continue; }
                if (e.farSince < 0f) e.farSince = Time.time;
                else if (Time.time - e.farSince >= despawnAfter)
                {
                    foreach (var m in e.gang.Members.ToArray())
                        if (m.IsSpawned) m.NetworkObject.Despawn();
                    gangs.RemoveAt(i);
                }
            }

            int wanted = Mathf.Min(maxGangs, gangsPerPlayer * players.Count);
            if (gangs.Count >= wanted || Time.time < nextSpawn) return;
            if (SpawnGang()) nextSpawn = Time.time + Random.Range(respawnDelay.x, respawnDelay.y);
            else nextSpawn = Time.time + 3f;
        }

        bool SpawnGang()
        {
            Vector3 at = default;
            bool found = false;
            for (int attempt = 0; attempt < 8 && !found; attempt++)
            {
                Vector3 p = players[Random.Range(0, players.Count)];
                Vector2 r = Random.insideUnitCircle.normalized * Random.Range(spawnDistance.x, spawnDistance.y);
                if (!NpcWander.TryRandomPoint(p + new Vector3(r.x, 0f, r.y), 10f, origin, out at)) continue;
                found = NearestPlayer(at) >= spawnDistance.x;
            }
            if (!found) return false;

            var gang = new HooliganGang { Center = at, Radius = wanderRadius, CooldownUntil = Time.time + 5f };
            int size = Random.Range(gangSize.x, gangSize.y + 1);
            float heading = Random.Range(0f, 360f);
            for (int i = 0; i < size; i++)
            {
                GameObject prefab = hooliganPrefabs[Random.Range(0, hooliganPrefabs.Length)];
                if (prefab == null) continue;
                Vector3 pos = at;
                if (i > 0 && NavMesh.SamplePosition(at + Quaternion.Euler(0f, heading + i * 90f, 0f) * Vector3.forward * 1.2f, out var hit, 2f, Pedestrians.Filter()))
                    pos = hit.position;
                var go = Instantiate(prefab, pos, Quaternion.Euler(0f, heading, 0f));
                if (!go.TryGetComponent(out Hooligan hooligan))
                {
                    Debug.LogWarning($"[HooliganDirector] {prefab.name} has no Hooligan; rebuild the NPC prefabs.");
                    Destroy(go);
                    continue;
                }
                hooligan.Join(gang);
                try { go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true); }
                catch (System.Exception e)
                {
                    // E.g. the prefab is missing from the network prefab list: keep the gang clean.
                    Debug.LogException(e);
                    gang.Members.Remove(hooligan);
                    Destroy(go);
                }
            }
            if (gang.Members.Count == 0) return false;
            gangs.Add(new Entry { gang = gang });
            return true;
        }

        float NearestMember(HooliganGang gang)
        {
            float best = float.MaxValue;
            foreach (var m in gang.Members)
            {
                float d = NearestPlayer(m.transform.position);
                if (d < best) best = d;
            }
            return best;
        }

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
    }
}
