using System;
using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// T-104 clean-room double-tap-and-hold cinematic FOV zoom (DoubleTapHoldCinematicZoomPP).
    /// DepthOfField is intentionally stripped so URP 17 never spawns a DepthNormals prepass on A71.
    /// Syncs live to the 64-75 deg FOV slider (locked default 70 deg) and ignores HUD touches.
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

        [Header("Optional Audio")]
        public AudioSource zoomInAudioSource;
        public AudioSource zoomOutAudioSource;
        public float zoomSoundStartVolume = 1.0f;
        public float soundFadeOutStartNormalized = 0.65f;

        public bool IsZoomingOrHolding => _isHoldingZoom || _zoomProgress > 0.001f;

        private Camera _cam;
        private Func<Vector2, bool> _isGuiPointBlocked;
        private bool _isHoldingZoom;
        private int _holdFingerId = -1;
        private float _lastTapTime = -10f;
        private Vector2 _lastTapPos;
        private int _lastTapSide = -1;
        private float _zoomProgress;
        private bool _wasHolding;

        public void Initialize(Camera targetCamera, Func<Vector2, bool> isGuiPointBlocked)
        {
            _cam = targetCamera;
            _isGuiPointBlocked = isGuiPointBlocked;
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

        public void ResetZoomImmediate()
        {
            _isHoldingZoom = false;
            _holdFingerId = -1;
            _lastTapTime = -10f;
            _lastTapSide = -1;
            _zoomProgress = 0f;
            _wasHolding = false;
            if (zoomInAudioSource != null) zoomInAudioSource.Stop();
            if (zoomOutAudioSource != null) zoomOutAudioSource.Stop();
            if (_cam != null)
            {
                _cam.fieldOfView = normalFov;
            }
        }

        private void Update()
        {
            if (_cam == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            HandleTouchInput();

#if UNITY_EDITOR || UNITY_STANDALONE
            bool desktopHold = UnityEngine.Input.GetKey(KeyCode.Z) || UnityEngine.Input.GetMouseButton(1);
            if (desktopHold) _isHoldingZoom = true;
            else if (_holdFingerId == -1) _isHoldingZoom = false;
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

            if (Mathf.Abs(_zoomProgress - prev) > 0.0001f || _zoomProgress > 0.001f || prev > 0.001f)
            {
                float c = Mathf.Clamp01(_zoomProgress);
                float eased = c * c * (3f - 2f * c);
                _cam.fieldOfView = Mathf.Lerp(normalFov, zoomFov, eased);
            }
        }

        private float EvaluateTailFade(float progress)
        {
            if (progress <= soundFadeOutStartNormalized) return 1f;
            float denom = Mathf.Max(0.0001f, 1f - soundFadeOutStartNormalized);
            return Mathf.Clamp01(1f - (progress - soundFadeOutStartNormalized) / denom);
        }
    }
}
