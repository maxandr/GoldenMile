using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using Unity.Netcode.Components;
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
    /// Hooligans have health: when it runs out the hooligan is knocked out for a minute (the stick falls
    /// from his hand as a pickable item, his body no longer blocks anyone) and falls as a <see cref="Ragdoll"/>:
    /// the server simulates it and sends the pose to the clients (PoseRpc, unreliable, ~15 Hz while it moves,
    /// then once a second); the root follows the hips. Then he gets up with GetUpBack / GetUpFront as the
    /// player does after a car (GetUpRpc) and rejoins.
    /// On patrol they keep to the sidewalks and zebras (<see cref="Pedestrians"/>); a chase goes anywhere,
    /// and afterwards each goes back to the nearest sidewalk.
    ///
    /// Server-authoritative like <see cref="GrandmaPatrol"/>: the NavMeshAgent runs on the server only;
    /// NetworkTransform and NetworkAnimator (Server mode) show the rest. Animator: Speed in m/s, bools
    /// Alerted (taunting), Swinging (stick blow, upper-body layer) and Down (knocked out until he is up;
    /// it only empties the upper-body Stick layer, the Animator is off during the ragdoll).
    /// The knocked-out state is replicated so every client hides the held stick, switches the body colliders
    /// off and poses the ragdoll.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Hooligan : NetworkBehaviour, IHittable
    {
        [SerializeField] Animator animator;
        [Tooltip("The stick in his hand: hidden on every client while he is knocked out.")]
        [SerializeField] GameObject heldStick;
        [Tooltip("Networked item (NetworkObject + Rigidbody) that falls from his hand when he is knocked out; optional.")]
        [SerializeField] GameObject stickDropPrefab;
        [SerializeField] HooliganWhistle whistle;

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
        [SerializeField] float maxHealth = 0.3f;
        [Tooltip("Seconds he lies knocked out before he starts to get up.")]
        [SerializeField] float downTime = 60f;
        // Set by the builder from the get-up clips (GetUpBack: lying on his back, GetUpFront: on his belly).
        [SerializeField] float getUpBackDuration = 2.2f;
        [SerializeField] float getUpFrontDuration = 2.2f;

        [Header("Ragdoll")]
        [SerializeField] Ragdoll ragdoll;
        [Tooltip("On the model: while getting up, the server moves the root by the clip's root motion (the body ends on the root).")]
        [SerializeField] RootMotionRelay rootMotion;
        [SerializeField] NetworkTransform networkTransform;
        [Tooltip("Horizontal speed (m/s), along the blow, that the knocked-out body is thrown with ...")]
        [SerializeField] float fallPush = 2.5f;
        [Tooltip("... and its upward speed (m/s).")]
        [SerializeField] float fallLift = 1.5f;
        [Tooltip("Blend from the ragdoll pose into the get-up animation (s).")]
        [SerializeField] float getUpBlend = 0.3f;
        [Tooltip("Poses per second sent to the clients while the body moves (about once a second when it lies still).")]
        [SerializeField] float poseSendRate = 15f;
        [Tooltip("The body counts as moving above this hips speed (m/s), and for the first seconds after the fall.")]
        [SerializeField] float movingSpeed = 0.05f;
        [SerializeField] float fallSettleTime = 3f;

        [Header("Stagger")]
        [SerializeField] float staggerTime = 0.4f;
        [SerializeField] float maxStaggerSpeed = 2.5f;
        [Tooltip("Shove speed per m/s of the blow's impulse.")]
        [SerializeField] float pushPerImpulse = 0.15f;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int AlertedId = Animator.StringToHash("Alerted");
        static readonly int SwingingId = Animator.StringToHash("Swinging");
        static readonly int DownId = Animator.StringToHash("Down");
        static readonly int GetUpBackId = Animator.StringToHash("GetUpBack");
        static readonly int GetUpFrontId = Animator.StringToHash("GetUpFront");

        enum Mode { Patrol, Alert, Chase }

        /// <summary>Server: the gang this hooligan belongs to.</summary>
        public HooliganGang Gang { get; private set; }

        /// <summary>Knocked out (lying or getting up); replicated.</summary>
        public bool IsDown => down.Value;

        readonly NetworkVariable<bool> down = new(false);

        NavMeshAgent agent;
        Collider[] bodyColliders; // his own colliders, not the ragdoll's
        Mode mode;
        float modeUntil, nextLook, nextRepath, nextSwing, swingImpactAt, swingEndsAt, staggerUntil;
        float health, downUntil, getUpAt;
        bool swinging, struck, offSidewalk, gettingUp;
        Vector3 staggerVelocity;
        IIntoxicated chasing; // the target this hooligan has reacted to
        float eyeHeight = 1.2f;

        // Ragdoll (server simulates it, clients get poses).
        Quaternion[] sendBuffer;
        float sendTimer, movingUntil;
        Vector3 remoteHips;
        Quaternion[] remoteRotations;
        bool hasRemotePose, clientPosed;
        AnimatorCullingMode cullingMode;
        readonly RaycastHit[] groundHits = new RaycastHit[16];

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.enabled = false;
            if (animator == null) animator = GetComponentInChildren<Animator>();
            eyeHeight = Mathf.Max(0.8f, agent.height * 0.85f);
            health = maxHealth;
            // The ragdoll's own colliders (under rigidbody bones; attachedRigidbody is null while they are disabled) are Ragdoll's business.
            var own = new List<Collider>();
            foreach (var c in GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger && c.GetComponentInParent<Rigidbody>(true) == null) own.Add(c);
            bodyColliders = own.ToArray();
            sendBuffer = new Quaternion[ragdoll.BodyCount];
            cullingMode = animator.cullingMode;
        }

        /// <summary>Server, before spawning: joins <paramref name="gang"/> (the first to join leads).</summary>
        public void Join(HooliganGang gang)
        {
            Gang = gang;
            if (!gang.Members.Contains(this)) gang.Members.Add(this);
        }

        public override void OnNetworkSpawn()
        {
            down.OnValueChanged += OnDownChanged;
            if (down.Value) ApplyDown(true);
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
            down.OnValueChanged -= OnDownChanged;
            if (agent != null) agent.enabled = false;
            if (Gang != null) Gang.Members.Remove(this);
        }

        void OnDownChanged(bool previous, bool current) => ApplyDown(current);

        /// <summary>Every client: a knocked-out body does not block anyone and holds no stick.</summary>
        void ApplyDown(bool isDown)
        {
            if (heldStick != null) heldStick.SetActive(!isDown);
            foreach (var c in bodyColliders)
                if (c != null) c.enabled = !isDown;
            if (IsServer) return; // the server drives the ragdoll itself (KnockOut, TickDown)

            if (isDown)
            {
                // Stop animating; the bones follow the poses the server sends (the first one snaps).
                hasRemotePose = false;
                clientPosed = true;
                ragdoll.StartPosed();
            }
            else if (clientPosed || !animator.enabled)
            {
                // Missed the get-up (joined late, or a lost message): back to animation anyway.
                clientPosed = false;
                ragdoll.CaptureSnapshot();
                ragdoll.BlendToAnimation(getUpBlend);
            }
        }

        NavMeshQueryFilter Filter => new() { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };

        bool IsLeader => Gang != null && Gang.Leader == this;

        void Update()
        {
            if (!IsServer || Gang == null) return;

            if (down.Value)
            {
                TickDown();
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
            Vector3 dir = target - eye;
            int n = Physics.RaycastNonAlloc(eye, dir.normalized, sightHits, dir.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = sightHits[i].collider;
                if (c.transform.IsChildOf(transform) || c.transform.IsChildOf(x.transform)) continue;
                if (c.GetComponentInParent<Hooligan>() != null) continue; // a hooligan does not hide anyone
                if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue; // loose items
                return false;
            }
            return true;
        }

        [Rpc(SendTo.ClientsAndHost)]
        void WhistleRpc()
        {
            if (whistle != null) whistle.Play();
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
                    if (m == null || m == this || m.IsDown || !m.agent.enabled || !m.agent.isOnNavMesh) continue;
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
            if (!IsServer || down.Value || Gang == null) return;

            // Whoever hits a hooligan has the whole gang on them, whatever the odds.
            var attacker = Intoxicated.OfClient(hit.attacker);
            if (attacker != null && Gang.SetTarget(attacker, true))
                Notice(attacker, NoticeKind.Provoked);

            health -= hit.damage;
            // With a little slack: 0.3 - 3 × 0.1 is not quite 0 in floats, and three stick blows must do.
            if (health <= 0.001f)
            {
                KnockOut(hit.impulse);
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

        // ---------------------------------------------------------------- knocked out

        /// <summary>Server: falls as a ragdoll, thrown along the blow (<paramref name="blow"/>, any length).</summary>
        void KnockOut(Vector3 blow)
        {
            swinging = false;
            gettingUp = false;
            downUntil = Time.time + downTime;
            if (agent.enabled) agent.ResetPath();
            agent.enabled = false;
            animator.SetBool(SwingingId, false);
            animator.SetBool(AlertedId, false);
            animator.SetBool(DownId, true);
            animator.SetFloat(SpeedId, 0f);

            blow.y = 0f;
            Vector3 dir = blow.sqrMagnitude > 1e-4f ? blow.normalized : -transform.forward;
            ragdoll.SetSimulated(true);
            ragdoll.IgnoreCollisions(bodyColliders, true);
            ragdoll.Launch(dir * fallPush + Vector3.up * fallLift);
            sendTimer = 0f;
            movingUntil = Time.time + fallSettleTime;

            down.Value = true;
            if (Gang.AllDown) Gang.ClearTarget();
            DropStick();
        }

        void DropStick()
        {
            if (stickDropPrefab == null) return;
            Vector3 at = heldStick != null ? heldStick.transform.position : transform.position + Vector3.up;
            var go = Instantiate(stickDropPrefab, at, Random.rotation);
            if (!go.TryGetComponent(out NetworkObject item))
            {
                Debug.LogWarning($"[Hooligan] {stickDropPrefab.name} has no NetworkObject.");
                Destroy(go);
                return;
            }
            // Born in his hand: it must not shove the falling body.
            ragdoll.IgnoreCollisions(go.GetComponentsInChildren<Collider>(), true);
            item.Spawn(destroyWithScene: true);
            if (go.TryGetComponent(out Rigidbody body))
            {
                Vector2 out2 = Random.insideUnitCircle.normalized * 1.2f;
                body.linearVelocity = new Vector3(out2.x, 2f, out2.y);
            }
        }

        void TickDown()
        {
            if (Gang.AllDown && !ReferenceEquals(Gang.Target, null)) Gang.ClearTarget();

            if (!gettingUp)
            {
                if (Time.time < downUntil) return;
                StartGetUp();
                return;
            }
            if (Time.time < getUpAt) return;

            // On his feet: back on the NavMesh (anywhere, then to the sidewalk), full health, back to the gang.
            if (!NavMesh.SamplePosition(transform.position, out var hit, 5f, NavMesh.AllAreas)) return;
            if (rootMotion != null) rootMotion.Active = false;
            animator.cullingMode = cullingMode;
            animator.SetBool(DownId, false);
            agent.areaMask = NavMesh.AllAreas;
            agent.enabled = true;
            agent.Warp(hit.position);
            offSidewalk = true;
            health = maxHealth;
            gettingUp = false;
            chasing = null;
            swinging = false;
            staggerUntil = 0f;
            down.Value = false; // colliders back on, stick shown (ApplyDown)
            EnterMode(Mode.Patrol, 0f);
        }

        // ---------------------------------------------------------------- the ragdoll

        /// <summary>
        /// Server: gets up from the ragdoll pose as PlayerKnockdown does. The root moves so that the first
        /// frame of the get-up clip (on the back or on the belly, as he lies) puts the animated hips and head
        /// where the lying body's are, then the clip is blended in from the ragdoll pose.
        /// </summary>
        void StartGetUp()
        {
            bool faceUp = ragdoll.FaceUp;
            int state = faceUp ? GetUpBackId : GetUpFrontId;
            ragdoll.IgnoreCollisions(bodyColliders, false);
            ragdoll.CaptureSnapshot();
            Vector3 bodyHips = ragdoll.Hips.position;
            Vector3 bodyDirection = ragdoll.HeadDirection;

            // Pose the character in the first frame of the get-up (always animated: the bones must really move
            // even if nobody sees him), see where its hips and head are relative to the root.
            ragdoll.SetSimulated(false);
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = true;
            animator.SetFloat(SpeedId, 0f);
            animator.Play(state, 0, 0f);
            animator.Update(0f);
            Vector3 animHips = ragdoll.Hips.position;
            Vector3 animDirection = ragdoll.HeadDirection;

            Quaternion turn = Quaternion.AngleAxis(Vector3.SignedAngle(animDirection, bodyDirection, Vector3.up), Vector3.up);
            Quaternion rotation = turn * transform.rotation;
            Vector3 offset = bodyHips - (transform.position + turn * (animHips - transform.position));
            Vector3 position = transform.position + new Vector3(offset.x, 0f, offset.z);
            position.y = GroundHeight(position, transform.position.y);

            networkTransform.Teleport(position, rotation, transform.localScale);
            transform.SetPositionAndRotation(position, rotation);

            ragdoll.BlendToAnimation(getUpBlend);
            // The clip walks the body off its start (it rolls and stands a step away): move the root with
            // it, so he ends standing on the root instead of sliding back to it in the next transition.
            if (rootMotion != null) rootMotion.Active = true;
            gettingUp = true;
            getUpAt = Time.time + (faceUp ? getUpBackDuration : getUpFrontDuration);
            GetUpRpc(faceUp);
        }

        [Rpc(SendTo.NotServer)]
        void GetUpRpc(bool faceUp)
        {
            if (!clientPosed) ragdoll.StartPosed(); // missed the fall (joined late): blend from whatever shows
            clientPosed = false;
            ragdoll.CaptureSnapshot();
            ragdoll.BlendToAnimation(getUpBlend);
            animator.SetFloat(SpeedId, 0f);
            animator.Play(faceUp ? GetUpBackId : GetUpFrontId, 0, 0f);
        }

        [Rpc(SendTo.NotServer, Delivery = RpcDelivery.Unreliable)]
        void PoseRpc(RagdollPose pose)
        {
            if (!clientPosed || pose.Rotations == null) return;
            remoteHips = pose.Hips;
            remoteRotations = pose.Rotations;
            if (!hasRemotePose)
            {
                hasRemotePose = true;
                ragdoll.ApplyPose(remoteHips, remoteRotations, 1f); // the first pose snaps
            }
        }

        void LateUpdate()
        {
            if (!IsSpawned || !down.Value) return;
            if (IsServer)
            {
                if (gettingUp || !ragdoll.Simulated) return;
                KeepRootUnderHips();
                bool moving = ragdoll.HipsVelocity.magnitude > movingSpeed || Time.time < movingUntil;
                sendTimer -= Time.deltaTime;
                if (sendTimer <= 0f)
                {
                    sendTimer = moving ? 1f / poseSendRate : 1f;
                    ragdoll.ReadPose(sendBuffer);
                    PoseRpc(new RagdollPose { Hips = ragdoll.Hips.position, Rotations = sendBuffer });
                }
                else if (moving && sendTimer > 1f / poseSendRate) sendTimer = 1f / poseSendRate; // it started moving again
            }
            else if (clientPosed && hasRemotePose)
            {
                ragdoll.ApplyPose(remoteHips, remoteRotations, 1f - Mathf.Exp(-25f * Time.deltaTime));
            }
        }

        /// <summary>
        /// The root (NetworkTransform, map dot, the director's distances) follows the hips across the ground;
        /// the hips are put back where physics had them, so the body does not move.
        /// </summary>
        void KeepRootUnderHips()
        {
            Transform hips = ragdoll.Hips;
            Vector3 hp = hips.position;
            Quaternion hr = hips.rotation;
            transform.position = new Vector3(hp.x, GroundHeight(hp, hp.y - 0.2f), hp.z);
            hips.SetPositionAndRotation(hp, hr);
        }

        /// <summary>Height of the ground under a point, ignoring his own colliders.</summary>
        float GroundHeight(Vector3 point, float fallback)
        {
            int n = Physics.RaycastNonAlloc(point + Vector3.up * 1.5f, Vector3.down, groundHits, 5f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity, bestDistance = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                if (groundHits[i].collider.transform.IsChildOf(transform)) continue;
                if (groundHits[i].distance < bestDistance)
                {
                    bestDistance = groundHits[i].distance;
                    best = groundHits[i].point.y;
                }
            }
            return float.IsNegativeInfinity(best) ? fallback : best;
        }

        // ---------------------------------------------------------------- messages to the target

        enum NoticeKind : byte { Whistled, Provoked, Satisfied, Escaped }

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
                NoticeKind.Whistled => "Hooligans whistled at you! Run or fight!",
                NoticeKind.Provoked => "You hit a hooligan. The whole gang is after you!",
                NoticeKind.Satisfied => "The hooligans had their fun and walk away",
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
