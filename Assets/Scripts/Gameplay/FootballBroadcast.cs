using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>
    /// The football match on the bar TVs. There is no match to simulate: a fixed timetable of goals is
    /// replayed from the network clock, so every client sees the same score at the same moment and the
    /// patrons (server) react to the goals the players see. Sets the picture's globals for
    /// Assets/Art/Town/FootballTv.shader; sits on the NetworkManager.
    /// </summary>
    public class FootballBroadcast : MonoBehaviour
    {
        /// <summary>One match, then the next kicks off at 0-0 (the shader's clock runs up to 90 minutes in this time).</summary>
        public const float MatchLength = 600f;
        const float BannerSeconds = 5f;

        // When the goals fall and who scores.
        static readonly (float time, bool home)[] Goals =
        {
            (48f, true), (131f, false), (205f, true), (292f, true), (368f, false), (446f, true), (540f, false),
        };

        static readonly int StateId = Shader.PropertyToID("_FootballState");

        static double Clock
        {
            get
            {
                var nm = NetworkManager.Singleton;
                return nm != null && nm.IsListening ? nm.ServerTime.Time : Time.timeAsDouble;
            }
        }

        /// <summary>Goals scored since the broadcast began: it goes up by one at every goal, on every client.</summary>
        public static long GoalCount
        {
            get
            {
                double now = Clock;
                long matches = (long)(now / MatchLength);
                return matches * Goals.Length + GoalsIn((float)(now - matches * MatchLength), out _, out _, out _);
            }
        }

        /// <summary>Whether the latest goal went to the home side (the red shirts).</summary>
        public static bool LastGoalHome
        {
            get
            {
                float t = (float)(Clock % MatchLength);
                GoalsIn(t, out _, out _, out float latest);
                foreach (var goal in Goals)
                    if (Mathf.Approximately(goal.time, latest)) return goal.home;
                return Goals[Goals.Length - 1].home;
            }
        }

        static int GoalsIn(float t, out int home, out int away, out float latest)
        {
            home = away = 0;
            latest = -1000f;
            int count = 0;
            foreach (var goal in Goals)
            {
                if (goal.time > t) break;
                count++;
                latest = goal.time;
                if (goal.home) home++; else away++;
            }
            return count;
        }

        void Update()
        {
            float t = (float)(Clock % MatchLength);
            GoalsIn(t, out int home, out int away, out float latest);
            float banner = Mathf.Clamp01(1f - (t - latest) / BannerSeconds);
            Shader.SetGlobalVector(StateId, new Vector4(t, home, away, banner));
        }
    }
}
