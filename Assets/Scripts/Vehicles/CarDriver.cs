using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Drives a car around the town on the vehicle NavMesh (<see cref="TrafficNavigation"/>).
    /// Server-authoritative: the server moves the car and NetworkTransform (Server mode) replicates
    /// it; on clients this component does nothing (CarWheels spins the wheels everywhere from the
    /// replicated motion).
    /// The NavMesh only gives a path to a random destination; the car steers along it like a car:
    /// pure pursuit of a point ahead on the path, kept to the right of it (right-hand traffic),
    /// bicycle model turning about the rear axle with a limited steering angle, never sideways.
    /// The middle of the car stays on the NavMesh (it slides along its edge). It slows down for
    /// turns, brakes for players, NPCs and other cars in front of it, backs up when the path turns
    /// round behind it or when it has been stuck, then picks another destination.
    /// Knocks players down (<see cref="IKnockdownSource"/>).
    /// </summary>
    public class CarDriver : NetworkBehaviour, IKnockdownSource
    {
        [SerializeField] float maxSpeed = 7f;
        [SerializeField] float acceleration = 2.5f;
        [SerializeField] float braking = 7f;
        [Tooltip("Distance between the front and rear axles (m); the body turns about the rear one.")]
        [SerializeField] float wheelbase = 2.2f;
        [Tooltip("Half the car's width and length (m), for the look-ahead check.")]
        [SerializeField] Vector2 halfSize = new(1f, 2f);
        [Tooltip("How far ahead the driver watches for people and cars (m).")]
        [SerializeField] float lookAhead = 8f;
        [Tooltip("Gap kept to an obstacle when stopped (m).")]
        [SerializeField] float stopGap = 1.2f;
        [Tooltip("Largest steering angle of the front wheels (degrees).")]
        [SerializeField] float maxSteer = 35f;
        [Tooltip("Sideways acceleration allowed in turns (m/s²); sets the speed in curves.")]
        [SerializeField] float lateralAcceleration = 2.5f;
        [Tooltip("Most the middle of the car keeps from the right edge of the road (m) on wide ground.")]
        [SerializeField] float laneOffset = 1.5f;
        [SerializeField] float reverseSpeed = 2f;

        public float Wheelbase => wheelbase;
        /// <summary>How far the middle of the car keeps from curbs and walls (the vehicle NavMesh radius).</summary>
        public float Clearance => halfSize.x + 0.35f;
        /// <summary>Half the car's length (m).</summary>
        public float HalfLength => halfSize.y;
        /// <summary>The vehicle NavMesh (server only; set by TrafficSpawner before spawning).</summary>
        public TrafficNavigation Navigation { get; set; }

        /// <summary>
        /// World velocity of the car as this instance sees it (server and clients alike, measured
        /// from the replicated movement), e.g. for a player's client to tell how hard it was hit.
        /// </summary>
        public Vector3 Velocity { get; private set; }

        float speed;              // signed: < 0 when backing up
        float steer;              // current steering angle (degrees, + = right)
        Vector3[] corners;
        int segment;
        NavMeshPath path;
        float repathAt;
        float reverseUntil;
        float forwardLegUntil;
        bool wasReversing;
        bool repathAfterReverse;
        float stuckTime;
        Vector3 lastPosition;
        readonly RaycastHit[] hits = new RaycastHit[16];

        public override void OnNetworkSpawn()
        {
            if (IsServer) path = new NavMeshPath();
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
            if (!IsServer || !IsSpawned || Navigation == null || !Navigation.Valid) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 pos = transform.position;
            Vector3 fwd = Flat(transform.forward);
            Vector3 rear = pos - fwd * (wheelbase / 2f);

            // The next destination is picked before the car gets to this one, preferably ahead of it,
            // so it drives on instead of stopping and turning round.
            bool arriving = corners != null && Remaining(pos) < 12f;
            if ((!HasPath(pos) || arriving) && Time.time >= repathAt && Time.time >= reverseUntil)
            {
                repathAt = Time.time + (arriving ? 1f : 2f);
                // Still driving to this one: switch only to a path that carries straight on.
                if (Navigation.TryDestination(pos, path, fwd)
                    && (!arriving || Remaining(pos) < 3f || Vector3.Angle(fwd, TrafficNavigation.Departure(path.corners)) < 75f))
                {
                    corners = Widen(path.corners);
                    segment = 0;
                }
            }

            float targetSpeed = 0f, targetSteer = 0f;
            bool reversing = Time.time < reverseUntil;
            if (HasPath(pos))
            {
                Advance(pos);
                Vector3 aim = Lane(PointAhead(pos, Mathf.Max(4f, Mathf.Abs(speed) * 0.8f + 3f)));
                float alpha = Vector3.SignedAngle(fwd, Flat(aim - rear), Vector3.up);

                // The path turns round behind the car: a three-point turn. Stop, back up on opposite
                // lock (the nose swings towards the path) until it is ahead enough, then a forward
                // leg on full lock; again if needed.
                if (reversing && !repathAfterReverse && Mathf.Abs(alpha) < 70f) reverseUntil = 0f;
                if (!reversing && Mathf.Abs(alpha) > 100f && Time.time >= forwardLegUntil && Mathf.Abs(speed) < 0.3f)
                    StartReverse(3.5f, false);
                reversing = Time.time < reverseUntil;

                if (reversing)
                {
                    targetSpeed = -reverseSpeed;
                    targetSteer = -Mathf.Sign(alpha) * maxSteer;
                }
                else if (Mathf.Abs(alpha) > 100f)
                {
                    bool leg = Time.time < forwardLegUntil;
                    targetSpeed = leg ? 1.5f : 0f;
                    targetSteer = Mathf.Sign(alpha) * maxSteer;
                }
                else
                {
                    // Pure pursuit: the steering angle that puts the rear axle on an arc through the aim point.
                    float ld = Mathf.Max(1f, Flat(aim - rear).magnitude);
                    targetSteer = Mathf.Atan(2f * wheelbase * Mathf.Sin(alpha * Mathf.Deg2Rad) / ld) * Mathf.Rad2Deg;
                    targetSteer = Mathf.Clamp(targetSteer, -maxSteer, maxSteer);
                    {
                        // Slow down for the turn ahead (the sharper of now and a bit further on).
                        float far = Vector3.Angle(fwd, Flat(Lane(PointAhead(pos, 10f)) - pos));
                        float curve = Mathf.Max(Mathf.Abs(targetSteer) / maxSteer, Mathf.Clamp01(far / 90f));
                        float radius = wheelbase / Mathf.Max(0.05f, Mathf.Tan(curve * maxSteer * Mathf.Deg2Rad));
                        targetSpeed = Mathf.Min(maxSpeed, Mathf.Max(1.5f, Mathf.Sqrt(lateralAcceleration * radius)));
                        // Stop at the end of the path.
                        targetSpeed = Mathf.Min(targetSpeed, Mathf.Sqrt(2f * braking * 0.5f * Remaining(pos)) + 0.3f);
                    }
                }
            }

            // People and cars in the way.
            float obstacle = ObstacleDistance(reversing ? -1f : 1f);
            if (obstacle < lookAhead)
            {
                float limit = (reversing ? reverseSpeed : maxSpeed) * Mathf.Clamp01((obstacle - stopGap) / (lookAhead - stopGap));
                if (reversing && limit <= 0f) reverseUntil = 0f;
                targetSpeed = Mathf.Sign(targetSpeed) * Mathf.Min(Mathf.Abs(targetSpeed), limit);
            }

            bool speedingUp = Mathf.Abs(targetSpeed) > Mathf.Abs(speed) && targetSpeed * speed >= 0f;
            speed = Mathf.MoveTowards(speed, targetSpeed, (speedingUp ? acceleration : braking) * dt);
            steer = Mathf.MoveTowards(steer, targetSteer, 90f * dt);

            Drive(pos, rear, fwd, dt);

            // A reverse leg just ended: the next leg goes forward.
            if (wasReversing && Time.time >= reverseUntil) forwardLegUntil = Time.time + 3f;
            wasReversing = Time.time < reverseUntil;

            // Stuck (blocked by someone, or against the edge of the road): back up, then go elsewhere.
            float moved = Flat(transform.position - pos).magnitude / dt;
            stuckTime = moved < 0.3f && HasPath(pos) ? stuckTime + dt : 0f;
            if (stuckTime > 5f + NetworkObjectId % 4)
            {
                stuckTime = 0f;
                StartReverse(2f, true);
            }
            if (repathAfterReverse && Time.time >= reverseUntil)
            {
                repathAfterReverse = false;
                corners = null;
                repathAt = Time.time + (NetworkObjectId % 5) * 0.3f;
            }
        }

        /// <summary>Bicycle model about the rear axle; the middle of the car stays on the NavMesh.</summary>
        void Drive(Vector3 pos, Vector3 rear, Vector3 fwd, float dt)
        {
            float yaw = transform.eulerAngles.y + speed * Mathf.Tan(steer * Mathf.Deg2Rad) / wheelbase * Mathf.Rad2Deg * dt;
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            Vector3 next = rear + fwd * (speed * dt) + rotation * Vector3.forward * (wheelbase / 2f);

            // A little past the edge is fine (the mesh keeps a margin from the curb); further, slide along it.
            if (Navigation.Raycast(pos, next, out var edge) && !Navigation.Sample(next, out _, 0.3f))
            {
                // Slide along the edge of the road instead of stopping dead.
                Vector3 move = next - pos;
                Vector3 n = Flat(edge.normal).normalized;
                Vector3 slide = move - n * Mathf.Min(0f, Vector3.Dot(move, n));
                next = edge.position + slide;
                if (Navigation.Raycast(edge.position, next, out var again)) next = again.position;
                speed *= 1f - Mathf.Clamp01(4f * dt);
                // A car does not slide sideways: it turns along the edge instead.
                Vector3 along = Flat(next - pos) * Mathf.Sign(speed);
                if (along.sqrMagnitude > 1e-6f)
                    rotation = Quaternion.RotateTowards(rotation, Quaternion.LookRotation(along), 120f * dt);
            }
            if (Navigation.Sample(next, out var ground, 1f)) next.y = ground.y;
            transform.SetPositionAndRotation(next, rotation);
        }

        void StartReverse(float duration, bool thenRepath)
        {
            reverseUntil = Time.time + duration;
            repathAfterReverse |= thenRepath;
        }

        /// <summary>
        /// NavMesh path corners lie on the edge of the mesh, on the inside of every turn; a car
        /// cutting the corner would leave the road. Each inner corner is moved out of the turn
        /// (along the bisector, up to 2.5 m, as far as the mesh allows).
        /// </summary>
        Vector3[] Widen(Vector3[] points)
        {
            var result = (Vector3[])points.Clone();
            for (int i = 1; i < points.Length - 1; i++)
            {
                Vector3 toPrev = Flat(points[i - 1] - points[i]), toNext = Flat(points[i + 1] - points[i]);
                if (toPrev.sqrMagnitude < 1e-4f || toNext.sqrMagnitude < 1e-4f) continue;
                Vector3 inside = toPrev.normalized + toNext.normalized;
                if (inside.sqrMagnitude < 1e-4f) continue;          // straight on
                Vector3 outward = -inside.normalized;
                Vector3 target = points[i] + outward * 2.5f;
                result[i] = Navigation.Raycast(points[i], target, out var hit)
                    ? Vector3.Lerp(points[i], hit.position, 0.6f)
                    : target;
            }
            return result;
        }

        bool HasPath(Vector3 pos) => corners != null && corners.Length >= 2 && Remaining(pos) > 1.5f;

        /// <summary>Moves on to the next path segment once the car is past the current one.</summary>
        void Advance(Vector3 pos)
        {
            while (segment < corners.Length - 2)
            {
                Vector3 a = corners[segment], b = corners[segment + 1];
                Vector3 ab = Flat(b - a);
                float t = ab.sqrMagnitude > 1e-4f ? Vector3.Dot(Flat(pos - a), ab) / ab.sqrMagnitude : 1f;
                if (t < 1f && Flat(b - pos).magnitude > 2f) break;
                segment++;
            }
        }

        /// <summary>The point <paramref name="distance"/> metres along the path from the car's projection on it.</summary>
        Vector3 PointAhead(Vector3 pos, float distance)
        {
            Vector3 p = Project(pos, segment);
            for (int i = segment; i < corners.Length - 1; i++)
            {
                Vector3 b = corners[i + 1];
                float d = Flat(b - p).magnitude;
                if (d >= distance) return p + (b - p) * (distance / d);
                distance -= d;
                p = b;
            }
            return corners[^1];
        }

        float Remaining(Vector3 pos)
        {
            int s = Mathf.Min(segment, corners.Length - 2);
            Vector3 p = Project(pos, s);
            float d = 0f;
            for (int i = s; i < corners.Length - 1; i++) { d += Flat(corners[i + 1] - p).magnitude; p = corners[i + 1]; }
            return d;
        }

        Vector3 Project(Vector3 pos, int s)
        {
            Vector3 a = corners[s], b = corners[s + 1];
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector3.Dot(pos - a, ab) / ab.sqrMagnitude) : 0f;
            return a + ab * t;
        }

        /// <summary>A path point moved to the right of the path (right-hand traffic), but not off the road.</summary>
        Vector3 Lane(Vector3 point)
        {
            int s = Mathf.Min(segment, corners.Length - 2);
            Vector3 dir = Flat(corners[s + 1] - corners[s]);
            if (dir.sqrMagnitude < 1e-4f) return point;
            Vector3 right = Vector3.Cross(Vector3.up, dir.normalized);
            // The lane is measured from the edges of the road, not from the path: on a long
            // street the shortest path runs diagonally from one side to the other.
            const float probe = 6f;
            float r = Navigation.Raycast(point, point + right * probe, out var hr) ? hr.distance : probe;
            float l = Navigation.Raycast(point, point - right * probe, out var hl) ? hl.distance : probe;
            float width = l + r;
            // Too narrow for two: the middle. Otherwise the middle of the right half (at most laneOffset from its edge).
            float side = width < 4.4f ? (r - l) / 2f : r - Mathf.Min(width / 4f, laneOffset);
            return point + right * side;
        }

        /// <summary>
        /// Distance from the front (or, backing up, the rear) bumper to the nearest person or car
        /// in the way, or infinity. Walls and kerbs are the NavMesh's business, not the brakes'.
        /// </summary>
        float ObstacleDistance(float direction)
        {
            Vector3 dir = transform.forward * direction;
            Vector3 origin = transform.position + transform.up * 0.9f + dir * (halfSize.y - 0.3f);
            var extents = new Vector3(halfSize.x + 0.2f, 0.7f, 0.1f);
            float range = direction > 0f ? lookAhead : 3f;
            int n = Physics.BoxCastNonAlloc(origin, extents, dir, hits, transform.rotation, range,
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
            // Backing up only needs the short look behind.
            return direction > 0f ? nearest : nearest * lookAhead / range;
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            if (corners != null)
                for (int i = 0; i < corners.Length - 1; i++) Gizmos.DrawLine(corners[i] + Vector3.up * 0.2f, corners[i + 1] + Vector3.up * 0.2f);
            Gizmos.matrix = transform.localToWorldMatrix;
            float zFrom = halfSize.y - 0.3f;
            Gizmos.DrawWireCube(new Vector3(0f, 0.9f, zFrom + lookAhead / 2f), new Vector3((halfSize.x + 0.2f) * 2f, 1.4f, lookAhead));
        }
    }
}
