using GoldenMile.Gameplay;
using UnityEngine;

namespace GoldenMile.Ufo
{
    /// <summary>
    /// Pulling someone out of the saucer's beam (E, "Pull them free"): the <see cref="Interactable"/>
    /// is the saucer's, but its point is the victim, so a player walks up to whoever hangs in the
    /// beam. Only while they are still low enough to reach (<see cref="UfoSaucer.VictimWithinReach"/>),
    /// and never by the victim themselves.
    /// </summary>
    [RequireComponent(typeof(UfoSaucer))]
    public class UfoRescue : Interactable
    {
        UfoSaucer saucer;

        void Awake() => saucer = GetComponent<UfoSaucer>();

        public override string Prompt => "Pull them free";

        public override Vector3 InteractPoint =>
            saucer.VictimWithinReach(out Transform who) ? who.position + Vector3.up * 0.9f : transform.position;

        public override bool CanInteract(GameObject player) =>
            saucer.VictimWithinReach(out Transform who) && who != player.transform;

        public override void Interact(GameObject player) => saucer.ServerRescue(player);
    }
}
