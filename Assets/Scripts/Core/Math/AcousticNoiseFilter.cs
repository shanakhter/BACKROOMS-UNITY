using UnityEngine;

namespace Backrooms.Core.Math
{
    public sealed class AcousticNoiseFilter
    {
        public float NoiseFloorGate { get; set; }
        public float AttackRatePerSec { get; set; }
        public float ReleaseRatePerSec { get; set; }
        public float NetworkReportIntervalSec { get; set; }

        public float SmoothedLevel01 { get; private set; }
        private float _reportTimer;
        private float _lastReportedValue;

        public AcousticNoiseFilter(
            float noiseFloorGate = 0.14f,
            float attackRatePerSec = 8.0f,
            float releaseRatePerSec = 2.5f,
            float networkReportIntervalSec = 0.15f)
        {
            NoiseFloorGate = Mathf.Clamp01(noiseFloorGate);
            AttackRatePerSec = Mathf.Max(0.5f, attackRatePerSec);
            ReleaseRatePerSec = Mathf.Max(0.2f, releaseRatePerSec);
            NetworkReportIntervalSec = Mathf.Max(0.05f, networkReportIntervalSec);
        }

        public bool Sample(float rawEnergy01, bool isRadioTransmitting, float deltaTime, out float reportLevel01)
        {
            float clampedRaw = float.IsNaN(rawEnergy01) || float.IsInfinity(rawEnergy01)
                ? 0f
                : Mathf.Clamp01(rawEnergy01);

            float gated = clampedRaw <= NoiseFloorGate
                ? 0f
                : (clampedRaw - NoiseFloorGate) / Mathf.Max(0.001f, 1f - NoiseFloorGate);

            if (isRadioTransmitting)
            {
                gated = Mathf.Clamp01(Mathf.Max(gated, 0.35f));
            }

            float rate = gated > SmoothedLevel01 ? AttackRatePerSec : ReleaseRatePerSec;
            SmoothedLevel01 = Mathf.MoveTowards(SmoothedLevel01, gated, rate * Mathf.Max(0f, deltaTime));

            _reportTimer += Mathf.Max(0f, deltaTime);
            bool significantDelta = Mathf.Abs(SmoothedLevel01 - _lastReportedValue) >= 0.04f;

            if (_reportTimer >= NetworkReportIntervalSec && (significantDelta || SmoothedLevel01 > 0.01f))
            {
                _reportTimer = 0f;
                _lastReportedValue = SmoothedLevel01;
                reportLevel01 = SmoothedLevel01;
                return true;
            }

            reportLevel01 = _lastReportedValue;
            return false;
        }

        public void Reset()
        {
            SmoothedLevel01 = 0f;
            _reportTimer = 0f;
            _lastReportedValue = 0f;
        }
    }
}
