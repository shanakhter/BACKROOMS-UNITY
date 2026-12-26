using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Video;

namespace Backrooms.Runtime.Assets
{
    /// <summary>
    /// Enforces our Zero AI-Slop & Human-Art-First standard at runtime.
    /// Loads real CEO-supplied PBR texture sets (Albedo + Normal + Mask), handcrafted
    /// Blender/paid 3D prefabs, recorded AudioClips, and 4:3 Blender VideoClips.
    /// When an asset is not supplied yet during early dev testing, falls back ONLY to
    /// an unmistakable neutral grey metric dev-grid and records the missing slot cleanly.
    /// </summary>
    public sealed class RealAssetLoader
    {
        private readonly Material _baseTemplate;
        private readonly List<string> _missingRealAssets = new List<string>();
        private Texture2D _devGridTex;

        public IReadOnlyList<string> MissingRealAssets => _missingRealAssets;
        public bool IsUsingAnyDevGreybox => _missingRealAssets.Count > 0;

        public RealAssetLoader(Material baseMaterialTemplate)
        {
            _baseTemplate = baseMaterialTemplate;
        }

        /// <summary>
        /// Loads a full human-crafted PBR material set (BaseKey_Albedo, BaseKey_Normal, BaseKey_Mask).
        /// Never fakes textures with procedural noise; returns an honest metric greybox material if absent.
        /// </summary>
        public Material LoadPbrMaterialOrGreybox(string resourcesBaseKey, Color devGreyTint, float fallbackSmoothness)
        {
            Texture2D albedo = Resources.Load<Texture2D>(resourcesBaseKey + "_Albedo");
            Texture2D normal = Resources.Load<Texture2D>(resourcesBaseKey + "_Normal");
            Texture2D mask = Resources.Load<Texture2D>(resourcesBaseKey + "_Mask");

            Material mat = _baseTemplate != null
                ? new Material(_baseTemplate)
                : new Material(Shader.Find("Standard"));

            if (albedo != null)
            {
                mat.color = Color.white;
                mat.mainTexture = albedo;
                mat.SetFloat("_Glossiness", fallbackSmoothness);

                if (normal != null)
                {
                    mat.EnableKeyword("_NORMALMAP");
                    mat.SetTexture("_BumpMap", normal);
                }

                if (mask != null)
                {
                    mat.SetTexture("_MetallicGlossMap", mask);
                }

                return mat;
            }

            RecordMissing($"{resourcesBaseKey}_Albedo.png");
            mat.color = devGreyTint;
            mat.mainTexture = GetOrCreateNeutralMetricGrid();
            mat.SetFloat("_Glossiness", 0.08f);
            return mat;
        }

        /// <summary>
        /// Loads a real CEO-supplied AudioClip. Never fakes audio with cheap synthesized waves;
        /// returns null and logs an explicit request if the real recording is not yet dropped in.
        /// </summary>
        public AudioClip LoadRealAudioOrNull(string resourcesAudioKey)
        {
            AudioClip clip = Resources.Load<AudioClip>(resourcesAudioKey);
            if (clip == null)
            {
                RecordMissing(resourcesAudioKey + ".ogg/.wav");
            }
            return clip;
        }

        /// <summary>
        /// Loads a real CEO-supplied handcrafted 3D model / prefab (Blender GLB/FBX or paid pack).
        /// </summary>
        public GameObject LoadRealPrefabOrNull(string resourcesPrefabKey)
        {
            GameObject prefab = Resources.Load<GameObject>(resourcesPrefabKey);
            if (prefab == null)
            {
                RecordMissing(resourcesPrefabKey + ".glb/.fbx/.prefab");
            }
            return prefab;
        }

        /// <summary>
        /// Loads a CEO custom Blender-rendered 4:3 VHS cutscene VideoClip (.mp4).
        /// </summary>
        public VideoClip LoadBlenderCutsceneOrNull(string resourcesVideoKey)
        {
            VideoClip clip = Resources.Load<VideoClip>(resourcesVideoKey);
            if (clip == null)
            {
                RecordMissing(resourcesVideoKey + ".mp4");
            }
            return clip;
        }

        private void RecordMissing(string assetPathHint)
        {
            if (!_missingRealAssets.Contains(assetPathHint))
            {
                _missingRealAssets.Add(assetPathHint);
                Debug.Log($"[Backrooms: Unlisted][AssetNeededFromCEO] Missing real asset at Assets/Resources/{assetPathHint} (using honest dev greybox/silent fallback).");
            }
        }

        /// <summary>
        /// Clean, honest neutral grey 1-meter engineering grid strictly for unblocked dev testing.
        /// Never pretends to be finished wallpaper or carpet art.
        /// </summary>
        private Texture2D GetOrCreateNeutralMetricGrid()
        {
            if (_devGridTex != null) return _devGridTex;

            const int size = 128;
            _devGridTex = new Texture2D(size, size) { wrapMode = TextureWrapMode.Repeat };
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool majorLine = (x < 3 || y < 3);
                    bool minorLine = ((x % 32) == 0 || (y % 32) == 0);
                    float v = majorLine ? 0.30f : (minorLine ? 0.56f : 0.72f);
                    _devGridTex.SetPixel(x, y, new Color(v, v, v, 1f));
                }
            }
            _devGridTex.Apply();
            return _devGridTex;
        }
    }
}
