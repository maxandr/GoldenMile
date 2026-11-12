using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// The sounds of <see cref="PlayerPee"/>, generated once in code and shared (like the hooligans' whistle
    /// and sob): a looping stream (band-passed noise with a gurgle), a fly zip (a fast run of clicks, rising
    /// for down and falling for up) and a sigh of relief (a voiced "aah" shaped by its formants).
    /// </summary>
    public static class PeeSounds
    {
        const int SampleRate = 44100;

        static AudioClip stream, zipDown, zipUp, sigh;

        public static AudioClip Stream => stream ??= MakeStream();
        public static AudioClip ZipDown => zipDown ??= MakeZip(true);
        public static AudioClip ZipUp => zipUp ??= MakeZip(false);
        public static AudioClip Sigh => sigh ??= MakeSigh();

        // A small LCG so the clips are the same every run.
        struct Noise
        {
            uint state;
            public Noise(uint seed) { state = seed * 2654435761u + 1u; }
            public float Next()
            {
                state = state * 1664525u + 1013904223u;
                return (state >> 8) / (float)(1 << 24) * 2f - 1f;
            }
        }

        /// <summary>Two seconds of liquid hitting the ground, seamless as a loop.</summary>
        static AudioClip MakeStream()
        {
            const float Length = 2f;
            int total = (int)(Length * SampleRate);
            var data = new float[total];
            var rng = new Noise(3u);
            // Two one-pole low-passes make a band-pass around 1.5-4 kHz: the hiss of the stream.
            float lo1 = 0f, lo2 = 0f, body = 0f;
            for (int i = 0; i < total; i++)
            {
                float t = i / (float)SampleRate;
                float n = rng.Next();
                lo1 += (n - lo1) * 0.55f;
                lo2 += (n - lo2) * 0.12f;
                float hiss = lo1 - lo2;
                // A low splashing body under the hiss.
                body += (n - body) * 0.03f;
                // Gurgle: the level wobbles at a few incommensurate rates (whole cycles in the loop length).
                float wobble = 0.75f + 0.12f * Mathf.Sin(2f * Mathf.PI * 7f * t / Length * 2f)
                                     + 0.08f * Mathf.Sin(2f * Mathf.PI * 23f * t / Length)
                                     + 0.05f * Mathf.Sin(2f * Mathf.PI * 41f * t / Length);
                // Little bubbles: short tones that drop in pitch.
                float bubble = 0f;
                float bt = (t * 9f) % 1f;
                int bi = (int)(t * 9f);
                if (bt < 0.12f && (bi * 7919 % 3) != 0)
                {
                    float f = 900f + (bi * 104729 % 700);
                    float u = bt / 0.12f;
                    float since = bt / 9f; // seconds into this bubble
                    bubble = Mathf.Sin(2f * Mathf.PI * f * (1f - 0.4f * u) * since) * (1f - u) * 0.15f;
                }
                data[i] = Mathf.Clamp((hiss * 1.1f + body * 0.5f) * wobble + bubble, -1f, 1f) * 0.6f;
            }
            // Cross-fade the ends so the loop has no click.
            int fade = SampleRate / 20;
            for (int i = 0; i < fade; i++)
            {
                float a = i / (float)fade;
                data[i] = data[i] * a + data[total - fade + i] * (1f - a);
            }
            System.Array.Resize(ref data, total - fade);
            var clip = AudioClip.Create("PeeStream", data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>A zip: ~22 teeth in a third of a second, each a click of high-passed noise.</summary>
        static AudioClip MakeZip(bool down)
        {
            const float Length = 0.36f;
            const int Teeth = 22;
            int total = (int)((Length + 0.05f) * SampleRate);
            var data = new float[total];
            var rng = new Noise(down ? 11u : 17u);
            float low = 0f;
            for (int k = 0; k < Teeth; k++)
            {
                // The teeth speed up towards the middle of the pull, then slow again.
                float u = k / (float)(Teeth - 1);
                float at = Length * (u - 0.15f * Mathf.Sin(2f * Mathf.PI * u) / (2f * Mathf.PI) * 2f);
                int start = (int)(Mathf.Clamp(at, 0f, Length) * SampleRate);
                int len = SampleRate / 400;
                float pitch = down ? 1f + u * 0.6f : 1.6f - u * 0.6f;
                for (int i = 0; i < len && start + i < total; i++)
                {
                    float n = rng.Next();
                    low += (n - low) * 0.3f;
                    float env = Mathf.Exp(-i / (len * 0.25f));
                    float ring = Mathf.Sin(2f * Mathf.PI * 3200f * pitch * i / SampleRate);
                    data[start + i] += ((n - low) * 0.8f + ring * 0.3f) * env * 0.7f;
                }
            }
            var clip = AudioClip.Create(down ? "ZipDown" : "ZipUp", total, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>"Aaah": a low male voice falling in pitch, breathy, fading out.</summary>
        static AudioClip MakeSigh()
        {
            const float Length = 1.3f;
            int total = (int)(Length * SampleRate);
            var data = new float[total];
            var rng = new Noise(5u);
            float[] formant = { 730f, 1090f, 2440f }, width = { 110f, 140f, 220f }, gain = { 1f, 0.5f, 0.12f };
            const int Harmonics = 30;
            double phase = 0.0;
            float breathLow = 0f;
            for (int i = 0; i < total; i++)
            {
                float t = i / (float)SampleRate, u = t / Length;
                float f0 = Mathf.Lerp(150f, 98f, Mathf.Pow(u, 0.7f)) * (1f + 0.01f * Mathf.Sin(2f * Mathf.PI * 5f * t));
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
                    voice += a * Mathf.Sin((float)(phase * k));
                }
                float n = rng.Next();
                breathLow += (n - breathLow) * 0.2f;
                float breath = (n - breathLow) * (0.25f + 0.5f * u);
                float env = Mathf.Clamp01(t / 0.12f) * Mathf.Pow(1f - u, 1.4f);
                data[i] = Mathf.Clamp((voice * 0.18f * (1f - 0.6f * u) + breath * 0.3f) * env, -1f, 1f);
            }
            var clip = AudioClip.Create("PeeSigh", total, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
