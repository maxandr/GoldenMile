using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A granny of the anti-alcohol patrol ("Grannies Against Booze", the crossed-out bottle on the
    /// chest and the armband). The squad (<see cref="PatrolSquad"/>) walks the town in a little column
    /// behind its leader; whoever they see with intoxication of at least <see cref="spotAt"/> (40%) gets
    /// a shaken fist, then the whole squad runs at them and beats them with their canes until they
    /// sober up below <see cref="forgetBelow"/>, get away or the grannies tire. Every few blows knock
    /// the drunk down; nobody is hit while lying down. Hitting a granny sets the squad on you sober or not.
    /// On patrol they keep to the sidewalks and zebras (<see cref="Pedestrians"/>); a chase goes anywhere
    /// (the road is no refuge), and afterwards each goes back to the nearest sidewalk.
    ///
    /// Server-authoritative like the townsfolk (<see cref="NpcWander"/>): the NavMeshAgent runs on the
    /// server only; NetworkTransform and NetworkAnimator (Server mode) show the rest. Animator
    /// (PatrolGrandma.controller, CharacterSetup): Speed in m/s, bools Alerted (shake fist) and Swinging
    /// (cane blow), upper-body layer, so the legs keep walking.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class GrandmaPatrol : NetworkBehaviour, IHittable
    {
        [SerializeField] Animator animator;

        [Header("Speeds (m/s)")]
        [SerializeField] float patrolSpeed = 0.65f;
        [SerializeField] float chaseSpeed = 2.4f;
        [Tooltip("Spacing of the column while patrolling (m).")]
        [SerializeField] float spacing = 1.1f;

        [Header("Spotting")]
        [Tooltip("Intoxication (0..1) at which a granny goes for you.")]
        [SerializeField, Range(0f, 1f)] float spotAt = 0.4f;
        [Tooltip("Intoxication below which they let you go (unless you hit one of them).")]
        [SerializeField, Range(0f, 1f)] float forgetBelow = 0.3f;
        [SerializeField] float sightRadius = 14f;
        [Tooltip("Field of view (degrees, full angle); closer than 3 m they notice you anyway.")]
        [SerializeField] float sightAngle = 220f;
        [Tooltip("The squad gives up when the target is this far from the leader (m) ...")]
        [SerializeField] float giveUpDistance = 32f;
        [Tooltip("... or after chasing this long (s).")]
        [SerializeField] float giveUpTime = 70f;
        [Tooltip("How long a granny shakes her fist before she runs (s).")]
        [SerializeField] float alertTime = 1.3f;

        [Header("Cane")]
        [Tooltip("A granny swings when the target is this close (m, horizontal).")]
        [SerializeField] float swingRange = 1.15f;
        [Tooltip("The blow lands if the target is still this close at the impact (m).")]
        [SerializeField] float reach = 1.6f;
        [SerializeField] float damage = 0.04f;
        [Tooltip("Every Nth blow of the squad on the same target knocks them down.")]
        [SerializeField, Min(1)] int knockdownEvery = 4;
        [SerializeField] float knockdownSpeed = 3f;
        [Tooltip("Impulse of a blow (m/s): how hard the body flinches.")]
        [SerializeField] float blowImpulse = 5f;
        [Tooltip("Seconds between a granny's blows (min, max).")]
        [SerializeField] Vector2 swingCooldown = new(0.5f, 1.3f);
        // Set by the builder from the clip (CharacterSetup.CaneStrike*): when the blow lands and when it is over.
        [SerializeField] float impactTime = 0.55f;
        [SerializeField] float swingDuration = 1.1f;

        [Header("Stagger")]
        [SerializeField] float staggerTime = 0.4f;
        [SerializeField] float maxStaggerSpeed = 2.5f;
        [Tooltip("Shove speed per m/s of the blow's impulse.")]
        [SerializeField] float pushPerImpulse = 0.15f;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int AlertedId = Animator.StringToHash("Alerted");
        static readonly int SwingingId = Animator.StringToHash("Swinging");

        enum Mode { Patrol, Alert, Chase }

        /// <summary>Server: the squad this granny belongs to and her place in its column (0: leader).</summary>
        public PatrolSquad Squad { get; private set; }

        NavMeshAgent agent;
        Mode mode;
        float modeUntil, nextLook, nextRepath, nextSwing, swingImpactAt, swingEndsAt, staggerUntil;
        bool swinging, struck, offSidewalk;
        Vector3 staggerVelocity;
        IIntoxicated chasing; // the target this granny has reacted to
        float eyeHeight = 1.2f;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.enabled = false;
            if (animator == null) animator = GetComponentInChildren<Animator>();
            eyeHeight = Mathf.Max(0.8f, agent.height * 0.85f);
        }

        /// <summary>Server, before spawning: joins <paramref name="squad"/> (the first to join leads).</summary>
        public void Join(PatrolSquad squad)
        {
            Squad = squad;
            if (!squad.Members.Contains(this)) squad.Members.Add(this);
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            agent.speed = patrolSpeed;
            agent.areaMask = Pedestrians.Mask;
            agent.enabled = true;
            if (!agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var hit, 3f, Filter))
                agent.Warp(hit.position);
            nextLook = Time.time + Random.value * 0.3f;
            if (Squad == null) Join(new PatrolSquad { Center = transform.position });
        }

        public override void OnNetworkDespawn()
        {
            if (agent != null) agent.enabled = false;
            if (Squad != null) Squad.Members.Remove(this);
        }

        NavMeshQueryFilter Filter => new() { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };

        bool IsLeader => Squad != null && Squad.Leader == this;
        int Slot => Squad != null ? Mathf.Max(0, Squad.Members.IndexOf(this)) : 0;

        void Update()
        {
            if (!IsServer || !agent.enabled || !agent.isOnNavMesh || Squad == null) return;

            if (IsLeader) TickSquad();

            if (Time.time < staggerUntil)
            {
                agent.Move(staggerVelocity * Time.deltaTime);
                staggerVelocity = Vector3.Lerp(staggerVelocity, Vector3.zero, 1f - Mathf.Exp(-7f * Time.deltaTime));
                SetSpeed(0f);
                return;
            }

            if (Time.time >= nextLook)
            {
                nextLook = Time.time + 0.25f;
                Look();
            }

            // Follow the squad's target (a new one: shake a fist first).
            if (Squad.HasTarget && chasing != Squad.Target)
            {
                chasing = Squad.Target;
                EnterMode(Mode.Alert, alertTime * Random.Range(0.8f, 1.2f));
            }
            else if (!Squad.HasTarget && mode != Mode.Patrol)
            {
                chasing = null;
                EnterMode(Mode.Patrol, 0f);
            }

            switch (mode)
            {
                case Mode.Patrol: Patrol(); break;
                case Mode.Alert: Alert(); break;
                case Mode.Chase: Chase(); break;
            }

            UpdateSwing();
            SetSpeed(agent.velocity.magnitude);
        }

        // ---------------------------------------------------------------- squad (leader only)

        void TickSquad()
        {
            var s = Squad;
            if (s.HasTarget)
            {
                var t = s.Target;
                float dist = Flat(t.transform.position - transform.position).magnitude;
                bool sober = !s.Provoked && t.Intoxication < forgetBelow;
                if (sober || dist > giveUpDistance || Time.time - s.TargetSince > giveUpTime)
                {
                    Notice(t, sober ? NoticeKind.Sober : NoticeKind.Escaped);
                    s.ClearTarget();
                }
            }
            else if (!ReferenceEquals(s.Target, null))
                s.ClearTarget(); // the target left the game
        }

        // ---------------------------------------------------------------- spotting

        void Look()
        {
            Vector3 eye = transform.position + Vector3.up * eyeHeight;
            foreach (var x in Intoxicated.All)
            {
                if (Intoxicated.IsGone(x) || x.Intoxication < spotAt || x.IsDown) continue;
                if (Squad.HasTarget && Squad.Target == x) continue;
                if (Squad.HasTarget) break; // one drunk at a time
                Vector3 to = x.transform.position - transform.position;
                float d = Flat(to).magnitude;
                if (d > sightRadius) continue;
                if (d > 3f && Vector3.Angle(transform.forward, Flat(to)) > sightAngle * 0.5f) continue;
                if (!CanSee(eye, x)) continue;
                if (Squad.SetTarget(x, false)) Notice(x, NoticeKind.Spotted);
                break;
            }
        }

        static readonly RaycastHit[] sightHits = new RaycastHit[8];

        bool CanSee(Vector3 eye, IIntoxicated x)
        {
            Vector3 target = x.transform.position + Vector3.up * 1.3f;
            Vector3 dir = target - eye;
            int n = Physics.RaycastNonAlloc(eye, dir.normalized, sightHits, dir.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = sightHits[i].collider;
                if (c.transform.IsChildOf(transform) || c.transform.IsChildOf(x.transform)) continue;
                if (c.GetComponentInParent<GrandmaPatrol>() != null) continue; // a granny does not hide anyone
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue; // loose items
                return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- modes

        void EnterMode(Mode m, float duration)
        {
            mode = m;
            modeUntil = Time.time + duration;
            animator.SetBool(AlertedId, m == Mode.Alert);
            agent.speed = m == Mode.Chase ? chaseSpeed : patrolSpeed;
            if (m == Mode.Alert || m == Mode.Patrol)
            {
                agent.ResetPath();
                nextRepath = 0f;
            }
            if (m == Mode.Chase)
            {
                nextSwing = Time.time + Random.Range(0f, 0.3f);
                agent.areaMask = NavMesh.AllAreas;
                offSidewalk = true;
            }
        }

        /// <summary>After a chase: walks to the nearest sidewalk; true once on it, walking by sidewalks only again.</summary>
        bool BackOnSidewalk()
        {
            if (!offSidewalk) return true;
            var sidewalks = Pedestrians.Filter(agent.agentTypeID);
            if (NavMesh.SamplePosition(transform.position, out var hit, 0.25f, sidewalks))
            {
                agent.ResetPath();
                agent.areaMask = Pedestrians.Mask;
                agent.Warp(hit.position);
                offSidewalk = false;
                nextRepath = 0f;
                return true;
            }
            if (Time.time >= nextRepath)
            {
                nextRepath = Time.time + 1f;
                if (NavMesh.SamplePosition(transform.position, out hit, 40f, sidewalks))
                {
                    // A metre past the sidewalk's edge: the agent stops short of its destination, and must get onto it.
                    Vector3 past = hit.position + Flat(hit.position - transform.position).normalized;
                    agent.SetDestination(NavMesh.SamplePosition(past, out var inside, 0.6f, sidewalks) ? inside.position : hit.position);
                }
            }
            return false;
        }

        void Patrol()
        {
            if (!BackOnSidewalk()) return;
            var s = Squad;
            if (IsLeader)
            {
                // Wait for stragglers; otherwise walk to the goal, then pick the next one.
                float straggle = 0f;
                for (int i = 1; i < s.Members.Count; i++)
                    straggle = Mathf.Max(straggle, Flat(s.Members[i].transform.position - transform.position).magnitude - (i + 1) / 2 * spacing);
                agent.speed = straggle > 4f ? 0.05f : patrolSpeed;

                bool arrived = s.HasGoal && !agent.pathPending && agent.hasPath && agent.remainingDistance <= agent.stoppingDistance + 0.3f;
                if (!s.HasGoal || arrived || (!agent.hasPath && !agent.pathPending && Time.time >= nextRepath))
                {
                    nextRepath = Time.time + 2f;
                    // Somewhere across the town, not next door, so the patrol is seen everywhere.
                    if (NpcWander.TryRandomPoint(s.Center, s.Radius, transform.position, out Vector3 goal, agent.agentTypeID)
                        && Flat(goal - transform.position).magnitude > 15f)
                    {
                        s.Goal = goal;
                        s.HasGoal = true;
                        agent.SetDestination(goal);
                    }
                }
                return;
            }

            // Followers keep their place in the column (hurrying when left behind).
            var leader = s.Leader;
            if (leader == null) return;
            Vector3 spot = leader.transform.position + PatrolSquad.FormationOffset(Slot, leader.transform, spacing);
            float behind = Flat(spot - transform.position).magnitude;
            agent.speed = behind > 2.5f ? patrolSpeed * 1.8f : patrolSpeed * 1.1f;
            if (Time.time >= nextRepath && !agent.pathPending)
            {
                nextRepath = Time.time + 0.4f;
                if (behind > 0.4f && NavMesh.SamplePosition(spot, out var hit, 1.5f, Filter))
                    agent.SetDestination(hit.position);
            }
        }

        void Alert()
        {
            if (!Squad.HasTarget) return;
            Face(Squad.Target.transform.position);
            if (Time.time >= modeUntil) EnterMode(Mode.Chase, 0f);
        }

        void Chase()
        {
            var t = Squad.Target;
            Vector3 to = t.transform.position - transform.position;
            float d = Flat(to).magnitude;

            if (t.IsDown)
            {
                // Lying drunk: stand around them and shake fists, no beating a man on the ground.
                animator.SetBool(AlertedId, true);
                if (d < swingRange + 0.6f) { agent.ResetPath(); Face(t.transform.position); return; }
            }
            else animator.SetBool(AlertedId, false);

            if (swinging || d <= swingRange)
            {
                agent.ResetPath();
                Face(t.transform.position);
                if (!swinging && !t.IsDown && Time.time >= nextSwing) StartSwing();
                return;
            }

            // Not while a search is under way: a new request would cancel it.
            if (Time.time >= nextRepath && !agent.pathPending)
            {
                nextRepath = Time.time + 0.2f;
                // Each granny goes for her own side of the drunk, so they surround them.
                int n = Mathf.Max(1, Squad.Members.Count);
                float a = Slot * Mathf.PI * 2f / n;
                Vector3 spot = t.transform.position + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * (swingRange * 0.7f);
                if (NavMesh.SamplePosition(spot, out var hit, 2f, Filter)) agent.SetDestination(hit.position);
                else if (NavMesh.SamplePosition(t.transform.position, out hit, 3f, Filter)) agent.SetDestination(hit.position);
            }
        }

        // ---------------------------------------------------------------- the cane

        void StartSwing()
        {
            swinging = true;
            struck = false;
            swingImpactAt = Time.time + impactTime;
            swingEndsAt = Time.time + swingDuration;
            animator.SetBool(SwingingId, true);
        }

        void UpdateSwing()
        {
            if (!swinging) return;
            if (!struck && Time.time >= swingImpactAt)
            {
                struck = true;
                Land();
            }
            // Clear the bool a little before the clip ends, so the layer blends out (as PlayerInventory).
            if (Time.time >= swingEndsAt - 0.15f) animator.SetBool(SwingingId, false);
            if (Time.time >= swingEndsAt)
            {
                swinging = false;
                nextSwing = Time.time + Random.Range(swingCooldown.x, swingCooldown.y);
            }
        }

        void Land()
        {
            var s = Squad;
            if (!s.HasTarget) return;
            var t = s.Target;
            if (t.IsDown) return;
            Vector3 to = Flat(t.transform.position - transform.position);
            if (to.magnitude > reach || Vector3.Angle(transform.forward, to) > 75f) return;

            Vector3 dir = to.sqrMagnitude > 1e-4f ? to.normalized : transform.forward;
            s.Blows++;
            bool knock = s.Blows % knockdownEvery == 0;
            Impact.Strike(t.transform, new Hit
            {
                damage = damage,
                knockdown = knock ? dir * knockdownSpeed + Vector3.up * 2f : Vector3.zero,
                point = t.transform.position + Vector3.up * 1.45f + dir * -0.1f,
                impulse = (dir + Vector3.down * 0.6f).normalized * blowImpulse,
                attacker = ulong.MaxValue, // not a player
            }, 0.1f);
        }

        // ---------------------------------------------------------------- being hit

        public void ServerHit(in Hit hit)
        {
            if (!IsServer || !agent.enabled || !agent.isOnNavMesh) return;
            Vector3 push = hit.knockdown.sqrMagnitude > 1e-4f ? hit.knockdown : hit.impulse * pushPerImpulse;
            push.y = 0f;
            agent.ResetPath();
            agent.velocity = Vector3.zero;
            staggerVelocity = Vector3.ClampMagnitude(push, maxStaggerSpeed);
            staggerUntil = Time.time + staggerTime;
            nextRepath = 0f;

            // Whoever hits a granny has the whole squad on them, drunk or not.
            var attacker = Intoxicated.OfClient(hit.attacker);
            if (attacker != null && Squad != null && Squad.SetTarget(attacker, true))
                Notice(attacker, NoticeKind.Provoked);
        }

        // ---------------------------------------------------------------- messages to the target

        enum NoticeKind : byte { Spotted, Provoked, Sober, Escaped }

        void Notice(IIntoxicated who, NoticeKind kind)
        {
            if (Intoxicated.IsGone(who)) return;
            NoticeRpc(kind, RpcTarget.Single(who.ClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void NoticeRpc(NoticeKind kind, RpcParams rpcParams)
        {
            GameMessages.Post(kind switch
            {
                NoticeKind.Spotted => "The Grannies Against Booze saw you drunk! Run!",
                NoticeKind.Provoked => "You hit a granny. The whole patrol is after you!",
                NoticeKind.Sober => "The grannies see you're sober now and leave you be",
                _ => "The grannies lost you",
            });
        }

        // ---------------------------------------------------------------- helpers

        void SetSpeed(float speed)
        {
            if (animator != null) animator.SetFloat(SpeedId, speed, 0.12f, Time.deltaTime);
        }

        void Face(Vector3 point)
        {
            Vector3 to = Flat(point - transform.position);
            if (to.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 360f * Time.deltaTime);
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}
