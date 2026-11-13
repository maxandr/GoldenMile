using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// What NPCs share to decide "I can see that": a view cone test and a line of sight check that ignores the
    /// seer, the seen, loose items and whatever the caller names (other characters do not hide anyone).
    /// </summary>
    public static class Sight
    {
        static readonly RaycastHit[] hits = new RaycastHit[8];

        /// <summary>Whether <paramref name="to"/> is within <paramref name="range"/> (horizontal) and the cone of
        /// <paramref name="fullAngle"/> degrees round <paramref name="forward"/>; closer than <paramref name="closeRange"/> it is always noticed.</summary>
        public static bool InCone(Vector3 from, Vector3 forward, Vector3 to, float range, float fullAngle, float closeRange)
        {
            Vector3 d = to - from;
            d.y = 0f;
            float dist = d.magnitude;
            if (dist > range) return false;
            if (dist <= closeRange) return true;
            forward.y = 0f;
            return Vector3.Angle(forward, d) <= fullAngle * 0.5f;
        }

        /// <summary>
        /// Whether nothing solid is between <paramref name="eye"/> and <paramref name="target"/> (aimed at
        /// <paramref name="targetHeight"/> above its position). <paramref name="ignore"/> names more colliders to see through.
        /// </summary>
        public static bool IsClear(Transform self, Vector3 eye, Transform target, float targetHeight, System.Predicate<Collider> ignore = null)
        {
            Vector3 point = target.position + Vector3.up * targetHeight;
            Vector3 dir = point - eye;
            int n = Physics.RaycastNonAlloc(eye, dir.normalized, hits, dir.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = hits[i].collider;
                if (c.transform.IsChildOf(self) || c.transform.IsChildOf(target)) continue;
                if (ignore != null && ignore(c)) continue;
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue; // loose items
                return false;
            }
            return true;
        }
    }
}
