using System.Collections.Generic;
using GoldenMile.Town.Walls;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A townsperson's life (Docs/Decisions/0007-townsfolk-lifecycle.md): comes out of a house door (or,
    /// at the start of a game, is already out walking), runs one errand (a stroll with a few stops and
    /// then another house, a bar, or now and then the hospital or the prison) and goes in, which is
    /// where it leaves the game. <see cref="TownsfolkDirector"/> decides who appears where and drops
    /// whoever is too far from every player. Server-driven; the walking itself is
    /// <see cref="NpcWander"/> in its directed mode.
    /// Through a door that opens (<see cref="HouseDoor"/>) the body is moved by script with the agent
    /// off (the wall's collider is not cut). The phase is replicated (<see cref="Doorway"/>), and each
    /// machine swings its own copy of the door from it.
    /// </summary>
    [RequireComponent(typeof(NpcWander))]
    public class Townsperson : NetworkBehaviour
    {
        public enum Doorway : byte { None, Exiting, Entering, Inside }

        enum Errand { Stroll, Bar, Civic }
        enum State { Idle, ThroughDoor, Walking, Pausing, Lingering, Leaving, ToSeat, Seated, Rising }

        /// <summary>The door opens this long before the townsperson starts through it.</summary>
        const float OpenLead = 0.5f;
        /// <summary>How deep into the vestibule they stand when the door shuts.</summary>
        const float InsideDepth = 1.0f;
        /// <summary>The top of the stoop and its foot, out from the doorway.</summary>
        const float Landing = 0.4f, Foot = 1.3f;
        /// <summary>Walking pace through a doorway and up or down the stoop, as a share of the walk.</summary>
        const float DoorPace = 1f;
        /// <summary>A bar visit, and a wait at the hospital or the prison, end when no player is this close.</summary>
        const float BarPrivacy = 20f, CivicPrivacy = 25f;
        const float MaxLinger = 90f;
        /// <summary>How long (s) a townsperson who found a seat in a bar stays on it, at most and at least.</summary>
        const float MinVisit = 90f, MaxVisit = 240f;
        /// <summary>A walk to a seat's approach point counts as arrived within this (m).</summary>
        const float SeatArrive = 1.2f;

        readonly NetworkVariable<byte> doorway = new();

        NpcWander wander;
        BarSitter sitter; // null on those who do not sit (Grandma)
        HouseDoor door; // on every machine: the one this townsperson swings

        // Server
        TownsfolkDirector director;
        State state;
        Errand errand;
        Entrance goal, through;
        readonly List<Vector3> stops = new();
        readonly List<Vector3> script = new();
        int scriptLeg;
        float stateTime, scriptDelay;
        bool scriptEnter;
        int failures;
        Doorway pendingDoorway;
        bool suspended;
        bool rethink; // Pausing ends in a new errand, not the next stop
        BarSeat seat; // claimed in a bar, on the way to it or sitting on it
        Vector3 seatApproach;
        float visitSeconds;

        BarSeat seededSeat; // PrepareSeated: sits here from the moment of spawning

        public Doorway Phase => (Doorway)doorway.Value;

        /// <summary>Server: in a bar (on the way to a seat, sitting, getting up or standing in it): the director does not count them as out on the streets.</summary>
        public bool InBar => state is State.ToSeat or State.Seated or State.Rising || (state == State.Lingering && errand == Errand.Bar);

        /// <summary>Server: put in the bar already seated by the director (<see cref="PrepareSeated"/>).</summary>
        public bool Seeded { get; private set; }

        /// <summary>Server: away from every player since then (Time.time), or -1. The director's bookkeeping.</summary>
        public float FarSince { get; set; } = -1f;

        void Awake()
        {
            wander = GetComponent<NpcWander>();
            TryGetComponent(out sitter);
        }

        /// <summary>
        /// Server, before spawning: comes out of <paramref name="from"/> (a door that opens: from
        /// inside its vestibule) or, with null, is already out on the sidewalk where it was put.
        /// </summary>
        public void Prepare(TownsfolkDirector owner, Entrance from)
        {
            director = owner;
            wander.Directed = true;
            through = from;
            bool scripted = from?.houseDoor != null;
            wander.SpawnOffMesh = scripted;
            pendingDoorway = scripted ? Doorway.Exiting : Doorway.None;
        }

        /// <summary>
        /// Server, before spawning: already sitting on <paramref name="onSeat"/> of <paramref name="bar"/>
        /// (the director fills bars before the players get there), to get up and leave after a while.
        /// False: the seat could not be taken; the body is to be thrown away.
        /// </summary>
        public bool PrepareSeated(TownsfolkDirector owner, BarSeat onSeat, Entrance bar)
        {
            director = owner;
            wander.Directed = true;
            wander.SpawnOffMesh = true; // the agent stays off until they stand up
            pendingDoorway = Doorway.None;
            if (sitter == null || onSeat == null || !onSeat.TryGetApproach(out Vector3 approach)) return false;
            if (!sitter.SitNow(onSeat, approach)) return false;
            seededSeat = onSeat;
            seat = onSeat;
            seatApproach = approach;
            goal = bar;
            errand = Errand.Bar;
            Seeded = true;
            return true;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer) doorway.Value = (byte)pendingDoorway;
            doorway.OnValueChanged += OnDoorwayChanged;
            ApplyDoorway(Phase);
            if (!IsServer) return;
            if (seededSeat != null)
            {
                visitSeconds = Random.Range(60f, 200f);
                scriptDelay = 0f;
                Enter(State.Seated);
                return;
            }
            if (through?.houseDoor != null) StartExit(through);
            else NextErrand();
        }

        public override void OnNetworkDespawn()
        {
            doorway.OnValueChanged -= OnDoorwayChanged;
            if (door != null) door.Close();
            door = null;
            if (IsServer) GiveUpSeat();
            if (IsServer && director != null) director.Forget(this);
        }

        void OnDoorwayChanged(byte previous, byte current) => ApplyDoorway((Doorway)current);

        void ApplyDoorway(Doorway phase)
        {
            switch (phase)
            {
                case Doorway.Exiting:
                case Doorway.Entering:
                    door = HouseDoor.Nearest(transform.position, 3f);
                    if (door != null) door.Open();
                    break;
                default:
                    if (door != null) door.Close();
                    door = null;
                    break;
            }
        }

        // ------------------------------------------------------------ server

        /// <summary>
        /// Server: something else has the body (a tractor beam, <see cref="NpcAbduction"/>): the errand
        /// stops and the agent is switched off until <see cref="ServerResume"/>.
        /// </summary>
        public void ServerSuspend()
        {
            if (!IsServer || suspended) return;
            suspended = true;
            GiveUpSeat();
            if (sitter != null) sitter.Abort();
            wander.Halt();
            wander.SetAgentActive(false);
            wander.Animate(0f);
        }

        /// <summary>Server: back on their own feet where they now stand, on a new errand.</summary>
        public void ServerResume()
        {
            if (!IsServer || !suspended) return;
            suspended = false;
            wander.SetAgentActive(true);
            failures = 0;
            NextErrand();
        }

        void Update()
        {
            if (!IsServer || !IsSpawned || suspended) return;
            stateTime += Time.deltaTime;
            switch (state)
            {
                case State.ThroughDoor: UpdateScript(); break;
                case State.Walking:
                    if (!wander.HasArrived) break;
                    if (wander.Failed) { Replan(); break; }
                    Arrived();
                    break;
                case State.Pausing:
                    if (stateTime < scriptDelay) break;
                    if (rethink) { rethink = false; NextErrand(); }
                    else NextStop();
                    break;
                case State.Lingering:
                    if (stateTime < 1f) break;
                    float privacy = errand == Errand.Bar ? BarPrivacy : CivicPrivacy;
                    if (!director.AnyPlayerWithin(goal.door, privacy)) Despawn();
                    else if ((scriptDelay += stateTime) > MaxLinger) LeaveAgain();
                    stateTime = 0f;
                    break;
                case State.Leaving:
                    if (stateTime >= HouseDoor.SwingTime + 0.35f) Despawn();
                    break;
                case State.ToSeat:
                    UpdateToSeat();
                    break;
                case State.Seated:
                    if (stateTime < 1f) break;
                    // They stay while the bar is in the life zone; the director's cull drops them beyond it.
                    if ((scriptDelay += stateTime) > visitSeconds)
                    {
                        sitter.StandUp();
                        Enter(State.Rising);
                    }
                    stateTime = 0f;
                    break;
                case State.Rising:
                    // Up and the agent on again: out of the bar.
                    if (sitter.IsSeated) break;
                    if (!wander.AgentActive)
                    {
                        // Stood up somewhere the agent cannot be placed: try again, and with nobody about, simply gone.
                        wander.SetAgentActive(true);
                        if (!wander.AgentActive)
                        {
                            if (!director.AnyPlayerWithin(transform.position, BarPrivacy) || stateTime > 3f) Despawn();
                            break;
                        }
                    }
                    seat = null;
                    LeaveAgain();
                    break;
            }
        }

        /// <summary>Walking to the claimed seat's approach point; at it, sit down.</summary>
        void UpdateToSeat()
        {
            if (!wander.HasArrived) return;
            Vector3 off = transform.position - seatApproach;
            off.y = 0f;
            if (wander.Failed || off.magnitude > SeatArrive || !sitter.TrySit(seat))
            {
                // No way to the seat after all: stand in the bar like those without a seat.
                GiveUpSeat();
                scriptDelay = 0f;
                Enter(State.Lingering);
                return;
            }
            visitSeconds = Random.Range(MinVisit, MaxVisit);
            scriptDelay = 0f;
            Enter(State.Seated);
        }

        /// <summary>In a bar with a seat to be had: claims one and heads for it. False: stand and wait as usual.</summary>
        bool TryHeadForSeat()
        {
            if (sitter == null) return false;
            BarSeat pick = BarSeat.PickFree(goal.inside, out Vector3 approach);
            if (pick == null || !pick.TryClaim(sitter)) return false;
            seat = pick;
            seatApproach = approach;
            wander.WalkTo(approach, NavMesh.AllAreas);
            Enter(State.ToSeat);
            return true;
        }

        /// <summary>Lets go of a claimed seat (walking to it, or the claim only).</summary>
        void GiveUpSeat()
        {
            if (seat != null && sitter != null) seat.Release(sitter);
            seat = null;
        }

        void NextErrand()
        {
            GiveUpSeat();
            rethink = false;
            float roll = Random.value * director.ErrandWeightTotal;
            errand = roll < director.strollWeight ? Errand.Stroll
                : roll < director.strollWeight + director.barWeight ? Errand.Bar
                : Errand.Civic;
            goal = errand switch
            {
                Errand.Bar => director.PickEntrance(transform.position, director.errandRange, e => e.kind == EntranceKind.Bar),
                Errand.Civic => director.PickEntrance(transform.position, director.errandRange * 2f,
                    e => e.kind is EntranceKind.Hospital or EntranceKind.Prison),
                _ => null,
            };
            if (goal == null) errand = Errand.Stroll;

            stops.Clear();
            int count = errand == Errand.Stroll ? Random.Range(2, 5) : Random.Range(0, 2);
            Vector3 at = transform.position;
            for (int i = 0; i < count; i++)
                if (NpcWander.TryRandomPoint(at, 35f, at, out Vector3 stop))
                {
                    stops.Add(stop);
                    at = stop;
                }
            if (errand == Errand.Stroll)
                goal = director.PickEntrance(at, director.errandRange, e => e.kind == EntranceKind.House && e != through);
            NextStop();
        }

        void NextStop()
        {
            if (stops.Count > 0)
            {
                wander.WalkTo(stops[0]);
                stops.RemoveAt(0);
                Enter(State.Walking);
                return;
            }
            if (goal == null)
            {
                // Nowhere to go and nowhere to go in (no stop could be found either): stand a moment and
                // think again. Not straight away: picking the next errand in the same call recursed
                // until the stack ran out when there was nothing to pick (StackOverflowException).
                rethink = true;
                scriptDelay = Random.Range(2f, 4f);
                Enter(State.Pausing);
                return;
            }
            wander.WalkTo(errand == Errand.Bar ? goal.inside : goal.street, errand == Errand.Bar ? NavMesh.AllAreas : Pedestrians.Mask);
            Enter(State.Walking);
        }

        void Arrived()
        {
            failures = 0;
            if (stops.Count > 0 || goal == null || !AtGoal())
            {
                // A stop on a stroll: stand a moment.
                scriptDelay = Random.Range(1.5f, 5f);
                Enter(State.Pausing);
                return;
            }
            switch (errand)
            {
                case Errand.Bar when TryHeadForSeat():
                    break;
                case Errand.Bar:
                case Errand.Civic:
                    scriptDelay = 0f;
                    Enter(State.Lingering);
                    break;
                default:
                    if (goal.houseDoor != null && !goal.IsBusy) StartEnter(goal);
                    else if (goal.houseDoor != null) { scriptDelay = 1f; Enter(State.Pausing); }
                    else Despawn(); // a door that does not open: gone at the door
                    break;
            }
        }

        bool AtGoal()
        {
            Vector3 target = errand == Errand.Bar ? goal.inside : goal.street;
            Vector3 off = transform.position - target;
            off.y = 0f;
            return off.magnitude < 2f;
        }

        void Replan()
        {
            if (++failures >= 3) { Despawn(); return; }
            NextErrand();
        }

        /// <summary>Waited too long in the bar or at the gate with players about: out again, on a new errand.</summary>
        void LeaveAgain()
        {
            stops.Clear();
            stops.Add(goal.street);
            errand = Errand.Stroll;
            goal = director.PickEntrance(goal.street, director.errandRange, e => e.kind == EntranceKind.House);
            // Out of a bar by any floor; on the sidewalk again from the first stop.
            wander.WalkTo(stops[0], NavMesh.AllAreas);
            stops.RemoveAt(0);
            Enter(State.Walking);
        }

        void StartExit(Entrance from)
        {
            from.busyUntil = Time.time + 8f;
            Vector3 outward = from.outward, sill = from.houseDoor.Sill;
            script.Clear();
            script.Add(sill - outward * InsideDepth);
            script.Add(sill);
            script.Add(sill + outward * Landing);
            script.Add(new Vector3(0f, from.street.y, 0f) + Flat(sill + outward * Foot));
            script.Add(from.street);
            transform.SetPositionAndRotation(script[0], Quaternion.LookRotation(outward));
            BeginScript(enter: false);
        }

        void StartEnter(Entrance to)
        {
            to.busyUntil = Time.time + 8f;
            Vector3 outward = to.outward, sill = to.houseDoor.Sill;
            wander.Halt();
            wander.SetAgentActive(false);
            script.Clear();
            script.Add(transform.position);
            script.Add(to.street);
            script.Add(new Vector3(0f, to.street.y, 0f) + Flat(sill + outward * Foot));
            script.Add(sill + outward * Landing);
            script.Add(sill);
            script.Add(sill - outward * InsideDepth);
            // Keep walking a little further in, so the walk does not stop in the hall before they vanish.
            script.Add(sill - outward * (InsideDepth + 0.9f));
            doorway.Value = (byte)Doorway.Entering;
            BeginScript(enter: true);
        }

        void BeginScript(bool enter)
        {
            scriptEnter = enter;
            scriptLeg = 0;
            scriptDelay = OpenLead;
            Enter(State.ThroughDoor);
        }

        /// <summary>Walks the doorway's points at a steady pace after the door has had time to open.</summary>
        void UpdateScript()
        {
            if (stateTime < scriptDelay)
            {
                wander.Animate(0f);
                return;
            }
            float step = wander.WalkSpeed * DoorPace * Time.deltaTime;
            Vector3 position = transform.position;
            while (step > 0f && scriptLeg < script.Count - 1)
            {
                Vector3 target = script[scriptLeg + 1];
                Vector3 to = target - position;
                float distance = to.magnitude;
                if (distance <= step)
                {
                    position = target;
                    step -= distance;
                    scriptLeg++;
                    continue;
                }
                position += to / distance * step;
                step = 0f;
            }
            Vector3 heading = Flat(script[Mathf.Min(scriptLeg + 1, script.Count - 1)] - position);
            Quaternion rotation = heading.sqrMagnitude > 1e-4f
                ? Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(heading), 1f - Mathf.Exp(-10f * Time.deltaTime))
                : transform.rotation;
            transform.SetPositionAndRotation(position, rotation);
            wander.Animate(wander.WalkSpeed * DoorPace);

            // Out past the stoop: the door can shut behind them.
            if (!scriptEnter && scriptLeg >= 3 && Phase == Doorway.Exiting) doorway.Value = (byte)Doorway.None;
            if (scriptLeg < script.Count - 1) return;

            if (scriptEnter)
            {
                // Still mid-stride: gone at once (despawning closes the door on every machine).
                doorway.Value = (byte)Doorway.Inside;
                Despawn();
                return;
            }
            doorway.Value = (byte)Doorway.None;
            wander.SetAgentActive(true);
            NextErrand();
        }

        void Enter(State next)
        {
            state = next;
            stateTime = 0f;
        }

        void Despawn()
        {
            if (IsSpawned) NetworkObject.Despawn();
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }
    }
}
