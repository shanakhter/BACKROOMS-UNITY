using UnityEngine;

namespace Backrooms.Core.Math
{
    public struct VoiceOcclusionParams
    {
        public float LowPassCutoffHz;
        public float VolumeMultiplier01;
        public float ReverbWetMix01;
    }

    public static class VoiceOcclusionMath
    {
        public const float ClearCutoffHz = 22000f;
        public const float OneWallCutoffHz = 1350f;
        public const float MultiWallCutoffHz = 580f;
        public const float MaxAudibleDistanceMeters = 28f;

        public static VoiceOcclusionParams Evaluate(int wallObstructionCount, float distanceMeters, float biomeReverbScale01)
        {
            float clampedDist = Mathf.Max(0f, distanceMeters);
            float distFactor = 1f - Mathf.Clamp01(clampedDist / MaxAudibleDistanceMeters);
            float distanceGain = distFactor * distFactor;

            float cutoff;
            float wallGain;

            if (wallObstructionCount <= 0)
            {
                cutoff = Mathf.Lerp(9500f, ClearCutoffHz, distFactor);
                wallGain = 1.0f;
            }
            else if (wallObstructionCount == 1)
            {
                cutoff = OneWallCutoffHz;
                wallGain = 0.68f;
            }
            else
            {
                cutoff = MultiWallCutoffHz;
                wallGain = 0.36f;
            }

            float reverbMix = Mathf.Clamp01((0.18f + (1f - distFactor) * 0.55f) * Mathf.Clamp01(biomeReverbScale01));

            return new VoiceOcclusionParams
            {
                LowPassCutoffHz = cutoff,
                VolumeMultiplier01 = Mathf.Clamp01(distanceGain * wallGain),
                ReverbWetMix01 = reverbMix
            };
        }
    }
}
