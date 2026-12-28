using System;
using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Phase 1.1 / T-101 Tactical Flashlight Rig:
    /// - Uses decimated TacticalFlashlight_Opt prefab (~3,000 tris, +Y lens -> +Z forward).
    /// - Warm-white 4800K (#FFF3DC) SpotLight (Range 22m, Inner 18 deg, Outer 46 deg,
    ///   Intensity 4.2, soft shadow resolution from active URP Quality preset, 512px optical cookie).
    /// - Explicit Resources materials FX_VolumetricBeamCone (Custom/URP_VolumetricBeamCone)
    ///   and FX_DustMotes (soft 64x64 Gaussian circle, additive, zero white squares!).
    /// - Tighter lower-right grip, wrist lag inertia, recoil dip, raycast wall pullback.
    /// </summary>
    public sealed class FlashlightRig : MonoBehaviour
    {
        public event Action<float> OnExposureShiftTarget;

        [Header("Assigned by HeadlessAndroidBuilder or Loaded from Resources")]
        public GameObject flashlightPrefab;
        public Material flashlightMaterialOverride;
        public Material volumetricBeamMaterial;
        public Material dustMoteMaterial;
        public AudioClip toggleClickClip;

        [Header("Behavior Tuning (Aligned with Verified FlashlightBodyCamFollow)")]
        public Vector3 hipLocalOffset = new Vector3(0.19f, -0.21f, 0.35f);
        public Vector3 hipLocalEuler = new Vector3(3f, -1.5f, 0f);
        public float followPosSpeed = 12f;
        public float followRotSpeed = 6f;
        public float wallPullbackDistance = 0.50f;
        public LayerMask wallMask = ~0;

        public bool IsOn { get; private set; } = true;
        public bool BeamEnabled { get; private set; } = true;
        public bool ShadowsEnabled { get; private set; } = false;

        private Transform _cameraTf;
        private Transform _swayPivot;
        private Light _spotLight;
        private Renderer _lensRenderer;
        private Material _lensMat;
        private GameObject _volumetricCone;
        private ParticleSystem _dustMotes;
        private AudioSource _clickAudio;

        private Quaternion _lagWorldRot;
        private Vector3 _targetOffset;
        private float _recoilDip;
        private float _ledRamp = 1f;
        private const float MaxIntensity = 4.2f;
        private const float BaseRange = 22f;
        private float _flickerIntensityMult = 1f;
        private float _flickerRangeOverride = -1f;
        private bool _flickerForceOff;
        private bool _lastEffectiveLit = true;
        private float _pullback;

        private static Texture2D _opticalCookie;

        public void Initialize(Transform cameraTransform)
        {
            _cameraTf = cameraTransform;
            transform.SetParent(cameraTransform, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;

            _swayPivot = new GameObject("FlashlightWristPivot").transform;
            _swayPivot.SetParent(cameraTransform, false);
            _swayPivot.localPosition = hipLocalOffset;
            _swayPivot.localRotation = Quaternion.Euler(hipLocalEuler);
            _lagWorldRot = cameraTransform.rotation;

            if (flashlightPrefab == null)
            {
                flashlightPrefab = Resources.Load<GameObject>("Prefabs/Player/TacticalFlashlight_Opt");
            }

            float lensLocalZ = 0.095f;
            if (flashlightPrefab != null && flashlightPrefab.GetComponentsInChildren<MeshFilter>(true).Length > 0)
            {
                GameObject model = Instantiate(flashlightPrefab, _swayPivot, false);
                model.name = "TacticalFlashlightModel";
                lensLocalZ = NormalizeFlashlightModel(model);
                DisableColliders(model);
                foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                {
                    if (flashlightMaterialOverride != null) r.sharedMaterial = flashlightMaterialOverride;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            else
            {
                // Honest sleek anodized dev cylinder fallback if GLB ever reports 0 meshes
                GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                body.name = "TorchFallbackBody";
                body.transform.SetParent(_swayPivot, false);
                body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                body.transform.localScale = new Vector3(0.036f, 0.095f, 0.036f);
                Destroy(body.GetComponent<Collider>());
                Renderer br = body.GetComponent<Renderer>();
                if (flashlightMaterialOverride != null) br.sharedMaterial = flashlightMaterialOverride;
                br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lensLocalZ = 0.095f;
            }

            // Emissive lens disc cleanly seated at front bezel (+Z)
            GameObject lensObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            lensObj.name = "TorchLensDisc";
            Destroy(lensObj.GetComponent<Collider>());
            lensObj.transform.SetParent(_swayPivot, false);
            lensObj.transform.localPosition = new Vector3(0f, 0f, lensLocalZ + 0.002f);
            lensObj.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            lensObj.transform.localScale = new Vector3(0.032f, 0.002f, 0.032f);
            _lensRenderer = lensObj.GetComponent<Renderer>();
            Shader litShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (litShader == null) litShader = Shader.Find("Unlit/Color");
            _lensMat = new Material(litShader);
            _lensMat.SetColor("_BaseColor", new Color(1.0f, 0.96f, 0.88f));
            _lensRenderer.sharedMaterial = _lensMat;
            _lensRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Primary Shadow-Casting SpotLight (4800K warm-white LED/halogen)
            GameObject lightGo = new GameObject("TacticalSpotLight");
            lightGo.transform.SetParent(_swayPivot, false);
            lightGo.transform.localPosition = new Vector3(0f, 0f, lensLocalZ + 0.015f);
            lightGo.transform.localRotation = Quaternion.identity;

            _spotLight = lightGo.AddComponent<Light>();
            _spotLight.type = LightType.Spot;
            _spotLight.color = new Color(1.0f, 0.953f, 0.863f); // #FFF3DC ~4800K
            _spotLight.intensity = MaxIntensity;
            _spotLight.range = BaseRange;
            _spotLight.innerSpotAngle = 18f;
            _spotLight.spotAngle = 46f;
            _spotLight.renderMode = LightRenderMode.ForcePixel;
            _spotLight.shadows = ShadowsEnabled ? LightShadows.Soft : LightShadows.None;
            _spotLight.shadowResolution = UnityEngine.Rendering.LightShadowResolution.FromQualitySettings;
            _spotLight.shadowBias = 0.02f;
            _spotLight.shadowNormalBias = 0.28f;
            _spotLight.shadowNearPlane = 0.14f;
            _spotLight.cookie = GetOrCreateOpticalCookie();

            // Analytical ~0.4 ms Fresnel-faded 3D volumetric cone mesh
            _volumetricCone = CreateVolumetricCone(lightGo.transform, 10.5f, 0.028f, 4.1f);

            // Soft Gaussian circular dust motes confined inside cone (NO white squares!)
            _dustMotes = CreateDustMotes(lightGo.transform);

            if (toggleClickClip != null)
            {
                _clickAudio = gameObject.AddComponent<AudioSource>();
                _clickAudio.spatialBlend = 0f;
                _clickAudio.playOnAwake = false;
                _clickAudio.volume = 0.50f;
            }

            ApplyActiveState(immediate: true);
        }

        public void Toggle()
        {
            IsOn = !IsOn;
            _recoilDip = 1.0f;
            if (_clickAudio != null && toggleClickClip != null)
            {
                _clickAudio.pitch = UnityEngine.Random.Range(0.95f, 1.05f);
                _clickAudio.PlayOneShot(toggleClickClip);
            }
            OnExposureShiftTarget?.Invoke(IsOn ? 0.0f : 0.28f);
            ApplyActiveState(immediate: false);
        }

        public void SetBeamEnabled(bool enabled)
        {
            BeamEnabled = enabled;
            bool lit = IsOn && !_flickerForceOff;
            if (_volumetricCone != null) _volumetricCone.SetActive(lit && BeamEnabled);
            if (_dustMotes != null)
            {
                var em = _dustMotes.emission;
                em.enabled = lit && BeamEnabled;
                if (!em.enabled) _dustMotes.Clear();
            }
        }

        public void SetShadowsEnabled(bool enabled)
        {
            ShadowsEnabled = enabled;
            if (_spotLight != null)
            {
                _spotLight.shadows = enabled ? LightShadows.Soft : LightShadows.None;
            }
        }

        public void SetFlickerModulators(float intensityMult, float rangeOverride, bool forceOff)
        {
            _flickerIntensityMult = Mathf.Max(0f, intensityMult);
            _flickerRangeOverride = rangeOverride;
            _flickerForceOff = forceOff;
            bool effectiveLit = IsOn && !_flickerForceOff && _flickerIntensityMult > 0.05f;
            if (effectiveLit != _lastEffectiveLit)
            {
                _lastEffectiveLit = effectiveLit;
                ApplyVisualLitState(effectiveLit);
            }
        }

        public void Tick(float dt, Vector2 swayBobOffset)
        {
            if (_swayPivot == null || _cameraTf == null) return;

            _lagWorldRot = Quaternion.Slerp(_lagWorldRot, _cameraTf.rotation, 1f - Mathf.Exp(-followRotSpeed * dt));
            Quaternion localLag = Quaternion.Inverse(_cameraTf.rotation) * _lagWorldRot;

            float desiredPull = 0f;
            if (Physics.SphereCast(_cameraTf.position, 0.09f, _cameraTf.forward, out RaycastHit hit, wallPullbackDistance, wallMask, QueryTriggerInteraction.Ignore))
            {
                if (!hit.collider.transform.IsChildOf(_cameraTf.root))
                {
                    desiredPull = Mathf.Clamp01(1f - (hit.distance / wallPullbackDistance)) * 0.24f;
                }
            }
            _pullback = Mathf.Lerp(_pullback, desiredPull, 1f - Mathf.Exp(-14f * dt));

            _recoilDip = Mathf.MoveTowards(_recoilDip, 0f, dt * 6.5f);
            Vector3 desiredOffset = hipLocalOffset + new Vector3(
                swayBobOffset.x - _pullback * 0.16f,
                swayBobOffset.y - _recoilDip * 0.025f,
                -_pullback);
            _targetOffset = Vector3.Lerp(_targetOffset == Vector3.zero ? desiredOffset : _targetOffset, desiredOffset, 1f - Mathf.Exp(-followPosSpeed * dt));

            _swayPivot.localPosition = _targetOffset;
            _swayPivot.localRotation = Quaternion.Euler(hipLocalEuler) * localLag * Quaternion.Euler(_recoilDip * 4.5f, -_pullback * 7f, 0f);

            float targetRamp = (IsOn && !_flickerForceOff) ? 1f : 0f;
            _ledRamp = Mathf.Lerp(_ledRamp, targetRamp, 1f - Mathf.Exp(-24f * dt));
            if (_spotLight != null)
            {
                float finalIntensity = MaxIntensity * _ledRamp * _flickerIntensityMult;
                _spotLight.intensity = finalIntensity;
                _spotLight.range = _flickerRangeOverride > 0.1f ? _flickerRangeOverride : BaseRange;
                _spotLight.enabled = _ledRamp > 0.02f && !_flickerForceOff && finalIntensity > 0.01f;
            }
        }

        private void ApplyActiveState(bool immediate)
        {
            bool effectiveLit = IsOn && !_flickerForceOff;
            if (immediate) _ledRamp = effectiveLit ? 1f : 0f;
            _lastEffectiveLit = effectiveLit;
            ApplyVisualLitState(effectiveLit);
        }

        private void ApplyVisualLitState(bool lit)
        {
            if (_lensMat != null)
            {
                _lensMat.SetColor("_BaseColor", lit ? new Color(1.0f, 0.96f, 0.88f) : new Color(0.12f, 0.12f, 0.13f));
            }
            if (_volumetricCone != null) _volumetricCone.SetActive(lit && BeamEnabled);
            if (_dustMotes != null)
            {
                var em = _dustMotes.emission;
                em.enabled = lit && BeamEnabled;
                if (em.enabled) _dustMotes.Play();
                else _dustMotes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private static float NormalizeFlashlightModel(GameObject model)
        {
            Transform parent = model.transform.parent;
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            Bounds localB = CalculateBoundsInSpace(model, parent);
            Vector3 size = localB.size;
            if (size.sqrMagnitude < 0.00001f) return 0.095f;

            float maxAxis = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            if (size.y >= size.x && size.y >= size.z)
                model.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            else if (size.x >= size.y && size.x >= size.z)
                model.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);

            float scale = 0.19f / maxAxis;
            model.transform.localScale = Vector3.one * scale;

            Bounds rotatedLocal = CalculateBoundsInSpace(model, parent);
            model.transform.localPosition -= rotatedLocal.center;

            Bounds finalLocal = CalculateBoundsInSpace(model, parent);
            return Mathf.Max(0.05f, finalLocal.max.z);
        }

        private static Bounds CalculateBoundsInSpace(GameObject root, Transform space)
        {
            Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
            Bounds b = new Bounds(Vector3.zero, Vector3.zero);
            bool init = false;
            foreach (Renderer r in rends)
            {
                Bounds wb = r.bounds;
                Vector3 c = wb.center;
                Vector3 e = wb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 wc = new Vector3(c.x + e.x * sx, c.y + e.y * sy, c.z + e.z * sz);
                    Vector3 lc = space != null ? space.InverseTransformPoint(wc) : wc;
                    if (!init) { b = new Bounds(lc, Vector3.zero); init = true; }
                    else b.Encapsulate(lc);
                }
            }
            return b;
        }

        private static void DisableColliders(GameObject root)
        {
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) Destroy(c);
        }

        private GameObject CreateVolumetricCone(Transform parent, float length, float startRadius, float endRadius)
        {
            const int segs = 18;
            const int rings = 5;
            Mesh mesh = new Mesh { name = "VolumetricBeamCone" };

            Vector3[] verts = new Vector3[(rings + 1) * (segs + 1)];
            Vector3[] norms = new Vector3[verts.Length];
            Vector2[] uvs = new Vector2[verts.Length];
            int[] tris = new int[rings * segs * 6];

            int vi = 0;
            for (int r = 0; r <= rings; r++)
            {
                float v = r / (float)rings;
                float z = v * length;
                float rad = Mathf.Lerp(startRadius, endRadius, v);
                for (int s = 0; s <= segs; s++)
                {
                    float u = s / (float)segs;
                    float ang = u * Mathf.PI * 2f;
                    float cx = Mathf.Cos(ang);
                    float sy = Mathf.Sin(ang);
                    verts[vi] = new Vector3(cx * rad, sy * rad, z);
                    norms[vi] = new Vector3(cx, sy, -0.18f).normalized;
                    uvs[vi] = new Vector2(u, v);
                    vi++;
                }
            }

            int ti = 0;
            int stride = segs + 1;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = r * stride + s;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
                }
            }

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            GameObject go = new GameObject("VolumetricBeamCone");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();

            Material mat = volumetricBeamMaterial;
            if (mat == null) mat = Resources.Load<Material>("Materials/FX_VolumetricBeamCone");
            if (mat == null)
            {
                Shader sh = Shader.Find("Custom/URP_VolumetricBeamCone");
                if (sh != null) mat = new Material(sh);
            }
            if (mat != null) mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private ParticleSystem CreateDustMotes(Transform parent)
        {
            GameObject go = new GameObject("BeamDustMotes");
            go.transform.SetParent(parent, false);
            // Offset 0.85m ahead of lens so motes NEVER pop huge near the camera plane
            go.transform.localPosition = new Vector3(0f, 0f, 0.85f);

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.maxParticles = 35;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 4.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.006f, 0.016f);
            main.startColor = new Color(1.0f, 0.96f, 0.85f, 0.85f); // alpha modulated by FX_DustMotes.mat
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.002f;

            var emission = ps.emission;
            emission.rateOverTime = 10f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 17f;
            shape.radius = 0.09f;
            shape.length = 4.2f;

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            Gradient grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.72f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = grad;

            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Material mat = dustMoteMaterial;
            if (mat == null) mat = Resources.Load<Material>("Materials/FX_DustMotes");
            if (mat != null)
            {
                psr.sharedMaterial = mat;
            }
            else
            {
                // Last-resort safe disable rather than ever showing white squares!
                Debug.LogWarning("[FlashlightRig] FX_DustMotes material missing; disabling dust particle renderer.");
                psr.enabled = false;
            }
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            return ps;
        }

        public static Texture2D GetOrCreateOpticalCookie()
        {
            if (_opticalCookie != null) return _opticalCookie;

            const int size = 512;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: true)
            {
                name = "FlashlightOpticalCookie_512",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx);

                    // Crisp focused halogen hotspot + subtle dark reflector transition + smooth outer spill
                    float hotspot = Mathf.Exp(-r * r * 16.5f) * 1.0f;
                    float darkRing = 1.0f - 0.28f * Mathf.Exp(-Mathf.Pow((r - 0.34f) / 0.08f, 2f));
                    float spill = Mathf.SmoothStep(1.0f, 0.20f, r) * 0.48f;
                    float bezelRip = 1.0f + 0.03f * Mathf.Sin(ang * 9.0f + r * 6.0f) * Mathf.SmoothStep(0.32f, 0.80f, r);
                    float cutoff = Mathf.SmoothStep(1.0f, 0.85f, r);

                    float val = Mathf.Clamp01((hotspot + spill) * darkRing * bezelRip * cutoff);
                    byte b = (byte)Mathf.RoundToInt(val * 255f);
                    pixels[y * size + x] = new Color32(b, b, b, b);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, false);
            _opticalCookie = tex;
            return _opticalCookie;
        }
    }
}
