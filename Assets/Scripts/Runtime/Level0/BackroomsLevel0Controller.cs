using System;
using System.Collections.Generic;
using SteamAudio;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Material = UnityEngine.Material;
using Matrix4x4 = UnityEngine.Matrix4x4;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Phase 1.1 / T-101 60 FPS Level 0 Showcase Controller:
    /// - Static Mesh.CombineMeshes batching grouped by material (slashes ~439 draws -> <90!).
    /// - 100% clean no-border OfficeCeiling001 across a SINGLE 28x28m ceiling quad.
    /// - Zero DepthNormals prepass on A71_Balanced (SSAO OFF + soft 0.1ms CornerAO strips!).
    /// - Hazmat LOD preview OFF by default on boot (toggleable ON in GFX menu).
    /// - High-contrast Liminality lighting: Trilight ~35%, 6 spaced unshadowed 4000K lights
    ///   with 18m distance culling, bright warm pools + moody dark corners + HDR bloom diffusers.
    /// </summary>
    public sealed class BackroomsLevel0Controller : MonoBehaviour
    {
        [Header("URP Forward+ Quality Presets & Renderers")]
        public UniversalRenderPipelineAsset presetBalanced;
        public UniversalRenderPipelineAsset presetHigh;
        public UniversalRenderPipelineAsset presetUltra;
        public UniversalRendererData[] rendererDataAssets;
        public VolumeProfile globalVolumeProfile;

        [Header("PBR Materials (Built & Saved by HeadlessAndroidBuilder)")]
        public Material wallpaperMainMat;
        public Material wallpaperAltMat;
        public Material carpetMat;
        public Material baseboardMat;
        public Material ceilingOfficeMat;
        public Material leakWallSeepMat;
        public Material leakDripsMat;
        public Material cornerAoMat;
        public Material trofferCleanMat;
        public Material trofferDirtyMat;
        public Material trofferAbandonedMat;
        public Material trofferDiffuserLitMat;
        public Material trofferDiffuserFlickerMat;
        public Material outletMat;
        public Material switchMat;
        public Material wetFloorSignMat;
        public Material filingCabinetMat;
        public Material vcrMat;
        public Material smokeDetectorMat;
        public Material flashlightMat;
        public Material volumetricBeamMat;
        public Material dustMoteMat;

        [Header("Optimized 3D Prefabs")]
        public GameObject trofferCleanPrefab;
        public GameObject trofferDirtyPrefab;
        public GameObject trofferAbandonedPrefab;
        public GameObject outletPrefab;
        public GameObject switchPrefab;
        public GameObject wetFloorSignPrefab;
        public GameObject filingCabinetPrefab;
        public GameObject vcrPrefab;
        public GameObject smokeDetectorPrefab;
        public GameObject flashlightPrefab;
        public GameObject hazmatLodPrefab;

        [Header("Audio Assets")]
        public AudioClip[] footstepClips;
        public AudioClip roomToneLoop;
        public AudioClip trofferHumLoop;
        public AudioClip trofferCrackleClip;

        [Header("Steam Audio Acoustic Materials (Optional)")]
        public SteamAudioMaterial acousticCarpetMat;
        public SteamAudioMaterial acousticPlasterMat;

        [Header("Ceiling Tile Scale (Meters per Texture Repeat — 6x6 tiles * 0.61m = 3.66m)")]
        public float ceilingTextureTileMeters = 3.66f;

        private const float RoomSize = 28f;
        private const float HalfSize = 14f;
        private const float CeilingY = 3.3f;
        private const float StandEyeY = 1.72f;
        private const float CrouchEyeY = 1.05f;
        private const float BaseboardH = 0.12f;
        private const float LightCullDistance = 18f;
        private const float DefaultGameplayFov = 70f;

        private Level0DiagnosticsHud _hud;
        private CharacterController _controller;
        private Transform _playerTf;
        private Transform _headMountTf;
        private Transform _bodyCamPivotTf;
        private Transform _cameraTf;
        private Camera _cam;
        private BodyCamMotionRig _bodyCam;
        private CinematicZoomController _zoom;
        private CameraDepthFocusHunt _focusHunt;
        private FlashlightRig _torch;
        private FlashlightFlickerController _torchFlicker;
        private GameObject _hazmatInstance;
        private readonly List<GameObject> _decalObjects = new List<GameObject>();
        private readonly List<Light> _fillLights = new List<Light>();
        private readonly List<FlickerFixture> _flickerFixtures = new List<FlickerFixture>();
        private readonly Dictionary<Material, List<CombineEntry>> _staticBatches = new Dictionary<Material, List<CombineEntry>>();

        private Volume _globalVolume;
        private ColorAdjustments _colorAdjust;
        private float _baseExposure = 0.14f;
        private float _exposureOffsetTarget;
        private float _exposureOffsetCurrent;

        private AudioSource _footstepSource;
        private AudioLowPassFilter _footstepLpf;
        private Vector3 _horizontalVel;
        private float _verticalVel;
        private float _yaw;
        private float _pitch;
        private float _currentEyeY = StandEyeY;
        private float _strideAccum;
        private float _bobPhase;
        private float _viewYaw, _viewPitch;
        private bool _viewReady;
        private Vector2 _head, _headVel;
        private float _stepAmp = 1f, _stepSide = 1f;
        private float _occlusionTick;
        private float _lightCullTick;
        private int _totalStaticTris;
        private int _activePresetIdx;

        private struct CombineEntry
        {
            public Mesh Mesh;
            public Matrix4x4 Matrix;
        }

        private sealed class FlickerFixture
        {
            public Light FillLight;
            public Material DiffuserMat;
            public AudioSource HumSource;
            public AudioLowPassFilter OcclusionLpf;
            public AudioSource CrackleSource;
            public float BaseIntensity;
            public float Seed;
            public float NextBurstTime;
            public float BurstTimer;
            public bool LastOn = true;
        }

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            ConfigureAtmosphere();
            EnsureSteamAudioManager();
            EnsureGlobalVolume();

            BuildLevel0Showcase();
            SpawnReflectionProbe();
            SpawnPlayerAndFlashlight();
            StartGlobalRoomTone();

            _hud = new Level0DiagnosticsHud
            {
                ShowDiagnostics = false,
                CurrentPresetIndex = 0,
                SsaoEnabled = false,
                HazmatVisible = false,
                FlickerEnabled = false,
                TorchShadowsActive = false,
                CurrentFov = DefaultGameplayFov,
                CurrentRenderScale = presetBalanced != null ? presetBalanced.renderScale : 0.85f,
                StaticRoomTris = _totalStaticTris,
                TorchIsOn = _torch == null || _torch.IsOn
            };
            _hud.OnQualityPresetSelected += ApplyQualityPreset;
            _hud.OnBeamToggled += enabled => _torch?.SetBeamEnabled(enabled);
            _hud.OnSsaoToggled += OnSsaoToggleRequested;
            _hud.OnDecalsToggled += SetDecalsEnabled;
            _hud.OnFlickerToggled += enabled => _torchFlicker?.SetFlickerActive(enabled);
            _hud.OnFovChanged += fov => _zoom?.SetBaseFov(fov);
            _hud.OnHazmatPreviewToggled += visible =>
            {
                if (_hazmatInstance != null) _hazmatInstance.SetActive(visible);
            };

            WirePhase1CameraControllers();
            ApplyQualityPreset(0);
            Physics.SyncTransforms();
        }

        private void OnDestroy()
        {
            _hud?.Dispose();
        }

        private void ConfigureAtmosphere()
        {
            // High-contrast Liminality mood: ~35% Trilight ambient so pools of light & dark shadows pop!
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.56f, 0.55f, 0.52f);
            RenderSettings.ambientEquatorColor = new Color(0.50f, 0.46f, 0.30f);
            RenderSettings.ambientGroundColor = new Color(0.26f, 0.23f, 0.18f);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.09f, 0.085f, 0.07f);
            RenderSettings.fogDensity = 0.022f;
        }

        private void EnsureSteamAudioManager()
        {
            if (FindFirstObjectByType<SteamAudioManager>() != null) return;
            new GameObject("SteamAudioManager").AddComponent<SteamAudioManager>();
        }

        private void EnsureGlobalVolume()
        {
            GameObject volGo = new GameObject("GlobalPostProcessVolume");
            _globalVolume = volGo.AddComponent<Volume>();
            _globalVolume.isGlobal = true;
            _globalVolume.priority = 10f;
            if (globalVolumeProfile != null)
            {
                _globalVolume.sharedProfile = globalVolumeProfile;
                // Instantiate a runtime profile copy so dynamic exposure & DoF overrides never mutate assets
                if (_globalVolume.profile.TryGet(out _colorAdjust))
                {
                    _baseExposure = _colorAdjust.postExposure.value;
                }
            }
            UpdateVolumeNow();
        }

        private void UpdateVolumeNow()
        {
            if (VolumeManager.instance != null && _cameraTf != null)
            {
                VolumeManager.instance.Update(_cameraTf, ~0);
            }
        }

        private void BuildLevel0Showcase()
        {
            GameObject root = new GameObject("Level0_ShowcaseRoot");

            // 1) Rock-solid 1.0m thick floor slab (top at y = 0.0f) textured with sharp Yasu carpet (~1.35m repeat)
            GameObject floor = CreateArchBox(
                root.transform, "L0_Floor",
                new Vector3(0f, -0.5f, 0f),
                new Vector3(RoomSize + 1f, 1.0f, RoomSize + 1f),
                carpetMat, tileMeters: 1.35f, isFloor: true);
            AttachSteamAudioGeom(floor, acousticCarpetMat);

            // 2) Perimeter walls (Yasu Wallpaper 01 & 06 alt, ~1.8m repeat) + 0.12m cove baseboards + soft CornerAO strips
            // Brighter yellow walls: one tinted copy each (keeps batching, leaves the assets untouched).
            var wallTint = new Color(1.35f, 1.25f, 0.72f);
            if (wallpaperMainMat != null) { wallpaperMainMat = new Material(wallpaperMainMat); wallpaperMainMat.SetColor("_BaseColor", wallTint); }
            if (wallpaperAltMat != null) { wallpaperAltMat = new Material(wallpaperAltMat); wallpaperAltMat.SetColor("_BaseColor", wallTint); }

            CreateWallWithBaseboard(root.transform, "Wall_North", new Vector3(0f, CeilingY * 0.5f, HalfSize + 0.2f), new Vector3(RoomSize + 0.8f, CeilingY, 0.4f), wallpaperMainMat);
            CreateWallWithBaseboard(root.transform, "Wall_South", new Vector3(0f, CeilingY * 0.5f, -HalfSize - 0.2f), new Vector3(RoomSize + 0.8f, CeilingY, 0.4f), wallpaperMainMat);
            CreateWallWithBaseboard(root.transform, "Wall_East", new Vector3(HalfSize + 0.2f, CeilingY * 0.5f, 0f), new Vector3(0.4f, CeilingY, RoomSize), wallpaperAltMat);
            CreateWallWithBaseboard(root.transform, "Wall_West", new Vector3(-HalfSize - 0.2f, CeilingY * 0.5f, 0f), new Vector3(0.4f, CeilingY, RoomSize), wallpaperMainMat);

            // 3) Asymmetric liminal interior partitions & pillars
            CreateWallWithBaseboard(root.transform, "Partition_A", new Vector3(-5.5f, CeilingY * 0.5f, -3.5f), new Vector3(0.32f, CeilingY, 9.0f), wallpaperMainMat);
            CreateWallWithBaseboard(root.transform, "Partition_B", new Vector3(-1.5f, CeilingY * 0.5f, 1.5f), new Vector3(8.0f, CeilingY, 0.32f), wallpaperMainMat);
            CreateWallWithBaseboard(root.transform, "Partition_C", new Vector3(5.8f, CeilingY * 0.5f, -4.5f), new Vector3(0.32f, CeilingY, 10.5f), wallpaperAltMat);
            CreateWallWithBaseboard(root.transform, "Partition_D", new Vector3(9.2f, CeilingY * 0.5f, 4.8f), new Vector3(6.8f, CeilingY, 0.32f), wallpaperAltMat);
            CreateWallWithBaseboard(root.transform, "AlcoveWall_W", new Vector3(-9.5f, CeilingY * 0.5f, 7.5f), new Vector3(0.32f, CeilingY, 7.0f), wallpaperMainMat);
            CreateWallWithBaseboard(root.transform, "AlcoveWall_S", new Vector3(-11.8f, CeilingY * 0.5f, 4.1f), new Vector3(4.5f, CeilingY, 0.32f), wallpaperMainMat);

            Vector2[] pillars =
            {
                new Vector2(-9.5f, -9.0f),
                new Vector2(-1.0f, -8.5f),
                new Vector2(2.5f, 7.5f),
                new Vector2(-2.8f, 9.5f),
                new Vector2(10.0f, -1.5f),
                new Vector2(10.0f, -8.8f),
            };
            for (int i = 0; i < pillars.Length; i++)
            {
                CreateWallWithBaseboard(root.transform, $"Pillar_{i}", new Vector3(pillars[i].x, CeilingY * 0.5f, pillars[i].y), new Vector3(0.95f, CeilingY, 0.95f), i % 2 == 0 ? wallpaperMainMat : wallpaperAltMat);
            }

            // 4) 100% OfficeCeiling001 across ONE single 28x28m quad (NO black borders, 1 draw call!)
            BuildSingleOfficeCeiling(root.transform);

            // 5) Flush 3D recessed Sampler 2x4 troffers (batched by state!) + 6 spaced unshadowed 4000K Point lights
            BuildTroffersAndLights(root.transform);

            // 6) Outlets (0.35m, batched!), switch (1.25m), smoke detector, wet sign, cabinet, VCR
            BuildMicroDetailsAndProps(root.transform);

            // 7) Leaking001 & Leaking016A decals (+0.004m offset quads batched by material, toggleable live!)
            BuildLeakDecals(root.transform);

            // 8) Combine ALL static architecture/troffers/outlets/baseboards/AO strips by material!
            FlushStaticBatches(root.transform);

            // 9) Hazmat LOD preview (OFF by default on boot so base room benchmarks cleanly!)
            if (hazmatLodPrefab != null)
            {
                _hazmatInstance = Instantiate(hazmatLodPrefab, root.transform);
                _hazmatInstance.name = "HazmatExplorer_CoOp_Preview";
                _hazmatInstance.transform.position = new Vector3(-11.8f, 0.0f, 8.6f);
                _hazmatInstance.transform.rotation = Quaternion.Euler(0f, 148f, 0f);
                HazmatSlotTint tint = _hazmatInstance.GetComponent<HazmatSlotTint>();
                if (tint != null) tint.ApplySlot(0);
                _hazmatInstance.SetActive(false);
            }

            Physics.SyncTransforms();
        }

        private void BuildSingleOfficeCeiling(Transform parent)
        {
            // Invisible solid box collider for Steam Audio / ray sealing
            GameObject seal = new GameObject("CeilingAcousticSeal");
            seal.transform.SetParent(parent, false);
            seal.transform.position = new Vector3(0f, CeilingY + 0.25f, 0f);
            seal.transform.localScale = new Vector3(RoomSize + 1f, 0.5f, RoomSize + 1f);
            seal.AddComponent<BoxCollider>();
            seal.isStatic = true;
            AttachSteamAudioGeom(seal, acousticPlasterMat);

            // Single 28x28m ceiling quad textured with 100% OfficeCeiling001 (1 draw call, 2 tris!)
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "OfficeCeiling_SingleQuad";
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(parent, false);
            q.transform.position = new Vector3(0f, CeilingY, 0f);
            q.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
            q.transform.localScale = new Vector3(RoomSize + 0.2f, RoomSize + 0.2f, 1f);
            MeshRenderer mr = q.GetComponent<MeshRenderer>();
            mr.sharedMaterial = ceilingOfficeMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;

            // Scale UVs so each acoustic tile reads at authentic commercial 2ft x 2ft (~0.6m) scale
            MeshFilter mf = q.GetComponent<MeshFilter>();
            float repeats = RoomSize / Mathf.Max(0.8f, ceilingTextureTileMeters);
            Mesh m = mf.mesh;
            Vector2[] uvs = m.uv;
            for (int i = 0; i < uvs.Length; i++) uvs[i] *= repeats;
            m.uv = uvs;
            _totalStaticTris += 2;
        }

        private void BuildTroffersAndLights(Transform parent)
        {
            Transform lightRoot = new GameObject("TroffersAndLights").transform;
            lightRoot.SetParent(parent, false);

            // Deliberately spaced for bright 4000K pools alternating with dim moody mid-corridor shadows!
            // (x, z, state: 0=clean lit, 1=dirty flickering, 2=abandoned dead, hasPointFill)
            var placements = new (float x, float z, int state, bool hasFill)[]
            {
                (-11.8f, 8.2f, 0, true),   // Pool 1: Lit Hazmat alcove
                (-10.0f, -2.5f, 0, false),
                (-2.8f, -10.5f, 0, true),  // Pool 2: Spawn hall glow
                (1.6f, -5.2f, 0, false),
                (1.8f, -1.2f, 0, true),    // Pool 3: Central crossroads pool
                (9.0f, -5.5f, 0, true),    // Pool 4: East wing pool
                (9.5f, 0.5f, 0, false),
                (9.0f, 9.5f, 1, true),     // Pool 5: Flickering NE corner (+3D Steam Audio hum)
                (2.0f, 10.5f, 0, false),
                (-5.5f, 10.5f, 1, true),   // Pool 6: Flickering North hall (+3D Steam Audio hum)
                (11.5f, 7.0f, 2, false),   // Dead troffer above leak stain (needs torch!)
                (-9.5f, -11.5f, 2, false), // Dead dark SW corner (needs torch!)
            };

            for (int i = 0; i < placements.Length; i++)
            {
                var p = placements[i];
                GameObject prefab = p.state == 0 ? trofferCleanPrefab : (p.state == 1 ? trofferDirtyPrefab : trofferAbandonedPrefab);
                Material bodyMat = p.state == 0 ? trofferCleanMat : (p.state == 1 ? trofferDirtyMat : trofferAbandonedMat);
                float rotY = (i % 2 == 0) ? 0f : 90f;
                // Snap recessed 2x4 troffers cleanly onto the 0.61m (2ft) ceiling tile grid!
                float gx = Mathf.Round(p.x / 0.61f) * 0.61f;
                float gz = Mathf.Round(p.z / 0.61f) * 0.61f;
                Vector3 pos = new Vector3(gx, CeilingY - 0.008f, gz);

                if (prefab != null)
                {
                    GameObject fx = Instantiate(prefab, lightRoot);
                    fx.name = $"Troffer_{i}_{p.state}";
                    fx.transform.position = pos;
                    fx.transform.rotation = Quaternion.Euler(0f, rotY, 0f);
                    GroundCeilingModel(fx, CeilingY + 0.025f);
                    QueueObjectForBatch(fx, bodyMat, destroyAfter: true);
                }

                // Recessed HDR emissive diffuser plane triggering subtle bloom onto adjacent OfficeCeiling001 tiles
                Material diffMatInst = null;
                if (p.state == 0)
                {
                    GameObject diff = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    Destroy(diff.GetComponent<Collider>());
                    diff.transform.SetParent(lightRoot, false);
                    diff.transform.position = new Vector3(gx, CeilingY - 0.024f, gz);
                    diff.transform.rotation = Quaternion.Euler(-90f, rotY, 0f);
                    diff.transform.localScale = new Vector3(1.12f, 0.50f, 1f);
                    QueueObjectForBatch(diff, trofferDiffuserLitMat, destroyAfter: true);
                }
                else if (p.state == 1)
                {
                    GameObject diff = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    diff.name = $"TrofferFlickerDiffuser_{i}";
                    Destroy(diff.GetComponent<Collider>());
                    diff.transform.SetParent(lightRoot, false);
                    diff.transform.position = new Vector3(gx, CeilingY - 0.024f, gz);
                    diff.transform.rotation = Quaternion.Euler(-90f, rotY, 0f);
                    diff.transform.localScale = new Vector3(1.12f, 0.50f, 1f);
                    if (trofferDiffuserFlickerMat != null)
                    {
                        diffMatInst = new Material(trofferDiffuserFlickerMat);
                        diff.GetComponent<MeshRenderer>().sharedMaterial = diffMatInst;
                    }
                    diff.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                    _totalStaticTris += 2;
                }

                Light fill = null;
                if (p.hasFill)
                {
                    GameObject lg = new GameObject($"FillLight_{i}");
                    lg.transform.SetParent(lightRoot, false);
                    lg.transform.position = new Vector3(gx, CeilingY - 0.32f, gz);
                    fill = lg.AddComponent<Light>();
                    fill.type = LightType.Point;
                    fill.color = new Color(0.96f, 0.98f, 1.0f); // cool white office tube
                    fill.intensity = p.state == 1 ? 2.6f : 3.1f;
                    fill.range = 10.5f;
                    fill.shadows = LightShadows.None;
                    _fillLights.Add(fill);
                }

                if (p.state == 1 && (fill != null || diffMatInst != null))
                {
                    var fl = new FlickerFixture
                    {
                        FillLight = fill,
                        DiffuserMat = diffMatInst,
                        BaseIntensity = fill != null ? fill.intensity : 2.1f,
                        Seed = i * 17.3f,
                        NextBurstTime = Time.time + UnityEngine.Random.Range(1.5f, 4.0f)
                    };

                    if (trofferHumLoop != null)
                    {
                        GameObject audGo = new GameObject($"TrofferHum3D_{i}");
                        audGo.transform.SetParent(lightRoot, false);
                        audGo.transform.position = new Vector3(gx, CeilingY - 0.15f, gz);

                        AudioSource hs = audGo.AddComponent<AudioSource>();
                        hs.clip = trofferHumLoop;
                        hs.loop = true;
                        hs.spatialBlend = 1.0f;
                        hs.rolloffMode = AudioRolloffMode.Logarithmic;
                        hs.minDistance = 1.2f;
                        hs.maxDistance = 13.5f;
                        hs.volume = 0.42f;
                        hs.spatialize = true;
                        hs.Play();

                        AudioLowPassFilter lpf = audGo.AddComponent<AudioLowPassFilter>();
                        lpf.cutoffFrequency = 22000f;

                        SteamAudioSource sas = audGo.AddComponent<SteamAudioSource>();
                        sas.directBinaural = true;
                        sas.distanceAttenuation = true;
                        sas.distanceAttenuationInput = DistanceAttenuationInput.CurveDriven;
                        sas.occlusion = true;
                        sas.occlusionInput = OcclusionInput.SimulationDefined;
                        sas.occlusionType = OcclusionType.Raycast;
                        sas.transmission = true;
                        sas.transmissionType = TransmissionType.FrequencyIndependent;
                        sas.occlusionSamples = 8;

                        fl.HumSource = hs;
                        fl.OcclusionLpf = lpf;
                    }

                    if (trofferCrackleClip != null)
                    {
                        GameObject crGo = new GameObject($"TrofferCrackle3D_{i}");
                        crGo.transform.SetParent(lightRoot, false);
                        crGo.transform.position = new Vector3(gx, CeilingY - 0.15f, gz);
                        AudioSource cs = crGo.AddComponent<AudioSource>();
                        cs.clip = trofferCrackleClip;
                        cs.spatialBlend = 1.0f;
                        cs.minDistance = 1.0f;
                        cs.maxDistance = 12f;
                        cs.volume = 0.35f;
                        cs.playOnAwake = false;
                        fl.CrackleSource = cs;
                    }

                    _flickerFixtures.Add(fl);
                }
            }
        }

        private void BuildMicroDetailsAndProps(Transform parent)
        {
            Transform propRoot = new GameObject("MicroDetailsAndProps").transform;
            propRoot.SetParent(parent, false);

            var outlets = new (Vector3 pos, float yaw)[]
            {
                (new Vector3(-5.31f, 0.35f, -5.2f), 90f),
                (new Vector3(5.61f, 0.35f, -2.5f), -90f),
                (new Vector3(-1.2f, 0.35f, 1.31f), 180f),
                (new Vector3(-9.31f, 0.35f, 6.2f), 90f),
                (new Vector3(13.97f, 0.35f, 6.0f), -90f),
            };
            foreach (var o in outlets)
            {
                SpawnPropBatched(outletPrefab, propRoot, "WallOutlet", o.pos, Quaternion.Euler(0f, o.yaw, 0f), outletMat, targetHeight: 0.11f, groundToFloor: false);
            }

            SpawnPropBatched(switchPrefab, propRoot, "WallLightSwitch", new Vector3(-9.31f, 1.25f, 4.45f), Quaternion.Euler(0f, 90f, 0f), switchMat, targetHeight: 0.12f, groundToFloor: false);
            SpawnPropBatched(smokeDetectorPrefab, propRoot, "SmokeDetector_1", new Vector3(-2.5f, CeilingY - 0.02f, -6.5f), Quaternion.identity, smokeDetectorMat, targetHeight: 0.055f, groundToFloor: false);
            SpawnPropBatched(smokeDetectorPrefab, propRoot, "SmokeDetector_2", new Vector3(7.5f, CeilingY - 0.02f, 8.2f), Quaternion.identity, smokeDetectorMat, targetHeight: 0.055f, groundToFloor: false);

            SpawnPropBatched(wetFloorSignPrefab, propRoot, "WetFloorSign", new Vector3(10.8f, 0f, 7.6f), Quaternion.Euler(0f, -142f, 0f), wetFloorSignMat, targetHeight: 0.62f, groundToFloor: true);
            SpawnPropBatched(filingCabinetPrefab, propRoot, "FilingCabinet", new Vector3(-13.35f, 0f, 6.2f), Quaternion.Euler(0f, 90f, 0f), filingCabinetMat, targetHeight: 0.72f, groundToFloor: true);
            SpawnPropBatched(vcrPrefab, propRoot, "VCR_Dirty", new Vector3(-13.35f, 0.72f, 6.2f), Quaternion.Euler(0f, 82f, 0f), vcrMat, targetHeight: 0.095f, groundToFloor: false);
        }

        private void BuildLeakDecals(Transform parent)
        {
            Transform decalRoot = new GameObject("LeakDecals").transform;
            decalRoot.SetParent(parent, false);

            AddDecalQuad(decalRoot, "LeakSeep_DeadEndN", new Vector3(11.4f, 2.02f, 13.99f), Quaternion.Euler(0f, 0f, 0f), new Vector3(3.4f, 1.65f, 1f), leakWallSeepMat);
            AddDecalQuad(decalRoot, "LeakSeep_Alcove", new Vector3(-5.33f, 2.10f, -1.8f), Quaternion.Euler(0f, -90f, 0f), new Vector3(2.8f, 1.45f, 1f), leakWallSeepMat);
            AddDecalQuad(decalRoot, "LeakSeep_CornerE", new Vector3(13.99f, 2.05f, 8.6f), Quaternion.Euler(0f, 90f, 0f), new Vector3(2.6f, 1.55f, 1f), leakWallSeepMat);

            AddDecalQuad(decalRoot, "LeakDrip_Pillar2", new Vector3(2.5f, 1.5f, 7.02f), Quaternion.Euler(0f, 0f, 0f), new Vector3(0.92f, 2.6f, 1f), leakDripsMat);
            AddDecalQuad(decalRoot, "LeakDrip_Pillar4", new Vector3(9.52f, 1.5f, -1.5f), Quaternion.Euler(0f, 90f, 0f), new Vector3(0.92f, 2.6f, 1f), leakDripsMat);
            AddDecalQuad(decalRoot, "LeakDrip_PartD", new Vector3(9.4f, 1.5f, 4.97f), Quaternion.Euler(0f, 180f, 0f), new Vector3(1.8f, 2.5f, 1f), leakDripsMat);

            AddDecalQuad(decalRoot, "FloorStain_DeadTroffer", new Vector3(11.3f, 0.005f, 7.2f), Quaternion.Euler(90f, 25f, 0f), new Vector3(2.8f, 2.1f, 1f), leakWallSeepMat);
            AddDecalQuad(decalRoot, "FloorStain_FlickerNE", new Vector3(9.0f, 0.005f, 9.6f), Quaternion.Euler(90f, 120f, 0f), new Vector3(2.4f, 1.8f, 1f), leakWallSeepMat);

            // Soft 0.1ms wall-to-floor AO darkening strips along perimeter (replaces full-screen SSAO on Balanced!)
            // Dark gradient edge (v=0) is oriented snug against each wall fading cleanly out onto the carpet.
            if (cornerAoMat != null)
            {
                AddCornerAoStrip(decalRoot, new Vector3(0f, 0.003f, HalfSize - 0.20f), Quaternion.Euler(90f, 180f, 0f), new Vector3(RoomSize, 0.40f, 1f));
                AddCornerAoStrip(decalRoot, new Vector3(0f, 0.003f, -HalfSize + 0.20f), Quaternion.Euler(90f, 0f, 0f), new Vector3(RoomSize, 0.40f, 1f));
                AddCornerAoStrip(decalRoot, new Vector3(HalfSize - 0.20f, 0.003f, 0f), Quaternion.Euler(90f, -90f, 0f), new Vector3(RoomSize, 0.40f, 1f));
                AddCornerAoStrip(decalRoot, new Vector3(-HalfSize + 0.20f, 0.003f, 0f), Quaternion.Euler(90f, 90f, 0f), new Vector3(RoomSize, 0.40f, 1f));
            }
        }

        private void AddDecalQuad(Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale, Material mat)
        {
            if (mat == null) return;
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name;
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(parent, false);
            q.transform.position = pos;
            q.transform.rotation = rot;
            q.transform.localScale = scale;
            QueueObjectForBatch(q, mat, destroyAfter: true, isDecal: true);
        }

        private void AddCornerAoStrip(Transform parent, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(parent, false);
            q.transform.position = pos;
            q.transform.rotation = rot;
            q.transform.localScale = scale;
            QueueObjectForBatch(q, cornerAoMat, destroyAfter: true, isDecal: true);
        }

        private void QueueObjectForBatch(GameObject go, Material mat, bool destroyAfter, bool isDecal = false)
        {
            if (mat == null) return;
            if (!_staticBatches.TryGetValue(mat, out List<CombineEntry> list))
            {
                list = new List<CombineEntry>();
                _staticBatches[mat] = list;
            }
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                list.Add(new CombineEntry
                {
                    Mesh = mf.sharedMesh,
                    Matrix = mf.transform.localToWorldMatrix
                });
                _totalStaticTris += mf.sharedMesh.triangles.Length / 3;
            }
            if (destroyAfter)
            {
                Destroy(go);
            }
            else
            {
                foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.enabled = false;
                }
            }
            _ = isDecal;
        }

        private void FlushStaticBatches(Transform parent)
        {
            Transform batchRoot = new GameObject("CombinedStaticBatches").transform;
            batchRoot.SetParent(parent, false);

            int batchCount = 0;
            foreach (var kvp in _staticBatches)
            {
                Material mat = kvp.Key;
                List<CombineEntry> entries = kvp.Value;
                if (entries.Count == 0) continue;

                CombineInstance[] cis = new CombineInstance[entries.Count];
                int vertCount = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    cis[i] = new CombineInstance { mesh = entries[i].Mesh, transform = entries[i].Matrix };
                    vertCount += entries[i].Mesh.vertexCount;
                }

                Mesh combined = new Mesh
                {
                    name = $"Batch_{mat.name}",
                    indexFormat = vertCount > 60000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                };
                combined.CombineMeshes(cis, mergeSubMeshes: true, useMatrices: true);
                combined.RecalculateBounds();

                GameObject go = new GameObject($"Combined_{mat.name}");
                go.transform.SetParent(batchRoot, false);
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = combined;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                bool isDecalOrTrim = mat == leakWallSeepMat || mat == leakDripsMat || mat == cornerAoMat || mat == baseboardMat || mat == trofferDiffuserLitMat;
                mr.shadowCastingMode = isDecalOrTrim ? ShadowCastingMode.Off : ShadowCastingMode.On;

                if (mat == leakWallSeepMat || mat == leakDripsMat)
                {
                    _decalObjects.Add(go);
                }
                batchCount++;
            }
            _staticBatches.Clear();
            Debug.Log($"[Backrooms: T-101] Combined static Level 0 geometry into {batchCount} draw-call batches ({_totalStaticTris} static tris).");
        }

        private void SpawnReflectionProbe()
        {
            GameObject go = new GameObject("RoomReflectionProbe_128");
            go.transform.position = new Vector3(0f, 1.6f, 0f);
            ReflectionProbe rp = go.AddComponent<ReflectionProbe>();
            rp.resolution = 128;
            rp.hdr = true;
            rp.boxProjection = false;
            rp.size = new Vector3(RoomSize, CeilingY + 1f, RoomSize);
            rp.mode = ReflectionProbeMode.Realtime;
            rp.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            rp.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            rp.RenderProbe();
        }

        private void SpawnPlayerAndFlashlight()
        {
            GameObject player = new GameObject("Player");
            player.transform.position = new Vector3(-1.0f, 1.02f, -11.2f);
            _playerTf = player.transform;

            _controller = player.AddComponent<CharacterController>();
            _controller.height = 1.82f;
            _controller.radius = 0.34f;
            _controller.center = Vector3.zero;
            _controller.skinWidth = 0.08f;
            _controller.stepOffset = 0.30f;
            _controller.slopeLimit = 45f;
            _controller.minMoveDistance = 0f;

            GameObject headMount = new GameObject("HeadMount");
            headMount.transform.SetParent(_playerTf, false);
            headMount.transform.localPosition = new Vector3(0f, StandEyeY - 0.91f, 0f);
            _headMountTf = headMount.transform;

            // Dedicated runtime pivot owned exclusively by BodyCamMotionRig (zero fighting with pitch/height)
            GameObject bodyCamPivot = new GameObject("BodyCamPivot");
            bodyCamPivot.transform.SetParent(_headMountTf, false);
            bodyCamPivot.transform.localPosition = Vector3.zero;
            bodyCamPivot.transform.localRotation = Quaternion.identity;
            _bodyCamPivotTf = bodyCamPivot.transform;

            GameObject camObj = new GameObject("PlayerCamera");
            camObj.tag = "MainCamera";
            camObj.transform.SetParent(_bodyCamPivotTf, false);
            camObj.transform.localPosition = Vector3.zero;
            camObj.transform.localRotation = Quaternion.identity;
            _cam = camObj.AddComponent<Camera>();
            _cam.nearClipPlane = 0.06f;
            _cam.farClipPlane = 38f;
            _cam.fieldOfView = DefaultGameplayFov;
            _cam.backgroundColor = RenderSettings.fogColor;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            camObj.AddComponent<AudioListener>();
            camObj.AddComponent<SteamAudioListener>();
            _cameraTf = camObj.transform;

            _footstepSource = player.AddComponent<AudioSource>();
            _footstepSource.spatialBlend = 0f;
            _footstepSource.playOnAwake = false;
            _footstepLpf = player.AddComponent<AudioLowPassFilter>();
            _footstepLpf.cutoffFrequency = 18000f;

            GameObject torchGo = new GameObject("FlashlightRig");
            _torch = torchGo.AddComponent<FlashlightRig>();
            _torch.flashlightPrefab = flashlightPrefab;
            _torch.flashlightMaterialOverride = flashlightMat;
            _torch.volumetricBeamMaterial = volumetricBeamMat;
            _torch.dustMoteMaterial = dustMoteMat;
            _torch.OnExposureShiftTarget += delta => _exposureOffsetTarget = delta;
            _torch.Initialize(_cameraTf);

            _torchFlicker = torchGo.AddComponent<FlashlightFlickerController>();
            _torchFlicker.Initialize(_torch);

            _bodyCam = bodyCamPivot.AddComponent<BodyCamMotionRig>();
            _bodyCam.Initialize(_bodyCamPivotTf, _playerTf, _headMountTf, _controller);

            Physics.SyncTransforms();
        }

        private void WirePhase1CameraControllers()
        {
            if (_cameraTf == null || _cam == null) return;

            _focusHunt = gameObject.AddComponent<CameraDepthFocusHunt>();
            _zoom = gameObject.AddComponent<CinematicZoomController>();

            _focusHunt.Initialize(_globalVolume, UpdateVolumeNow, () => _zoom != null && _zoom.IsZoomingOrHolding);
            _zoom.Initialize(
                _cam,
                _globalVolume,
                UpdateVolumeNow,
                guiPos => _hud != null && _hud.IsPointOverHud(guiPos),
                () => _focusHunt != null && _focusHunt.IsHunting);
            _zoom.SetBaseFov(DefaultGameplayFov);
        }

        private void StartGlobalRoomTone()
        {
            if (roomToneLoop == null) return;
            GameObject go = new GameObject("GlobalRoomTone2D");
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = roomToneLoop;
            src.loop = true;
            src.spatialBlend = 0f;
            src.volume = 0.26f;
            src.Play();
        }

        private void Update()
        {
            float rawDt = Time.deltaTime;
            float dt = Mathf.Min(rawDt, 0.05f);
            if (_controller == null || _cameraTf == null || _hud == null) return;

            TouchCommandState cmd = _hud.Sample(rawDt);

            if (cmd.TorchToggled && _torch != null)
            {
                _torch.Toggle();
                _hud.TorchIsOn = _torch.IsOn;
            }

            _yaw += cmd.LookDelta.x;
            _pitch = Mathf.Clamp(_pitch - cmd.LookDelta.y, -78f, 78f);
            // Camcorder weight: the view trails the thumb slightly and settles softly.
            if (!_viewReady) { _viewYaw = _yaw; _viewPitch = _pitch; _viewReady = true; }
            float follow = 1f - Mathf.Exp(-14f * Time.deltaTime);
            _viewYaw = Mathf.Lerp(_viewYaw, _yaw, follow);
            _viewPitch = Mathf.Lerp(_viewPitch, _pitch, follow);
            _playerTf.rotation = Quaternion.Euler(0f, _viewYaw, 0f);

            float targetEyeY = cmd.CrouchHeld ? CrouchEyeY : StandEyeY;
            _currentEyeY = Mathf.Lerp(_currentEyeY, targetEyeY, 1f - Mathf.Exp(-10f * dt));
            float targetColH = cmd.CrouchHeld ? 1.18f : 1.82f;
            _controller.height = Mathf.Lerp(_controller.height, targetColH, 1f - Mathf.Exp(-10f * dt));

            float maxSpeed = cmd.CrouchHeld ? 1.75f : (cmd.SprintHeld ? 4.8f : 3.05f);
            Vector3 desiredDir = _playerTf.right * cmd.MoveAxes.x + _playerTf.forward * cmd.MoveAxes.y;
            Vector3 desiredVel = Vector3.ClampMagnitude(desiredDir, 1f) * maxSpeed;
            float accel = desiredVel.sqrMagnitude > 0.01f ? 5f : 4f;
            _horizontalVel = Vector3.Lerp(_horizontalVel, desiredVel, 1f - Mathf.Exp(-accel * dt));

            if (_controller.isGrounded && _verticalVel < 0f) _verticalVel = -2f;
            _verticalVel -= 18f * dt;
            _controller.Move((_horizontalVel + Vector3.up * _verticalVel) * dt);

            float speed = _horizontalVel.magnitude;
            Vector2 headTarget = Vector2.zero;
            if (_controller.isGrounded && speed > 0.15f)
            {
                // Phase follows distance walked, so bob and footsteps stay locked together at any speed.
                float strideLen = cmd.CrouchHeld ? 0.75f : (cmd.SprintHeld ? 1.25f : 0.9f);
                _bobPhase += speed * dt / strideLen * Mathf.PI;
                if (_bobPhase >= Mathf.PI)
                {
                    _bobPhase %= Mathf.PI;
                    _stepSide = -_stepSide;
                    _stepAmp = UnityEngine.Random.Range(0.75f, 1.25f); // no two steps alike
                    _headVel.y -= (cmd.SprintHeld ? 0.32f : 0.16f) * _stepAmp; // heel strike
                    PlayFootstep(cmd.CrouchHeld, cmd.SprintHeld);
                }
                float amp = (cmd.CrouchHeld ? 0.022f : (cmd.SprintHeld ? 0.055f : 0.035f)) * _stepAmp;
                float arc = Mathf.Sin(_bobPhase);
                headTarget = new Vector2(_stepSide * arc * amp * 0.8f, arc * amp);
            }

            // Damped spring: the head has mass, so it lags, overshoots a little and settles.
            float h = Mathf.Min(dt, 0.04f);
            _headVel += ((headTarget - _head) * 140f - _headVel * 17f) * h;
            _head += _headVel * h;
            Vector2 swayOffset = _head;

            if (_headMountTf != null)
            {
                _headMountTf.localPosition = new Vector3(0f, _currentEyeY - (_controller.height * 0.5f), 0f);
                _headMountTf.localRotation = Quaternion.Euler(_viewPitch, 0f, 0f);
            }

            _bodyCam?.SetMotionState(_controller.velocity, cmd.MoveAxes.sqrMagnitude > 0.01f, _controller.isGrounded, swayOffset);

            _torch?.Tick(dt, swayOffset * 0.30f);

            if (_colorAdjust != null && Mathf.Abs(_exposureOffsetCurrent - _exposureOffsetTarget) > 0.002f)
            {
                _exposureOffsetCurrent = Mathf.Lerp(_exposureOffsetCurrent, _exposureOffsetTarget, 1f - Mathf.Exp(-4.5f * dt));
                _colorAdjust.postExposure.value = _baseExposure + _exposureOffsetCurrent;
                UpdateVolumeNow();
            }

            UpdateFlickeringTroffers(dt);

            // Distance-cull overhead Point lights beyond 18m (4 Hz)
            _lightCullTick += dt;
            if (_lightCullTick >= 0.25f)
            {
                _lightCullTick = 0f;
                Vector3 pp = _playerTf.position;
                float sqMax = LightCullDistance * LightCullDistance;
                for (int i = 0; i < _fillLights.Count; i++)
                {
                    Light l = _fillLights[i];
                    if (l != null) l.enabled = (l.transform.position - pp).sqrMagnitude <= sqMax;
                }
            }

            _occlusionTick += dt;
            if (_occlusionTick >= 0.2f)
            {
                _occlusionTick = 0f;
                UpdateAudioOcclusionFallback();
            }
        }

        private void PlayFootstep(bool crouch, bool sprint)
        {
            if (_footstepSource == null || footstepClips == null || footstepClips.Length == 0) return;
            AudioClip clip = footstepClips[UnityEngine.Random.Range(0, footstepClips.Length)];
            if (clip == null) return;
            _footstepSource.pitch = UnityEngine.Random.Range(0.90f, 1.09f) * (crouch ? 0.92f : (sprint ? 1.06f : 1f));
            _footstepLpf.cutoffFrequency = crouch ? 950f : (sprint ? 2600f : 1550f);
            _footstepSource.PlayOneShot(clip, crouch ? 0.16f : (sprint ? 0.42f : 0.28f));
        }

        private void UpdateFlickeringTroffers(float dt)
        {
            float now = Time.time;
            for (int i = 0; i < _flickerFixtures.Count; i++)
            {
                FlickerFixture fl = _flickerFixtures[i];
                float mult = 1.0f;
                if (now >= fl.NextBurstTime)
                {
                    fl.BurstTimer += dt;
                    float n = Mathf.PerlinNoise(now * 28f, fl.Seed);
                    mult = n > 0.56f ? 1.0f : (n > 0.34f ? 0.18f : 0.0f);
                    if (fl.BurstTimer > 0.72f)
                    {
                        fl.BurstTimer = 0f;
                        fl.NextBurstTime = now + UnityEngine.Random.Range(1.8f, 5.2f);
                    }
                }
                else
                {
                    mult = 0.88f + 0.12f * Mathf.Sin(now * 19f + fl.Seed);
                }

                bool isLit = mult > 0.3f;
                if (fl.FillLight != null && fl.FillLight.enabled) fl.FillLight.intensity = fl.BaseIntensity * mult;
                if (fl.DiffuserMat != null)
                {
                    // HDR intensity ~2.7 triggers soft Bloom halo on neighboring ceiling tiles
                    fl.DiffuserMat.SetColor("_BaseColor", Color.Lerp(new Color(0.14f, 0.13f, 0.09f), new Color(2.7f, 2.5f, 1.95f), mult));
                }
                if (fl.HumSource != null) fl.HumSource.volume = Mathf.Lerp(0.08f, 0.42f, mult);
                if (!isLit && fl.LastOn && fl.CrackleSource != null && !fl.CrackleSource.isPlaying)
                {
                    fl.CrackleSource.pitch = UnityEngine.Random.Range(0.92f, 1.12f);
                    fl.CrackleSource.Play();
                }
                fl.LastOn = isLit;
            }
        }

        private void UpdateAudioOcclusionFallback()
        {
            if (_cameraTf == null) return;
            Vector3 ear = _cameraTf.position;
            foreach (FlickerFixture fl in _flickerFixtures)
            {
                if (fl.HumSource == null || fl.OcclusionLpf == null) continue;
                Vector3 delta = fl.HumSource.transform.position - ear;
                float dist = delta.magnitude;
                fl.OcclusionLpf.cutoffFrequency = (dist > 0.1f && Physics.Raycast(ear, delta / dist, dist - 0.35f, ~0, QueryTriggerInteraction.Ignore))
                    ? 1150f : 14000f;
            }
        }

        private void ApplyQualityPreset(int idx)
        {
            _activePresetIdx = idx;
            UniversalRenderPipelineAsset target = presetBalanced;
            if (idx == 1 && presetHigh != null) target = presetHigh;
            else if (idx == 2 && presetUltra != null) target = presetUltra;

            bool highTier = idx >= 1;
            _torch?.SetShadowsEnabled(highTier);
            _zoom?.SetDepthOfFieldAllowed(highTier);
            _focusHunt?.SetAllowed(highTier);

            if (target != null)
            {
                QualitySettings.renderPipeline = target;
                GraphicsSettings.defaultRenderPipeline = target;
                if (_hud != null)
                {
                    _hud.CurrentPresetIndex = idx;
                    _hud.CurrentRenderScale = target.renderScale;
                    _hud.SsaoEnabled = highTier;
                    _hud.TorchShadowsActive = highTier;
                }
            }
            UpdateVolumeNow();
        }

        private void OnSsaoToggleRequested(bool enabled)
        {
            // Balanced has NO Depth prepass/SSAO feature at all; switching SSAO ON jumps to High (with SSAO) for honest A/B benchmarking!
            if (enabled && _activePresetIdx == 0)
            {
                ApplyQualityPreset(1);
                return;
            }
            if (!enabled && _activePresetIdx == 1)
            {
                ApplyQualityPreset(0);
                return;
            }
            if (rendererDataAssets == null) return;
            foreach (UniversalRendererData rd in rendererDataAssets)
            {
                if (rd == null) continue;
                foreach (ScriptableRendererFeature f in rd.rendererFeatures)
                {
                    if (f != null && f.name.ToLowerInvariant().Contains("ssao")) f.SetActive(enabled);
                }
                rd.SetDirty();
            }
        }

        private void SetDecalsEnabled(bool enabled)
        {
            foreach (GameObject d in _decalObjects)
            {
                if (d != null) d.SetActive(enabled);
            }
        }

        private void OnGUI()
        {
            if (_hud != null && _controller != null)
            {
                _hud.Render(_playerTf.position, _controller.isGrounded);
            }
        }

        private void CreateWallWithBaseboard(Transform parent, string name, Vector3 pos, Vector3 scale, Material wallMat)
        {
            GameObject wall = CreateArchBox(parent, name, pos, scale, wallMat, tileMeters: 1.8f, isFloor: false);
            AttachSteamAudioGeom(wall, acousticPlasterMat);

            GameObject trim = GameObject.CreatePrimitive(PrimitiveType.Cube);
            trim.name = name + "_Baseboard";
            Destroy(trim.GetComponent<Collider>());
            trim.transform.SetParent(parent, false);
            trim.transform.position = new Vector3(pos.x, BaseboardH * 0.5f, pos.z);
            trim.transform.localScale = new Vector3(scale.x + 0.03f, BaseboardH, scale.z + 0.03f);
            ScaleBoxUvs(trim, trim.transform.localScale, 1.4f);
            QueueObjectForBatch(trim, baseboardMat, destroyAfter: true);
        }

        private GameObject CreateArchBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, float tileMeters, bool isFloor)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            go.isStatic = true;
            if (go.GetComponent<BoxCollider>() == null) go.AddComponent<BoxCollider>();

            if (!isFloor) ScaleBoxUvs(go, scale, tileMeters);
            QueueObjectForBatch(go, mat, destroyAfter: false);
            return go;
        }

        private static void ScaleBoxUvs(GameObject go, Vector3 scale, float tileMeters)
        {
            MeshFilter mf = go.GetComponent<MeshFilter>();
            if (mf == null || mf.mesh == null) return;
            Mesh m = mf.mesh;
            Vector3[] norms = m.normals;
            Vector2[] uvs = m.uv;
            for (int i = 0; i < uvs.Length; i++)
            {
                Vector3 n = i < norms.Length ? norms[i] : Vector3.forward;
                float uSpan = Mathf.Abs(n.x) > 0.5f ? scale.z : scale.x;
                float vSpan = Mathf.Abs(n.y) > 0.5f ? scale.z : scale.y;
                uvs[i] = new Vector2(uvs[i].x * Mathf.Max(1f, uSpan / tileMeters), uvs[i].y * Mathf.Max(1f, vSpan / tileMeters));
            }
            m.uv = uvs;
        }

        private void SpawnPropBatched(GameObject prefab, Transform parent, string name, Vector3 pos, Quaternion rot, Material mat, float targetHeight, bool groundToFloor)
        {
            if (prefab == null) return;
            GameObject inst = Instantiate(prefab, parent);
            inst.name = name;
            inst.transform.position = pos;
            inst.transform.rotation = rot;

            Renderer[] rends = inst.GetComponentsInChildren<Renderer>(true);
            if (rends.Length > 0)
            {
                Bounds b = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                if (b.size.y > 0.001f && targetHeight > 0f)
                {
                    inst.transform.localScale *= (targetHeight / b.size.y);
                }
                if (groundToFloor)
                {
                    Bounds b2 = rends[0].bounds;
                    for (int i = 1; i < rends.Length; i++) b2.Encapsulate(rends[i].bounds);
                    inst.transform.position += new Vector3(0f, -b2.min.y, 0f);
                }
            }
            QueueObjectForBatch(inst, mat, destroyAfter: true);
        }

        private static void GroundCeilingModel(GameObject fx, float ceilingY)
        {
            Renderer[] rends = fx.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) return;
            Bounds b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            fx.transform.position += new Vector3(0f, ceilingY - b.max.y, 0f);
        }

        private static void AttachSteamAudioGeom(GameObject go, SteamAudioMaterial mat)
        {
            SteamAudioGeometry geom = go.AddComponent<SteamAudioGeometry>();
            geom.material = mat;
        }
    }
}
