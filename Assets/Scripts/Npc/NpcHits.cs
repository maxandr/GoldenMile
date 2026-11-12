using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A townsperson as something that can be struck (<see cref="IHittable"/>): no health, but a blow
    /// shoves them back and they stand a moment (<see cref="NpcWander.Stagger"/>); the flinch itself is
    /// <see cref="HitReaction"/>. Server only, like the NPC's movement. Sitting in a bar
    /// (<see cref="BarSitter"/>) they keep the seat and only get angry.
    /// </summary>
    public class NpcHits : NetworkBehaviour, IHittable
    {
        [SerializeField] NpcWander wander;
        [Tooltip("Shove speed per m/s of the blow's impulse.")]
        [SerializeField] float pushPerImpulse = 0.15f;

        BarSitter sitter;

        void Awake() => TryGetComponent(out sitter);

        public void ServerHit(in Hit hit)
        {
            if (!IsServer || wander == null) return;
            // On a bar seat nobody is shoved: they make their feelings known instead.
            if (sitter != null && sitter.IsSeated)
            {
                sitter.ServerHit(hit);
                return;
            }
            Vector3 push = hit.knockdown.sqrMagnitude > 1e-4f ? hit.knockdown : hit.impulse * pushPerImpulse;
            wander.Stagger(push);
        }
    }
}
