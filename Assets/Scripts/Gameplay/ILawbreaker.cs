using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>What the police fine or arrest a player for.</summary>
    public enum Offence { Peeing, Fighting }

    /// <summary>
    /// Someone the police can catch: the player's <c>PlayerLaw</c>. Lets the police (Npc) and the prison desk
    /// fine, jail and release players without depending on the Player module. Live ones are in
    /// <see cref="Lawbreakers.All"/> (every instance registers on spawn, on every peer). Getters are replicated
    /// (valid everywhere); <c>Server*</c> methods are server only.
    /// </summary>
    public interface ILawbreaker
    {
        /// <summary>The client that plays this character (matches <see cref="Hit.attacker"/>).</summary>
        ulong ClientId { get; }

        /// <summary>The character's root; implemented by Component.transform.</summary>
        Transform transform { get; }

        /// <summary>Peeing right now (the replicated pee flag).</summary>
        bool IsPeeing { get; }

        /// <summary>Sitting a sentence in a prison yard.</summary>
        bool IsJailed { get; }

        /// <summary>A vanish-teleport-appear transition (arrest, release) is in progress.</summary>
        bool IsArresting { get; }

        /// <summary>Server: <c>Time.time</c> when they last became free (sentence served or bailed out); very negative before.</summary>
        float ServerFreedAt { get; }

        /// <summary>
        /// Whether an officer may fine or arrest them now: not jailed, not in an arrest already, not knocked down,
        /// not abducted. An officer that reaches someone who cannot be arrested waits beside them.
        /// </summary>
        bool CanBeArrested { get; }

        /// <summary>Seconds of the sentence left (0 when free).</summary>
        float JailSecondsLeft { get; }

        /// <summary>Their money.</summary>
        IWallet Wallet { get; }

        /// <summary>Server: shows <paramref name="text"/> to this player only (GameMessages on the owner).</summary>
        void ServerTell(string text);

        /// <summary>
        /// Server: arrested with no money for the fine. The player vanishes like an old TV switching off
        /// (<see cref="CrtEffect"/>, on every client), reappears at <paramref name="cell"/> facing
        /// <paramref name="cellYaw"/> and sits <paramref name="sentenceSeconds"/>; when the time is up they walk out at
        /// <paramref name="release"/> (in front of the gate of that prison). Stops peeing; locks movement while vanishing.
        /// </summary>
        void ServerArrest(Vector3 cell, float cellYaw, Vector3 release, float releaseYaw, float sentenceSeconds);

        /// <summary>
        /// Server: bailed out (or freed): appears at <paramref name="at"/> facing <paramref name="yaw"/>, free. False when
        /// refused (not jailed or being arrested, or the sentence-served transition is already running): the caller
        /// must then not take any money.
        /// </summary>
        bool ServerRelease(Vector3 at, float yaw);
    }

    /// <summary>The registry of <see cref="ILawbreaker"/>s currently spawned.</summary>
    public static class Lawbreakers
    {
        public static readonly List<ILawbreaker> All = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        /// <summary>The character played by <paramref name="clientId"/>, or null.</summary>
        public static ILawbreaker OfClient(ulong clientId)
        {
            foreach (var x in All)
                if (x.ClientId == clientId) return x;
            return null;
        }

        /// <summary>Whether <paramref name="x"/> is gone (destroyed Unity object or null).</summary>
        public static bool IsGone(ILawbreaker x) => x == null || (x is Object o && o == null);
    }
}
