using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Clean-room standalone transparent VHS overlay driver (mirrors verified VhsOverlayDriver).
    /// Drawn directly via Graphics.DrawTexture during OnGUI Repaint strictly underneath the
    /// Diagnostics HUD — zero com.unity.ugui dependency, zero Canvas overhead, zero raycast cost.
    /// </summary>
    public sealed class VhsOverlayController : MonoBehaviour
    {
        public float seedChangeInterval = 0.35f;

        private static readonly int IdOpacity = Shader.PropertyToID("_Opacity");
        private static readonly int IdNoiseAmount = Shader.PropertyToID("_NoiseAmount");
        private static readonly int IdScanlineAmount = Shader.PropertyToID("_ScanlineAmount");
        private static readonly int IdScanlineCount = Shader.PropertyToID("_ScanlineCount");
        private static readonly int IdTearStrength = Shader.PropertyToID("_TearStrength");
        private static readonly int IdTearSpeed = Shader.PropertyToID("_TearSpeed");
        private static readonly int IdTearCount = Shader.PropertyToID("_TearCount");
        private static readonly int IdFlicker = Shader.PropertyToID("_Flicker");
        private static readonly int IdTimeParam = Shader.PropertyToID("_TimeParam");
        private static readonly int IdSeed = Shader.PropertyToID("_Seed");

        private Material _runtimeMat;
        private float _nextSeedTime;
        private bool _masterEnabled = true;
        private float _baseOpacity = 0.146f;
        private float _baseTearStrength = 0.656f;
        private float _tearCap = 4f;
        private float _panicBoost;

        public void Initialize(Material overlayTemplate)
        {
            if (overlayTemplate == null)
            {
                overlayTemplate = Resources.Load<Material>("Materials/M_UnlistedVhsOverlay");
            }
            if (overlayTemplate == null)
            {
                Debug.LogWarning("[VhsOverlayController] M_UnlistedVhsOverlay missing; UI VHS overlay disabled.");
                return;
            }

            _runtimeMat = new Material(overlayTemplate)
            {
                name = "M_UnlistedVhsOverlay_Runtime",
                hideFlags = HideFlags.DontSave
            };

            _runtimeMat.SetFloat(IdOpacity, _baseOpacity);
            _runtimeMat.SetFloat(IdNoiseAmount, 0.984f);
            _runtimeMat.SetFloat(IdScanlineAmount, 0.59f);
            _runtimeMat.SetFloat(IdScanlineCount, 777f);
            _runtimeMat.SetFloat(IdTearStrength, _baseTearStrength);
            _runtimeMat.SetFloat(IdTearSpeed, 1.39f);
            _runtimeMat.SetFloat(IdTearCount, _tearCap);
            _runtimeMat.SetFloat(IdFlicker, 0.139f);
            _runtimeMat.SetFloat(IdSeed, UnityEngine.Random.Range(0f, 1000f));
            _nextSeedTime = Time.unscaledTime + seedChangeInterval;
        }

        public void SetMasterEnabled(bool enabled)
        {
            _masterEnabled = enabled;
        }

        public void SetQualityTier(int tierIndex)
        {
            // Balanced: 4 tears | High: 6 tears | Ultra: 10 tears
            _tearCap = tierIndex == 0 ? 4f : (tierIndex == 1 ? 6f : 10f);
            if (_runtimeMat != null)
            {
                _runtimeMat.SetFloat(IdTearCount, _tearCap);
            }
        }

        public void SetPanicBoost(float boost01)
        {
            _panicBoost = Mathf.Clamp01(boost01);
            if (_runtimeMat != null)
            {
                _runtimeMat.SetFloat(IdOpacity, Mathf.Lerp(_baseOpacity, 0.28f, _panicBoost));
                _runtimeMat.SetFloat(IdTearStrength, Mathf.Lerp(_baseTearStrength, 1.35f, _panicBoost));
            }
        }

        public void DrawOverlay()
        {
            if (!_masterEnabled || _runtimeMat == null) return;
            Event ev = Event.current;
            if (ev == null || ev.type != EventType.Repaint) return;

            Graphics.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture, _runtimeMat);
        }

        private void Update()
        {
            if (!_masterEnabled || _runtimeMat == null) return;

            float now = Time.unscaledTime;
            float wrapped = now - Mathf.Floor(now / 128f) * 128f;
            _runtimeMat.SetFloat(IdTimeParam, wrapped);

            if (now >= _nextSeedTime)
            {
                _runtimeMat.SetFloat(IdSeed, UnityEngine.Random.Range(0f, 1000f));
                _nextSeedTime = now + seedChangeInterval + UnityEngine.Random.Range(-0.08f, 0.12f);
            }
        }

        private void OnDestroy()
        {
            if (_runtimeMat != null)
            {
                Destroy(_runtimeMat);
                _runtimeMat = null;
            }
        }
    }
}
