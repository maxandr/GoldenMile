using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Town
{
    /// <summary>
    /// Switches off the town's point lights far from the camera, fading them over the last metres:
    /// the town has about a thousand of them, and every enabled light costs URP time on the main
    /// thread each frame even when it lights nothing in view. Local to this client, changes nothing
    /// that is networked. Sits on the player's camera (<see cref="GoldenMile.Player.PlayerCamera"/>
    /// adds it). Lights present on start are found once; lights created later (houses built after
    /// the camera, door hall lights) must call <see cref="Register"/>. Lights are assumed not to move.
    /// It also keeps at most <c>maxLights</c> on (the draw distance shrinks where they stand dense),
    /// so URP never runs out of visible lights and drops some at random.
    /// </summary>
    public class DistantLights : MonoBehaviour
    {
        [Tooltip("Lights further than this from the camera are off (m).")]
        [SerializeField] float drawDistance = 70f;
        [Tooltip("Over how many metres before drawDistance a light fades out.")]
        [SerializeField] float fadeDistance = 20f;
        [Tooltip("Seconds between checks. Walking this long moves too little for the fade to show steps.")]
        [SerializeField] float interval = 0.1f;
        [Tooltip("At most this many lights are on: where more stand within drawDistance, the distance shrinks to the furthest of them. " +
                 "URP's Forward+ draws only so many visible lights (256 on PC) and otherwise drops arbitrary ones, which flicker as the camera moves.")]
        [SerializeField] int maxLights = 160;
        [Tooltip("How fast the shrunk distance follows the camera (m/s), so lights fade instead of popping.")]
        [SerializeField] float budgetSpeed = 15f;

        /// <summary>Lights further than this from the camera are off (m).</summary>
        public float DrawDistance => drawDistance;

        static DistantLights instance;
        static readonly List<Light> late = new();

        readonly List<Light> lights = new();
        readonly List<Vector3> positions = new();
        readonly List<float> intensities = new();
        readonly List<float> applied = new();
        readonly HashSet<Light> known = new();
        float[] distances = new float[0], scratch = new float[0];
        float nextCheck;
        float reach = -1f; // current far distance (m), ≤ drawDistance

        /// <summary>Hands a light created at runtime to the distance culling (safe before the camera exists).</summary>
        public static void Register(Light light)
        {
            if (light == null || light.type == LightType.Directional) return;
            if (instance != null) instance.Add(light); else late.Add(light);
        }

        void Add(Light l)
        {
            if (l == null || !known.Add(l)) return;
            lights.Add(l);
            positions.Add(l.transform.position);
            intensities.Add(l.intensity);
            applied.Add(1f);
        }

        void Start()
        {
            instance = this;
            // Inactive ones too: hall lights are switched on later, when a door opens (we only toggle the component).
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include))
                if (l.type != LightType.Directional) Add(l);
            foreach (var l in late) Add(l);
            late.Clear();
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + interval;

            Vector3 eye = transform.position;
            if (distances.Length < lights.Count) distances = new float[lights.Count];
            for (int i = 0; i < lights.Count; i++) distances[i] = (positions[i] - eye).sqrMagnitude;

            float target = Mathf.Min(drawDistance, BudgetDistance());
            reach = reach < 0f ? target : Mathf.MoveTowards(reach, target, budgetSpeed * interval);
            float fade = Mathf.Min(fadeDistance, reach * 0.5f);
            float far = reach * reach;
            float nearDistance = reach - fade;
            float near = nearDistance * nearDistance;
            for (int i = 0; i < lights.Count; i++)
            {
                float d = distances[i];
                float scale = d >= far ? 0f
                    : d <= near ? 1f
                    : (reach - Mathf.Sqrt(d)) / fade;
                if (scale == applied[i]) continue;

                if (lights[i] == null) continue;
                if (scale > 0f) lights[i].intensity = intensities[i] * scale;
                bool wasOn = applied[i] > 0f, isOn = scale > 0f;
                if (wasOn != isOn) lights[i].enabled = isOn;
                applied[i] = scale;
            }
        }

        /// <summary>
        /// Distance to the <see cref="maxLights"/>-th nearest light (infinity when there are fewer).
        /// Quickselect on a copy: <see cref="distances"/> keeps the order of <see cref="lights"/>.
        /// </summary>
        float BudgetDistance()
        {
            int n = lights.Count;
            if (maxLights <= 0 || n <= maxLights) return float.PositiveInfinity;
            if (scratch.Length < n) scratch = new float[n];
            System.Array.Copy(distances, scratch, n);
            int k = maxLights - 1, lo = 0, hi = n - 1;
            while (lo < hi)
            {
                float pivot = scratch[(lo + hi) >> 1];
                int i = lo, j = hi;
                while (i <= j)
                {
                    while (scratch[i] < pivot) i++;
                    while (scratch[j] > pivot) j--;
                    if (i > j) break;
                    (scratch[i], scratch[j]) = (scratch[j], scratch[i]);
                    i++; j--;
                }
                if (k <= j) hi = j;
                else if (k >= i) lo = i;
                else break;
            }
            return Mathf.Sqrt(scratch[k]);
        }
    }
}
