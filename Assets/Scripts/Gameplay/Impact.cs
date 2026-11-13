using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// What every blow does to what it lands on (server): the <see cref="IHittable"/> gets the hit
    /// (damage, knockdown, stagger) and the body flinches on every client (<see cref="HitReaction"/>).
    /// The one call hitters make (cue swing, thrown item, dart), so every kind of blow has the same impact.
    /// </summary>
    public static class Impact
    {
        /// <summary>The networked object a collider belongs to (the thing that is struck), or null.</summary>
        public static NetworkObject TargetOf(Component collider) => collider.GetComponentInParent<NetworkObject>();

        /// <summary>Whether a collider belongs to something a blow does anything to.</summary>
        public static bool IsStrikable(Component collider) =>
            collider.GetComponentInParent<IHittable>() != null || collider.GetComponentInParent<HitReaction>() != null;

        /// <summary>
        /// Server: <paramref name="hit"/> lands on what <paramref name="collider"/> belongs to; false if it is
        /// nothing strikable. Call it when the blow lands as the players see it. <paramref name="clientDelay"/>:
        /// how far behind the server the clients show the striking thing (see <see cref="HitReaction.ServerReact"/>).
        /// </summary>
        public static bool Strike(Component collider, in Hit hit, float clientDelay = 0f)
        {
            bool any = false;
            var target = collider.GetComponentInParent<IHittable>();
            if (target != null) { target.ServerHit(hit); any = true; }
            var reaction = collider.GetComponentInParent<HitReaction>();
            if (reaction != null) { reaction.ServerReact(hit.point, hit.impulse, clientDelay); any = true; }
            if (any && hit.attacker != NotAPlayer) Struck?.Invoke(hit, collider);
            return any;
        }

        /// <summary><see cref="Hit.attacker"/> of a blow no player struck (patrol cane, hooligan stick).</summary>
        public const ulong NotAPlayer = ulong.MaxValue;

        /// <summary>
        /// Server: a player's blow landed on something (the hit and the collider it landed on). The police watch it to
        /// catch fighting players.
        /// </summary>
        public static event System.Action<Hit, Component> Struck;
    }
}
