using EasyBackrooms;
using UnityEngine;

namespace Backrooms.Runtime.World.A24
{
    /// <summary>
    /// Wraps EasyBackrooms' RandomFlicker with live 6-band rolling BLACKOUT wave dimming
    /// and Wave 5 lone-exit-light isolation so PanelLightManager needs zero edits.
    /// </summary>
    public sealed class UnlistedBlackoutFlicker : FlickerPattern
    {
        public FlickerPattern baseFlicker;
        public float minWorldZ;
        public float maxWorldZ = 168f;
        public float loneOnlyMode;
        public Vector3 loneExitPos;
        public bool reduceFlicker;

        private readonly float[] _bands = { 1f, 1f, 1f, 1f, 1f, 1f };

        public void SetBandValues(float[] bandValues, float loneMode, Vector3 exitPos)
        {
            if (bandValues != null)
            {
                for (int i = 0; i < 6 && i < bandValues.Length; i++)
                    _bands[i] = Mathf.Clamp01(bandValues[i]);
            }
            loneOnlyMode = Mathf.Clamp01(loneMode);
            loneExitPos = exitPos;
        }

        public override float Evaluate(Vector3 position, float time)
        {
            float baseLevel = 1f;
            if (!reduceFlicker && baseFlicker != null)
                baseLevel = baseFlicker.Evaluate(position, time);

            if (loneOnlyMode > 0.5f)
            {
                float dx = position.x - loneExitPos.x;
                float dz = position.z - loneExitPos.z;
                bool isExitLight = (dx * dx + dz * dz) <= 16.0f;
                return isExitLight ? (reduceFlicker ? 1.0f : Mathf.Max(0.45f, baseLevel)) : 0f;
            }

            float span = Mathf.Max(1f, maxWorldZ - minWorldZ);
            float z01 = Mathf.Clamp01((position.z - minWorldZ) / span);
            float rowF = Mathf.Clamp(z01 * 6f - 0.5f, 0f, 5f);
            int r0 = Mathf.FloorToInt(rowF);
            int r1 = Mathf.Min(r0 + 1, 5);
            float t = rowF - r0;
            float bandMask = Mathf.Lerp(_bands[r0], _bands[r1], t);

            return baseLevel * bandMask;
        }
    }
}
