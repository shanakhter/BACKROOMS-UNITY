using System;
using System.Collections.Generic;
using System.IO;
using SteamAudio;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Backrooms.Runtime.AI;
using Backrooms.Runtime.Audio;
using Backrooms.Runtime.Level0;
using Backrooms.Runtime.Platform;
using Backrooms.Runtime.World;
using Material = UnityEngine.Material;
using SerializedObject = UnityEditor.SerializedObject;
using Vector3 = UnityEngine.Vector3;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-108 headless Android APK build pipeline:
    /// - Builds & bakes all 10 24m x 24m Macro-Chunk prefabs (lightmap EXRs + NavMeshData + PrefabLightmapData).
    /// - Verifies deterministic 4-byte mapSeed generator (seed=1337, 36/36 BFS reachable, 0 leaks, exit >= 5).
    /// - Assembles Boot.unity with MacroChunkWorldGenerator + UnlistedHorrorDirector (Stalker_Entity) +
    ///   BackroomsLevel0Controller + single-pass UnlistedVhsUber.
    /// - Preserves all T-107 60 FPS SDR invariants & verifies <= 12 MB audio budget + zero com.unity.ugui.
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
                ConfigureLightmapShaderStripping();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                Material vhsUberMat = BuildVhsUberMaterial($"{ResMatsDir}/M_UnlistedVhsUber.mat");
                UrpSetupBuilder.UrpPresetBundle urp = UrpSetupBuilder.EnsureAllPresets(vhsUberMat);

                // 1) Bake all 10 24m x 24m Macro-Chunk prefabs + isolated lightmaps + standalone NavMeshData!
                MacroChunkBuilder.BakeSummary bakeSum = MacroChunkBuilder.BuildAll10ChunksAndNavMeshes();

                // 2) Verify deterministic 4-byte mapSeed generator unit check!
                MacroChunkWorldGenerator.VerifyDeterminismOrThrow(1337);

                // 3) Assemble clean Boot.unity holding the generator + AI + controller
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                RenderSettings.fog = false;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientIntensity = 0f;
                RenderSettings.ambientSkyColor = Color.black;
                RenderSettings.ambientEquatorColor = Color.black;
                RenderSettings.ambientGroundColor = Color.black;
                RenderSettings.ambientLight = Color.black;
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.reflectionIntensity = 0f;
                RenderSettings.skybox = null;

                GameObject genGo = new GameObject("MacroChunkWorldGenerator");
                MacroChunkWorldGenerator gen = genGo.AddComponent<MacroChunkWorldGenerator>();
                // Load fresh disk references AFTER NewScene so Unity never unloads native prefab handles!
                PrefabLightmapData[] freshPrefabs = MacroChunkBuilder.LoadSavedChunkPrefabs();
                MacroChunkBuilder.ChunkMaterialSet freshMats = MacroChunkBuilder.LoadSavedMaterialSet();
                gen.chunkPrefabs = freshPrefabs;
                gen.diffuserLitMat = freshMats.DiffuserLit;
                gen.diffuserDarkMat = freshMats.DiffuserDark;
                gen.wallLitMat = freshMats.WallLit;
                gen.wallDarkMat = freshMats.WallDark;
                gen.floorLitMat = freshMats.CarpetLit;
                gen.floorDarkMat = freshMats.CarpetDark;
                gen.roofLitMat = freshMats.RoofLit;
                gen.roofDarkMat = freshMats.RoofDark;
                bakeSum.Prefabs = freshPrefabs;
                bakeSum.Materials = freshMats;
                gen.ballastHumClips = LoadOptionalAudioArray("Assets/Resources/Audio/Ambience/BallastHum");
                gen.exitDraftClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Ambience/ExitDraft.ogg");
                gen.relayClickClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/SFX/RelayClick.ogg");
                gen.doorScreechClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/SFX/DoorScreech.ogg");

                UnlistedHorrorDirector director = BuildHorrorDirectorAndStalker();

                GameObject ctrlGo = new GameObject("BackroomsLevel0Controller");
                BackroomsLevel0Controller ctrl = ctrlGo.AddComponent<BackroomsLevel0Controller>();
                ctrl.presetBalanced = urp.Balanced;
                ctrl.presetHigh = urp.High;
                ctrl.presetUltra = urp.Ultra;
                ctrl.rendererDataAssets = urp.RendererDataAssets;
                ctrl.globalVolumeProfile = urp.GlobalVolume;
                ctrl.vhsUberMaterial = vhsUberMat;
                ctrl.worldGenerator = gen;
                ctrl.horrorDirector = director;
                ctrl.footstepClips = LoadFootsteps();
                ctrl.roomToneLoop = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Ambience/RoomTone_Loop.ogg");
                ctrl.entityPresenceLoop = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Entity/Presence.ogg");
                ctrl.entityStingerClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Entity/Stinger.ogg");
                ctrl.entityCatchScream = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Entity/CatchScream.ogg");
                ctrl.flashlightClickClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/SFX/FlashlightClick.ogg");

                // Anchor a real baked lightmap on Boot.unity so URP NEVER strips LIGHTMAP_ON from Android shaders!
                if (freshPrefabs[0] != null && freshPrefabs[0].lightmapColorTextures != null && freshPrefabs[0].lightmapColorTextures.Length > 0)
                {
                    LightmapSettings.lightmapsMode = LightmapsMode.NonDirectional;
                    LightmapSettings.lightmaps = new[] { new LightmapData { lightmapColor = freshPrefabs[0].lightmapColorTextures[0] } };
                }

                EditorSceneManager.SaveScene(scene, ScenePath);
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

                // 4) Strict T-108 Pre-Build Self-Tests!
                RunT108AssertionsOrThrow(bakeSum, vhsUberMat, director);

                Debug.Log("=== [T-108 PRE-BUILD VERIFICATION PASSED] ===");
                Debug.Log($"  MacroChunks=10 (24x24m -> 144x144m 6x6 world) | TotalLightmaps={bakeSum.TotalLightmaps} | TotalBakeSeconds={bakeSum.TotalBakeSeconds:F1}s");
                Debug.Log($"  SquareDiffusers={bakeSum.TotalDiffusers} (1.20x1.20m) | MaxAspectDelta={bakeSum.MaxDiffuserAspectDelta:F4}m | TotalNavMeshTris={bakeSum.TotalNavMeshTris}");
                Debug.Log($"  AmbientZero={RenderSettings.ambientIntensity <= 0.0001f} | FogOff={!RenderSettings.fog} | Falloff=({urp.FalloffLog})");
                Debug.Log($"  HorrorAI=READY (StalkerStartsActive={director.primaryEntity.gameObject.activeSelf}) | Occlusion={typeof(UnlistedAudioOcclusion).Name}");
                Debug.Log($"  AudioDiskMB={MeasureDirSizeMb("Assets/Resources/Audio"):F2} MB (budget <= 12.00 MB) | Footsteps={ctrl.footstepClips.Length}");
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

        private static void RunT108AssertionsOrThrow(MacroChunkBuilder.BakeSummary bakeSum, Material vhsUberMat, UnlistedHorrorDirector director)
        {
            if (bakeSum.Prefabs == null || bakeSum.Prefabs.Length != 10)
                throw new Exception("[T-108 ASSERT] Expected exactly 10 Macro-Chunk prefabs!");
            for (int i = 0; i < 10; i++)
            {
                PrefabLightmapData p = bakeSum.Prefabs[i];
                if (p == null) throw new Exception($"[T-108 ASSERT] Macro-Chunk prefab #{i + 1} is null!");
                if (p.lightmapColorTextures == null || p.lightmapColorTextures.Length == 0)
                    throw new Exception($"[T-108 ASSERT] {p.chunkId} has 0 baked lightmap textures!");
                if (p.rendererEntries == null || p.rendererEntries.Length == 0)
                    throw new Exception($"[T-108 ASSERT] {p.chunkId} has 0 PrefabLightmapData entries!");
                if (p.navMeshData == null)
                    throw new Exception($"[T-108 ASSERT] {p.chunkId} missing baked NavMeshData!");
                foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.sharedMaterial == null || r.sharedMaterial.shader == null || r.sharedMaterial.shader.name == "Hidden/InternalErrorShader")
                        throw new Exception($"[T-108 ASSERT] Pink/missing material on {p.chunkId}/{r.name}!");
                }
            }

            if (bakeSum.MaxDiffuserAspectDelta > 0.01f)
                throw new Exception($"[T-108 ASSERT] Non-square ceiling diffuser detected (delta={bakeSum.MaxDiffuserAspectDelta:F4}m)!");
            if (bakeSum.TotalNavMeshTris <= 0)
                throw new Exception("[T-108 ASSERT] Total NavMesh triangles across chunks must be > 0!");
            if (RenderSettings.ambientIntensity > 0.0001f || RenderSettings.fog)
                throw new Exception("[T-108 ASSERT] ambientIntensity must be 0 and fog must be false!");
            if (director == null || director.primaryEntity == null || director.primaryEntity.gameObject.activeSelf)
                throw new Exception("[T-108 ASSERT] HorrorDirector invalid or Stalker_Entity started active!");
            if (vhsUberMat == null || vhsUberMat.shader == null || vhsUberMat.shader.name != "Hidden/Unlisted/VhsUber")
                throw new Exception("[T-108 ASSERT] M_UnlistedVhsUber.mat or Hidden/Unlisted/VhsUber missing!");
            if (File.ReadAllText("Packages/manifest.json").Contains("com.unity.ugui"))
                throw new Exception("[T-108 ASSERT] com.unity.ugui must NOT be present in Packages/manifest.json!");
            if (!File.ReadAllText("ProjectSettings/GraphicsSettings.asset").Contains("m_LightmapKeepPlain: 1"))
                throw new Exception("[T-108 ASSERT] GraphicsSettings must keep LIGHTMAP_ON (m_LightmapKeepPlain: 1)!");

            float audioMb = MeasureDirSizeMb("Assets/Resources/Audio");
            if (audioMb > 12.0f)
                throw new Exception($"[T-108 ASSERT] Audio disk budget exceeded: {audioMb:F2} MB > 12.0 MB!");

            string[] archTexCheck = { "Assets/LiminalityPort/Textures/WallTexture_LVL0.png", "Assets/LiminalityPort/Textures/backrooms_ground.png" };
            foreach (string tp in archTexCheck)
            {
                TextureImporter ti = AssetImporter.GetAtPath(tp) as TextureImporter;
                if (ti != null && Mathf.Abs(ti.mipMapBias) > 0.001f)
                    throw new Exception($"[T-108 ASSERT] {tp} mipMapBias={ti.mipMapBias} (must be 0.0f)!");
            }
        }

        private static UnlistedHorrorDirector BuildHorrorDirectorAndStalker()
        {
            Shader simpleLit = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? simpleLit;

            Directory.CreateDirectory("Assets/LiminalityPort/Materials");
            Material bodyMat = GetOrCreateSimpleMat("Assets/LiminalityPort/Materials/M_Stalker_Void.mat", simpleLit, new Color(0.035f, 0.035f, 0.032f, 1f), 0.05f);
            Material eyeMat = GetOrCreateUnlitMat("Assets/LiminalityPort/Materials/M_Stalker_Eyes.mat", unlit, new Color(0.78f, 0.77f, 0.69f, 1f));

            GameObject dirGo = new GameObject("UnlistedHorrorDirector");
            UnlistedHorrorDirector director = dirGo.AddComponent<UnlistedHorrorDirector>();

            GameObject entity = new GameObject("Stalker_Entity");
            entity.transform.SetParent(dirGo.transform, false);

            NavMeshAgent agent = entity.AddComponent<NavMeshAgent>();
            agent.radius = 0.45f;
            agent.height = 2.25f;
            agent.baseOffset = 0f;
            agent.speed = 2.0f;
            agent.angularSpeed = 260f;
            agent.acceleration = 10f;
            agent.stoppingDistance = 0.6f;

            CreateStalkerPart(PrimitiveType.Capsule, "Torso", entity.transform, new Vector3(0f, 1.32f, 0f), Vector3.zero, new Vector3(0.42f, 0.56f, 0.28f), bodyMat);
            CreateStalkerPart(PrimitiveType.Capsule, "LegL", entity.transform, new Vector3(-0.14f, 0.48f, 0f), Vector3.zero, new Vector3(0.14f, 0.50f, 0.14f), bodyMat);
            CreateStalkerPart(PrimitiveType.Capsule, "LegR", entity.transform, new Vector3(0.14f, 0.48f, 0f), Vector3.zero, new Vector3(0.14f, 0.50f, 0.14f), bodyMat);
            CreateStalkerPart(PrimitiveType.Capsule, "ArmL", entity.transform, new Vector3(-0.30f, 1.08f, 0.04f), new Vector3(8f, 0f, 5f), new Vector3(0.10f, 0.56f, 0.10f), bodyMat);
            CreateStalkerPart(PrimitiveType.Capsule, "ArmR", entity.transform, new Vector3(0.30f, 1.08f, 0.04f), new Vector3(8f, 0f, -5f), new Vector3(0.10f, 0.56f, 0.10f), bodyMat);

            GameObject headPivot = new GameObject("HeadPivot");
            headPivot.transform.SetParent(entity.transform, false);
            headPivot.transform.localPosition = new Vector3(0f, 1.92f, 0.04f);
            CreateStalkerPart(PrimitiveType.Sphere, "Head", headPivot.transform, new Vector3(0f, 0.14f, 0f), Vector3.zero, new Vector3(0.28f, 0.36f, 0.28f), bodyMat);
            CreateStalkerPart(PrimitiveType.Sphere, "EyeL", headPivot.transform, new Vector3(-0.06f, 0.17f, 0.125f), Vector3.zero, new Vector3(0.032f, 0.022f, 0.02f), eyeMat);
            CreateStalkerPart(PrimitiveType.Sphere, "EyeR", headPivot.transform, new Vector3(0.06f, 0.17f, 0.125f), Vector3.zero, new Vector3(0.032f, 0.022f, 0.02f), eyeMat);

            UnlistedEntityAI ai = entity.AddComponent<UnlistedEntityAI>();
            ai.headPivot = headPivot.transform;
            director.primaryEntity = ai;
            entity.SetActive(false);
            return director;
        }

        private static void CreateStalkerPart(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = localEuler;
            go.transform.localScale = localScale;
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private static Material GetOrCreateSimpleMat(string path, Shader sh, Color color, float smooth)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) m = new Material(sh);
            else m.shader = sh;
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", smooth);
            SaveMat(m, path);
            return m;
        }

        private static Material GetOrCreateUnlitMat(string path, Shader sh, Color color)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) m = new Material(sh);
            else m.shader = sh;
            m.SetColor("_BaseColor", color);
            SaveMat(m, path);
            return m;
        }

        private static float MeasureDirSizeMb(string dir)
        {
            if (!Directory.Exists(dir)) return 0f;
            long bytes = 0;
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                if (!f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                    bytes += new FileInfo(f).Length;
            return bytes / 1048576f;
        }

        private static AudioClip[] LoadOptionalAudioArray(string prefix)
        {
            List<AudioClip> list = new List<AudioClip>();
            for (int i = 1; i <= 3; i++)
            {
                AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>($"{prefix}_{i:00}.ogg");
                if (c != null) list.Add(c);
            }
            return list.ToArray();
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

        private static void ConfigureLightmapShaderStripping()
        {
            // CRITICAL for runtime PrefabLightmapData: Boot.unity starts empty, so force Custom lightmap
            // stripping to KEEP LIGHTMAP_ON (NonDirectional / Plain + DirCombined + ShadowMask)!
            UnityEngine.Object[] gsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gsAssets == null || gsAssets.Length == 0) return;
            SerializedObject so = new SerializedObject(gsAssets[0]);
            SetSerializedInt(so, "m_LightmapStripping", 1); // Custom
            SetSerializedBool(so, "m_LightmapKeepPlain", true);
            SetSerializedBool(so, "m_LightmapKeepDirCombined", true);
            SetSerializedBool(so, "m_LightmapKeepShadowMask", true);
            SetSerializedBool(so, "m_LightmapKeepDynamicPlain", false);
            SetSerializedBool(so, "m_LightmapKeepDynamicDirCombined", false);
            SetSerializedBool(so, "m_LightmapKeepSubtractive", false);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(gsAssets[0]);
            AssetDatabase.SaveAssets();
            Debug.Log("[T-108][Graphics] Locked Custom Lightmap Stripping: KeepPlain=1 (LIGHTMAP_ON), KeepDirCombined=1, KeepShadowMask=1.");
        }

        private static void SetSerializedInt(SerializedObject so, string prop, int val)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p != null) p.intValue = val;
        }

        private static void SetSerializedBool(SerializedObject so, string prop, bool val)
        {
            SerializedProperty p = so.FindProperty(prop);
            if (p != null) p.boolValue = val;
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

        private static Material BuildVhsUberMaterial(string path)
        {
            Shader sh = Shader.Find("Hidden/Unlisted/VhsUber");
            if (sh == null) throw new Exception("[T-108] Shader 'Hidden/Unlisted/VhsUber' failed to compile or was not found!");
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
