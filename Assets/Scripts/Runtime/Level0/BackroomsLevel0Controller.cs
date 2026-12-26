using System;
using System.Collections.Generic;
using SteamAudio;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Material = UnityEngine.Material;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Phase 1 / T-100 Level 0 showcase controller (~28m x 28m interconnected halls):
    /// - Yasu PBR walls (chevron + striped alt), damp mustard carpet, 0.12m baseboards.
    /// - Mixed organic drop ceiling (Yasu Ceiling_01 + warm-tinted ambientCG OfficeCeiling001).
    /// - Flush recessed 3D Sampler 2x4 troffers (clean/dirty/abandoned), 2 flickering damaged
    ///   troffers synced 1:1 with emission, light intensity, and 3D Steam Audio hum/crackle.
    /// - Twin wall outlets (0.35m), light switch (1.25m), smoke detector, wet floor sign,
    ///   2-drawer filing cabinet, and VCR in a lit side alcove with 1 toggleable Hazmat LOD preview.
    /// - Leaking001 & Leaking016A decals via lean +0.004m offset quads (toggleable live).
    /// - Tactile physics movement (inertia, stride head-bob, breathe, crouch lerp, strafe roll),
    ///   dampened JDSherbert footsteps, A24 Trilight + ExpSq fog + 128px ReflectionProbe,
    ///   and live Quality/SSAO/Beam/Decals/Torch/Hazmat diagnostics overlay.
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
        public Material ceilingYasuMat;
        public Material ceilingOfficeMat;
        public Material leakWallSeepMat;
        public Material leakDripsMat;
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

        [Header("3D Prefabs / Models")]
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

        private const float RoomSize = 28f;
        private const float HalfSize = 14f;
        private const float CeilingY = 2.85f;
        private const float StandEyeY = 1.72f;
        private const float CrouchEyeY = 1.05f;
        private const float BaseboardH = 0.12f;

        private Level0DiagnosticsHud _hud;
        private CharacterController _controller;
        private Transform _playerTf;
        private Transform _cameraTf;
        private Camera _cam;
        private FlashlightRig _torch;
        private GameObject _hazmatInstance;
        private readonly List<GameObject> _decalObjects = new List<GameObject>();
        private readonly List<FlickerFixture> _flickerFixtures = new List<FlickerFixture>();

        private Volume _globalVolume;
        private ColorAdjustments _colorAdjust;
        private float _baseExposure = 0.10f;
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
        private float _strafeRoll;
        private float _breatheTime;
        private float _occlusionTick;
        private int _totalStaticTris;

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
                CurrentPresetIndex = 0,
                CurrentRenderScale = presetBalanced != null ? presetBalanced.renderScale : 0.85f,
                StaticRoomTris = _totalStaticTris,
                TorchIsOn = _torch == null || _torch.IsOn
            };
            _hud.OnQualityPresetSelected += ApplyQualityPreset;
            _hud.OnBeamToggled += enabled => _torch?.SetBeamEnabled(enabled);
            _hud.OnSsaoToggled += SetSsaoEnabled;
            _hud.OnDecalsToggled += SetDecalsEnabled;
            _hud.OnHazmatPreviewToggled += visible =>
            {
                if (_hazmatInstance != null) _hazmatInstance.SetActive(visible);
            };

            ApplyQualityPreset(0);
            Physics.SyncTransforms();
        }

        private void OnDestroy()
        {
            _hud?.Dispose();
        }

        private void ConfigureAtmosphere()
        {
            // A24 liminal mood: Trilight ambient fakes warm yellow wall bounce at zero fragment cost.
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.37f, 0.21f);
            RenderSettings.ambientEquatorColor = new Color(0.32f, 0.28f, 0.16f);
            RenderSettings.ambientGroundColor = new Color(0.14f, 0.12f, 0.07f);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.165f, 0.145f, 0.086f); // #2A2516
            RenderSettings.fogDensity = 0.036f;
        }

        private void EnsureSteamAudioManager()
        {
            if (FindFirstObjectByType<SteamAudioManager>() != null) return;
            GameObject go = new GameObject("SteamAudioManager");
            go.AddComponent<SteamAudioManager>();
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
                if (globalVolumeProfile.TryGet(out _colorAdjust))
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

            // 1) Rock-solid 1.0m thick floor slab (top at y = 0.0f) textured with Yasu damp carpet
            GameObject floor = CreateArchBox(
                root.transform, "L0_Floor",
                new Vector3(0f, -0.5f, 0f),
                new Vector3(RoomSize + 1f, 1.0f, RoomSize + 1f),
                carpetMat, tileMeters: 2.0f, isFloor: true);
            AttachSteamAudioGeom(floor, acousticCarpetMat);

            // 2) Perimeter walls (0.4m thick, exact CeilingY height, Yasu Wallpaper 01 & 06 alt)
            CreateWallWithBaseboard(root.transform, "Wall_North", new Vector3(0f, CeilingY * 0.5f, HalfSize + 0.2f), new Vector3(RoomSize + 0.8f, CeilingY, 0.4f), wallpaperMainMat, Vector3.back);
            CreateWallWithBaseboard(root.transform, "Wall_South", new Vector3(0f, CeilingY * 0.5f, -HalfSize - 0.2f), new Vector3(RoomSize + 0.8f, CeilingY, 0.4f), wallpaperMainMat, Vector3.forward);
            CreateWallWithBaseboard(root.transform, "Wall_East", new Vector3(HalfSize + 0.2f, CeilingY * 0.5f, 0f), new Vector3(0.4f, CeilingY, RoomSize), wallpaperAltMat, Vector3.left);
            CreateWallWithBaseboard(root.transform, "Wall_West", new Vector3(-HalfSize - 0.2f, CeilingY * 0.5f, 0f), new Vector3(0.4f, CeilingY, RoomSize), wallpaperMainMat, Vector3.right);

            // 3) Asymmetric liminal interior partitions & offset columns creating long sightlines + alcoves
            CreateWallWithBaseboard(root.transform, "Partition_A", new Vector3(-5.5f, CeilingY * 0.5f, -3.5f), new Vector3(0.32f, CeilingY, 9.0f), wallpaperMainMat, Vector3.right);
            CreateWallWithBaseboard(root.transform, "Partition_B", new Vector3(-1.5f, CeilingY * 0.5f, 1.5f), new Vector3(8.0f, CeilingY, 0.32f), wallpaperMainMat, Vector3.back);
            CreateWallWithBaseboard(root.transform, "Partition_C", new Vector3(5.8f, CeilingY * 0.5f, -4.5f), new Vector3(0.32f, CeilingY, 10.5f), wallpaperAltMat, Vector3.left);
            CreateWallWithBaseboard(root.transform, "Partition_D", new Vector3(9.2f, CeilingY * 0.5f, 4.8f), new Vector3(6.8f, CeilingY, 0.32f), wallpaperAltMat, Vector3.back);
            CreateWallWithBaseboard(root.transform, "AlcoveWall_W", new Vector3(-9.5f, CeilingY * 0.5f, 7.5f), new Vector3(0.32f, CeilingY, 7.0f), wallpaperMainMat, Vector3.right);
            CreateWallWithBaseboard(root.transform, "AlcoveWall_S", new Vector3(-11.8f, CeilingY * 0.5f, 4.1f), new Vector3(4.5f, CeilingY, 0.32f), wallpaperMainMat, Vector3.forward);

            // Structural columns with baseboards (authentic Level 0 rhythm)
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
                CreateWallWithBaseboard(root.transform, $"Pillar_{i}", new Vector3(pillars[i].x, CeilingY * 0.5f, pillars[i].y), new Vector3(0.95f, CeilingY, 0.95f), i % 2 == 0 ? wallpaperMainMat : wallpaperAltMat, Vector3.zero);
            }

            // 4) Mixed organic drop ceiling grid (2m x 2m bays: Yasu Ceiling_01 + warm-tinted OfficeCeiling001)
            BuildMixedDropCeiling(root.transform);

            // 5) Flush 3D recessed Sampler 2x4 troffer lights (clean/dirty/abandoned) + 2 flickering ballast units
            BuildTroffersAndLights(root.transform);

            // 6) Micro-detail realism: US wall outlets (0.35m), light switch (1.25m), smoke detector, lean alcove props
            BuildMicroDetailsAndProps(root.transform);

            // 7) Leaking001 & Leaking016A decals (+0.004m offset quads with LeanLeakDecal shader)
            BuildLeakDecals(root.transform);

            // 8) ONE optimized Class A NBC Hazmat LOD preview standing in the lit side alcove
            if (hazmatLodPrefab != null)
            {
                _hazmatInstance = Instantiate(hazmatLodPrefab, root.transform);
                _hazmatInstance.name = "HazmatExplorer_CoOp_Preview";
                _hazmatInstance.transform.position = new Vector3(-11.8f, 0.0f, 8.6f);
                _hazmatInstance.transform.rotation = Quaternion.Euler(0f, 148f, 0f);
                HazmatSlotTint tint = _hazmatInstance.GetComponent<HazmatSlotTint>();
                if (tint != null) tint.ApplySlot(0);
            }

            Physics.SyncTransforms();
        }

        private void BuildMixedDropCeiling(Transform parent)
        {
            Transform ceilRoot = new GameObject("MixedDropCeiling").transform;
            ceilRoot.SetParent(parent, false);

            // Solid upper ceiling collider slab so Steam Audio / rays stay fully sealed
            GameObject solidSeal = CreateArchBox(
                ceilRoot, "CeilingAcousticSeal",
                new Vector3(0f, CeilingY + 0.25f, 0f),
                new Vector3(RoomSize + 1f, 0.42f, RoomSize + 1f),
                ceilingYasuMat, tileMeters: 2.0f, isFloor: false);
            AttachSteamAudioGeom(solidSeal, acousticPlasterMat);

            const float bay = 2.0f;
            int count = Mathf.RoundToInt(RoomSize / bay);
            for (int gx = 0; gx < count; gx++)
            {
                for (int gz = 0; gz < count; gz++)
                {
                    float wx = -HalfSize + (gx + 0.5f) * bay;
                    float wz = -HalfSize + (gz + 0.5f) * bay;
                    uint h = Hash2D(gx, gz);
                    bool useOffice = (h % 100) < 46;
                    Material mat = useOffice && ceilingOfficeMat != null ? ceilingOfficeMat : ceilingYasuMat;
                    int rotStep = (int)((h >> 8) & 3);

                    GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    quad.name = $"CeilBay_{gx}_{gz}";
                    Destroy(quad.GetComponent<Collider>());
                    quad.transform.SetParent(ceilRoot, false);
                    quad.transform.position = new Vector3(wx, CeilingY, wz);
                    quad.transform.rotation = Quaternion.Euler(-90f, rotStep * 90f, 0f);
                    quad.transform.localScale = new Vector3(bay, bay, 1f);
                    MeshRenderer mr = quad.GetComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    _totalStaticTris += 2;
                }
            }
        }

        private void BuildTroffersAndLights(Transform parent)
        {
            Transform lightRoot = new GameObject("TroffersAndLights").transform;
            lightRoot.SetParent(parent, false);

            // (x, z, state: 0=clean lit, 1=dirty flickering, 2=abandoned dead, hasPointFill)
            var placements = new (float x, float z, int state, bool hasFill)[]
            {
                (-11.8f, 8.2f, 0, true),   // Lit alcove showcasing Hazmat LOD preview
                (-10.0f, -2.0f, 0, true),
                (-3.0f, -10.5f, 0, true),
                (1.5f, -5.5f, 0, true),
                (1.8f, -1.5f, 0, false),
                (9.0f, -5.5f, 0, true),
                (9.5f, 0.5f, 0, false),
                (9.0f, 9.5f, 1, true),     // Damaged flickering troffer #1 (far NE dead-end leak corner!)
                (2.0f, 10.5f, 0, true),
                (-5.5f, 10.5f, 1, true),   // Damaged flickering troffer #2 (north corridor hum/crackle)
                (11.5f, 7.0f, 2, false),   // Dead abandoned troffer above leak stain
                (-9.5f, -11.5f, 2, false), // Dead abandoned troffer
            };

            for (int i = 0; i < placements.Length; i++)
            {
                var p = placements[i];
                GameObject prefab = p.state == 0 ? trofferCleanPrefab : (p.state == 1 ? trofferDirtyPrefab : trofferAbandonedPrefab);
                Material bodyMat = p.state == 0 ? trofferCleanMat : (p.state == 1 ? trofferDirtyMat : trofferAbandonedMat);
                Vector3 pos = new Vector3(p.x, CeilingY - 0.008f, p.z);

                if (prefab != null)
                {
                    GameObject fx = Instantiate(prefab, lightRoot);
                    fx.name = $"Troffer_{i}_{p.state}";
                    fx.transform.position = pos;
                    fx.transform.rotation = Quaternion.Euler(0f, (i % 2 == 0) ? 0f : 90f, 0f);
                    GroundCeilingModel(fx, CeilingY + 0.03f);
                    foreach (MeshRenderer mr in fx.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (bodyMat != null) mr.sharedMaterial = bodyMat;
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                        MeshFilter mf = mr.GetComponent<MeshFilter>();
                        if (mf != null && mf.sharedMesh != null) _totalStaticTris += mf.sharedMesh.triangles.Length / 3;
                    }
                }

                // Recessed diffuser glow plane inside beveled housing (clean or flickering only)
                Material diffMatInst = null;
                if (p.state != 2)
                {
                    GameObject diff = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    diff.name = $"TrofferDiffuser_{i}";
                    Destroy(diff.GetComponent<Collider>());
                    diff.transform.SetParent(lightRoot, false);
                    diff.transform.position = new Vector3(p.x, CeilingY - 0.025f, p.z);
                    diff.transform.rotation = Quaternion.Euler(-90f, (i % 2 == 0) ? 0f : 90f, 0f);
                    diff.transform.localScale = new Vector3(1.12f, 0.50f, 1f);
                    Material srcMat = p.state == 1 ? trofferDiffuserFlickerMat : trofferDiffuserLitMat;
                    if (srcMat != null)
                    {
                        diffMatInst = p.state == 1 ? new Material(srcMat) : srcMat;
                        diff.GetComponent<MeshRenderer>().sharedMaterial = diffMatInst;
                    }
                    diff.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                }

                Light fill = null;
                if (p.hasFill)
                {
                    GameObject lg = new GameObject($"FillLight_{i}");
                    lg.transform.SetParent(lightRoot, false);
                    lg.transform.position = new Vector3(p.x, CeilingY - 0.30f, p.z);
                    fill = lg.AddComponent<Light>();
                    fill.type = LightType.Point;
                    fill.color = new Color(1.0f, 0.90f, 0.67f); // sickly 4000K warm-yellow fluorescent
                    fill.intensity = p.state == 1 ? 1.55f : 1.75f;
                    fill.range = 10.5f;
                    fill.shadows = LightShadows.None;
                }

                if (p.state == 1 && (fill != null || diffMatInst != null))
                {
                    var fl = new FlickerFixture
                    {
                        FillLight = fill,
                        DiffuserMat = diffMatInst,
                        BaseIntensity = fill != null ? fill.intensity : 1.55f,
                        Seed = i * 17.3f,
                        NextBurstTime = Time.time + UnityEngine.Random.Range(1.5f, 4.0f)
                    };

                    if (trofferHumLoop != null)
                    {
                        GameObject audGo = new GameObject($"TrofferHum3D_{i}");
                        audGo.transform.SetParent(lightRoot, false);
                        audGo.transform.position = new Vector3(p.x, CeilingY - 0.15f, p.z);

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

                        // Steam Audio 4.8.1 source (HRTF binaural + occlusion + curve-driven rolloff)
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
                        crGo.transform.position = new Vector3(p.x, CeilingY - 0.15f, p.z);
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

            // US wall outlets mounted cleanly at authentic 0.35m height above baseboards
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
                SpawnProp(outletPrefab, propRoot, "WallOutlet", o.pos, Quaternion.Euler(0f, o.yaw, 0f), outletMat, targetHeight: 0.11f, groundToFloor: false);
            }

            // Light switch plate near alcove corner (1.25m height)
            SpawnProp(switchPrefab, propRoot, "WallLightSwitch", new Vector3(-9.31f, 1.25f, 4.45f), Quaternion.Euler(0f, 90f, 0f), switchMat, targetHeight: 0.12f, groundToFloor: false);

            // Ceiling smoke detectors
            SpawnProp(smokeDetectorPrefab, propRoot, "SmokeDetector_1", new Vector3(-2.5f, CeilingY - 0.02f, -6.5f), Quaternion.identity, smokeDetectorMat, targetHeight: 0.055f, groundToFloor: false);
            SpawnProp(smokeDetectorPrefab, propRoot, "SmokeDetector_2", new Vector3(7.5f, CeilingY - 0.02f, 8.2f), Quaternion.identity, smokeDetectorMat, targetHeight: 0.055f, groundToFloor: false);

            // Lean alcove storytelling props
            SpawnProp(wetFloorSignPrefab, propRoot, "WetFloorSign", new Vector3(10.8f, 0f, 7.6f), Quaternion.Euler(0f, -142f, 0f), wetFloorSignMat, targetHeight: 0.62f, groundToFloor: true);
            SpawnProp(filingCabinetPrefab, propRoot, "FilingCabinet", new Vector3(-13.35f, 0f, 6.2f), Quaternion.Euler(0f, 90f, 0f), filingCabinetMat, targetHeight: 0.72f, groundToFloor: true);
            SpawnProp(vcrPrefab, propRoot, "VCR_Dirty", new Vector3(-13.35f, 0.72f, 6.2f), Quaternion.Euler(0f, 82f, 0f), vcrMat, targetHeight: 0.095f, groundToFloor: false);
        }

        private void BuildLeakDecals(Transform parent)
        {
            Transform decalRoot = new GameObject("LeakDecals").transform;
            decalRoot.SetParent(parent, false);

            // Ceiling-to-wall water seepage streaks (+0.004m offset prevents Z-fighting)
            AddDecalQuad(decalRoot, "LeakSeep_DeadEndN", new Vector3(11.4f, 2.02f, 13.99f), Quaternion.Euler(0f, 0f, 0f), new Vector3(3.4f, 1.65f, 1f), leakWallSeepMat);
            AddDecalQuad(decalRoot, "LeakSeep_Alcove", new Vector3(-5.33f, 2.10f, -1.8f), Quaternion.Euler(0f, -90f, 0f), new Vector3(2.8f, 1.45f, 1f), leakWallSeepMat);
            AddDecalQuad(decalRoot, "LeakSeep_CornerE", new Vector3(13.99f, 2.05f, 8.6f), Quaternion.Euler(0f, 90f, 0f), new Vector3(2.6f, 1.55f, 1f), leakWallSeepMat);

            // Vertical wet drip streaks behind pillars & partitions
            AddDecalQuad(decalRoot, "LeakDrip_Pillar2", new Vector3(2.5f, 1.5f, 7.02f), Quaternion.Euler(0f, 0f, 0f), new Vector3(0.92f, 2.6f, 1f), leakDripsMat);
            AddDecalQuad(decalRoot, "LeakDrip_Pillar4", new Vector3(9.52f, 1.5f, -1.5f), Quaternion.Euler(0f, 90f, 0f), new Vector3(0.92f, 2.6f, 1f), leakDripsMat);
            AddDecalQuad(decalRoot, "LeakDrip_PartD", new Vector3(9.4f, 1.5f, 4.97f), Quaternion.Euler(0f, 180f, 0f), new Vector3(1.8f, 2.5f, 1f), leakDripsMat);

            // Discolored damp carpet stains under broken/dead troffer & baseboard corners
            AddDecalQuad(decalRoot, "FloorStain_DeadTroffer", new Vector3(11.3f, 0.005f, 7.2f), Quaternion.Euler(90f, 25f, 0f), new Vector3(2.8f, 2.1f, 1f), leakWallSeepMat);
            AddDecalQuad(decalRoot, "FloorStain_FlickerNE", new Vector3(9.0f, 0.005f, 9.6f), Quaternion.Euler(90f, 120f, 0f), new Vector3(2.4f, 1.8f, 1f), leakWallSeepMat);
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
            MeshRenderer mr = q.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            _decalObjects.Add(q);
            _totalStaticTris += 2;
        }

        private void SpawnReflectionProbe()
        {
            GameObject go = new GameObject("RoomReflectionProbe_128");
            go.transform.position = new Vector3(0f, 1.6f, 0f);
            ReflectionProbe rp = go.AddComponent<ReflectionProbe>();
            rp.resolution = 128;
            rp.hdr = true;
            rp.boxProjection = false; // Unity mobile URP guidance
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
            _controller.center = new Vector3(0f, 0.0f, 0f);
            _controller.skinWidth = 0.08f;
            _controller.stepOffset = 0.30f;
            _controller.slopeLimit = 45f;
            _controller.minMoveDistance = 0f;

            GameObject camObj = new GameObject("PlayerCamera");
            camObj.tag = "MainCamera";
            camObj.transform.SetParent(_playerTf, false);
            camObj.transform.localPosition = new Vector3(0f, StandEyeY - 0.91f, 0f);
            _cam = camObj.AddComponent<Camera>();
            _cam.nearClipPlane = 0.08f;
            _cam.farClipPlane = 45f;
            _cam.fieldOfView = 64f;
            _cam.backgroundColor = RenderSettings.fogColor;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            camObj.AddComponent<AudioListener>();
            camObj.AddComponent<SteamAudioListener>();
            _cameraTf = camObj.transform;

            // Footstep AudioSource with low-pass filter shifted dynamically for crouch/sprint
            _footstepSource = player.AddComponent<AudioSource>();
            _footstepSource.spatialBlend = 0f;
            _footstepSource.playOnAwake = false;
            _footstepLpf = player.AddComponent<AudioLowPassFilter>();
            _footstepLpf.cutoffFrequency = 18000f;

            // Modern-industrial handheld tactical flashlight rig
            GameObject torchGo = new GameObject("FlashlightRig");
            _torch = torchGo.AddComponent<FlashlightRig>();
            _torch.flashlightPrefab = flashlightPrefab;
            _torch.flashlightMaterialOverride = flashlightMat;
            _torch.volumetricBeamMaterial = volumetricBeamMat;
            _torch.OnExposureShiftTarget += delta => _exposureOffsetTarget = delta;
            _torch.Initialize(_cameraTf);

            Physics.SyncTransforms();
        }

        private void StartGlobalRoomTone()
        {
            if (roomToneLoop == null) return;
            GameObject go = new GameObject("GlobalRoomTone2D");
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = roomToneLoop;
            src.loop = true;
            src.spatialBlend = 0f;
            src.volume = 0.28f;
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

            // Look rotation
            _yaw += cmd.LookDelta.x;
            _pitch = Mathf.Clamp(_pitch - cmd.LookDelta.y, -78f, 78f);
            _playerTf.rotation = Quaternion.Euler(0f, _yaw, 0f);

            // Smooth crouch height lerp (1.72m standing -> 1.05m crouching)
            float targetEyeY = cmd.CrouchHeld ? CrouchEyeY : StandEyeY;
            _currentEyeY = Mathf.Lerp(_currentEyeY, targetEyeY, 1f - Mathf.Exp(-10f * dt));
            float targetColH = cmd.CrouchHeld ? 1.18f : 1.82f;
            _controller.height = Mathf.Lerp(_controller.height, targetColH, 1f - Mathf.Exp(-10f * dt));

            // Inertia acceleration / deceleration movement curve
            float maxSpeed = cmd.CrouchHeld ? 1.75f : (cmd.SprintHeld ? 4.8f : 3.05f);
            Vector3 desiredDir = _playerTf.right * cmd.MoveAxes.x + _playerTf.forward * cmd.MoveAxes.y;
            Vector3 desiredVel = Vector3.ClampMagnitude(desiredDir, 1f) * maxSpeed;
            float accel = desiredVel.sqrMagnitude > 0.01f ? 9.5f : 7.5f;
            _horizontalVel = Vector3.Lerp(_horizontalVel, desiredVel, 1f - Mathf.Exp(-accel * dt));

            if (_controller.isGrounded && _verticalVel < 0f) _verticalVel = -2f;
            _verticalVel -= 18f * dt;

            Vector3 moveStep = (_horizontalVel + Vector3.up * _verticalVel) * dt;
            _controller.Move(moveStep);

            // Stride-locked head-bob (vertical + figure-8 sway), subtle breathing, and strafe roll (±1.2°)
            float speed = _horizontalVel.magnitude;
            _breatheTime += dt;
            Vector2 swayOffset = Vector2.zero;

            if (_controller.isGrounded && speed > 0.15f)
            {
                float strideFreq = cmd.CrouchHeld ? 1.4f : (cmd.SprintHeld ? 2.65f : 1.95f);
                _bobPhase += dt * strideFreq * Mathf.PI * 2f;
                float bobAmp = cmd.CrouchHeld ? 0.022f : (cmd.SprintHeld ? 0.056f : 0.036f);
                swayOffset.x = Mathf.Sin(_bobPhase * 0.5f) * bobAmp * 0.9f;
                swayOffset.y = Mathf.Abs(Mathf.Sin(_bobPhase)) * bobAmp;

                float strideLen = cmd.CrouchHeld ? 1.25f : (cmd.SprintHeld ? 1.95f : 1.55f);
                _strideAccum += speed * dt;
                if (_strideAccum >= strideLen)
                {
                    _strideAccum -= strideLen;
                    PlayFootstep(cmd.CrouchHeld, cmd.SprintHeld);
                }
            }
            else
            {
                swayOffset.y = Mathf.Sin(_breatheTime * 1.15f) * 0.008f;
            }

            float targetRoll = -cmd.MoveAxes.x * 1.2f;
            _strafeRoll = Mathf.Lerp(_strafeRoll, targetRoll, 1f - Mathf.Exp(-8f * dt));

            _cameraTf.localPosition = new Vector3(swayOffset.x, (_currentEyeY - 0.91f) + swayOffset.y, 0f);
            _cameraTf.localRotation = Quaternion.Euler(_pitch, 0f, _strafeRoll);

            _torch?.Tick(dt, swayOffset * 0.35f);

            // Scripted lightweight exposure dip/recovery when toggling flashlight
            if (_colorAdjust != null && Mathf.Abs(_exposureOffsetCurrent - _exposureOffsetTarget) > 0.002f)
            {
                _exposureOffsetCurrent = Mathf.Lerp(_exposureOffsetCurrent, _exposureOffsetTarget, 1f - Mathf.Exp(-4.5f * dt));
                _colorAdjust.postExposure.value = _baseExposure + _exposureOffsetCurrent;
                UpdateVolumeNow();
            }

            UpdateFlickeringTroffers(dt);

            // Lightweight raycast corner muffling (5 Hz) backing up Steam Audio occlusion when unbaked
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
            float vol = crouch ? 0.16f : (sprint ? 0.42f : 0.28f);
            _footstepSource.PlayOneShot(clip, vol);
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
                if (fl.FillLight != null) fl.FillLight.intensity = fl.BaseIntensity * mult;
                if (fl.DiffuserMat != null)
                {
                    fl.DiffuserMat.SetColor("_BaseColor", Color.Lerp(new Color(0.18f, 0.17f, 0.12f), new Color(1.0f, 0.94f, 0.72f), mult));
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
                Vector3 srcPos = fl.HumSource.transform.position;
                Vector3 delta = srcPos - ear;
                float dist = delta.magnitude;
                if (dist > 0.1f && Physics.Raycast(ear, delta / dist, out RaycastHit hit, dist - 0.35f, ~0, QueryTriggerInteraction.Ignore))
                {
                    fl.OcclusionLpf.cutoffFrequency = 1150f;
                }
                else
                {
                    fl.OcclusionLpf.cutoffFrequency = 14000f;
                }
            }
        }

        private void ApplyQualityPreset(int idx)
        {
            UniversalRenderPipelineAsset target = idx switch
            {
                1 => presetHigh ?? presetBalanced,
                2 => presetUltra ?? presetBalanced,
                _ => presetBalanced
            };
            if (target != null)
            {
                QualitySettings.renderPipeline = target;
                GraphicsSettings.defaultRenderPipeline = target;
                if (_hud != null) _hud.CurrentRenderScale = target.renderScale;
            }
            UpdateVolumeNow();
        }

        private void SetSsaoEnabled(bool enabled)
        {
            if (rendererDataAssets == null) return;
            foreach (UniversalRendererData rd in rendererDataAssets)
            {
                if (rd == null) continue;
                foreach (ScriptableRendererFeature f in rd.rendererFeatures)
                {
                    if (f != null && f.name.ToLowerInvariant().Contains("ssao"))
                    {
                        f.SetActive(enabled);
                    }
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

        private void CreateWallWithBaseboard(Transform parent, string name, Vector3 pos, Vector3 scale, Material wallMat, Vector3 facingHint)
        {
            GameObject wall = CreateArchBox(parent, name, pos, scale, wallMat, tileMeters: 2.8f, isFloor: false);
            AttachSteamAudioGeom(wall, acousticPlasterMat);

            // Crisp 3D 0.12m scuffed dark-brown vinyl baseboard wrapping wall foot flush on carpet
            GameObject trim = GameObject.CreatePrimitive(PrimitiveType.Cube);
            trim.name = name + "_Baseboard";
            Destroy(trim.GetComponent<Collider>());
            trim.transform.SetParent(parent, false);
            trim.transform.position = new Vector3(pos.x, BaseboardH * 0.5f, pos.z);
            trim.transform.localScale = new Vector3(scale.x + 0.03f, BaseboardH, scale.z + 0.03f);
            MeshRenderer mr = trim.GetComponent<MeshRenderer>();
            if (baseboardMat != null) mr.sharedMaterial = baseboardMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            _totalStaticTris += 12;
        }

        private GameObject CreateArchBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, float tileMeters, bool isFloor)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            go.isStatic = true;

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mat != null)
            {
                mr.sharedMaterial = mat;
                if (!isFloor)
                {
                    ScaleBoxUvs(go, scale, tileMeters);
                }
            }
            if (go.GetComponent<BoxCollider>() == null) go.AddComponent<BoxCollider>();
            _totalStaticTris += 12;
            return go;
        }

        /// <summary>
        /// Scales cube mesh UVs once at spawn to keep uniform physical texel density
        /// while staying 100% SRP-Batcher compatible (avoids MaterialPropertyBlock overhead).
        /// </summary>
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

        private void SpawnProp(GameObject prefab, Transform parent, string name, Vector3 pos, Quaternion rot, Material mat, float targetHeight, bool groundToFloor)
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
                foreach (Renderer r in rends)
                {
                    if (mat != null) r.sharedMaterial = mat;
                    r.shadowCastingMode = targetHeight > 0.3f ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    MeshFilter mf = r.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null) _totalStaticTris += mf.sharedMesh.triangles.Length / 3;
                }
            }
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

        private static uint Hash2D(int x, int z)
        {
            uint h = (uint)(x * 374761393 + z * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }
}
