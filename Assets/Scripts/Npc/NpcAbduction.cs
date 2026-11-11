using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A townsperson as something a tractor beam can carry off (<see cref="IAbductable"/>). Server
    /// only, like the rest of the NPC: while the beam has them the errand is suspended
    /// (<see cref="Townsperson.ServerSuspend"/>), the NavMeshAgent is off and this moves the body up
    /// under the carrier (NetworkTransform and NetworkAnimator show it to the clients). Taken aboard
    /// they are gone (the <see cref="TownsfolkDirector"/> lets someone else out of a door); pulled
    /// free they drop to the ground and go about a new errand.
    /// </summary>
    [RequireComponent(typeof(Townsperson), typeof(NpcWander))]
    public class NpcAbduction : NetworkBehaviour, IAbductable
    {
        [SerializeField] Animator animator;
        [Tooltip("How fast the body turns in the beam (degrees per second).")]
        [SerializeField] float spin = 50f;
        [SerializeField] float gravity = 20f;

        static readonly int AbductedId = Animator.StringToHash("Abducted");

        Townsperson person;
        NpcWander wander;
        Abduction state;
        bool falling;
        float fallSpeed;

        void Awake()
        {
            person = GetComponent<Townsperson>();
            wander = GetComponent<NpcWander>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer) Abductables.All.Add(this);
        }

        public override void OnNetworkDespawn() => Abductables.All.Remove(this);

        /// <summary>Out on the street on their own feet: not in a doorway, not already in a beam or falling out of one.</summary>
        public bool CanBeAbducted =>
            IsSpawned && state.phase == Abduction.Phase.None && !falling
            && person.Phase == Townsperson.Doorway.None && wander.AgentActive;

        public void ServerSeize(NetworkObject carrier, in TractorLift lift)
        {
            if (!IsServer || !IsSpawned) return;
            person.ServerSuspend();
            state = Abduction.Seized(carrier, lift, transform.position.y);
            if (animator != null) animator.SetBool(AbductedId, true);
        }

        public bool ServerTakeAboard()
        {
            if (IsServer && IsSpawned) NetworkObject.Despawn();
            return false;
        }

        public void ServerRelease()
        {
            if (!IsServer || state.phase == Abduction.Phase.None) return;
            state.phase = Abduction.Phase.None;
            falling = true;
            fallSpeed = 0f;
        }

        void Update()
        {
            if (!IsServer || !IsSpawned) return;
            if (state.phase != Abduction.Phase.None)
            {
                if (!state.TryPosition(NetworkManager, transform.position, Time.deltaTime, out Vector3 position))
                {
                    ServerRelease(); // the carrier is gone
                    return;
                }
                transform.SetPositionAndRotation(position, Quaternion.AngleAxis(spin * Time.deltaTime, Vector3.up) * transform.rotation);
            }
            else if (falling)
            {
                fallSpeed += gravity * Time.deltaTime;
                Vector3 position = transform.position;
                position.y = Mathf.Max(state.ground, position.y - fallSpeed * Time.deltaTime);
                transform.position = position;
                if (position.y > state.ground) return;
                falling = false;
                if (animator != null) animator.SetBool(AbductedId, false);
                person.ServerResume();
            }
        }
    }
}
