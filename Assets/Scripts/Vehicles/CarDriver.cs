using System.Collections.Generic;
using GoldenMile.Gameplay;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Drives a car along the lanes of <see cref="TrafficNetwork"/>, always in the right-hand lane.
    /// Server-authoritative: the server moves the car and NetworkTransform (Server mode) replicates
    /// it; on clients this component does nothing (CarWheels spins the wheels everywhere from the
    /// replicated motion).
    /// Steers like a car: pure pursuit of a point ahead on the lane, bicycle model turning about the
    /// rear axle with a limited steering angle. Cars see each other through the lanes they are on,
    /// junctions through their <see cref="TrafficZone"/> (wait at the stop line for one's turn and
    /// for room on the way out), people through box casts along the route. A dead end is a
    /// three-point turn. Passes on the left, when the other lane is free, whoever has been standing
    /// in the lane. Knocks players down (<see cref="IKnockdownSource"/>).
    /// </summary>
    public class CarDriver : NetworkBehaviour, IKnockdownSource
    {
        const float RouteHorizon = 50f;
        const float ProbeStep = 3f;
        const int MaxProbes = 4;
        const float OvertakeShift = 3f;
        const float OvertakeSpeed = 4f;
        const float KerbMargin = 0.6f;
        /// <summary>Gap ahead a car needs to steer out of its lane past someone (m).</summary>
        const float PullOutRoom = 5.5f;
        /// <summary>How far before a dead end's turning area the next car waits for its turn (m).</summary>
        const float TurnaroundWait = 8f;

        [SerializeField] float maxSpeed = 7f;
        [SerializeField] float acceleration = 2.5f;
        [Tooltip("Most the speed can drop per second (m/s²).")]
        [SerializeField] float braking = 7f;
        [Tooltip("Deceleration planned for when approaching anything (m/s²).")]
        [SerializeField] float comfortBraking = 3.5f;
        [Tooltip("Distance between the front and rear axles (m); the body turns about the rear one.")]
        [SerializeField] float wheelbase = 2.2f;
        [Tooltip("Half the car's width and length (m).")]
        [SerializeField] Vector2 halfSize = new(1f, 2f);
        [Tooltip("How far ahead the driver watches for other cars (m).")]
        [SerializeField] float lookAhead = 35f;
        [Tooltip("Gap kept to an obstacle when stopped (m).")]
        [SerializeField] float stopGap = 1.2f;
        [Tooltip("Largest steering angle of the front wheels (degrees).")]
        [SerializeField] float maxSteer = 35f;
        [Tooltip("Sideways acceleration allowed in turns (m/s²); sets the speed in curves.")]
        [SerializeField] float lateralAcceleration = 2.5f;
        [SerializeField] float reverseSpeed = 2f;
        [Tooltip("Seconds standing behind someone before passing them.")]
        [SerializeField] float patience = 3f;

        public float Wheelbase => wheelbase;
        /// <summary>Half the car's length (m).</summary>
        public float HalfLength => halfSize.y;
        /// <summary>Where the rear axle is on the current lane (m, server only).</summary>
        public float LaneDistance => s;

        /// <summary>
        /// World velocity of the car as this instance sees it (server and clients alike, measured
        /// from the replicated movement), e.g. for a player's client to tell how hard it was hit.
        /// </summary>
        public Vector3 Velocity { get; private set; }

        TrafficNetwork network;
        readonly List<TrafficLane> route = new();
        TrafficLane Lane => route[0];
        float s;                  // rear axle along the current lane
        float speed;              // signed: < 0 when backing up
        float steer;              // current steering angle (degrees, + = right)
        TrafficLane holding;      // the connector whose zone this car holds
        float standing;           // seconds held up by someone not moving
        bool overtaking;
        bool backingUp;
        bool roomMade;            // backed up far enough to steer round who it is passing
        float overtakeEnd;
        int turnLeg = 1;          // three-point turn: +1 forward, -1 backward
        Vector3 lastPosition;
        readonly RaycastHit[] hits = new RaycastHit[32];

        float Front => wheelbase / 2f + halfSize.y;
        float RearBumper => s - (halfSize.y - wheelbase / 2f);
        bool Stalled => standing > 2f || (overtaking && !roomMade);

        /// <summary>Puts the car on a lane before it is spawned (server only).</summary>
        public void PlaceOn(TrafficNetwork lanes, TrafficLane lane, float distance)
        {
            network = lanes;
            route.Clear();
            route.Add(lane);
            s = distance;
        }

        public override void OnNetworkSpawn()
        {
            lastPosition = transform.position;
            if (IsServer && route.Count > 0) Lane.Cars.Add(this);
        }

        public override void OnNetworkDespawn()
        {
            if (route.Count > 0) Lane.Cars.Remove(this);
            holding?.Zone.Release(this);
            holding = null;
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
            if (!IsServer || !IsSpawned || network == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 pos = transform.position;
            Vector3 fwd = Flat(transform.forward);
            Vector3 rear = pos - fwd * (wheelbase / 2f);

            float targetSpeed, targetSteer;
            if (Lane.IsTurnaround)
            {
                ThreePointTurn(rear, fwd, out targetSpeed, out targetSteer);
            }
            else
            {
                FollowLane(rear);
                Vector3 aim = Ahead(Mathf.Max(3f, Mathf.Abs(speed) * 0.6f + 1.5f));
                Vector3 toAim = Flat(aim - rear);
                float alpha = toAim.sqrMagnitude > 1e-4f ? Vector3.SignedAngle(fwd, toAim, Vector3.up) : 0f;
                float distance = Mathf.Max(1f, toAim.magnitude);
                targetSteer = Mathf.Atan(2f * wheelbase * Mathf.Sin(alpha * Mathf.Deg2Rad) / distance) * Mathf.Rad2Deg;
                targetSteer = Mathf.Clamp(targetSteer, -maxSteer, maxSteer);
                targetSpeed = TargetSpeed(dt);
                if (backingUp)
                {
                    targetSpeed = -reverseSpeed;
                    targetSteer = 0f;
                }
            }

            bool speedingUp = Mathf.Abs(targetSpeed) > Mathf.Abs(speed) && targetSpeed * speed >= 0f;
            speed = Mathf.MoveTowards(speed, targetSpeed, (speedingUp ? acceleration : braking) * dt);
            steer = Mathf.MoveTowards(steer, targetSteer, 90f * dt);
            Drive(rear, fwd, dt);
        }

        /// <summary>Bicycle model about the rear axle.</summary>
        void Drive(Vector3 rear, Vector3 fwd, float dt)
        {
            float yaw = transform.eulerAngles.y + speed * Mathf.Tan(steer * Mathf.Deg2Rad) / wheelbase * Mathf.Rad2Deg * dt;
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            Vector3 next = rear + fwd * (speed * dt) + rotation * Vector3.forward * (wheelbase / 2f);
            transform.SetPositionAndRotation(next, rotation);
        }

        /// <summary>Tracks the rear axle along the route and moves on to the next lane past the end of this one.</summary>
        void FollowLane(Vector3 rear)
        {
            s = Lane.Project(rear, out float overrun);
            if (overrun > 0f && route.Count > 1)
            {
                MoveToNextLane();
                s = Lane.Project(rear, out _);
            }
            if (holding != null && !Lane.IsConnector && Lane == holding.Exit && s > ReleaseDistance(holding))
            {
                holding.Zone.Release(this);
                holding = null;
            }
            ExtendRoute();
        }

        float ReleaseDistance(TrafficLane connector) => connector.IsTurnaround ? 4f : 1.5f;

        void MoveToNextLane()
        {
            Lane.Cars.Remove(this);
            route.RemoveAt(0);
            Lane.Cars.Add(this);
            overtaking = false;
            ExtendRoute();
        }

        void ExtendRoute()
        {
            float length = -s;
            foreach (var lane in route) length += lane.Length;
            while (length < RouteHorizon)
            {
                var next = network.Choose(route[^1]);
                route.Add(next);
                length += next.Length;
            }
        }

        /// <summary>The point <paramref name="distance"/> metres ahead of the rear axle on the route (passing: beside the lane).</summary>
        Vector3 Ahead(float distance)
        {
            float d = s + distance;
            foreach (var lane in route)
            {
                if (d <= lane.Length)
                {
                    Vector3 p = lane.PointAt(d);
                    if (overtaking && lane == Lane) p -= Vector3.Cross(Vector3.up, lane.TangentAt(d)) * OvertakeShift;
                    return p;
                }
                d -= lane.Length;
            }
            return route[^1].PointAt(route[^1].Length);
        }

        float TargetSpeed(float dt)
        {
            float limit = overtaking ? OvertakeSpeed : maxSpeed;
            limit = Mathf.Min(limit, CurveLimit());
            limit = Mathf.Min(limit, StopLineLimit());

            CarDriver lead = NearestCarAhead(out float leadGap);
            if (lead != null && !overtaking)
                limit = Mathf.Min(limit, Approach(leadGap, Mathf.Max(0f, lead.speed)));
            limit = Mathf.Min(limit, OncomingLimit());

            float personGap = NearestPerson();
            limit = Mathf.Min(limit, Approach(personGap, 0f));

            bool heldUp = !overtaking && Mathf.Abs(speed) < 0.3f
                          && (personGap < stopGap + 1f || (lead != null && leadGap < stopGap + 2f && lead.Stalled));
            standing = heldUp ? standing + dt : 0f;
            // The one in front has found a way round: wait for it, then see for oneself.
            if (overtaking && !roomMade && lead != null && lead.overtaking && lead.roomMade) overtaking = false;
            UpdateOvertaking(lead, leadGap);
            backingUp = false;
            if (overtaking && !roomMade)
            {
                if (GapStraightAhead(lead, leadGap) >= PullOutRoom) roomMade = true;
                else
                {
                    backingUp = FreeBehind();
                    limit = 0f; // no room to steer round them yet
                }
            }
            return limit;
        }

        float GapStraightAhead(CarDriver lead, float leadGap)
        {
            Vector3 origin = transform.position + Vector3.up * 0.9f + transform.forward * (halfSize.y - 0.2f);
            float person = NearestPersonOn(origin, transform.forward, PullOutRoom + 0.2f);
            return Mathf.Min(person, lead != null ? leadGap : float.PositiveInfinity);
        }

        bool FreeBehind()
        {
            foreach (var car in Lane.Cars)
                if (car != this && car.s < s && RearBumper - car.s - car.Front < stopGap + 0.5f) return false;
            Vector3 back = -transform.forward;
            Vector3 origin = transform.position + Vector3.up * 0.9f + back * (halfSize.y - 0.2f);
            return float.IsInfinity(NearestPersonOn(origin, back, stopGap + 1f));
        }

        /// <summary>The speed from which the car can stop <see cref="stopGap"/> short of something that many metres away and moving at that speed.</summary>
        float Approach(float gap, float otherSpeed)
        {
            if (float.IsInfinity(gap)) return float.PositiveInfinity;
            float room = gap - stopGap;
            return room <= 0f ? 0f : Mathf.Sqrt(otherSpeed * otherSpeed + 2f * comfortBraking * room);
        }

        /// <summary>Slows down for the curves on this lane and ahead.</summary>
        float CurveLimit()
        {
            float limit = float.PositiveInfinity, distance = -s - Front;
            foreach (var lane in route)
            {
                if (!float.IsInfinity(lane.MinRadius))
                {
                    float inCurve = Mathf.Max(1.5f, Mathf.Sqrt(lateralAcceleration * lane.MinRadius));
                    limit = Mathf.Min(limit, Mathf.Sqrt(inCurve * inCurve + 2f * comfortBraking * Mathf.Max(0f, distance)));
                }
                distance += lane.Length;
            }
            return limit;
        }

        /// <summary>Asks the next junction for its turn near the stop line; until granted, the car stops there.</summary>
        float StopLineLimit()
        {
            if (Lane.IsConnector || route.Count < 2) return float.PositiveInfinity;
            var next = route[1];
            if (holding == next) return float.PositiveInfinity;
            float gap = Lane.Length - s - Front;
            // A turning car comes back out across this lane: wait well clear of it.
            if (next.IsTurnaround && holding != next) gap -= TurnaroundWait;
            if (gap < speed * speed / (2f * comfortBraking) + 6f && FirstOnLane())
            {
                if (!overtaking && HasRoom(next.Exit))
                {
                    if (next.Zone.TryEnter(this, next))
                    {
                        holding = next;
                        return float.PositiveInfinity;
                    }
                }
                else next.Zone.Withdraw(this);
            }
            return gap <= 0f ? 0f : Mathf.Sqrt(2f * comfortBraking * gap);
        }

        bool FirstOnLane()
        {
            foreach (var car in Lane.Cars)
                if (car != this && car.s > s) return false;
            return true;
        }

        /// <summary>Is there room to clear the junction on the way out? Otherwise the car would block it.</summary>
        bool HasRoom(TrafficLane exit)
        {
            float needed = Front + stopGap + ReleaseDistance(route[1]);
            foreach (var car in exit.Cars)
                if (car.RearBumper < needed) return false;
            return true;
        }

        /// <summary>The nearest car ahead on the route, and the gap between the bumpers.</summary>
        CarDriver NearestCarAhead(out float gap)
        {
            float start = -s - Front;
            bool first = true;
            foreach (var lane in route)
            {
                CarDriver nearest = null;
                float best = float.PositiveInfinity;
                foreach (var car in lane.Cars)
                {
                    if (car == this || (first && car.s <= s)) continue;
                    float g = start + car.RearBumper;
                    if (g < best) { best = g; nearest = car; }
                }
                if (nearest != null)
                {
                    gap = best;
                    return best < lookAhead ? nearest : null;
                }
                start += lane.Length;
                first = false;
                if (start > lookAhead) break;
            }
            gap = float.PositiveInfinity;
            return null;
        }

        /// <summary>Waits for a car passing someone in the other lane, coming this way.</summary>
        float OncomingLimit()
        {
            var opposite = Lane.Opposite;
            if (opposite == null) return float.PositiveInfinity;
            float limit = float.PositiveInfinity;
            foreach (var car in opposite.Cars)
            {
                if (!car.overtaking) continue;
                float gap = opposite.Length - car.s - s - Front;
                if (gap > -2f && gap < 25f) limit = Mathf.Min(limit, Approach(gap, 0f));
            }
            return limit;
        }

        /// <summary>Decides to pass who is standing in the lane, and when to go back into it.</summary>
        void UpdateOvertaking(CarDriver lead, float leadGap)
        {
            if (Lane.IsConnector || Lane.Opposite == null) { overtaking = false; return; }
            float lastPoint = Lane.Length - 6f;
            if (overtaking)
            {
                foreach (var car in Lane.Cars)
                    if (car != this && Mathf.Abs(car.s - s) < 8f) overtakeEnd = Mathf.Max(overtakeEnd, s + 3f);
                if (s >= overtakeEnd || s >= lastPoint || OncomingWithin(12f))
                    overtaking = false;
            }
            else if (standing > patience)
            {
                float passed = (lead != null && leadGap < stopGap + 2f ? leadGap + 2f * halfSize.y : 2f) + 6f;
                if (s + passed < lastPoint && !OncomingWithin(40f))
                {
                    overtaking = true;
                    roomMade = false;
                    overtakeEnd = s + passed + PullOutRoom;
                    standing = 0f;
                }
            }
        }

        bool OncomingWithin(float distance)
        {
            var opposite = Lane.Opposite;
            foreach (var car in opposite.Cars)
            {
                float ahead = opposite.Length - car.s - s;
                if (ahead > -5f && ahead < distance) return true;
            }
            return false;
        }

        /// <summary>
        /// Distance from the front bumper to the nearest person on the route, or infinity. Short box
        /// casts along it, so a car turning at a junction watches the way it is going.
        /// </summary>
        float NearestPerson()
        {
            float needed = speed * speed / (2f * comfortBraking) + stopGap + 2f;
            int probes = Mathf.Clamp(Mathf.CeilToInt(needed / ProbeStep), 1, MaxProbes);
            Vector3 from = transform.position + transform.forward * (halfSize.y - 0.2f);
            float travelled = -0.2f;
            for (int i = 1; i <= probes; i++)
            {
                Vector3 to = Ahead(Front + i * ProbeStep);
                to.y = from.y;
                Vector3 dir = to - from;
                float length = dir.magnitude;
                if (length < 0.01f) break;
                dir /= length;
                float nearest = NearestPersonOn(from + Vector3.up * 0.9f, dir, length);
                if (!float.IsInfinity(nearest)) return Mathf.Max(0f, travelled + nearest);
                travelled += length;
                from = to;
            }
            return float.PositiveInfinity;
        }

        float NearestPersonOn(Vector3 origin, Vector3 direction, float length)
        {
            var extents = new Vector3(halfSize.x + 0.15f, 0.7f, 0.1f);
            int n = Physics.BoxCastNonAlloc(origin, extents, direction, hits, Quaternion.LookRotation(direction),
                length, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.PositiveInfinity;
            for (int h = 0; h < n; h++)
            {
                var col = hits[h].collider;
                if (col.transform.IsChildOf(transform)) continue;
                if (col.GetComponentInParent<CharacterController>() != null
                    || col.GetComponentInParent<NavMeshAgent>() != null)
                    nearest = Mathf.Min(nearest, hits[h].distance);
            }
            return nearest;
        }

        /// <summary>
        /// Turns round in the end of a street on full lock: forward to the left until a corner of the
        /// car nears the end of the road, backward on the opposite lock, again if needed, then joins
        /// the lane going out.
        /// </summary>
        void ThreePointTurn(Vector3 rear, Vector3 fwd, out float targetSpeed, out float targetSteer)
        {
            var exit = Lane.Exit;
            Vector3 outward = exit.TangentAt(0f);
            float error = Vector3.Angle(fwd, outward);
            s = 0f;

            if (error < 40f)
            {
                MoveToNextLane();
                s = Lane.Project(rear, out _);
                targetSpeed = 1.5f;
                targetSteer = 0f;
                turnLeg = 1;
                return;
            }

            Vector3 center = rear + fwd * (wheelbase / 2f);
            if (CornersNearKerb(center, fwd, outward, Lane.StreetEnd, turnLeg))
            {
                // Both ends at the kerb: whichever way leads back to the middle of the road.
                turnLeg = CornersNearKerb(center, fwd, outward, Lane.StreetEnd, -turnLeg)
                    ? (Vector3.Dot(fwd, Flat(Lane.Points[^1] - rear)) >= 0f ? 1 : -1)
                    : -turnLeg;
            }

            targetSteer = turnLeg > 0 ? -maxSteer : maxSteer;
            // The wheels are turned before the car moves off.
            targetSpeed = Mathf.Abs(steer - targetSteer) > 8f ? 0f : turnLeg > 0 ? reverseSpeed : -reverseSpeed;
        }

        /// <summary>Do the corners on the side the car is moving come near the kerbs or the end of the road?</summary>
        bool CornersNearKerb(Vector3 center, Vector3 fwd, Vector3 outward, Vector3 streetEnd, int leg)
        {
            Vector3 side = Vector3.Cross(Vector3.up, fwd) * halfSize.x;
            Vector3 lengthwise = fwd * (halfSize.y * leg);
            Vector3 across = Vector3.Cross(Vector3.up, outward);
            float limit = TownPlan.RoadHalfWidth - KerbMargin;
            foreach (Vector3 corner in new[] { center + lengthwise + side, center + lengthwise - side })
            {
                Vector3 c = corner - streetEnd;
                if (Mathf.Abs(Vector3.Dot(c, across)) > limit || Vector3.Dot(c, outward) < KerbMargin) return true;
            }
            return false;
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            foreach (var lane in route)
                for (int i = 0; i < lane.Points.Length - 1; i++)
                    Gizmos.DrawLine(lane.Points[i] + Vector3.up * 0.2f, lane.Points[i + 1] + Vector3.up * 0.2f);
        }
    }
}
