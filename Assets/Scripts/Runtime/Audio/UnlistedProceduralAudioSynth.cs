using UnityEngine;

namespace Backrooms.Runtime.Audio
{
    /// <summary>
    /// Zero-MB, integer-cycle seamless procedural fallback audio generator for prime-length
    /// fluorescent ballast hums (11s / 13s / 17s), relay snaps, exit wind draft, metallic door
    /// screech, and entity chase stingers. Automatically skipped whenever real imported OGG/WAV
    /// assets exist in Assets/Resources/Audio/.
    /// </summary>
    public static class UnlistedProceduralAudioSynth
    {
        private const int SampleRate = 22050;

        public static AudioClip CreateBallastHumClip(string name, float seconds, float baseHz, int seed)
        {
            int samples = Mathf.Max(SampleRate, Mathf.RoundToInt(seconds * SampleRate));
            float[] data = new float[samples];
            System.Random rng = new System.Random(seed);
            double buzzAmp = 0.0;
            double twoPi = System.Math.PI * 2.0;

            // Round harmonics to exact integer cycles over clip length for click-free seamless looping
            float c1 = Mathf.Round(baseHz * seconds) / seconds;
            float c2 = Mathf.Round(baseHz * 2f * seconds) / seconds;
            float c3 = Mathf.Round(baseHz * 3f * seconds) / seconds;
            float modC = Mathf.Max(1f, Mathf.Round(seconds * 0.23f)) / seconds;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float mod = 0.88f + 0.12f * Mathf.Sin((float)(twoPi * modC * t));
                if ((i % 220) == 0)
                    buzzAmp = (rng.NextDouble() * 2.0 - 1.0) * 0.035;

                float tone =
                    0.26f * Mathf.Sin((float)(twoPi * c1 * t)) +
                    0.16f * Mathf.Sin((float)(twoPi * c2 * t)) +
                    0.07f * Mathf.Sin((float)(twoPi * c3 * t));
                data[i] = Mathf.Clamp((tone * mod) + (float)buzzAmp, -0.8f, 0.8f) * 0.42f;
            }

            AudioClip clip = AudioClip.Create(name, samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public static AudioClip CreateRelayClickClip()
        {
            int samples = Mathf.RoundToInt(0.09f * SampleRate);
            float[] data = new float[samples];
            System.Random rng = new System.Random(9012);
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 58f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                float thunk = Mathf.Sin(t * 2f * Mathf.PI * 190f);
                data[i] = Mathf.Clamp((noise * 0.65f + thunk * 0.45f) * env, -0.95f, 0.95f);
            }
            AudioClip clip = AudioClip.Create("Synth_RelayClick", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public static AudioClip CreateWindDraftClip()
        {
            float seconds = 7.0f;
            int samples = Mathf.RoundToInt(seconds * SampleRate);
            float[] data = new float[samples];
            System.Random rng = new System.Random(3371);
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float n = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp * 0.965f + n * 0.035f;
                float swell = 0.65f + 0.35f * Mathf.Sin(2f * Mathf.PI * (t / seconds));
                // Short fade wrap at ends for seamless loop
                float edge = Mathf.Clamp01(Mathf.Min(i / 512f, (samples - 1 - i) / 512f));
                data[i] = lp * swell * edge * 1.45f;
            }
            AudioClip clip = AudioClip.Create("Synth_ExitDraft", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public static AudioClip CreateDoorScreechClip()
        {
            float seconds = 1.65f;
            int samples = Mathf.RoundToInt(seconds * SampleRate);
            float[] data = new float[samples];
            System.Random rng = new System.Random(7721);
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float u = t / seconds;
                float env = Mathf.Clamp01(u * 16f) * Mathf.Exp(-u * 2.4f);
                float f1 = Mathf.Lerp(265f, 415f, u) + Mathf.Sin(t * 24f) * 14f;
                float f2 = f1 * 1.49f;
                float n = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.14f;
                float s = (Mathf.Sin(2f * Mathf.PI * f1 * t) * 0.50f + Mathf.Sin(2f * Mathf.PI * f2 * t) * 0.25f + n) * env;
                data[i] = Mathf.Clamp(s, -0.9f, 0.9f) * 0.70f;
            }
            AudioClip clip = AudioClip.Create("Synth_DoorScreech", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public static AudioClip CreateEntityStingerClip()
        {
            float seconds = 1.85f;
            int samples = Mathf.RoundToInt(seconds * SampleRate);
            float[] data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float u = t / seconds;
                float env = Mathf.Clamp01(u * 18f) * Mathf.Exp(-u * 2.1f);
                float sub = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(92f, 42f, u) * t);
                float dissonant = Mathf.Sin(2f * Mathf.PI * 138.6f * t) * 0.35f;
                data[i] = Mathf.Clamp((sub * 0.65f + dissonant) * env, -0.95f, 0.95f) * 0.65f;
            }
            AudioClip clip = AudioClip.Create("Synth_EntityStinger", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
