using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A townsperson's legs: walks by the sidewalks and zebras (<see cref="Pedestrians"/>) on a
    /// server-only NavMeshAgent. On its own it strolls to a random reachable spot near its home, stands
    /// there for a while and picks another one; a <see cref="Townsperson"/> sets <see cref="Directed"/>,
    /// and then it only walks where it is told (<see cref="WalkTo"/>) while the townsperson decides the
    /// rest (errands, doors). Server-authoritative: the NavMeshAgent only runs on the server (the
    /// NavMesh is only built there, see NpcSpawner); clients just show what NetworkTransform and
    /// NetworkAnimator (both in Server mode) replicate.
    /// Drives the shared character controller's Speed parameter (CharacterSetup).
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class NpcWander : NetworkBehaviour
    {
        // Ground speed of the controller's walk for a character of humanScale 1: the Mixamo clip
        // (1.4 m/s) times its time scale in the blend tree (CharacterSetup.WalkTimeScale, 1.25).
        // The animation is sped up or slowed down so each character's feet match its own speed.
        const float ClipWalkSpeed = 1.4f * 1.25f;
        /// <summary>Directed: a walk that ends further than this from where it was meant to has failed.</summary>
        const float ArriveTolerance = 1.5f;
        const float OffSidewalkCost = 12f;

        [SerializeField] Animator animator;
        [SerializeField] float walkSpeed = 1.2f;
        [Tooltip("Value of the Speed parameter at which the controller shows the plain walk (CharacterSetup.WalkSpeed).")]
        [SerializeField] float animatorWalkSpeed = 2.5f;
        [Tooltip("How long to stand still between walks, in seconds (min, max).")]
        [SerializeField] Vector2 pause = new(2f, 8f);
        [Tooltip("How far from home the next stop can be, in metres.")]
        [SerializeField] float wanderRadius = 25f;

        static readonly int SpeedId = Animator.StringToHash("Speed");

        /// <summary>Centre of the area this NPC wanders in (server only; defaults to where it spawned).</summary>
        public Vector3? Home { get; set; }

        public float WanderRadius { get => wanderRadius; set => wanderRadius = value; }

        /// <summary>Server: walks only where it is told (<see cref="WalkTo"/>), no wandering of its own. Set before spawning.</summary>
        public bool Directed { get; set; }

        /// <summary>Server: spawned off the NavMesh (inside a doorway); the agent stays off until <see cref="SetAgentActive"/>. Set before spawning.</summary>
        public bool SpawnOffMesh { get; set; }

        /// <summary>Directed: reached the last <see cref="WalkTo"/>, or gave up on it (<see cref="Failed"/>).</summary>
        public bool HasArrived => !hasDestination;

        /// <summary>Directed: the last <see cref="WalkTo"/> could not be reached.</summary>
        public bool Failed { get; private set; }

        public float WalkSpeed => walkSpeed;

        public bool AgentActive => agent != null && agent.enabled && agent.isOnNavMesh;

        [Header("Stagger")]
        [Tooltip("How long a shove lasts (s) and how fast it can be (m/s).")]
        [SerializeField] float staggerTime = 0.4f;
        [SerializeField] float maxStaggerSpeed = 2.5f;

        NavMeshAgent agent;
        bool waiting = true;
        float waitUntil, staggerUntil;
        Vector3 staggerVelocity;
        Vector3 destination;
        bool hasDestination, chasing, offSidewalk;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.enabled = false;
            if (animator == null) animator = GetComponentInChildren<Animator>();
        }

        void Start()
        {
            if (animator != null && animator.isHuman)
                animator.speed = Mathf.Clamp(walkSpeed / (ClipWalkSpeed * animator.humanScale), 0.45f, 1.6f);
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            agent.speed = walkSpeed;
            agent.areaMask = Pedestrians.Mask;
            Home ??= transform.position;
            if (SpawnOffMesh) return;
            SetAgentActive(true);
            if (!Directed) Wait();
        }

        public override void OnNetworkDespawn()
        {
            if (agent != null) agent.enabled = false;
        }

        /// <summary>
        /// Server: switches the agent off (the townsperson moves the body itself, through a doorway) or
        /// back on where the body now stands, snapped to the nearest walkable spot.
        /// </summary>
        public void SetAgentActive(bool active)
        {
            if (!IsServer) return;
            if (!active)
            {
                agent.enabled = false;
                return;
            }
            agent.enabled = true;
            if (!agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var hit, 3f, new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = NavMesh.AllAreas }))
                agent.Warp(hit.position);
        }

        /// <summary>Server, directed: walk to <paramref name="point"/> on the areas of <paramref name="areaMask"/>; <see cref="HasArrived"/> tells when it is there.</summary>
        public void WalkTo(Vector3 point, int areaMask = Pedestrians.Mask)
        {
            destination = point;
            hasDestination = true;
            Failed = false;
            agent.areaMask = areaMask;
            // A walk that may leave the sidewalks (into a bar, out of one) still prefers them: the road
            // and the yards cost more, so it only cuts across them where a sidewalk path is far longer.
            // SetAreaCost needs an agent that is on the NavMesh; UpdateDirected applies it when the walk starts later.
            if (AgentActive) ApplyAreaCost();
            if (AgentActive && Time.time >= staggerUntil)
            {
                agent.SetDestination(point);
                waiting = false;
            }
            else waiting = true;
        }

        void ApplyAreaCost() => agent.SetAreaCost(0, agent.areaMask == Pedestrians.Mask ? 1f : OffSidewalkCost);

        /// <summary>Server: running after something (<see cref="Chase"/>), anywhere on the NavMesh.</summary>
        public bool Chasing => chasing;

        /// <summary>
        /// Server: runs to <paramref name="point"/> at <paramref name="speed"/> m/s over any walkable ground (road,
        /// yards), no extra cost off the sidewalks. Call it again to re-target; <see cref="EndChase"/> returns to
        /// the usual walking. The animation follows the agent's speed.
        /// </summary>
        public void Chase(Vector3 point, float speed)
        {
            if (!AgentActive) return;
            if (!chasing)
            {
                chasing = true;
                offSidewalk = true;
                hasDestination = false;
                waiting = false;
                agent.areaMask = NavMesh.AllAreas;
                agent.SetAreaCost(0, 1f);
            }
            agent.speed = speed;
            if (Time.time >= staggerUntil) agent.SetDestination(point);
        }

        /// <summary>Server: stops running; walks back to the nearest sidewalk and goes on as before.</summary>
        public void EndChase()
        {
            if (!chasing) return;
            chasing = false;
            if (!AgentActive) return;
            agent.speed = walkSpeed;
            agent.ResetPath();
            if (NavMesh.SamplePosition(transform.position, out var hit, 40f, Pedestrians.Filter(agent.agentTypeID)))
            {
                agent.SetDestination(hit.position);
                waiting = false;
            }
            else
            {
                RestoreSidewalks();
                Wait();
            }
        }

        void RestoreSidewalks()
        {
            if (!offSidewalk) return;
            offSidewalk = false;
            agent.areaMask = Pedestrians.Mask;
            agent.SetAreaCost(0, 1f);
        }

        /// <summary>Server, directed: stand where it is.</summary>
        public void Halt()
        {
            hasDestination = false;
            if (AgentActive) agent.ResetPath();
        }

        /// <summary>Server: sets the walk animation for moving at <paramref name="metresPerSecond"/> while the agent is off.</summary>
        public void Animate(float metresPerSecond)
        {
            if (animator != null)
                animator.SetFloat(SpeedId, metresPerSecond / walkSpeed * animatorWalkSpeed, 0.1f, Time.deltaTime);
        }

        void Update()
        {
            if (!IsServer || !AgentActive) return;

            if (Time.time < staggerUntil)
            {
                // Shoved: slide back on the NavMesh, standing (Speed 0), facing as before.
                agent.Move(staggerVelocity * Time.deltaTime);
                staggerVelocity = Vector3.Lerp(staggerVelocity, Vector3.zero, 1f - Mathf.Exp(-7f * Time.deltaTime));
                if (animator != null) animator.SetFloat(SpeedId, 0f);
                return;
            }

            if (chasing) { }
            else if (Directed) UpdateDirected();
            else UpdateWandering();

            if (animator != null)
                animator.SetFloat(SpeedId, agent.velocity.magnitude / walkSpeed * animatorWalkSpeed, 0.15f, Time.deltaTime);
        }

        void UpdateDirected()
        {
            if (!hasDestination) return;
            if (waiting)
            {
                // After a shove: go on to where it was going.
                if (Time.time < waitUntil) return;
                ApplyAreaCost();
                agent.SetDestination(destination);
                waiting = false;
                return;
            }
            if (agent.pathPending) return;
            bool invalid = agent.pathStatus == NavMeshPathStatus.PathInvalid;
            if (invalid || agent.remainingDistance <= agent.stoppingDistance + 0.05f)
            {
                hasDestination = false;
                Vector3 off = transform.position - destination;
                off.y = 0f;
                Failed = invalid || off.magnitude > ArriveTolerance;
            }
        }

        void UpdateWandering()
        {
            if (waiting)
            {
                if (Time.time >= waitUntil)
                {
                    if (TryRandomPoint(Home ?? transform.position, wanderRadius, transform.position, out Vector3 target, agent.agentTypeID))
                    {
                        agent.SetDestination(target);
                        waiting = false;
                    }
                    else waitUntil = Time.time + 1f;
                }
            }
            else if (!agent.pathPending && (agent.remainingDistance <= agent.stoppingDistance + 0.05f
                                            || agent.pathStatus == NavMeshPathStatus.PathInvalid))
            {
                RestoreSidewalks();
                Wait();
            }
        }

        /// <summary>
        /// Server: knocked back by a blow (<see cref="NpcHits"/>): stops, slides back along
        /// <paramref name="push"/> (m/s, horizontal, dying away within a few tenths of a second; the
        /// feet do not walk and the body does not turn, so it reads as a shove, not as running off)
        /// and stands a moment before walking on. Not while the agent is off (going through a doorway).
        /// </summary>
        public void Stagger(Vector3 push)
        {
            if (!IsServer || !AgentActive) return;
            push.y = 0f;
            agent.ResetPath();
            agent.velocity = Vector3.zero;
            staggerVelocity = Vector3.ClampMagnitude(push, maxStaggerSpeed);
            staggerUntil = Time.time + staggerTime;
            waiting = true;
            waitUntil = Time.time + staggerTime + Random.Range(1.5f, 3f);
        }

        void Wait()
        {
            waiting = true;
            waitUntil = Time.time + Random.Range(pause.x, pause.y);
        }

        /// <summary>
        /// A random point on the sidewalks (<see cref="Pedestrians"/>) within <paramref name="radius"/> of
        /// <paramref name="center"/> that can be walked to from <paramref name="from"/> by sidewalks and zebras.
        /// </summary>
        public static bool TryRandomPoint(Vector3 center, float radius, Vector3 from, out Vector3 point, int agentType = 0)
        {
            var path = new NavMeshPath();
            var filter = Pedestrians.Filter(agentType);
            // Most random points are too far from a sidewalk, hence many tries.
            for (int i = 0; i < 40; i++)
            {
                Vector2 r = Random.insideUnitCircle * radius;
                if (!NavMesh.SamplePosition(center + new Vector3(r.x, 0f, r.y), out var hit, 2f, filter)) continue;
                if (!NavMesh.CalculatePath(from, hit.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                point = hit.position;
                return true;
            }
            point = from;
            return false;
        }
    }
}
