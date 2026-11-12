using System.Collections.Generic;
using GoldenMile.Gameplay;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Server side: when a game is hosted, computes the lanes (<see cref="TrafficNetwork"/>) from the
    /// town plan once. Cars live only in the life zone round the players (<see cref="PlayerPresence"/>):
    /// about <see cref="carsPerPlayer"/> each (at most <see cref="carCount"/> in all) appear on free lane
    /// spots out of sight, and whoever is beyond the cull radius from every player for a few seconds is
    /// removed. No players, no cars. Sits on the NetworkManager; the prefabs come from VehiclePrefabBuilder
    /// and must be in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class TrafficSpawner : MonoBehaviour
    {
        const float TickSeconds = 0.5f, SpawnCooldown = 2f, CullDelay = 5f;

        [SerializeField] GameObject[] prefabs;
        [Tooltip("The most cars out at once, all players together.")]
        [SerializeField, Min(0)] int carCount = 4;
        [Tooltip("Cars kept round each player.")]
        [SerializeField, Min(0)] int carsPerPlayer = 3;

        NetworkManager network;
        TrafficNetwork lanes;
        float spacing;
        float nextTick, nextSpawn;
        int prefabTurn;
        readonly List<CarDriver> cars = new();
        readonly Dictionary<CarDriver, float> farSince = new();

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.OnServerStarted += OnServerStarted;
            network.OnServerStopped += OnServerStopped;
        }

        void OnDestroy()
        {
            if (network == null) return;
            network.OnServerStarted -= OnServerStarted;
            network.OnServerStopped -= OnServerStopped;
        }

        void OnServerStarted()
        {
            lanes = null;
            if (prefabs == null || prefabs.Length == 0 || carCount == 0)
            {
                Debug.LogWarning("[TrafficSpawner] No car prefabs or traffic disabled.");
                return;
            }
            var town = TownLayout.Current;
            if (town == null)
            {
                Debug.LogWarning("[TrafficSpawner] No town plan for traffic.");
                return;
            }
            spacing = 3f;
            foreach (var prefab in prefabs)
                if (prefab != null && prefab.TryGetComponent(out CarDriver car))
                    spacing = Mathf.Max(spacing, car.HalfLength * 2f + 2f);
            lanes = new TrafficNetwork(town.Plan);
            nextTick = 0f;
        }

        void OnServerStopped(bool wasHost)
        {
            lanes = null;
            cars.Clear();
            farSince.Clear();
        }

        void Update()
        {
            if (lanes == null || !network.IsServer || Time.time < nextTick) return;
            nextTick = Time.time + TickSeconds;

            int players = PlayerPresence.Count;
            for (int i = cars.Count - 1; i >= 0; i--)
            {
                CarDriver car = cars[i];
                if (car == null || !car.IsSpawned)
                {
                    if (car != null) farSince.Remove(car);
                    cars.RemoveAt(i);
                    continue;
                }
                if (players > 0 && PlayerPresence.InZone(car.transform.position)) { farSince.Remove(car); continue; }
                // Nobody about at all counts as far too: the cars go with the last player.
                if (!farSince.TryGetValue(car, out float since)) farSince[car] = Time.time;
                else if (Time.time - since >= CullDelay)
                {
                    farSince.Remove(car);
                    cars.RemoveAt(i);
                    car.NetworkObject.Despawn();
                }
            }

            int target = Mathf.Min(carCount, carsPerPlayer * players);
            if (cars.Count >= target || Time.time < nextSpawn) return;
            if (SpawnOne()) nextSpawn = Time.time + SpawnCooldown;
        }

        bool SpawnOne()
        {
            GameObject prefab = prefabs[prefabTurn++ % prefabs.Length];
            if (prefab == null || !prefab.TryGetComponent(out CarDriver template)) return false;
            if (!lanes.TrySpawn(spacing, p => PlayerPresence.IsSpawnSpot(p), out var lane, out float s)) return false;

            Vector3 direction = lane.TangentAt(s);
            Vector3 position = lane.PointAt(s) + direction * (template.Wheelbase / 2f);
            var go = Instantiate(prefab, position, Quaternion.LookRotation(direction));
            var car = go.GetComponent<CarDriver>();
            car.PlaceOn(lanes, lane, s);
            go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            Physics.SyncTransforms();
            cars.Add(car);
            return true;
        }
    }
}
