using UnityEngine;

namespace GoldenMile.Town
{
    /// <summary>
    /// Switches off the town's point lights far from the camera, fading them over the last metres:
    /// the town has about a thousand of them, and every enabled light costs URP time on the main
    /// thread each frame even when it lights nothing in view. Local to this client, changes nothing
    /// that is networked. Sits on the player's camera (<see cref="GoldenMile.Player.PlayerCamera"/>
    /// adds it). The town's lights are found once, on start, and are assumed not to move.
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

        Light[] lights;
        Vector3[] positions;
        float[] intensities;
        float[] applied;
        float nextCheck;

        void Start()
        {
            var all = FindObjectsByType<Light>(FindObjectsInactive.Exclude);
            int count = 0;
            foreach (var l in all) if (l.type != LightType.Directional) all[count++] = l;

            lights = new Light[count];
            positions = new Vector3[count];
            intensities = new float[count];
            applied = new float[count];
            for (int i = 0; i < count; i++)
            {
                lights[i] = all[i];
                positions[i] = all[i].transform.position;
                intensities[i] = all[i].intensity;
                applied[i] = 1f;
            }
        }

        void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + interval;

            Vector3 eye = transform.position;
            float far = drawDistance * drawDistance;
            float nearDistance = drawDistance - fadeDistance;
            float near = nearDistance * nearDistance;
            for (int i = 0; i < lights.Length; i++)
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
