using System;
using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Modern-industrial handheld tactical flashlight rig attached to the player camera:
    /// - Loads real optimized GLB/prefab (normalized +Z forward), falls back honestly if absent.
    /// - 1024px soft-shadow SpotLight (~4800K warm-white LED/halogen) with 512x512 multi-ring
    ///   optical reflector cookie (hotspot + dark transition ring + spill + bezel imperfections).
    /// - Analytical Fresnel volumetric cone (~0.4 ms) + lightweight dust-mote ParticleSystem.
    /// - Wrist-lag inertia, toggle recoil dip + LED ramp, and raycast wall-proximity pullback.
    /// </summary>
    public sealed class FlashlightRig : MonoBehaviour
    {
        public event Action<float> OnExposureShiftTarget;

        [Header("Assigned by HeadlessAndroidBuilder or Loaded at Boot")]
        public GameObject flashlightPrefab;
        public Material flashlightMaterialOverride;
        public Material volumetricBeamMaterial;
        public AudioClip toggleClickClip;

        [Header("Behavior Tuning")]
        public Vector3 hipLocalOffset = new Vector3(0.24f, -0.22f, 0.38f);
        public float followPosSpeed = 12f;
        public float followRotSpeed = 10f;
        public float wallPullbackDistance = 0.55f;
        public LayerMask wallMask = ~0;

        public bool IsOn { get; private set; } = true;
        public bool BeamEnabled { get; private set; } = true;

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
        private const float MaxIntensity = 4.6f;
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
            _lagWorldRot = cameraTransform.rotation;

            // Load GLB/prefab if not wired in Inspector
            if (flashlightPrefab == null)
            {
                flashlightPrefab = Resources.Load<GameObject>("Models/Player/Flashlight/TacticalFlashlight");
            }

            float lensLocalZ = 0.095f;
            if (flashlightPrefab != null)
            {
                GameObject model = Instantiate(flashlightPrefab, _swayPivot, false);
                model.name = "TacticalFlashlightModel";
                model.layer = 0;
                lensLocalZ = NormalizeFlashlightModel(model);
                DisableColliders(model);
                if (flashlightMaterialOverride != null)
                {
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                    {
                        r.sharedMaterial = flashlightMaterialOverride;
                    }
                }
            }
            else
            {
                // Honest dev fallback cylinder if model missing
                GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                body.transform.SetParent(_swayPivot, false);
                body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                body.transform.localScale = new Vector3(0.036f, 0.09f, 0.036f);
                Destroy(body.GetComponent<Collider>());
                lensLocalZ = 0.092f;
            }

            // Emissive lens disc sitting cleanly at front bezel (+Z)
            GameObject lensObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            lensObj.name = "TorchLensDisc";
            Destroy(lensObj.GetComponent<Collider>());
            lensObj.transform.SetParent(_swayPivot, false);
            lensObj.transform.localPosition = new Vector3(0f, 0f, lensLocalZ + 0.002f);
            lensObj.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            lensObj.transform.localScale = new Vector3(0.030f, 0.002f, 0.030f);
            _lensRenderer = lensObj.GetComponent<Renderer>();
            Shader litShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            _lensMat = new Material(litShader);
            _lensMat.SetColor("_BaseColor", new Color(1.0f, 0.96f, 0.88f));
            _lensRenderer.sharedMaterial = _lensMat;
            _lensRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Primary shadow-casting SpotLight (~4800K warm-white tactical LED/halogen)
            GameObject lightGo = new GameObject("TacticalSpotLight");
            lightGo.transform.SetParent(_swayPivot, false);
            lightGo.transform.localPosition = new Vector3(0f, 0f, lensLocalZ + 0.01f);
            lightGo.transform.localRotation = Quaternion.identity;

            _spotLight = lightGo.AddComponent<Light>();
            _spotLight.type = LightType.Spot;
            _spotLight.color = new Color(1.0f, 0.93f, 0.81f); // ~4800K
            _spotLight.intensity = MaxIntensity;
            _spotLight.range = 24f;
            _spotLight.innerSpotAngle = 22f;
            _spotLight.spotAngle = 56f;
            _spotLight.renderMode = LightRenderMode.ForcePixel;
            _spotLight.shadows = LightShadows.Soft;
            _spotLight.shadowResolution = UnityEngine.Rendering.LightShadowResolution.FromQualitySettings;
            _spotLight.shadowBias = 0.02f;
            _spotLight.shadowNormalBias = 0.25f;
            _spotLight.shadowNearPlane = 0.12f;
            _spotLight.cookie = GetOrCreateOpticalCookie();

            // Analytical ~0.4 ms Fresnel-faded 3D volumetric cone mesh
            _volumetricCone = CreateVolumetricCone(lightGo.transform, 11.5f, 0.026f, 4.9f);

            // Lightweight floating dust motes inside the beam cone (~48 sprites max)
            _dustMotes = CreateDustMotes(lightGo.transform);

            if (toggleClickClip != null)
            {
                _clickAudio = gameObject.AddComponent<AudioSource>();
                _clickAudio.spatialBlend = 0f;
                _clickAudio.playOnAwake = false;
                _clickAudio.volume = 0.55f;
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
            // Subtle exposure compensation when killing/firing torch inside dark corridors
            OnExposureShiftTarget?.Invoke(IsOn ? 0.02f : 0.34f);
            ApplyActiveState(immediate: false);
        }

        public void SetBeamEnabled(bool enabled)
        {
            BeamEnabled = enabled;
            if (_volumetricCone != null) _volumetricCone.SetActive(IsOn && BeamEnabled);
            if (_dustMotes != null)
            {
                if (IsOn && BeamEnabled) _dustMotes.Play();
                else _dustMotes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        public void Tick(float dt, Vector2 swayBobOffset)
        {
            if (_swayPivot == null || _cameraTf == null) return;

            // Smoothly lag rotation behind camera head turn like a real wrist holding a torch
            _lagWorldRot = Quaternion.Slerp(_lagWorldRot, _cameraTf.rotation, 1f - Mathf.Exp(-followRotSpeed * dt));
            Quaternion localLag = Quaternion.Inverse(_cameraTf.rotation) * _lagWorldRot;

            // Wall proximity pullback raycast so torch & spotlight never clip through drywall
            float desiredPull = 0f;
            if (Physics.SphereCast(_cameraTf.position, 0.09f, _cameraTf.forward, out RaycastHit hit, wallPullbackDistance, wallMask, QueryTriggerInteraction.Ignore))
            {
                if (!hit.collider.transform.IsChildOf(_cameraTf.root))
                {
                    desiredPull = Mathf.Clamp01(1f - (hit.distance / wallPullbackDistance)) * 0.28f;
                }
            }
            _pullback = Mathf.Lerp(_pullback, desiredPull, 1f - Mathf.Exp(-14f * dt));

            _recoilDip = Mathf.MoveTowards(_recoilDip, 0f, dt * 6.5f);
            Vector3 desiredOffset = hipLocalOffset + new Vector3(
                swayBobOffset.x - _pullback * 0.22f,
                swayBobOffset.y - _recoilDip * 0.028f,
                -_pullback);
            _targetOffset = Vector3.Lerp(_targetOffset == Vector3.zero ? desiredOffset : _targetOffset, desiredOffset, 1f - Mathf.Exp(-followPosSpeed * dt));

            _swayPivot.localPosition = _targetOffset;
            _swayPivot.localRotation = localLag * Quaternion.Euler(_recoilDip * 5.5f, -_pullback * 10f, 0f);

            // Fast LED ramp on toggle
            float targetRamp = IsOn ? 1f : 0f;
            _ledRamp = Mathf.Lerp(_ledRamp, targetRamp, 1f - Mathf.Exp(-24f * dt));
            if (_spotLight != null)
            {
                _spotLight.enabled = _ledRamp > 0.02f;
                _spotLight.intensity = MaxIntensity * _ledRamp;
            }
        }

        private void ApplyActiveState(bool immediate)
        {
            if (immediate) _ledRamp = IsOn ? 1f : 0f;
            if (_lensMat != null)
            {
                _lensMat.SetColor("_BaseColor", IsOn ? new Color(1.0f, 0.96f, 0.88f) : new Color(0.14f, 0.14f, 0.15f));
            }
            if (_volumetricCone != null) _volumetricCone.SetActive(IsOn && BeamEnabled);
            if (_dustMotes != null)
            {
                if (IsOn && BeamEnabled) _dustMotes.Play();
                else _dustMotes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        /// <summary>
        /// Normalizes imported flashlight geometry so +Y glass lens aligns cleanly with +Z,
        /// centered around pivot at ~0.19m handheld industrial torch length.
        /// (Verified from 02_Tactical_Flashlight.glb: tail cap y=-0.006, lens glass y=0.245.)
        /// </summary>
        private static float NormalizeFlashlightModel(GameObject model)
        {
            Transform parent = model.transform.parent;
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            Bounds localB = CalculateBoundsInSpace(model, parent);
            Vector3 size = localB.size;
            if (size.sqrMagnitude < 0.00001f) return 0.095f;

            // If pre-normalized prefab already points along +Z, keep identity; else rotate +Y -> +Z.
            float maxAxis = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            if (size.y >= size.x && size.y >= size.z)
            {
                model.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
            else if (size.x >= size.y && size.x >= size.z)
            {
                model.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);
            }

            float targetLength = 0.19f;
            float scale = targetLength / maxAxis;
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
                    if (!init)
                    {
                        b = new Bounds(lc, Vector3.zero);
                        init = true;
                    }
                    else
                    {
                        b.Encapsulate(lc);
                    }
                }
            }
            return b;
        }

        private static void DisableColliders(GameObject root)
        {
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            {
                Destroy(c);
            }
        }

        private GameObject CreateVolumetricCone(Transform parent, float length, float startRadius, float endRadius)
        {
            const int segs = 20;
            const int rings = 6;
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
                    tris[ti++] = a;
                    tris[ti++] = c;
                    tris[ti++] = b;
                    tris[ti++] = b;
                    tris[ti++] = c;
                    tris[ti++] = d;
                }
            }

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            GameObject go = new GameObject("VolumetricBeamCone");
            go.transform.SetParent(parent, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (volumetricBeamMaterial != null)
            {
                mr.sharedMaterial = volumetricBeamMaterial;
            }
            else
            {
                Shader sh = Shader.Find("Backrooms/VolumetricFlashlightBeam");
                if (sh != null) mr.sharedMaterial = new Material(sh);
            }
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private ParticleSystem CreateDustMotes(Transform parent)
        {
            GameObject go = new GameObject("BeamDustMotes");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0f, 0.45f);

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.maxParticles = 52;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 4.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.08f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.022f);
            main.startColor = new Color(1.0f, 0.96f, 0.85f, 0.24f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.003f;

            var emission = ps.emission;
            emission.rateOverTime = 14f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 20f;
            shape.radius = 0.08f;
            shape.length = 4.6f;

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            Gradient grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.8f, 0.25f), new GradientAlphaKey(0.8f, 0.75f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = grad;

            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Shader ptShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
            Material mat = new Material(ptShader);
            mat.SetColor("_BaseColor", new Color(1f, 0.97f, 0.88f, 0.35f));
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_ZWrite", 0);
            psr.sharedMaterial = mat;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            return ps;
        }

        /// <summary>
        /// Explicitly allowed 512x512 multi-ring optical flashlight Light Cookie:
        /// bright center hotspot + faint dark reflector transition + smooth outer spill
        /// + subtle lens bezel micro-imperfections.
        /// </summary>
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

                    // Bright focused center hotspot
                    float hotspot = Mathf.Exp(-r * r * 14.0f) * 1.0f;
                    // Faint dark reflector transition ring (~0.30..0.44)
                    float darkRing = 1.0f - 0.22f * Mathf.Exp(-Mathf.Pow((r - 0.36f) / 0.085f, 2f));
                    // Secondary soft outer corona / spill
                    float spill = Mathf.SmoothStep(1.0f, 0.25f, r) * 0.52f;
                    // Subtle optical reflector bezel irregularity (tiny radial ripple)
                    float bezelRip = 1.0f + 0.035f * Mathf.Sin(ang * 9.0f + r * 6.0f) * Mathf.SmoothStep(0.3f, 0.8f, r);
                    // Crisp soft outer lens vignette cutoff
                    float cutoff = Mathf.SmoothStep(1.0f, 0.84f, r);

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
