using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>A blow landed on something (a cue swing, a thrown ball, a dart).</summary>
    public struct Hit
    {
        /// <summary>Health taken (0..1 of a full bar).</summary>
        public float damage;
        /// <summary>Launch velocity of a knockdown (m/s); zero: the blow does not knock down.</summary>
        public Vector3 knockdown;
        /// <summary>Where the blow landed (world).</summary>
        public Vector3 point;
        /// <summary>Direction and strength of the blow (m/s of the striking thing, roughly): how hard the body flinches (<see cref="HitReaction"/>).</summary>
        public Vector3 impulse;
        /// <summary>The client whose player struck it.</summary>
        public ulong attacker;
    }

    /// <summary>
    /// Something that can be struck: a player (<c>PlayerHits</c>: health, knockdown), a townsperson
    /// (<c>NpcHits</c>: staggers). Put the component implementing it on the object's root; hitters find
    /// it with GetComponentInParent from the collider they touched (<see cref="Impact.Strike"/>).
    /// Server only: hits are decided on the server. Lets weapons and thrown things hurt characters
    /// without depending on the modules that make them.
    /// </summary>
    public interface IHittable
    {
        /// <summary>Server: apply the blow.</summary>
        void ServerHit(in Hit hit);

        /// <summary>The object's root; implemented by Component.transform.</summary>
        Transform transform { get; }
    }
}
