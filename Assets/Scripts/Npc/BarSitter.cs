using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A townsperson who can sit down in a bar (<see cref="BarSeat"/>): on the townsfolk prefabs except Grandma.
    /// The <see cref="Townsperson"/> on a bar errand walks to the seat's approach point and calls
    /// <see cref="TrySit"/>; the server then moves the body over half a second from there to the seated pose
    /// (NetworkTransform carries it), keeps the NavMeshAgent off, and lets <see cref="PatronMood"/> pick what
    /// they do (the same as <see cref="BarPatron"/>'s). <see cref="StandUp"/> reverses the move and switches the
    /// agent back on.
    /// The Animator's Seated, Activity and Drinking parameters are set on the server only (NetworkAnimator
    /// replicates them); what NetworkAnimator cannot carry (the mugs, the head turning to the TV or the
    /// neighbour) every client derives from the three replicated values here.
    /// </summary>
    [RequireComponent(typeof(NpcWander))]
    public class BarSitter : NetworkBehaviour
    {
        enum Phase { None, Sitting, Seated, Rising }

        static readonly int SeatedId = Animator.StringToHash("Seated");
        static readonly int ActivityId = Animator.StringToHash("Activity");
        static readonly int DrinkingId = Animator.StringToHash("Drinking");
        static readonly int SpeedId = Animator.StringToHash("Speed");

        const float SitSeconds = 0.5f, RiseSeconds = 0.6f, ContextSeconds = 2f;
        /// <summary>A neighbour's head, above their seat.</summary>
        static readonly Vector3 HeadAboveSeat = new(0f, 0.75f, 0f);

        [SerializeField] Animator animator;
        [SerializeField] PatronHead head;
        [Tooltip("The mug on the table or counter, hidden while it is in the hand or nobody sits.")]
        [SerializeField] GameObject tableMug;
        [SerializeField] GameObject heldMug;
        [Tooltip("Where the seat's surface is, in the root's space, when standing in the prefab (PatronBuilder.SeatedOn).")]
        [SerializeField] Vector3 seatContact;
        [Tooltip("The Drink clip's length: how long a sip takes.")]
        [SerializeField] float drinkSeconds = 3.7f;

        /// <summary>The <see cref="BarSeat.Id"/> sat on (from the moment of sitting down), or -1.</summary>
        readonly NetworkVariable<short> seatId = new(-1);
        readonly NetworkVariable<byte> activity = new();
        /// <summary>The <see cref="BarSeat.Id"/> of whom they talk to while talking, else -1.</summary>
        readonly NetworkVariable<short> neighbourId = new(-1);

        NpcWander wander;
        BarSeat shownSeat; // every machine: where the table mug stands

        // Server.
        Phase phase;
        BarSeat seat, neighbour;
        PatronMood mood;
        Vector3 fromPosition, toPosition, standPosition;
        Quaternion fromRotation, toRotation;
        float moveTime, moveSeconds, nextContext;

        /// <summary>Server: has a seat (on it, or sitting down or getting up).</summary>
        public bool IsSeated => phase != Phase.None;

        void Awake() => wander = GetComponent<NpcWander>();

        public override void OnNetworkSpawn()
        {
            seatId.OnValueChanged += OnSeatChanged;
            activity.OnValueChanged += OnActivityChanged;
            neighbourId.OnValueChanged += OnNeighbourChanged;
            if (IsServer && phase == Phase.Seated && seat != null)
            {
                // Sat down by SitNow before the spawn.
                neighbourId.Value = -1;
                activity.Value = 0;
                seatId.Value = (short)seat.Id;
            }
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            seatId.OnValueChanged -= OnSeatChanged;
            activity.OnValueChanged -= OnActivityChanged;
            neighbourId.OnValueChanged -= OnNeighbourChanged;
            if (IsServer && seat != null) seat.Release(this);
            seat = null;
            phase = Phase.None;
        }

        void OnSeatChanged(short previous, short current) => Refresh();
        void OnActivityChanged(byte previous, byte current) => Refresh();
        void OnNeighbourChanged(short previous, short current) => Refresh();

        // ------------------------------------------------------------ every machine

        /// <summary>The mugs and the head, from what is replicated. Not the Animator (NetworkAnimator).</summary>
        void Refresh()
        {
            shownSeat = seatId.Value >= 0 ? BarSeat.Find(seatId.Value) : null;
            var now = (PatronMood.Activity)activity.Value;
            bool seated = shownSeat != null;
            bool drinking = seated && now == PatronMood.Activity.Drink;
            if (tableMug != null) tableMug.SetActive(seated && !drinking);
            if (heldMug != null) heldMug.SetActive(drinking);

            if (head == null) return;
            BarSeat other = neighbourId.Value >= 0 ? BarSeat.Find(neighbourId.Value) : null;
            if (seated && shownSeat.Tv != null && now is PatronMood.Activity.WatchTv or PatronMood.Activity.Cheer or PatronMood.Activity.Clap
                    or PatronMood.Activity.Angry or PatronMood.Activity.Yell)
                head.LookAt(shownSeat.Tv.position);
            else if (seated && other != null && now == PatronMood.Activity.Talk) head.LookAt(other.transform.position + HeadAboveSeat);
            else head.LookAway();
        }

        void LateUpdate()
        {
            // The mug stays on the table while the body slides to the seat.
            if (shownSeat != null && tableMug != null && tableMug.activeSelf) tableMug.transform.SetPositionAndRotation(shownSeat.Mug, shownSeat.transform.rotation);
        }

        // ------------------------------------------------------------ server

        /// <summary>
        /// Server: sits down on <paramref name="target"/> (claiming it): the body, standing at the approach point,
        /// moves to the seated pose. False if someone else has the seat or this one is not free to sit.
        /// </summary>
        public bool TrySit(BarSeat target)
        {
            if (!IsServer || !IsSpawned || phase != Phase.None || target == null || !target.TryClaim(this)) return false;
            seat = target;
            wander.Halt();
            wander.SetAgentActive(false);

            Vector3 facing = target.transform.forward;
            facing.y = 0f;
            toRotation = Quaternion.LookRotation(facing);
            toPosition = target.transform.position - toRotation * seatContact;
            fromPosition = standPosition = transform.position;
            fromRotation = transform.rotation;
            Begin(Phase.Sitting, SitSeconds);

            mood = new PatronMood(drinkSeconds) { HasTv = target.Tv != null, SupportsHome = Random.value < 0.5f };
            mood.Begin(Time.time, 8f);
            nextContext = 0f;
            neighbour = null;

            animator.SetFloat(SpeedId, 0f);
            animator.SetBool(SeatedId, true);
            animator.SetInteger(ActivityId, 0);
            animator.SetBool(DrinkingId, false);
            neighbourId.Value = -1;
            activity.Value = 0;
            seatId.Value = (short)target.Id;
            return true;
        }

        /// <summary>
        /// Server, before spawning: claims <paramref name="target"/> and puts the body straight into the seated pose
        /// (no slide); <paramref name="standPoint"/> is where <see cref="StandUp"/> brings them back to. The replicated
        /// values are set when the object spawns. False if someone else has the seat.
        /// </summary>
        public bool SitNow(BarSeat target, Vector3 standPoint)
        {
            if (IsSpawned || phase != Phase.None || target == null || !target.TryClaim(this)) return false;
            seat = target;
            Vector3 facing = target.transform.forward;
            facing.y = 0f;
            Quaternion rotation = Quaternion.LookRotation(facing);
            standPosition = standPoint;
            transform.SetPositionAndRotation(target.transform.position - rotation * seatContact, rotation);
            phase = Phase.Seated;

            mood = new PatronMood(drinkSeconds) { HasTv = target.Tv != null, SupportsHome = Random.value < 0.5f };
            mood.Begin(Time.time, 8f);
            nextContext = 0f;
            neighbour = null;

            animator.SetFloat(SpeedId, 0f);
            animator.SetBool(SeatedId, true);
            animator.SetInteger(ActivityId, 0);
            animator.SetBool(DrinkingId, false);
            return true;
        }

        /// <summary>Server: gets up and moves back to where they came from; <see cref="IsSeated"/> turns false and the agent is on again once they stand.</summary>
        public void StandUp()
        {
            if (!IsServer || phase is Phase.None or Phase.Rising) return;
            fromPosition = transform.position;
            fromRotation = transform.rotation;
            toPosition = standPosition;
            // Turned away from the seat, towards the way out.
            Vector3 away = -seat.transform.forward;
            away.y = 0f;
            toRotation = Quaternion.LookRotation(away);
            Begin(Phase.Rising, RiseSeconds);
            ClearReplicated();
            animator.SetBool(SeatedId, false);
            animator.SetBool(DrinkingId, false);
            animator.SetInteger(ActivityId, 0);
        }

        /// <summary>Server: something else takes the body (a tractor beam): off the seat at once, where they are.</summary>
        public void Abort()
        {
            if (!IsServer || phase == Phase.None) return;
            if (seat != null) seat.Release(this);
            seat = null;
            phase = Phase.None;
            ClearReplicated();
            animator.SetBool(SeatedId, false);
            animator.SetBool(DrinkingId, false);
            animator.SetInteger(ActivityId, 0);
        }

        /// <summary>Server: struck while sitting: the seat is kept (the flinch is <see cref="HitReaction"/>), but they make their feelings known.</summary>
        public void ServerHit(in Hit hit)
        {
            if (!IsServer || phase is Phase.None or Phase.Rising || mood == null) return;
            mood.Hit(Time.time);
            Publish();
        }

        void Begin(Phase next, float seconds)
        {
            phase = next;
            moveTime = 0f;
            moveSeconds = seconds;
        }

        void ClearReplicated()
        {
            neighbourId.Value = -1;
            activity.Value = 0;
            seatId.Value = -1;
        }

        void Update()
        {
            if (!IsServer || !IsSpawned) return;
            switch (phase)
            {
                case Phase.Sitting:
                    if (Move()) phase = Phase.Seated;
                    break;
                case Phase.Rising:
                    if (!Move()) break;
                    seat.Release(this);
                    seat = null;
                    phase = Phase.None;
                    wander.SetAgentActive(true);
                    break;
                case Phase.Seated:
                    TickMood();
                    break;
            }
        }

        /// <summary>Slides the body along the sit or rise; true once it is there.</summary>
        bool Move()
        {
            moveTime += Time.deltaTime / moveSeconds;
            float t = Mathf.Clamp01(moveTime);
            t = t * t * (3f - 2f * t);
            transform.SetPositionAndRotation(Vector3.Lerp(fromPosition, toPosition, t), Quaternion.Slerp(fromRotation, toRotation, t));
            return moveTime >= 1f;
        }

        void TickMood()
        {
            if (Time.time >= nextContext)
            {
                // Who sits near enough for a chat changes as people come and go.
                nextContext = Time.time + ContextSeconds;
                neighbour = seat.NearestOccupied(BarSeat.TalkRadius, this);
                mood.HasNeighbour = neighbour != null;
            }
            bool changed = mood.Tick(Time.time);
            // The neighbour got up mid-chat: no one to talk to, so something else.
            if (!changed && mood.Current == PatronMood.Activity.Talk && neighbour != null && (neighbour.Occupant == null || !neighbour.Occupant.IsSeated))
            {
                neighbour = null;
                mood.HasNeighbour = false;
                mood.Reconsider(Time.time);
                changed = true;
            }
            if (changed) Publish();
        }

        void Publish()
        {
            PatronMood.Activity now = mood.Current;
            neighbourId.Value = now == PatronMood.Activity.Talk && neighbour != null ? (short)neighbour.Id : (short)-1;
            activity.Value = (byte)now;
            animator.SetInteger(ActivityId, (int)now);
            animator.SetBool(DrinkingId, now == PatronMood.Activity.Drink);
        }
    }
}
