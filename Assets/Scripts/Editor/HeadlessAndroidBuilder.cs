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
using SerializedObject = UnityEditor.SerializedObject;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-104 headless Android APK build pipeline:
    /// - Persists M_UnlistedVhsUber.mat & M_UnlistedVhsOverlay.mat inside Assets/Resources/Materials/.
    /// - Builds SDR Forward URP 17.7.0 presets with UnlistedVhsPass FullScreenPassRendererFeature.
    /// - Reconstructs Level 0 from actual imported Liminality assets (lvl0_1_layout.json) and runs
    ///   real Progressive CPU Lightmapping.Bake() before saving Boot.unity.
    /// - Strips all heavy extras (Decals, Beam, Hazmat, SSAO, Shadows, Cookies, Hand Torch, Parallax, HDR).
    /// </summary>
    public static class HeadlessAndroidBuilder
    {
        public const string GameTitle = "Backrooms: Unlisted";
        public const string AndroidPackageId = "com.backrooms.unlisted";

        private const string ScenePath = "Assets/Scenes/Boot.unity";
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
                Directory.CreateDirectory(ResMatsDir);

                ConfigureAndroidPlayerAndAudio();
                EnsureAlwaysIncludedShaders();

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                // Single-pass Phase 2 VHS Material persisted in Resources/Materials (second OnGUI overlay pass removed in T-105)
                Material vhsUberMat = BuildVhsUberMaterial($"{ResMatsDir}/M_UnlistedVhsUber.mat");

                UrpSetupBuilder.UrpPresetBundle urp = UrpSetupBuilder.EnsureAllPresets(vhsUberMat);

                // Assemble Boot.unity with original 5-zone 26x20 Level 0 map & uncompressed ATrous baked lightmaps!
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                UnlistedLevel0MapBuilder.BuildResultStats lmStats = UnlistedLevel0MapBuilder.BuildAndBakeLevel0Scene(scene, ScenePath);

                Level0WorldDirector director = UnityEngine.Object.FindFirstObjectByType<Level0WorldDirector>();

                GameObject ctrlGo = new GameObject("BackroomsLevel0Controller");
                BackroomsLevel0Controller ctrl = ctrlGo.AddComponent<BackroomsLevel0Controller>();
                ctrl.presetBalanced = urp.Balanced;
                ctrl.presetHigh = urp.High;
                ctrl.presetUltra = urp.Ultra;
                ctrl.rendererDataAssets = urp.RendererDataAssets;
                ctrl.globalVolumeProfile = urp.GlobalVolume;
                ctrl.vhsUberMaterial = vhsUberMat;
                ctrl.worldDirector = director;
                ctrl.spawnPosition = lmStats.SpawnPos;
                ctrl.spawnEulerY = lmStats.SpawnRot.eulerAngles.y;
                ctrl.footstepClips = LoadFootsteps();
                ctrl.roomToneLoop = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Ambience/RoomTone_Loop.ogg");

                EditorSceneManager.SaveScene(scene, ScenePath);
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

                // T-106 §7 Pre-Build Self-Tests
                if (!lmStats.AmbientIsZero) throw new Exception("[T-106 ASSERT] RenderSettings ambient must be 0!");
                if (!lmStats.FogIsOff) throw new Exception("[T-106 ASSERT] RenderSettings.fog must be false!");
                if (lmStats.LightmapCount <= 0) throw new Exception("[T-106 ASSERT] Lightmap count must be > 0!");
                if (!lmStats.CompressionIsNone) throw new Exception("[T-106 ASSERT] LightmapCompression must be None!");
                if (lmStats.Uv2MissingCount > 0) throw new Exception($"[T-106 ASSERT] {lmStats.Uv2MissingCount} static renderers missing UV2!");
                if (lmStats.MicroDetailsPlaced < 15) throw new Exception($"[T-106 ASSERT] Expected 15 micro-details, got {lmStats.MicroDetailsPlaced}!");
                if (vhsUberMat == null || vhsUberMat.shader == null || vhsUberMat.shader.name != "Hidden/Unlisted/VhsUber")
                    throw new Exception("[T-106 ASSERT] M_UnlistedVhsUber.mat or Hidden/Unlisted/VhsUber shader missing!");
                if (File.ReadAllText("Packages/manifest.json").Contains("com.unity.ugui"))
                    throw new Exception("[T-106 ASSERT] com.unity.ugui must NOT be present in Packages/manifest.json!");

                Debug.Log("=== [T-106 PRE-BUILD VERIFICATION PASSED] ===");
                Debug.Log($"  Map=26x20 (5 zones) | Objects={lmStats.ObjectsPlaced} | GIStaticRenderers={lmStats.StaticRenderers} | Materials={lmStats.MaterialsBuilt} | MicroDetails={lmStats.MicroDetailsPlaced}");
                Debug.Log($"  AmbientZero={lmStats.AmbientIsZero} | FogOff={lmStats.FogIsOff} | Falloff=({urp.FalloffLog})");
                Debug.Log($"  BakedLights={lmStats.LightsBaked} | DynamicPoolRegistered={lmStats.DynamicLightsRegistered} (runtime cap<=3 + 1 torch <= 4)");
                Debug.Log($"  Lightmaps={lmStats.LightmapCount} | Comp=None({lmStats.CompressionIsNone}) | BakeSeconds={lmStats.BakeSeconds:F1}s | UV2Present={lmStats.Uv2GeneratedCount} | UV2Missing={lmStats.Uv2MissingCount}");
                Debug.Log($"  BoundsMin={lmStats.SceneBounds.min} | BoundsMax={lmStats.SceneBounds.max} | Spawn={lmStats.SpawnPos}");
                Debug.Log($"  VHS Single-Pass Shader: Uber={vhsUberMat != null} ({vhsUberMat?.shader?.name}) | AlwaysIncluded=YES");
                Debug.Log("=============================================");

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
                "Universal Render Pipeline/Simple Lit",
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Unlit",
                "Hidden/Unlisted/VhsUber"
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
                    Debug.LogWarning($"[T-104] AlwaysIncludedShader not found: {sName}");
                    continue;
                }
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

        private static Material BuildVhsUberMaterial(string path)
        {
            Shader sh = Shader.Find("Hidden/Unlisted/VhsUber");
            if (sh == null) throw new Exception("[T-106] Shader 'Hidden/Unlisted/VhsUber' failed to compile or was not found!");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) mat = new Material(sh);
            mat.shader = sh;
            mat.SetFloat("_GrainStrength", 0.024f);
            mat.SetFloat("_ScanlineStrength", 0.038f);
            mat.SetFloat("_ScanlineCount", 360f);
            mat.SetFloat("_Grayscale", 0.06f);
            mat.SetFloat("_ChromaAmount", 0.0007f);
            mat.SetFloat("_TrackingStrength", 0.0f);
            mat.SetFloat("_TrackingSpeed", 0.22f);
            mat.SetFloat("_TearIntensity", 0f);
            mat.SetFloat("_LineJitter", 0f);
            mat.SetFloat("_FfwdIntensity", 0f);
            mat.SetFloat("_PauseMode", 0f);
            mat.SetVector("_MotionBlurDir", Vector4.zero);
            mat.SetFloat("_FocusBlurAmount", 0f);
            mat.SetFloat("_CcdSmearStrength", 0.035f);
            mat.SetFloat("_SmearThreshold", 0.90f);
            mat.SetColor("_AwbTint", Color.white);
            mat.SetFloat("_ExposureGain", 1.0f);
            mat.SetFloat("_PosterizeLevel", 255f);
            SaveMat(mat, path);
            return mat;
        }

        private static void SaveMat(Material mat, string path)
        {
            if (AssetDatabase.GetAssetPath(mat) == "") AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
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
