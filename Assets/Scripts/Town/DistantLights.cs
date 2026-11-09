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
    /// </summary>
    public class DistantLights : MonoBehaviour
    {
        [Tooltip("Lights further than this from the camera are off (m).")]
        [SerializeField] float drawDistance = 70f;
        [Tooltip("Over how many metres before drawDistance a light fades out.")]
        [SerializeField] float fadeDistance = 20f;
        [Tooltip("Seconds between checks. Walking this long moves too little for the fade to show steps.")]
        [SerializeField] float interval = 0.1f;

        /// <summary>Lights further than this from the camera are off (m).</summary>
        public float DrawDistance => drawDistance;

        static DistantLights instance;
        static readonly List<Light> late = new();

        readonly List<Light> lights = new();
        readonly List<Vector3> positions = new();
        readonly List<float> intensities = new();
        readonly List<float> applied = new();
        readonly HashSet<Light> known = new();
        float nextCheck;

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
            float far = drawDistance * drawDistance;
            float nearDistance = drawDistance - fadeDistance;
            float near = nearDistance * nearDistance;
            for (int i = 0; i < lights.Count; i++)
            {
                float d = (positions[i] - eye).sqrMagnitude;
                float scale = d >= far ? 0f
                    : d <= near ? 1f
                    : (drawDistance - Mathf.Sqrt(d)) / fadeDistance;
                if (scale == applied[i]) continue;

                if (lights[i] == null) continue;
                if (scale > 0f) lights[i].intensity = intensities[i] * scale;
                bool wasOn = applied[i] > 0f, isOn = scale > 0f;
                if (wasOn != isOn) lights[i].enabled = isOn;
                applied[i] = scale;
            }
        }
    }
}
