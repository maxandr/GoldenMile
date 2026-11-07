using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// Brings the mug to the mouth while the Drink layer plays. The Mixamo clip was made on
    /// X Bot, whose mouth is ~10 cm in front of the head bone; the Mariner's big head puts his
    /// mouth ~25 cm in front, so the retargeted hand stops at his cheek. In the Drink layer's IK
    /// pass this moves the left hand so the top of the held mug reaches the mouth, keeping the
    /// clip's hand rotation (the tilt). The weight follows the clip: none with the hand down, full
    /// once it is raised to the face, so lifting and lowering stay the clip's own.
    /// Sits on the model (the Animator's GameObject) and runs on every client, like the Animator.
    /// PlayerPrefabBuilder fills in the mug and the mouth.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class DrinkHandIK : MonoBehaviour
    {
        [Tooltip("The mug in the left hand (its origin is the bottom centre).")]
        [SerializeField] Transform mug;
        [Tooltip("The point of the mug that goes to the lips, in the mug's local space.")]
        [SerializeField] Vector3 mugLip = new(0f, 0.17f, 0f);
        [Tooltip("The mouth relative to the Head bone, in its rotation (no scale).")]
        [SerializeField] Vector3 mouth;
        [Tooltip("Hand height below the Head bone (m) where the IK starts, and where it is full.")]
        [SerializeField] float startBelowHead = 0.3f, fullBelowHead = 0.05f;

        static readonly int EmptyStateId = Animator.StringToHash("Empty");
        const string DrinkLayer = "Drink";

        Animator animator;
        Transform head, hand;
        int layer = -1;

        void Awake()
        {
            animator = GetComponent<Animator>();
            layer = animator.GetLayerIndex(DrinkLayer);
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        }

        void OnAnimatorIK(int layerIndex)
        {
            if (layerIndex != layer || layer < 0 || mug == null || head == null || hand == null) return;

            float w = DrinkWeight();
            Vector3 animated = animator.GetIKPosition(AvatarIKGoal.LeftHand);
            if (w > 0f)
            {
                float k = Mathf.InverseLerp(head.position.y - startBelowHead, head.position.y - fullBelowHead, animated.y);
                w *= k * k * (3f - 2f * k);
            }
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, w);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);
            if (w <= 0f) return;

            // The bones still hold last frame's pose here: close enough, they move slowly.
            Vector3 lipFromHand = mug.TransformPoint(mugLip) - hand.position;
            // Not head.TransformPoint: in first person PlayerCamera hides the head by scaling its bone.
            animator.SetIKPosition(AvatarIKGoal.LeftHand, head.position + head.rotation * mouth - lipFromHand);
        }

        /// <summary>1 while the Drink state plays, fading with the layer's transitions; else 0.</summary>
        float DrinkWeight()
        {
            bool inDrink = animator.GetCurrentAnimatorStateInfo(layer).shortNameHash != EmptyStateId;
            if (!animator.IsInTransition(layer)) return inDrink ? 1f : 0f;
            float t = animator.GetAnimatorTransitionInfo(layer).normalizedTime;
            return inDrink ? 1f - t : t;
        }
    }
}
