using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A police officer: walks a beat alone (<see cref="NpcWander"/> does the walking: a random sidewalk spot within
    /// the beat, a pause, the next one) and enforces the law. Not a <see cref="Townsperson"/> (the TownsfolkDirector
    /// neither spawns nor removes them) and without <see cref="NpcAbduction"/>. Blows are <see cref="NpcHits"/> and
    /// HitReaction. The server is the authority: the NavMeshAgent runs on the server only, clients see
    /// NetworkTransform and NetworkAnimator (Server mode).
    ///
    /// Law (server): a free officer sees a player peeing (polled every <see cref="scanEvery"/> seconds over
    /// <see cref="Lawbreakers.All"/>) or fighting (<see cref="Impact.Struck"/>: a blow a player struck; a blow on an
    /// officer always counts). Seeing means within <see cref="sightRange"/>, inside the view cone (or very close)
    /// and a clear line of sight (<see cref="Sight"/>). The officer shouts, runs to the offender over any ground
    /// (<see cref="NpcWander.Chase"/>), and within <see cref="reachDistance"/> stops and faces them. A player who
    /// cannot be arrested right now (knocked down, abducted) is waited on. Then: the fine if they can pay
    /// (<see cref="ILawbreaker.Wallet"/>), else an arrest: officer and player vanish together (<see cref="CrtEffect"/>),
    /// the player reappears in the cell of the nearest <see cref="Prison"/> and the officer is despawned. One officer
    /// per offender at a time; a fined player is left alone for <see cref="immunitySeconds"/>, a freed one for <see cref="releaseImmunitySeconds"/>. The officer gives up
    /// after <see cref="giveUpTime"/> seconds or when the offender is over <see cref="giveUpDistance"/> m away.
    /// </summary>
    [RequireComponent(typeof(NpcWander))]
    public class PolicePatrol : NetworkBehaviour
    {
        [SerializeField] NpcWander wander;

        [Header("Sight")]
        [SerializeField] float sightRange = 22f;
        [Tooltip("Field of view (degrees, full angle); closer than Close Range an offence is noticed anyway.")]
        [SerializeField] float sightAngle = 140f;
        [SerializeField] float closeRange = 4f;
        [Tooltip("Eye height above the feet (m).")]
        [SerializeField] float eyeHeight = 1.6f;
        [Tooltip("Seconds between looks for someone peeing.")]
        [SerializeField] float scanEvery = 0.25f;

        [Header("Law")]
        [SerializeField, Min(0)] int peeingFine = 20;
        [SerializeField, Min(0)] int fightingFine = 30;
        [Tooltip("Seconds an arrested player sits in the prison yard.")]
        [SerializeField] float sentenceSeconds = 120f;
        [Tooltip("Seconds a fined player is left alone.")]
        [SerializeField] float immunitySeconds = 15f;
        [Tooltip("Seconds a player who has just got out of prison is left alone.")]
        [SerializeField] float releaseImmunitySeconds = 10f;

        [Header("Pursuit")]
        [Tooltip("Run speed as a multiple of the walking speed (2.2 shows the controller's Run clip).")]
        [SerializeField] float runSpeedFactor = 2.2f;
        [Tooltip("The officer stops this close to the offender (m).")]
        [SerializeField] float reachDistance = 1.8f;
        [SerializeField] float giveUpTime = 45f;
        [SerializeField] float giveUpDistance = 40f;
        [SerializeField] float retargetEvery = 0.3f;

        enum State { Beat, Pursuit, Arresting }

        // Server, shared by all officers: who is pursued by whom, and who has just been dealt with.
        static readonly Dictionary<ulong, PolicePatrol> pursuers = new();
        static readonly Dictionary<ulong, float> leftAloneUntil = new();

        State state;
        ILawbreaker target;
        ulong targetClient;
        Offence offence;
        float pursuitStart, nextScan, nextRetarget, despawnAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            pursuers.Clear();
            leftAloneUntil.Clear();
        }

        void Awake()
        {
            if (wander == null) wander = GetComponent<NpcWander>();
        }

        /// <summary>Gives the officer the beat to walk: a circle of <paramref name="beatRadius"/> round <paramref name="beatCentre"/>. Server, before Spawn.</summary>
        public void Assign(Vector3 beatCentre, float beatRadius)
        {
            if (wander == null) wander = GetComponent<NpcWander>();
            wander.Home = beatCentre;
            wander.WanderRadius = beatRadius;
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            nextScan = Time.time + Random.value * scanEvery;
            Impact.Struck += OnStruck;
        }

        public override void OnNetworkDespawn()
        {
            Impact.Struck -= OnStruck; // static: stays subscribed past this object otherwise
            ReleaseTarget();
        }

        // ---------------------------------------------------------------- seeing offences

        void Update()
        {
            if (!IsServer || !IsSpawned) return;
            switch (state)
            {
                case State.Beat:
                    if (Time.time >= nextScan)
                    {
                        nextScan = Time.time + scanEvery;
                        LookForPeeing();
                    }
                    break;
                case State.Pursuit:
                    Pursue();
                    break;
                case State.Arresting:
                    if (Time.time >= despawnAt) NetworkObject.Despawn(true);
                    break;
            }
        }

        void LookForPeeing()
        {
            foreach (var x in Lawbreakers.All)
            {
                if (Lawbreakers.IsGone(x) || !x.IsPeeing || !CanChase(x) || !Sees(x)) continue;
                Begin(x, Offence.Peeing);
                return;
            }
        }

        void OnStruck(Hit hit, Component collider)
        {
            if (state != State.Beat || !IsSpawned) return;
            var attacker = Lawbreakers.OfClient(hit.attacker);
            if (attacker == null || !CanChase(attacker)) return;
            bool onMe = collider != null && collider.GetComponentInParent<PolicePatrol>() == this;
            if (onMe || Sees(attacker)) Begin(attacker, Offence.Fighting);
        }

        /// <summary>Not jailed, not just dealt with, and no other officer after them.</summary>
        bool CanChase(ILawbreaker x)
        {
            if (x.IsJailed || x.IsArresting || Time.time < x.ServerFreedAt + releaseImmunitySeconds) return false;
            if (leftAloneUntil.TryGetValue(x.ClientId, out float until) && Time.time < until) return false;
            if (pursuers.TryGetValue(x.ClientId, out var other) && other != null && other != this && other.IsSpawned) return false;
            return true;
        }

        bool Sees(ILawbreaker x)
        {
            Vector3 eye = transform.position + Vector3.up * eyeHeight;
            return Sight.InCone(transform.position, transform.forward, x.transform.position, sightRange, sightAngle, closeRange)
                   && Sight.IsClear(transform, eye, x.transform, 1.3f, IsCharacter);
        }

        // Characters do not hide anyone.
        static bool IsCharacter(Collider c) =>
            c.GetComponentInParent<HitReaction>() != null || c.GetComponentInParent<CharacterController>() != null;

        // ---------------------------------------------------------------- pursuit

        void Begin(ILawbreaker x, Offence what)
        {
            if (!wander.AgentActive) return;
            target = x;
            targetClient = x.ClientId;
            offence = what;
            pursuers[targetClient] = this;
            state = State.Pursuit;
            pursuitStart = Time.time;
            nextRetarget = 0f;
            x.ServerTell("Police! Stop right there!");
        }

        void Pursue()
        {
            if (Lawbreakers.IsGone(target) || target.IsJailed
                || Time.time - pursuitStart > giveUpTime
                || Flat(target.transform.position - transform.position).magnitude > giveUpDistance)
            {
                EndPursuit();
                return;
            }

            Vector3 to = Flat(target.transform.position - transform.position);
            if (to.magnitude <= reachDistance)
            {
                wander.Halt();
                Face(to);
                if (target.CanBeArrested) Resolve();
                return;
            }

            if (Time.time >= nextRetarget)
            {
                nextRetarget = Time.time + retargetEvery;
                Vector3 goal = target.transform.position;
                if (NavMesh.SamplePosition(goal, out var hit, 3f, NavMesh.AllAreas)) goal = hit.position;
                wander.Chase(goal, wander.WalkSpeed * runSpeedFactor);
            }
        }

        void Resolve()
        {
            int fine = offence == Offence.Peeing ? peeingFine : fightingFine;
            var wallet = target.Wallet;
            if (wallet != null && wallet.Money >= fine)
            {
                wallet.Add(-fine);
                target.ServerTell($"Fined ${fine} for {(offence == Offence.Peeing ? "peeing in public" : "fighting")}");
                leftAloneUntil[targetClient] = Time.time + immunitySeconds;
                EndPursuit();
                return;
            }

            var prison = Prison.Nearest(target.transform.position);
            if (prison == null)
            {
                // Nowhere to lock them up: a warning has to do.
                target.ServerTell("Police: you're lucky there is no prison. Behave!");
                leftAloneUntil[targetClient] = Time.time + immunitySeconds;
                EndPursuit();
                return;
            }

            prison.TryTakeCell(out Vector3 cell, out float cellYaw);
            state = State.Arresting;
            despawnAt = Time.time + CrtEffect.Duration + 0.2f;
            wander.EndChase();
            wander.Halt();
            VanishRpc();
            target.ServerArrest(cell, cellYaw, prison.ReleasePoint, prison.ReleaseYaw, sentenceSeconds);
        }

        [Rpc(SendTo.Everyone)]
        void VanishRpc() => CrtEffect.Vanish(transform);

        void EndPursuit()
        {
            ReleaseTarget();
            state = State.Beat;
            wander.EndChase();
        }

        void ReleaseTarget()
        {
            if (target != null && pursuers.TryGetValue(targetClient, out var p) && p == this) pursuers.Remove(targetClient);
            target = null;
        }

        void Face(Vector3 flatDirection)
        {
            if (flatDirection.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(flatDirection), 360f * Time.deltaTime);
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}
