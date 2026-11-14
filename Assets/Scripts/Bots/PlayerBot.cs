using GoldenMile.Darts;
using GoldenMile.Drinks;
using GoldenMile.Gameplay;
using GoldenMile.Npc;
using GoldenMile.Player;
using Unity.Netcode.Components;
using UnityEngine;

namespace GoldenMile.Bots
{
    /// <summary>
    /// The brain of an AI player (a bot): an ordinary player object owned by the server, driven from here instead
    /// of from input. Added by <see cref="BotDirector"/> on the server only, before the spawn; it drives the body
    /// through the player's own components and their bot entry points (<see cref="IMovementDriver"/>,
    /// <c>PlayerInteractor.TryInteract</c>, <c>PlayerDarts.ThrowAt</c>, <c>PlayerPee.SetPeeing</c>), so a bot
    /// gets drunk, knocked down, chased, fined, jailed and abducted exactly like a human.
    ///
    /// Each think (a few times a second) it picks one job, most urgent first: free a friend from a saucer beam,
    /// bail a jailed friend out at a prison window, relieve a full bladder, drink at the bar it is in, play
    /// darts there, otherwise follow its leader (the nearest human). Every bot has its own taste for drink and
    /// darts and says a line now and then (<see cref="PlayerNetwork.ServerSay"/>).
    /// </summary>
    [RequireComponent(typeof(PlayerNetwork))]
    public class PlayerBot : MonoBehaviour, IMovementDriver
    {
        const float ThinkInterval = 0.25f;
        /// <summary>Within this of the leader (m) it is close enough to stand.</summary>
        const float FollowNear = 3.5f;
        /// <summary>Farther than this from the leader (m) it runs.</summary>
        const float FollowRun = 9f;
        /// <summary>Farther than this from the leader (m) it catches up at once (the leader teleported).</summary>
        const float CatchUpDistance = 90f;
        /// <summary>A bar's bartender within this of the leader (m): the leader is in that bar.</summary>
        const float BarRadius = 14f;
        /// <summary>Talking at most once per this many seconds.</summary>
        const float TalkInterval = 7f;
        /// <summary>Where a customer stands, in front of the bartender (m): across the counter, within his reach.</summary>
        const float CustomerDistance = 1.9f;

        enum Job { Follow, Rescue, Bail, Pee, Order, Drink, Darts, Jailed }

        PlayerNetwork net;
        ThirdPersonPlayer movement;
        PlayerVitals vitals;
        PlayerKnockdown knockdown;
        PlayerDrinking drinking;
        PlayerDarts darts;
        PlayerInteractor interactor;
        PlayerPee pee;
        PlayerLaw law;
        PlayerAbduction abduction;
        CharacterController controller;
        NetworkTransform networkTransform;
        BotNavigator nav;

        // Taste, rolled per bot.
        float thirst;        // drinks while intoxication is below this
        float dartsLove;     // chance of a game when passing a free board
        float drinkPause;    // seconds between drinks

        Job job = Job.Follow;
        float nextThink, nextTalk, jobUntil;
        float lastDrinkAt = -999f, nextDartsRoll;
        Bartender orderedFrom;
        Dartboard board;
        int turnsLeft, lastDartsThrown;
        float nextThrowAt;
        bool wasJailed, wasDown;
        PlayerNetwork leader;
        Vector3 leaderLast;
        float leaderSpeed;
        Vector3 wander;

        // ---------------------------------------------------------------- IMovementDriver

        public Vector3 Move => nav != null ? nav.Move : Vector3.zero;
        public bool Sprint { get; private set; }

        public bool TakeJump()
        {
            if (nav == null || !nav.WantsJump) return false;
            nav.WantsJump = false;
            return true;
        }

        // ---------------------------------------------------------------- setup

        void Awake()
        {
            net = GetComponent<PlayerNetwork>();
            movement = GetComponent<ThirdPersonPlayer>();
            vitals = GetComponent<PlayerVitals>();
            knockdown = GetComponent<PlayerKnockdown>();
            drinking = GetComponent<PlayerDrinking>();
            darts = GetComponent<PlayerDarts>();
            interactor = GetComponent<PlayerInteractor>();
            pee = GetComponent<PlayerPee>();
            law = GetComponent<PlayerLaw>();
            abduction = GetComponent<PlayerAbduction>();
            controller = GetComponent<CharacterController>();
            networkTransform = GetComponent<NetworkTransform>();
            nav = new BotNavigator(transform);
            // Before ThirdPersonPlayer is first enabled (PlayerNetwork enables it on spawn): it must never touch input.
            if (movement != null) movement.Driver = this;
        }

        /// <summary>Rolls this bot's taste from <paramref name="seed"/>.</summary>
        public void Init(int seed)
        {
            var rng = new System.Random(seed);
            thirst = Mathf.Lerp(0.3f, 0.85f, (float)rng.NextDouble());
            dartsLove = Mathf.Lerp(0.25f, 0.9f, (float)rng.NextDouble());
            drinkPause = Mathf.Lerp(15f, 45f, (float)rng.NextDouble());
            nextThink = Time.time + 1f + (float)rng.NextDouble();
        }

        void Start()
        {
            nextTalk = Time.time + 2f;
            Say(Pick("Right, where's the pub?", "Evening! First round's on you.", "Let's go, the night is young!"), force: true);
        }

        // ---------------------------------------------------------------- loop

        void Update()
        {
            if (net == null || !net.IsSpawned || !net.IsServer) return;
            TrackLeader();

            if (Time.time >= nextThink)
            {
                nextThink = Time.time + ThinkInterval;
                Think();
            }

            if (job == Job.Darts) PlayDarts();
            nav.Tick(Time.deltaTime);
            if (nav.Arrived && leader != null && job == Job.Follow) FaceTowards(leader.transform.position);
        }

        void Think()
        {
            bool down = knockdown != null && knockdown.IsKnockedDown;
            if (down && !wasDown) Say(Pick("Ow!", "Who did that?!", "I'm grand, I'm grand..."));
            wasDown = down;

            bool jailed = law != null && law.IsJailed;
            if (jailed && !wasJailed) Say("They got me! Bail me out at a prison window!", force: true);
            if (!jailed && wasJailed) Say(Pick("Free at last!", "Thanks for the bail!"), force: true);
            wasJailed = jailed;

            // Not in control of the body: wait.
            if (down || (law != null && law.IsArresting) || (abduction != null && abduction.Phase != Abduction.Phase.None))
            {
                StopJob();
                return;
            }
            if (jailed) { SetJob(Job.Jailed); WanderInYard(); return; }

            // Busy with something that runs by itself.
            if (drinking != null && drinking.IsDrinking)
            {
                nav.Stop();
                if (job == Job.Drink)
                {
                    lastDrinkAt = Time.time;
                    Say(Pick("Sláinte!", "Cheers!", "Ahh, lovely pint.", "One more and I'll sing."));
                    SetJob(Job.Follow);
                }
                return;
            }
            if (pee != null && pee.IsPeeing)
            {
                nav.Stop();
                if (vitals.Bladder < 0.05f) pee.SetPeeing(false);
                return;
            }
            if (job == Job.Darts && darts.IsPlaying) return;

            if (TryRescue()) return;
            if (TryBail()) return;
            if (vitals.Bladder > 0.85f && job != Job.Order && job != Job.Drink) { Relieve(); return; }
            if (TryDrink()) return;
            if (TryDarts()) return;
            Follow();
        }

        void SetJob(Job value)
        {
            if (job == value) return;
            if (job == Job.Darts && darts != null && darts.IsPlaying) darts.StopPlaying();
            job = value;
            jobUntil = 0f;
        }

        void StopJob()
        {
            if (job == Job.Darts && darts != null && darts.IsPlaying) darts.StopPlaying();
            job = Job.Follow;
            nav.Stop();
        }

        // ---------------------------------------------------------------- leader

        void TrackLeader()
        {
            PlayerNetwork best = null;
            float bestDistance = float.MaxValue;
            foreach (var p in PlayerNetwork.All)
            {
                if (p == null || !p.IsSpawned || p.IsBot) continue;
                float d = (p.transform.position - transform.position).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = p; }
            }
            if (best != leader)
            {
                leader = best;
                if (leader != null) leaderLast = leader.transform.position;
                leaderSpeed = 0f;
            }
            if (leader == null || Time.deltaTime <= 0f) return;
            Vector3 p2 = leader.transform.position;
            Vector3 delta = p2 - leaderLast; delta.y = 0f;
            leaderLast = p2;
            if (delta.sqrMagnitude > 4f * 4f) return; // a teleport, not a walk
            leaderSpeed = Mathf.Lerp(leaderSpeed, delta.magnitude / Time.deltaTime, 1f - Mathf.Exp(-Time.deltaTime * 4f));
        }

        void Follow()
        {
            SetJob(Job.Follow);
            if (leader == null) { nav.Stop(); Sprint = false; return; }
            // The leader is behind prison walls (and nobody here can pay): wait where it is, never into the yard.
            if (leader.TryGetComponent(out PlayerLaw leaderLaw) && (leaderLaw.IsJailed || leaderLaw.IsArresting)) { nav.Stop(); Sprint = false; return; }

            Vector3 here = transform.position, there = leader.transform.position;
            float distance = Flat(there - here).magnitude;
            if (distance > CatchUpDistance) { CatchUp(); return; }

            // A place in a loose group behind the leader, one per bot.
            int n = Mathf.Max(1, net.BotNumber);
            float side = (n % 2 == 1 ? -1f : 1f) * (1.5f + 0.8f * ((n - 1) / 2));
            float back = 2.3f + 0.9f * ((n - 1) / 2);
            Vector3 slot = there + leader.transform.rotation * new Vector3(side, 0f, -back);

            bool leaderStill = leaderSpeed < 0.4f;
            if (leaderStill && distance < FollowNear) { nav.Stop(); Sprint = false; return; }
            nav.SetGoal(slot, leaderStill ? 0.9f : 0.6f);
            Sprint = distance > FollowRun || leaderSpeed > 3.8f;
        }

        /// <summary>Far behind (the leader teleported, the bot was left behind): appear a few metres behind them.</summary>
        void CatchUp()
        {
            if (leader == null) return;
            Vector3 behind = leader.transform.position - leader.transform.forward * 3f + Vector3.up * 0.1f;
            if (UnityEngine.AI.NavMesh.SamplePosition(behind, out var hit, 4f, UnityEngine.AI.NavMesh.AllAreas))
                behind = hit.position + Vector3.up * 0.1f;
            Teleport(behind, leader.transform.rotation);
        }

        void Teleport(Vector3 position, Quaternion rotation)
        {
            bool cc = controller != null && controller.enabled;
            if (controller != null) controller.enabled = false;
            if (networkTransform != null) networkTransform.Teleport(position, rotation, transform.localScale);
            transform.SetPositionAndRotation(position, rotation);
            if (controller != null) controller.enabled = cc;
            if (movement != null) movement.ResetVelocity();
            nav.Reset();
        }

        // ---------------------------------------------------------------- friends in trouble

        /// <summary>A friend hangs in a saucer's beam within reach: run under them and pull.</summary>
        bool TryRescue()
        {
            PlayerNetwork victim = null;
            float best = 45f * 45f;
            foreach (var p in PlayerNetwork.All)
            {
                if (p == null || p == net || !p.IsSpawned) continue;
                if (!p.TryGetComponent(out PlayerAbduction a) || a.Phase != Abduction.Phase.Held) continue;
                float d = (p.transform.position - transform.position).sqrMagnitude;
                if (d < best) { best = d; victim = p; }
            }
            if (victim == null) return false;

            if (job != Job.Rescue) Say(Pick("Hold on, I've got you!", "Aliens! Grab my hand!"), force: true);
            SetJob(Job.Rescue);
            Sprint = true;
            nav.SetGoal(victim.transform.position, 0.8f);
            // The rescue is whatever usable thing sits on the victim (the saucer's "Pull them free").
            Vector3 point = victim.transform.position + Vector3.up * 0.9f;
            foreach (var it in Interactable.All)
                if (it != null && (it.InteractPoint - point).sqrMagnitude < 0.6f * 0.6f && interactor.TryInteract(it)) break;
            return true;
        }

        /// <summary>A human friend sits in prison and this bot has the bail money: go to the nearest window.</summary>
        bool TryBail()
        {
            bool friendJailed = false;
            foreach (var p in PlayerNetwork.All)
                if (p != null && p.IsSpawned && !p.IsBot && p.TryGetComponent(out PlayerLaw l) && l.IsJailed && !l.IsArresting && l.JailSecondsLeft > 3f)
                    friendJailed = true;
            if (!friendJailed) return false;

            PrisonDesk desk = null;
            float best = float.MaxValue;
            foreach (var it in Interactable.All)
            {
                if (it is not PrisonDesk d || !d.CanInteract(gameObject)) continue; // CanInteract: money, someone to free
                float dist = (d.InteractPoint - transform.position).sqrMagnitude;
                if (dist < best) { best = dist; desk = d; }
            }
            if (desk == null) return false;

            if (job != Job.Bail) Say(Pick("Hang on, I'm coming to bail you out!", "Don't drop the soap, I'm on my way!"), force: true);
            SetJob(Job.Bail);
            Sprint = true;
            nav.SetGoal(desk.InteractPoint, 1f);
            if (interactor.InRange(desk) && interactor.TryInteract(desk))
                Say("Bailed you out. You owe me a pint!", force: true);
            return true;
        }

        void WanderInYard()
        {
            Sprint = false;
            if (Time.time < jobUntil) return;
            jobUntil = Time.time + Random.Range(4f, 9f);
            Vector2 r = Random.insideUnitCircle * 4f;
            wander = transform.position + new Vector3(r.x, 0f, r.y);
            nav.SetGoal(wander, 0.8f);
        }

        // ---------------------------------------------------------------- needs

        void Relieve()
        {
            SetJob(Job.Pee);
            nav.Stop();
            Sprint = false;
            if (pee != null && pee.SetPeeing(true)) Say(Pick("Hold on, nature calls.", "Back in a sec...", "Don't look!"));
        }

        /// <summary>In a bar with the leader and thirsty: order at the counter, then drink what was served.</summary>
        bool TryDrink()
        {
            if (job == Job.Drink) return DrinkServed();
            if (job == Job.Order) return Order();

            if (leader == null || vitals.Intoxication >= thirst || Time.time - lastDrinkAt < drinkPause) return false;
            Bartender bartender = NearestBartender(leader.transform.position, BarRadius);
            if (bartender == null) return false;
            orderedFrom = bartender;
            // A mug already stands on that counter (nobody took it): that one is free for the taking.
            if (!bartender.CanInteract(gameObject))
            {
                if (MugAt(bartender) == null) return false;
                SetJob(Job.Drink);
                jobUntil = Time.time + 20f;
                return DrinkServed();
            }
            SetJob(Job.Order);
            jobUntil = Time.time + 25f;
            return Order();
        }

        bool Order()
        {
            if (orderedFrom == null || Time.time > jobUntil) { SetJob(Job.Follow); return false; }
            Sprint = false;
            if (!interactor.InRange(orderedFrom)) { ApproachCounter(orderedFrom, orderedFrom.transform.position); return true; }
            nav.Stop();
            FaceTowards(orderedFrom.transform.position);
            // Refused: somebody else's drink is on the counter; wait (until jobUntil) for it to go.
            if (!interactor.TryInteract(orderedFrom)) return true;
            SetJob(Job.Drink);
            jobUntil = Time.time + 20f;
            return true;
        }

        /// <summary>
        /// Walks to the customers' side of <paramref name="bartender"/>'s counter (in front of him, the way he
        /// faces: a path to the bartender himself may lead round behind the counter), then edges straight towards
        /// <paramref name="reach"/> until it is in range.
        /// </summary>
        void ApproachCounter(Bartender bartender, Vector3 reach)
        {
            Vector3 facing = Flat(bartender.transform.forward).normalized;
            // Each bot its own place along the counter, so they do not queue behind one another.
            Vector3 along = Vector3.Cross(Vector3.up, facing) * (((Mathf.Max(1, net.BotNumber) - 1) % 3 - 1) * 0.6f);
            Vector3 spot = bartender.transform.position + facing * CustomerDistance + along;
            if (UnityEngine.AI.NavMesh.SamplePosition(spot, out var hit, 0.8f, UnityEngine.AI.NavMesh.AllAreas)) spot = hit.position;
            // Behind the counter or off to its side: go round to the front first.
            bool inFront = Vector3.Dot(Flat(transform.position - bartender.transform.position), facing) > CustomerDistance - 0.6f;
            if (!inFront || Flat(spot - transform.position).magnitude > 1.2f) nav.SetGoal(spot, 0.3f);
            else nav.SetGoal(reach, 0.3f, straight: true);
        }

        bool DrinkServed()
        {
            if (orderedFrom == null || Time.time > jobUntil) { SetJob(Job.Follow); lastDrinkAt = Time.time; return false; }

            DrinkPickup mug = MugAt(orderedFrom);
            if (mug == null) return true; // not served yet
            if (interactor.InRange(mug))
            {
                nav.Stop();
                FaceTowards(mug.transform.position);
                interactor.TryInteract(mug);
                return true;
            }
            ApproachCounter(orderedFrom, mug.transform.position);
            return true;
        }

        /// <summary>A drink anyone may take on <paramref name="bartender"/>'s counter, or null.</summary>
        DrinkPickup MugAt(Bartender bartender)
        {
            DrinkPickup mug = null;
            float best = 3f * 3f;
            foreach (var it in Interactable.All)
            {
                if (it is not DrinkPickup d || !d.CanInteract(gameObject)) continue;
                float dist = (d.transform.position - bartender.transform.position).sqrMagnitude;
                if (dist < best) { best = dist; mug = d; }
            }
            return mug;
        }

        // ---------------------------------------------------------------- darts

        bool TryDarts()
        {
            if (job == Job.Darts) return GoToBoard();
            if (leader == null || Time.time < nextDartsRoll) return false;
            nextDartsRoll = Time.time + Random.Range(15f, 30f);
            if (Random.value > dartsLove) return false;

            Dartboard free = null;
            float best = 16f * 16f;
            foreach (var it in Interactable.All)
            {
                if (it is not Dartboard b || !b.CanInteract(gameObject)) continue;
                if ((b.transform.position - leader.transform.position).sqrMagnitude > 18f * 18f) continue; // in the leader's bar
                float d = (b.transform.position - transform.position).sqrMagnitude;
                if (d < best) { best = d; free = b; }
            }
            if (free == null) return false;
            board = free;
            turnsLeft = Random.Range(1, 4);
            lastDartsThrown = 0;
            SetJob(Job.Darts);
            jobUntil = Time.time + 20f;
            Say(Pick("Fancy a game of darts?", "Watch this. Bullseye, guaranteed.", "Darts! Loser buys the round."));
            return GoToBoard();
        }

        /// <summary>Walk up under the board and take it (the board then puts the bot at the oche).</summary>
        bool GoToBoard()
        {
            if (board == null || Time.time > jobUntil) { SetJob(Job.Follow); return false; }
            if (darts.IsPlaying) { nav.Stop(); return true; }
            if (!board.CanInteract(gameObject)) { SetJob(Job.Follow); return false; }
            Sprint = false;
            Vector3 front = board.transform.position - board.transform.forward * 1.0f;
            front.y = transform.position.y;
            nav.SetGoal(front, 0.6f);
            if (interactor.InRange(board) && interactor.TryInteract(board))
            {
                nextThrowAt = Time.time + Random.Range(1.2f, 2f);
                jobUntil = float.MaxValue;
            }
            return true;
        }

        void PlayDarts()
        {
            if (!darts.IsPlaying || board == null) return;
            nav.Stop();
            // Leave when the leader walks off.
            if (leader != null && Flat(leader.transform.position - transform.position).magnitude > 25f) { StopJob(); return; }

            int thrown = board.DartsThrown;
            if (thrown < lastDartsThrown)
            {
                // The darts were pulled out: a turn is over.
                turnsLeft--;
                if (turnsLeft <= 0) { darts.StopPlaying(); SetJob(Job.Follow); return; }
            }
            if (board.TurnOver && lastDartsThrown < board.DartsPerTurn) CommentTurn(board.TurnTotal);
            lastDartsThrown = thrown;

            if (Time.time < nextThrowAt || !darts.CanThrow) return;
            nextThrowAt = Time.time + Random.Range(1.1f, 2.2f);

            // From the eyes, at the bull, off by more the drunker it is.
            float drunk = vitals != null ? vitals.Intoxication : 0f;
            Vector3 eye = transform.position + Vector3.up * 1.55f;
            Vector3 origin = eye + transform.right * 0.14f + transform.forward * 0.4f;
            float spread = Mathf.Lerp(0.07f, 0.32f, drunk);
            Vector2 off = Random.insideUnitCircle * spread;
            Vector3 target = board.transform.position + board.transform.right * off.x + board.transform.up * off.y;
            darts.ThrowAt(origin, target);
        }

        void CommentTurn(int total)
        {
            if (total >= 60) Say(Pick($"{total}! Get in!", $"{total}, not bad at all."));
            else if (total <= 10) Say(Pick("Ah, feck.", "The board's crooked, I swear.", $"{total}... don't tell anyone."));
        }

        // ---------------------------------------------------------------- helpers

        static Bartender NearestBartender(Vector3 near, float radius)
        {
            Bartender best = null;
            float bestDistance = radius * radius;
            foreach (var it in Interactable.All)
            {
                if (it is not Bartender b) continue;
                float d = (b.transform.position - near).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = b; }
            }
            return best;
        }

        void FaceTowards(Vector3 point)
        {
            if (movement == null || !movement.enabled || movement.MovementLocked) return;
            Vector3 d = Flat(point - transform.position);
            if (d.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 240f * Time.deltaTime);
        }

        void Say(string text, bool force = false)
        {
            if (!force && Time.time < nextTalk) return;
            nextTalk = Time.time + TalkInterval;
            net.ServerSay(text);
        }

        static string Pick(params string[] lines) => lines[Random.Range(0, lines.Length)];

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        // The Driver stays set to the end: a ThirdPersonPlayer disabled without one would switch off the
        // human's Player action map.
    }
}
