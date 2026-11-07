using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// The player as something that can be struck (<see cref="IHittable"/>): a cue swing, a thrown
    /// ball, a dart. The server takes the health (<see cref="PlayerVitals.Damage"/>); a blow with a
    /// knockdown tells the owner, who goes ragdoll (<see cref="PlayerKnockdown.KnockDown"/>; the
    /// knockdown is owner-authoritative like the car hits).
    /// </summary>
    public class PlayerHits : NetworkBehaviour, IHittable
    {
        [SerializeField] PlayerVitals vitals;
        [SerializeField] PlayerKnockdown knockdown;

        public void ServerHit(in Hit hit)
        {
            if (!IsServer || !IsSpawned) return;
            if (hit.damage > 0f && vitals != null) vitals.Damage(hit.damage);
            if (hit.knockdown.sqrMagnitude > 1e-4f) KnockRpc(hit.knockdown);
        }

        [Rpc(SendTo.Owner)]
        void KnockRpc(Vector3 launch)
        {
            if (knockdown != null) knockdown.KnockDown(launch);
        }
    }
}
