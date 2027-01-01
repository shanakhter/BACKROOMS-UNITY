using UnityEngine;

namespace Backrooms.Core.Math
{
    public static class VoiceNoiseMapper
    {
        public const float WhisperCutoffLevel01 = 0.08f;
        public const float MinAlertMeters = 6.0f;
        public const float MaxAlertMeters = 26.0f;

        public static float ComputeAlertRadiusMeters(float filteredLevel01, bool isCrouching)
        {
            if (float.IsNaN(filteredLevel01) || float.IsInfinity(filteredLevel01) || filteredLevel01 <= WhisperCutoffLevel01)
            {
                return 0f;
            }

            float t = Mathf.Clamp01((filteredLevel01 - WhisperCutoffLevel01) / (1f - WhisperCutoffLevel01));
            float radius = Mathf.Lerp(MinAlertMeters, MaxAlertMeters, t);

            if (isCrouching)
            {
                radius *= 0.80f;
            }

            return radius;
        }
    }
}
