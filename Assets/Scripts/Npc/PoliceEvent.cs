using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Game event: a lone police officer (<see cref="PolicePatrol"/>) turns up on a sidewalk out of sight of the
    /// players and walks a beat round them; the beat is re-centred on the nearest player now and then. An officer
    /// is removed once out of the life zone for a few seconds, or, after its lifetime, once it has walked away
    /// out of sight. Server only; sits on the NetworkManager (TownSceneBuilder adds it).
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class PoliceEvent : MonoBehaviour, IGameEvent
    {
        [Tooltip("Police officers (PolicePatrol); the prefabs are used in turn.")]
        [SerializeField] GameObject[] policePrefabs;
        [Tooltip("Most officers at once (fewer with few players: players + 1).")]
        [SerializeField, Min(1)] int maxOfficers = 3;
        [SerializeField, Min(0f)] float weight = 4f;
        [Tooltip("Seconds from the start of a game to the first officer (min, max); the NavMesh is built by then.")]
        [SerializeField] Vector2 firstDelay = new(20f, 60f);
        [Tooltip("Seconds after one officer appears before the next may (min, max).")]
        [SerializeField] Vector2 cooldown = new(40f, 90f);
        [Tooltip("Radius (m) of the beat round the nearest player.")]
        [SerializeField, Min(10f)] float beatRadius = 45f;
        [Tooltip("Seconds between re-centring the beat on the nearest player.")]
        [SerializeField, Min(5f)] float driftEvery = 20f;
        [Tooltip("Seconds an officer stays before walking off and being removed once out of sight.")]
        [SerializeField, Min(30f)] float lifetime = 240f;
        [Tooltip("Seconds out of the life zone before an officer is removed.")]
        [SerializeField, Min(1f)] float outOfZoneSeconds = 6f;
        [Tooltip("A retiring officer is removed once further than this (m) from every player.")]
        [SerializeField, Min(20f)] float outOfSight = 60f;

        class Entry
        {
            public PolicePatrol Officer;
            public NetworkObject Object;
            public float Born;
            public float OutSince = -1f;
            public float NextDrift;
            public bool Retiring;
            public float RetiredAt;
        }

        NetworkManager network;
        readonly List<Entry> officers = new();
        int nextPrefab;
        float nextCheck;

        public string EventName => "Police officer";
        public float Weight => weight;
        public Vector2 FirstDelay => firstDelay;
        public Vector2 Cooldown => cooldown;
        public int Running => officers.Count;
        public int MaxRunning(int players) => Mathf.Min(maxOfficers, players + 1);

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.OnServerStopped += OnServerStopped;
        }

        void OnDestroy()
        {
            if (network != null) network.OnServerStopped -= OnServerStopped;
        }

        void OnServerStopped(bool wasHost) => officers.Clear();

        public bool TryStart()
        {
            if (policePrefabs == null || policePrefabs.Length == 0 || !network.IsServer) return false;
            GameObject prefab = policePrefabs[nextPrefab % policePrefabs.Length];
            if (prefab == null) { nextPrefab++; return false; }
            if (!SidewalkSpots.TryFindSpawn(out Vector3 at)) return false;
            nextPrefab++;

            Vector3 beat = SidewalkSpots.TryNearestPlayer(at, out Vector3 player) ? player : at;
            var go = Instantiate(prefab, at, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            var officer = go.GetComponent<PolicePatrol>();
            officer.Assign(beat, beatRadius);
            var no = go.GetComponent<NetworkObject>();
            no.Spawn(destroyWithScene: true);
            officers.Add(new Entry { Officer = officer, Object = no, Born = Time.time, NextDrift = Time.time + driftEvery });
            return true;
        }

        void Update()
        {
            if (officers.Count == 0 || !network.IsServer || Time.time < nextCheck) return;
            nextCheck = Time.time + 1f;

            for (int i = officers.Count - 1; i >= 0; i--)
            {
                Entry e = officers[i];
                if (e.Object == null || !e.Object.IsSpawned) { officers.RemoveAt(i); continue; }

                Vector3 pos = e.Object.transform.position;
                float nearest = PlayerPresence.Nearest(pos);

                if (nearest <= PlayerPresence.CullRadius) e.OutSince = -1f;
                else if (e.OutSince < 0f) e.OutSince = Time.time;
                if (e.OutSince >= 0f && Time.time - e.OutSince >= outOfZoneSeconds)
                {
                    e.Object.Despawn(true);
                    officers.RemoveAt(i);
                    continue;
                }

                if (!e.Retiring && Time.time - e.Born >= lifetime)
                {
                    e.Retiring = true;
                    e.RetiredAt = Time.time;
                    if (SidewalkSpots.TryFindAway(pos, out Vector3 away)) e.Officer.Assign(away, 15f);
                }

                if (e.Retiring)
                {
                    if (nearest > outOfSight || (Time.time - e.RetiredAt > 90f && nearest > 25f))
                    {
                        e.Object.Despawn(true);
                        officers.RemoveAt(i);
                    }
                    continue;
                }

                if (Time.time >= e.NextDrift)
                {
                    e.NextDrift = Time.time + driftEvery;
                    if (SidewalkSpots.TryNearestPlayer(pos, out Vector3 player)) e.Officer.Assign(player, beatRadius);
                }
            }
        }
    }
}
