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
    /// T-104 URP 17.7.0 Forward SDR presets matching Backrooms: Liminality runtime profile:
    /// - ALL presets (Balanced / High / Ultra): SDR (supportsHDR = false), RenderingMode.Forward,
    ///   MSAA = 1, DepthTexture = OFF, OpaqueTexture = OFF, DepthPriming = Disabled,
    ///   MainLightShadows = OFF, AdditionalLightShadows = OFF, Cookie atlas = 256 (unused),
    ///   SSAO = OFF, Decals = OFF, VolumeFrameworkUpdateMode = ViaScripting, SRP Batcher = ON,
    ///   and a single RenderGraph FullScreenPassRendererFeature (UnlistedVhsPass, requirements = None).
    /// - Balanced (default A71): renderScale = 0.80f
    /// - High: renderScale = 0.95f
    /// - Ultra: renderScale = 1.00f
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
            public UniversalRendererData[] RendererDataAssets;
            public VolumeProfile GlobalVolume;
        }

        [MenuItem("Backrooms/Build T-104 SDR URP Presets")]
        public static UrpPresetBundle EnsureAllPresetsMenu()
        {
            Material vhsMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/M_UnlistedVhsUber.mat");
            return EnsureAllPresets(vhsMat);
        }

        public static UrpPresetBundle EnsureAllPresets(Material vhsUberMaterial)
        {
            Directory.CreateDirectory(UrpDir);

            UrpPresetBundle bundle;
            UniversalRendererData balancedRd;
            UniversalRendererData highRd;
            UniversalRendererData ultraRd;

            bundle.Balanced = CreateOrUpdatePreset(
                BalancedAssetPath,
                BalancedRendererPath,
                "URP_A71_Balanced",
                "Renderer_A71_Balanced",
                renderScale: 0.90f,
                vhsUberMaterial,
                out balancedRd);

            bundle.High = CreateOrUpdatePreset(
                HighAssetPath,
                HighRendererPath,
                "URP_A71_High",
                "Renderer_A71_High",
                renderScale: 0.95f,
                vhsUberMaterial,
                out highRd);

            bundle.Ultra = CreateOrUpdatePreset(
                UltraAssetPath,
                UltraRendererPath,
                "URP_Showcase_Ultra",
                "Renderer_Showcase_Ultra",
                renderScale: 1.00f,
                vhsUberMaterial,
                out ultraRd);

            bundle.RendererDataAssets = new[] { balancedRd, highRd, ultraRd };
            bundle.GlobalVolume = CreateOrUpdateSdrVolumeProfile();

            GraphicsSettings.defaultRenderPipeline = bundle.Balanced;
            AssignQualitySettings(bundle);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[Backrooms: Unlisted] T-104 SDR URP Forward presets built (HDR=OFF, Depth=OFF, Opaque=OFF, MSAA=1, Shadows=OFF, SSAO=OFF, Decals=OFF, UnlistedVhsPass=ON).");
            return bundle;
        }

        private static UniversalRenderPipelineAsset CreateOrUpdatePreset(
            string assetPath,
            string rendererPath,
            string assetName,
            string rendererName,
            float renderScale,
            Material vhsUberMaterial,
            out UniversalRendererData rendererData)
        {
            if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            if (AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath) != null)
                AssetDatabase.DeleteAsset(rendererPath);

            rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.name = rendererName;
            rendererData.renderingMode = RenderingMode.Forward;
            rendererData.depthPrimingMode = DepthPrimingMode.Disabled;
            rendererData.copyDepthMode = CopyDepthMode.AfterOpaques;
            rendererData.intermediateTextureMode = IntermediateTextureMode.Auto;
            AssetDatabase.CreateAsset(rendererData, rendererPath);

            if (vhsUberMaterial != null)
            {
                AddVhsFullScreenFeature(rendererData, vhsUberMaterial);
            }

            EditorUtility.SetDirty(rendererData);
            AssetDatabase.SaveAssets();

            UniversalRenderPipelineAsset urp = UniversalRenderPipelineAsset.Create(rendererData);
            urp.name = assetName;
            urp.renderScale = renderScale;
            urp.shadowDistance = 0f;
            urp.shadowCascadeCount = 1;
            urp.supportsHDR = false;
            urp.msaaSampleCount = 1;
            urp.useSRPBatcher = true;
            urp.supportsCameraOpaqueTexture = false;
            urp.supportsCameraDepthTexture = false;

            SerializedObject so = new SerializedObject(urp);
            SetIntProp(so, "m_UpscalingFilter", 0);
            SetIntProp(so, "m_StoreActionsOptimization", 0);
            SetIntProp(so, "m_MainLightRenderingMode", 0); // Disabled / no real-time main light shadows
            SetBoolProp(so, "m_MainLightShadowsSupported", false);
            SetIntProp(so, "m_MainLightShadowmapResolution", 256);
            SetIntProp(so, "m_AdditionalLightsRenderingMode", 1); // PerPixel for 1 dynamic SpotLight
            SetBoolProp(so, "m_AdditionalLightShadowsSupported", false);
            SetIntProp(so, "m_AdditionalLightsShadowmapResolution", 256);
            SetIntProp(so, "m_AdditionalLightsCookieResolution", 256); // Minimum valid URP enum; unused (no cookies)
            SetIntProp(so, "m_SoftShadowQuality", 0);
            SetIntProp(so, "m_VolumeFrameworkUpdateMode", 1); // ViaScripting
            SetBoolProp(so, "m_EnableLODCrossFade", false);
            SetIntProp(so, "m_DefaultRendererIndex", 0);
            so.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.CreateAsset(urp, assetPath);
            EditorUtility.SetDirty(urp);
            return urp;
        }

        private static void AddVhsFullScreenFeature(UniversalRendererData rendererData, Material vhsUberMaterial)
        {
            FullScreenPassRendererFeature feature = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
            feature.name = "UnlistedVhsPass";
            feature.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing;
            feature.fetchColorBuffer = true;
            feature.requirements = ScriptableRenderPassInput.None;
            feature.bindDepthStencilAttachment = false;
            feature.passMaterial = vhsUberMaterial;
            feature.passIndex = 0;
            feature.SetActive(true);

            AssetDatabase.AddObjectToAsset(feature, rendererData);
            AttachRendererFeatureToData(rendererData, feature);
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

        private static VolumeProfile CreateOrUpdateSdrVolumeProfile()
        {
            if (AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath) != null)
                AssetDatabase.DeleteAsset(VolumeProfilePath);

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "GlobalVolumeProfile";
            AssetDatabase.CreateAsset(profile, VolumeProfilePath);

            // T-105c SDR Bloom: crisp pure-white panel glow + subtle lens_dirt.png camcorder glint (zero wall/tile halos!)
            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 0.94f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.26f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.56f;
            bloom.highQualityFiltering.overrideState = true;
            bloom.highQualityFiltering.value = false;
            bloom.downscale.overrideState = true;
            bloom.downscale.value = BloomDownscaleMode.Half;
            bloom.maxIterations.overrideState = true;
            bloom.maxIterations.value = 4;
            Texture2D lensDirt = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/LiminalityPort/Textures/lens_dirt.png");
            if (lensDirt != null)
            {
                bloom.dirtTexture.overrideState = true;
                bloom.dirtTexture.value = lensDirt;
                bloom.dirtIntensity.overrideState = true;
                bloom.dirtIntensity.value = 1.2f;
            }
            AssetDatabase.AddObjectToAsset(bloom, profile);

            // Crisp Liminality-matched cool neutral SDR grading (keeps ceiling cool grey-white & walls vibrant yellow)
            ColorAdjustments ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.overrideState = true;
            ca.postExposure.value = 0.12f;
            ca.contrast.overrideState = true;
            ca.contrast.value = 5f;
            ca.saturation.overrideState = true;
            ca.saturation.value = 6f;
            AssetDatabase.AddObjectToAsset(ca, profile);

            WhiteBalance wb = profile.Add<WhiteBalance>(true);
            wb.temperature.overrideState = true;
            wb.temperature.value = -10f;
            AssetDatabase.AddObjectToAsset(wb, profile);

            // Gentle bodycam barrel curve (lowered from 0.18 -> 0.06 so distant walls stay sharp without bilinear warp blur)
            LensDistortion lens = profile.Add<LensDistortion>(true);
            lens.intensity.overrideState = true;
            lens.intensity.value = 0.06f;
            lens.scale.overrideState = true;
            lens.scale.value = 1.02f;
            AssetDatabase.AddObjectToAsset(lens, profile);

            Vignette vig = profile.Add<Vignette>(true);
            vig.intensity.overrideState = true;
            vig.intensity.value = 0.14f;
            vig.smoothness.overrideState = true;
            vig.smoothness.value = 0.55f;
            AssetDatabase.AddObjectToAsset(vig, profile);

            Debug.Log($"[T-105c][Volume] Bloom threshold=0.94 intensity=0.26 scatter=0.56 dirt={(lensDirt != null ? lensDirt.name : "NONE")}(1.2) | postExposure=0.12 contrast=5 saturation=6 temp=-10");

            // NOTE: Zero Tonemapping, zero DepthOfField, zero MotionBlur, zero FilmGrain (VHS Uber draws grain in 1 pass!)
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
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            QualitySettings.lodBias = 1.5f;
            QualitySettings.maximumLODLevel = 0;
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
    }
}
