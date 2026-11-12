using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// How being drunk looks and feels. Reads the replicated intoxication from
    /// <see cref="PlayerVitals"/>, rounds it down to one of <see cref="DrunkLevels"/> (so the blend
    /// tree plays one drunk clip at a time: two different walk cycles blended together trip over
    /// their feet), blends to it over <c>blendTime</c>, sets the Animator's Drunk parameter
    /// (drunk walk / idle, see CharacterSetup) and slows the player through
    /// <see cref="ThirdPersonPlayer.SpeedMultiplier"/>; makes the walk veer left and right through
    /// <see cref="ThirdPersonPlayer.SidewaysDrift"/>.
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
        [Tooltip("Sideways veer when fully drunk (fraction of the walking direction).")]
        [SerializeField] float driftAmount = 0.35f;
        [Tooltip("How fast the veer wanders left and right (noise cycles per second).")]
        [SerializeField] float driftFrequency = 0.6f;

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
            if (movement == null) return;
            movement.SpeedMultiplier = 1f;
            movement.SidewaysDrift = 0f;
        }

        void Update()
        {
            drunk = Mathf.MoveTowards(drunk, DrunkLevel(vitals.Intoxication), Time.deltaTime / blendTime);
            movement.SpeedMultiplier = Mathf.Lerp(1f, drunkSpeedFactor, drunk);
            // Smooth wandering left / right: Perlin noise in -1..1, scaled by how drunk.
            float noise = Mathf.PerlinNoise(Time.time * driftFrequency, 0.37f) * 2f - 1f;
            movement.SidewaysDrift = noise * driftAmount * drunk;
            if (animator != null) animator.SetFloat(DrunkId, drunk);
        }
    }
}
