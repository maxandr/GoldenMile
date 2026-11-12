using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// The sobbing of a beaten hooligan running away (<see cref="Hooligan"/> plays it now and then while he
    /// flees), on every client: audio only, no authority. The clips are generated once in code and shared:
    /// a few wailing "hoo"s (a voice of stacked harmonics shaped by the formants of an "oo", falling in
    /// pitch, with a tremble) and a shaky gasp of breath noise. Uses the same 3D AudioSource as
    /// <see cref="HooliganWhistle"/>.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class HooliganSob : MonoBehaviour
    {
        const int SampleRate = 44100;

        static AudioClip[] clips;

        AudioSource source;

        void Awake()
        {
            source = GetComponent<AudioSource>();
        }

        /// <summary>One sob, a touch higher or lower each time.</summary>
        public void Play()
        {
            clips ??= new[] { Generate(3, 1u), Generate(2, 7u), Generate(4, 13u) };
            source.pitch = Random.Range(0.92f, 1.1f);
            source.PlayOneShot(clips[Random.Range(0, clips.Length)], 0.9f);
        }

        /// <summary><paramref name="wails"/> falling "hoo"s, then a gasp; <paramref name="seed"/> varies the timing.</summary>
        static AudioClip Generate(int wails, uint seed)
        {
            uint rng = seed * 2654435761u + 1u;
            float Rand()
            {
                rng = rng * 1664525u + 1013904223u;
                return (rng >> 8) / (float)(1 << 24);
            }

            // Lay out the notes: each wail shorter and lower than the one before.
            var starts = new float[wails];
            var lengths = new float[wails];
            var pitches = new float[wails];
            float t0 = 0.02f;
            for (int w = 0; w < wails; w++)
            {
                starts[w] = t0;
                lengths[w] = (w == 0 ? 0.42f : 0.26f) + Rand() * 0.08f;
                pitches[w] = 430f - w * 35f + Rand() * 30f;
                t0 += lengths[w] + 0.05f + Rand() * 0.04f;
            }
            float gaspStart = t0 + 0.08f, gaspLength = 0.32f;
            int total = Mathf.CeilToInt((gaspStart + gaspLength + 0.05f) * SampleRate);
            var data = new float[total];

            // The "oo" vowel: formants (Hz, bandwidth) the harmonics are weighted by.
            float[] formant = { 320f, 800f, 2400f }, width = { 90f, 140f, 220f }, gain = { 1f, 0.35f, 0.08f };
            const int Harmonics = 14;
            double phase = 0.0;
            float noiseState = 0f;

            for (int i = 0; i < total; i++)
            {
                float t = i / (float)SampleRate;
                float sample = 0f;

                for (int w = 0; w < wails; w++)
                {
                    float u = (t - starts[w]) / lengths[w];
                    if (u < 0f || u > 1f) continue;
                    // A wail: rises a little, then falls away and breaks; trembling throughout.
                    float f0 = pitches[w] * (1f + 0.12f * Mathf.Sin(Mathf.PI * Mathf.Min(u * 1.6f, 1f)) - 0.3f * u * u);
                    f0 *= 1f + 0.035f * Mathf.Sin(2f * Mathf.PI * 7.5f * t) + 0.01f * Mathf.Sin(2f * Mathf.PI * 23f * t);
                    phase += 2.0 * System.Math.PI * f0 / SampleRate;
                    float voice = 0f;
                    for (int k = 1; k <= Harmonics; k++)
                    {
                        float f = k * f0, a = 0f;
                        for (int j = 0; j < formant.Length; j++)
                        {
                            float x = (f - formant[j]) / width[j];
                            a += gain[j] / (1f + x * x);
                        }
                        voice += a * Mathf.Sin((float)(phase * k)) / k;
                    }
                    float env = Mathf.Clamp01(u / 0.08f) * Mathf.Pow(1f - u, 0.6f);
                    // Breathy: a little noise riding on the voice.
                    sample += (voice * 0.9f + (Rand() - 0.5f) * 0.08f) * env;
                }

                float g = (t - gaspStart) / gaspLength;
                if (g >= 0f && g <= 1f)
                {
                    // The intake: high-passed noise swelling in two shaky pulls.
                    float n = Rand() - 0.5f;
                    noiseState += (n - noiseState) * 0.35f;
                    float hiss = n - noiseState;
                    float env = Mathf.Sin(Mathf.PI * g) * (0.6f + 0.4f * Mathf.Abs(Mathf.Sin(Mathf.PI * 2f * g)));
                    sample += hiss * env * 0.5f;
                }

                data[i] = Mathf.Clamp(sample * 0.7f, -1f, 1f);
            }

            var made = AudioClip.Create("HooliganSob", total, 1, SampleRate, false);
            made.SetData(data, 0);
            return made;
        }
    }
}
