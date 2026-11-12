using GoldenMile.Gameplay;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// What a seated customer does next, server side, shared by <see cref="BarPatron"/> (pre-seated, island
    /// bar) and <see cref="BarSitter"/> (a townsperson on a stool): the weighted pick between watching the
    /// football, a chat, a sip, looking round or just sitting, how they take a goal
    /// (<see cref="FootballBroadcast"/>) and how they take a blow. A plain object, no replication of its own:
    /// the owner writes <see cref="Current"/> to its NetworkVariable whenever <see cref="Tick"/> or
    /// <see cref="Hit"/> says it changed.
    /// </summary>
    public sealed class PatronMood
    {
        /// <summary>The order is the Animator's int Activity (CharacterSetup: Patron.controller and the Mariner sitting states).</summary>
        public enum Activity : byte { Sit, LookAround, Talk, Drink, WatchTv, Cheer, Clap, Angry, Yell }

        /// <summary>The TV can be seen from here.</summary>
        public bool HasTv { get; set; }
        /// <summary>Someone sits near enough for a chat.</summary>
        public bool HasNeighbour { get; set; }
        /// <summary>Cheers the red shirts; else the blue ones.</summary>
        public bool SupportsHome { get; set; }

        public Activity Current { get; private set; }

        readonly float drinkSeconds;
        float nextChange;
        long goalsSeen;
        float reactAt = -1f;

        public PatronMood(float drinkSeconds) => this.drinkSeconds = drinkSeconds;

        /// <summary>Starts sitting at <paramref name="now"/>; the first change comes after a random wait up to <paramref name="scatter"/> seconds, so that a whole bar does not change at once.</summary>
        public void Begin(float now, float scatter)
        {
            Current = Activity.Sit;
            goalsSeen = FootballBroadcast.GoalCount;
            reactAt = -1f;
            nextChange = now + Random.Range(0f, scatter);
        }

        /// <summary>Server, every frame: reacts to a goal or picks the next thing when it is time. True when <see cref="Current"/> was set.</summary>
        public bool Tick(float now)
        {
            long goals = FootballBroadcast.GoalCount;
            if (goals != goalsSeen)
            {
                goalsSeen = goals;
                // People take a moment to react, and not everyone is following the game.
                if (HasTv && Random.value < 0.85f) reactAt = now + Random.Range(0.3f, 1.4f);
            }
            if (reactAt >= 0f && now >= reactAt)
            {
                reactAt = -1f;
                bool glad = SupportsHome == FootballBroadcast.LastGoalHome;
                Activity reaction = glad
                    ? (Random.value < 0.6f ? Activity.Cheer : Activity.Clap)
                    : (Random.value < 0.5f ? Activity.Angry : Activity.Yell);
                Do(reaction, Random.Range(3f, 5.5f), now);
                return true;
            }
            if (now < nextChange) return false;
            Next(now);
            return true;
        }

        /// <summary>Picks something else now (the one they were doing has lost its point, e.g. the neighbour left).</summary>
        public void Reconsider(float now) => Next(now);

        /// <summary>Struck: the seat is kept, but they make their feelings known.</summary>
        public void Hit(float now)
        {
            reactAt = -1f;
            Do(Random.value < 0.5f ? Activity.Angry : Activity.Yell, Random.Range(3f, 5f), now);
        }

        /// <summary>What to do next: the football when it can be seen, a chat, a sip, or just sitting.</summary>
        void Next(float now)
        {
            float watch = HasTv ? 45f : 0f, talk = HasNeighbour ? 22f : 0f, drink = 20f, look = 10f, sit = 16f;
            float pick = Random.value * (watch + talk + drink + look + sit);

            if ((pick -= watch) < 0f) Do(Activity.WatchTv, Random.Range(15f, 40f), now);
            else if ((pick -= talk) < 0f) Do(Activity.Talk, Random.Range(12f, 28f), now);
            else if ((pick -= drink) < 0f) Do(Activity.Drink, drinkSeconds, now);
            else if ((pick -= look) < 0f) Do(Activity.LookAround, Random.Range(7f, 14f), now);
            else Do(Activity.Sit, Random.Range(10f, 25f), now);
        }

        void Do(Activity next, float seconds, float now)
        {
            Current = next;
            nextChange = now + seconds;
        }
    }
}
