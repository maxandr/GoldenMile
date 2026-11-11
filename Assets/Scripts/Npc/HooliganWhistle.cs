using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// The wolf whistle of a hooligan (<see cref="Hooligan"/>), on every client: audio only, no
    /// authority. The clip is generated once in code (two sine glides with a little vibrato and
    /// breath noise) and shared by all whistles; the 3D source is set up here.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class HooliganWhistle : MonoBehaviour
    {
        const int SampleRate = 44100;

        static AudioClip clip;

        AudioSource source;

        void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 1f;
            source.minDistance = 3f;
            source.maxDistance = 70f;
            source.rolloffMode = AudioRolloffMode.Linear;
        }

        /// <summary>Whistles, a touch higher or lower each time.</summary>
        public void Play()
        {
            if (clip == null) clip = Generate();
            source.pitch = Random.Range(0.95f, 1.05f);
            source.PlayOneShot(clip);
        }

        static AudioClip Generate()
        {
            const float Note1 = 0.25f, Gap = 0.15f, Note2 = 0.55f, Tail = 0.15f;
            int total = Mathf.CeilToInt((Note1 + Gap + Note2 + Tail) * SampleRate);
            var data = new float[total];
            uint noise = 12345u;
            double phase = 0.0;

            for (int i = 0; i < total; i++)
            {
                float t = i / (float)SampleRate;
                float freq, env;
                if (t < Note1)
                {
                    freq = Mathf.Lerp(1200f, 2400f, t / Note1);
                    env = Envelope(t, Note1);
                }
                else if (t >= Note1 + Gap && t < Note1 + Gap + Note2)
                {
                    float u = (t - Note1 - Gap) / Note2;
                    freq = u < 0.5f ? Mathf.Lerp(1300f, 2600f, u * 2f) : Mathf.Lerp(2600f, 1100f, (u - 0.5f) * 2f);
                    env = Envelope(t - Note1 - Gap, Note2);
                }
                else
                {
                    data[i] = 0f;
                    continue;
                }

                freq *= 1f + 0.015f * Mathf.Sin(2f * Mathf.PI * 6f * t);
                phase += 2.0 * System.Math.PI * freq / SampleRate;
                noise = noise * 1664525u + 1013904223u;
                float breath = ((noise >> 8) / (float)(1 << 24) - 0.5f) * 0.12f;
                data[i] = (Mathf.Sin((float)phase) * 0.5f + breath * 0.5f) * env;
            }

            var made = AudioClip.Create("HooliganWhistle", total, 1, SampleRate, false);
            made.SetData(data, 0);
            return made;
        }

        /// <summary>Soft attack and release over a note of <paramref name="length"/> seconds.</summary>
        static float Envelope(float t, float length)
        {
            const float Attack = 0.03f, Release = 0.07f;
            return Mathf.Clamp01(t / Attack) * Mathf.Clamp01((length - t) / Release);
        }
    }
}
