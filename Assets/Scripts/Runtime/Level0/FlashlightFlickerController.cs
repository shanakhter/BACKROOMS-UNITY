using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Clean-room allocation-free flashlight flicker and optional range-burst anomaly controller
    /// modeled on verified Backrooms: Liminality FlashlightRandomFlicker and FlashlightZoneToggle specs.
    /// Outputs modulators without mutating the player's own FlashlightRig.IsOn state.
    /// </summary>
    public sealed class FlashlightFlickerController : MonoBehaviour
    {
        [Header("Verified Fail / Flicker Specs (Accessibility Capped <= 3 Hz)")]
        public bool flickerActive = false;
        public bool reduceFlicker = false;
        public Vector2 timeBetweenFails = new Vector2(6f, 18f);
        public Vector2 offDuration = new Vector2(0.35f, 0.80f);
        public int flickerCountMin = 2;
        public int flickerCountMax = 5;
        public Vector2 flickerInterval = new Vector2(0.34f, 0.55f); // Hard >= 0.34s (~2.9 Hz max flash rate!)
        public Vector2 flickerIntensityMultiplier = new Vector2(0.25f, 0.72f);

        [Header("Optional Range-Burst Mode (FlashlightZoneToggle)")]
        public bool enableRangeBursts = false;
        public float maxRange = 30f;
        public Vector2 timeBetweenRangeBursts = new Vector2(5f, 8f);
        public Vector2 maxRangeHoldTime = new Vector2(0.7f, 1.5f);
        public Vector2Int rangeFlickerCount = new Vector2Int(4, 10);
        public Vector2 rangeFlickerInterval = new Vector2(0.02f, 0.06f);

        public float IntensityMultiplier { get; private set; } = 1f;
        public float RangeOverride { get; private set; } = -1f;
        public bool ForceOff { get; private set; } = false;

        private enum FailPhase { Waiting, ForcedOff, Flickering }
        private enum RangePhase { Waiting, HoldMax, Flickering }

        private FlashlightRig _rig;
        private FailPhase _failPhase = FailPhase.Waiting;
        private float _failTimer;
        private int _failFlickersLeft;

        private RangePhase _rangePhase = RangePhase.Waiting;
        private float _rangeTimer;
        private int _rangeFlickersLeft;
        private bool _rangeFlickerHigh;

        public void Initialize(FlashlightRig rig)
        {
            _rig = rig;
            ResetFailLoop();
            ResetRangeLoop();
        }

        public void SetFlickerActive(bool active)
        {
            flickerActive = active;
            if (!active)
            {
                IntensityMultiplier = 1f;
                ForceOff = false;
                _failPhase = FailPhase.Waiting;
                if (!enableRangeBursts)
                {
                    RangeOverride = -1f;
                }
                PushModulators();
            }
            else
            {
                ResetFailLoop();
            }
        }

        public void SetRangeBurstsEnabled(bool enabled)
        {
            enableRangeBursts = enabled;
            if (!enabled)
            {
                RangeOverride = -1f;
                _rangePhase = RangePhase.Waiting;
                PushModulators();
            }
            else
            {
                ResetRangeLoop();
            }
        }

        private void ResetFailLoop()
        {
            _failPhase = FailPhase.Waiting;
            _failTimer = UnityEngine.Random.Range(timeBetweenFails.x, timeBetweenFails.y);
            IntensityMultiplier = 1f;
            ForceOff = false;
        }

        private void ResetRangeLoop()
        {
            _rangePhase = RangePhase.Waiting;
            _rangeTimer = UnityEngine.Random.Range(timeBetweenRangeBursts.x, timeBetweenRangeBursts.y);
            RangeOverride = -1f;
        }

        public void SetReduceFlicker(bool enabled)
        {
            reduceFlicker = enabled;
            if (enabled)
            {
                IntensityMultiplier = 1f;
                ForceOff = false;
                RangeOverride = -1f;
                _failPhase = FailPhase.Waiting;
                _rangePhase = RangePhase.Waiting;
                PushModulators();
            }
        }

        private void Update()
        {
            if (_rig == null || !_rig.IsOn || reduceFlicker)
            {
                bool hadMod = ForceOff || RangeOverride > 0f || Mathf.Abs(IntensityMultiplier - 1f) > 0.001f;
                IntensityMultiplier = 1f;
                RangeOverride = -1f;
                ForceOff = false;
                if (hadMod) PushModulators();
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            bool dirty = false;

            if (flickerActive)
            {
                StepFailLoop(dt);
                dirty = true;
            }

            if (enableRangeBursts)
            {
                StepRangeLoop(dt);
                dirty = true;
            }

            if (dirty)
            {
                PushModulators();
            }
        }

        private void StepFailLoop(float dt)
        {
            _failTimer -= dt;
            if (_failTimer > 0f) return;

            switch (_failPhase)
            {
                case FailPhase.Waiting:
                    ForceOff = true;
                    IntensityMultiplier = 0f;
                    _failPhase = FailPhase.ForcedOff;
                    _failTimer = UnityEngine.Random.Range(offDuration.x, offDuration.y);
                    break;

                case FailPhase.ForcedOff:
                    ForceOff = false;
                    _failFlickersLeft = UnityEngine.Random.Range(flickerCountMin, flickerCountMax + 1);
                    _failPhase = FailPhase.Flickering;
                    IntensityMultiplier = UnityEngine.Random.Range(flickerIntensityMultiplier.x, flickerIntensityMultiplier.y);
                    _failTimer = Mathf.Max(0.34f, UnityEngine.Random.Range(flickerInterval.x, flickerInterval.y));
                    break;

                case FailPhase.Flickering:
                    _failFlickersLeft--;
                    if (_failFlickersLeft <= 0)
                    {
                        ResetFailLoop();
                    }
                    else
                    {
                        IntensityMultiplier = UnityEngine.Random.Range(flickerIntensityMultiplier.x, flickerIntensityMultiplier.y);
                        _failTimer = Mathf.Max(0.34f, UnityEngine.Random.Range(flickerInterval.x, flickerInterval.y));
                    }
                    break;
            }
        }

        private void StepRangeLoop(float dt)
        {
            _rangeTimer -= dt;
            if (_rangeTimer > 0f) return;

            switch (_rangePhase)
            {
                case RangePhase.Waiting:
                    RangeOverride = maxRange;
                    _rangePhase = RangePhase.HoldMax;
                    _rangeTimer = UnityEngine.Random.Range(maxRangeHoldTime.x, maxRangeHoldTime.y);
                    break;

                case RangePhase.HoldMax:
                    _rangeFlickersLeft = UnityEngine.Random.Range(rangeFlickerCount.x, rangeFlickerCount.y + 1);
                    _rangeFlickerHigh = false;
                    _rangePhase = RangePhase.Flickering;
                    RangeOverride = -1f;
                    _rangeTimer = Mathf.Max(0.34f, UnityEngine.Random.Range(rangeFlickerInterval.x, rangeFlickerInterval.y));
                    break;

                case RangePhase.Flickering:
                    _rangeFlickersLeft--;
                    if (_rangeFlickersLeft <= 0)
                    {
                        ResetRangeLoop();
                    }
                    else
                    {
                        _rangeFlickerHigh = !_rangeFlickerHigh;
                        RangeOverride = _rangeFlickerHigh ? maxRange : -1f;
                        _rangeTimer = Mathf.Max(0.34f, UnityEngine.Random.Range(rangeFlickerInterval.x, rangeFlickerInterval.y));
                    }
                    break;
            }
        }

        private void PushModulators()
        {
            if (_rig != null)
            {
                _rig.SetFlickerModulators(IntensityMultiplier, RangeOverride, ForceOff);
            }
        }
    }
}
