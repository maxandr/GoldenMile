using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Someone a tractor beam can carry off (a player: <c>PlayerAbduction</c>; a townsperson:
    /// <c>NpcAbduction</c>). The abductor (the flying saucer) sees its victims only through this, and
    /// they know nothing of saucers: they are told which networked object carries them and move
    /// themselves from <see cref="Abduction"/>, each on the machine that owns its movement (a player's
    /// owner, the server for an NPC). All calls are server only. Live ones are in <see cref="Abductables.All"/>.
    /// </summary>
    public interface IAbductable
    {
        /// <summary>Server: standing somewhere a beam may take them from, and not already taken.</summary>
        bool CanBeAbducted { get; }

        /// <summary>Server: the beam of <paramref name="carrier"/> takes hold. The victim floats up under it as <paramref name="lift"/> says, starting now.</summary>
        void ServerSeize(NetworkObject carrier, in TractorLift lift);

        /// <summary>
        /// Server: the lift is over, the victim is at the carrier. True: it rides inside, out of sight,
        /// until <see cref="ServerRelease"/>; false: it is gone for good (and no longer exists).
        /// </summary>
        bool ServerTakeAboard();

        /// <summary>Server: let go where it is: out of the beam (pulled free) or out of the carrier (dropped off). It falls.</summary>
        void ServerRelease();

        /// <summary>The character's root; implemented by Component.transform.</summary>
        Transform transform { get; }
    }

    /// <summary>The registry of <see cref="IAbductable"/> characters currently spawned (filled on the server).</summary>
    public static class Abductables
    {
        public static readonly List<IAbductable> All = new();

        /// <summary>Whether <paramref name="x"/> is gone (destroyed Unity object or null).</summary>
        public static bool IsGone(IAbductable x) => x == null || (x is UnityEngine.Object o && o == null);
    }

    /// <summary>Someone who can pull a victim out of a beam; told when they did (to play the pull).</summary>
    public interface IRescuer
    {
        /// <summary>Server: this character has just pulled someone free.</summary>
        void ServerPulledFree();
    }

    /// <summary>
    /// How a tractor beam lifts: first the victim hangs low for <see cref="holdTime"/> seconds, slowly
    /// rising to <see cref="holdHeight"/> (this is when someone on the ground can still reach them),
    /// then it is pulled up to the carrier within <see cref="liftTime"/>.
    /// </summary>
    [Serializable]
    public struct TractorLift : INetworkSerializable, IEquatable<TractorLift>
    {
        public float holdTime, holdHeight, liftTime;

        public float Duration => holdTime + liftTime;

        /// <summary>Height of the feet above the ground <paramref name="t"/> seconds after the beam took hold; <paramref name="top"/>: where the lift ends.</summary>
        public float HeightAt(float t, float top)
        {
            if (t <= holdTime) return holdHeight * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(holdTime, 0.01f)));
            float u = Mathf.Clamp01((t - holdTime) / Mathf.Max(liftTime, 0.01f));
            return Mathf.Lerp(holdHeight, Mathf.Max(top, holdHeight), u * u);
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref holdTime);
            serializer.SerializeValue(ref holdHeight);
            serializer.SerializeValue(ref liftTime);
        }

        public bool Equals(TractorLift other) => holdTime == other.holdTime && holdHeight == other.holdHeight && liftTime == other.liftTime;
    }

    /// <summary>
    /// What a victim knows about being abducted: by whom, since when (server time) and from what
    /// ground height. Small enough to replicate, so the machine that moves the victim can compute
    /// where it is from the carrier's transform alone (<see cref="TryPosition"/>).
    /// </summary>
    public struct Abduction : INetworkSerializable, IEquatable<Abduction>
    {
        public enum Phase : byte { None, Held, Aboard }

        public Phase phase;
        public NetworkObjectReference carrier;
        public double since;
        public float ground;
        public TractorLift lift;

        /// <summary>How far under the carrier's origin (its underside) the feet stop at the top of the lift.</summary>
        public const float TopClearance = 1.2f;
        /// <summary>Riding inside: this far above the carrier's origin.</summary>
        public const float AboardHeight = 0.6f;

        public static Abduction Seized(NetworkObject by, in TractorLift lift, float groundHeight) => new()
        {
            phase = Phase.Held, carrier = by, lift = lift, ground = groundHeight,
            since = by.NetworkManager.ServerTime.Time,
        };

        public Abduction Boarded()
        {
            Abduction a = this;
            a.phase = Phase.Aboard;
            return a;
        }

        /// <summary>Seconds since the beam took hold, on this machine's view of the server clock.</summary>
        public float Elapsed(NetworkManager network) => (float)(network.ServerTime.Time - since);

        /// <summary>
        /// Where the victim's root belongs now, coming from <paramref name="current"/>: under the
        /// carrier, drifting onto the beam's axis and up; or inside it. False while the carrier is
        /// not known here (not spawned yet, or gone).
        /// </summary>
        public bool TryPosition(NetworkManager network, Vector3 current, float deltaTime, out Vector3 position)
        {
            position = current;
            if (phase == Phase.None || !carrier.TryGet(out NetworkObject by, network)) return false;
            Vector3 origin = by.transform.position;
            if (phase == Phase.Aboard)
            {
                position = origin + Vector3.up * AboardHeight;
                return true;
            }
            float height = lift.HeightAt(Elapsed(network), origin.y - TopClearance - ground);
            Vector2 flat = Vector2.Lerp(new Vector2(current.x, current.z), new Vector2(origin.x, origin.z), 1f - Mathf.Exp(-3f * deltaTime));
            position = new Vector3(flat.x, ground + height, flat.y);
            return true;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref phase);
            serializer.SerializeValue(ref carrier);
            serializer.SerializeValue(ref since);
            serializer.SerializeValue(ref ground);
            lift.NetworkSerialize(serializer);
        }

        public bool Equals(Abduction other) =>
            phase == other.phase && carrier.Equals(other.carrier) && since == other.since && ground == other.ground && lift.Equals(other.lift);
    }
}
