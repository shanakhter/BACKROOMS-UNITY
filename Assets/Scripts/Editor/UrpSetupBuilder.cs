using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Backrooms.Editor
{
    /// <summary>
    /// Phase 1.1 / T-101 URP Forward+ quality presets tuned for Samsung Galaxy A71 4G (Adreno 618):
    /// - A71_Balanced (DEFAULT): Forward+, 0.85x, NO Depth prepass (SSAO OFF, no DecalFeature),
    ///   additional-light shadows OFF + 512px cookie atlas to hit 60 FPS on Adreno 618.
    /// - A71_High: Forward+, 1.0x, Half-Res SSAO ON, 1024px additional-light shadows ON.
    /// - Showcase_Ultra: Forward+, 1.0x, High SSAO + ScreenSpace DecalFeature, 2048px shadows ON.
    /// Global Volume includes found-footage camcorder optics (ACES, Contrast +14, Saturation -8,
    /// Bloom Threshold 0.95 / Intensity 0.28 / Scatter 0.68, Chromatic Aberration 0.07, FilmGrain 0.16).
    /// </summary>
    public static class UrpSetupBuilder
    {
        public const string UrpDir = "Assets/Settings/URP";
        public const string BalancedAssetPath = UrpDir + "/URP_A71_Balanced.asset";
        public const string BalancedRendererPath = UrpDir + "/Renderer_A71_Balanced.asset";
        public const string HighAssetPath = UrpDir + "/URP_A71_High.asset";
        public const string HighRendererPath = UrpDir + "/Renderer_A71_High.asset";
        public const string UltraAssetPath = UrpDir + "/URP_Showcase_Ultra.asset";
        public const string UltraRendererPath = UrpDir + "/Renderer_Showcase_Ultra.asset";
        public const string VolumeProfilePath = UrpDir + "/GlobalVolumeProfile.asset";

        public struct UrpPresetBundle
        {
            public UniversalRenderPipelineAsset Balanced;
            public UniversalRenderPipelineAsset High;
            public UniversalRenderPipelineAsset Ultra;
            public VolumeProfile GlobalVolume;
        }

        [MenuItem("Backrooms/Build URP Forward+ Presets")]
        public static UrpPresetBundle EnsureAllPresets()
        {
            Directory.CreateDirectory(UrpDir);

            UrpPresetBundle bundle;
            // Balanced: zero DepthNormals prepass, zero additional-light shadow pass, 512px cookie atlas
            bundle.Balanced = CreateOrUpdatePreset(
                BalancedAssetPath,
                BalancedRendererPath,
                "URP_A71_Balanced",
                "Renderer_A71_Balanced",
                renderScale: 0.85f,
                shadowResolution: 512,
                additionalShadowRes: 512,
                additionalCookieRes: 512,
                enableAdditionalLightShadows: false,
                shadowDistance: 16f,
                shadowCascades: 1,
                enableDepthTexture: false,
                enableSsao: false,
                ssaoDownsample: true,
                ssaoIntensity: 0.45f,
                ssaoRadius: 0.35f,
                ssaoQualityLevel: 0,
                useDecalFeature: false);

            // High: native 1.0x + half-res SSAO ON + flashlight soft shadows
            bundle.High = CreateOrUpdatePreset(
                HighAssetPath,
                HighRendererPath,
                "URP_A71_High",
                "Renderer_A71_High",
                renderScale: 1.0f,
                shadowResolution: 1024,
                additionalShadowRes: 1024,
                additionalCookieRes: 512,
                enableAdditionalLightShadows: true,
                shadowDistance: 20f,
                shadowCascades: 1,
                enableDepthTexture: true,
                enableSsao: true,
                ssaoDownsample: true,
                ssaoIntensity: 0.48f,
                ssaoRadius: 0.34f,
                ssaoQualityLevel: 1,
                useDecalFeature: false);

            // Ultra: full showcase (SSAO High + ScreenSpace Decals + 2048px shadows)
            bundle.Ultra = CreateOrUpdatePreset(
                UltraAssetPath,
                UltraRendererPath,
                "URP_Showcase_Ultra",
                "Renderer_Showcase_Ultra",
                renderScale: 1.0f,
                shadowResolution: 2048,
                additionalShadowRes: 2048,
                additionalCookieRes: 1024,
                enableAdditionalLightShadows: true,
                shadowDistance: 26f,
                shadowCascades: 2,
                enableDepthTexture: true,
                enableSsao: true,
                ssaoDownsample: false,
                ssaoIntensity: 0.55f,
                ssaoRadius: 0.36f,
                ssaoQualityLevel: 2,
                useDecalFeature: true);

            bundle.GlobalVolume = CreateOrUpdateGlobalVolumeProfile();

            GraphicsSettings.defaultRenderPipeline = bundle.Balanced;
            AssignQualitySettings(bundle);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[Backrooms: Unlisted] Phase 1 URP Forward+ presets built (Balanced: 0.85x, NO Depth prepass, SSAO OFF, AdditionalLightShadows OFF, Cookie 512px).");
            return bundle;
        }

        private static UniversalRenderPipelineAsset CreateOrUpdatePreset(
            string assetPath,
            string rendererPath,
            string assetName,
            string rendererName,
            float renderScale,
            int shadowResolution,
            int additionalShadowRes,
            int additionalCookieRes,
            bool enableAdditionalLightShadows,
            float shadowDistance,
            int shadowCascades,
            bool enableDepthTexture,
            bool enableSsao,
            bool ssaoDownsample,
            float ssaoIntensity,
            float ssaoRadius,
            int ssaoQualityLevel,
            bool useDecalFeature)
        {
            if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            if (AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath) != null)
                AssetDatabase.DeleteAsset(rendererPath);

            UniversalRendererData rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.name = rendererName;
            rendererData.renderingMode = RenderingMode.ForwardPlus;
            rendererData.depthPrimingMode = DepthPrimingMode.Disabled;
            rendererData.copyDepthMode = CopyDepthMode.AfterTransparents;
            rendererData.intermediateTextureMode = IntermediateTextureMode.Auto;
            AssetDatabase.CreateAsset(rendererData, rendererPath);

            if (enableSsao)
            {
                AddSsaoFeature(rendererData, ssaoDownsample, ssaoIntensity, ssaoRadius, ssaoQualityLevel);
            }
            if (useDecalFeature)
            {
                AddDecalFeature(rendererData);
            }

            EditorUtility.SetDirty(rendererData);
            AssetDatabase.SaveAssets();

            UniversalRenderPipelineAsset urp = UniversalRenderPipelineAsset.Create(rendererData);
            urp.name = assetName;
            urp.renderScale = renderScale;
            urp.shadowDistance = shadowDistance;
            urp.shadowCascadeCount = shadowCascades;
            urp.supportsHDR = true;
            urp.msaaSampleCount = 1;
            urp.useSRPBatcher = true;
            urp.supportsCameraOpaqueTexture = false;
            urp.supportsCameraDepthTexture = enableDepthTexture;

            SerializedObject so = new SerializedObject(urp);
            SetIntProp(so, "m_UpscalingFilter", 0); // Auto / Bilinear
            SetIntProp(so, "m_StoreActionsOptimization", 0); // Auto
            SetIntProp(so, "m_MainLightRenderingMode", 1); // PerPixel
            SetBoolProp(so, "m_MainLightShadowsSupported", true);
            SetIntProp(so, "m_MainLightShadowmapResolution", shadowResolution);
            SetIntProp(so, "m_AdditionalLightsRenderingMode", 1); // PerPixel (Forward+ clustered)
            // Flashlight shadow pass enabled on High/Ultra only; disabled on A71_Balanced for 60 FPS headroom
            SetBoolProp(so, "m_AdditionalLightShadowsSupported", enableAdditionalLightShadows);
            SetIntProp(so, "m_AdditionalLightsShadowmapResolution", additionalShadowRes);
            SetIntProp(so, "m_AdditionalLightsShadowResolutionTierLow", 512);
            SetIntProp(so, "m_AdditionalLightsShadowResolutionTierMedium", 1024);
            SetIntProp(so, "m_AdditionalLightsShadowResolutionTierHigh", Mathf.Max(1024, additionalShadowRes));
            SetIntProp(so, "m_AdditionalLightsCookieResolution", additionalCookieRes);
            SetIntProp(so, "m_SoftShadowQuality", shadowResolution <= 512 ? 1 : 2); // Low/Medium PCF
            SetIntProp(so, "m_VolumeFrameworkUpdateMode", 1); // ViaScripting
            SetBoolProp(so, "m_EnableLODCrossFade", false);
            SetIntProp(so, "m_DefaultRendererIndex", 0);
            so.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.CreateAsset(urp, assetPath);
            EditorUtility.SetDirty(urp);
            return urp;
        }

        private static void AddSsaoFeature(
            UniversalRendererData rendererData,
            bool downsample,
            float intensity,
            float radius,
            int qualityLevel)
        {
            Type ssaoType = typeof(UniversalRendererData).Assembly.GetType(
                "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
            if (ssaoType == null) return;

            ScriptableRendererFeature feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(ssaoType);
            feature.name = "SSAO";
            feature.SetActive(true);
            AssetDatabase.AddObjectToAsset(feature, rendererData);
            AttachRendererFeatureToData(rendererData, feature);

            SerializedObject fso = new SerializedObject(feature);
            SerializedProperty settings = fso.FindProperty("m_Settings");
            if (settings != null)
            {
                SetRelativeBool(settings, "Downsample", downsample);
                SetRelativeBool(settings, "AfterOpaque", false);
                SetRelativeFloat(settings, "Intensity", intensity);
                SetRelativeFloat(settings, "DirectLightingStrength", 0.20f);
                SetRelativeFloat(settings, "Radius", radius);
                SetRelativeEnumIfExists(settings, "Source", 0); // Depth
                SetRelativeEnumIfExists(settings, "NormalSamples", qualityLevel == 0 ? 0 : (qualityLevel == 1 ? 1 : 2));
                SetRelativeEnumIfExists(settings, "Samples", qualityLevel == 0 ? 0 : (qualityLevel == 1 ? 1 : 2));
                SetRelativeIntIfExists(settings, "SampleCount", qualityLevel == 0 ? 4 : (qualityLevel == 1 ? 8 : 12));
                SetRelativeFloat(settings, "Falloff", 60f);
            }
            fso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(feature);
        }

        private static void AddDecalFeature(UniversalRendererData rendererData)
        {
            Type decalType = typeof(UniversalRendererData).Assembly.GetType(
                "UnityEngine.Rendering.Universal.DecalRendererFeature");
            if (decalType == null) return;

            ScriptableRendererFeature feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(decalType);
            feature.name = "Decals_ScreenSpace";
            feature.SetActive(true);
            AssetDatabase.AddObjectToAsset(feature, rendererData);
            AttachRendererFeatureToData(rendererData, feature);

            SerializedObject fso = new SerializedObject(feature);
            SerializedProperty settings = fso.FindProperty("m_Settings");
            if (settings != null)
            {
                SetRelativeEnumIfExists(settings, "technique", 2);
                SetRelativeFloat(settings, "maxDrawDistance", 28f);
            }
            fso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(feature);
        }

        private static void AttachRendererFeatureToData(UniversalRendererData rendererData, ScriptableRendererFeature feature)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

            SerializedObject so = new SerializedObject(rendererData);
            SerializedProperty listProp = so.FindProperty("m_RendererFeatures");
            SerializedProperty mapProp = so.FindProperty("m_RendererFeatureMap");
            if (listProp != null)
            {
                int idx = listProp.arraySize;
                listProp.InsertArrayElementAtIndex(idx);
                listProp.GetArrayElementAtIndex(idx).objectReferenceValue = feature;
            }
            if (mapProp != null)
            {
                int idx = mapProp.arraySize;
                mapProp.InsertArrayElementAtIndex(idx);
                mapProp.GetArrayElementAtIndex(idx).longValue = localId;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            MethodInfo validate = typeof(ScriptableRendererData).GetMethod("Validate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            validate?.Invoke(rendererData, null);
        }

        private static VolumeProfile CreateOrUpdateGlobalVolumeProfile()
        {
            if (AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath) != null)
                AssetDatabase.DeleteAsset(VolumeProfilePath);

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "GlobalVolumeProfile";
            AssetDatabase.CreateAsset(profile, VolumeProfilePath);

            // ACES Filmic Tonemapping
            Tonemapping tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.overrideState = true;
            tonemapping.mode.value = TonemappingMode.ACES;
            AssetDatabase.AddObjectToAsset(tonemapping, profile);

            // Soft ceiling diffuser glow (HQ filtering OFF for Adreno 618)
            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 0.95f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.28f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.68f;
            bloom.highQualityFiltering.overrideState = true;
            bloom.highQualityFiltering.value = false;
            AssetDatabase.AddObjectToAsset(bloom, profile);

            // Found-footage contrast & A24 archival yellow balance
            ColorAdjustments ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.overrideState = true;
            ca.postExposure.value = 0.14f;
            ca.contrast.overrideState = true;
            ca.contrast.value = 14f;
            ca.saturation.overrideState = true;
            ca.saturation.value = -8f;
            ca.colorFilter.overrideState = true;
            ca.colorFilter.value = new Color(1.0f, 0.96f, 0.87f, 1f);
            AssetDatabase.AddObjectToAsset(ca, profile);

            // Subtle camcorder lens chromatic aberration (single uber pass, near zero cost)
            ChromaticAberration chroma = profile.Add<ChromaticAberration>(true);
            chroma.intensity.overrideState = true;
            chroma.intensity.value = 0.07f;
            AssetDatabase.AddObjectToAsset(chroma, profile);

            // Subtle lens vignette
            Vignette vignette = profile.Add<Vignette>(true);
            vignette.intensity.overrideState = true;
            vignette.intensity.value = 0.24f;
            vignette.smoothness.overrideState = true;
            vignette.smoothness.value = 0.50f;
            AssetDatabase.AddObjectToAsset(vignette, profile);

            // Thin 1 CMOS grain
            FilmGrain grain = profile.Add<FilmGrain>(true);
            grain.type.overrideState = true;
            grain.type.value = FilmGrainLookup.Thin1;
            grain.intensity.overrideState = true;
            grain.intensity.value = 0.16f;
            grain.response.overrideState = true;
            grain.response.value = 0.8f;
            AssetDatabase.AddObjectToAsset(grain, profile);

            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static void AssignQualitySettings(UrpPresetBundle bundle)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if (assets == null || assets.Length == 0)
            {
                QualitySettings.renderPipeline = bundle.Balanced;
                return;
            }

            SerializedObject qso = new SerializedObject(assets[0]);
            SerializedProperty qList = qso.FindProperty("m_QualitySettings");
            if (qList != null && qList.arraySize > 0)
            {
                for (int i = 0; i < qList.arraySize; i++)
                {
                    SerializedProperty elem = qList.GetArrayElementAtIndex(i);
                    SerializedProperty rpProp = elem.FindPropertyRelative("customRenderPipeline");
                    if (rpProp != null)
                    {
                        if (i == 0) rpProp.objectReferenceValue = bundle.Balanced;
                        else if (i == 1) rpProp.objectReferenceValue = bundle.High;
                        else if (i == 2) rpProp.objectReferenceValue = bundle.Ultra;
                        else rpProp.objectReferenceValue = bundle.Balanced;
                    }
                }
            }
            SerializedProperty cur = qso.FindProperty("m_CurrentQuality");
            if (cur != null) cur.intValue = 0;
            qso.ApplyModifiedPropertiesWithoutUndo();

            QualitySettings.SetQualityLevel(0, true);
            QualitySettings.renderPipeline = bundle.Balanced;
            QualitySettings.vSyncCount = 0;
        }

        private static void SetIntProp(SerializedObject so, string name, int value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null)
            {
                if (p.propertyType == SerializedPropertyType.Enum) p.enumValueIndex = Mathf.Clamp(value, 0, Math.Max(0, p.enumNames.Length - 1));
                else p.intValue = value;
            }
        }

        private static void SetBoolProp(SerializedObject so, string name, bool value)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p != null) p.boolValue = value;
        }

        private static void SetRelativeBool(SerializedProperty parent, string name, bool value)
        {
            SerializedProperty p = parent.FindPropertyRelative(name);
            if (p != null) p.boolValue = value;
        }

        private static void SetRelativeFloat(SerializedProperty parent, string name, float value)
        {
            SerializedProperty p = parent.FindPropertyRelative(name);
            if (p != null) p.floatValue = value;
        }

        private static void SetRelativeIntIfExists(SerializedProperty parent, string name, int value)
        {
            SerializedProperty p = parent.FindPropertyRelative(name);
            if (p != null && p.propertyType == SerializedPropertyType.Integer) p.intValue = value;
        }

        private static void SetRelativeEnumIfExists(SerializedProperty parent, string name, int value)
        {
            SerializedProperty p = parent.FindPropertyRelative(name);
            if (p != null)
            {
                if (p.propertyType == SerializedPropertyType.Enum && p.enumNames.Length > 0)
                    p.enumValueIndex = Mathf.Clamp(value, 0, p.enumNames.Length - 1);
                else if (p.propertyType == SerializedPropertyType.Integer)
                    p.intValue = value;
            }
        }
    }
}
