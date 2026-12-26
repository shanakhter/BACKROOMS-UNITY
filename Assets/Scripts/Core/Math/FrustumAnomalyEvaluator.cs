using UnityEngine;

namespace Backrooms.Core.Math
{
    public struct ObserverView
    {
        public Vector3 Position;
        public Vector3 Forward;
        public float HalfFovRadians;
        public float MaxWatchDistance;
    }

    public static class FrustumAnomalyEvaluator
    {
        public const float MinSafePlayerDistanceMeters = 3.2f;

        public static bool IsSafeToSwapPure(
            Vector3 nodeCenter,
            float nodeBoundingRadius,
            ObserverView[] observers,
            float timeSinceLastSwapSec,
            float cooldownSec)
        {
            if (timeSinceLastSwapSec < cooldownSec)
            {
                return false;
            }

            if (observers == null || observers.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < observers.Length; i++)
            {
                ObserverView obs = observers[i];
                Vector3 toNode = nodeCenter - obs.Position;
                float dist = toNode.magnitude;

                if (dist < (MinSafePlayerDistanceMeters + nodeBoundingRadius))
                {
                    return false;
                }

                if (dist > obs.MaxWatchDistance + nodeBoundingRadius)
                {
                    continue;
                }

                Vector3 dir = toNode / dist;
                Vector3 fwd = obs.Forward.sqrMagnitude > 0.0001f ? obs.Forward.normalized : Vector3.forward;

                float angularRadius = Mathf.Asin(Mathf.Clamp01(nodeBoundingRadius / dist));
                float maxAllowedAngle = obs.HalfFovRadians + angularRadius + 0.12f;
                float dot = Vector3.Dot(fwd, dir);
                float angle = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f));

                if (angle <= maxAllowedAngle)
                {
                    return false;
                }
            }

            return true;
        }

        public static bool IsSafeToSwapCameras(
            Bounds nodeBounds,
            Camera[] cameras,
            float timeSinceLastSwapSec,
            float cooldownSec)
        {
            if (timeSinceLastSwapSec < cooldownSec || cameras == null || cameras.Length == 0)
            {
                return false;
            }

            float radius = nodeBounds.extents.magnitude;
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera cam = cameras[i];
                if (cam == null || !cam.enabled) continue;

                float dist = Vector3.Distance(cam.transform.position, nodeBounds.center);
                if (dist < (MinSafePlayerDistanceMeters + radius))
                {
                    return false;
                }

                Plane[] planes = GeometryUtility.CalculateFrustumPlanes(cam);
                if (GeometryUtility.TestPlanesAABB(planes, nodeBounds))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
