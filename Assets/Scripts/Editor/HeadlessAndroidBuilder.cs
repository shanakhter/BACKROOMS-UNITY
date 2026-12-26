using System;
using System.Collections.Generic;
using System.IO;
using SteamAudio;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Backrooms.Runtime.Level0;
using Backrooms.Runtime.Platform;
using Material = UnityEngine.Material;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;
using SerializedObject = UnityEditor.SerializedObject;

namespace Backrooms.Editor
{
    /// <summary>
    /// Phase 1 / T-100 headless Android APK build pipeline:
    /// 1) Runs all 8 PreBuildSelfTests core invariant suites.
    /// 2) Configures Steam Audio Spatializer on ProjectSettings/AudioManager.asset + STEAMAUDIO_ENABLED.
    /// 3) Builds 3 URP Forward+ quality presets + Global Volume profile.
    /// 4) Creates real URP .mat assets for Yasu PBR, ambientCG, Sampler, Flashlight, Beam, Decals.
    /// 5) Registers required shaders in GraphicsSettings AlwaysIncludedShaders (zero pink shaders!).
    /// 6) Runs HazmatOptimizer (3-tier LODGroup prefab) + FlashlightOptimizer (120k -> ~4.5k tris).
    /// 7) Assembles Boot.unity, verifies texture dims / ASTC 6x6 / tri budgets, and builds APK.
    /// </summary>
    public static class HeadlessAndroidBuilder
    {
        public const string GameTitle = "Backrooms: Unlisted";
        public const string AndroidPackageId = "com.backrooms.unlisted";

        private const string ScenePath = "Assets/Scenes/Boot.unity";
        private const string MatsDir = "Assets/Materials/Level0";
        private const string VivoxTempResourcePath = "Assets/Resources/VivoxRuntimeConfig.json";

        public static void BuildApk()
        {
            PreBuildSelfTests.RunAllOrThrow();

            string outputPath = GetArg("-customBuildPath", "build/Android/BackroomsUnlisted.apk");
            string outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir)) Directory.CreateDirectory(outputDir);

            bool injectedVivoxConfig = TryWriteTemporaryVivoxConfig();

            try
            {
                Directory.CreateDirectory("Assets/Scenes");
                Directory.CreateDirectory(MatsDir);

                ConfigureAndroidPlayerAndAudio();
                EnsureAlwaysIncludedShaders();

                // Force reimport under BackroomsAssetImportPostprocessor so ASTC 6x6 & NormalMap flags are live
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                UrpSetupBuilder.UrpPresetBundle urp = UrpSetupBuilder.EnsureAllPresets();

                // Build real URP PBR materials (Yasu overrides loafbrr walls/floor/ceiling!)
                Material wallpaperMain = BuildUrpLitMat("M_L0_Wallpaper.mat", "Assets/Resources/Art/Sector01/L0_Wallpaper", bumpScale: 1.15f, smoothness: 1.0f, parallax: 0.0f);
                Material wallpaperAlt = BuildUrpLitMat("M_L0_WallpaperAlt.mat", "Assets/Resources/Art/Sector01/L0_WallpaperAlt", bumpScale: 1.15f, smoothness: 1.0f, parallax: 0.0f);
                Material carpet = BuildUrpLitMat("M_L0_Carpet.mat", "Assets/Resources/Art/Sector01/L0_Carpet", bumpScale: 1.25f, smoothness: 1.0f, parallax: 0.018f, tileScale: new Vector2(14f, 14f));
                Material ceilingYasu = BuildUrpLitMat("M_L0_CeilingYasu.mat", "Assets/Resources/Art/Sector01/L0_CeilingYasu", bumpScale: 1.1f, smoothness: 1.0f, parallax: 0.0f);
                Material ceilingOffice = BuildUrpLitMat("M_L0_CeilingOffice.mat", "Assets/Resources/Art/Sector01/L0_CeilingOffice", bumpScale: 1.05f, smoothness: 1.0f, parallax: 0.0f);
                Material baseboard = BuildSolidLitMat("M_L0_Baseboard.mat", new Color(0.16f, 0.12f, 0.08f), metallic: 0.0f, smoothness: 0.28f);

                Material leakSeep = BuildLeakDecalMat("M_Leak_WallSeep.mat", "Assets/Resources/Art/Sector01/Decals/Leak_WallSeep", smoothness: 0.58f);
                Material leakDrips = BuildLeakDecalMat("M_Leak_Drips.mat", "Assets/Resources/Art/Sector01/Decals/Leak_Drips", smoothness: 0.68f);

                Material trofferClean = BuildUrpLitMat("M_Troffer_Clean.mat", "Assets/Resources/Art/Sector01/Props/Overhead_CeilTroffer2x4_clean", 1.0f, 1.0f, 0f);
                Material trofferDirty = BuildUrpLitMat("M_Troffer_Dirty.mat", "Assets/Resources/Art/Sector01/Props/Overhead_CeilTroffer2x4_dirty", 1.0f, 1.0f, 0f);
                Material trofferAbandoned = BuildUrpLitMat("M_Troffer_Abandoned.mat", "Assets/Resources/Art/Sector01/Props/Overhead_CeilTroffer2x4_abandoned", 1.0f, 1.0f, 0f);

                Material diffLit = BuildUnlitMat("M_TrofferDiffuser_Lit.mat", new Color(1.0f, 0.94f, 0.72f));
                Material diffFlicker = BuildUnlitMat("M_TrofferDiffuser_Flicker.mat", new Color(1.0f, 0.92f, 0.66f));

                Material outlet = BuildUrpLitMat("M_WallOutlet.mat", "Assets/Resources/Art/Sector01/Props/Outlets/Structure_WallOutlet_clean", 1.0f, 1.0f, 0f);
                Material swtch = BuildUrpLitMat("M_WallSwitch.mat", "Assets/Resources/Art/Sector01/Props/Outlets/Structure_WallLightSwitch_clean", 1.0f, 1.0f, 0f);
                Material wetSign = BuildUrpLitMat("M_WetFloorSign.mat", "Assets/Resources/Art/Sector01/Props/Restroom_WetFloorSign_clean", 1.0f, 1.0f, 0f);
                Material cabinet = BuildUrpLitMat("M_FilingCabinet.mat", "Assets/Resources/Art/Sector01/Props/Office_FilingCabinet2Drawer_clean", 1.0f, 1.0f, 0f);
                Material vcr = BuildUrpLitMat("M_VCR_Dirty.mat", "Assets/Resources/Art/Sector01/Props/Electronics_VCR_dirty", 1.0f, 1.0f, 0f);
                Material smoke = BuildUrpLitMat("M_SmokeDetector.mat", "Assets/Resources/Art/Sector01/Props/Outlets/Overhead_CeilSmokeDetector_abandoned", 1.0f, 1.0f, 0f);

                Material torchMat = BuildUrpLitMat("M_TacticalFlashlight.mat", "Assets/Resources/Art/Player/Flashlight/Flashlight", 1.0f, 1.0f, 0f);
                Material beamMat = BuildBeamMat("M_VolumetricBeam.mat");

                HazmatOptimizer.HazmatStats hazmatStats = HazmatOptimizer.BuildLodPrefab();
                FlashlightOptimizer.FlashlightStats torchStats = FlashlightOptimizer.BuildOptimizedPrefab(torchMat);

                // Assemble Boot.unity scene
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                GameObject ctrlGo = new GameObject("BackroomsLevel0Controller");
                BackroomsLevel0Controller ctrl = ctrlGo.AddComponent<BackroomsLevel0Controller>();

                ctrl.presetBalanced = urp.Balanced;
                ctrl.presetHigh = urp.High;
                ctrl.presetUltra = urp.Ultra;
                ctrl.rendererDataAssets = new[]
                {
                    AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRendererData>(UrpSetupBuilder.BalancedRendererPath),
                    AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRendererData>(UrpSetupBuilder.HighRendererPath),
                    AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRendererData>(UrpSetupBuilder.UltraRendererPath),
                };
                ctrl.globalVolumeProfile = urp.GlobalVolume;

                ctrl.wallpaperMainMat = wallpaperMain;
                ctrl.wallpaperAltMat = wallpaperAlt;
                ctrl.carpetMat = carpet;
                ctrl.baseboardMat = baseboard;
                ctrl.ceilingYasuMat = ceilingYasu;
                ctrl.ceilingOfficeMat = ceilingOffice;
                ctrl.leakWallSeepMat = leakSeep;
                ctrl.leakDripsMat = leakDrips;
                ctrl.trofferCleanMat = trofferClean;
                ctrl.trofferDirtyMat = trofferDirty;
                ctrl.trofferAbandonedMat = trofferAbandoned;
                ctrl.trofferDiffuserLitMat = diffLit;
                ctrl.trofferDiffuserFlickerMat = diffFlicker;
                ctrl.outletMat = outlet;
                ctrl.switchMat = swtch;
                ctrl.wetFloorSignMat = wetSign;
                ctrl.filingCabinetMat = cabinet;
                ctrl.vcrMat = vcr;
                ctrl.smokeDetectorMat = smoke;
                ctrl.flashlightMat = torchMat;
                ctrl.volumetricBeamMat = beamMat;

                ctrl.trofferCleanPrefab = LoadModel("Assets/Resources/Models/Sector01/Lights/SM_BK_Overhead_CeilTroffer2x4_clean.obj");
                ctrl.trofferDirtyPrefab = LoadModel("Assets/Resources/Models/Sector01/Lights/SM_BK_Overhead_CeilTroffer2x4_dirty.obj");
                ctrl.trofferAbandonedPrefab = LoadModel("Assets/Resources/Models/Sector01/Lights/SM_BK_Overhead_CeilTroffer2x4_abandoned.obj");
                ctrl.outletPrefab = LoadModel("Assets/Resources/Models/Sector01/Props/SM_BK_Structure_WallOutlet_clean.obj");
                ctrl.switchPrefab = LoadModel("Assets/Resources/Models/Sector01/Props/SM_BK_Structure_WallLightSwitch_clean.obj");
                ctrl.wetFloorSignPrefab = LoadModel("Assets/Resources/Models/Sector01/Props/SM_BK_Restroom_WetFloorSign_clean.obj");
                ctrl.filingCabinetPrefab = LoadModel("Assets/Resources/Models/Sector01/Props/SM_BK_Office_FilingCabinet2Drawer_clean.obj");
                ctrl.vcrPrefab = LoadModel("Assets/Resources/Models/Sector01/Props/SM_BK_Electronics_VCR_dirty.obj");
                ctrl.smokeDetectorPrefab = LoadModel("Assets/Resources/Models/Sector01/Props/SM_BK_Overhead_CeilSmokeDetector_abandoned.obj");
                ctrl.flashlightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FlashlightOptimizer.PrefabOutputPath);
                if (ctrl.flashlightPrefab == null) ctrl.flashlightPrefab = LoadModel(FlashlightOptimizer.SourceGlbPath);
                ctrl.hazmatLodPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HazmatOptimizer.PrefabOutputPath);

                ctrl.footstepClips = LoadFootsteps();
                ctrl.roomToneLoop = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Ambience/RoomTone_Loop.ogg");
                ctrl.trofferHumLoop = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Ambience/Troffer_Hum_Loop.ogg");
                ctrl.trofferCrackleClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Ambience/Troffer_Crackle.wav");

                ctrl.acousticCarpetMat = AssetDatabase.LoadAssetAtPath<SteamAudioMaterial>("Assets/Plugins/SteamAudio/Resources/Materials/Carpet.asset");
                ctrl.acousticPlasterMat = AssetDatabase.LoadAssetAtPath<SteamAudioMaterial>("Assets/Plugins/SteamAudio/Resources/Materials/Plaster.asset");

                EditorSceneManager.SaveScene(scene, ScenePath);
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

                PrintPreBuildVerificationReport(ctrl, hazmatStats, torchStats);

                BuildPlayerOptions options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = outputPath,
                    target = BuildTarget.Android,
                    options = BuildOptions.None
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    throw new Exception($"[Backrooms: Unlisted] Android build failed: {report.summary.result} ({report.summary.totalErrors} errors)");
                }

                Debug.Log($"[Backrooms: Unlisted] APK built successfully ({report.summary.totalSize} bytes) at: {outputPath}");
            }
            finally
            {
                if (injectedVivoxConfig && File.Exists(VivoxTempResourcePath))
                {
                    File.Delete(VivoxTempResourcePath);
                    string metaPath = VivoxTempResourcePath + ".meta";
                    if (File.Exists(metaPath)) File.Delete(metaPath);
                    Debug.Log("[Backrooms: Unlisted] Cleaned up temporary CI VivoxRuntimeConfig.json.");
                }
            }
        }

        private static void ConfigureAndroidPlayerAndAudio()
        {
            PlayerSettings.companyName = "UnlistedStudio";
            PlayerSettings.productName = GameTitle;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, AndroidPackageId);
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.MTRendering = true;
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;

            // Vulkan primary + OpenGLES3 fallback
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[]
            {
                GraphicsDeviceType.Vulkan,
                GraphicsDeviceType.OpenGLES3
            });

            // Guarantee STEAMAUDIO_ENABLED scripting define symbol on Android
            PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android, out string[] defines);
            var list = new List<string>(defines ?? Array.Empty<string>());
            if (!list.Contains("STEAMAUDIO_ENABLED"))
            {
                list.Add("STEAMAUDIO_ENABLED");
                PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Android, list.ToArray());
            }

            // Configure Steam Audio Spatializer on ProjectSettings/AudioManager.asset
            UnityEngine.Object[] audioAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset");
            if (audioAssets != null && audioAssets.Length > 0)
            {
                SerializedObject so = new SerializedObject(audioAssets[0]);
                SerializedProperty spat = so.FindProperty("m_SpatializerPlugin");
                SerializedProperty ambi = so.FindProperty("m_AmbisonicDecoderPlugin");
                if (spat != null) spat.stringValue = "Steam Audio Spatializer";
                if (ambi != null) ambi.stringValue = "Steam Audio Ambisonic Decoder";
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
                Debug.Log("[Backrooms: Unlisted] AudioManager.asset spatializer = 'Steam Audio Spatializer'.");
            }

            // Mobile-tuned Steam Audio settings (moderate/low ray count for Adreno 618 CPU headroom)
            try
            {
                SteamAudioSettings sa = SteamAudioSettings.Singleton;
                if (sa != null)
                {
                    sa.audioEngine = AudioEngineType.Unity;
                    sa.hrtfDisabled = false;
                    sa.sceneType = SceneType.Default;
                    sa.maxOcclusionSamples = 8;
                    sa.realTimeRays = 1024;
                    sa.realTimeBounces = 2;
                    sa.realTimeMaxSources = 8;
                    sa.realTimeCPUCoresPercentage = 5;
                    sa.defaultMaterial = AssetDatabase.LoadAssetAtPath<SteamAudioMaterial>("Assets/Plugins/SteamAudio/Resources/Materials/Plaster.asset");
                    EditorUtility.SetDirty(sa);
                    AssetDatabase.SaveAssets();
                    Debug.Log("[Backrooms: Unlisted] Configured SteamAudioSettings for mobile Android ARM64.");
                }
            }
            catch (Exception exc)
            {
                Debug.LogWarning($"[Backrooms: Unlisted] SteamAudioSettings config skipped: {exc.Message}");
            }
        }

        private static void EnsureAlwaysIncludedShaders()
        {
            string[] shaderNames =
            {
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Unlit",
                "Universal Render Pipeline/Particles/Unlit",
                "Backrooms/VolumetricFlashlightBeam",
                "Backrooms/LeanLeakDecal"
            };

            UnityEngine.Object[] gsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gsAssets == null || gsAssets.Length == 0) return;

            SerializedObject so = new SerializedObject(gsAssets[0]);
            SerializedProperty arr = so.FindProperty("m_AlwaysIncludedShaders");
            if (arr == null) return;

            foreach (string sName in shaderNames)
            {
                Shader sh = Shader.Find(sName);
                if (sh == null)
                {
                    Debug.LogWarning($"[Backrooms: Unlisted] Shader not found for AlwaysIncluded: {sName}");
                    continue;
                }
                bool exists = false;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    if (arr.GetArrayElementAtIndex(i).objectReferenceValue == sh)
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    int idx = arr.arraySize;
                    arr.InsertArrayElementAtIndex(idx);
                    arr.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void PrintPreBuildVerificationReport(
            BackroomsLevel0Controller ctrl,
            HazmatOptimizer.HazmatStats hz,
            FlashlightOptimizer.FlashlightStats fl)
        {
            Debug.Log("=== [T-100 PRE-BUILD VERIFICATION REPORT] ===");
            Debug.Log($"  Troffer Clean Tris: {CountTris(ctrl.trofferCleanPrefab)} | Dirty: {CountTris(ctrl.trofferDirtyPrefab)} | Abandoned: {CountTris(ctrl.trofferAbandonedPrefab)}");
            Debug.Log($"  Outlet Tris: {CountTris(ctrl.outletPrefab)} | Switch Tris: {CountTris(ctrl.switchPrefab)} | WetSign: {CountTris(ctrl.wetFloorSignPrefab)} | Cabinet: {CountTris(ctrl.filingCabinetPrefab)} | VCR: {CountTris(ctrl.vcrPrefab)} | Smoke: {CountTris(ctrl.smokeDetectorPrefab)}");
            Debug.Log($"  Flashlight Tris: orig={fl.OriginalTris} -> opt={fl.OptimizedTris} (built={fl.Built})");
            Debug.Log($"  Hazmat LOD Tris: orig={hz.OriginalTris} -> LOD0={hz.Lod0Tris} | LOD1={hz.Lod1Tris} | LOD2={hz.Lod2Tris} (built={hz.Built}) | headBones=[{hz.HeadOrVisorBonesFound}]");

            // Verify ASTC 6x6 & dimensions across Assets/Resources/Art/
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Resources/Art" });
            int verifiedCount = 0;
            int nonAstc = 0;
            foreach (string g in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null) continue;
                TextureImporterPlatformSettings android = ti.GetPlatformTextureSettings("Android");
                Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                verifiedCount++;
                if (!android.overridden || android.format != TextureImporterFormat.ASTC_6x6) nonAstc++;
                Debug.Log($"  TEX {path}: {(tex != null ? $"{tex.width}x{tex.height}" : "?")} | Android={android.format} max={android.maxTextureSize} type={ti.textureType} sRGB={ti.sRGBTexture}");
            }
            Debug.Log($"  Textures checked: {verifiedCount} | Non-ASTC_6x6: {nonAstc}");
            Debug.Log($"  Footsteps loaded: {(ctrl.footstepClips != null ? ctrl.footstepClips.Length : 0)} | RoomTone={ctrl.roomToneLoop != null} | TrofferHum={ctrl.trofferHumLoop != null} | Crackle={ctrl.trofferCrackleClip != null}");
            Debug.Log("=============================================");
        }

        private static int CountTris(GameObject go)
        {
            if (go == null) return 0;
            int total = 0;
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh != null) total += mf.sharedMesh.triangles.Length / 3;
            }
            return total;
        }

        private static GameObject LoadModel(string assetPath)
        {
            return AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        }

        private static AudioClip[] LoadFootsteps()
        {
            var list = new List<AudioClip>();
            for (int i = 1; i <= 6; i++)
            {
                AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Resources/Audio/Footsteps/Step_{i:00}.wav");
                if (c != null) list.Add(c);
            }
            return list.ToArray();
        }

        private static Material BuildUrpLitMat(string fileName, string texPrefix, float bumpScale, float smoothness, float parallax, Vector2? tileScale = null)
        {
            string path = $"{MatsDir}/{fileName}";
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", 0f);

            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Albedo.png");
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Normal.png");
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Mask.png");
            Texture2D height = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Height.png");

            if (albedo != null) mat.SetTexture("_BaseMap", albedo);
            if (tileScale.HasValue) mat.SetTextureScale("_BaseMap", tileScale.Value);
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mask != null)
            {
                mat.SetTexture("_MetallicGlossMap", mask);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            if (height != null && parallax > 0.001f)
            {
                mat.SetTexture("_ParallaxMap", height);
                mat.SetFloat("_Parallax", parallax);
                mat.EnableKeyword("_PARALLAXMAP");
            }
            mat.enableInstancing = true;
            SaveMat(mat, path);
            return mat;
        }

        private static Material BuildSolidLitMat(string fileName, Color col, float metallic, float smoothness)
        {
            string path = $"{MatsDir}/{fileName}";
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            mat.SetColor("_BaseColor", col);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            mat.enableInstancing = true;
            SaveMat(mat, path);
            return mat;
        }

        private static Material BuildUnlitMat(string fileName, Color col)
        {
            string path = $"{MatsDir}/{fileName}";
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            mat.SetColor("_BaseColor", col);
            mat.enableInstancing = true;
            SaveMat(mat, path);
            return mat;
        }

        private static Material BuildLeakDecalMat(string fileName, string texPrefix, float smoothness)
        {
            string path = $"{MatsDir}/{fileName}";
            Shader sh = Shader.Find("Backrooms/LeanLeakDecal");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            mat.SetColor("_BaseColor", Color.white);
            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Albedo.png");
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Normal.png");
            if (albedo != null) mat.SetTexture("_BaseMap", albedo);
            if (normal != null) mat.SetTexture("_BumpMap", normal);
            mat.SetFloat("_Smoothness", smoothness);
            mat.enableInstancing = true;
            SaveMat(mat, path);
            return mat;
        }

        private static Material BuildBeamMat(string fileName)
        {
            string path = $"{MatsDir}/{fileName}";
            Shader sh = Shader.Find("Backrooms/VolumetricFlashlightBeam");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            SaveMat(mat, path);
            return mat;
        }

        private static void SaveMat(Material mat, string path)
        {
            if (AssetDatabase.GetAssetPath(mat) == "")
            {
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                EditorUtility.SetDirty(mat);
            }
        }

        private static bool TryWriteTemporaryVivoxConfig()
        {
            string server = Environment.GetEnvironmentVariable("VIVOX_SERVER");
            string domain = Environment.GetEnvironmentVariable("VIVOX_DOMAIN");
            string issuer = Environment.GetEnvironmentVariable("VIVOX_ISSUER");
            if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(issuer))
            {
                Debug.Log("[Backrooms: Unlisted] Vivox CI env vars not set (expected during offline Phases 0-3).");
                return false;
            }
            Directory.CreateDirectory("Assets/Resources");
            var cfg = new VivoxRuntimeConfig { Server = server.Trim(), Domain = domain.Trim(), Issuer = issuer.Trim() };
            File.WriteAllText(VivoxTempResourcePath, JsonUtility.ToJson(cfg, true));
            return true;
        }

        private static string GetArg(string flag, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return fallback;
        }
    }
}
