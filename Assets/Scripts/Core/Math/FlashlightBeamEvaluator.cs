using System.Collections.Generic;
using UnityEngine;

namespace Backrooms.Core.Math
{
    public struct BeamSample
    {
        public Vector3 Origin;
        public Vector3 Forward;
        public bool TorchOn;
    }

    public static class FlashlightBeamEvaluator
    {
        private const float MinValidSqrLen = 1e-8f;

        public static int CountFocusedBeams(
            IReadOnlyList<BeamSample> beams,
            Vector3 entityEyePos,
            float maxDistance = 16.0f,
            float maxHalfAngleDeg = 22.0f)
        {
            if (beams == null || beams.Count == 0)
            {
                return 0;
            }

            if (float.IsNaN(maxDistance) || float.IsInfinity(maxDistance) || maxDistance <= 0f)
            {
                return 0;
            }

            if (float.IsNaN(maxHalfAngleDeg) || float.IsInfinity(maxHalfAngleDeg) || maxHalfAngleDeg < 0f)
            {
                return 0;
            }

            if (!IsFinite(entityEyePos))
            {
                return 0;
            }

            float clampedHalfAngleDeg = Mathf.Min(maxHalfAngleDeg, 180f);
            float minDot = Mathf.Cos(clampedHalfAngleDeg * Mathf.Deg2Rad);
            float maxDistSqr = maxDistance * maxDistance;
            int count = 0;

            for (int i = 0; i < beams.Count; i++)
            {
                BeamSample sample = beams[i];
                if (!sample.TorchOn || !IsFinite(sample.Origin) || !IsFinite(sample.Forward))
                {
                    continue;
                }

                Vector3 toEntity = entityEyePos - sample.Origin;
                float distSqr = toEntity.sqrMagnitude;
                if (float.IsNaN(distSqr) || float.IsInfinity(distSqr) || distSqr <= MinValidSqrLen || distSqr > maxDistSqr)
                {
                    continue;
                }

                float fwdSqr = sample.Forward.sqrMagnitude;
                if (float.IsNaN(fwdSqr) || float.IsInfinity(fwdSqr) || fwdSqr <= MinValidSqrLen)
                {
                    continue;
                }

                Vector3 dirToEntity = toEntity / Mathf.Sqrt(distSqr);
                Vector3 fwdNorm = sample.Forward / Mathf.Sqrt(fwdSqr);
                float dot = Vector3.Dot(fwdNorm, dirToEntity);

                if (dot >= minDot)
                {
                    count++;
                }
            }

            return count;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }
    }
}
