using GoldenMile.Gameplay;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace GoldenMile.Items
{
    /// <summary>
    /// An item lying in the world (a pool cue, a pool ball). E ("Pick up ...") puts it into the
    /// player's <see cref="IItemHolder"/> and despawns it. Networked and server-simulated: a Rigidbody
    /// with NetworkRigidbody + NetworkTransform (server authority), so clients only see the result.
    /// Items placed at the start (<see cref="ItemSpawner"/>) rest kinematic until something moves them
    /// (<see cref="ServerWake"/>: a cue hits them), so racked balls do not roll off on their own.
    /// A thrown item (<see cref="ServerLaunch"/>) strikes the first character (<see cref="Impact"/>) it flies into
    /// while it is faster than <see cref="hitSpeed"/>: the server sweeps its path every physics step
    /// (a CharacterController does not report rigidbody collisions).
    /// Prefabs: Assets/Prefabs/Items/ (ItemPrefabBuilder), in the network prefab list.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class ItemPickup : Interactable
    {
        [SerializeField] ItemData item;
        [Tooltip("A thrown item hurts only while it is faster than this (m/s).")]
        [SerializeField] float hitSpeed = 5f;
        [Tooltip("The thrower's own colliders are ignored this long after the throw (s).")]
        [SerializeField] float throwerGrace = 0.35f;

        // Clients show the flying item this far behind the server (NetworkTransform interpolation), so
        // the body they see it hit flinches this much later.
        const float InterpolationLag = 0.12f;

        Rigidbody body;
        NetworkRigidbody networkBody;
        Collider[] own;
        bool placed;            // server: resting where it was put, kinematic
        bool flying;            // server: thrown and still dangerous
        ulong thrower;
        Transform throwerRoot;
        float throwerGraceUntil;
        Vector3 lastPosition;
        readonly RaycastHit[] hits = new RaycastHit[16];

        public ItemData Item => item;

        public override string Prompt => "Pick up " + (item != null ? item.DisplayName : "");

        public override Vector3 InteractPoint => body != null ? body.worldCenterOfMass : transform.position;

        public override bool CanInteract(GameObject player) =>
            item != null && player.TryGetComponent(out IItemHolder holder) && holder.HasRoomFor(item);

        public override void Interact(GameObject player)
        {
            if (!IsSpawned || !player.TryGetComponent(out IItemHolder holder) || !holder.TryAdd(item)) return;
            NetworkObject.Despawn();
        }

        void Awake()
        {
            body = GetComponent<Rigidbody>();
            networkBody = GetComponent<NetworkRigidbody>();
            own = GetComponentsInChildren<Collider>();
        }

        /// <summary>Server, before spawning: the item rests where it is put until something moves it.</summary>
        public void ServerPlace() => placed = true;

        protected override void OnNetworkPostSpawn()
        {
            // NetworkRigidbody has just made the server's body dynamic.
            if (IsServer && placed) SetKinematic(true);
            base.OnNetworkPostSpawn();
        }

        /// <summary>Server: a resting item becomes a normal physics body (it was hit or knocked).</summary>
        public void ServerWake()
        {
            if (!IsServer || !placed) return;
            placed = false;
            SetKinematic(false);
            body.WakeUp();
        }

        /// <summary>Server: the item leaves <paramref name="by"/>'s hand at <paramref name="velocity"/>.</summary>
        public void ServerLaunch(Vector3 velocity, Transform by, ulong byClient)
        {
            if (!IsServer) return;
            ServerWake();
            body.linearVelocity = velocity;
            body.angularVelocity = Random.insideUnitSphere * 10f;
            flying = true;
            thrower = byClient;
            throwerRoot = by;
            throwerGraceUntil = Time.time + throwerGrace;
            lastPosition = body.worldCenterOfMass;
            if (by != null) IgnoreThrower(true);
        }

        void SetKinematic(bool on)
        {
            if (networkBody != null) networkBody.SetIsKinematic(on);
            else body.isKinematic = on;
        }

        void IgnoreThrower(bool ignore)
        {
            if (throwerRoot == null) return;
            foreach (var other in throwerRoot.GetComponentsInChildren<Collider>(true))
                foreach (var mine in own)
                    Physics.IgnoreCollision(mine, other, ignore);
        }

        void FixedUpdate()
        {
            if (!IsSpawned || !IsServer || !flying) return;

            if (throwerRoot != null && Time.time >= throwerGraceUntil)
            {
                IgnoreThrower(false);
                throwerRoot = null;
            }

            Vector3 now = body.worldCenterOfMass;
            Vector3 travel = now - lastPosition;
            float distance = travel.magnitude;
            if (distance > 1e-4f && TrySweep(lastPosition, travel / distance, distance, out Collider target, out Vector3 point))
            {
                Impact.Strike(target, new Hit
                {
                    damage = item != null ? item.Damage : 0f, attacker = thrower,
                    point = point, impulse = body.linearVelocity,
                }, InterpolationLag);
                // It bounces off the body; the blow is spent.
                body.linearVelocity *= -0.25f;
                flying = false;
            }
            lastPosition = now;
            if (body.linearVelocity.magnitude < hitSpeed) flying = false;
        }

        /// <summary>Whether the item's path this step runs into something strikable (a character) that is not its thrower (during the grace).</summary>
        bool TrySweep(Vector3 from, Vector3 direction, float distance, out Collider target, out Vector3 point)
        {
            target = null;
            point = default;
            float radius = 0.05f;
            int n = Physics.SphereCastNonAlloc(from, radius, direction, hits, distance, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var c = hits[i].collider;
                if (c.transform.IsChildOf(transform)) continue;
                if (throwerRoot != null && c.transform.IsChildOf(throwerRoot)) continue;
                if (hits[i].distance >= best || !Impact.IsStrikable(c)) continue;
                best = hits[i].distance;
                target = c;
                point = hits[i].distance > 0f ? hits[i].point : c.ClosestPoint(from);
            }
            return target != null;
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer) IgnoreThrower(false);
            base.OnNetworkDespawn();
        }
    }
}
