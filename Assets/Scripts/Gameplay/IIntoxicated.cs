using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Someone whose drunkenness others react to (the anti-alcohol patrol grannies, later the police).
    /// Implemented by the player's vitals; lets NPC code watch players without depending on Player.
    /// Live ones are in <see cref="Intoxicated.All"/> (every instance registers on spawn, on every peer).
    /// </summary>
    public interface IIntoxicated
    {
        /// <summary>0 sober .. 1 blind drunk (replicated, so valid on the server and every client).</summary>
        float Intoxication { get; }

        /// <summary>Lying on the ground (knocked down) right now, as far as this peer knows.</summary>
        bool IsDown { get; }

        /// <summary>The client that plays this character (matches <see cref="Hit.attacker"/>).</summary>
        ulong ClientId { get; }

        /// <summary>The character's root; implemented by Component.transform.</summary>
        Transform transform { get; }
    }

    /// <summary>The registry of <see cref="IIntoxicated"/> characters currently spawned.</summary>
    public static class Intoxicated
    {
        public static readonly List<IIntoxicated> All = new();

        /// <summary>The character played by <paramref name="clientId"/>, or null.</summary>
        public static IIntoxicated OfClient(ulong clientId)
        {
            foreach (var x in All)
                if (x.ClientId == clientId) return x;
            return null;
        }

        /// <summary>Whether <paramref name="x"/> is gone (destroyed Unity object or null).</summary>
        public static bool IsGone(IIntoxicated x) => x == null || (x is Object o && o == null);
    }
}
