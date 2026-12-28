using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// T-105 zero-GC runtime controller for the SINGLE-PASS URP 17 RenderGraph FullScreenPassRendererFeature
    /// (Hidden/Unlisted/VhsUber). The separate native-res OnGUI VhsOverlayController pass is removed entirely.
    /// Disabling VHS turns off the FullScreenPassRendererFeature itself for true 0 ms cost.
    /// </summary>
    public sealed class UnlistedVhsController : MonoBehaviour
    {
        public bool MasterEnabled { get; private set; } = true;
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
        private static readonly int IdVhsTime = Shader.PropertyToID("_VHSTime");
        private static readonly int IdPosterizeLevel = Shader.PropertyToID("_PosterizeLevel");

        private Material _uberMat;
        private UniversalRendererData[] _rendererDataAssets;

        private float _panicLevel;
        private float _burstIntensity;
        private float _burstRemaining;
        private float _burstDuration = 1f;
        private float _ffwdIntensity;
        private float _ffwdTarget;
        private float _posterizeLevel = 255f;
        private float _baseChroma = 0.0012f;
        private float _baseGrain = 0.036f;

        public void Initialize(Material uberMaterial, UniversalRendererData[] rendererDataAssets)
        {
            _uberMat = uberMaterial != null ? uberMaterial : Resources.Load<Material>("Materials/M_UnlistedVhsUber");
            _rendererDataAssets = rendererDataAssets;

            // Strictly guarantee FFWD is OFF on boot
            _ffwdTarget = 0f;
            _ffwdIntensity = 0f;
            _burstIntensity = 0f;
            _burstRemaining = 0f;
            _panicLevel = 0f;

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
            _uberMat.SetFloat(IdScanlineStrength, 0.048f);
            _uberMat.SetFloat(IdScanlineCount, 360f);
            _uberMat.SetFloat(IdGrayscale, 0.08f);
            _uberMat.SetFloat(IdChromaAmount, _baseChroma);
            _uberMat.SetFloat(IdTrackingStrength, 0.06f);
            _uberMat.SetFloat(IdTrackingSpeed, 0.16f);
            _uberMat.SetFloat(IdTearIntensity, 0f);
            _uberMat.SetFloat(IdLineJitter, 0f);
            _uberMat.SetFloat(IdFfwdIntensity, 0f);
            _uberMat.SetFloat(IdPosterizeLevel, _posterizeLevel);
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

        public void SetQualityTier(int tierIndex)
        {
            if (tierIndex == 0)
            {
                _baseGrain = 0.030f;
                _baseChroma = 0.0007f;
                if (_uberMat != null) _uberMat.SetFloat(IdScanlineStrength, 0.042f);
            }
            else if (tierIndex == 1)
            {
                _baseGrain = 0.034f;
                _baseChroma = 0.0009f;
                if (_uberMat != null) _uberMat.SetFloat(IdScanlineStrength, 0.046f);
            }
            else
            {
                _baseGrain = 0.038f;
                _baseChroma = 0.0011f;
                if (_uberMat != null) _uberMat.SetFloat(IdScanlineStrength, 0.050f);
            }

            if (_uberMat != null)
            {
                _uberMat.SetFloat(IdGrainStrength, _baseGrain);
                _uberMat.SetFloat(IdChromaAmount, _baseChroma);
            }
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

        private void Update()
        {
            if (!MasterEnabled || _uberMat == null) return;

            float dt = Time.unscaledDeltaTime;
            float now = Time.unscaledTime;
            float vhsTime = now - Mathf.Floor(now / 128f) * 128f;
            _uberMat.SetFloat(IdVhsTime, vhsTime);

            float burstEnv = 0f;
            if (_burstRemaining > 0f)
            {
                _burstRemaining = Mathf.Max(0f, _burstRemaining - dt);
                burstEnv = (_burstRemaining / _burstDuration) * _burstIntensity;
            }

            float combinedPanic = Mathf.Clamp01(Mathf.Max(_panicLevel, burstEnv));

            float fadeRate = _ffwdTarget > _ffwdIntensity ? 10f : 12f;
            _ffwdIntensity = Mathf.MoveTowards(_ffwdIntensity, _ffwdTarget, fadeRate * dt);
            _uberMat.SetFloat(IdFfwdIntensity, _ffwdIntensity);

            // Clamped subtle optical fringe (never giant rainbow smudges)
            float chroma = Mathf.Lerp(_baseChroma, 0.0038f, Mathf.Max(combinedPanic, _ffwdIntensity * 0.55f));
            _uberMat.SetFloat(IdChromaAmount, chroma);
            _uberMat.SetFloat(IdGrainStrength, Mathf.Lerp(_baseGrain, 0.068f, Mathf.Max(combinedPanic, _ffwdIntensity * 0.5f)));
            _uberMat.SetFloat(IdTrackingStrength, Mathf.Lerp(0.06f, 0.24f, Mathf.Max(combinedPanic, _ffwdIntensity)));
            _uberMat.SetFloat(IdTrackingSpeed, _ffwdIntensity > 0.05f ? 0.95f : 0.16f);

            float tearVal = Mathf.Clamp01(Mathf.Max(combinedPanic, _ffwdIntensity * 0.75f));
            _uberMat.SetFloat(IdTearIntensity, tearVal);
            _uberMat.SetFloat(IdLineJitter, tearVal > 0.02f ? tearVal * 0.012f : 0f);
        }
    }
}
