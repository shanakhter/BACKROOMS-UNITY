using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Clean-room URP 17 auto-focus hunting effect modeled on verified Backrooms: Liminality
    /// CameraDepthFocus specs. Disabled on A71_Balanced so Bokeh DoF never stalls Adreno 618.
    /// </summary>
    public sealed class CameraDepthFocusHunt : MonoBehaviour
    {
        [Header("Verified CameraDepthFocus Defaults")]
        public float delay = 7f;
        public float effectDuration = 2f;
        public float fadeDuration = 0.45f;
        public float nearFocus = 1.63f;
        public float farFocus = 6.79f;
        public float minChangeTime = 0.15f;
        public float maxChangeTime = 0.45f;
        public float focusSmoothTime = 0.12f;
        public float huntAperture = 1f;
        public float huntFocalLength = 80f;

        [Header("State")]
        public bool autoTriggerOnStart = true;

        public bool IsHunting { get; private set; }

        private Volume _volume;
        private DepthOfField _dof;
        private Action _onVolumeDirty;
        private bool _allowed = false;

        private bool _delayPending;
        private float _delayRemaining;
        private float _elapsed;
        private float _nextFlipTimer;
        private bool _goFar;
        private float _currentFocus;
        private float _targetFocus;
        private float _focusVel;
        private Func<bool> _isYieldedToZoom;

        public void Initialize(Volume runtimeVolume, Action onVolumeDirty, Func<bool> isYieldedToZoom = null)
        {
            _volume = runtimeVolume;
            _onVolumeDirty = onVolumeDirty;
            _isYieldedToZoom = isYieldedToZoom;

            if (_volume != null && _volume.profile != null)
            {
                if (!_volume.profile.TryGet(out _dof))
                {
                    _dof = _volume.profile.Add<DepthOfField>(overrides: false);
                }
                _dof.active = false;
            }

            if (autoTriggerOnStart && _allowed)
            {
                ScheduleHunt(delay);
            }
        }

        public void SetAllowed(bool allowed)
        {
            _allowed = allowed;
            if (!allowed)
            {
                StopHunt();
            }
            else if (autoTriggerOnStart && !IsHunting && !_delayPending)
            {
                ScheduleHunt(delay);
            }
        }

        public void ScheduleHunt(float waitSeconds)
        {
            if (!_allowed) return;
            _delayPending = true;
            _delayRemaining = Mathf.Max(0f, waitSeconds);
            IsHunting = false;
        }

        public void TriggerNow()
        {
            if (!_allowed || _dof == null) return;
            if (_isYieldedToZoom != null && _isYieldedToZoom()) return;

            _delayPending = false;
            IsHunting = true;
            _elapsed = 0f;
            _currentFocus = UnityEngine.Random.Range(nearFocus, farFocus);
            _goFar = _currentFocus < (nearFocus + farFocus) * 0.5f;
            _targetFocus = _goFar ? farFocus : nearFocus;
            _focusVel = 0f;
            _nextFlipTimer = UnityEngine.Random.Range(minChangeTime, maxChangeTime);

            _dof.active = true;
            _dof.mode.overrideState = true;
            _dof.mode.value = DepthOfFieldMode.Bokeh;
            _dof.focusDistance.overrideState = true;
            _dof.aperture.overrideState = true;
            _dof.focalLength.overrideState = true;
            _dof.focusDistance.value = _currentFocus;
            _dof.aperture.value = huntAperture;
            _dof.focalLength.value = huntFocalLength;
            _onVolumeDirty?.Invoke();
        }

        public void StopHunt()
        {
            _delayPending = false;
            if (!IsHunting) return;
            IsHunting = false;
            if (_dof != null && (_isYieldedToZoom == null || !_isYieldedToZoom()))
            {
                _dof.active = false;
                _dof.mode.value = DepthOfFieldMode.Off;
                _onVolumeDirty?.Invoke();
            }
        }

        private void OnDisable()
        {
            StopHunt();
        }

        private void Update()
        {
            if (!_allowed) return;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (_delayPending)
            {
                _delayRemaining -= dt;
                if (_delayRemaining <= 0f)
                {
                    TriggerNow();
                }
                return;
            }

            if (!IsHunting || _dof == null) return;
            if (_isYieldedToZoom != null && _isYieldedToZoom())
            {
                IsHunting = false;
                return;
            }

            _elapsed += dt;
            if (_elapsed >= effectDuration)
            {
                StopHunt();
                return;
            }

            _nextFlipTimer -= dt;
            if (_nextFlipTimer <= 0f)
            {
                _goFar = !_goFar;
                float mid = (nearFocus + farFocus) * 0.5f;
                _targetFocus = _goFar
                    ? UnityEngine.Random.Range(mid, farFocus)
                    : UnityEngine.Random.Range(nearFocus, mid);
                _nextFlipTimer = UnityEngine.Random.Range(minChangeTime, maxChangeTime);
            }

            _currentFocus = Mathf.SmoothDamp(_currentFocus, _targetFocus, ref _focusVel, Mathf.Max(0.01f, focusSmoothTime), Mathf.Infinity, dt);

            float fadeLen = Mathf.Min(fadeDuration, effectDuration * 0.5f);
            float env = 1f;
            if (fadeLen > 0.001f)
            {
                if (_elapsed < fadeLen)
                {
                    float u = Mathf.Clamp01(_elapsed / fadeLen);
                    env = u * u * (3f - 2f * u);
                }
                else if (_elapsed > effectDuration - fadeLen)
                {
                    float u = Mathf.Clamp01((effectDuration - _elapsed) / fadeLen);
                    env = u * u * (3f - 2f * u);
                }
            }

            _dof.focusDistance.value = _currentFocus;
            _dof.aperture.value = Mathf.Lerp(16f, huntAperture, env);
            _dof.focalLength.value = Mathf.Lerp(32f, huntFocalLength, env);
            _onVolumeDirty?.Invoke();
        }
    }
}
