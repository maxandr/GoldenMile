using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// On the model (next to its Animator): while <see cref="PlayerPee"/> holds the stance, the IK pass of
    /// the Pee layer (CharacterSetup) brings both hands to the fly, the elbows out to the sides. Every
    /// client runs it from the replicated peeing flag; it uses the crotch PlayerPee found last frame (the
    /// stance barely moves, and the IK moves only the arms, never the pelvis it is measured from).
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class PeeHandIK : MonoBehaviour
    {
        [SerializeField] PlayerPee pee;
        [Tooltip("Each wrist relative to the crotch, in the pelvis frame (+X to the character's right, mirrored for the left hand).")]
        [SerializeField] Vector3 wristFromCrotch = new(0.07f, 0.05f, 0.03f);
        [Tooltip("Each elbow hint relative to the crotch, in the pelvis frame (mirrored for the left arm).")]
        [SerializeField] Vector3 elbowFromCrotch = new(0.3f, 0.25f, -0.05f);

        const string PeeLayer = "Pee";

        Animator animator;
        int peeLayer = -1;

        void Awake()
        {
            animator = GetComponent<Animator>();
            peeLayer = animator.GetLayerIndex(PeeLayer);
            if (pee == null) pee = GetComponentInParent<PlayerPee>();
        }

        void OnAnimatorIK(int layerIndex)
        {
            if (pee == null || layerIndex != peeLayer) return;
            float w = Mathf.SmoothStep(0f, 1f, pee.HandWeight);
            if (w <= 0f)
            {
                animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
                animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
                animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, 0f);
                animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, 0f);
                return;
            }
            Vector3 crotch = pee.Crotch;
            Quaternion pelvis = pee.PelvisRotation;
            Set(AvatarIKGoal.RightHand, AvatarIKHint.RightElbow, crotch, pelvis, 1f, w);
            Set(AvatarIKGoal.LeftHand, AvatarIKHint.LeftElbow, crotch, pelvis, -1f, w);
        }

        void Set(AvatarIKGoal hand, AvatarIKHint elbow, Vector3 crotch, Quaternion pelvis, float side, float w)
        {
            Vector3 wrist = wristFromCrotch, hint = elbowFromCrotch;
            wrist.x *= side;
            hint.x *= side;
            animator.SetIKPosition(hand, crotch + pelvis * wrist);
            animator.SetIKPositionWeight(hand, w);
            animator.SetIKHintPosition(elbow, crotch + pelvis * hint);
            animator.SetIKHintPositionWeight(elbow, w);
        }
    }
}
