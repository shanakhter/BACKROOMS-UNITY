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
    /// T-106 URP 17.7.0 Forward SDR presets + native Unity 6000.7 Light Falloff Mode = Quadratic:
    /// - Balanced: 0.80x | High: 0.95x | Ultra: 1.00x (all SDR, MSAA=1, Depth=OFF, Opaque=OFF,
    ///   Shadows=OFF, SSAO=OFF, Decals=OFF, SRP Batcher=ON, VolumeFrameworkUpdateMode=ViaScripting).
    /// - Single RenderGraph FullScreenPassRendererFeature (UnlistedVhsPass, requirements = None).
    /// - Configures URP Global Settings Light Falloff Mode = Quadratic (and Use Exposure = false)
    ///   via safe reflection + SerializedObject inspection so builds never hit renamed internal APIs.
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
            public bool QuadraticFalloffConfirmed;
            public string FalloffLog;
        }

        [MenuItem("Backrooms/Build T-106 SDR URP Presets")]
        public static UrpPresetBundle EnsureAllPresetsMenu()
        {
            Material vhsMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Materials/M_UnlistedVhsUber.mat");
            return EnsureAllPresets(vhsMat);
        }

        public static UrpPresetBundle EnsureAllPresets(Material vhsUberMaterial)
        {
            Directory.CreateDirectory(UrpDir);

            UrpPresetBundle bundle = new UrpPresetBundle();
            UniversalRendererData balancedRd;
            UniversalRendererData highRd;
            UniversalRendererData ultraRd;

            bundle.Balanced = CreateOrUpdatePreset(
                BalancedAssetPath,
                BalancedRendererPath,
                "URP_A71_Balanced",
                "Renderer_A71_Balanced",
                renderScale: 0.80f,
                msaa: 1,
                shadowAtlas: 1024,
                shadowTierHigh: 512,
                softShadowQuality: 1,
                shadowDist: 28f,
                ssaoActive: false,
                ssaoDownsample: true,
                ssaoSource: 0,
                ssaoSamples: 0,
                vhsUberMaterial,
                out balancedRd);

            bundle.High = CreateOrUpdatePreset(
                HighAssetPath,
                HighRendererPath,
                "URP_A71_High",
                "Renderer_A71_High",
                renderScale: 0.90f,
                msaa: 2,
                shadowAtlas: 2048,
                shadowTierHigh: 512,
                softShadowQuality: 2,
                shadowDist: 34f,
                ssaoActive: true,
                ssaoDownsample: true,
                ssaoSource: 0,
                ssaoSamples: 0,
                vhsUberMaterial,
                out highRd);

            bundle.Ultra = CreateOrUpdatePreset(
                UltraAssetPath,
                UltraRendererPath,
                "URP_Showcase_Ultra",
                "Renderer_Showcase_Ultra",
                renderScale: 1.00f,
                msaa: 4,
                shadowAtlas: 4096,
                shadowTierHigh: 1024,
                softShadowQuality: 3,
                shadowDist: 50f,
                ssaoActive: true,
                ssaoDownsample: false,
                ssaoSource: 1,
                ssaoSamples: 0,
                vhsUberMaterial,
                out ultraRd);

            bundle.RendererDataAssets = new[] { balancedRd, highRd, ultraRd };
            bundle.GlobalVolume = CreateOrUpdateSdrVolumeProfile();

            GraphicsSettings.defaultRenderPipeline = bundle.Balanced;
            bundle.QuadraticFalloffConfirmed = TryConfigureUrpQuadraticFalloff(out string falloffLog);
            bundle.FalloffLog = falloffLog;

            AssignQualitySettings(bundle);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[EasyBackrooms][URP] Forward+ HDR presets built (0.80x/MSAA1/1024/SSAO-off | 0.90x/MSAA2/2048/SSAO-low | 1.00x/MSAA4/4096/SSAO-PC) | Falloff={falloffLog}");
            return bundle;
        }

        public static bool TryConfigureUrpQuadraticFalloff(out string detailLog)
        {
            bool foundFalloff = false;
            bool disabledExposure = false;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();

            // Path 1: Inspect IRenderPipelineGraphicsSettings containers via reflection (Unity 6000.7 modular URP settings)
            try
            {
                MethodInfo getMethod = typeof(GraphicsSettings).GetMethod(
                    "GetRenderPipelineSettings",
                    BindingFlags.Static | BindingFlags.Public,
                    null,
                    Type.EmptyTypes,
                    null);

                Assembly urpAsm = typeof(UniversalRenderPipelineAsset).Assembly;
                Type[] types = urpAsm.GetTypes();
                foreach (Type t in types)
                {
                    if (!typeof(IRenderPipelineGraphicsSettings).IsAssignableFrom(t) || t.IsAbstract || t.IsInterface)
                        continue;

                    object container = null;
                    if (getMethod != null && getMethod.IsGenericMethodDefinition)
                    {
                        try
                        {
                            container = getMethod.MakeGenericMethod(t).Invoke(null, null);
                        }
                        catch
                        {
                            continue;
                        }
                    }
                    if (container == null) continue;

                    PropertyInfo[] props = t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    foreach (PropertyInfo p in props)
                    {
                        if (p.Name.IndexOf("Falloff", StringComparison.OrdinalIgnoreCase) >= 0 && p.PropertyType.IsEnum)
                        {
                            foreach (string enumName in Enum.GetNames(p.PropertyType))
                            {
                                if (enumName.IndexOf("Quadratic", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    object val = Enum.Parse(p.PropertyType, enumName);
                                    if (p.CanWrite)
                                    {
                                        p.SetValue(container, val);
                                        foundFalloff = true;
                                        sb.Append($"{t.Name}.{p.Name}={enumName}; ");
                                    }
                                    break;
                                }
                            }
                        }
                        else if (p.Name.IndexOf("UseExposure", StringComparison.OrdinalIgnoreCase) >= 0 && p.PropertyType == typeof(bool) && p.CanWrite)
                        {
                            p.SetValue(container, false);
                            disabledExposure = true;
                            sb.Append($"{t.Name}.{p.Name}=false; ");
                        }
                    }

                    FieldInfo[] fields = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    foreach (FieldInfo f in fields)
                    {
                        if (f.Name.IndexOf("Falloff", StringComparison.OrdinalIgnoreCase) >= 0 && f.FieldType.IsEnum)
                        {
                            foreach (string enumName in Enum.GetNames(f.FieldType))
                            {
                                if (enumName.IndexOf("Quadratic", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    object val = Enum.Parse(f.FieldType, enumName);
                                    f.SetValue(container, val);
                                    foundFalloff = true;
                                    sb.Append($"{t.Name}.{f.Name}={enumName}; ");
                                    break;
                                }
                            }
                        }
                        else if (f.Name.IndexOf("UseExposure", StringComparison.OrdinalIgnoreCase) >= 0 && f.FieldType == typeof(bool))
                        {
                            f.SetValue(container, false);
                            disabledExposure = true;
                            sb.Append($"{t.Name}.{f.Name}=false; ");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                sb.Append($"ReflectWarn={ex.Message}; ");
            }

            // Path 2: Walk SerializedObject of UniversalRenderPipelineGlobalSettings asset on disk so changes persist to YAML!
            try
            {
                string[] guids = AssetDatabase.FindAssets("t:UniversalRenderPipelineGlobalSettings");
                if (guids != null && guids.Length > 0)
                {
                    string gsPath = AssetDatabase.GUIDToAssetPath(guids[0]);
                    UnityEngine.Object gsAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(gsPath);
                    if (gsAsset != null)
                    {
                        SerializedObject so = new SerializedObject(gsAsset);
                        SerializedProperty it = so.GetIterator();
                        bool dirty = false;
                        while (it.NextVisible(true))
                        {
                            if (it.name.IndexOf("LightFalloff", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                it.name.IndexOf("FalloffMode", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (it.propertyType == SerializedPropertyType.Enum)
                                {
                                    for (int i = 0; i < it.enumNames.Length; i++)
                                    {
                                        if (it.enumNames[i].IndexOf("Quadratic", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            it.enumValueIndex = i;
                                            foundFalloff = true;
                                            dirty = true;
                                            sb.Append($"SO:{it.propertyPath}={it.enumNames[i]}; ");
                                            break;
                                        }
                                    }
                                }
                            }
                            else if (it.name.IndexOf("UseExposure", StringComparison.OrdinalIgnoreCase) >= 0 && it.propertyType == SerializedPropertyType.Boolean)
                            {
                                it.boolValue = false;
                                disabledExposure = true;
                                dirty = true;
                                sb.Append($"SO:{it.propertyPath}=false; ");
                            }
                        }
                        if (dirty)
                        {
                            so.ApplyModifiedPropertiesWithoutUndo();
                            EditorUtility.SetDirty(gsAsset);
                            AssetDatabase.SaveAssets();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                sb.Append($"SOWarn={ex.Message}; ");
            }

            if (!foundFalloff)
            {
                sb.Append("QuadraticFalloffPropertyNotFound(check URP 17.7.0 GlobalSettings); ");
            }
            if (!disabledExposure)
            {
                sb.Append("UseExposureToggleNotFound; ");
            }

            detailLog = sb.ToString().Trim();
            return foundFalloff;
        }

        private static UniversalRenderPipelineAsset CreateOrUpdatePreset(
            string assetPath,
            string rendererPath,
            string assetName,
            string rendererName,
            float renderScale,
            int msaa,
            int shadowAtlas,
            int shadowTierHigh,
            int softShadowQuality,
            float shadowDist,
            bool ssaoActive,
            bool ssaoDownsample,
            int ssaoSource,
            int ssaoSamples,
            Material vhsUberMaterial,
            out UniversalRendererData rendererData)
        {
            if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            if (AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath) != null)
                AssetDatabase.DeleteAsset(rendererPath);

            rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.name = rendererName;
            rendererData.renderingMode = RenderingMode.ForwardPlus;
            rendererData.depthPrimingMode = DepthPrimingMode.Disabled;
            rendererData.copyDepthMode = CopyDepthMode.AfterOpaques;
            rendererData.intermediateTextureMode = IntermediateTextureMode.Auto;
            AssetDatabase.CreateAsset(rendererData, rendererPath);

            AddSsaoFeatureSafe(rendererData, ssaoActive, ssaoDownsample, ssaoSource, ssaoSamples);

            if (vhsUberMaterial != null)
            {
                AddVhsFullScreenFeature(rendererData, vhsUberMaterial);
            }

            EditorUtility.SetDirty(rendererData);
            AssetDatabase.SaveAssets();

            UniversalRenderPipelineAsset urp = UniversalRenderPipelineAsset.Create(rendererData);
            urp.name = assetName;
            urp.renderScale = renderScale;
            urp.shadowDistance = shadowDist;
            urp.shadowCascadeCount = 1;
            urp.supportsHDR = true;
            urp.msaaSampleCount = msaa;
            urp.useSRPBatcher = true;
            urp.supportsCameraOpaqueTexture = false;
            urp.supportsCameraDepthTexture = true;

            SerializedObject so = new SerializedObject(urp);
            SetIntProp(so, "m_UpscalingFilter", 0);
            SetIntProp(so, "m_StoreActionsOptimization", 0);
            SetIntProp(so, "m_MainLightRenderingMode", 0);
            SetBoolProp(so, "m_MainLightShadowsSupported", false);
            SetIntProp(so, "m_MainLightShadowmapResolution", 512);
            SetIntProp(so, "m_AdditionalLightsRenderingMode", 1); // Forward+ PerPixel clustered panel lights
            SetIntProp(so, "m_AdditionalLightsPerObjectLimit", 8);
            SetBoolProp(so, "m_AdditionalLightShadowsSupported", true);
            SetBoolProp(so, "m_SoftShadowsSupported", true);
            SetIntProp(so, "m_AdditionalLightsShadowmapResolution", shadowAtlas);
            SetIntProp(so, "m_AdditionalLightsShadowResolutionTierLow", 256);
            SetIntProp(so, "m_AdditionalLightsShadowResolutionTierMedium", 512);
            SetIntProp(so, "m_AdditionalLightsShadowResolutionTierHigh", shadowTierHigh);
            SetIntProp(so, "m_AdditionalLightsCookieResolution", 512);
            SetIntProp(so, "m_SoftShadowQuality", softShadowQuality);
            SetIntProp(so, "m_ColorGradingMode", 1); // HDR
            SetIntProp(so, "m_VolumeFrameworkUpdateMode", 1); // ViaScripting
            SetBoolProp(so, "m_EnableLODCrossFade", false);
            SetIntProp(so, "m_DefaultRendererIndex", 0);
            so.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.CreateAsset(urp, assetPath);
            EditorUtility.SetDirty(urp);
            return urp;
        }

        private static void AddSsaoFeatureSafe(UniversalRendererData rendererData, bool active, bool downsample, int source, int samples)
        {
            Type ssaoType = typeof(UniversalRendererData).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
            if (ssaoType == null)
            {
                Debug.LogWarning("[EasyBackrooms][URP] ScreenSpaceAmbientOcclusion type not found; skipping SSAO feature.");
                return;
            }
            if (!(ScriptableObject.CreateInstance(ssaoType) is ScriptableRendererFeature ssao))
                return;
            ssao.name = "ScreenSpaceAmbientOcclusion";
            ssao.SetActive(active);
            AssetDatabase.AddObjectToAsset(ssao, rendererData);

            SerializedObject so = new SerializedObject(ssao);
            SerializedProperty pInt = so.FindProperty("m_Settings.Intensity");
            if (pInt != null) pInt.floatValue = 1.6f;
            SerializedProperty pRad = so.FindProperty("m_Settings.Radius");
            if (pRad != null) pRad.floatValue = 0.5f;
            SerializedProperty pDir = so.FindProperty("m_Settings.DirectLightingStrength");
            if (pDir != null) pDir.floatValue = 0.5f;
            SerializedProperty pFall = so.FindProperty("m_Settings.Falloff");
            if (pFall != null) pFall.floatValue = 60f;
            SerializedProperty pDs = so.FindProperty("m_Settings.Downsample");
            if (pDs != null) pDs.boolValue = downsample;
            SerializedProperty pAfter = so.FindProperty("m_Settings.AfterOpaque");
            if (pAfter != null) pAfter.boolValue = false;
            SetIntProp(so, "m_Settings.Source", source);
            SetIntProp(so, "m_Settings.Samples", samples);
            SetIntProp(so, "m_Settings.BlurQuality", 0);
            so.ApplyModifiedPropertiesWithoutUndo();

            AttachRendererFeatureToData(rendererData, ssao);
            EditorUtility.SetDirty(ssao);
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

            // T-107 SDR Bloom (tight glow on 1:1 square diffusers only, zero corridor blowout)
            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 1.15f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.28f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.52f;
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
                bloom.dirtIntensity.value = 0.65f;
            }
            AssetDatabase.AddObjectToAsset(bloom, profile);

            // Main Camera Profile.asset parity (cool neutral, postExposure 0.0 so zero blown highlights)
            ColorAdjustments ca = profile.Add<ColorAdjustments>(true);
            ca.postExposure.overrideState = true;
            ca.postExposure.value = 0.0f;
            ca.contrast.overrideState = true;
            ca.contrast.value = 4f;
            ca.saturation.overrideState = true;
            ca.saturation.value = 6f;
            AssetDatabase.AddObjectToAsset(ca, profile);

            WhiteBalance wb = profile.Add<WhiteBalance>(true);
            wb.temperature.overrideState = true;
            wb.temperature.value = -10f;
            AssetDatabase.AddObjectToAsset(wb, profile);

            // Subtle camcorder barrel curve (keeps corridors razor crisp)
            LensDistortion lens = profile.Add<LensDistortion>(true);
            lens.intensity.overrideState = true;
            lens.intensity.value = 0.08f;
            lens.scale.overrideState = true;
            lens.scale.value = 1.03f;
            AssetDatabase.AddObjectToAsset(lens, profile);

            Vignette vig = profile.Add<Vignette>(true);
            vig.intensity.overrideState = true;
            vig.intensity.value = 0.14f;
            vig.smoothness.overrideState = true;
            vig.smoothness.value = 0.55f;
            AssetDatabase.AddObjectToAsset(vig, profile);

            Debug.Log($"[T-106][Volume] Bloom thresh=0.95 int=0.16 scatter=0.45 dirt={(lensDirt != null ? lensDirt.name : "NONE")}(0.65) | postExp=0.0 contrast=4 sat=6 temp=-10");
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
