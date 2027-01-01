using UnityEngine;

namespace Backrooms.Core.Math
{
    public static class AnomalyCandidateEvaluator
    {
        private const float MinValidSqrLen = 1e-8f;

        public static bool CanTriggerAnomaly(bool allowAnomalies, float threat01, float cooldownRemaining)
        {
            if (!allowAnomalies)
            {
                return false;
            }

            if (float.IsNaN(threat01) || float.IsInfinity(threat01) || threat01 >= 0.65f)
            {
                return false;
            }

            if (float.IsNaN(cooldownRemaining) || float.IsInfinity(cooldownRemaining) || cooldownRemaining > 0f)
            {
                return false;
            }

            return true;
        }

        public static bool IsBehindObserver(
            Vector3 observerPos,
            Vector3 observerForwardXZ,
            Vector3 candidatePos,
            float minDist,
            float maxDist,
            float maxDot = -0.50f)
        {
            if (float.IsNaN(maxDot) || float.IsInfinity(maxDot))
            {
                return false;
            }

            if (!TryComputeFlatDot(observerPos, observerForwardXZ, candidatePos, minDist, maxDist, out float dot))
            {
                return false;
            }

            return dot <= maxDot;
        }

        public static bool IsAheadInJunctionRange(
            Vector3 observerPos,
            Vector3 observerForwardXZ,
            Vector3 candidatePos,
            float minDist,
            float maxDist,
            float minDot = 0.45f)
        {
            if (float.IsNaN(minDot) || float.IsInfinity(minDot))
            {
                return false;
            }

            if (!TryComputeFlatDot(observerPos, observerForwardXZ, candidatePos, minDist, maxDist, out float dot))
            {
                return false;
            }

            return dot >= minDot;
        }

        private static bool TryComputeFlatDot(
            Vector3 observerPos,
            Vector3 observerForwardXZ,
            Vector3 candidatePos,
            float minDist,
            float maxDist,
            out float dot)
        {
            dot = 0f;

            if (!IsFinite(observerPos) || !IsFinite(observerForwardXZ) || !IsFinite(candidatePos))
            {
                return false;
            }

            if (float.IsNaN(minDist) || float.IsInfinity(minDist) || float.IsNaN(maxDist) || float.IsInfinity(maxDist))
            {
                return false;
            }

            float clampedMin = Mathf.Max(0f, minDist);
            if (maxDist < clampedMin || maxDist <= 0f)
            {
                return false;
            }

            float fwdX = observerForwardXZ.x;
            float fwdZ = observerForwardXZ.z;
            float fwdSqr = fwdX * fwdX + fwdZ * fwdZ;
            if (float.IsNaN(fwdSqr) || float.IsInfinity(fwdSqr) || fwdSqr <= MinValidSqrLen)
            {
                return false;
            }

            float invFwdLen = 1f / Mathf.Sqrt(fwdSqr);
            fwdX *= invFwdLen;
            fwdZ *= invFwdLen;

            float dx = candidatePos.x - observerPos.x;
            float dz = candidatePos.z - observerPos.z;
            float distSqr = dx * dx + dz * dz;
            if (float.IsNaN(distSqr) || float.IsInfinity(distSqr) || distSqr <= MinValidSqrLen)
            {
                return false;
            }

            float dist = Mathf.Sqrt(distSqr);
            if (dist < clampedMin || dist > maxDist)
            {
                return false;
            }

            float invDist = 1f / dist;
            dot = fwdX * (dx * invDist) + fwdZ * (dz * invDist);
            return true;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }
    }
}
