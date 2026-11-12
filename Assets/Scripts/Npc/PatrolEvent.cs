using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Game event: a squad of anti-alcohol patrol grannies (<see cref="GrandmaPatrol"/>) turns up on a sidewalk out of
    /// sight of the players and walks the streets round them. While the squad is not after a drunk, its roaming
    /// circle is re-centred on the nearest player now and then, so it drifts where the players are. A squad is
    /// removed once all its members have been out of the life zone for a few seconds, or, after its lifetime, once
    /// it has walked away out of sight. Server only; sits on the NetworkManager (TownSceneBuilder adds it).
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class PatrolEvent : MonoBehaviour, IGameEvent
    {
        [Tooltip("The patrol granny (GrandmaPatrol); several make a squad.")]
        [SerializeField] GameObject patrolPrefab;
        [SerializeField, Min(1)] int squadSize = 4;
        [Tooltip("Most squads at once with plenty of players (fewer with one player).")]
        [SerializeField, Min(1)] int maxSquads = 2;
        [SerializeField, Min(0f)] float weight = 3f;
        [Tooltip("Seconds from the start of a game to the first squad (min, max); the NavMesh is built by then.")]
        [SerializeField] Vector2 firstDelay = new(40f, 90f);
        [Tooltip("Seconds after one squad appears before the next may (min, max).")]
        [SerializeField] Vector2 cooldown = new(90f, 180f);
        [Tooltip("How far (m) from the player the squad's roaming circle reaches.")]
        [SerializeField, Min(10f)] float roamRadius = 50f;
        [Tooltip("Seconds between re-centring the roaming circle on the nearest player.")]
        [SerializeField, Min(5f)] float driftEvery = 20f;
        [Tooltip("Seconds a squad stays before it walks off and is removed once out of sight.")]
        [SerializeField, Min(30f)] float lifetime = 240f;
        [Tooltip("Seconds out of the life zone before a squad is removed.")]
        [SerializeField, Min(1f)] float outOfZoneSeconds = 6f;
        [Tooltip("A retiring squad is removed once all its members are further than this (m) from every player.")]
        [SerializeField, Min(20f)] float outOfSight = 60f;

        class Entry
        {
            public PatrolSquad Squad;
            public float Born;
            public float OutSince = -1f;
            public float NextDrift;
            public bool Retiring;
            public float RetiredAt;
        }

        NetworkManager network;
        readonly List<Entry> squads = new();
        readonly List<GrandmaPatrol> scratch = new();
        float nextCheck;

        public string EventName => "Patrol squad";
        public float Weight => weight;
        public Vector2 FirstDelay => firstDelay;
        public Vector2 Cooldown => cooldown;
        public int Running => squads.Count;
        public int MaxRunning(int players) => Mathf.Min(maxSquads, 1 + Mathf.Max(0, players - 1) / 2);

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.OnServerStopped += OnServerStopped;
        }

        void OnDestroy()
        {
            if (network != null) network.OnServerStopped -= OnServerStopped;
        }

        void OnServerStopped(bool wasHost) => squads.Clear();

        public bool TryStart()
        {
            if (patrolPrefab == null || !network.IsServer) return false;
            if (!SidewalkSpots.TryFindSpawn(out Vector3 at)) return false;

            var squad = new PatrolSquad { Center = at, Radius = roamRadius };
            if (SidewalkSpots.TryNearestPlayer(at, out Vector3 player)) squad.Center = player;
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
            squads.Add(new Entry { Squad = squad, Born = Time.time, NextDrift = Time.time + driftEvery });
            return true;
        }

        void Update()
        {
            if (squads.Count == 0 || !network.IsServer || Time.time < nextCheck) return;
            nextCheck = Time.time + 1f;

            for (int i = squads.Count - 1; i >= 0; i--)
            {
                Entry e = squads[i];
                PatrolSquad squad = e.Squad;
                if (squad.Members.Count == 0) { squads.RemoveAt(i); continue; }

                bool chasing = squad.HasTarget;
                float nearest = float.MaxValue;
                bool anyInZone = false;
                foreach (GrandmaPatrol m in squad.Members)
                {
                    float d = PlayerPresence.Nearest(m.transform.position);
                    nearest = Mathf.Min(nearest, d);
                    if (d <= PlayerPresence.CullRadius) anyInZone = true;
                }

                // Gone far from everyone (or everyone is gone): remove, unless they are in the middle of a beating.
                if (anyInZone) e.OutSince = -1f;
                else if (e.OutSince < 0f) e.OutSince = Time.time;
                if (!chasing && e.OutSince >= 0f && Time.time - e.OutSince >= outOfZoneSeconds)
                {
                    Despawn(e);
                    squads.RemoveAt(i);
                    continue;
                }

                if (!e.Retiring && Time.time - e.Born >= lifetime && !chasing)
                {
                    e.Retiring = true;
                    e.RetiredAt = Time.time;
                    // Walk off somewhere away from the players; removed once out of sight.
                    if (SidewalkSpots.TryFindAway(squad.Leader.transform.position, out Vector3 away))
                    {
                        squad.Center = away;
                        squad.Radius = 15f;
                        squad.HasGoal = false;
                    }
                }

                if (e.Retiring)
                {
                    bool unseen = nearest > outOfSight || (Time.time - e.RetiredAt > 90f && nearest > 25f);
                    if (!chasing && unseen)
                    {
                        Despawn(e);
                        squads.RemoveAt(i);
                    }
                    continue;
                }

                // Drift towards the players: the roaming circle follows the nearest one, but it is wide, so not exactly.
                if (!chasing && Time.time >= e.NextDrift)
                {
                    e.NextDrift = Time.time + driftEvery;
                    if (SidewalkSpots.TryNearestPlayer(squad.Leader.transform.position, out Vector3 player))
                    {
                        squad.Center = player;
                        squad.Radius = roamRadius;
                    }
                }
            }
        }

        void Despawn(Entry e)
        {
            // Despawning removes the member from the squad list, so go through a copy.
            scratch.Clear();
            scratch.AddRange(e.Squad.Members);
            foreach (GrandmaPatrol m in scratch)
                if (m != null && m.NetworkObject != null && m.NetworkObject.IsSpawned) m.NetworkObject.Despawn(true);
        }
    }
}
