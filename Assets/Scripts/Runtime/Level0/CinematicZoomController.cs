using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Clean-room URP 17 double-tap-and-hold cinematic camcorder zoom modeled on verified
    /// Backrooms: Liminality DoubleTapHoldCinematicZoomPP specs.
    /// Syncs dynamically to the Settings FOV slider (default 70 deg, range 64-75 deg),
    /// skips touches over HUD elements, and gates Bokeh DoF off on A71_Balanced.
    /// </summary>
    public sealed class CinematicZoomController : MonoBehaviour
    {
        [Header("Input")]
        public float doubleTapTime = 0.25f;
        public bool leftSideEnabled = true;
        public bool rightSideEnabled = true;
        public bool ignoreTouchesOverUI = true;

        [Header("Optics (Locked Default FOV = 70 deg)")]
        public float normalFov = 70f;
        public float zoomFov = 30f;
        public float zoomDuration = 0.8f;
        public float returnDuration = 1.0f;

        [Header("Depth of Field (High/Ultra Only)")]
        public bool useDepthOfField = true;
        public float normalFocusDistance = 3.5f;
        public float normalAperture = 5.6f;
        public float normalFocalLength = 50f;
        public float zoomStartFocusDistance = 0.7f;
        public float zoomStartAperture = 1.0f;
        public float zoomEndFocusDistance = 8.0f;
        public float zoomEndAperture = 4.5f;
        public float zoomFocalLength = 85f;
        public float focusRecoverStart = 0.8f;

        [Header("Optional Audio")]
        public AudioSource zoomInAudioSource;
        public AudioSource zoomOutAudioSource;
        public float zoomSoundStartVolume = 1.0f;
        public float soundFadeOutStartNormalized = 0.65f;

        public bool IsZoomingOrHolding => _isHoldingZoom || _zoomProgress > 0.001f;
        public float ZoomProgress => _zoomProgress;

        private Camera _cam;
        private Volume _volume;
        private DepthOfField _dof;
        private Action _onVolumeDirty;
        private Func<Vector2, bool> _isGuiPointBlocked;
        private Func<bool> _isFocusHuntActive;

        private bool _dofAllowed;
        private bool _isHoldingZoom;
        private int _holdFingerId = -1;
        private float _lastTapTime = -10f;
        private Vector2 _lastTapPos;
        private int _lastTapSide = -1;
        private float _zoomProgress;
        private bool _wasHolding;

        public void Initialize(
            Camera targetCamera,
            Volume runtimeVolume,
            Action onVolumeDirty,
            Func<Vector2, bool> isGuiPointBlocked,
            Func<bool> isFocusHuntActive = null)
        {
            _cam = targetCamera;
            _volume = runtimeVolume;
            _onVolumeDirty = onVolumeDirty;
            _isGuiPointBlocked = isGuiPointBlocked;
            _isFocusHuntActive = isFocusHuntActive;

            if (_volume != null && _volume.profile != null)
            {
                if (!_volume.profile.TryGet(out _dof))
                {
                    _dof = _volume.profile.Add<DepthOfField>(overrides: false);
                }
                _dof.active = false;
            }

            if (_cam != null)
            {
                _cam.fieldOfView = normalFov;
            }
        }

        public void SetBaseFov(float fov)
        {
            normalFov = Mathf.Clamp(fov, 64f, 75f);
            if (_cam != null && _zoomProgress <= 0.001f)
            {
                _cam.fieldOfView = normalFov;
            }
        }

        public void SetDepthOfFieldAllowed(bool allowed)
        {
            _dofAllowed = allowed;
            if (!allowed && _dof != null && (_isFocusHuntActive == null || !_isFocusHuntActive()))
            {
                _dof.active = false;
                _dof.mode.value = DepthOfFieldMode.Off;
                _onVolumeDirty?.Invoke();
            }
        }

        private void Update()
        {
            if (_cam == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            HandleTouchInput();

#if UNITY_EDITOR || UNITY_STANDALONE
            bool desktopHold = UnityEngine.Input.GetKey(KeyCode.Z) || UnityEngine.Input.GetMouseButton(1);
            if (desktopHold)
            {
                _isHoldingZoom = true;
            }
            else if (_holdFingerId == -1)
            {
                _isHoldingZoom = false;
            }
#endif

            UpdateZoomState(dt);
        }

        private void HandleTouchInput()
        {
            if (UnityEngine.Input.touchCount == 0)
            {
                _holdFingerId = -1;
                _isHoldingZoom = false;
                return;
            }

            float midX = Screen.width * 0.5f;
            float maxDriftPx = Mathf.Max(56f, Screen.height * 0.08f);

            for (int i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                Touch t = UnityEngine.Input.GetTouch(i);
                Vector2 guiPos = new Vector2(t.position.x, Screen.height - t.position.y);

                if (t.phase == TouchPhase.Began)
                {
                    if (ignoreTouchesOverUI && _isGuiPointBlocked != null && _isGuiPointBlocked(guiPos))
                    {
                        continue;
                    }

                    int side = t.position.x < midX ? 0 : 1;
                    bool sideAllowed = (side == 0 && leftSideEnabled) || (side == 1 && rightSideEnabled);
                    if (!sideAllowed) continue;

                    float now = Time.unscaledTime;
                    if (_holdFingerId == -1
                        && side == _lastTapSide
                        && (now - _lastTapTime) <= doubleTapTime
                        && Vector2.Distance(t.position, _lastTapPos) <= maxDriftPx)
                    {
                        _holdFingerId = t.fingerId;
                        _isHoldingZoom = true;
                        _lastTapTime = -10f;
                    }
                    else
                    {
                        _lastTapTime = now;
                        _lastTapPos = t.position;
                        _lastTapSide = side;
                    }
                }
                else if (t.fingerId == _holdFingerId && (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled))
                {
                    _holdFingerId = -1;
                    _isHoldingZoom = false;
                }
            }
        }

        private void UpdateZoomState(float dt)
        {
            if (_isHoldingZoom && !_wasHolding)
            {
                if (zoomOutAudioSource != null) zoomOutAudioSource.Stop();
                if (zoomInAudioSource != null)
                {
                    zoomInAudioSource.volume = zoomSoundStartVolume;
                    zoomInAudioSource.Play();
                }
            }
            else if (!_isHoldingZoom && _wasHolding)
            {
                if (zoomInAudioSource != null) zoomInAudioSource.Stop();
                if (zoomOutAudioSource != null)
                {
                    zoomOutAudioSource.volume = zoomSoundStartVolume;
                    zoomOutAudioSource.Play();
                }
            }
            _wasHolding = _isHoldingZoom;

            float prev = _zoomProgress;
            if (_isHoldingZoom)
            {
                _zoomProgress = Mathf.MoveTowards(_zoomProgress, 1f, dt / Mathf.Max(0.05f, zoomDuration));
                if (zoomInAudioSource != null && zoomInAudioSource.isPlaying)
                {
                    zoomInAudioSource.volume = zoomSoundStartVolume * EvaluateTailFade(_zoomProgress);
                }
            }
            else
            {
                _zoomProgress = Mathf.MoveTowards(_zoomProgress, 0f, dt / Mathf.Max(0.05f, returnDuration));
                if (zoomOutAudioSource != null && zoomOutAudioSource.isPlaying)
                {
                    zoomOutAudioSource.volume = zoomSoundStartVolume * EvaluateTailFade(1f - _zoomProgress);
                }
            }

            if (Mathf.Abs(_zoomProgress - prev) > 0.0001f || _zoomProgress > 0.001f)
            {
                ApplyStateInstant(_zoomProgress);
            }
            else if (prev > 0.001f && _zoomProgress <= 0.001f)
            {
                ApplyStateInstant(0f);
            }
        }

        private void ApplyStateInstant(float rawProgress)
        {
            float eased = EaseInOutCinematic(rawProgress);
            _cam.fieldOfView = Mathf.Lerp(normalFov, zoomFov, eased);

            if (!useDepthOfField || !_dofAllowed || _dof == null) return;

            if (rawProgress <= 0.001f)
            {
                if (_isFocusHuntActive == null || !_isFocusHuntActive())
                {
                    _dof.active = false;
                    _dof.mode.value = DepthOfFieldMode.Off;
                    _onVolumeDirty?.Invoke();
                }
                return;
            }

            float recoverStart = Mathf.Clamp(focusRecoverStart, 0.05f, 0.95f);
            float focusDist;
            float aperture;
            if (eased < recoverStart)
            {
                float u = eased / recoverStart;
                focusDist = Mathf.Lerp(normalFocusDistance, zoomStartFocusDistance, u);
                aperture = Mathf.Lerp(normalAperture, zoomStartAperture, u);
            }
            else
            {
                float u = (eased - recoverStart) / Mathf.Max(0.001f, 1f - recoverStart);
                focusDist = Mathf.Lerp(zoomStartFocusDistance, zoomEndFocusDistance, u);
                aperture = Mathf.Lerp(zoomStartAperture, zoomEndAperture, u);
            }

            _dof.active = true;
            _dof.mode.overrideState = true;
            _dof.mode.value = DepthOfFieldMode.Bokeh;
            _dof.focusDistance.overrideState = true;
            _dof.aperture.overrideState = true;
            _dof.focalLength.overrideState = true;
            _dof.focusDistance.value = focusDist;
            _dof.aperture.value = aperture;
            _dof.focalLength.value = Mathf.Lerp(normalFocalLength, zoomFocalLength, eased);
            _onVolumeDirty?.Invoke();
        }

        private static float EaseInOutCinematic(float t)
        {
            float c = Mathf.Clamp01(t);
            return c * c * (3f - 2f * c);
        }

        private float EvaluateTailFade(float progress)
        {
            if (progress <= soundFadeOutStartNormalized) return 1f;
            float denom = Mathf.Max(0.0001f, 1f - soundFadeOutStartNormalized);
            return Mathf.Clamp01(1f - (progress - soundFadeOutStartNormalized) / denom);
        }
    }
}
