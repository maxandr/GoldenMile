using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// The game's sound clips: WAV assets in Assets/Art/Audio, assigned in Resources/SoundBank.asset.
    /// Replace a WAV with a recording of the same name to change a sound; a new sound gets a field here and
    /// its clip in the asset. Audio only: every client reads the same bank.
    /// </summary>
    [CreateAssetMenu(menuName = "GoldenMile/Sound Bank", fileName = "SoundBank")]
    public class SoundBank : ScriptableObject
    {
        public const string ResourceName = "SoundBank";

        [Header("Peeing (PlayerPee)")]
        [Tooltip("Seamless loop of the stream hitting the ground.")]
        public AudioClip peeStream;

        [Header("Hooligans")]
        public AudioClip hooliganWhistle;
        [Tooltip("Sobs of a fleeing hooligan; one is picked at random.")]
        public AudioClip[] hooliganSobs;

        [Header("Water")]
        [Tooltip("A player falling into the island bar's pond (PlayerWaterSplash).")]
        public AudioClip waterSplash;

        [Header("CRT switch-off (CrtEffect)")]
        [Tooltip("A character vanishing like an old TV switching off.")]
        public AudioClip crtSwitchOff;
        [Tooltip("A character reappearing, the TV warming up.")]
        public AudioClip crtSwitchOn;

        static SoundBank instance;

        /// <summary>The bank in Resources, loaded once; null (with an error) if the asset is missing.</summary>
        public static SoundBank Instance
        {
            get
            {
                if (instance != null) return instance;
                instance = Resources.Load<SoundBank>(ResourceName);
                if (instance == null) Debug.LogError("SoundBank: Resources/SoundBank.asset is missing.");
                return instance;
            }
        }
    }
}
