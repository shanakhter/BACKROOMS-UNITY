using System;
using System.Collections.Generic;
using System.IO;
using EasyBackrooms;
using EasyBackrooms.Editor;
using SteamAudio;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Backrooms.Runtime.AI;
using Backrooms.Runtime.Audio;
using Backrooms.Runtime.Level0;
using Backrooms.Runtime.World.A24;
using Backrooms.Unlisted.Multiplayer;
using Material = UnityEngine.Material;
using Matrix4x4 = UnityEngine.Matrix4x4;
using SerializedObject = UnityEditor.SerializedObject;
using Vector3 = UnityEngine.Vector3;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-109 headless Android APK build pipeline (Studio-Grade Continuous A24 Liminal Engine):
    /// - Skips slow 10-chunk isolated EXR baking entirely! Builds fast, lean APKs with seamless
    ///   per-seed 256x256 CPU 2-bounce lightmaps via custom Unlisted/LiminalWorldMap shader.
    /// - Zero doorway seams, zero room pop-in, grounded y=0 continuous NavMesh.
    /// - Auto-hooks Assets/Resources/Models/Entity/Bacteria.glb (CC-BY Speed12) when dropped in,
    ///   with a tall 2.65m crooked wire-tendril horror rig fallback (no cute bowling-pin pawn!).
    /// - Runs 10 strict PreBuildSelfTests (incl. 20-seed A24 planner + CPU light solver checks).
    /// </summary>
    public static class HeadlessAndroidBuilder
    {
        public const string GameTitle = "Backrooms: Unlisted";
        public const string AndroidPackageId = "com.backrooms.unlisted";

        private const string ScenePath = "Assets/Scenes/Boot.unity";
        private const string ResMatsDir = "Assets/Resources/Materials";
        private const string A24MatsDir = "Assets/Generated/A24/Materials";
        private const string BacteriaGlbPath = "Assets/Resources/Models/Entity/Bacteria.glb";
        private const string MpPrefabsDir = "Assets/Prefabs/Multiplayer";

        public static void BuildApk()
        {
            PreBuildSelfTests.RunAllOrThrow();

            string outputPath = GetArg("-customBuildPath", "build/Android/BackroomsUnlisted.apk");
            string outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir)) Directory.CreateDirectory(outputDir);

            Directory.CreateDirectory("Assets/Scenes");
            Directory.CreateDirectory(ResMatsDir);
            Directory.CreateDirectory(A24MatsDir);
            Directory.CreateDirectory(MpPrefabsDir);

            ConfigureAndroidPlayerAndAudio();
            BuildHi8IconsAndAppIcon();
            EnsureAlwaysIncludedShaders();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            Material vhsUberMat = BuildVhsUberMaterial($"{ResMatsDir}/M_UnlistedVhsUber.mat");
            UrpSetupBuilder.UrpPresetBundle urp = UrpSetupBuilder.EnsureAllPresets(vhsUberMat);

            A24MaterialSet a24Mats = BuildA24Materials();
            GameObject hazmatPrefab = BuildLowPolyHazmatPlayerPrefab();
            GameObject matchStatePrefab = BuildMatchStatePrefab();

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

            GameObject genGo = new GameObject("A24WorldGenerator");
            A24WorldGenerator gen = genGo.AddComponent<A24WorldGenerator>();
            BuildEasyBackroomsStack(gen, a24Mats, out BackroomsProfile ebProfile);
            gen.liminalWorldShader = Shader.Find("Unlisted/LiminalWorldMap");
            gen.dustMotesShader = Shader.Find("Unlisted/DustMotes");
            gen.wallMat = a24Mats.WallMat;
            gen.carpetMat = a24Mats.CarpetMat;
            gen.roofMat = a24Mats.RoofMat;
            gen.concreteMat = a24Mats.ConcreteMat;
            gen.doorWoodMat = a24Mats.DoorWoodMat;
            gen.diffuserLitMat = a24Mats.DiffuserLitMat;
            gen.diffuserDarkMat = a24Mats.DiffuserDarkMat;
            gen.ballastHumClips = LoadOptionalAudioArray("Assets/Resources/Audio/Ambience/BallastHum");
            gen.exitDraftClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Ambience/ExitDraft.ogg");
            gen.relayClickClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/SFX/RelayClick.ogg");
            gen.doorScreechClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/SFX/DoorScreech.ogg");

            UnlistedHorrorDirector director = BuildHorrorDirectorAndStalker(out bool usingRealBacteriaGlb);
            UnlistedMultiplayerCoordinator mpCoord = BuildMultiplayerStack(hazmatPrefab, matchStatePrefab);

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

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            RunT109AssertionsOrThrow(gen, ebProfile, vhsUberMat, director);

            Debug.Log("=== [EASYBACKROOMS FULL PC FORWARD+ SWAP PASSED] ===");
            Debug.Log($"  Engine=EasyBackrooms Fixed 3x3 (168x168m, wallHeight={ebProfile.wallHeight:F2}m, Forward+ HDR, Soft Shadows + SSAO, y=0 NavMesh)");
            Debug.Log($"  RealBacteriaGLB={usingRealBacteriaGlb} (3.65m uniform, URP/Lit shadows ON) | BuzzClip={gen.lightManager?.buzz != null}");
            Debug.Log($"  Multiplayer=UGS Sessions + NGO 3.3.1 + Vivox 16.8 (ZERO Token Key, ZERO uGUI)");
            Debug.Log($"  AndroidManifest=RECORD_AUDIO+INTERNET+MODIFY_AUDIO_SETTINGS verified");
            Debug.Log($"  AudioDiskMB={MeasureDirSizeMb("Assets/Resources/Audio"):F2} MB (budget <= 12.00 MB) | Footsteps={ctrl.footstepClips.Length}");
            Debug.Log($"  VHS Single-Pass Shader: Uber={vhsUberMat != null} ({vhsUberMat?.shader?.name})");
            Debug.Log("=======================================================");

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

        private static void BuildEasyBackroomsStack(A24WorldGenerator gen, A24MaterialSet a24Mats, out BackroomsProfile profile)
        {
            const string ebDir = "Assets/Generated/EasyBackrooms";
            Directory.CreateDirectory(ebDir);
            string profilePath = $"{ebDir}/BackroomsProfile.asset";
            string themePath = $"{ebDir}/BackroomsTheme.asset";
            string randFlickerPath = $"{ebDir}/RandomFlicker.asset";
            string boFlickerPath = $"{ebDir}/UnlistedBlackoutFlicker.asset";

            if (AssetDatabase.LoadAssetAtPath<BackroomsProfile>(profilePath) != null)
                AssetDatabase.DeleteAsset(profilePath);
            if (AssetDatabase.LoadAssetAtPath<BackroomsTheme>(themePath) != null)
                AssetDatabase.DeleteAsset(themePath);

            profile = DefaultProfileMenu.CreateProfile(profilePath);
            profile.chunkCells = 16;
            profile.cellSize = 3.5f;
            profile.wallHeight = 4.65f; // Keeps 3.65m Bacteria.glb cleanly under ceiling with 1.0m headroom!
            EditorUtility.SetDirty(profile);

            BackroomsTheme theme = DefaultThemeMenu.CreateTheme(themePath);

            RandomFlicker rf = AssetDatabase.LoadAssetAtPath<RandomFlicker>(randFlickerPath);
            if (rf == null)
            {
                rf = ScriptableObject.CreateInstance<RandomFlicker>();
                AssetDatabase.CreateAsset(rf, randFlickerPath);
            }

            UnlistedBlackoutFlicker bof = AssetDatabase.LoadAssetAtPath<UnlistedBlackoutFlicker>(boFlickerPath);
            if (bof == null)
            {
                bof = ScriptableObject.CreateInstance<UnlistedBlackoutFlicker>();
                AssetDatabase.CreateAsset(bof, boFlickerPath);
            }
            bof.baseFlicker = rf;
            bof.minWorldZ = 0f;
            bof.maxWorldZ = A24WorldGenerator.FixedChunkGrid.y * profile.ChunkWorldSize;
            EditorUtility.SetDirty(bof);
            AssetDatabase.SaveAssets();

            GameObject worldGo = new GameObject("EasyBackroomsWorld");
            worldGo.transform.SetParent(gen.transform, false);
            BackroomsWorld world = worldGo.AddComponent<BackroomsWorld>();
            world.profile = profile;
            world.theme = theme;
            world.mode = WorldMode.Fixed;
            world.size = A24WorldGenerator.FixedChunkGrid;
            world.sealEdges = true;
            world.buildOnStart = false;

            GameObject lightsGo = new GameObject("EasyBackroomsLights");
            lightsGo.transform.SetParent(gen.transform, false);
            PanelLightManager lm = lightsGo.AddComponent<PanelLightManager>();
            lm.world = world;
            lm.maxLights = 32;
            lm.shadowedLights = 2;
            lm.lightDistance = 24f;
            lm.fadeStart = 0.65f;
            lm.lightColor = new Color(1f, 0.90f, 0.66f);
            lm.intensity = 4.8f; // Scaled cleanly for 4.65m ceilings!
            lm.range = 11.5f;
            lm.spotAngle = 160f;
            lm.innerSpotAngle = 70f;
            lm.shadowStrength = 0.85f;
            lm.flicker = bof;
            lm.buzz = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/EasyBackrooms/Art/Audio/backrooms_buzz.ogg")
                ?? AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Resources/Audio/Ambience/BallastHum_01.ogg");
            lm.maxBuzzSources = 2;
            lm.volume = 0.045f;

            GameObject atmoGo = new GameObject("EasyBackroomsAtmosphere");
            atmoGo.transform.SetParent(gen.transform, false);
            BackroomsAtmosphere atmo = atmoGo.AddComponent<BackroomsAtmosphere>();
            atmo.fog = true;
            atmo.fogColor = new Color(0.24f, 0.21f, 0.09f);
            atmo.fogDensity = 0.024f;
            atmo.setAmbient = true;
            atmo.floorAmbient = new Color(0.16f, 0.14f, 0.06f);
            atmo.wallAmbient = new Color(0.26f, 0.22f, 0.09f);
            atmo.ceilingAmbient = new Color(0.34f, 0.29f, 0.13f);
            atmo.reflectionIntensity = 0.15f;
            atmo.matchCameraBackground = true;
            atmo.Apply();

            gen.backroomsWorld = world;
            gen.lightManager = lm;
            gen.atmosphere = atmo;
            gen.blackoutFlicker = bof;
            gen.baseFlickerPattern = rf;
            Debug.Log($"[EasyBackrooms] Wired Fixed {world.size.x}x{world.size.y} world, Forward+ PanelLightManager (lights={lm.maxLights}, shadows={lm.shadowedLights}), Atmosphere & BlackoutFlicker.");
        }

        private static A24MaterialSet BuildA24Materials()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? urpLit;

            Texture2D concTex = LoadLiminalityTex("enduit_004.png");
            Texture2D doorTex = LoadLiminalityTex("Old_white_wooden_doort_BaseColor.png");

            A24MaterialSet s = new A24MaterialSet
            {
                WallMat = null,
                CarpetMat = null,
                RoofMat = null,
                DoorWoodMat = MakeUrpLitExitMat("M_A24_Door", urpLit, doorTex, new Color(0.90f, 0.89f, 0.85f), 0.18f),
                ConcreteMat = MakeUrpLitExitMat("M_A24_Concrete", urpLit, concTex, new Color(0.58f, 0.59f, 0.57f), 0.10f),
                DiffuserLitMat = MakeUnlitMat($"{A24MatsDir}/M_A24_Diffuser_Lit.mat", unlit, new Color(0.985f, 0.960f, 0.865f, 1f)),
                DiffuserDarkMat = MakeUnlitMat($"{A24MatsDir}/M_A24_Diffuser_Dark.mat", unlit, new Color(0.08f, 0.08f, 0.07f, 1f))
            };
            AssetDatabase.SaveAssets();
            return s;
        }

        private static Material MakeUrpLitExitMat(string name, Shader sh, Texture2D albedo, Color tint, float smooth)
        {
            string path = $"{A24MatsDir}/{name}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) m = new Material(sh);
            else m.shader = sh;
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Metallic", 0.0f);
            m.SetFloat("_Smoothness", smooth);
            if (albedo != null) m.SetTexture("_BaseMap", albedo);
            m.DisableKeyword("_NORMALMAP");
            m.DisableKeyword("_METALLICSPECGLOSSMAP");
            SaveMat(m, path);
            return m;
        }

        private static Texture2D LoadLiminalityTex(string name)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/LiminalityPort/Textures/{name}");
        }

        private static Material MakeWorldMat(string name, Shader sh, Texture2D albedo, Texture2D normal, Color tint, float smooth, float bump, float verticalAo, float ceilLift)
        {
            string path = $"{A24MatsDir}/{name}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) m = new Material(sh);
            else m.shader = sh;
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Metallic", 0.0f);
            m.SetFloat("_Smoothness", smooth);
            m.SetTexture("_MetallicGlossMap", null);
            m.DisableKeyword("_METALLICGLOSSMAP");
            m.SetFloat("_WallHeightRef", A24WorldPlan.StdCeilingY);
            m.SetFloat("_UseVerticalAO", verticalAo);
            m.SetFloat("_CeilingLift", ceilLift);
            if (albedo != null) m.SetTexture("_BaseMap", albedo);
            if (normal != null)
            {
                m.SetTexture("_BumpMap", normal);
                m.SetFloat("_BumpScale", bump);
                m.EnableKeyword("_NORMALMAP");
            }
            else
            {
                m.DisableKeyword("_NORMALMAP");
            }
            m.enableInstancing = false;
            SaveMat(m, path);
            return m;
        }

        private static void RunT109AssertionsOrThrow(A24WorldGenerator gen, BackroomsProfile profile, Material vhsUberMat, UnlistedHorrorDirector director)
        {
            if (gen == null || gen.backroomsWorld == null || gen.lightManager == null || gen.atmosphere == null || profile == null || gen.backroomsWorld.theme == null)
                throw new Exception("[EasyBackrooms ASSERT] BackroomsWorld/PanelLightManager/BackroomsAtmosphere/profile/theme missing!");
            if (profile.wallHeight < 4.0f)
                throw new Exception($"[EasyBackrooms ASSERT] wallHeight too low for 3.65m Bacteria.glb: {profile.wallHeight:F2}m");
            if (director == null || director.primaryEntity == null || director.primaryEntity.gameObject.activeSelf)
                throw new Exception("[EasyBackrooms ASSERT] HorrorDirector invalid or Stalker_Entity started active!");
            if (vhsUberMat == null || vhsUberMat.shader == null || vhsUberMat.shader.name != "Hidden/Unlisted/VhsUber")
                throw new Exception("[EasyBackrooms ASSERT] M_UnlistedVhsUber.mat missing!");
            if (File.ReadAllText("Packages/manifest.json").Contains("com.unity.ugui"))
                throw new Exception("[EasyBackrooms ASSERT] com.unity.ugui must NOT be present!");
            string manifest = File.ReadAllText("Assets/Plugins/Android/AndroidManifest.xml");
            if (!manifest.Contains("RECORD_AUDIO") || !manifest.Contains("INTERNET") || !manifest.Contains("MODIFY_AUDIO_SETTINGS"))
                throw new Exception("[EasyBackrooms ASSERT] AndroidManifest.xml missing required voice/network permissions!");
            float audioMb = MeasureDirSizeMb("Assets/Resources/Audio");
            if (audioMb > 12.0f)
                throw new Exception($"[EasyBackrooms ASSERT] Audio disk budget exceeded: {audioMb:F2} MB > 12.0 MB!");
        }

        private static GameObject BuildLowPolyHazmatPlayerPrefab()
        {
            Shader simpleLit = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? simpleLit;
            Material suitMat = GetOrCreateSimpleMat($"{A24MatsDir}/M_Hazmat_Suit.mat", simpleLit, new Color(0.84f, 0.72f, 0.16f, 1f), 0.25f);
            Material visorMat = GetOrCreateSimpleMat($"{A24MatsDir}/M_Hazmat_Visor.mat", simpleLit, new Color(0.06f, 0.08f, 0.09f, 1f), 0.75f);
            Material tankMat = GetOrCreateSimpleMat($"{A24MatsDir}/M_Hazmat_Tank.mat", simpleLit, new Color(0.28f, 0.30f, 0.28f, 1f), 0.40f);
            Material patchMat = GetOrCreateSimpleMat($"{A24MatsDir}/M_Hazmat_Patch.mat", simpleLit, Color.white, 0.12f);
            Material coneMat = MakeUnlitMat($"{A24MatsDir}/M_Hazmat_BeamCone.mat", unlit, new Color(1f, 0.96f, 0.85f, 0.14f));
            coneMat.SetFloat("_Surface", 1f);
            coneMat.SetFloat("_Blend", 2f); // Additive
            coneMat.SetFloat("_ZWrite", 0f);
            coneMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            coneMat.SetInt("_DstBlend", (int)BlendMode.One);
            coneMat.renderQueue = (int)RenderQueue.Transparent;
            coneMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            SaveMat(coneMat, $"{A24MatsDir}/M_Hazmat_BeamCone.mat");

            GameObject root = new GameObject("NetworkedHazmatPlayer");
            root.AddComponent<NetworkObject>();
            NetworkedHazmatRig rig = root.AddComponent<NetworkedHazmatRig>();

            // CRITICAL GROUNDING FIX: Player CharacterController origin is at y = 1.00m (height = 2.0m, center = 0),
            // so VisualRoot sits at local y = -1.00m -> feet plant dead flat on carpet (world y = 0.00m)!
            GameObject visualRoot = new GameObject("VisualRoot");
            visualRoot.transform.SetParent(root.transform, false);
            visualRoot.transform.localPosition = new Vector3(0f, -1.00f, 0f);

            List<Renderer> body = new List<Renderer>(16);
            GameObject hazmatLod0 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Models/Player/Hazmat_NBC_LOD0.glb")
                ?? AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Models/Player/Hazmat_NBC_LOD0.fbx");
            GameObject hazmatLod1 = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Models/Player/Hazmat_NBC_LOD1.glb")
                ?? AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Models/Player/Hazmat_NBC_LOD1.fbx");
            bool usingRealHazmat = false;
            Transform headPivotTf = null;

            if (hazmatLod0 != null)
            {
                // Full EasyBackrooms Forward+ swap: URP/Lit responds to real-time SpotLights, soft shadows & Trilight ambient!
                Shader urpLitSh = Shader.Find("Universal Render Pipeline/Lit") ?? simpleLit;
                Material nbcSuitMat = BuildHazmatUrpLitMaterial($"{A24MatsDir}/M_Hazmat_NBC_Suit.mat", urpLitSh,
                    "Assets/Resources/Models/Player/Textures/HazmatSuit_BaseColor.png",
                    "Assets/Resources/Models/Player/Textures/HazmatSuit_Normal.png",
                    "Assets/Resources/Models/Player/Textures/HazmatSuit_MetallicSmooth.png",
                    new Color(0.98f, 0.96f, 0.90f, 1f), 0.28f, 0.85f);
                Material nbcMaskMat = BuildHazmatUrpLitMaterial($"{A24MatsDir}/M_Hazmat_NBC_GasMask.mat", urpLitSh,
                    "Assets/Resources/Models/Player/Textures/GasMask_BaseColor.png",
                    "Assets/Resources/Models/Player/Textures/GasMask_Normal.png",
                    "Assets/Resources/Models/Player/Textures/GasMask_MetallicSmooth.png",
                    new Color(0.92f, 0.92f, 0.92f, 1f), 0.26f, 0.85f);
                Material nbcGlassMat = BuildHazmatSmokedGlassMaterial($"{A24MatsDir}/M_Hazmat_NBC_Glass.mat", unlit,
                    new Color(0.03f, 0.035f, 0.045f, 0.46f));
                Material nbcBootsMat = BuildHazmatUrpLitMaterial($"{A24MatsDir}/M_Hazmat_NBC_Boots.mat", urpLitSh,
                    null, null, null, new Color(0.08f, 0.08f, 0.08f, 1f), 0.26f, 0f);
                Material nbcGlovesMat = BuildHazmatUrpLitMaterial($"{A24MatsDir}/M_Hazmat_NBC_Gloves.mat", urpLitSh,
                    null, null, null, new Color(0.09f, 0.09f, 0.10f, 1f), 0.30f, 0f);
                // Phase-6b fix: Double-sided Cull Off strictly on Hazmat suit & gas mask so inside of hood is NEVER see-through!
                nbcSuitMat.SetFloat("_Cull", 0f);
                SaveMat(nbcSuitMat, $"{A24MatsDir}/M_Hazmat_NBC_Suit.mat");
                nbcMaskMat.SetFloat("_Cull", 0f);
                SaveMat(nbcMaskMat, $"{A24MatsDir}/M_Hazmat_NBC_GasMask.mat");

                GameObject lod0Rig = new GameObject("Hazmat_LOD0_Rig");
                lod0Rig.transform.SetParent(visualRoot.transform, false);
                GameObject lod0Inst = (GameObject)PrefabUtility.InstantiatePrefab(hazmatLod0, lod0Rig.transform);
                lod0Inst.name = "Hazmat_NBC_LOD0";
                Renderer[] lod0Rends = WireHazmatNbcInstance(lod0Inst, visualRoot.transform, nbcSuitMat, nbcMaskMat, nbcGlassMat, nbcBootsMat, nbcGlovesMat, body);

                // Hook exact 62-bone Rigify rig ('spine', 'spine.003..005', 'upper_arm.L/R', 'thigh.L/R')
                Transform hipB = FindBoneByContains(lod0Inst.transform, "pelvis") ?? FindBoneByExact(lod0Inst.transform, "spine") ?? FindBoneByContains(lod0Inst.transform, "hip");
                Transform chestB = FindBoneByContains(lod0Inst.transform, "spine.003") ?? FindBoneByContains(lod0Inst.transform, "spine.002") ?? FindBoneByContains(lod0Inst.transform, "chest");
                Transform shL = FindBoneByContains(lod0Inst.transform, "upper_arm.l") ?? FindBoneByContains(lod0Inst.transform, "shoulder.l");
                Transform shR = FindBoneByContains(lod0Inst.transform, "upper_arm.r") ?? FindBoneByContains(lod0Inst.transform, "shoulder.r");
                Transform legL = FindBoneByContains(lod0Inst.transform, "thigh.l") ?? FindBoneByContains(lod0Inst.transform, "upleg_l");
                Transform legR = FindBoneByContains(lod0Inst.transform, "thigh.r") ?? FindBoneByContains(lod0Inst.transform, "upleg_r");
                Transform headB = FindBoneByContains(lod0Inst.transform, "spine.005") ?? FindBoneByContains(lod0Inst.transform, "head") ?? FindBoneByContains(lod0Inst.transform, "spine.004");

                // Full realistic human height matching 2.00m player capsule (looks natural under 4.65m ceiling!)
                Vector3 sz = AlignAndNormalizeModelUpright(lod0Inst, lod0Rig.transform, 2.02f, hipB, chestB, shL, shR, out string orientLog);
                // Phase-6b fix: Dark matte inner balaclava/head-neck core behind the gas mask so looking through
                // the visor NEVER shows the yellow hallway wall or empty hollow throat inside the hood!
                if (headB != null)
                {
                    Material linerMat = MakeUnlitMat($"{A24MatsDir}/M_Hazmat_InnerLiner.mat", unlit, new Color(0.035f, 0.035f, 0.032f, 1f));
                    GameObject headLiner = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    headLiner.name = "InnerBalaclavaLiner";
                    UnityEngine.Object.DestroyImmediate(headLiner.GetComponent<Collider>());
                    headLiner.transform.SetParent(headB, false);
                    float invS = 1f / Mathf.Max(0.001f, headB.lossyScale.x);
                    headLiner.transform.localPosition = headB.InverseTransformVector(visualRoot.transform.TransformVector(new Vector3(0f, 0.01f, -0.05f)));
                    headLiner.transform.localRotation = Quaternion.Inverse(headB.rotation) * visualRoot.transform.rotation;
                    headLiner.transform.localScale = new Vector3(0.18f, 0.17f, 0.17f) * invS;
                    Renderer lr = headLiner.GetComponent<Renderer>();
                    lr.sharedMaterial = linerMat;
                    lr.shadowCastingMode = ShadowCastingMode.Off;
                    lr.receiveShadows = false;
                    body.Add(lr);
                }
                rig.headPivot = headB;
                rig.legLPivot = legL;
                rig.legRPivot = legR;
                rig.armLPivot = shL;
                rig.armRPivot = shR;
                headPivotTf = headB;

                // Phase-5f: Build real Humanoid Avatars + wire all 53 Mobility Pro MoCap clips when present!
                RuntimeAnimatorController locoCtrl = HazmatAnimatorBuilder.BuildLocomotionController(out int mocapClips);
                List<Animator> rigAnimators = new List<Animator>(2);
                Avatar lod0Avatar = locoCtrl != null ? HazmatAnimatorBuilder.BuildHumanoidAvatarForInstance(lod0Rig, $"{HazmatAnimatorBuilder.OutDir}/Hazmat_LOD0_Avatar.asset", out int lod0Mapped) : null;
                if (locoCtrl != null && lod0Avatar != null && lod0Avatar.isValid && lod0Avatar.isHuman)
                {
                    Animator a0 = lod0Rig.AddComponent<Animator>();
                    a0.avatar = lod0Avatar;
                    a0.runtimeAnimatorController = locoCtrl;
                    a0.applyRootMotion = false;
                    a0.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                    rigAnimators.Add(a0);
                }

                if (hazmatLod1 != null)
                {
                    GameObject lod1Rig = new GameObject("Hazmat_LOD1_Rig");
                    lod1Rig.transform.SetParent(visualRoot.transform, false);
                    GameObject lod1Inst = (GameObject)PrefabUtility.InstantiatePrefab(hazmatLod1, lod1Rig.transform);
                    lod1Inst.name = "Hazmat_NBC_LOD1";
                    Renderer[] lod1Rends = WireHazmatNbcInstance(lod1Inst, visualRoot.transform, nbcSuitMat, nbcMaskMat, nbcGlassMat, nbcBootsMat, nbcGlovesMat, body);
                    // Match exact normalized transform of LOD0 so swap has zero pop/offset!
                    lod1Inst.transform.localPosition = lod0Inst.transform.localPosition;
                    lod1Inst.transform.localRotation = lod0Inst.transform.localRotation;
                    lod1Inst.transform.localScale = lod0Inst.transform.localScale;

                    if (rigAnimators.Count > 0)
                    {
                        Avatar lod1Avatar = HazmatAnimatorBuilder.BuildHumanoidAvatarForInstance(lod1Rig, $"{HazmatAnimatorBuilder.OutDir}/Hazmat_LOD1_Avatar.asset", out _);
                        if (lod1Avatar != null && lod1Avatar.isValid && lod1Avatar.isHuman)
                        {
                            Animator a1 = lod1Rig.AddComponent<Animator>();
                            a1.avatar = lod1Avatar;
                            a1.runtimeAnimatorController = locoCtrl;
                            a1.applyRootMotion = false;
                            a1.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                            rigAnimators.Add(a1);
                        }
                    }

                    LODGroup lg = visualRoot.AddComponent<LODGroup>();
                    lg.SetLODs(new[]
                    {
                        new LOD(0.22f, lod0Rends),
                        new LOD(0.02f, lod1Rends)
                    });
                    lg.RecalculateBounds();
                }

                rig.animators = rigAnimators.ToArray();
                rig.useBakedAnimator = rigAnimators.Count > 0;
                usingRealHazmat = true;
                Debug.Log($"[Phase-5f][Hazmat] Hooked real NBC Hazmat GLB (LOD1={hazmatLod1 != null}) | size={sz} | mocapClips={mocapClips} animators={rigAnimators.Count} useBaked={rig.useBakedAnimator} | {orientLog}");
            }
            else
            {
                body.Add(CreateHazmatPart(PrimitiveType.Capsule, "Torso", visualRoot.transform, new Vector3(0f, 1.15f, 0f), new Vector3(0.46f, 0.48f, 0.32f), suitMat));
                body.Add(CreateHazmatPart(PrimitiveType.Cube, "OxygenPack", visualRoot.transform, new Vector3(0f, 1.24f, -0.24f), new Vector3(0.32f, 0.48f, 0.18f), tankMat));

                GameObject headPivot = new GameObject("HeadPivot");
                headPivot.transform.SetParent(visualRoot.transform, false);
                headPivot.transform.localPosition = new Vector3(0f, 1.62f, 0f);
                body.Add(CreateHazmatPart(PrimitiveType.Sphere, "Hood", headPivot.transform, new Vector3(0f, 0.10f, 0f), new Vector3(0.32f, 0.34f, 0.32f), suitMat));
                body.Add(CreateHazmatPart(PrimitiveType.Cube, "Visor", headPivot.transform, new Vector3(0f, 0.10f, 0.13f), new Vector3(0.22f, 0.14f, 0.08f), visorMat));
                headPivotTf = headPivot.transform;

                GameObject legL = new GameObject("LegLPivot");
                legL.transform.SetParent(visualRoot.transform, false);
                legL.transform.localPosition = new Vector3(-0.14f, 0.78f, 0f);
                body.Add(CreateHazmatPart(PrimitiveType.Capsule, "LegL", legL.transform, new Vector3(0f, -0.38f, 0f), new Vector3(0.18f, 0.40f, 0.18f), suitMat));

                GameObject legR = new GameObject("LegRPivot");
                legR.transform.SetParent(visualRoot.transform, false);
                legR.transform.localPosition = new Vector3(0.14f, 0.78f, 0f);
                body.Add(CreateHazmatPart(PrimitiveType.Capsule, "LegR", legR.transform, new Vector3(0f, -0.38f, 0f), new Vector3(0.18f, 0.40f, 0.18f), suitMat));

                rig.headPivot = headPivotTf;
                rig.legLPivot = legL.transform;
                rig.legRPivot = legR.transform;
            }

            // Soft ground contact shadow quad (0.015m above carpet -> grounds boots cleanly at ~0.01ms GPU cost!)
            AddGroundContactShadow(visualRoot.transform, 0.96f, 0.56f, unlit);

            // Remote flashlight (STRICT LightShadows.None for locked 60 FPS on Adreno 618; no BeamHint cone or chest block!)
            GameObject torchPivot = new GameObject("TorchPivot");
            torchPivot.transform.SetParent(visualRoot.transform, false);
            torchPivot.transform.localPosition = new Vector3(0.24f, 1.42f, 0.28f);
            Light lt = torchPivot.AddComponent<Light>();
            lt.type = LightType.Spot;
            lt.color = new Color(1f, 0.96f, 0.88f, 1f);
            lt.intensity = 1.0f;
            lt.range = 10.0f;
            lt.spotAngle = 52f;
            lt.shadows = LightShadows.None;
            lt.renderMode = LightRenderMode.ForcePixel;

            rig.bodyRenderers = body.ToArray();
            rig.vestPatchRenderer = null;
            rig.torchPivot = torchPivot.transform;
            rig.remoteTorchLight = lt;
            rig.remoteBeamCone = null;
            if (!usingRealHazmat) rig.headPivot = headPivotTf;

            string path = $"{MpPrefabsDir}/NetworkedHazmatPlayer.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static Material BuildHazmatUrpLitMaterial(string matPath, Shader urpLitSh, string basePath, string normPath, string metallicSmoothPath, Color tint, float smooth, float bumpScale)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (m == null) m = new Material(urpLitSh);
            else m.shader = urpLitSh;

            Texture2D baseTex = !string.IsNullOrEmpty(basePath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(basePath) : null;
            Texture2D normTex = !string.IsNullOrEmpty(normPath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(normPath) : null;
            Texture2D msTex = !string.IsNullOrEmpty(metallicSmoothPath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(metallicSmoothPath) : null;

            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Metallic", 0.0f);
            m.SetTexture("_BaseMap", baseTex);
            if (msTex != null)
            {
                m.SetTexture("_MetallicGlossMap", msTex);
                m.SetFloat("_SmoothnessTextureChannel", 0f);
                m.SetFloat("_Smoothness", 1.0f);
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.DisableKeyword("_METALLICGLOSSMAP");
            }
            else
            {
                m.SetTexture("_MetallicGlossMap", null);
                m.SetFloat("_Smoothness", smooth);
                m.DisableKeyword("_METALLICSPECGLOSSMAP");
                m.DisableKeyword("_METALLICGLOSSMAP");
            }
            if (normTex != null && bumpScale > 0.001f)
            {
                m.SetTexture("_BumpMap", normTex);
                m.SetFloat("_BumpScale", bumpScale);
                m.EnableKeyword("_NORMALMAP");
            }
            else
            {
                m.SetTexture("_BumpMap", null);
                m.DisableKeyword("_NORMALMAP");
            }
            m.enableInstancing = false;
            SaveMat(m, matPath);
            Debug.Log($"[EasyBackrooms][HazmatURPLit] '{Path.GetFileName(matPath)}' base={baseTex != null} norm={normTex != null} metallicSmooth={msTex != null}");
            return m;
        }

        private static Material BuildHazmatSmokedGlassMaterial(string matPath, Shader unlitSh, Color smokedTint)
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (m == null) m = new Material(unlitSh);
            else m.shader = unlitSh;

            m.SetColor("_BaseColor", smokedTint);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_AlphaClip", 0f);
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_Cull", 2f); // Front face only -> zero double-layer clouding!
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = 3000;
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.DisableKeyword("_ALPHATEST_ON");
            m.SetTexture("_BaseMap", null);
            SaveMat(m, matPath);
            return m;
        }

        private static Renderer[] WireHazmatNbcInstance(GameObject inst, Transform visualRoot, Material suitMat, Material maskMat, Material glassMat, Material bootsMat, Material glovesMat, List<Renderer> allBody)
        {
            // PHASE-6 VERIFIED EXACT GLB PRIMITIVE MAPPING (Blender PLACEHOLDER export stripped material names!):
            //   Desirefx_me_GAS_MASK.002 / .003      -> maskMat   (2K black gas mask + lenses + filter)
            //   Desirefx_me_HAZMAT_SUIT.004          -> bootsMat  (Y = -0.05..2.47, black rubber boots)
            //   Desirefx_me_HAZMAT_SUIT.005          -> glovesMat (X = +-4.43, black rubber gloves)
            //   Desirefx_me_HAZMAT_SUIT.003[0]       -> suitMat   (7864 verts, main yellow suit)
            //   Desirefx_me_HAZMAT_SUIT.003[1]       -> glassMat  (315 verts, front visor oval -> 42% smoked glass!)
            //   Desirefx_me_HAZMAT_SUIT.007          -> suitMat   (SCBA oxygen pack / hose)
            Renderer[] rends = inst.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                r.shadowCastingMode = ShadowCastingMode.On;
                r.receiveShadows = true;
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr) { smr.updateWhenOffscreen = true; mesh = smr.sharedMesh; }
                else mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                int verts = mesh != null ? mesh.vertexCount : 0;

                string rn = r.gameObject.name.ToLowerInvariant();
                Material[] src = r.sharedMaterials;
                int slotCount = Mathf.Max(1, src != null ? src.Length : 1);
                Material[] dst = new Material[slotCount];
                string assigned = string.Empty;

                if (slotCount >= 2 && (rn.Contains("003") || verts > 6000))
                {
                    dst[0] = suitMat;
                    dst[1] = glassMat;
                    for (int mi = 2; mi < slotCount; mi++) dst[mi] = suitMat;
                    assigned = "suit+GLASS";
                }
                else
                {
                    for (int mi = 0; mi < slotCount; mi++)
                    {
                        string mn = (src != null && mi < src.Length && src[mi] != null) ? src[mi].name.ToLowerInvariant() : string.Empty;
                        if (mn.Contains("glass") || rn.Contains("glass") || (rn.Contains("003") && verts > 0 && verts <= 650) || (rn.Contains("hazmat_suit") && verts > 0 && verts <= 500))
                            dst[mi] = glassMat;
                        else if (mn.Contains("boot") || rn.Contains("boot") || rn.Contains("004"))
                            dst[mi] = bootsMat;
                        else if (mn.Contains("glove") || rn.Contains("hand") || rn.Contains("005"))
                            dst[mi] = glovesMat;
                        else if (mn.Contains("mask") || rn.Contains("mask") || rn.Contains("gas_mask"))
                            dst[mi] = maskMat;
                        else
                            dst[mi] = suitMat;
                        assigned += (mi > 0 ? "+" : "") + (dst[mi] != null ? dst[mi].name : "null");
                    }
                }
                r.sharedMaterials = dst;
                if (!allBody.Contains(r)) allBody.Add(r);
                Debug.Log($"[Phase-6][HazmatMat] '{r.gameObject.name}' verts={verts} slots={slotCount} -> {assigned}");
            }
            return rends;
        }

        private static void AddGroundContactShadow(Transform parent, float diameter, float maxAlpha, Shader unlitSh)
        {
            const string texPath = A24MatsDir + "/T_ContactShadow.png";
            const string matPath = A24MatsDir + "/M_ContactShadow.mat";
            if (!File.Exists(texPath))
            {
                const int s = 128;
                Texture2D t = new Texture2D(s, s, TextureFormat.RGBA32, false);
                Vector2 c = new Vector2(s * 0.5f, s * 0.5f);
                for (int y = 0; y < s; y++)
                {
                    for (int x = 0; x < s; x++)
                    {
                        float d = Mathf.Clamp01(Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), c) / (s * 0.5f));
                        float a = Mathf.Pow(1f - d, 1.85f) * maxAlpha;
                        t.SetPixel(x, y, new Color(0.02f, 0.018f, 0.012f, a));
                    }
                }
                t.Apply();
                File.WriteAllBytes(texPath, t.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(t);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
            Material sm = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (sm == null) sm = new Material(unlitSh);
            else sm.shader = unlitSh;
            sm.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
            sm.SetColor("_BaseColor", Color.white);
            sm.SetFloat("_Surface", 1f);
            sm.SetFloat("_Blend", 0f);
            sm.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            sm.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            sm.SetFloat("_ZWrite", 0f);
            sm.SetOverrideTag("RenderType", "Transparent");
            sm.renderQueue = 2990;
            sm.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            SaveMat(sm, matPath);

            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "ContactShadow";
            UnityEngine.Object.DestroyImmediate(q.GetComponent<Collider>());
            q.transform.SetParent(parent, false);
            q.transform.localPosition = new Vector3(0f, 0.015f, 0f);
            q.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            q.transform.localScale = new Vector3(diameter, diameter, 1f);
            Renderer qr = q.GetComponent<Renderer>();
            qr.sharedMaterial = sm;
            qr.shadowCastingMode = ShadowCastingMode.Off;
            qr.receiveShadows = false;
        }

        private static Renderer CreateHazmatPart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private static GameObject BuildMatchStatePrefab()
        {
            GameObject go = new GameObject("UnlistedMatchNetworkState");
            go.AddComponent<NetworkObject>();
            go.AddComponent<UnlistedMatchNetworkState>();
            string path = $"{MpPrefabsDir}/UnlistedMatchNetworkState.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(go, path);
            UnityEngine.Object.DestroyImmediate(go);
            return saved;
        }

        private static UnlistedMultiplayerCoordinator BuildMultiplayerStack(GameObject hazmatPrefab, GameObject matchStatePrefab)
        {
            // CRITICAL NGO 3.x FIX: Persist a real NetworkPrefabsList ScriptableObject asset so
            // both Host and Client serialize identical prefab hashes (zero empty client lobby!).
            const string listPath = "Assets/Settings/MP_NetworkPrefabsList.asset";
            Directory.CreateDirectory("Assets/Settings");
            NetworkPrefabsList prefabsList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(listPath);
            if (prefabsList == null)
            {
                prefabsList = ScriptableObject.CreateInstance<NetworkPrefabsList>();
                AssetDatabase.CreateAsset(prefabsList, listPath);
            }
            if (hazmatPrefab != null && !prefabsList.Contains(hazmatPrefab))
                prefabsList.Add(new NetworkPrefab { Prefab = hazmatPrefab });
            if (matchStatePrefab != null && !prefabsList.Contains(matchStatePrefab))
                prefabsList.Add(new NetworkPrefab { Prefab = matchStatePrefab });
            EditorUtility.SetDirty(prefabsList);
            AssetDatabase.SaveAssets();

            GameObject nmGo = new GameObject("NetworkManager");
            NetworkManager nm = nmGo.AddComponent<NetworkManager>();
            UnityTransport utp = nmGo.AddComponent<UnityTransport>();
            nm.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = utp,
                PlayerPrefab = hazmatPrefab,
                EnableSceneManagement = false
            };
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabsList);
            EditorUtility.SetDirty(nm);

            GameObject sysGo = new GameObject("UnlistedMultiplayerSystem");
            UnlistedSessionManager sess = sysGo.AddComponent<UnlistedSessionManager>();
            UnlistedVivoxProximity vivox = sysGo.AddComponent<UnlistedVivoxProximity>();
            MimicVoiceBuffer mimic = sysGo.AddComponent<MimicVoiceBuffer>();
            UnlistedMultiplayerCoordinator coord = sysGo.AddComponent<UnlistedMultiplayerCoordinator>();
            coord.sessionManager = sess;
            coord.vivox = vivox;
            coord.mimicBuffer = mimic;
            coord.matchStatePrefab = matchStatePrefab != null ? matchStatePrefab.GetComponent<UnlistedMatchNetworkState>() : null;
            return coord;
        }

        private static UnlistedHorrorDirector BuildHorrorDirectorAndStalker(out bool usingRealGlb)
        {
            usingRealGlb = false;
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
            Directory.CreateDirectory("Assets/LiminalityPort/Materials");
            Material wireMat = GetOrCreateSimpleMat("Assets/LiminalityPort/Materials/M_Stalker_Wire.mat", urpLit, new Color(0.025f, 0.025f, 0.022f, 1f), 0.04f);

            GameObject dirGo = new GameObject("UnlistedHorrorDirector");
            UnlistedHorrorDirector director = dirGo.AddComponent<UnlistedHorrorDirector>();

            GameObject entity = new GameObject("Stalker_Entity");
            entity.transform.SetParent(dirGo.transform, false);

            NavMeshAgent agent = entity.AddComponent<NavMeshAgent>();
            agent.radius = 0.60f; // Matches wider uniform 3.65m Bacteria rig cleanly!
            agent.height = 2.15f;
            agent.baseOffset = 0f; // STRICT y=0 grounded onto continuous NavMesh!
            agent.speed = 2.0f;
            agent.angularSpeed = 300f;
            agent.acceleration = 14f;
            agent.stoppingDistance = 0.65f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;

            UnlistedEntityAI ai = entity.AddComponent<UnlistedEntityAI>();

            // Auto-hook Bacteria.glb safely: convert glTF materials to double-sided URP Simple Lit so Android
            // NEVER strips or hides the monster, and ground strictly to 2.55m using real mesh vertex bounds!
            GameObject glbPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BacteriaGlbPath);
            if (glbPrefab != null)
            {
                GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(glbPrefab, entity.transform);
                model.name = "Bacteria_GLB_Model";
                int totalTris = 0;
                int matCount = 0;
                bool hasTex = false;
                Renderer[] rends = model.GetComponentsInChildren<Renderer>(true);
                for (int ri = 0; ri < rends.Length; ri++)
                {
                    Renderer r = rends[ri];
                    r.shadowCastingMode = ShadowCastingMode.On;
                    r.receiveShadows = true;
                    r.forceRenderingOff = false;
                    if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                    {
                        // CRITICAL: stops Unity frustum-culling off-center Sketchfab rigged bones!
                        smr.updateWhenOffscreen = true;
                        totalTris += smr.sharedMesh.triangles.Length / 3;
                    }
                    else if (r.GetComponent<MeshFilter>()?.sharedMesh != null)
                    {
                        totalTris += r.GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3;
                    }

                    Material[] srcMats = r.sharedMaterials;
                    Material[] outMats = new Material[srcMats.Length];
                    for (int mi = 0; mi < srcMats.Length; mi++)
                    {
                        Material src = srcMats[mi];
                        Texture baseTex = null;
                        if (src != null)
                        {
                            if (src.HasProperty("baseColorTexture")) baseTex = src.GetTexture("baseColorTexture");
                            if (baseTex == null && src.HasProperty("_BaseMap")) baseTex = src.GetTexture("_BaseMap");
                            if (baseTex == null && src.HasProperty("_MainTex")) baseTex = src.GetTexture("_MainTex");
                        }
                        if (baseTex != null) hasTex = true;

                        string safeMatPath = $"Assets/LiminalityPort/Materials/M_Bacteria_Mat_{ri}_{mi}.mat";
                        Material m = AssetDatabase.LoadAssetAtPath<Material>(safeMatPath);
                        if (m == null) m = new Material(urpLit);
                        else m.shader = urpLit;
                        // Dark matte charcoal (not invisible 0,0,0!) so silhouette catches flashlight & lit halls clearly!
                        m.SetColor("_BaseColor", baseTex != null ? Color.white : new Color(0.11f, 0.10f, 0.09f, 1f));
                        if (baseTex != null) m.SetTexture("_BaseMap", baseTex);
                        m.SetFloat("_Smoothness", 0.22f);
                        m.SetFloat("_Cull", 0f); // Double-sided!
                        SaveMat(m, safeMatPath);
                        outMats[mi] = m;
                        matCount++;
                    }
                    r.sharedMaterials = outMats;
                }

                // Hook real 47-joint Blender rig bones additively (skipping mesh-wrapper nodes like Head_47!)
                Transform hipBone = FindBoneByContains(model.transform, "hip");
                Transform chestBone = FindBoneByContains(model.transform, "chest");
                Transform shoulderL = FindBoneByContains(model.transform, "shoulder l");
                Transform shoulderR = FindBoneByContains(model.transform, "shoulder r");
                Transform headBone = FindBoneByContains(model.transform, "head") ?? FindBoneByContains(model.transform, "neck");

                // Uniformly taller & proportionally wider 3.65m titan (equal X/Y/Z scale, zero squashing!)
                Vector3 normSize = AlignAndNormalizeModelUpright(model, entity.transform, 3.65f, hipBone, chestBone, shoulderL, shoulderR, out string orientLog);

                ai.torsoPivot = chestBone ?? hipBone;
                ai.headPivot = headBone;
                ai.armLPivot = shoulderL;
                ai.armRPivot = shoulderR;
                ai.isFullModelGlb = true;
                usingRealGlb = true;
                Debug.Log($"[T-109d][Entity] Hooked Bacteria.glb -> renderers={rends.Length} tris={totalTris} mats={matCount} hasTex={hasTex} normSize={normSize} {orientLog}");
            }
            else
            {
                // Thick unmistakable 2.65m tall wire-tendril monster fallback (visible even in dim hallways!)
                BuildWireTendrilRig(entity.transform, wireMat, ai);
                ai.isFullModelGlb = false;
            }

            // Ground contact shadow quad under Bacteria so its spider legs anchor cleanly to carpet!
            Shader unlitShadow = Shader.Find("Universal Render Pipeline/Unlit") ?? urpLit;
            AddGroundContactShadow(entity.transform, 1.38f, 0.54f, unlitShadow);

            director.primaryEntity = ai;
            entity.SetActive(false);
            return director;
        }

        private static Vector3 AlignAndNormalizeModelUpright(
            GameObject model, Transform entityRoot, float targetHeight,
            Transform hipBone, Transform chestBone, Transform shoulderL, Transform shoulderR,
            out string orientLog)
        {
            model.transform.localPosition = Vector3.zero;
            model.transform.localScale = Vector3.one;
            // Preserve glTF prefab root rotation initially, then measure true spine vector!
            Quaternion initialRot = model.transform.rotation;
            string method = "none";

            // Step 1: Stand spine UPRIGHT along entity +Y
            Vector3 rawSpine = Vector3.up;
            if (hipBone != null && chestBone != null && (chestBone.position - hipBone.position).sqrMagnitude > 0.0001f)
            {
                rawSpine = (chestBone.position - hipBone.position).normalized;
                method = "hip->chest";
            }
            else
            {
                // Fallback: align longest mesh axis upright if skeleton names missing
                Bounds rawB = ComputeEntitySpaceBounds(model, entityRoot);
                if (rawB.size.x > rawB.size.y && rawB.size.x >= rawB.size.z) { rawSpine = Vector3.right; method = "axisX"; }
                else if (rawB.size.z > rawB.size.y && rawB.size.z >= rawB.size.x) { rawSpine = Vector3.forward; method = "axisZ"; }
                else { rawSpine = Vector3.up; method = "axisY"; }
            }

            if (Vector3.Dot(rawSpine, Vector3.up) < 0.96f)
            {
                Quaternion standUp = Quaternion.FromToRotation(rawSpine, Vector3.up);
                model.transform.rotation = standUp * model.transform.rotation;
            }

            // Step 2: Face straight forward (+Z) perpendicular to shoulder line so monster NEVER crab-walks!
            float yawFix = 0f;
            if (shoulderL != null && shoulderR != null)
            {
                Vector3 lr = shoulderR.position - shoulderL.position;
                lr.y = 0f;
                if (lr.sqrMagnitude > 0.0001f)
                {
                    Vector3 fwd = Vector3.Cross(lr.normalized, Vector3.up); // LH: right x up = forward
                    yawFix = Vector3.SignedAngle(fwd, Vector3.forward, Vector3.up);
                    model.transform.rotation = Quaternion.Euler(0f, yawFix, 0f) * model.transform.rotation;
                }
            }

            // Step 3: Scale strictly by upright vertical height (2.55m) and plant feet flat at y = 0.00m!
            Bounds b = ComputeEntitySpaceBounds(model, entityRoot);
            if (b.size.y < 0.05f)
            {
                orientLog = $"method={method} initRot={initialRot.eulerAngles} rawSpine={rawSpine} EMPTY_BOUNDS";
                return Vector3.zero;
            }

            float s = targetHeight / Mathf.Clamp(b.size.y, 0.05f, 200f);
            model.transform.localScale = Vector3.one * s;
            Bounds scaledB = ComputeEntitySpaceBounds(model, entityRoot);
            model.transform.localPosition = new Vector3(-scaledB.center.x, -scaledB.min.y, -scaledB.center.z);
            Bounds finalB = ComputeEntitySpaceBounds(model, entityRoot);
            orientLog = $"method={method} initRot={initialRot.eulerAngles} rawSpine={rawSpine} yawFix={yawFix:F1} finalMinY={finalB.min.y:F3} finalMaxY={finalB.max.y:F3}";
            return finalB.size;
        }

        private static Bounds ComputeEntitySpaceBounds(GameObject model, Transform entityRoot)
        {
            bool hasBounds = false;
            Bounds combined = default;
            Matrix4x4 invRoot = entityRoot.worldToLocalMatrix;

            foreach (MeshFilter mf in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                EncapsulateTransformedBounds(ref combined, ref hasBounds, mf.sharedMesh.bounds, invRoot * mf.transform.localToWorldMatrix);
            }
            foreach (SkinnedMeshRenderer smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                EncapsulateTransformedBounds(ref combined, ref hasBounds, smr.sharedMesh.bounds, invRoot * smr.transform.localToWorldMatrix);
            }
            return combined;
        }

        private static Transform FindBoneByContains(Transform root, string needle)
        {
            string low = needle.ToLowerInvariant();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root) continue;
                if (t.GetComponentsInChildren<Renderer>(true).Length > 0) continue; // skip mesh wrappers like Head_47 / Body_46
                if (t.name.ToLowerInvariant().Contains(low)) return t;
            }
            return null;
        }

        private static Transform FindBoneByExact(Transform root, string exactName)
        {
            string low = exactName.ToLowerInvariant();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root) continue;
                if (t.GetComponentsInChildren<Renderer>(true).Length > 0) continue;
                if (t.name.ToLowerInvariant() == low) return t;
            }
            return null;
        }

        private static void EncapsulateTransformedBounds(ref Bounds combined, ref bool hasBounds, Bounds localB, Matrix4x4 m)
        {
            Vector3 c = localB.center;
            Vector3 e = localB.extents;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 pt = m.MultiplyPoint3x4(c + new Vector3(e.x * sx, e.y * sy, e.z * sz));
                        if (!hasBounds) { combined = new Bounds(pt, Vector3.zero); hasBounds = true; }
                        else combined.Encapsulate(pt);
                    }
        }

        private static void BuildWireTendrilRig(Transform root, Material mat, UnlistedEntityAI ai)
        {
            // Bowed unmistakably visible dark limbs anchored strictly at y = 0 -> 2.65m tall!
            Transform legL = MakePivot("LegLPivot", root, new Vector3(-0.20f, 1.26f, 0f));
            AddStrut(legL, "ThighL", new Vector3(-0.04f, -0.32f, 0.05f), new Vector3(-14f, 0f, 6f), new Vector3(0.11f, 0.40f, 0.11f), mat);
            AddStrut(legL, "ShinL", new Vector3(-0.06f, -0.94f, -0.02f), new Vector3(12f, 0f, -4f), new Vector3(0.085f, 0.40f, 0.085f), mat);

            Transform legR = MakePivot("LegRPivot", root, new Vector3(0.20f, 1.26f, 0f));
            AddStrut(legR, "ThighR", new Vector3(0.05f, -0.30f, -0.04f), new Vector3(10f, 0f, -8f), new Vector3(0.11f, 0.40f, 0.11f), mat);
            AddStrut(legR, "ShinR", new Vector3(0.07f, -0.94f, 0.03f), new Vector3(-10f, 0f, 5f), new Vector3(0.085f, 0.40f, 0.085f), mat);

            Transform torso = MakePivot("TorsoPivot", root, new Vector3(0f, 1.26f, 0f));
            AddStrut(torso, "SpineA", new Vector3(0f, 0.30f, 0.03f), new Vector3(14f, 0f, -6f), new Vector3(0.14f, 0.36f, 0.12f), mat);
            AddStrut(torso, "SpineB", new Vector3(0.04f, 0.72f, 0.09f), new Vector3(22f, 0f, 8f), new Vector3(0.13f, 0.34f, 0.11f), mat);
            AddStrut(torso, "RibL1", new Vector3(-0.22f, 0.56f, 0.04f), new Vector3(0f, 18f, 74f), new Vector3(0.07f, 0.28f, 0.07f), mat);
            AddStrut(torso, "RibR1", new Vector3(0.24f, 0.62f, 0.06f), new Vector3(12f, -20f, -70f), new Vector3(0.07f, 0.30f, 0.07f), mat);
            AddStrut(torso, "ShoulderBar", new Vector3(0.02f, 0.86f, 0.08f), new Vector3(0f, 0f, 82f), new Vector3(0.10f, 0.42f, 0.10f), mat);

            Transform armL = MakePivot("ArmLPivot", torso, new Vector3(-0.36f, 0.84f, 0.06f));
            AddStrut(armL, "UpperArmL", new Vector3(-0.08f, -0.36f, 0.05f), new Vector3(-16f, 0f, 12f), new Vector3(0.085f, 0.40f, 0.085f), mat);
            AddStrut(armL, "ForeArmL", new Vector3(-0.14f, -0.90f, 0.14f), new Vector3(-22f, 0f, 4f), new Vector3(0.068f, 0.46f, 0.068f), mat);

            Transform armR = MakePivot("ArmRPivot", torso, new Vector3(0.38f, 0.82f, 0.08f));
            AddStrut(armR, "UpperArmR", new Vector3(0.09f, -0.38f, 0.02f), new Vector3(-8f, 0f, -16f), new Vector3(0.085f, 0.42f, 0.085f), mat);
            AddStrut(armR, "ForeArmR", new Vector3(0.15f, -0.94f, 0.12f), new Vector3(-26f, 0f, -6f), new Vector3(0.068f, 0.48f, 0.068f), mat);

            Transform head = MakePivot("HeadPivot", torso, new Vector3(0.03f, 0.96f, 0.12f));
            AddStrut(head, "Neck", new Vector3(0f, 0.12f, 0.04f), new Vector3(24f, 0f, -8f), new Vector3(0.10f, 0.18f, 0.10f), mat);
            AddStrut(head, "CrownL", new Vector3(-0.10f, 0.30f, 0.02f), new Vector3(-12f, 20f, 24f), new Vector3(0.075f, 0.24f, 0.075f), mat);
            AddStrut(head, "CrownR", new Vector3(0.11f, 0.32f, -0.02f), new Vector3(14f, -15f, -28f), new Vector3(0.075f, 0.26f, 0.075f), mat);
            AddStrut(head, "CrownC", new Vector3(0.01f, 0.36f, 0.08f), new Vector3(26f, 0f, 6f), new Vector3(0.095f, 0.24f, 0.095f), mat);

            ai.legLPivot = legL;
            ai.legRPivot = legR;
            ai.torsoPivot = torso;
            ai.armLPivot = armL;
            ai.armRPivot = armR;
            ai.headPivot = head;
        }

        private static Transform MakePivot(string name, Transform parent, Vector3 localPos)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            return go.transform;
        }

        private static void AddStrut(Transform parent, string name, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localEulerAngles = euler;
            go.transform.localScale = scale;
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

        private static Material MakeUnlitMat(string path, Shader sh, Color color)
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
            // Auto-increment Android bundleVersionCode from CI GITHUB_RUN_NUMBER so every APK updates cleanly in-place!
            string runNumStr = Environment.GetEnvironmentVariable("GITHUB_RUN_NUMBER");
            if (string.IsNullOrEmpty(runNumStr)) runNumStr = GetArg("-versionCode", "1");
            if (!int.TryParse(runNumStr, out int verCode) || verCode < 1) verCode = 1;
            PlayerSettings.Android.bundleVersionCode = verCode;
            PlayerSettings.bundleVersion = $"0.5.{verCode}";
            Debug.Log($"[Updater][Version] bundleVersion={PlayerSettings.bundleVersion} (code={verCode})");
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.MTRendering = true;
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;

            // Link locked public UGS Production Cloud Project ID (non-secret!)
            UnityEngine.Object[] psAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (psAssets != null && psAssets.Length > 0)
            {
                SerializedObject psSo = new SerializedObject(psAssets[0]);
                SerializedProperty cpId = psSo.FindProperty("cloudProjectId");
                if (cpId != null) cpId.stringValue = UnlistedUgsConfig.ProjectId;
                psSo.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
            }

            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLES3 });

            ConfigureReleaseKeystore();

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

        private static void BuildHi8IconsAndAppIcon()
        {
            // 1) Luminance-alpha slice 4x4 flat Hi8 VCR icon sheet -> 16 crisp 128x128 transparent RGBA PNGs (zero green chroma halo!)
            const string sheetPath = "Assets/Art/UI/Hi8IconSheet.jpg";
            const string uiOutDir = "Assets/Resources/UI/Hi8";
            if (File.Exists(sheetPath))
            {
                Directory.CreateDirectory(uiOutDir);
                Texture2D sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (sheet.LoadImage(File.ReadAllBytes(sheetPath), false))
                {
                    string[] names =
                    {
                        "torch", "crouch", "sprint", "mic_on",
                        "mic_off", "pause", "play", "stop",
                        "batt_3", "batt_low", "tape", "brackets",
                        "warning", "exit_door", "speaker", "reticle"
                    };
                    int cw = sheet.width / 4;
                    int ch = sheet.height / 4;
                    Color32 phosphor = new Color32(230, 227, 214, 255); // #E6E3D6
                    const int outSize = 128;
                    int padPx = 14;
                    int fitSize = outSize - padPx * 2;

                    for (int row = 0; row < 4; row++)
                    {
                        int yBase = (3 - row) * ch; // Flip Y: row 0 = top row of image!
                        for (int col = 0; col < 4; col++)
                        {
                            int xBase = col * cw;
                            int minX = cw, maxX = -1, minY = ch, maxY = -1;
                            float[] alphaCell = new float[cw * ch];

                            for (int y = 0; y < ch; y++)
                            {
                                for (int x = 0; x < cw; x++)
                                {
                                    Color c = sheet.GetPixel(xBase + x, yBase + y);
                                    float luma = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                                    float a = Mathf.Clamp01((luma - 0.10f) / 0.68f);
                                    alphaCell[y * cw + x] = a;
                                    if (a > 0.15f)
                                    {
                                        if (x < minX) minX = x;
                                        if (x > maxX) maxX = x;
                                        if (y < minY) minY = y;
                                        if (y > maxY) maxY = y;
                                    }
                                }
                            }

                            Texture2D iconTex = new Texture2D(outSize, outSize, TextureFormat.RGBA32, false);
                            Color32[] clearBuf = new Color32[outSize * outSize];
                            iconTex.SetPixels32(clearBuf);

                            if (maxX >= minX && maxY >= minY)
                            {
                                int bw = Mathf.Max(1, maxX - minX + 1);
                                int bh = Mathf.Max(1, maxY - minY + 1);
                                float scale = fitSize / (float)Mathf.Max(bw, bh);
                                int dstW = Mathf.Clamp(Mathf.RoundToInt(bw * scale), 1, fitSize);
                                int dstH = Mathf.Clamp(Mathf.RoundToInt(bh * scale), 1, fitSize);
                                int ox = (outSize - dstW) / 2;
                                int oy = (outSize - dstH) / 2;

                                for (int dy = 0; dy < dstH; dy++)
                                {
                                    float sy = minY + (dy + 0.5f) / dstH * bh - 0.5f;
                                    int y0 = Mathf.Clamp(Mathf.FloorToInt(sy), 0, ch - 1);
                                    int y1 = Mathf.Clamp(y0 + 1, 0, ch - 1);
                                    float ty = Mathf.Clamp01(sy - y0);
                                    for (int dx = 0; dx < dstW; dx++)
                                    {
                                        float sx = minX + (dx + 0.5f) / dstW * bw - 0.5f;
                                        int x0 = Mathf.Clamp(Mathf.FloorToInt(sx), 0, cw - 1);
                                        int x1 = Mathf.Clamp(x0 + 1, 0, cw - 1);
                                        float tx = Mathf.Clamp01(sx - x0);

                                        float a00 = alphaCell[y0 * cw + x0];
                                        float a10 = alphaCell[y0 * cw + x1];
                                        float a01 = alphaCell[y1 * cw + x0];
                                        float a11 = alphaCell[y1 * cw + x1];
                                        float a = Mathf.Lerp(Mathf.Lerp(a00, a10, tx), Mathf.Lerp(a01, a11, tx), ty);
                                        if (a > 0.01f)
                                        {
                                            byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                                            iconTex.SetPixel(ox + dx, oy + dy, new Color32(phosphor.r, phosphor.g, phosphor.b, ab));
                                        }
                                    }
                                }
                            }
                            iconTex.Apply();
                            File.WriteAllBytes($"{uiOutDir}/{names[row * 4 + col]}.png", iconTex.EncodeToPNG());
                            UnityEngine.Object.DestroyImmediate(iconTex);
                        }
                    }
                    Debug.Log($"[Phase-5e][UI] Sliced 16 crisp transparent Hi8 icons (luminance alpha) -> {uiOutDir}/");
                }
                UnityEngine.Object.DestroyImmediate(sheet);
            }

            // 2) Wire Official 1024x1024 A24 Peeking NBC Hazmat Launcher Icon (Legacy, Round & Adaptive!)
            const string iconSrcPath = "Assets/Art/AppIcon/UnlistedAppIcon.jpg";
            const string iconPngPath = "Assets/Art/AppIcon/UnlistedAppIcon.png";
            const string iconFgPath = "Assets/Art/AppIcon/UnlistedAppIcon_FG.png";
            const string iconBgPath = "Assets/Art/AppIcon/UnlistedAppIcon_BG.png";
            if (File.Exists(iconSrcPath))
            {
                Texture2D raw = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (raw.LoadImage(File.ReadAllBytes(iconSrcPath), false))
                {
                    // Full-bleed 1024x1024 peeking Hazmat for Legacy, Round & Adaptive Background (matches One UI squircle edge-to-edge!)
                    File.WriteAllBytes(iconPngPath, raw.EncodeToPNG());
                    File.WriteAllBytes(iconBgPath, raw.EncodeToPNG());

                    // 100% transparent 1024x1024 Adaptive Foreground so Unity NEVER draws its default white cube over the Hazmat face!
                    int S = 1024;
                    Texture2D fg = new Texture2D(S, S, TextureFormat.RGBA32, false);
                    Color32[] clearPx = new Color32[S * S];
                    fg.SetPixels32(clearPx);
                    fg.Apply();
                    File.WriteAllBytes(iconFgPath, fg.EncodeToPNG());

                    UnityEngine.Object.DestroyImmediate(fg);
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                    Texture2D iconAsset = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPngPath);
                    Texture2D bgAsset = AssetDatabase.LoadAssetAtPath<Texture2D>(iconBgPath);
                    Texture2D fgAsset = AssetDatabase.LoadAssetAtPath<Texture2D>(iconFgPath);
                    if (iconAsset != null)
                    {
                        int[] anySizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Android, IconKind.Any);
                        Texture2D[] legacyArr = new Texture2D[anySizes.Length];
                        for (int i = 0; i < legacyArr.Length; i++) legacyArr[i] = iconAsset;
                        PlayerSettings.SetIcons(NamedBuildTarget.Android, legacyArr, IconKind.Any);
                        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { iconAsset }, IconKind.Any);

                        try
                        {
                            // Zero UnityEditor.Android asmdef dependency: detect Adaptive via maxLayerCount >= 2 (never fragile ToString matching!)
                            PlatformIconKind[] kinds = PlayerSettings.GetSupportedIconKinds(NamedBuildTarget.Android);
                            for (int ki = 0; ki < kinds.Length; ki++)
                            {
                                PlatformIconKind k = kinds[ki];
                                string kn = k.ToString();
                                PlatformIcon[] slots = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, k);
                                if (slots == null || slots.Length == 0) continue;
                                int maxL = slots[0].maxLayerCount;
                                if (maxL >= 2 || kn.IndexOf("Adaptive", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    for (int i = 0; i < slots.Length; i++)
                                    {
                                        int layers = Math.Max(2, slots[i].maxLayerCount);
                                        Texture2D[] texArr = new Texture2D[layers];
                                        texArr[0] = bgAsset ?? iconAsset; // Full-bleed peeking Hazmat background
                                        texArr[1] = fgAsset;              // Pure transparent foreground -> kills white Unity cube!
                                        for (int li = 2; li < layers; li++) texArr[li] = fgAsset;
                                        slots[i].SetTextures(texArr);
                                    }
                                    PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, k, slots);
                                    Debug.Log($"[Phase-5f][Icon] Set Adaptive kind='{kn}' slots={slots.Length} layers={maxL} (full-bleed BG + transparent FG).");
                                }
                                else
                                {
                                    for (int i = 0; i < slots.Length; i++)
                                        slots[i].SetTexture(iconAsset);
                                    PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, k, slots);
                                    Debug.Log($"[Phase-5f][Icon] Set single-layer kind='{kn}' slots={slots.Length} layers={maxL}.");
                                }
                            }
                            AssetDatabase.SaveAssets();
                        }
                        catch (Exception ex)
                        {
                            Debug.LogWarning($"[Phase-5f][Icon] Adaptive/Round icon note: {ex.Message}");
                        }
                        Debug.Log("[Phase-5f][Icon] Assigned official 1024x1024 A24 NBC Hazmat launcher icon (Legacy + Round + Adaptive, zero Unity logo).");
                    }
                }
                UnityEngine.Object.DestroyImmediate(raw);
            }
        }

        private static void EnsureAlwaysIncludedShaders()
        {
            string[] shaderNames =
            {
                "Unlisted/LiminalWorldMap",
                "Unlisted/DustMotes",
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
            if (sh == null) throw new Exception("[T-109] Shader 'Hidden/Unlisted/VhsUber' failed to compile or was not found!");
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

        private static void ConfigureReleaseKeystore()
        {
            string ksName = GetArg("-androidKeystoreName", string.Empty);
            string ksPass = GetArg("-androidKeystorePass", GetArg("-androidKeystorePassword", string.Empty));
            string kaName = GetArg("-androidKeyaliasName", GetArg("-androidKeyAlias", string.Empty));
            string kaPass = GetArg("-androidKeyaliasPass", GetArg("-androidKeyAliasPassword", string.Empty));
            bool isCi = string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase);

            if (string.IsNullOrEmpty(ksName))
            {
                if (isCi)
                    throw new Exception("[Updater][Signing] Missing -androidKeystoreName on CI! Refusing to emit an unsigned/debug APK.");
                Debug.Log("[Updater][Signing] Local build without -androidKeystoreName; leaving default keystore.");
                return;
            }

            string ksFull = Path.IsPathRooted(ksName) ? ksName : Path.GetFullPath(ksName);
            if (!File.Exists(ksFull))
            {
                string cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), Path.GetFileName(ksName));
                if (File.Exists(cwdCandidate)) ksFull = cwdCandidate;
            }

            if (!File.Exists(ksFull) || string.IsNullOrEmpty(ksPass) || string.IsNullOrEmpty(kaName) || string.IsNullOrEmpty(kaPass))
                throw new Exception($"[Updater][Signing] Incomplete release keystore args (fileExists={File.Exists(ksFull)}, hasKsPass={!string.IsNullOrEmpty(ksPass)}, hasAlias={!string.IsNullOrEmpty(kaName)}, hasAliasPass={!string.IsNullOrEmpty(kaPass)}).");

            // Never log passwords or alias secrets!
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = ksFull;
            PlayerSettings.Android.keystorePass = ksPass;
            PlayerSettings.Android.keyaliasName = kaName;
            PlayerSettings.Android.keyaliasPass = kaPass;
            Debug.Log($"[Updater][Signing] Custom release keystore ENABLED (size={new FileInfo(ksFull).Length} B).");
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
