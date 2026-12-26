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
    /// Creates the three Unity 6 URP Forward+ quality presets (A71_Balanced default,
    /// A71_High, Showcase_Ultra) plus the lightweight A24 Global Volume profile,
    /// assigns them to GraphicsSettings and QualitySettings, and returns them for
    /// runtime debug switching on Samsung Galaxy A71 4G (Adreno 618).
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
            bundle.Balanced = CreateOrUpdatePreset(
                BalancedAssetPath,
                BalancedRendererPath,
                "URP_A71_Balanced",
                "Renderer_A71_Balanced",
                renderScale: 0.85f,
                shadowResolution: 1024,
                shadowDistance: 18f,
                shadowCascades: 1,
                ssaoDownsample: true,
                ssaoIntensity: 0.45f,
                ssaoRadius: 0.35f,
                ssaoQualityLevel: 0, // Low/Med
                useDecalFeature: true);

            bundle.High = CreateOrUpdatePreset(
                HighAssetPath,
                HighRendererPath,
                "URP_A71_High",
                "Renderer_A71_High",
                renderScale: 1.0f,
                shadowResolution: 1024,
                shadowDistance: 22f,
                shadowCascades: 1,
                ssaoDownsample: true,
                ssaoIntensity: 0.50f,
                ssaoRadius: 0.35f,
                ssaoQualityLevel: 1, // Medium
                useDecalFeature: true);

            bundle.Ultra = CreateOrUpdatePreset(
                UltraAssetPath,
                UltraRendererPath,
                "URP_Showcase_Ultra",
                "Renderer_Showcase_Ultra",
                renderScale: 1.0f,
                shadowResolution: 2048,
                shadowDistance: 28f,
                shadowCascades: 2,
                ssaoDownsample: false,
                ssaoIntensity: 0.58f,
                ssaoRadius: 0.38f,
                ssaoQualityLevel: 2, // High
                useDecalFeature: true);

            bundle.GlobalVolume = CreateOrUpdateGlobalVolumeProfile();

            GraphicsSettings.defaultRenderPipeline = bundle.Balanced;
            AssignQualitySettings(bundle);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[Backrooms: Unlisted] URP Forward+ presets built and assigned (default: A71_Balanced @ 0.85x).");
            return bundle;
        }

        private static UniversalRenderPipelineAsset CreateOrUpdatePreset(
            string assetPath,
            string rendererPath,
            string assetName,
            string rendererName,
            float renderScale,
            int shadowResolution,
            float shadowDistance,
            int shadowCascades,
            bool ssaoDownsample,
            float ssaoIntensity,
            float ssaoRadius,
            int ssaoQualityLevel,
            bool useDecalFeature)
        {
            // Recreate cleanly if missing so headless CI always generates fresh valid sub-assets.
            if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath) != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }
            if (AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath) != null)
            {
                AssetDatabase.DeleteAsset(rendererPath);
            }

            UniversalRendererData rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.name = rendererName;
            rendererData.renderingMode = RenderingMode.ForwardPlus;
            rendererData.depthPrimingMode = DepthPrimingMode.Disabled;
            rendererData.copyDepthMode = CopyDepthMode.AfterTransparents;
            rendererData.intermediateTextureMode = IntermediateTextureMode.Auto;
            AssetDatabase.CreateAsset(rendererData, rendererPath);

            // 1) Screen Space Ambient Occlusion (crisp wall-to-carpet contact shadows)
            AddSsaoFeature(rendererData, ssaoDownsample, ssaoIntensity, ssaoRadius, ssaoQualityLevel);

            // 2) Decal Renderer Feature (Screen Space — avoids mobile DBuffer overhead)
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
            urp.supportsCameraDepthTexture = true; // Needed for Screen Space SSAO & Decals

            SerializedObject so = new SerializedObject(urp);
            SetIntProp(so, "m_UpscalingFilter", 0); // Auto / Bilinear
            SetIntProp(so, "m_StoreActionsOptimization", 0); // Auto
            SetIntProp(so, "m_MainLightRenderingMode", 1); // PerPixel
            SetBoolProp(so, "m_MainLightShadowsSupported", true);
            SetIntProp(so, "m_MainLightShadowmapResolution", shadowResolution);
            SetIntProp(so, "m_AdditionalLightsRenderingMode", 1); // PerPixel (Forward+ clustered)
            SetBoolProp(so, "m_AdditionalLightShadowsSupported", false);
            SetIntProp(so, "m_AdditionalLightsCookieResolution", 1024);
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
            if (ssaoType == null)
            {
                Debug.LogWarning("[Backrooms: Unlisted] ScreenSpaceAmbientOcclusion type not found in URP assembly.");
                return;
            }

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
                // NormalSamples: 0=Low, 1=Medium, 2=High (only valid if present in this URP version)
                SetRelativeEnumIfExists(settings, "Source", 0); // Depth (lighter than DepthNormals prepass on mobile)
                SetRelativeEnumIfExists(settings, "NormalSamples", qualityLevel == 0 ? 0 : (qualityLevel == 1 ? 1 : 2));
                // SampleCount / Samples (URP 17 may use Samples enum or SampleCount int)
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
            if (decalType == null)
            {
                Debug.LogWarning("[Backrooms: Unlisted] DecalRendererFeature type not found in URP assembly.");
                return;
            }

            ScriptableRendererFeature feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(decalType);
            feature.name = "Decals_ScreenSpace";
            feature.SetActive(true);
            AssetDatabase.AddObjectToAsset(feature, rendererData);
            AttachRendererFeatureToData(rendererData, feature);

            SerializedObject fso = new SerializedObject(feature);
            SerializedProperty settings = fso.FindProperty("m_Settings");
            if (settings != null)
            {
                // DecalTechniqueOption: 0=Automatic, 1=DBuffer, 2=ScreenSpace
                SetRelativeEnumIfExists(settings, "technique", 2);
                SetRelativeFloat(settings, "maxDrawDistance", 32f);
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
            {
                AssetDatabase.DeleteAsset(VolumeProfilePath);
            }

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "GlobalVolumeProfile";
            AssetDatabase.CreateAsset(profile, VolumeProfilePath);

            // ACES Filmic Tonemapping
            Tonemapping tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.overrideState = true;
            tonemapping.mode.value = TonemappingMode.ACES;
            AssetDatabase.AddObjectToAsset(tonemapping, profile);

            // Subtle fluorescent diffuser Bloom ONLY (HQ filtering OFF for Adreno 618)
            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 1.05f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.22f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.65f;
            bloom.highQualityFiltering.overrideState = true;
            bloom.highQualityFiltering.value = false;
            AssetDatabase.AddObjectToAsset(bloom, profile);

            // A24 archival yellow color grade
            ColorAdjustments ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.overrideState = true;
            ca.postExposure.value = 0.10f;
            ca.contrast.overrideState = true;
            ca.contrast.value = 6f;
            ca.saturation.overrideState = true;
            ca.saturation.value = -10f;
            ca.colorFilter.overrideState = true;
            ca.colorFilter.value = new Color(1.0f, 0.97f, 0.89f, 1f);
            AssetDatabase.AddObjectToAsset(ca, profile);

            // Subtle lens vignette
            Vignette vignette = profile.Add<Vignette>(true);
            vignette.intensity.overrideState = true;
            vignette.intensity.value = 0.22f;
            vignette.smoothness.overrideState = true;
            vignette.smoothness.value = 0.45f;
            AssetDatabase.AddObjectToAsset(vignette, profile);

            // Thin 1 CMOS grain masking 0.85x scale cleanly
            FilmGrain grain = profile.Add<FilmGrain>(true);
            grain.type.overrideState = true;
            grain.type.value = FilmGrainLookup.Thin1;
            grain.intensity.overrideState = true;
            grain.intensity.value = 0.14f;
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
            else Debug.Log($"[UrpSetupBuilder] Property '{name}' not present in this URP version (skipped).");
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
