using GoldenMile.Gameplay;
using GoldenMile.Town;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Ufo
{
    /// <summary>
    /// The flying saucer (Docs/Decisions/0008-flying-saucer.md). Server-driven; clients see it through
    /// NetworkTransform and the replicated <see cref="State"/> and <see cref="Victim"/>
    /// (<see cref="UfoVisuals"/> draws the beam from them).
    /// One visit: it comes in high out of the fog towards the victim the <see cref="UfoDirector"/>
    /// picked (<see cref="UfoState.Arriving"/>), hangs over them with its searchlight on and follows
    /// them (<see cref="UfoState.Hunting"/>: get under a roof or keep out of the light and it gives
    /// up), and once they have stood in the light long enough the beam takes hold
    /// (<see cref="UfoState.Lifting"/>). The lift is slow at first (<see cref="TractorLift"/>): for
    /// a few seconds the victim hangs within reach and any player can pull them free
    /// (<see cref="UfoRescue"/>, E). After that they are gone: a townsperson for good, a player is
    /// flown to another part of town (<see cref="UfoState.Carrying"/>) and dropped. Then it leaves.
    /// It knows its victims only as <see cref="IAbductable"/>.
    /// </summary>
    public class UfoSaucer : NetworkBehaviour
    {
        [Header("Flight")]
        [Tooltip("Height above the victim's ground while hunting and lifting (m): above the roofs.")]
        [SerializeField] float hoverHeight = 19f;
        [Tooltip("Height it comes, carries and leaves at (m above the victim's ground).")]
        [SerializeField] float cruiseHeight = 34f;
        [SerializeField] float flySpeed = 16f;
        [Tooltip("How fast it follows its victim (m/s): a little more than a sprint.")]
        [SerializeField] float huntSpeed = 6.5f;
        [SerializeField] float climbSpeed = 7f;

        [Header("Beam")]
        [Tooltip("The victim must be this close to the beam's axis (m)...")]
        [SerializeField] float beamRadius = 2.2f;
        [Tooltip("...for this long (s) before it takes hold. Out of the light the count runs back.")]
        [SerializeField] float lockTime = 1.6f;
        [Tooltip("It gives up the hunt after this long (s).")]
        [SerializeField] float huntTime = 30f;
        [SerializeField] TractorLift lift = new() { holdTime = 7f, holdHeight = 1.3f, liftTime = 2.5f };
        [Tooltip("A victim whose feet are higher than this above the ground (m) is out of reach.")]
        [SerializeField] float reachHeight = 1.9f;

        [Header("Passenger")]
        [Tooltip("How far it carries a player before dropping them (m, min and max).")]
        [SerializeField] Vector2 carryDistance = new(60f, 120f);
        [Tooltip("It hangs this long over the drop point before letting go (s).")]
        [SerializeField] float dropDelay = 1.5f;
        [Tooltip("It comes down to this height (m) to let its passenger out.")]
        [SerializeField] float dropHeight = 7f;
        [SerializeField] float leaveTime = 7f;

        /// <summary>A drop point is at least this far (m) inside the boundary wall.</summary>
        const float BoundaryMargin = 8f;
        /// <summary>...and within this distance (m) of a street's centre line: the road and the sidewalk, short of the stoops (the building line is 6.45).</summary>
        const float StreetReach = 5.5f;

        readonly NetworkVariable<byte> state = new((byte)UfoState.Arriving);
        readonly NetworkVariable<NetworkObjectReference> victim = new();

        // Server
        IAbductable target;
        float groundHeight, stateTime, lockTimer;
        Vector3 destination, heading;
        bool aboard;
        readonly RaycastHit[] hits = new RaycastHit[16];

        public UfoState State => (UfoState)state.Value;

        /// <summary>The one in the beam (or aboard), on every machine; null if none or not known here.</summary>
        public NetworkObject Victim => victim.Value.TryGet(out NetworkObject o, NetworkManager) ? o : null;

        /// <summary>Whether the one in the beam can still be reached from the ground (valid on every machine).</summary>
        public bool VictimWithinReach(out Transform who)
        {
            who = null;
            if (State != UfoState.Lifting) return false;
            NetworkObject v = Victim;
            if (v == null) return false;
            who = v.transform;
            // The beam's foot is where the victim stood: the saucer hangs hoverHeight above it.
            return who.position.y - (transform.position.y - hoverHeight) <= reachHeight;
        }

        /// <summary>Server, before spawning: whom this visit is for.</summary>
        public void Prepare(IAbductable prey)
        {
            target = prey;
            groundHeight = prey.transform.position.y;
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            heading = Flat(transform.forward);
            Enter(target != null ? UfoState.Arriving : UfoState.Leaving);
        }

        public override void OnNetworkDespawn()
        {
            // Never leave anyone hanging in a beam that is gone.
            if (IsServer && State is UfoState.Lifting or UfoState.Carrying && !Abductables.IsGone(target)) target.ServerRelease();
        }

        // ------------------------------------------------------------ server

        /// <summary>Server: <paramref name="rescuer"/> pulls the victim out of the beam; false if it is too late.</summary>
        public bool ServerRescue(GameObject rescuer)
        {
            if (!IsServer || State != UfoState.Lifting || Abductables.IsGone(target)) return false;
            if (!VictimWithinReach(out Transform who) || who == rescuer.transform) return false;
            target.ServerRelease();
            if (rescuer.TryGetComponent(out IRescuer hero)) hero.ServerPulledFree();
            Leave();
            return true;
        }

        void Update()
        {
            if (!IsServer || !IsSpawned) return;
            stateTime += Time.deltaTime;
            switch (State)
            {
                case UfoState.Arriving: Arrive(); break;
                case UfoState.Hunting: Hunt(); break;
                case UfoState.Lifting: Lift(); break;
                case UfoState.Carrying: Carry(); break;
                case UfoState.Leaving: Depart(); break;
            }
        }

        void Arrive()
        {
            if (Abductables.IsGone(target)) { Leave(); return; }
            Vector3 over = target.transform.position;
            float distance = Flat(over - transform.position).magnitude;
            // Down from the cruise to the hover over the last stretch.
            float height = Mathf.Lerp(hoverHeight, cruiseHeight, Mathf.InverseLerp(8f, 70f, distance));
            Fly(over, groundHeight + height, flySpeed);
            if (distance < beamRadius * 2f) Enter(UfoState.Hunting);
        }

        void Hunt()
        {
            if (Abductables.IsGone(target) || stateTime > huntTime) { Leave(); return; }
            Vector3 prey = target.transform.position;
            groundHeight = Mathf.Lerp(groundHeight, prey.y, 1f - Mathf.Exp(-2f * Time.deltaTime));
            Fly(prey, groundHeight + hoverHeight, huntSpeed);

            bool inLight = Flat(prey - transform.position).magnitude <= beamRadius
                           && target.CanBeAbducted && SkyIsOpen(target.transform);
            lockTimer = Mathf.Max(0f, lockTimer + (inLight ? Time.deltaTime : -Time.deltaTime));
            if (lockTimer < lockTime) return;

            target.ServerSeize(NetworkObject, lift);
            victim.Value = ((Component)target).GetComponent<NetworkObject>();
            Enter(UfoState.Lifting);
        }

        void Lift()
        {
            if (Abductables.IsGone(target)) { Leave(); return; }
            if (stateTime < lift.Duration) return;
            aboard = target.ServerTakeAboard();
            if (!aboard) { Leave(); return; }
            destination = DropPoint();
            Enter(UfoState.Carrying);
        }

        void Carry()
        {
            if (Abductables.IsGone(target)) { Leave(); return; }
            float distance = Flat(destination - transform.position).magnitude;
            if (distance > 0.5f)
            {
                float height = Mathf.Lerp(dropHeight, cruiseHeight, Mathf.InverseLerp(4f, 40f, distance));
                Fly(destination, destination.y + height, flySpeed);
                stateTime = 0f;
                return;
            }
            if (stateTime < dropDelay || transform.position.y > destination.y + dropHeight + 0.5f)
            {
                Fly(destination, destination.y + dropHeight, flySpeed);
                return;
            }
            target.ServerRelease();
            Leave();
        }

        void Depart()
        {
            Vector3 position = transform.position + (heading * flySpeed + Vector3.up * climbSpeed) * (Mathf.Min(stateTime, 2f) * 0.5f * Time.deltaTime);
            transform.position = position;
            if (stateTime > leaveTime) NetworkObject.Despawn();
        }

        void Leave()
        {
            if (State == UfoState.Leaving) return;
            target = null;
            aboard = false;
            victim.Value = default;
            Vector2 away = Random.insideUnitCircle.normalized;
            heading = new Vector3(away.x, 0f, away.y);
            Enter(UfoState.Leaving);
        }

        void Enter(UfoState next)
        {
            state.Value = (byte)next;
            stateTime = lockTimer = 0f;
        }

        /// <summary>Moves towards the point over <paramref name="over"/> at <paramref name="height"/>.</summary>
        void Fly(Vector3 over, float height, float speed)
        {
            Vector3 position = transform.position;
            Vector2 flat = Vector2.MoveTowards(new Vector2(position.x, position.z), new Vector2(over.x, over.z), speed * Time.deltaTime);
            float y = Mathf.MoveTowards(position.y, height, climbSpeed * Time.deltaTime);
            transform.position = new Vector3(flat.x, y, flat.y);
        }

        /// <summary>Nothing of the town between the saucer and <paramref name="who"/> (a roof, an awning): other characters and things do not count.</summary>
        bool SkyIsOpen(Transform who)
        {
            Vector3 from = transform.position, to = who.position + Vector3.up * 1.2f;
            int n = Physics.RaycastNonAlloc(from, to - from, hits, Vector3.Distance(from, to), ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (hits[i].collider.GetComponentInParent<NetworkObject>() == null) return false;
            return true;
        }

        /// <summary>
        /// Somewhere else in town: a spot on a street or sidewalk (never a yard or a stoop), some way off, under
        /// an open sky and well inside the boundary wall, so nobody is dropped behind the fence. The ring round
        /// the saucer widens until something fits; failing that, the town's spawn point.
        /// </summary>
        Vector3 DropPoint()
        {
            TownPlan plan = TownLayout.Current != null ? TownLayout.Current.Plan : null;
            Vector3 here = new(transform.position.x, groundHeight, transform.position.z);
            if (plan == null || plan.streets.Count == 0) return here;
            var rng = new System.Random();
            for (int i = 0; i < 200; i++)
            {
                Vector3 candidate = plan.RandomStreetPoint(rng, StreetReach);
                float distance = Flat(candidate - here).magnitude;
                float widen = 1f + i / 40f;
                if (distance < carryDistance.x || distance > carryDistance.y * widen) continue;
                if (!plan.IsInside(candidate, BoundaryMargin)) continue;
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3f, NavMesh.AllAreas)) continue;
                // Open to the sky: nothing between the hover and a point just above the ground.
                if (Physics.Raycast(hit.position + Vector3.up * hoverHeight, Vector3.down, hoverHeight - 0.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                return hit.position;
            }
            return NavMesh.SamplePosition(plan.spawnPoint, out NavMeshHit spawn, 15f, NavMesh.AllAreas) ? spawn.position : plan.spawnPoint;
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }
    }

    public enum UfoState : byte { Arriving, Hunting, Lifting, Carrying, Leaving }
}
