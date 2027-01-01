using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// T-106 zero-GC runtime controller for single-pass URP 17 RenderGraph FullScreenPassRendererFeature
    /// (Hidden/Unlisted/VhsUber):
    /// - Zero idle mid-wall tracking line (tracking strictly for PAUSE, FFWD, Glitch Burst, Panic).
    /// - Turn-velocity directional Motion Blur (3-tap branch-guarded; 0 ms stationary/OFF).
    /// - Full-frame contrast-detect Autofocus Hunting pulse (4-tap branch-guarded).
    /// - Faint CCD vertical smear below bright fluorescent panels.
    /// - Fluorescent green Auto-WB shift that recovers slowly toward neutral + stress exposure pump.
    /// - Strict <= 3 Hz flicker accessibility cap honoring ReduceFlicker.
    /// </summary>
    public sealed class UnlistedVhsController : MonoBehaviour
    {
        public bool MasterEnabled { get; private set; } = true;
        public bool MotionBlurEnabled { get; private set; } = true;
        public bool ReduceFlickerEnabled { get; private set; } = false;
        public bool FastForwardActive => _ffwdTarget > 0.01f;

        private static readonly int IdGrainStrength = Shader.PropertyToID("_GrainStrength");
        private static readonly int IdScanlineStrength = Shader.PropertyToID("_ScanlineStrength");
        private static readonly int IdScanlineCount = Shader.PropertyToID("_ScanlineCount");
        private static readonly int IdGrayscale = Shader.PropertyToID("_Grayscale");
        private static readonly int IdChromaAmount = Shader.PropertyToID("_ChromaAmount");
        private static readonly int IdTrackingStrength = Shader.PropertyToID("_TrackingStrength");
        private static readonly int IdTrackingSpeed = Shader.PropertyToID("_TrackingSpeed");
        private static readonly int IdTearIntensity = Shader.PropertyToID("_TearIntensity");
        private static readonly int IdLineJitter = Shader.PropertyToID("_LineJitter");
        private static readonly int IdFfwdIntensity = Shader.PropertyToID("_FfwdIntensity");
        private static readonly int IdPauseMode = Shader.PropertyToID("_PauseMode");
        private static readonly int IdMotionBlurDir = Shader.PropertyToID("_MotionBlurDir");
        private static readonly int IdFocusBlurAmount = Shader.PropertyToID("_FocusBlurAmount");
        private static readonly int IdCcdSmearStrength = Shader.PropertyToID("_CcdSmearStrength");
        private static readonly int IdSmearThreshold = Shader.PropertyToID("_SmearThreshold");
        private static readonly int IdAwbTint = Shader.PropertyToID("_AwbTint");
        private static readonly int IdExposureGain = Shader.PropertyToID("_ExposureGain");
        private static readonly int IdVhsTime = Shader.PropertyToID("_VHSTime");
        private static readonly int IdPosterizeLevel = Shader.PropertyToID("_PosterizeLevel");
        private static readonly int IdFrostRectUV = Shader.PropertyToID("_FrostRectUV");
        private static readonly int IdFrostParams = Shader.PropertyToID("_FrostParams");

        private Material _uberMat;
        private UniversalRendererData[] _rendererDataAssets;
        private Vector4 _frostRectTarget;
        private Vector4 _frostParamsTarget;
        private bool _frostRequestedThisFrame;

        private float _panicLevel;
        private float _burstIntensity;
        private float _burstRemaining;
        private float _burstDuration = 1f;
        private float _ffwdIntensity;
        private float _ffwdTarget;
        private bool _pauseMode;
        private float _posterizeLevel = 255f;

        private float _baseChroma = 0.0007f;
        private float _baseGrain = 0.024f;
        private float _baseCcdSmear = 0.035f;

        private Vector2 _smoothedMotionBlurDir;
        private float _focusElapsed;
        private float _focusDuration;
        private float _focusPeak;
        private bool _focusActive;

        private float _awbCastAmount;
        private float _exposureTarget = 1.0f;
        private float _exposureCurrent = 1.0f;
        private float _stressPhase;
        private float _lastJitterSampleTime;
        private float _cachedJitterScalar;

        public void Initialize(Material uberMaterial, UniversalRendererData[] rendererDataAssets)
        {
            _uberMat = uberMaterial != null ? uberMaterial : Resources.Load<Material>("Materials/M_UnlistedVhsUber");
            _rendererDataAssets = rendererDataAssets;

            // Strictly guarantee FFWD OFF and zero idle tracking lines on boot
            _ffwdTarget = 0f;
            _ffwdIntensity = 0f;
            _burstIntensity = 0f;
            _burstRemaining = 0f;
            _panicLevel = 0f;
            _pauseMode = false;
            _focusActive = false;
            _awbCastAmount = 0f;
            _smoothedMotionBlurDir = Vector2.zero;

            if (_uberMat == null)
            {
                Debug.LogWarning("[UnlistedVhsController] M_UnlistedVhsUber missing from Resources/Materials.");
            }
            else
            {
                ApplyBaselineUniforms();
            }

            SetQualityTier(0);
            SetMasterEnabled(true);
        }

        private void ApplyBaselineUniforms()
        {
            _uberMat.SetFloat(IdGrainStrength, _baseGrain);
            _uberMat.SetFloat(IdScanlineStrength, 0.038f);
            _uberMat.SetFloat(IdScanlineCount, 360f);
            _uberMat.SetFloat(IdGrayscale, 0.06f);
            _uberMat.SetFloat(IdChromaAmount, _baseChroma);
            _uberMat.SetFloat(IdTrackingStrength, 0.0f);
            _uberMat.SetFloat(IdTrackingSpeed, 0.22f);
            _uberMat.SetFloat(IdTearIntensity, 0f);
            _uberMat.SetFloat(IdLineJitter, 0f);
            _uberMat.SetFloat(IdFfwdIntensity, 0f);
            _uberMat.SetFloat(IdPauseMode, 0f);
            _uberMat.SetVector(IdMotionBlurDir, Vector4.zero);
            _uberMat.SetFloat(IdFocusBlurAmount, 0f);
            _uberMat.SetFloat(IdCcdSmearStrength, _baseCcdSmear);
            _uberMat.SetFloat(IdSmearThreshold, 0.90f);
            _uberMat.SetColor(IdAwbTint, Color.white);
            _uberMat.SetFloat(IdExposureGain, 1.0f);
            _uberMat.SetFloat(IdPosterizeLevel, _posterizeLevel);
            _uberMat.SetVector(IdFrostRectUV, Vector4.zero);
            _uberMat.SetVector(IdFrostParams, Vector4.zero);
        }

        /// <summary>
        /// Sets a rounded frosted-glass blur region in OnGUI screen pixels (top-left origin).
        /// Call each frame an overlay is visible; automatically clears to 0 taps during gameplay!
        /// </summary>
        public void SetFrostPanel(Rect guiRect, float cornerRadiusPx, float darkTintAlpha, float blurStrength01)
        {
            float sw = Mathf.Max(1f, Screen.width);
            float sh = Mathf.Max(1f, Screen.height);
            float uMin = Mathf.Clamp01(guiRect.xMin / sw);
            float uMax = Mathf.Clamp01(guiRect.xMax / sw);
            float vMin = Mathf.Clamp01(1f - guiRect.yMax / sh);
            float vMax = Mathf.Clamp01(1f - guiRect.yMin / sh);
            _frostRectTarget = new Vector4(uMin, vMin, uMax, vMax);
            _frostParamsTarget = new Vector4(Mathf.Clamp(cornerRadiusPx / sh, 0f, 0.12f), Mathf.Clamp01(darkTintAlpha), Mathf.Clamp(blurStrength01, 0f, 2f), 1f);
            _frostRequestedThisFrame = true;
            if (_uberMat != null)
            {
                _uberMat.SetVector(IdFrostRectUV, _frostRectTarget);
                _uberMat.SetVector(IdFrostParams, _frostParamsTarget);
            }
        }

        public void ClearFrostPanel()
        {
            _frostRequestedThisFrame = false;
            _frostParamsTarget = Vector4.zero;
            if (_uberMat != null) _uberMat.SetVector(IdFrostParams, Vector4.zero);
        }

        public void SetMasterEnabled(bool enabled)
        {
            MasterEnabled = enabled;
            if (_rendererDataAssets != null)
            {
                for (int i = 0; i < _rendererDataAssets.Length; i++)
                {
                    UniversalRendererData rd = _rendererDataAssets[i];
                    if (rd == null) continue;
                    var feats = rd.rendererFeatures;
                    for (int f = 0; f < feats.Count; f++)
                    {
                        ScriptableRendererFeature feat = feats[f];
                        if (feat != null && feat.name.Contains("UnlistedVhs"))
                        {
                            feat.SetActive(enabled);
                        }
                    }
                }
            }
        }

        public void SetMotionBlurEnabled(bool enabled)
        {
            MotionBlurEnabled = enabled;
            if (!enabled)
            {
                _smoothedMotionBlurDir = Vector2.zero;
                if (_uberMat != null) _uberMat.SetVector(IdMotionBlurDir, Vector4.zero);
            }
        }

        public void SetReduceFlicker(bool enabled)
        {
            ReduceFlickerEnabled = enabled;
        }

        public void SetPauseMode(bool paused)
        {
            _pauseMode = paused;
            if (_uberMat != null) _uberMat.SetFloat(IdPauseMode, paused ? 1f : 0f);
        }

        public void SetQualityTier(int tierIndex)
        {
            if (tierIndex == 0)
            {
                _baseGrain = 0.024f;
                _baseChroma = 0.0007f;
                _baseCcdSmear = 0.035f;
                if (_uberMat != null) _uberMat.SetFloat(IdScanlineStrength, 0.038f);
            }
            else if (tierIndex == 1)
            {
                _baseGrain = 0.028f;
                _baseChroma = 0.0009f;
                _baseCcdSmear = 0.055f;
                if (_uberMat != null) _uberMat.SetFloat(IdScanlineStrength, 0.042f);
            }
            else
            {
                _baseGrain = 0.032f;
                _baseChroma = 0.0011f;
                _baseCcdSmear = 0.055f;
                if (_uberMat != null) _uberMat.SetFloat(IdScanlineStrength, 0.048f);
            }

            if (_uberMat != null)
            {
                _uberMat.SetFloat(IdGrainStrength, _baseGrain);
                _uberMat.SetFloat(IdChromaAmount, _baseChroma);
                _uberMat.SetFloat(IdCcdSmearStrength, _baseCcdSmear);
            }
        }

        public void SetTurnVelocity(float yawDegPerSec, float pitchDegPerSec, float dt)
        {
            if (!MotionBlurEnabled || _pauseMode)
            {
                _smoothedMotionBlurDir = Vector2.zero;
                return;
            }

            Vector2 target = new Vector2(yawDegPerSec * 0.000032f, -pitchDegPerSec * 0.000032f);
            float mag = target.magnitude;
            if (mag < 0.0008f)
            {
                target = Vector2.zero;
            }
            else if (mag > 0.012f)
            {
                target *= 0.012f / mag;
            }
            float alpha = 1f - Mathf.Exp(-14f * Mathf.Max(0.001f, dt));
            _smoothedMotionBlurDir = Vector2.Lerp(_smoothedMotionBlurDir, target, alpha);
            if (_smoothedMotionBlurDir.sqrMagnitude < 0.0000004f) _smoothedMotionBlurDir = Vector2.zero;
        }

        public void TriggerAutofocusHunt(float peak = 0.60f, float duration = 0.65f)
        {
            _focusPeak = Mathf.Clamp01(peak);
            _focusDuration = Mathf.Clamp(duration, 0.35f, 1.2f);
            _focusElapsed = 0f;
            _focusActive = true;
        }

        public void TriggerFluorescentWhiteBalanceShift(float amount = 1.0f)
        {
            _awbCastAmount = Mathf.Clamp01(amount);
        }

        public void SetStressExposureOffset(float gainTarget)
        {
            _exposureTarget = Mathf.Clamp(gainTarget, 0.90f, 1.08f);
        }

        public void SetPanicLevel(float panic01)
        {
            _panicLevel = Mathf.Clamp01(panic01);
        }

        public void SetPosterizeLevel(float levels)
        {
            _posterizeLevel = Mathf.Clamp(levels, 2f, 255f);
            if (_uberMat != null) _uberMat.SetFloat(IdPosterizeLevel, _posterizeLevel);
        }

        public void TriggerGlitchBurst(float intensity, float durationSeconds)
        {
            float capped = ReduceFlickerEnabled ? Mathf.Min(intensity, 0.35f) : intensity;
            _burstIntensity = Mathf.Clamp01(capped);
            _burstDuration = Mathf.Max(0.15f, durationSeconds);
            _burstRemaining = _burstDuration;
            TriggerAutofocusHunt(0.45f, 0.55f);
        }

        public void SetFastForwardActive(bool active, float targetIntensity = 0.7f)
        {
            _ffwdTarget = active ? Mathf.Clamp01(ReduceFlickerEnabled ? targetIntensity * 0.55f : targetIntensity) : 0f;
        }

        private void Update()
        {
            if (!MasterEnabled || _uberMat == null) return;

            float dt = Time.unscaledDeltaTime;
            float now = Time.unscaledTime;
            float vhsTime = now - Mathf.Floor(now / 128f) * 128f;
            _uberMat.SetFloat(IdVhsTime, vhsTime);
            _uberMat.SetFloat(IdPauseMode, _pauseMode ? 1f : 0f);

            // Autofocus hunting curve (0.0 -> peak -> 0.0)
            float focusAmt = 0f;
            if (_focusActive && !_pauseMode)
            {
                _focusElapsed += dt;
                float u = _focusElapsed / _focusDuration;
                if (u >= 1f)
                {
                    _focusActive = false;
                }
                else
                {
                    // Gentle double-rack pulse like real Hi8 contrast AF
                    focusAmt = Mathf.Sin(u * Mathf.PI) * (0.75f + 0.25f * Mathf.Cos(u * Mathf.PI * 2f)) * _focusPeak;
                }
            }
            _uberMat.SetFloat(IdFocusBlurAmount, focusAmt);
            _uberMat.SetVector(IdMotionBlurDir, new Vector4(_smoothedMotionBlurDir.x, _smoothedMotionBlurDir.y, 0f, 0f));

            // Slow fluorescent-green Auto-WB correction (~3.5 s recovery)
            if (_awbCastAmount > 0.001f)
            {
                _awbCastAmount = Mathf.MoveTowards(_awbCastAmount, 0f, dt * 0.28f);
            }
            Color awb = Color.Lerp(Color.white, new Color(0.97f, 1.015f, 0.975f, 1f), _awbCastAmount);
            _uberMat.SetColor(IdAwbTint, awb);

            // Gentle stress exposure pump (hard capped <= 3 Hz)
            _stressPhase += dt * 1.1f;
            float pump = (!ReduceFlickerEnabled && _panicLevel > 0.05f) ? Mathf.Sin(_stressPhase) * 0.04f * _panicLevel : 0f;
            _exposureCurrent = Mathf.Lerp(_exposureCurrent, _exposureTarget + pump, 1f - Mathf.Exp(-3.0f * dt));
            _uberMat.SetFloat(IdExposureGain, _exposureCurrent);

            float burstEnv = 0f;
            if (_burstRemaining > 0f && !_pauseMode)
            {
                _burstRemaining = Mathf.Max(0f, _burstRemaining - dt);
                burstEnv = (_burstRemaining / _burstDuration) * _burstIntensity;
            }

            float combinedPanic = Mathf.Clamp01(Mathf.Max(_panicLevel, burstEnv));

            float fadeRate = _ffwdTarget > _ffwdIntensity ? 10f : 12f;
            _ffwdIntensity = Mathf.MoveTowards(_ffwdIntensity, _pauseMode ? 0f : _ffwdTarget, fadeRate * dt);
            _uberMat.SetFloat(IdFfwdIntensity, _ffwdIntensity);

            // Rate-limit jitter updates to <= 3 Hz when ReduceFlicker is active (safe epilepsy guard)
            float activeTear = Mathf.Clamp01(Mathf.Max(combinedPanic, _ffwdIntensity * 0.75f));
            if (ReduceFlickerEnabled && (now - _lastJitterSampleTime) < 0.34f)
            {
                activeTear = _cachedJitterScalar;
            }
            else
            {
                _lastJitterSampleTime = now;
                _cachedJitterScalar = activeTear;
            }

            float chroma = Mathf.Lerp(_baseChroma, 0.0036f, activeTear);
            _uberMat.SetFloat(IdChromaAmount, chroma);
            _uberMat.SetFloat(IdGrainStrength, Mathf.Lerp(_baseGrain, 0.056f, activeTear));
            _uberMat.SetFloat(IdTrackingStrength, activeTear > 0.01f ? Mathf.Lerp(0.0f, 0.22f, activeTear) : 0.0f);
            _uberMat.SetFloat(IdTrackingSpeed, _ffwdIntensity > 0.05f ? 0.95f : 0.22f);
            _uberMat.SetFloat(IdTearIntensity, activeTear);
            _uberMat.SetFloat(IdLineJitter, activeTear > 0.02f ? activeTear * 0.010f : 0f);
            if (!_frostRequestedThisFrame && _frostParamsTarget.w > 0f)
            {
                _frostParamsTarget = Vector4.zero;
                _uberMat.SetVector(IdFrostParams, Vector4.zero);
            }
            _frostRequestedThisFrame = false;
        }
    }
}
