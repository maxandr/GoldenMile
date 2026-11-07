using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Something that knocks a player down when it runs into them fast enough (a car today; a cart,
    /// a horse or a bar brawler later). Put the component implementing it on the root of the
    /// object: <c>PlayerKnockdown</c> finds it with GetComponentInParent from the collider it
    /// overlaps and ignores collisions with all colliders under it while the player is down.
    /// Lets the player react to hazards without depending on the modules that make them.
    /// </summary>
    public interface IKnockdownSource
    {
        /// <summary>
        /// World velocity as this instance sees it (it must work on every peer, not only on the
        /// server: the player's owner detects the hit against its own view of the world).
        /// </summary>
        Vector3 Velocity { get; }

        /// <summary>The object's root; implemented by Component.transform.</summary>
        Transform transform { get; }
    }
}
