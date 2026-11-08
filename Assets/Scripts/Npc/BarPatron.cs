using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A customer sitting in a bar: an in-scene placed NetworkObject on a stool or chair (PatronBuilder),
    /// who never leaves the seat. The server picks what they do next (just sit, look round, talk to the
    /// neighbour, sip the beer, watch the football) and how they take a goal (<see cref="FootballBroadcast"/>)
    /// or a blow; the one replicated byte drives the Animator, the head and the mug on every client, so
    /// the patron costs no NetworkTransform or NetworkAnimator traffic.
    /// </summary>
    public class BarPatron : NetworkBehaviour, IHittable
    {
        enum Activity : byte { Sit, LookAround, Talk, Drink, WatchTv, Cheer, Clap, Angry, Yell }

        static readonly int ActivityId = Animator.StringToHash("Activity");
        static readonly int DrinkingId = Animator.StringToHash("Drinking");

        [SerializeField] Animator animator;
        [SerializeField] PatronHead head;
        [Tooltip("The mug on the table or counter, hidden while it is in the hand.")]
        [SerializeField] GameObject tableMug;
        [SerializeField] GameObject heldMug;
        [Tooltip("The Drink clip's length: how long a sip takes.")]
        [SerializeField] float drinkSeconds = 4f;
        [Tooltip("The TV's screen, when it can be seen from this seat.")]
        [SerializeField] Transform tv;
        [SerializeField] bool hasNeighbour;
        [Tooltip("The neighbour's head (world).")]
        [SerializeField] Vector3 neighbourHead;
        [Tooltip("Cheers the red shirts; else the blue ones.")]
        [SerializeField] bool supportsHome;

        readonly NetworkVariable<byte> activity = new();

        // Server.
        float nextChange;
        long goalsSeen;
        float reactAt = -1f;

        void Awake()
        {
            // Not all in step: each sits at their own point of the clip, at their own pace.
            if (animator == null) return;
            animator.speed = Random.Range(0.9f, 1.1f);
            animator.Play(0, 0, Random.value);
        }

        public override void OnNetworkSpawn()
        {
            activity.OnValueChanged += OnActivityChanged;
            Apply((Activity)activity.Value);
            if (!IsServer) return;
            goalsSeen = FootballBroadcast.GoalCount;
            // Scattered, so that a whole bar does not change at once.
            nextChange = Time.time + Random.Range(0f, 12f);
        }

        public override void OnNetworkDespawn() => activity.OnValueChanged -= OnActivityChanged;

        void OnActivityChanged(byte previous, byte current) => Apply((Activity)current);

        void Apply(Activity now)
        {
            animator.SetInteger(ActivityId, (int)now);
            bool drinking = now == Activity.Drink;
            animator.SetBool(DrinkingId, drinking);
            if (tableMug != null) tableMug.SetActive(!drinking);
            if (heldMug != null) heldMug.SetActive(drinking);

            if (head == null) return;
            if (tv != null && now is Activity.WatchTv or Activity.Cheer or Activity.Clap or Activity.Angry or Activity.Yell)
                head.LookAt(tv.position);
            else if (hasNeighbour && now == Activity.Talk) head.LookAt(neighbourHead);
            else head.LookAway();
        }

        void Update()
        {
            if (!IsServer || !IsSpawned) return;

            long goals = FootballBroadcast.GoalCount;
            if (goals != goalsSeen)
            {
                goalsSeen = goals;
                // People take a moment to react, and not everyone is following the game.
                if (tv != null && Random.value < 0.85f) reactAt = Time.time + Random.Range(0.3f, 1.4f);
            }
            if (reactAt >= 0f && Time.time >= reactAt)
            {
                reactAt = -1f;
                bool glad = supportsHome == FootballBroadcast.LastGoalHome;
                Activity reaction = glad
                    ? (Random.value < 0.6f ? Activity.Cheer : Activity.Clap)
                    : (Random.value < 0.5f ? Activity.Angry : Activity.Yell);
                Do(reaction, Random.Range(3f, 5.5f));
                return;
            }
            if (Time.time >= nextChange) Next();
        }

        /// <summary>What to do next: the football when it can be seen, a chat, a sip, or just sitting.</summary>
        void Next()
        {
            float watch = tv != null ? 45f : 0f, talk = hasNeighbour ? 22f : 0f, drink = 20f, look = 10f, sit = 16f;
            float pick = Random.value * (watch + talk + drink + look + sit);

            if ((pick -= watch) < 0f) Do(Activity.WatchTv, Random.Range(15f, 40f));
            else if ((pick -= talk) < 0f) Do(Activity.Talk, Random.Range(12f, 28f));
            else if ((pick -= drink) < 0f) Do(Activity.Drink, drinkSeconds);
            else if ((pick -= look) < 0f) Do(Activity.LookAround, Random.Range(7f, 14f));
            else Do(Activity.Sit, Random.Range(10f, 25f));
        }

        void Do(Activity next, float seconds)
        {
            activity.Value = (byte)next;
            nextChange = Time.time + seconds;
        }

        /// <summary>Struck: the seat is kept (the flinch is <see cref="HitReaction"/>), but they make their feelings known.</summary>
        public void ServerHit(in Hit hit)
        {
            if (!IsServer) return;
            reactAt = -1f;
            Do(Random.value < 0.5f ? Activity.Angry : Activity.Yell, Random.Range(3f, 5f));
        }
    }
}
