using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A townsperson that strolls around: walks to a random reachable spot near its home, stands
    /// there for a while, picks another one. Server-authoritative: the NavMeshAgent only runs on
    /// the server (the NavMesh is only built there, see NpcSpawner); clients just show what
    /// NetworkTransform and NetworkAnimator (both in Server mode) replicate.
    /// Drives the shared character controller's Speed parameter (CharacterSetup).
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class NpcWander : NetworkBehaviour
    {
        // Ground speed of the controller's walk for a character of humanScale 1: the Mixamo clip
        // (1.4 m/s) times its time scale in the blend tree (CharacterSetup.WalkTimeScale, 1.25).
        // The animation is sped up or slowed down so each character's feet match its own speed.
        const float ClipWalkSpeed = 1.4f * 1.25f;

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

        NavMeshAgent agent;
        bool waiting = true;
        float waitUntil;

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
            agent.enabled = true;
            if (!agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var hit, 3f, NavMesh.AllAreas))
                agent.Warp(hit.position);
            Home ??= transform.position;
            Wait();
        }

        public override void OnNetworkDespawn()
        {
            if (agent != null) agent.enabled = false;
        }

        void Update()
        {
            if (!IsServer || !agent.enabled || !agent.isOnNavMesh) return;

            if (waiting)
            {
                if (Time.time >= waitUntil)
                {
                    if (TryRandomPoint(Home ?? transform.position, wanderRadius, transform.position, out Vector3 target))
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
                Wait();
            }

            if (animator != null)
                animator.SetFloat(SpeedId, agent.velocity.magnitude / walkSpeed * animatorWalkSpeed, 0.15f, Time.deltaTime);
        }

        void Wait()
        {
            waiting = true;
            waitUntil = Time.time + Random.Range(pause.x, pause.y);
        }

        /// <summary>
        /// A random point on the NavMesh within <paramref name="radius"/> of <paramref name="center"/>
        /// that can be walked to from <paramref name="from"/> (so not on a roof or behind a wall).
        /// </summary>
        public static bool TryRandomPoint(Vector3 center, float radius, Vector3 from, out Vector3 point)
        {
            var path = new NavMeshPath();
            for (int i = 0; i < 20; i++)
            {
                Vector2 r = Random.insideUnitCircle * radius;
                if (!NavMesh.SamplePosition(center + new Vector3(r.x, 0f, r.y), out var hit, 2f, NavMesh.AllAreas)) continue;
                if (!NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                point = hit.position;
                return true;
            }
            point = from;
            return false;
        }
    }
}
