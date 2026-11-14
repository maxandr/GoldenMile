using System.Collections.Generic;
using GoldenMile.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Bots
{
    /// <summary>
    /// Server: keeps <see cref="Desired"/> AI players (bots) in the game. A bot is the ordinary player prefab
    /// (NetworkConfig.PlayerPrefab) spawned by the server and owned by it, marked with
    /// <see cref="PlayerNetwork.ServerMakeBot"/> and driven by a <see cref="PlayerBot"/> added before the spawn,
    /// so every client sees it as just another player. Bots appear behind the host's own player once it has
    /// spawned and are removed when the count goes down. They are not connected clients: they do not take a
    /// place in <c>Connection.MaxPlayers</c> and do not count for <c>PlayerPresence</c> (the world lives round humans).
    /// Creates itself on start, so no scene needs to contain it; the session menu sets the count.
    /// </summary>
    public class BotDirector : MonoBehaviour
    {
        public const int MaxBots = 3;
        const string CountKey = "GoldenMile.Bots";
        const float CheckInterval = 1f;

        static int desired = -1;

        /// <summary>How many bots the host keeps (0..<see cref="MaxBots"/>); remembered between runs.</summary>
        public static int Desired
        {
            get
            {
                if (desired < 0) desired = Mathf.Clamp(PlayerPrefs.GetInt(CountKey, 2), 0, MaxBots);
                return desired;
            }
            set
            {
                desired = Mathf.Clamp(value, 0, MaxBots);
                PlayerPrefs.SetInt(CountKey, desired);
            }
        }

        readonly List<PlayerNetwork> bots = new();
        float nextCheck;
        int spawned; // seeds the bots' taste

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject(nameof(BotDirector)) { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<BotDirector>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => desired = -1;

        void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + CheckInterval;

            NetworkManager network = NetworkManager.Singleton;
            bots.RemoveAll(b => b == null || !b.IsSpawned);
            if (network == null || !network.IsServer || !network.IsListening || network.ShutdownInProgress) { bots.Clear(); return; }

            // Bots come with the host's own player, so they have someone to follow and a place to appear.
            PlayerNetwork host = PlayerNetwork.Local;
            if (host == null || !host.IsSpawned) return;

            if (bots.Count < Desired) SpawnBot(network, host);
            else if (bots.Count > Desired) RemoveBot();
        }

        void SpawnBot(NetworkManager network, PlayerNetwork host)
        {
            GameObject prefab = network.NetworkConfig.PlayerPrefab;
            if (prefab == null) { Debug.LogWarning("[BotDirector] No player prefab on the NetworkManager."); return; }

            int number = FreeNumber();
            Vector3 position = SpawnPoint(host.transform, number);
            Quaternion rotation = Quaternion.Euler(0f, host.transform.eulerAngles.y, 0f);
            GameObject go = Instantiate(prefab, position, rotation);
            var player = go.GetComponent<PlayerNetwork>();
            var no = go.GetComponent<NetworkObject>();
            if (player == null || no == null) { Destroy(go); Debug.LogWarning("[BotDirector] The player prefab has no PlayerNetwork."); return; }

            player.ServerMakeBot(number);
            go.AddComponent<PlayerBot>().Init(unchecked(number * 7919 + ++spawned * 104729));
            no.Spawn(destroyWithScene: true);
            bots.Add(player);
        }

        void RemoveBot()
        {
            PlayerNetwork last = null;
            foreach (var b in bots) if (last == null || b.BotNumber > last.BotNumber) last = b;
            if (last == null) return;
            bots.Remove(last);
            last.NetworkObject.Despawn(true);
        }

        int FreeNumber()
        {
            for (int n = 1; ; n++)
            {
                bool used = false;
                foreach (var p in PlayerNetwork.All) if (p != null && p.IsBot && p.BotNumber == n) used = true;
                if (!used) return n;
            }
        }

        /// <summary>A couple of metres behind <paramref name="host"/>, on the NavMesh when there is one.</summary>
        static Vector3 SpawnPoint(Transform host, int number)
        {
            float side = (number % 2 == 1 ? -1f : 1f) * 1.3f;
            Vector3 p = host.position + host.rotation * new Vector3(side, 0f, -2f - 0.6f * number);
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 3f, NavMesh.AllAreas)) p = hit.position;
            else p = host.position + host.rotation * new Vector3(side, 0f, -1f);
            return p + Vector3.up * 0.1f;
        }
    }
}
