using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Drives a car round a <see cref="CarRoute"/>. Server-authoritative, like the townsfolk: the
    /// server moves the car and NetworkTransform (Server mode) replicates it; on clients this
    /// component does nothing (CarWheels spins the wheels everywhere from the replicated motion).
    /// Slows down for turns (the route's speed limit) and brakes for players, NPCs and other cars
    /// in front of it. Knocks players down (<see cref="IKnockdownSource"/>).
    /// </summary>
    public class CarDriver : NetworkBehaviour, IKnockdownSource
    {
        [SerializeField] float maxSpeed = 7f;
        [SerializeField] float acceleration = 2.5f;
        [SerializeField] float braking = 7f;
        [Tooltip("Distance between the front and rear axles (m); the body turns about the middle of them.")]
        [SerializeField] float wheelbase = 2.2f;
        [Tooltip("Half the car's width and length (m), for the look-ahead check.")]
        [SerializeField] Vector2 halfSize = new(1f, 2f);
        [Tooltip("How far ahead the driver watches for people and cars (m).")]
        [SerializeField] float lookAhead = 8f;
        [Tooltip("Gap kept to an obstacle when stopped (m).")]
        [SerializeField] float stopGap = 1.2f;

        /// <summary>The loop to follow (server only; set by TrafficSpawner before spawning).</summary>
        public CarRoute Route { get; set; }

        /// <summary>How far along the route the car is (server only).</summary>
        public float Distance { get; set; }

        public float Wheelbase => wheelbase;

        /// <summary>
        /// World velocity of the car as this instance sees it (server and clients alike, measured
        /// from the replicated movement), e.g. for a player's client to tell how hard it was hit.
        /// </summary>
        public Vector3 Velocity { get; private set; }

        float speed;
        Vector3 lastPosition;
        readonly RaycastHit[] hits = new RaycastHit[16];

        public override void OnNetworkSpawn()
        {
            if (IsServer && Route != null) Place();
            lastPosition = transform.position;
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Vector3 v = (transform.position - lastPosition) / dt;
            lastPosition = transform.position;
            // A teleport (spawn, late join snapping) is not driving; the clients' interpolated
            // movement is a little uneven, hence the smoothing.
            Velocity = v.sqrMagnitude > 900f ? Vector3.zero : Vector3.Lerp(Velocity, v, 1f - Mathf.Exp(-15f * dt));
        }

        void Update()
        {
            if (!IsServer || !IsSpawned || Route == null) return;

            float dt = Time.deltaTime;
            float stopping = speed * speed / (2f * braking);
            float target = Mathf.Min(maxSpeed, Route.SpeedLimit(Distance, stopping + 2f));

            float obstacle = ObstacleDistance();
            if (obstacle < lookAhead)
                target = Mathf.Min(target, maxSpeed * Mathf.Clamp01((obstacle - stopGap) / (lookAhead - stopGap)));

            speed = Mathf.MoveTowards(speed, target, (target > speed ? acceleration : braking) * dt);
            Distance = Route.Wrap(Distance + speed * dt);
            Place();
        }

        void Place()
        {
            Pose pose = Route.PoseAt(Distance, wheelbase);
            transform.SetPositionAndRotation(pose.position, pose.rotation);
        }

        /// <summary>Distance from the front bumper to the nearest person or car ahead, or infinity.</summary>
        float ObstacleDistance()
        {
            Vector3 fwd = transform.forward;
            Vector3 origin = transform.position + transform.up * 0.9f + fwd * (halfSize.y - 0.3f);
            var extents = new Vector3(halfSize.x + 0.2f, 0.7f, 0.1f);
            int n = Physics.BoxCastNonAlloc(origin, extents, fwd, hits, transform.rotation, lookAhead,
                ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                var col = hits[i].collider;
                if (col.transform.IsChildOf(transform)) continue;
                bool blocks = col.GetComponentInParent<CharacterController>() != null
                              || col.GetComponentInParent<NavMeshAgent>() != null
                              || col.GetComponentInParent<CarDriver>() != null;
                if (blocks) nearest = Mathf.Min(nearest, hits[i].distance);
            }
            return nearest;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            Gizmos.matrix = transform.localToWorldMatrix;
            float zFrom = halfSize.y - 0.3f;
            Gizmos.DrawWireCube(new Vector3(0f, 0.9f, zFrom + lookAhead / 2f), new Vector3((halfSize.x + 0.2f) * 2f, 1.4f, lookAhead));
        }
    }
}
