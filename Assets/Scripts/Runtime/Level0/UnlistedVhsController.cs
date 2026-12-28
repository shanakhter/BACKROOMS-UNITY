using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Phase 2 zero-GC runtime controller for the single-pass URP 17 RenderGraph FullScreenPassRendererFeature
    /// (Hidden/Unlisted/VhsUber) plus companion transparent UI overlay (VhsOverlayController).
    /// Disabling VHS turns off the FullScreenPassRendererFeature itself for true 0 ms cost.
    /// </summary>
    public sealed class UnlistedVhsController : MonoBehaviour
    {
        public bool MasterEnabled { get; private set; } = true;
        public bool FastForwardActive => _ffwdTarget > 0.01f;

        private static readonly int IdScanlineNoise = Shader.PropertyToID("_ScanlineNoise");
        private static readonly int IdScanlineAmount = Shader.PropertyToID("_ScanlineAmount");
        private static readonly int IdScanlineStrength = Shader.PropertyToID("_ScanlineStrength");
        private static readonly int IdScanlineSpeed = Shader.PropertyToID("_ScanlineSpeed");
        private static readonly int IdGrayscale = Shader.PropertyToID("_Grayscale");
        private static readonly int IdChromaAmount = Shader.PropertyToID("_ChromaAmount");
        private static readonly int IdChromaSpeed = Shader.PropertyToID("_ChromaSpeed");
        private static readonly int IdPosterizeLevel = Shader.PropertyToID("_PosterizeLevel");
        private static readonly int IdLightVhsIntensity = Shader.PropertyToID("_LightVhsIntensity");
        private static readonly int IdAnalogActive = Shader.PropertyToID("_AnalogActive");
        private static readonly int IdScanLineJitter = Shader.PropertyToID("_ScanLineJitter");
        private static readonly int IdVerticalJump = Shader.PropertyToID("_VerticalJump");
        private static readonly int IdHorizontalShake = Shader.PropertyToID("_HorizontalShake");
        private static readonly int IdColorDrift = Shader.PropertyToID("_ColorDrift");
        private static readonly int IdFfwdIntensity = Shader.PropertyToID("_FfwdIntensity");
        private static readonly int IdHorizontalTear = Shader.PropertyToID("_HorizontalTear");
        private static readonly int IdTrackingStrength = Shader.PropertyToID("_TrackingStrength");
        private static readonly int IdTrackingSpeed = Shader.PropertyToID("_TrackingSpeed");
        private static readonly int IdFfwdScanlineStrength = Shader.PropertyToID("_FfwdScanlineStrength");
        private static readonly int IdDropoutAmount = Shader.PropertyToID("_DropoutAmount");
        private static readonly int IdDropoutStrength = Shader.PropertyToID("_DropoutStrength");
        private static readonly int IdNoiseFPS = Shader.PropertyToID("_NoiseFPS");
        private static readonly int IdVhsTime = Shader.PropertyToID("_VHSTime");
        private static readonly int IdRippleStrength = Shader.PropertyToID("_RippleStrength");
        private static readonly int IdRippleAmount = Shader.PropertyToID("_RippleAmount");
        private static readonly int IdRippleSpeed = Shader.PropertyToID("_RippleSpeed");
        private static readonly int IdDigitalIntensity = Shader.PropertyToID("_DigitalIntensity");

        private Material _uberMat;
        private UniversalRendererData[] _rendererDataAssets;
        private VhsOverlayController _overlay;

        private float _panicLevel;
        private float _burstIntensity;
        private float _burstRemaining;
        private float _burstDuration = 1f;
        private float _ffwdIntensity;
        private float _ffwdTarget;
        private float _verticalJumpTime;
        private float _posterizeLevel = 255f;

        public void Initialize(
            Material uberMaterial,
            Material overlayMaterial,
            UniversalRendererData[] rendererDataAssets)
        {
            _uberMat = uberMaterial != null ? uberMaterial : Resources.Load<Material>("Materials/M_UnlistedVhsUber");
            _rendererDataAssets = rendererDataAssets;

            if (_uberMat == null)
            {
                Debug.LogWarning("[UnlistedVhsController] M_UnlistedVhsUber missing from Resources/Materials.");
            }
            else
            {
                ApplyBaselineUniforms();
            }

            _overlay = gameObject.AddComponent<VhsOverlayController>();
            _overlay.Initialize(overlayMaterial);

            SetQualityTier(0);
            SetMasterEnabled(true);
        }

        private void ApplyBaselineUniforms()
        {
            _uberMat.SetFloat(IdScanlineNoise, 0.22f);
            _uberMat.SetFloat(IdScanlineAmount, 800f);
            _uberMat.SetFloat(IdScanlineStrength, 0.24f);
            _uberMat.SetFloat(IdScanlineSpeed, 1.5f);
            _uberMat.SetFloat(IdGrayscale, 0f);
            _uberMat.SetFloat(IdChromaAmount, 0.0018f);
            _uberMat.SetFloat(IdChromaSpeed, 0f);
            _uberMat.SetFloat(IdPosterizeLevel, 255f);
            _uberMat.SetFloat(IdLightVhsIntensity, 0.14f);
            _uberMat.SetFloat(IdAnalogActive, 0f);
            _uberMat.SetFloat(IdFfwdIntensity, 0f);
            _uberMat.SetFloat(IdHorizontalTear, 0.01f);
            _uberMat.SetFloat(IdTrackingStrength, 0.75f);
            _uberMat.SetFloat(IdTrackingSpeed, 1.6f);
            _uberMat.SetFloat(IdFfwdScanlineStrength, 0.025f);
            _uberMat.SetFloat(IdDropoutAmount, 0.22f);
            _uberMat.SetFloat(IdDropoutStrength, 0.12f);
            _uberMat.SetFloat(IdNoiseFPS, 24f);
            _uberMat.SetFloat(IdRippleStrength, 0f);
            _uberMat.SetFloat(IdRippleAmount, 1f);
            _uberMat.SetFloat(IdRippleSpeed, 0f);
            _uberMat.SetFloat(IdDigitalIntensity, 0f);
        }

        public void SetMasterEnabled(bool enabled)
        {
            MasterEnabled = enabled;
            if (_overlay != null) _overlay.SetMasterEnabled(enabled);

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

        public void SetQualityTier(int tierIndex)
        {
            if (_overlay != null) _overlay.SetQualityTier(tierIndex);
            if (_uberMat == null) return;
            // Balanced keeps scanline mix subtle and crisp; High/Ultra slightly richer
            _uberMat.SetFloat(IdScanlineNoise, tierIndex == 0 ? 0.18f : (tierIndex == 1 ? 0.22f : 0.26f));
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
            _burstIntensity = Mathf.Clamp01(intensity);
            _burstDuration = Mathf.Max(0.05f, durationSeconds);
            _burstRemaining = _burstDuration;
        }

        public void SetFastForwardActive(bool active, float targetIntensity = 0.7f)
        {
            _ffwdTarget = active ? Mathf.Clamp01(targetIntensity) : 0f;
        }

        public void RenderOverlay()
        {
            if (MasterEnabled && _overlay != null)
            {
                _overlay.DrawOverlay();
            }
        }

        private void Update()
        {
            if (!MasterEnabled || _uberMat == null) return;

            float dt = Time.unscaledDeltaTime;
            float now = Time.unscaledTime;
            // Verified VHSFastForwardMobile wrap modulo 128s
            float vhsTime = now - Mathf.Floor(now / 128f) * 128f;
            _uberMat.SetFloat(IdVhsTime, vhsTime);

            float burstEnv = 0f;
            if (_burstRemaining > 0f)
            {
                _burstRemaining = Mathf.Max(0f, _burstRemaining - dt);
                burstEnv = (_burstRemaining / _burstDuration) * _burstIntensity;
            }

            float combinedPanic = Mathf.Clamp01(Mathf.Max(_panicLevel, burstEnv));
            if (_overlay != null) _overlay.SetPanicBoost(combinedPanic);

            // Fade speed matches verified VHSFastForwardMobile (10 in, 12 out)
            float fadeRate = _ffwdTarget > _ffwdIntensity ? 10f : 12f;
            _ffwdIntensity = Mathf.MoveTowards(_ffwdIntensity, _ffwdTarget, fadeRate * dt);
            _uberMat.SetFloat(IdFfwdIntensity, _ffwdIntensity);

            _uberMat.SetFloat(IdLightVhsIntensity, Mathf.Lerp(0.14f, 0.58f, combinedPanic));
            _uberMat.SetFloat(IdChromaAmount, Mathf.Lerp(0.0018f, 0.0085f, combinedPanic));

            if (combinedPanic > 0.02f)
            {
                float jitter = Mathf.Clamp01(combinedPanic * 0.85f);
                float slThresh = Mathf.Clamp01(1f - jitter * 1.2f);
                float slDisp = 0.002f + jitter * jitter * jitter * 0.045f;
                float vJump = burstEnv * 0.35f;
                _verticalJumpTime += dt * vJump * 11.3f;

                _uberMat.SetFloat(IdAnalogActive, 1f);
                _uberMat.SetVector(IdScanLineJitter, new Vector4(slDisp, slThresh, 0f, 0f));
                _uberMat.SetVector(IdVerticalJump, new Vector4(vJump, _verticalJumpTime, 0f, 0f));
                _uberMat.SetFloat(IdHorizontalShake, burstEnv * 0.03f);
                _uberMat.SetVector(IdColorDrift, new Vector4(combinedPanic * 0.025f, now * 6.1f, 0f, 0f));
                _uberMat.SetFloat(IdDigitalIntensity, burstEnv > 0.25f ? burstEnv * 0.45f : 0f);
                _uberMat.SetFloat(IdRippleStrength, burstEnv > 0.5f ? (burstEnv - 0.5f) * 0.015f : 0f);
            }
            else
            {
                _uberMat.SetFloat(IdAnalogActive, 0f);
                _uberMat.SetFloat(IdDigitalIntensity, 0f);
                _uberMat.SetFloat(IdRippleStrength, 0f);
            }
        }
    }
}
