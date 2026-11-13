using GoldenMile.Gameplay;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// The bail window of a prison (an in-scene placed NetworkObject at the prison's Prison_Window marker, added by
    /// PrisonBuilder). E ("Bail out a friend ($100)") takes <see cref="bailPrice"/> dollars from the player and frees
    /// the jailed player with the most time left: they appear at this prison's gate (<see cref="Prison.ReleasePoint"/>)
    /// whichever prison they were locked in. Hidden while nobody else is jailed or the player cannot pay. The server
    /// re-checks <see cref="CanInteract"/>; the prompt reads only replicated state.
    /// </summary>
    public class PrisonDesk : Interactable
    {
        [SerializeField] Prison prison;
        [SerializeField, Min(0)] int bailPrice = 100;
        [Tooltip("Where the player looks, relative to the window point (facing the street): above it, towards the building (m).")]
        [SerializeField] Vector3 lookAt = new(0f, 1.3f, -0.8f);

        public override string Prompt => $"Bail out a friend (${bailPrice})";

        /// <summary>Set by PrisonBuilder.</summary>
        public void Set(Prison owner) => prison = owner;

        public override Vector3 InteractPoint => transform.TransformPoint(lookAt);

        public override bool CanInteract(GameObject player)
        {
            var me = AsLawbreaker(player);
            if (me == null || me.IsJailed || me.Wallet == null || me.Wallet.Money < bailPrice) return false;
            return MostTimeLeft(me) != null;
        }

        public override void Interact(GameObject player)
        {
            var me = AsLawbreaker(player);
            if (me == null || prison == null) return;
            var friend = MostTimeLeft(me);
            if (friend == null || me.Wallet == null || me.Wallet.Money < bailPrice) return;

            if (!friend.ServerRelease(prison.ReleasePoint, prison.ReleaseYaw)) return; // refused: no money taken
            me.Wallet.Add(-bailPrice);
            me.ServerTell($"You paid ${bailPrice} to bail your friend out");
            friend.ServerTell("A friend paid your bail. You are free!");
        }

        /// <summary>The jailed lawbreaker other than <paramref name="me"/> with the most sentence left, or null.</summary>
        static ILawbreaker MostTimeLeft(ILawbreaker me)
        {
            ILawbreaker best = null;
            foreach (var x in Lawbreakers.All)
            {
                if (Lawbreakers.IsGone(x) || x == me || !x.IsJailed || x.IsArresting) continue;
                if (best == null || x.JailSecondsLeft > best.JailSecondsLeft) best = x;
            }
            return best;
        }

        static ILawbreaker AsLawbreaker(GameObject player)
        {
            foreach (var x in Lawbreakers.All)
                if (!Lawbreakers.IsGone(x) && x.transform.gameObject == player) return x;
            return null;
        }
    }
}
