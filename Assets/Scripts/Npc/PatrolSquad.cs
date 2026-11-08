using System.Collections.Generic;
using GoldenMile.Gameplay;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A band of anti-alcohol patrol grannies (server only, plain data shared by its members): they
    /// walk the town together behind a leader and go after one drunk at a time. The members
    /// (<see cref="GrandmaPatrol"/>) do the moving and the beating; the squad holds what they share:
    /// where the patrol is heading, who they are after and how many blows have landed on them.
    /// The leader (first live member) ticks it every frame.
    /// </summary>
    public sealed class PatrolSquad
    {
        public readonly List<GrandmaPatrol> Members = new();

        /// <summary>Middle of the town and how far from it the patrol goes.</summary>
        public Vector3 Center;
        public float Radius = 60f;

        /// <summary>Where the leader is walking to.</summary>
        public Vector3 Goal;
        public bool HasGoal;

        /// <summary>Who the squad is after, or null while patrolling.</summary>
        public IIntoxicated Target { get; private set; }
        /// <summary>The target hit one of us: chased whatever their intoxication.</summary>
        public bool Provoked { get; private set; }
        public float TargetSince { get; private set; }
        /// <summary>Blows landed on the current target (every few knocks them down).</summary>
        public int Blows;

        public GrandmaPatrol Leader => Members.Count > 0 ? Members[0] : null;

        public bool HasTarget => !Intoxicated.IsGone(Target);

        /// <summary>Goes after <paramref name="target"/>; false if already after them (a provocation still sticks).</summary>
        public bool SetTarget(IIntoxicated target, bool provoked)
        {
            if (Intoxicated.IsGone(target)) return false;
            if (HasTarget && Target == target)
            {
                Provoked |= provoked;
                return false;
            }
            Target = target;
            Provoked = provoked;
            TargetSince = Time.time;
            Blows = 0;
            return true;
        }

        public void ClearTarget()
        {
            Target = null;
            Provoked = false;
            HasGoal = false;
        }

        /// <summary>Formation spot of member <paramref name="slot"/> (1..) behind the leader: pairs side by side.</summary>
        public static Vector3 FormationOffset(int slot, Transform leader, float spacing)
        {
            int row = (slot + 1) / 2;
            float side = slot % 2 == 1 ? -1f : 1f;
            return leader.right * (side * spacing * 0.6f) - leader.forward * (row * spacing);
        }
    }
}
