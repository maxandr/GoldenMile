using System.Collections.Generic;
using GoldenMile.Gameplay;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A gang of street hooligans (server only, plain data shared by its members): they roam the
    /// sidewalks behind a leader and now and then pick on a player. The members (<see cref="Hooligan"/>)
    /// do the moving and the beating; the gang holds what they share: where the leader is heading,
    /// who they are after, how many blows and knockdowns that target has taken and when the gang
    /// may pick on someone again. The leader (first member) ticks it every frame; a beaten member
    /// leaves the list and runs away crying.
    /// </summary>
    public sealed class HooliganGang
    {
        public readonly List<Hooligan> Members = new();

        /// <summary>Where the gang roams and how far from there.</summary>
        public Vector3 Center;
        public float Radius = 60f;

        /// <summary>Where the leader is walking to.</summary>
        public Vector3 Goal;
        public bool HasGoal;

        /// <summary>Who the gang is after, or null while roaming.</summary>
        public IIntoxicated Target { get; private set; }
        /// <summary>The target hit one of us: chased whatever the odds.</summary>
        public bool Provoked { get; private set; }
        public float TargetSince { get; private set; }
        /// <summary>Blows landed on the current target (every few knocks them down).</summary>
        public int Blows;
        /// <summary>Times the current target was knocked down.</summary>
        public int Knockdowns;
        /// <summary>Time the gang leaves the target alone (they had their fun); 0 while not decided.</summary>
        public float SatisfiedAt;
        /// <summary>The gang does not pick on anyone before this time.</summary>
        public float CooldownUntil;

        public bool HasTarget => !Intoxicated.IsGone(Target);

        /// <summary>First member still in the fight, or null if none is.</summary>
        public Hooligan Leader
        {
            get
            {
                foreach (var m in Members)
                    if (m != null && !m.IsFleeing) return m;
                return null;
            }
        }

        public bool AllDown => Leader == null;

        /// <summary>Members still in the fight.</summary>
        public int LiveCount
        {
            get
            {
                int n = 0;
                foreach (var m in Members)
                    if (m != null && !m.IsFleeing) n++;
                return n;
            }
        }

        /// <summary>Place of <paramref name="member"/> among the members still in the fight (0: leader).</summary>
        public int LiveIndex(Hooligan member)
        {
            int n = 0;
            foreach (var m in Members)
            {
                if (m == member) return n;
                if (m != null && !m.IsFleeing) n++;
            }
            return 0;
        }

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
            Knockdowns = 0;
            SatisfiedAt = 0f;
            return true;
        }

        public void ClearTarget()
        {
            Target = null;
            Provoked = false;
            HasGoal = false;
            Blows = 0;
            Knockdowns = 0;
            SatisfiedAt = 0f;
        }
    }
}
