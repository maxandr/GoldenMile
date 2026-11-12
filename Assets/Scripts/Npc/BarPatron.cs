using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A customer sitting in a bar: an in-scene placed NetworkObject on a stool or chair (PatronBuilder),
    /// who never leaves the seat (the island bar's; the other bars' customers are townsfolk, see
    /// <see cref="BarSitter"/>). The server picks what they do next (just sit, look round, talk to the
    /// neighbour, sip the beer, watch the football) and how they take a goal (<see cref="FootballBroadcast"/>)
    /// or a blow, in <see cref="PatronMood"/>; the one replicated byte drives the Animator, the head and the
    /// mug on every client, so the patron costs no NetworkTransform or NetworkAnimator traffic.
    /// </summary>
    public class BarPatron : NetworkBehaviour, IHittable
    {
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
        PatronMood mood;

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
            Apply((PatronMood.Activity)activity.Value);
            if (!IsServer) return;
            mood = new PatronMood(drinkSeconds) { HasTv = tv != null, HasNeighbour = hasNeighbour, SupportsHome = supportsHome };
            // Scattered, so that a whole bar does not change at once.
            mood.Begin(Time.time, 12f);
        }

        public override void OnNetworkDespawn() => activity.OnValueChanged -= OnActivityChanged;

        void OnActivityChanged(byte previous, byte current) => Apply((PatronMood.Activity)current);

        void Apply(PatronMood.Activity now)
        {
            animator.SetInteger(ActivityId, (int)now);
            bool drinking = now == PatronMood.Activity.Drink;
            animator.SetBool(DrinkingId, drinking);
            if (tableMug != null) tableMug.SetActive(!drinking);
            if (heldMug != null) heldMug.SetActive(drinking);

            if (head == null) return;
            if (tv != null && now is PatronMood.Activity.WatchTv or PatronMood.Activity.Cheer or PatronMood.Activity.Clap
                    or PatronMood.Activity.Angry or PatronMood.Activity.Yell)
                head.LookAt(tv.position);
            else if (hasNeighbour && now == PatronMood.Activity.Talk) head.LookAt(neighbourHead);
            else head.LookAway();
        }

        void Update()
        {
            if (!IsServer || !IsSpawned) return;
            if (mood.Tick(Time.time)) activity.Value = (byte)mood.Current;
        }

        /// <summary>Struck: the seat is kept (the flinch is <see cref="HitReaction"/>), but they make their feelings known.</summary>
        public void ServerHit(in Hit hit)
        {
            if (!IsServer) return;
            mood.Hit(Time.time);
            activity.Value = (byte)mood.Current;
        }
    }
}
