using UnityEngine;
using UnityEngine.Rendering;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Lightweight zero-GC cold breath condensation emitter for BLACKOUT Waves 4-5.
    /// Attaches to the local PlayerCamera and emits a single soft radial puff at
    /// camera-local (0, -0.15, 0.36) in world simulation space.
    /// </summary>
    public sealed class BlackoutBreathEffect : MonoBehaviour
    {
        private const int TexSize = 32;
        private const float CalmInterval = 2.6f;
        private const float ActiveInterval = 1.65f;

        private ParticleSystem _ps;
        private Texture2D _tex;
        private Material _mat;
        private float _emitTimer;
        private bool _wasActive;

        private void Awake()
        {
            _tex = BuildSoftRadialTexture();
            _mat = BuildBreathMaterial(_tex);

            GameObject emitterGo = new GameObject("BlackoutBreathEmitter");
            emitterGo.transform.SetParent(transform, false);
            emitterGo.transform.localPosition = new Vector3(0f, -0.15f, 0.36f);
            emitterGo.transform.localRotation = Quaternion.Euler(12f, 0f, 0f);

            _ps = emitterGo.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = _ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.maxParticles = 12;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 1.05f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.20f, 0.32f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.09f, 0.14f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.86f, 0.90f, 0.94f, 0.10f);
            main.gravityModifier = -0.02f;

            ParticleSystem.EmissionModule emission = _ps.emission;
            emission.enabled = false;

            ParticleSystem.ShapeModule shape = _ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 15f;
            shape.radius = 0.015f;

            ParticleSystem.SizeOverLifetimeModule sizeMod = _ps.sizeOverLifetime;
            sizeMod.enabled = true;
            AnimationCurve sizeCurve = new AnimationCurve(
                new Keyframe(0f, 0.65f),
                new Keyframe(0.28f, 1.0f),
                new Keyframe(1f, 0.0f));
            sizeMod.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            ParticleSystemRenderer psRenderer = emitterGo.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null)
            {
                psRenderer.sharedMaterial = _mat;
                psRenderer.shadowCastingMode = ShadowCastingMode.Off;
                psRenderer.receiveShadows = false;
                psRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            }
        }

        public void Tick(float dt, bool shouldEmit, float activity01)
        {
            if (_ps == null) return;

            if (!shouldEmit)
            {
                if (_wasActive || _ps.particleCount > 0)
                {
                    _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
                _wasActive = false;
                _emitTimer = 0f;
                return;
            }

            if (!_wasActive)
            {
                _wasActive = true;
                _emitTimer = 0.35f;
            }

            float interval = Mathf.Lerp(CalmInterval, ActiveInterval, Mathf.Clamp01(activity01));
            _emitTimer -= Mathf.Max(0f, dt);
            if (_emitTimer <= 0f)
            {
                _emitTimer = interval;
                _ps.Emit(1);
            }
        }

        private void OnDestroy()
        {
            if (_mat != null)
            {
                Destroy(_mat);
                _mat = null;
            }
            if (_tex != null)
            {
                Destroy(_tex);
                _tex = null;
            }
        }

        private static Texture2D BuildSoftRadialTexture()
        {
            Texture2D tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            for (int y = 0; y < TexSize; y++)
            {
                float ny = ((y + 0.5f) / TexSize) * 2f - 1f;
                for (int x = 0; x < TexSize; x++)
                {
                    float nx = ((x + 0.5f) / TexSize) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float falloff = Mathf.Clamp01(1f - r);
                    float smooth = falloff * falloff * (3f - 2f * falloff);
                    float alpha = smooth * smooth;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply(false, true);
            return tex;
        }

        private static Material BuildBreathMaterial(Texture2D tex)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            Material mat = new Material(sh);
            mat.SetTexture("_BaseMap", tex);
            mat.mainTexture = tex;
            mat.SetColor("_BaseColor", new Color(0.86f, 0.90f, 0.94f, 0.10f));
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", (float)CullMode.Off);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = 3010;
            return mat;
        }
    }
}
