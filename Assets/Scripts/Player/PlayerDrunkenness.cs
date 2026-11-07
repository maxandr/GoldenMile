using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// How being drunk looks and feels. Reads the replicated intoxication from
    /// <see cref="PlayerVitals"/>, rounds it down to one of <see cref="DrunkLevels"/> (so the blend
    /// tree plays one drunk clip at a time: two different walk cycles blended together trip over
    /// their feet), blends to it over <c>blendTime</c>, sets the Animator's Drunk parameter
    /// (drunk walk / idle, see CharacterSetup) and slows the player through
    /// <see cref="ThirdPersonPlayer.SpeedMultiplier"/>.
    /// Owner only (PlayerNetwork enables it): the Animator parameter is replicated by NetworkAnimator.
    /// </summary>
    public class PlayerDrunkenness : MonoBehaviour
    {
        [SerializeField] PlayerVitals vitals;
        [SerializeField] ThirdPersonPlayer movement;
        [SerializeField] Animator animator;
        [Tooltip("Speed multiplier when fully drunk (walking and sprinting).")]
        [SerializeField] float drunkSpeedFactor = 0.7f;
        [Tooltip("Seconds to blend from one drunk level to the next.")]
        [SerializeField] float blendTime = 1.5f;

        /// <summary>
        /// Intoxication thresholds of the drunk walks WalkDrunk0..3; the Mariner blend trees put
        /// those clips at these values of the Drunk parameter (CharacterSetup).
        /// </summary>
        public static readonly float[] DrunkLevels = { 0.15f, 0.35f, 0.6f, 0.85f };

        static readonly int DrunkId = Animator.StringToHash("Drunk");

        float drunk;

        /// <summary>The highest drunk level reached at this intoxication (0 when sober).</summary>
        public static float DrunkLevel(float intoxication)
        {
            float level = 0f;
            foreach (float l in DrunkLevels) if (intoxication >= l) level = l;
            return level;
        }

        void OnDisable()
        {
            if (movement != null) movement.SpeedMultiplier = 1f;
        }

        void Update()
        {
            drunk = Mathf.MoveTowards(drunk, DrunkLevel(vitals.Intoxication), Time.deltaTime / blendTime);
            movement.SpeedMultiplier = Mathf.Lerp(1f, drunkSpeedFactor, drunk);
            if (animator != null) animator.SetFloat(DrunkId, drunk);
        }
    }
}
