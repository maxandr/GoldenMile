using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A free place to sit in an ordinary bar (baked by PatronBuilder.AddSeats, a child of the bar): a stool,
    /// a chair or a booth place. The transform is the seat's surface and +Z the way the sitter faces. The
    /// data is static and the same on every machine (<see cref="Id"/> is how a replicated
    /// <see cref="BarSitter"/> names its seat); who sits here (<see cref="Occupant"/>) is the server's.
    /// </summary>
    public class BarSeat : MonoBehaviour
    {
        [Tooltip("Scene-wide index, in the order PatronBuilder found the seats.")]
        [SerializeField] int id;
        [Tooltip("Where the sitter's mug stands (world).")]
        [SerializeField] Vector3 mug;
        [Tooltip("The TV's screen, when it can be seen from this seat.")]
        [SerializeField] Transform tv;
        [Tooltip("A floor point behind the seat (world): where a sitter comes from and gets up to.")]
        [SerializeField] Vector3 approach;

        /// <summary>Every seat that is enabled, on every machine.</summary>
        static readonly List<BarSeat> all = new();
        static readonly Dictionary<int, BarSeat> byId = new();

        /// <summary>How far from an entrance's inside spot a bar's seats are looked for.</summary>
        public const float SearchRadius = 14f;
        /// <summary>The nearest occupied seat within this is whom a sitter talks to.</summary>
        public const float TalkRadius = 2.4f;
        const float ApproachSnap = 1.5f;

        public int Id => id;
        public Vector3 Mug => mug;
        public Transform Tv => tv;
        /// <summary>The bar this seat is in.</summary>
        public Transform Bar => transform.parent;

        /// <summary>Server: who has claimed this seat (on the way to it, or sitting on it), or null.</summary>
        public BarSitter Occupant { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            all.Clear();
            byId.Clear();
        }

        void OnEnable()
        {
            all.Add(this);
            byId[id] = this;
        }

        void OnDisable()
        {
            all.Remove(this);
            if (byId.TryGetValue(id, out var registered) && registered == this) byId.Remove(id);
            Occupant = null;
        }

        /// <summary>The seat called <paramref name="id"/>, or null (not loaded yet, or never was).</summary>
        public static BarSeat Find(int id) => byId.TryGetValue(id, out var seat) ? seat : null;

        /// <summary>Server: takes the seat for <paramref name="who"/> unless someone else has it.</summary>
        public bool TryClaim(BarSitter who)
        {
            if (Occupant != null && Occupant != who) return false;
            Occupant = who;
            return true;
        }

        /// <summary>Server: gives the seat up (a no-op unless <paramref name="who"/> holds it).</summary>
        public void Release(BarSitter who)
        {
            if (Occupant == who) Occupant = null;
        }

        /// <summary>The floor point behind the seat, on the NavMesh; false when there is none within reach.</summary>
        public bool TryGetApproach(out Vector3 point)
        {
            if (NavMesh.SamplePosition(approach, out var hit, ApproachSnap, NavMesh.AllAreas))
            {
                point = hit.position;
                return true;
            }
            point = approach;
            return false;
        }

        /// <summary>
        /// Server: a random free seat in the bar nearest <paramref name="near"/> (within <see cref="SearchRadius"/>)
        /// whose approach point is on the NavMesh. Null when the bar is full, or there is no bar.
        /// </summary>
        public static BarSeat PickFree(Vector3 near, out Vector3 approachPoint)
        {
            approachPoint = default;
            Transform bar = null;
            float best = SearchRadius * SearchRadius;
            foreach (BarSeat s in all)
            {
                float d = (s.transform.position - near).sqrMagnitude;
                if (d < best) { best = d; bar = s.Bar; }
            }
            if (bar == null) return null;

            BarSeat pick = null;
            int seen = 0;
            foreach (BarSeat s in all)
            {
                if (s.Bar != bar || s.Occupant != null || !s.TryGetApproach(out Vector3 point)) continue;
                // Reservoir sampling: each free seat equally likely.
                if (Random.Range(0, ++seen) != 0) continue;
                pick = s;
                approachPoint = point;
            }
            return pick;
        }

        /// <summary>Server: someone has claimed a seat in the bar nearest <paramref name="near"/> (within <see cref="SearchRadius"/>).</summary>
        public static bool AnyOccupied(Vector3 near)
        {
            Transform bar = null;
            float best = SearchRadius * SearchRadius;
            foreach (BarSeat s in all)
            {
                float d = (s.transform.position - near).sqrMagnitude;
                if (d < best) { best = d; bar = s.Bar; }
            }
            if (bar == null) return false;
            foreach (BarSeat s in all)
                if (s.Bar == bar && s.Occupant != null) return true;
            return false;
        }

        /// <summary>Server: the nearest seat within <paramref name="radius"/> of this one that someone is sitting on (not <paramref name="except"/>), or null.</summary>
        public BarSeat NearestOccupied(float radius, BarSitter except)
        {
            BarSeat best = null;
            float bestD = radius * radius;
            foreach (BarSeat s in all)
            {
                if (s == this || s.Occupant == null || s.Occupant == except || !s.Occupant.IsSeated) continue;
                float d = (s.transform.position - transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }
    }
}
