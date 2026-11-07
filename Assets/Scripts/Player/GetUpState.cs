using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// On the GetUpBack / GetUpFront states of the character Animator Controller (CharacterSetup).
    /// Tells the character's <see cref="PlayerKnockdown"/> when getting up starts and when it is
    /// over, i.e. when the transition back to Locomotion has finished. Characters without a
    /// PlayerKnockdown (the townsfolk share the controller) ignore it.
    /// </summary>
    public class GetUpState : StateMachineBehaviour
    {
        public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            var knockdown = animator.GetComponentInParent<PlayerKnockdown>();
            if (knockdown != null) knockdown.OnGetUpStateEnter();
        }

        public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            var knockdown = animator.GetComponentInParent<PlayerKnockdown>();
            if (knockdown != null) knockdown.OnGetUpStateExit();
        }
    }
}
