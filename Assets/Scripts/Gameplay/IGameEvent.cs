using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// One kind of game event (police on patrol, an anti-alcohol squad, a flying saucer) that the
    /// GameEventDirector paces. Implemented by a MonoBehaviour on the NetworkManager; it owns what it spawns
    /// and removes it again once it is out of the players' life zone (<see cref="PlayerPresence"/>).
    /// Server only.
    /// </summary>
    public interface IGameEvent
    {
        string EventName { get; }

        /// <summary>How likely this kind is picked among the eligible ones.</summary>
        float Weight { get; }

        /// <summary>Seconds (min, max) from the start of a game before it may first run.</summary>
        Vector2 FirstDelay { get; }

        /// <summary>Seconds (min, max) after one starts before the next of this kind may start.</summary>
        Vector2 Cooldown { get; }

        /// <summary>How many may run at once with <paramref name="players"/> in the game.</summary>
        int MaxRunning(int players);

        /// <summary>How many are running now.</summary>
        int Running { get; }

        /// <summary>Server: starts one near the players; false if nothing fit now (no spot, no victim, no NavMesh yet).</summary>
        bool TryStart();
    }
}
