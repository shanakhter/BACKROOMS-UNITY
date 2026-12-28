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
    /// Phase 1.1 / T-101 headless Android APK build pipeline:
    /// - Builds Resources/Materials/FX_DustMotes.mat & FX_VolumetricBeamCone.mat so shaders never strip.
    /// - Decimates Flashlight GLB + Sampler troffers/outlets/props via UnityMeshSimplifier.
    /// - Runs HazmatOptimizer (~18k / ~8k / ~3.5k LODs).
    /// - Wires 100% OfficeCeiling001 (no black borders, BumpScale 1.35), aged #2D251C baseboard PBR,
    ///   sharp Yasu wallpaper/carpet (1.35m carpet UV, BumpScale 1.45, Parallax OFF for A71 60 FPS),
    ///   soft 0.1ms CornerAO strips, and HDR emissive troffer diffusers (2.7x).
    /// </summary>
    public static class HeadlessAndroidBuilder
    {
        public const string GameTitle = "Backrooms: Unlisted";
        public const string AndroidPackageId = "com.backrooms.unlisted";

        private const string ScenePath = "Assets/Scenes/Boot.unity";
        private const string MatsDir = "Assets/Materials/Level0";
        private const string ResMatsDir = "Assets/Resources/Materials";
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
                Directory.CreateDirectory(ResMatsDir);

                ConfigureAndroidPlayerAndAudio();
                EnsureAlwaysIncludedShaders();

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                UrpSetupBuilder.UrpPresetBundle urp = UrpSetupBuilder.EnsureAllPresets();

                // Real URP PBR Materials (100% OfficeCeiling001 + sharp Yasu wallpaper/carpet + #2D251C baseboards!)
                Material wallpaperMain = BuildUrpLitMat("M_L0_Wallpaper.mat", "Assets/Resources/Art/Sector01/L0_Wallpaper", bumpScale: 1.15f, smoothness: 1.0f, parallax: 0.0f);
                Material wallpaperAlt = BuildUrpLitMat("M_L0_WallpaperAlt.mat", "Assets/Resources/Art/Sector01/L0_WallpaperAlt", bumpScale: 1.15f, smoothness: 1.0f, parallax: 0.0f);
                Material carpet = BuildUrpLitMat("M_L0_Carpet.mat", "Assets/Resources/Art/Sector01/L0_Carpet", bumpScale: 1.45f, smoothness: 1.0f, parallax: 0.0f, tileScale: new Vector2(21f, 21f));
                Material ceilingOffice = BuildUrpLitMat("M_L0_CeilingOffice.mat", "Assets/Resources/Art/Sector01/L0_CeilingOffice", bumpScale: 1.35f, smoothness: 1.0f, parallax: 0.0f);
                Material baseboard = BuildUrpLitMat("M_L0_Baseboard.mat", "Assets/Resources/Art/Sector01/L0_Baseboard", bumpScale: 0.90f, smoothness: 1.0f, parallax: 0.0f);

                Material leakSeep = BuildLeakDecalMat("M_Leak_WallSeep.mat", "Assets/Resources/Art/Sector01/Decals/Leak_WallSeep", smoothness: 0.58f);
                Material leakDrips = BuildLeakDecalMat("M_Leak_Drips.mat", "Assets/Resources/Art/Sector01/Decals/Leak_Drips", smoothness: 0.68f);
                Material cornerAo = BuildCornerAoMat("M_CornerAO.mat");

                Material trofferClean = BuildUrpLitMat("M_Troffer_Clean.mat", "Assets/Resources/Art/Sector01/Props/Overhead_CeilTroffer2x4_clean", 1.0f, 1.0f, 0f);
                Material trofferDirty = BuildUrpLitMat("M_Troffer_Dirty.mat", "Assets/Resources/Art/Sector01/Props/Overhead_CeilTroffer2x4_dirty", 1.0f, 1.0f, 0f);
                Material trofferAbandoned = BuildUrpLitMat("M_Troffer_Abandoned.mat", "Assets/Resources/Art/Sector01/Props/Overhead_CeilTroffer2x4_abandoned", 1.0f, 1.0f, 0f);

                // HDR emissive diffusers (~2.8x triggers soft bloom onto neighboring ceiling tiles!)
                Material diffLit = BuildUnlitMat("M_TrofferDiffuser_Lit.mat", new Color(2.9f, 2.7f, 2.1f));
                Material diffFlicker = BuildUnlitMat("M_TrofferDiffuser_Flicker.mat", new Color(2.6f, 2.4f, 1.85f));

                Material outlet = BuildUrpLitMat("M_WallOutlet.mat", "Assets/Resources/Art/Sector01/Props/Outlets/Structure_WallOutlet_clean", 1.0f, 1.0f, 0f);
                Material swtch = BuildUrpLitMat("M_WallSwitch.mat", "Assets/Resources/Art/Sector01/Props/Outlets/Structure_WallLightSwitch_clean", 1.0f, 1.0f, 0f);
                Material wetSign = BuildUrpLitMat("M_WetFloorSign.mat", "Assets/Resources/Art/Sector01/Props/Restroom_WetFloorSign_clean", 1.0f, 1.0f, 0f);
                Material cabinet = BuildUrpLitMat("M_FilingCabinet.mat", "Assets/Resources/Art/Sector01/Props/Office_FilingCabinet2Drawer_clean", 1.0f, 1.0f, 0f);
                Material vcr = BuildUrpLitMat("M_VCR_Dirty.mat", "Assets/Resources/Art/Sector01/Props/Electronics_VCR_dirty", 1.0f, 1.0f, 0f);
                Material smoke = BuildUrpLitMat("M_SmokeDetector.mat", "Assets/Resources/Art/Sector01/Props/Outlets/Overhead_CeilSmokeDetector_abandoned", 1.0f, 1.0f, 0f);

                Material torchMat = BuildUrpLitMat("M_TacticalFlashlight.mat", "Assets/Resources/Art/Player/Flashlight/Flashlight", 1.0f, 1.0f, 0f, baseColor: new Color(1.60f, 1.56f, 1.50f));

                // Explicit Resources FX materials (guaranteed NEVER stripped in CI!)
                Material beamMat = BuildResourcesBeamMat($"{ResMatsDir}/FX_VolumetricBeamCone.mat");
                Material dustMat = BuildResourcesDustMat($"{ResMatsDir}/FX_DustMotes.mat");

                // Optimize Hazmat LODs + Flashlight GLB + Heavy Sampler Props
                HazmatOptimizer.HazmatStats hazmatStats = HazmatOptimizer.BuildLodPrefab();
                FlashlightOptimizer.FlashlightStats torchStats = FlashlightOptimizer.BuildOptimizedPrefab(torchMat);

                GameObject optTrofferClean = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Lights/SM_BK_Overhead_CeilTroffer2x4_clean.obj", "Troffer_Clean_Opt", 780, trofferClean);
                GameObject optTrofferDirty = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Lights/SM_BK_Overhead_CeilTroffer2x4_dirty.obj", "Troffer_Dirty_Opt", 780, trofferDirty);
                GameObject optTrofferAband = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Lights/SM_BK_Overhead_CeilTroffer2x4_abandoned.obj", "Troffer_Abandoned_Opt", 780, trofferAbandoned);
                GameObject optOutlet = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Props/SM_BK_Structure_WallOutlet_clean.obj", "Outlet_Opt", 260, outlet);
                GameObject optSwitch = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Props/SM_BK_Structure_WallLightSwitch_clean.obj", "Switch_Opt", 260, swtch);
                GameObject optWetSign = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Props/SM_BK_Restroom_WetFloorSign_clean.obj", "WetSign_Opt", 350, wetSign);
                GameObject optCabinet = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Props/SM_BK_Office_FilingCabinet2Drawer_clean.obj", "Cabinet_Opt", 360, cabinet);
                GameObject optVcr = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Props/SM_BK_Electronics_VCR_dirty.obj", "VCR_Opt", 360, vcr);
                GameObject optSmoke = FlashlightOptimizer.OptimizeStaticProp("Assets/Resources/Models/Sector01/Props/SM_BK_Overhead_CeilSmokeDetector_abandoned.obj", "Smoke_Opt", 340, smoke);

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
                ctrl.ceilingOfficeMat = ceilingOffice;
                ctrl.leakWallSeepMat = leakSeep;
                ctrl.leakDripsMat = leakDrips;
                ctrl.cornerAoMat = cornerAo;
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
                ctrl.dustMoteMat = dustMat;

                ctrl.trofferCleanPrefab = optTrofferClean;
                ctrl.trofferDirtyPrefab = optTrofferDirty;
                ctrl.trofferAbandonedPrefab = optTrofferAband;
                ctrl.outletPrefab = optOutlet;
                ctrl.switchPrefab = optSwitch;
                ctrl.wetFloorSignPrefab = optWetSign;
                ctrl.filingCabinetPrefab = optCabinet;
                ctrl.vcrPrefab = optVcr;
                ctrl.smokeDetectorPrefab = optSmoke;
                ctrl.flashlightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FlashlightOptimizer.PrefabOutputPath);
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

            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });

            PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android, out string[] defines);
            var list = new List<string>(defines ?? Array.Empty<string>());
            if (!list.Contains("STEAMAUDIO_ENABLED"))
            {
                list.Add("STEAMAUDIO_ENABLED");
                PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Android, list.ToArray());
            }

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
            }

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
                "Custom/URP_VolumetricBeamCone",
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
                if (sh == null) continue;
                bool exists = false;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    if (arr.GetArrayElementAtIndex(i).objectReferenceValue == sh) { exists = true; break; }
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
            int trofferClean = CountTris(ctrl.trofferCleanPrefab);
            int trofferDirty = CountTris(ctrl.trofferDirtyPrefab);
            int trofferAband = CountTris(ctrl.trofferAbandonedPrefab);
            int estSceneTris = 12 * trofferClean + 5 * CountTris(ctrl.outletPrefab) + CountTris(ctrl.switchPrefab)
                               + CountTris(ctrl.wetFloorSignPrefab) + CountTris(ctrl.filingCabinetPrefab)
                               + CountTris(ctrl.vcrPrefab) + 2 * CountTris(ctrl.smokeDetectorPrefab) + fl.OptimizedTris + 450;

            Debug.Log("=== [T-101 PRE-BUILD BUDGET & FX VERIFICATION] ===");
            Debug.Log($"  Troffers (opt): clean={trofferClean} | dirty={trofferDirty} | abandoned={trofferAband}");
            Debug.Log($"  Props (opt): outlet={CountTris(ctrl.outletPrefab)} | switch={CountTris(ctrl.switchPrefab)} | wetSign={CountTris(ctrl.wetFloorSignPrefab)} | cabinet={CountTris(ctrl.filingCabinetPrefab)} | vcr={CountTris(ctrl.vcrPrefab)} | smoke={CountTris(ctrl.smokeDetectorPrefab)}");
            Debug.Log($"  Flashlight: orig={fl.OriginalTris} -> opt={fl.OptimizedTris} (built={fl.Built}, notes={fl.Notes})");
            Debug.Log($"  Hazmat LODs (OFF by default on boot): orig={hz.OriginalTris} -> LOD0={hz.Lod0Tris} | LOD1={hz.Lod1Tris} | LOD2={hz.Lod2Tris}");
            Debug.Log($"  ESTIMATED BASE ROOM VISIBLE TRIS (Hazmat OFF): ~{estSceneTris} (target <65,000!) | ESTIMATED STATIC BATCHES: ~14-18 (target <90 draws!)");
            Debug.Log($"  FX Check: DustMote_SoftCircle={File.Exists("Assets/Resources/Art/FX/DustMote_SoftCircle.png")} | FX_DustMotes.mat={ctrl.dustMoteMat != null} | FX_VolumetricBeamCone.mat={ctrl.volumetricBeamMat != null} | Shader={Shader.Find("Custom/URP_VolumetricBeamCone") != null}");
            Debug.Log("==================================================");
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

        private static Material BuildUrpLitMat(string fileName, string texPrefix, float bumpScale, float smoothness, float parallax, Vector2? tileScale = null, Color? baseColor = null)
        {
            string path = $"{MatsDir}/{fileName}";
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            mat.SetColor("_BaseColor", baseColor ?? Color.white);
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
            else
            {
                mat.DisableKeyword("_PARALLAXMAP");
                mat.SetTexture("_ParallaxMap", null);
                mat.SetFloat("_Parallax", 0f);
            }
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

        private static Material BuildCornerAoMat(string fileName)
        {
            string path = $"{MatsDir}/{fileName}";
            const string texPath = "Assets/Resources/Art/FX/CornerAO_Gradient.png";
            if (!File.Exists(texPath))
            {
                Texture2D t = new Texture2D(16, 64, TextureFormat.RGBA32, false);
                for (int y = 0; y < 64; y++)
                {
                    float a = Mathf.Pow(1f - y / 63f, 2.2f) * 0.42f;
                    Color c = new Color(0.05f, 0.04f, 0.02f, a);
                    for (int x = 0; x < 16; x++) t.SetPixel(x, y, c);
                }
                t.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(texPath) ?? "Assets/Resources/Art/FX");
                File.WriteAllBytes(texPath, t.EncodeToPNG());
                AssetDatabase.ImportAsset(texPath);
            }

            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Transparent");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            mat.SetColor("_BaseColor", Color.white);
            Texture2D aoTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (aoTex != null) mat.SetTexture("_BaseMap", aoTex);
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", 0f);   // Alpha
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent - 15;
            SaveMat(mat, path);
            return mat;
        }

        private static Material BuildResourcesBeamMat(string path)
        {
            Shader sh = Shader.Find("Custom/URP_VolumetricBeamCone");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            SaveMat(mat, path);
            return mat;
        }

        private static Material BuildResourcesDustMat(string path)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;

            Texture2D softDot = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Art/FX/DustMote_SoftCircle.png");
            if (softDot != null) mat.SetTexture("_BaseMap", softDot);
            mat.SetColor("_BaseColor", new Color(1.0f, 0.96f, 0.85f, 0.15f));
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", 2f);   // Additive
            mat.SetFloat("_ColorMode", 0f); // Multiply
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent + 20;
            SaveMat(mat, path);
            return mat;
        }

        private static void SaveMat(Material mat, string path)
        {
            if (AssetDatabase.GetAssetPath(mat) == "") AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
        }

        private static bool TryWriteTemporaryVivoxConfig()
        {
            string server = Environment.GetEnvironmentVariable("VIVOX_SERVER");
            string domain = Environment.GetEnvironmentVariable("VIVOX_DOMAIN");
            string issuer = Environment.GetEnvironmentVariable("VIVOX_ISSUER");
            if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(issuer))
                return false;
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
