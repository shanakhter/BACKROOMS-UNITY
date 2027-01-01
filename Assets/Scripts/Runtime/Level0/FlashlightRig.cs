using System;
using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// T-104 pure Liminality-parity bodycam-mounted SpotLight rig:
    /// - Zero 3D hand torch mesh, zero lens disc, zero volumetric beam cone, zero dust motes,
    ///   zero Light Cookie atlas, zero real-time shadows.
    /// - Matches verified FlashlightBodyCamFollow damping/offset:
    ///   offset = (0.2, -0.25, 0.35), posLerp = 12, rotLerp = 6, rotOffset = (3, 0, 0).
    /// - Matches verified flash SpotLight defaults: Color (1,1,1), Intensity 1.0, Range 9.0m,
    ///   SpotAngle 54 deg, LightShadows.None, cookie = null.
    /// </summary>
    public sealed class FlashlightRig : MonoBehaviour
    {
        public event Action<float> OnExposureShiftTarget;

        [Header("Verified FlashlightBodyCamFollow Tuning")]
        public Vector3 hipLocalOffset = new Vector3(0.20f, -0.25f, 0.35f);
        public Vector3 hipLocalEuler = new Vector3(3f, 0f, 0f);
        public float followPosSpeed = 12f;
        public float followRotSpeed = 6f;

        [Header("1:1 Liminality BodyCam SpotLight (Quadratic Falloff)")]
        public Color lightColor = Color.white;
        public float baseIntensity = 1.0f;
        public float baseRange = 10.0f;
        public float spotAngle = 54f;
        public float innerSpotAngle = 28f;

        [Header("Optional Toggle Click")]
        public AudioClip toggleClickClip;

        public bool IsOn { get; private set; } = true;

        private Transform _cameraTf;
        private Transform _pivot;
        private Light _spotLight;
        private AudioSource _clickAudio;

        private Quaternion _smoothedWorldRot;
        private Vector3 _smoothedLocalOffset;
        private float _ledRamp = 1f;
        private float _flickerIntensityMult = 1f;
        private float _flickerRangeOverride = -1f;
        private bool _flickerForceOff;
        private bool _externalForceOff;

        public void Initialize(Transform cameraTransform)
        {
            _cameraTf = cameraTransform;
            transform.SetParent(cameraTransform, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;

            _pivot = new GameObject("FlashlightBodyCamPivot").transform;
            _pivot.SetParent(cameraTransform, false);
            _pivot.localPosition = hipLocalOffset;
            _pivot.localRotation = Quaternion.Euler(hipLocalEuler);
            _smoothedLocalOffset = hipLocalOffset;
            _smoothedWorldRot = cameraTransform.rotation;

            GameObject lightGo = new GameObject("BodyCamSpotLight");
            lightGo.transform.SetParent(_pivot, false);
            lightGo.transform.localPosition = Vector3.zero;
            lightGo.transform.localRotation = Quaternion.identity;

            _spotLight = lightGo.AddComponent<Light>();
            _spotLight.type = LightType.Spot;
            _spotLight.color = lightColor;
            _spotLight.intensity = baseIntensity;
            _spotLight.range = baseRange;
            _spotLight.innerSpotAngle = innerSpotAngle;
            _spotLight.spotAngle = spotAngle;
            _spotLight.renderMode = LightRenderMode.ForcePixel;
            _spotLight.shadows = LightShadows.None;
            _spotLight.cookie = null;

            if (toggleClickClip != null)
            {
                _clickAudio = gameObject.AddComponent<AudioSource>();
                _clickAudio.spatialBlend = 0f;
                _clickAudio.playOnAwake = false;
                _clickAudio.volume = 0.50f;
            }

            _ledRamp = IsOn ? 1f : 0f;
        }

        public void Toggle()
        {
            IsOn = !IsOn;
            if (_clickAudio != null && toggleClickClip != null)
            {
                _clickAudio.pitch = UnityEngine.Random.Range(0.95f, 1.05f);
                _clickAudio.PlayOneShot(toggleClickClip);
            }
            OnExposureShiftTarget?.Invoke(IsOn ? 0.0f : 0.12f);
        }

        public void SetFlickerModulators(float intensityMult, float rangeOverride, bool forceOff)
        {
            _flickerIntensityMult = Mathf.Max(0f, intensityMult);
            _flickerRangeOverride = rangeOverride;
            _flickerForceOff = forceOff;
        }

        public void SetExternalForceOff(bool forceOff)
        {
            _externalForceOff = forceOff;
            if (!forceOff)
            {
                _ledRamp = IsOn ? 1f : 0f;
            }
            if (_spotLight != null)
            {
                _spotLight.enabled = !forceOff && IsOn;
            }
        }

        public void Tick(float dt)
        {
            if (_pivot == null || _cameraTf == null) return;

            _smoothedWorldRot = Quaternion.Slerp(_smoothedWorldRot, _cameraTf.rotation, 1f - Mathf.Exp(-followRotSpeed * dt));
            Quaternion localLag = Quaternion.Inverse(_cameraTf.rotation) * _smoothedWorldRot;
            Quaternion desiredLocalRot = localLag * Quaternion.Euler(hipLocalEuler);

            Vector3 desiredOffset = desiredLocalRot * hipLocalOffset;
            _smoothedLocalOffset = Vector3.Lerp(_smoothedLocalOffset, desiredOffset, 1f - Mathf.Exp(-followPosSpeed * dt));

            _pivot.localPosition = _smoothedLocalOffset;
            _pivot.localRotation = desiredLocalRot;

            float targetRamp = (IsOn && !_flickerForceOff && !_externalForceOff) ? 1f : 0f;
            _ledRamp = Mathf.Lerp(_ledRamp, targetRamp, 1f - Mathf.Exp(-24f * dt));
            if (_spotLight != null)
            {
                float finalIntensity = baseIntensity * _ledRamp * _flickerIntensityMult;
                _spotLight.intensity = finalIntensity;
                _spotLight.range = _flickerRangeOverride > 0.1f ? _flickerRangeOverride : baseRange;
                _spotLight.enabled = !_externalForceOff && _ledRamp > 0.02f && !_flickerForceOff && finalIntensity > 0.005f;
            }
        }
    }
}
