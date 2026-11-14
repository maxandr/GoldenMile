using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A street hooligan. A gang (<see cref="HooliganGang"/>) of one to four roams the sidewalks behind
    /// its leader; now and then the leader eyes a player in sight and, by a chance that grows with the
    /// player's drunkenness, picks on them: a wolf whistle, a moment of staring, then the whole gang runs
    /// at them (slower than a sprinting sober player) and beats them with sticks. Every few blows knock
    /// the victim down; nobody is hit while lying down. After a couple of knockdowns the gang has had its
    /// fun and leaves, with a long cooldown. Hitting a hooligan sets the whole gang on you.
    /// Hooligans have health: when it runs out the hooligan is beaten. He leaves his gang, covers his face
    /// with his hands (upper-body Cry pose, stick still in hand) and runs away from the players sobbing
    /// (clips from the <see cref="SoundBank"/>, on every client while the replicated fleeing flag is set); once he is
    /// far enough and no player has him in sight, the server despawns him.
    /// On patrol they keep to the sidewalks and zebras (<see cref="Pedestrians"/>); a chase or a flight
    /// goes anywhere, and after a chase each goes back to the nearest sidewalk.
    ///
    /// Server-authoritative like <see cref="GrandmaPatrol"/>: the NavMeshAgent runs on the server only;
    /// NetworkTransform and NetworkAnimator (Server mode) show the rest. Animator: Speed in m/s, bools
    /// Alerted (taunting), Swinging (stick blow, upper-body layer) and Crying (hands on the face, same layer).
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Hooligan : NetworkBehaviour, IHittable
    {
        [SerializeField] Animator animator;
        [Tooltip("3D source of the whistle and the sobs (clips from the SoundBank).")]
        [SerializeField] AudioSource voice;

        [Header("Speeds (m/s)")]
        [SerializeField] float walkSpeed = 1.3f;
        [SerializeField] float chaseSpeed = 4.4f;
        [Tooltip("Spacing of the loose cluster behind the leader while roaming (m).")]
        [SerializeField] float spacing = 1.2f;

        [Header("Picking on players")]
        [SerializeField] float noticeRadius = 30f;
        [Tooltip("Chance per check (every 2 s, in sight) to pick on a sober player ...")]
        [SerializeField, Range(0f, 1f)] float soberChance = 0.03f;
        [Tooltip("... and on a blind drunk one (in between by intoxication).")]
        [SerializeField, Range(0f, 1f)] float drunkChance = 0.35f;
        [Tooltip("The gang gives up when the target is this far from the leader (m) ...")]
        [SerializeField] float giveUpDistance = 35f;
        [Tooltip("... or after chasing this long (s).")]
        [SerializeField] float giveUpTime = 60f;
        [Tooltip("How long they stare before they run (s).")]
        [SerializeField] float alertTime = 1.2f;

        [Header("Stick")]
        [Tooltip("A hooligan swings when the target is this close (m, horizontal).")]
        [SerializeField] float swingRange = 1.3f;
        [Tooltip("The blow lands if the target is still this close at the impact (m).")]
        [SerializeField] float reach = 1.8f;
        [SerializeField] float damage = 0.06f;
        [Tooltip("Every Nth blow of the gang on the same target knocks them down.")]
        [SerializeField, Min(1)] int knockdownEvery = 3;
        [Tooltip("Knockdowns of the target after which the gang is satisfied and leaves.")]
        [SerializeField, Min(1)] int knockdownsToLeave = 2;
        [SerializeField] float knockdownSpeed = 3.5f;
        [Tooltip("Impulse of a blow (m/s): how hard the body flinches.")]
        [SerializeField] float blowImpulse = 6f;
        [Tooltip("Seconds between a hooligan's blows (min, max).")]
        [SerializeField] Vector2 swingCooldown = new(0.6f, 1.4f);
        // Set by the builder from the clip: when the blow lands and when it is over.
        [SerializeField] float impactTime = 0.3f;
        [SerializeField] float swingDuration = 1.0f;

        [Header("Health")]
        [Tooltip("In Hit.damage units (a cue does 0.15, a stick 0.1).")]
        [SerializeField] float maxHealth = 0.9f;

        [Header("Running away in tears")]
        [SerializeField] float fleeSpeed = 3.6f;
        [Tooltip("How far ahead (m) he aims each time he picks where to run.")]
        [SerializeField] float fleeStride = 25f;
        [Tooltip("He vanishes once every player is at least this far (m) and none has him in sight ...")]
        [SerializeField] float vanishDistance = 25f;
        [Tooltip("... for this long (s).")]
        [SerializeField] float vanishHiddenTime = 1.5f;
        [Tooltip("Beyond this distance from every player (m) he vanishes even in plain sight (lost in the haze).")]
        [SerializeField] float vanishAnywayDistance = 90f;
        [Tooltip("After running this long (s) he vanishes as soon as nobody sees him, however close (stuck in a corner).")]
        [SerializeField] float vanishAnywayTime = 60f;
        [Tooltip("A player sees him within this angle (deg) either side of where they face, unless something hides him.")]
        [SerializeField] float viewAngle = 70f;
        [Tooltip("Seconds between sobs (min, max).")]
        [SerializeField] Vector2 sobInterval = new(1.4f, 2.4f);

        [Header("Stagger")]
        [SerializeField] float staggerTime = 0.4f;
        [SerializeField] float maxStaggerSpeed = 2.5f;
        [Tooltip("Shove speed per m/s of the blow's impulse.")]
        [SerializeField] float pushPerImpulse = 0.15f;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int AlertedId = Animator.StringToHash("Alerted");
        static readonly int SwingingId = Animator.StringToHash("Swinging");
        static readonly int CryingId = Animator.StringToHash("Crying");

        // Eyes of a player and the points of a hooligan they look for (m above the roots).
        const float PlayerEyeHeight = 1.6f;
        static readonly float[] BodyHeights = { 0.9f, 1.5f };

        enum Mode { Patrol, Alert, Chase }

        /// <summary>Server: the gang this hooligan belongs to (kept after he leaves it in tears).</summary>
        public HooliganGang Gang { get; private set; }

        /// <summary>Beaten: running away crying until he vanishes; replicated.</summary>
        public bool IsFleeing => fleeing.Value;

        readonly NetworkVariable<bool> fleeing = new(false);

        NavMeshAgent agent;
        Mode mode;
        float modeUntil, nextLook, nextRepath, nextSwing, swingImpactAt, swingEndsAt, staggerUntil;
        float health;
        bool swinging, struck, offSidewalk;
        Vector3 staggerVelocity;
        IIntoxicated chasing; // the target this hooligan has reacted to
        float eyeHeight = 1.2f;

        // Running away (server) and sobbing (every client).
        float fleeSince, nextFleeCheck, hiddenSince = -1f, nextSob;
        readonly List<Vector3> playerPositions = new();
        NavMeshPath fleePath; // made in Awake (not allowed in a field initializer)
        readonly Vector3[] fleeCorners = new Vector3[32];
        Vector3 fleeGoal;
        bool hasFleeGoal;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            fleePath = new NavMeshPath();
            agent.enabled = false;
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (voice == null) voice = GetComponent<AudioSource>();
            eyeHeight = Mathf.Max(0.8f, agent.height * 0.85f);
            health = maxHealth;
        }

        /// <summary>Server, before spawning: joins <paramref name="gang"/> (the first to join leads).</summary>
        public void Join(HooliganGang gang)
        {
            Gang = gang;
            if (!gang.Members.Contains(this)) gang.Members.Add(this);
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            agent.speed = walkSpeed;
            agent.areaMask = Pedestrians.Mask;
            agent.enabled = true;
            if (!agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var hit, 3f, Filter))
                agent.Warp(hit.position);
            nextLook = Time.time + Random.value * 2f;
            if (Gang == null) Join(new HooliganGang { Center = transform.position });
        }

        public override void OnNetworkDespawn()
        {
            if (agent != null) agent.enabled = false;
            if (Gang != null) Gang.Members.Remove(this);
        }

        NavMeshQueryFilter Filter => new() { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };

        bool IsLeader => Gang != null && Gang.Leader == this;

        void Update()
        {
            if (!IsSpawned) return;
            if (fleeing.Value) Sob();
            if (!IsServer || Gang == null) return;

            if (fleeing.Value)
            {
                TickFlee();
                return;
            }
            if (!agent.enabled || !agent.isOnNavMesh) return;

            if (IsLeader) TickGang();

            if (Time.time < staggerUntil)
            {
                agent.Move(staggerVelocity * Time.deltaTime);
                staggerVelocity = Vector3.Lerp(staggerVelocity, Vector3.zero, 1f - Mathf.Exp(-7f * Time.deltaTime));
                SetSpeed(0f);
                return;
            }

            // Follow the gang's target (a new one: stare first).
            if (Gang.HasTarget && chasing != Gang.Target)
            {
                chasing = Gang.Target;
                EnterMode(Mode.Alert, alertTime * Random.Range(0.8f, 1.2f));
            }
            else if (!Gang.HasTarget && mode != Mode.Patrol)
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

        // ---------------------------------------------------------------- gang (leader only)

        void TickGang()
        {
            var g = Gang;
            if (g.HasTarget)
            {
                var t = g.Target;
                float dist = Flat(t.transform.position - transform.position).magnitude;
                if (g.SatisfiedAt > 0f && Time.time >= g.SatisfiedAt)
                {
                    Notice(t, NoticeKind.Satisfied);
                    g.ClearTarget();
                    g.CooldownUntil = Time.time + Random.Range(60f, 90f);
                }
                else if (dist > giveUpDistance || Time.time - g.TargetSince > giveUpTime)
                {
                    Notice(t, NoticeKind.Escaped);
                    g.ClearTarget();
                    g.CooldownUntil = Time.time + Random.Range(10f, 20f);
                }
            }
            else if (!ReferenceEquals(g.Target, null))
                g.ClearTarget(); // the target left the game
            else if (Time.time >= g.CooldownUntil && Time.time >= nextLook)
            {
                nextLook = Time.time + 2f;
                Look();
            }
        }

        // ---------------------------------------------------------------- picking on someone

        void Look()
        {
            Vector3 eye = transform.position + Vector3.up * eyeHeight;
            foreach (var x in Intoxicated.All)
            {
                if (Intoxicated.IsGone(x) || x.IsDown) continue;
                if (Flat(x.transform.position - transform.position).magnitude > noticeRadius) continue;
                if (!CanSee(eye, x)) continue;
                float chance = Mathf.Lerp(soberChance, drunkChance, Mathf.Clamp01(x.Intoxication));
                if (Random.value >= chance) continue;
                if (Gang.SetTarget(x, false))
                {
                    Notice(x, NoticeKind.Whistled);
                    WhistleRpc();
                }
                break;
            }
        }

        static readonly RaycastHit[] sightHits = new RaycastHit[8];

        bool CanSee(Vector3 eye, IIntoxicated x)
        {
            Vector3 target = x.transform.position + Vector3.up * 1.3f;
            return Clear(eye, target, x.transform, transform);
        }

        /// <summary>
        /// Nothing solid between <paramref name="from"/> and <paramref name="to"/> but colliders of
        /// <paramref name="a"/>, <paramref name="b"/>, hooligans and loose items.
        /// </summary>
        static bool Clear(Vector3 from, Vector3 to, Transform a, Transform b)
        {
            Vector3 dir = to - from;
            int n = Physics.RaycastNonAlloc(from, dir.normalized, sightHits, dir.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = sightHits[i].collider;
                if (c.transform.IsChildOf(a) || c.transform.IsChildOf(b)) continue;
                if (c.GetComponentInParent<Hooligan>() != null) continue; // a hooligan does not hide anyone
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue; // loose items
                return false;
            }
            return true;
        }

        [Rpc(SendTo.ClientsAndHost)]
        void WhistleRpc()
        {
            var clip = SoundBank.Instance?.hooliganWhistle;
            if (voice == null || clip == null) return;
            voice.pitch = Random.Range(0.95f, 1.05f);
            voice.PlayOneShot(clip);
        }

        // ---------------------------------------------------------------- modes

        void EnterMode(Mode m, float duration)
        {
            mode = m;
            modeUntil = Time.time + duration;
            animator.SetBool(AlertedId, m == Mode.Alert);
            agent.speed = m == Mode.Chase ? chaseSpeed : walkSpeed;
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
            var g = Gang;
            if (IsLeader)
            {
                // Wait for stragglers; otherwise walk to the goal, then pick the next one.
                float straggle = 0f;
                foreach (var m in g.Members)
                {
                    // A member off the NavMesh (stuck) or hopelessly far behind is not waited for.
                    if (m == null || m == this || m.IsFleeing || !m.agent.enabled || !m.agent.isOnNavMesh) continue;
                    float lag = Flat(m.transform.position - transform.position).magnitude - (g.LiveIndex(m) + 1) / 2 * spacing;
                    if (lag < 25f) straggle = Mathf.Max(straggle, lag);
                }
                agent.speed = straggle > 4f ? 0.05f : walkSpeed;

                bool arrived = g.HasGoal && !agent.pathPending && agent.hasPath && agent.remainingDistance <= agent.stoppingDistance + 0.3f;
                if (!g.HasGoal || arrived || (!agent.hasPath && !agent.pathPending && Time.time >= nextRepath))
                {
                    nextRepath = Time.time + 2f;
                    // Somewhere across the area, not next door.
                    if (NpcWander.TryRandomPoint(g.Center, g.Radius, transform.position, out Vector3 goal, agent.agentTypeID)
                        && Flat(goal - transform.position).magnitude > 15f)
                    {
                        g.Goal = goal;
                        g.HasGoal = true;
                        agent.SetDestination(goal);
                    }
                }
                return;
            }

            // Followers keep a loose cluster behind the leader (hurrying when left behind).
            var leader = g.Leader;
            if (leader == null) return;
            Vector3 spot = leader.transform.position + PatrolSquad.FormationOffset(g.LiveIndex(this), leader.transform, spacing);
            float behind = Flat(spot - transform.position).magnitude;
            agent.speed = behind > 2.5f ? walkSpeed * 1.8f : walkSpeed * 1.1f;
            if (Time.time >= nextRepath && !agent.pathPending)
            {
                nextRepath = Time.time + 0.4f;
                if (behind > 0.4f && NavMesh.SamplePosition(spot, out var hit, 1.5f, Filter))
                    agent.SetDestination(hit.position);
            }
        }

        void Alert()
        {
            if (!Gang.HasTarget) return;
            Face(Gang.Target.transform.position);
            if (Time.time >= modeUntil) EnterMode(Mode.Chase, 0f);
        }

        void Chase()
        {
            var t = Gang.Target;
            Vector3 to = t.transform.position - transform.position;
            float d = Flat(to).magnitude;

            if (t.IsDown)
            {
                // Lying: stand around them and taunt, no beating a man on the ground.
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
                // Each goes for his own side of the target, so they surround them.
                int n = Mathf.Max(1, Gang.LiveCount);
                float a = Gang.LiveIndex(this) * Mathf.PI * 2f / n;
                Vector3 spot = t.transform.position + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * (swingRange * 0.7f);
                if (NavMesh.SamplePosition(spot, out var hit, 2f, Filter)) agent.SetDestination(hit.position);
                else if (NavMesh.SamplePosition(t.transform.position, out hit, 3f, Filter)) agent.SetDestination(hit.position);
            }
        }

        // ---------------------------------------------------------------- the stick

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
            // Clear the bool a little before the clip ends, so the layer blends out.
            if (Time.time >= swingEndsAt - 0.15f) animator.SetBool(SwingingId, false);
            if (Time.time >= swingEndsAt)
            {
                swinging = false;
                nextSwing = Time.time + Random.Range(swingCooldown.x, swingCooldown.y);
            }
        }

        void Land()
        {
            var g = Gang;
            if (!g.HasTarget) return;
            var t = g.Target;
            if (t.IsDown) return;
            Vector3 to = Flat(t.transform.position - transform.position);
            if (to.magnitude > reach || Vector3.Angle(transform.forward, to) > 75f) return;

            Vector3 dir = to.sqrMagnitude > 1e-4f ? to.normalized : transform.forward;
            g.Blows++;
            bool knock = g.Blows % knockdownEvery == 0;
            if (knock && ++g.Knockdowns >= knockdownsToLeave && g.SatisfiedAt <= 0f)
                g.SatisfiedAt = Time.time + 3f; // a few seconds of taunting over the body first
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
            if (!IsServer || fleeing.Value || Gang == null) return;

            // Whoever hits a hooligan has the whole gang on them, whatever the odds.
            var attacker = Intoxicated.OfClient(hit.attacker);
            if (attacker != null && Gang.SetTarget(attacker, true))
                Notice(attacker, NoticeKind.Provoked);

            health -= hit.damage;
            // With a little slack: 0.9 - 9 × 0.1 is not quite 0 in floats, and nine stick blows must do.
            if (health <= 0.001f)
            {
                StartFleeing(attacker);
                return;
            }

            if (!agent.enabled || !agent.isOnNavMesh) return;
            Vector3 push = hit.knockdown.sqrMagnitude > 1e-4f ? hit.knockdown : hit.impulse * pushPerImpulse;
            push.y = 0f;
            agent.ResetPath();
            agent.velocity = Vector3.zero;
            staggerVelocity = Vector3.ClampMagnitude(push, maxStaggerSpeed);
            staggerUntil = Time.time + staggerTime;
            nextRepath = 0f;
        }

        // ---------------------------------------------------------------- running away in tears

        /// <summary>Server: beaten. Leaves the gang, covers his face and runs from the players.</summary>
        void StartFleeing(IIntoxicated beatenBy)
        {
            swinging = false;
            staggerUntil = 0f;
            chasing = null;
            animator.SetBool(SwingingId, false);
            animator.SetBool(AlertedId, false);
            animator.SetBool(CryingId, true);

            // The rest of the gang carries on without him; with nobody left standing, the fight is over.
            Gang.Members.Remove(this);
            if (Gang.Leader == null) Gang.ClearTarget();

            if (agent.enabled)
            {
                agent.ResetPath();
                agent.areaMask = NavMesh.AllAreas;
                agent.speed = fleeSpeed;
            }
            fleeSince = Time.time;
            nextFleeCheck = 0f;
            nextRepath = 0f;
            hiddenSince = -1f;
            hasFleeGoal = false;
            fleeing.Value = true;
            if (beatenBy != null) Notice(beatenBy, NoticeKind.Cried);
        }

        void TickFlee()
        {
            if (agent.enabled && agent.isOnNavMesh)
            {
                bool arrived = !agent.pathPending && (!agent.hasPath || agent.remainingDistance <= agent.stoppingDistance + 1f);
                if (Time.time >= nextRepath || arrived)
                {
                    nextRepath = Time.time + 1.5f;
                    CollectPlayers();
                    if (TryFleePoint(out Vector3 point)) agent.SetDestination(point);
                }
                SetSpeed(agent.velocity.magnitude);
            }

            if (Time.time < nextFleeCheck) return;
            nextFleeCheck = Time.time + 0.25f;
            CollectPlayers();
            float nearest = NearestPlayer(transform.position);

            bool seen = SeenByAnyPlayer();
            if (seen) hiddenSince = -1f;
            else if (hiddenSince < 0f) hiddenSince = Time.time;
            bool hiddenLongEnough = hiddenSince >= 0f && Time.time - hiddenSince >= vanishHiddenTime;

            if (nearest >= vanishAnywayDistance
                || (hiddenLongEnough && (nearest >= vanishDistance || Time.time - fleeSince >= vanishAnywayTime)))
                NetworkObject.Despawn();
        }

        void CollectPlayers()
        {
            playerPositions.Clear();
            foreach (var x in Intoxicated.All)
                if (!Intoxicated.IsGone(x)) playerPositions.Add(x.transform.position);
        }

        /// <summary>
        /// Where to run: of a fan of directions round "away from the players" (the nearer ones count more),
        /// about <see cref="fleeStride"/> ahead, the place he can actually get to (the end of the NavMesh path,
        /// which stops short on an island or in a dead end) that is furthest from the nearest player. The current
        /// goal is kept unless a new one is clearly better, so he does not dither between two.
        /// </summary>
        bool TryFleePoint(out Vector3 point)
        {
            Vector3 here = transform.position;
            Vector3 away = Vector3.zero;
            foreach (Vector3 p in playerPositions)
            {
                Vector3 d = Flat(here - p);
                float m = Mathf.Max(d.magnitude, 1f);
                away += d / (m * m);
            }
            if (away.sqrMagnitude < 1e-6f) away = Flat(transform.forward);
            away.Normalize();

            point = default;
            float best = float.NegativeInfinity;
            var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = NavMesh.AllAreas };
            foreach (float angle in FleeAngles)
            {
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * away;
                if (!NavMesh.SamplePosition(here + dir * fleeStride, out var hit, 6f, filter)) continue;
                if (!NavMesh.CalculatePath(here, hit.position, filter, fleePath) || fleePath.status == NavMeshPathStatus.PathInvalid) continue;
                int n = fleePath.GetCornersNonAlloc(fleeCorners);
                if (n == 0) continue;
                Vector3 end = fleeCorners[n - 1];
                // Straight away is best; a turn only wins if it ends clearly further from them.
                float score = NearestPlayer(end) - Mathf.Abs(angle) * 0.05f;
                if (score > best)
                {
                    best = score;
                    point = end;
                }
            }
            if (best == float.NegativeInfinity) return false;

            // Keep running for the current goal unless this one is clearly better (or he is there).
            if (hasFleeGoal && Flat(fleeGoal - here).magnitude > 1.5f && best < NearestPlayer(fleeGoal) + 3f)
            {
                point = fleeGoal;
                return true;
            }
            hasFleeGoal = true;
            fleeGoal = point;
            return true;
        }

        static readonly float[] FleeAngles = { 0f, 30f, -30f, 60f, -60f, 100f, -100f, 150f, -150f };

        float NearestPlayer(Vector3 point)
        {
            float nearest = float.MaxValue;
            foreach (Vector3 p in playerPositions) nearest = Mathf.Min(nearest, Flat(point - p).magnitude);
            return nearest;
        }

        /// <summary>
        /// Whether any player sees him: he is within <see cref="viewAngle"/> of where they face and there is a
        /// clear line from their eyes to his chest or head.
        /// </summary>
        bool SeenByAnyPlayer()
        {
            foreach (var x in Intoxicated.All)
            {
                if (Intoxicated.IsGone(x)) continue;
                Vector3 to = Flat(transform.position - x.transform.position);
                if (to.sqrMagnitude > 1f && Vector3.Angle(Flat(x.transform.forward), to) > viewAngle) continue;
                Vector3 eye = x.transform.position + Vector3.up * PlayerEyeHeight;
                foreach (float h in BodyHeights)
                    if (Clear(eye, transform.position + Vector3.up * h, x.transform, transform)) return true;
            }
            return false;
        }

        /// <summary>Every peer: sobs now and then while he runs.</summary>
        void Sob()
        {
            if (voice == null || Time.time < nextSob) return;
            if (nextSob <= 0f)
            {
                nextSob = Time.time + Random.Range(0f, 0.4f); // the first one almost at once
                return;
            }
            nextSob = Time.time + Random.Range(sobInterval.x, sobInterval.y);
            var clips = SoundBank.Instance?.hooliganSobs;
            if (clips == null || clips.Length == 0) return;
            voice.pitch = Random.Range(0.92f, 1.1f);
            voice.PlayOneShot(clips[Random.Range(0, clips.Length)], 0.9f);
        }

        // ---------------------------------------------------------------- messages to the target

        enum NoticeKind : byte { Whistled, Provoked, Satisfied, Escaped, Cried }

        void Notice(IIntoxicated who, NoticeKind kind)
        {
            if (Intoxicated.IsGone(who) || PlayerIds.IsBot(who.ClientId)) return; // a bot has no client to tell
            NoticeRpc(kind, RpcTarget.Single(who.ClientId, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void NoticeRpc(NoticeKind kind, RpcParams rpcParams)
        {
            GameMessages.Post(kind switch
            {
                NoticeKind.Whistled => "Hooligans whistled at you! Run or fight!",
                NoticeKind.Provoked => "You hit a hooligan. The whole gang is after you!",
                NoticeKind.Satisfied => "The hooligans had their fun and walk away",
                NoticeKind.Cried => "The hooligan runs away crying!",
                _ => "You got away from the hooligans",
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
