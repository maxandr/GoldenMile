using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Events
{
    /// <summary>
    /// Server: paces the game events (<see cref="IGameEvent"/>: police, patrol squads, the flying saucer).
    /// Every so often it picks one kind at random, by weight, among those past their first delay and cooldown
    /// and below their limit, and asks it to start near the players. Nothing happens while nobody is in the game.
    /// Sits on the NetworkManager next to the events it paces (TownSceneBuilder adds it).
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class GameEventDirector : MonoBehaviour
    {
        [Tooltip("Seconds between one event starting and the director looking for the next (min, max).")]
        [SerializeField] Vector2 gap = new(15f, 40f);
        [Tooltip("Seconds to wait before trying again when the picked event found no room.")]
        [SerializeField, Min(0.5f)] float retry = 5f;

        class Slot
        {
            public IGameEvent Event;
            public float NotBefore;
        }

        NetworkManager network;
        readonly List<Slot> slots = new();
        readonly List<Slot> eligible = new();
        float nextPick;
        float nextCheck;
        bool running;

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
            slots.Clear();
            foreach (IGameEvent e in GetComponents<IGameEvent>())
            {
                Vector2 first = e.FirstDelay;
                slots.Add(new Slot { Event = e, NotBefore = Time.time + Random.Range(first.x, first.y) });
            }
            nextPick = Time.time + Random.Range(gap.x, gap.y);
            nextCheck = 0f;
            running = true;
        }

        void OnServerStopped(bool wasHost)
        {
            running = false;
            slots.Clear();
        }

        void Update()
        {
            if (!running || !network.IsServer || Time.time < nextCheck) return;
            nextCheck = Time.time + 0.5f;

            int players = PlayerPresence.Count;
            if (players == 0)
            {
                // Paused: the clock does not run while nobody is there.
                nextPick = Mathf.Max(nextPick, Time.time + 1f);
                return;
            }
            if (Time.time < nextPick) return;

            eligible.Clear();
            float total = 0f;
            foreach (Slot s in slots)
            {
                if (Time.time < s.NotBefore || s.Event.Weight <= 0f) continue;
                if (s.Event.Running >= s.Event.MaxRunning(players)) continue;
                eligible.Add(s);
                total += s.Event.Weight;
            }
            if (eligible.Count == 0)
            {
                nextPick = Time.time + retry;
                return;
            }

            float roll = Random.value * total;
            Slot picked = eligible[eligible.Count - 1];
            foreach (Slot s in eligible)
            {
                roll -= s.Event.Weight;
                if (roll <= 0f) { picked = s; break; }
            }

            if (picked.Event.TryStart())
            {
                Vector2 cool = picked.Event.Cooldown;
                picked.NotBefore = Time.time + Random.Range(cool.x, cool.y);
                nextPick = Time.time + Random.Range(gap.x, gap.y);
                Debug.Log($"[GameEventDirector] Started {picked.Event.EventName} ({picked.Event.Running} running, {players} player(s)).");
            }
            else
            {
                nextPick = Time.time + retry;
            }
        }
    }
}
