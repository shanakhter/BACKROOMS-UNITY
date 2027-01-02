using System;
using System.Collections.Generic;
using System.Diagnostics;
using Backrooms.Runtime.Audio;
using EasyBackrooms;
using UnityEngine;
using UnityEngine.AI;
using Debug = UnityEngine.Debug;
using Material = UnityEngine.Material;

namespace Backrooms.Runtime.World.A24
{
    /// <summary>
    /// Full EasyBackrooms PC Forward+ World Orchestrator:
    /// - Drives EasyBackrooms.BackroomsWorld (Fixed 3x3 = 168x168m sealed world, deterministic seed),
    ///   PanelLightManager (Forward+ clustered HDR lights + live soft shadows), and BackroomsAtmosphere
    ///   (exponential fog + trilight bounce ambient).
    /// - Spawns concrete Exit Vestibule + swinging OldWhiteWoodenDoor >= 50m from spawn,
    ///   bakes ONE continuous y=0 NavMesh for Bacteria AI, and hooks DustMotes, rare Hallway Anomalies,
    ///   3D occluded buzz/draft audio, and 6-band BLACKOUT waves (via UnlistedBlackoutFlicker).
    /// </summary>
    public sealed class A24WorldGenerator : MonoBehaviour
    {
        public const int BlackoutBandCount = 6;
        public static readonly Vector2Int FixedChunkGrid = new Vector2Int(3, 3);

        [Header("EasyBackrooms PC Forward+ Stack")]
        public BackroomsWorld backroomsWorld;
        public PanelLightManager lightManager;
        public BackroomsAtmosphere atmosphere;
        public UnlistedBlackoutFlicker blackoutFlicker;
        public FlickerPattern baseFlickerPattern;

        [Header("Exit Vestibule, Dust Motes & Legacy Refs")]
        public Shader liminalWorldShader;
        public Shader dustMotesShader;
        public Material wallMat;
        public Material carpetMat;
        public Material roofMat;
        public Material concreteMat;
        public Material doorWoodMat;
        public Material diffuserLitMat;
        public Material diffuserDarkMat;

        [Header("3D Audio Assets")]
        public AudioClip[] ballastHumClips;
        public AudioClip exitDraftClip;
        public AudioClip relayClickClip;
        public AudioClip doorScreechClip;

        public A24WorldPlan ActivePlan { get; private set; }
        public Vector3 SpawnWorldPosition { get; private set; }
        public Transform ExitDoorInteractTarget { get; private set; }
        public Vector3 ExitDoorWorldPosition { get; private set; }
        public bool ExitDoorOpened { get; private set; }
        public int ActiveDrawBatches { get; private set; }
        public int ActiveTotalTriangles { get; private set; }
        public float WorldMinX { get; private set; }
        public float WorldMaxX { get; private set; } = 168f;
        public float WorldMinZ { get; private set; }
        public float WorldMaxZ { get; private set; } = 168f;

        private static readonly int IdMapBounds = Shader.PropertyToID("_LiminalMapBounds");
        private static readonly int IdBandsA = Shader.PropertyToID("_BlackoutBandsA");
        private static readonly int IdBandsB = Shader.PropertyToID("_BlackoutBandsB");
        private static readonly int IdLoneParams = Shader.PropertyToID("_LoneLightParams");

        private readonly List<Vector3> _openCells = new List<Vector3>(1024);
        private readonly List<Vector3> _allLightPoints = new List<Vector3>(512);
        private readonly List<Renderer> _panelRenderers = new List<Renderer>(16);
        private readonly List<AudioSource> _humSources = new List<AudioSource>(8);
        private MaterialPropertyBlock _panelMpb;
        private static readonly int IdBaseColor = Shader.PropertyToID("_BaseColor");

        private GameObject _extrasRoot;
        private Transform _exitDoorPivot;
        private Collider _exitDoorCollider;
        private Light _exitLoneSpot;
        private NavMeshData _navData;
        private NavMeshDataInstance _navInst;
        private AudioSource _relaySource;
        private AudioSource _exitDraftSource;

        private GameObject _dustMotesGo;
        private Material _dustMotesMat;
        private A24HallwayAnomalyController _anomalyController;
        private AudioClip[] _anomalyFootstepClips;
        private bool _allowAnomalies;
        private float _anomalyThreat01;

        private readonly float[] _rowTarget = { 1f, 1f, 1f, 1f, 1f, 1f };
        private readonly float[] _rowCurrent = { 1f, 1f, 1f, 1f, 1f, 1f };
        private float _loneOnlyMode;
        private float _exitDoorOpenYaw;
        private bool _exitDoorOpening;
        private float _exitFlickerTimer;
        private bool _exitFlickerLit = true;
        private float _loneFlickerVal = 1.0f;
        private float _baseAtmosphereFogDensity = 0.028f;
        private Color _baseFogColor = new Color(0.24f, 0.21f, 0.09f);
        private Color _baseFloorAmb = new Color(0.16f, 0.14f, 0.06f);
        private Color _baseWallAmb = new Color(0.26f, 0.22f, 0.09f);
        private Color _baseCeilAmb = new Color(0.34f, 0.29f, 0.13f);
        private bool _capturedBaseAtmosphere;

        public void GenerateWorld(int mapSeed, int depth, Transform audioListener, bool isBlackoutMode = false)
        {
            Stopwatch swTotal = Stopwatch.StartNew();
            ClearWorld();

            if (backroomsWorld == null) backroomsWorld = FindFirstObjectByType<BackroomsWorld>();
            if (lightManager == null) lightManager = FindFirstObjectByType<PanelLightManager>();
            if (atmosphere == null) atmosphere = FindFirstObjectByType<BackroomsAtmosphere>();

            if (atmosphere != null && !_capturedBaseAtmosphere)
            {
                _capturedBaseAtmosphere = true;
                _baseAtmosphereFogDensity = atmosphere.fogDensity;
                _baseFogColor = atmosphere.fogColor;
                _baseFloorAmb = atmosphere.floorAmbient;
                _baseWallAmb = atmosphere.wallAmbient;
                _baseCeilAmb = atmosphere.ceilingAmbient;
            }

            if (backroomsWorld == null || backroomsWorld.profile == null || backroomsWorld.theme == null)
            {
                Debug.LogError("[EasyBackrooms] BackroomsWorld/profile/theme missing in scene!");
                return;
            }

            BackroomsProfile profile = backroomsWorld.profile;
            profile.seed = mapSeed;
            backroomsWorld.mode = WorldMode.Fixed;
            backroomsWorld.size = FixedChunkGrid;
            backroomsWorld.sealEdges = true;
            backroomsWorld.buildOnStart = false;
            backroomsWorld.BuildFixed();

            float chunkWorld = profile.ChunkWorldSize;
            float cs = profile.cellSize;
            WorldMinX = 0f;
            WorldMinZ = 0f;
            WorldMaxX = FixedChunkGrid.x * chunkWorld;
            WorldMaxZ = FixedChunkGrid.y * chunkWorld;

            // Collect deterministic walkable cells + panel light points across all built chunks
            _openCells.Clear();
            _allLightPoints.Clear();
            _panelRenderers.Clear();
            int totalTris = 0;
            int batches = 0;

            for (int cy = 0; cy < FixedChunkGrid.y; cy++)
            {
                for (int cx = 0; cx < FixedChunkGrid.x; cx++)
                {
                    Vector2Int coord = new Vector2Int(cx, cy);
                    ChunkLayout layout = LayoutGenerator.Generate(profile, coord);
                    int n = layout.Size;
                    for (int y = 0; y < n; y++)
                    {
                        for (int x = 0; x < n; x++)
                        {
                            if (layout.GetCell(x, y) != CellKind.Open) continue;
                            float wx = cx * chunkWorld + (x + 0.5f) * cs;
                            float wz = cy * chunkWorld + (y + 0.5f) * cs;
                            _openCells.Add(new Vector3(wx, 0f, wz));
                        }
                    }

                    if (backroomsWorld.Loaded.TryGetValue(coord, out ChunkView view) && view != null)
                    {
                        IReadOnlyList<Vector3> pts = view.LightPoints;
                        for (int i = 0; i < pts.Count; i++)
                            _allLightPoints.Add(view.transform.TransformPoint(pts[i]));

                        IReadOnlyList<ChunkView.SurfacePart> parts = view.Parts;
                        for (int i = 0; i < parts.Count; i++)
                        {
                            ChunkView.SurfacePart sp = parts[i];
                            if (sp == null || sp.GameObject == null || !sp.GameObject.activeSelf) continue;
                            batches++;
                            if (sp.Mesh != null) totalTris += sp.Mesh.triangles.Length / 3;
                            if (sp.GameObject.name.IndexOf("Light Panel", StringComparison.OrdinalIgnoreCase) >= 0 && sp.Renderer != null)
                                _panelRenderers.Add(sp.Renderer);
                        }
                    }
                }
            }

            // Pick clean Spawn inside center chunk (1, 1) and Exit Door >= 50m away
            Vector2Int centerCoord = new Vector2Int(FixedChunkGrid.x / 2, FixedChunkGrid.y / 2);
            Vector3 rawSpawn = backroomsWorld.FindSpawnPoint(centerCoord);
            SpawnWorldPosition = new Vector3(rawSpawn.x, 1.0f, rawSpawn.z);

            Vector3 bestExit = FindFarthestOpenCell(SpawnWorldPosition, out float exitDist);
            ExitDoorWorldPosition = bestExit;
            ExitDoorOpened = false;
            _exitDoorOpening = false;
            _exitDoorOpenYaw = 0f;
            _loneOnlyMode = 0f;
            _exitFlickerLit = true;
            _loneFlickerVal = 1.0f;

            _extrasRoot = new GameObject($"EasyBackrooms_Extras_{mapSeed}_D{depth}");
            _extrasRoot.transform.SetParent(transform, false);
            BuildExitVestibule(bestExit, profile.wallHeight);

            ActiveDrawBatches = batches + 3;
            ActiveTotalTriangles = totalTris;

            // Bind shader globals for DustMotes 6-band blackout matching EasyBackrooms world bounds
            Shader.SetGlobalVector(IdMapBounds, new Vector4(WorldMinX, WorldMinZ, 1f / Mathf.Max(1f, WorldMaxX - WorldMinX), 1f / Mathf.Max(1f, WorldMaxZ - WorldMinZ)));
            for (int r = 0; r < BlackoutBandCount; r++) { _rowTarget[r] = 1f; _rowCurrent[r] = 1f; }

            // Wire PanelLightManager + UnlistedBlackoutFlicker + Atmosphere
            if (blackoutFlicker == null)
            {
                blackoutFlicker = ScriptableObject.CreateInstance<UnlistedBlackoutFlicker>();
                blackoutFlicker.baseFlicker = baseFlickerPattern;
            }
            blackoutFlicker.minWorldZ = WorldMinZ;
            blackoutFlicker.maxWorldZ = WorldMaxZ;
            if (lightManager != null)
            {
                lightManager.world = backroomsWorld;
                lightManager.listener = audioListener;
                lightManager.flicker = blackoutFlicker;
                lightManager.enabled = true;
            }
            if (atmosphere != null)
            {
                ApplyAtmosphereForBlackout(0f, false);
            }
            PushLightingUniforms();

            // Bake ONE continuous y=0 NavMesh across all 3x3 fixed chunks (zero runtime stutter!)
            Physics.SyncTransforms();
            int navTris = BakeContinuousNavMeshAtZero();

            // Setup occluded 3D audio beds + Exit Draft
            SetupAudio(audioListener);

            // Single-batch dust motes & pooled hallway anomalies (reusing RelayClick.ogg & Step_01..06.wav!)
            Shader dustSh = dustMotesShader != null ? dustMotesShader : Shader.Find("Unlisted/DustMotes");
            _dustMotesGo = A24DustMotesBuilder.BuildFromPoints(_allLightPoints, mapSeed, dustSh, _extrasRoot.transform, ExitDoorWorldPosition);
            if (_dustMotesGo != null)
            {
                MeshRenderer dmr = _dustMotesGo.GetComponent<MeshRenderer>();
                if (dmr != null) _dustMotesMat = dmr.sharedMaterial;
            }

            _anomalyController = new A24HallwayAnomalyController();
            _anomalyController.InitializeFromWorldPoints(_allLightPoints, ExitDoorWorldPosition, _extrasRoot.transform, audioListener, diffuserDarkMat, relayClickClip, _anomalyFootstepClips);
            _anomalyController.SetContext(_allowAnomalies, _anomalyThreat01);

            swTotal.Stop();
            Debug.Log($"[EasyBackrooms][World] seed={mapSeed} depth={depth} | total={swTotal.Elapsed.TotalMilliseconds:F1}ms | " +
                      $"chunks={FixedChunkGrid.x}x{FixedChunkGrid.y} ({WorldMaxX:F0}x{WorldMaxZ:F0}m) | open={_openCells.Count} lights={_allLightPoints.Count} | " +
                      $"batches={ActiveDrawBatches} tris={ActiveTotalTriangles} navTris={navTris} | exitDist={exitDist:F1}m | " +
                      $"realLights={(lightManager != null ? lightManager.maxLights : 0)} shadows={(lightManager != null ? lightManager.shadowedLights : 0)}");
        }

        public Vector3 GetScatteredSpawnPosition(bool scatter, int slot)
        {
            if (!scatter || slot <= 1 || _openCells.Count == 0)
                return SpawnWorldPosition + new Vector3((slot - 1) * 0.9f, 0f, 0f);

            int stride = 11 * slot;
            for (int i = 0; i < _openCells.Count; i++)
            {
                int idx = (stride * 37 + i * 19) % _openCells.Count;
                Vector3 wp = _openCells[idx];
                if (Vector3.Distance(wp, SpawnWorldPosition) >= 34f &&
                    Vector3.Distance(wp, ExitDoorWorldPosition) >= 24f)
                {
                    return new Vector3(wp.x, 1.0f, wp.z);
                }
            }
            return SpawnWorldPosition + new Vector3((slot - 1) * 0.9f, 0f, 0f);
        }

        public void ApplyLiveLightingBudget(int maxLights, int shadowedLights, float lightDist)
        {
            if (lightManager == null) return;
            lightManager.maxLights = Mathf.Clamp(maxLights, 4, 256);
            lightManager.shadowedLights = Mathf.Clamp(shadowedLights, 0, 24);
            lightManager.lightDistance = Mathf.Clamp(lightDist, 12f, 40f);
        }

        public void SetReduceFlicker(bool reduce)
        {
            if (blackoutFlicker != null)
                blackoutFlicker.reduceFlicker = reduce;
        }

        private Vector3 FindFarthestOpenCell(Vector3 from, out float bestDist)
        {
            bestDist = 0f;
            Vector3 best = from + new Vector3(12f, 0f, 12f);
            for (int i = 0; i < _openCells.Count; i++)
            {
                Vector3 p = _openCells[i];
                // Keep exit door slightly inside outer sealed boundary so frame never clips perimeter wall
                if (p.x < 8f || p.x > WorldMaxX - 8f || p.z < 8f || p.z > WorldMaxZ - 8f) continue;
                float d = Vector3.Distance(p, from);
                if (d > bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            return best;
        }

        private void BuildExitVestibule(Vector3 pos, float wallHeight)
        {
            GameObject vest = new GameObject("ExitVestibule");
            vest.transform.SetParent(_extrasRoot.transform, false);
            vest.transform.position = pos;

            // Orient toward nearest player/spawn direction so door reads clearly down corridor
            Vector3 toSpawn = SpawnWorldPosition - pos;
            toSpawn.y = 0f;
            float yaw = toSpawn.sqrMagnitude > 0.01f ? Mathf.Round(Mathf.Atan2(toSpawn.x, toSpawn.z) * Mathf.Rad2Deg / 90f) * 90f : 0f;
            vest.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            // Concrete portal frame + swinging white wooden door leaf
            CreateBox(vest.transform, "ExitFrameL", new Vector3(-0.92f, wallHeight * 0.5f, 0f), new Vector3(0.48f, wallHeight, 0.36f), concreteMat, true);
            CreateBox(vest.transform, "ExitFrameR", new Vector3(0.92f, wallHeight * 0.5f, 0f), new Vector3(0.48f, wallHeight, 0.36f), concreteMat, true);
            CreateBox(vest.transform, "ExitHeader", new Vector3(0f, (2.38f + wallHeight) * 0.5f, 0f), new Vector3(1.40f, Mathf.Max(0.4f, wallHeight - 2.38f), 0.36f), concreteMat, false);

            GameObject pivot = new GameObject("ExitDoorPivot");
            pivot.transform.SetParent(vest.transform, false);
            pivot.transform.localPosition = new Vector3(-0.68f, 0f, 0f);
            _exitDoorPivot = pivot.transform;

            GameObject leaf = CreateBox(pivot.transform, "OldWhiteWoodenDoor", new Vector3(0.68f, 1.19f, 0f), new Vector3(1.36f, 2.38f, 0.11f), doorWoodMat, true);
            _exitDoorCollider = leaf.GetComponent<Collider>();
            ExitDoorInteractTarget = leaf.transform;

            // Dedicated lone overhead amber exit spot (stays burning even in BLACKOUT Wave 5!)
            GameObject spotGo = new GameObject("ExitLoneSpot");
            spotGo.transform.SetParent(vest.transform, false);
            spotGo.transform.localPosition = new Vector3(0f, wallHeight - 0.10f, 0.75f);
            spotGo.transform.localRotation = Quaternion.Euler(82f, 180f, 0f);
            _exitLoneSpot = spotGo.AddComponent<Light>();
            _exitLoneSpot.type = LightType.Spot;
            _exitLoneSpot.color = new Color(1.0f, 0.90f, 0.65f);
            _exitLoneSpot.intensity = 4.2f;
            _exitLoneSpot.range = 11.5f;
            _exitLoneSpot.spotAngle = 115f;
            _exitLoneSpot.innerSpotAngle = 50f;
            _exitLoneSpot.shadows = LightShadows.None;
        }

        private static GameObject CreateBox(Transform parent, string name, Vector3 localPos, Vector3 size, Material mat, bool withCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                if (mat != null) r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = true;
            }
            if (!withCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
            }
            return go;
        }

        private int BakeContinuousNavMeshAtZero()
        {
            List<NavMeshBuildMarkup> markups = new List<NavMeshBuildMarkup>();
            List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
            if (backroomsWorld != null)
                NavMeshBuilder.CollectSources(backroomsWorld.transform, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);

            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.58f;
            settings.agentHeight = 2.15f;
            settings.agentSlope = 45f;
            settings.agentClimb = 0.35f;

            Vector3 center = new Vector3(WorldMaxX * 0.5f, 1.5f, WorldMaxZ * 0.5f);
            Bounds bounds = new Bounds(center, new Vector3(WorldMaxX + 4f, 8.0f, WorldMaxZ + 4f));
            _navData = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (_navData == null)
            {
                Debug.LogError("[EasyBackrooms][NavMesh] BuildNavMeshData returned null!");
                return 0;
            }
            _navInst = NavMesh.AddNavMeshData(_navData, Vector3.zero, Quaternion.identity);
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            return tri.indices != null ? tri.indices.Length / 3 : 0;
        }

        private void SetupAudio(Transform listener)
        {
            if (_relaySource == null)
            {
                GameObject relayGo = new GameObject("RelayClick2D");
                relayGo.transform.SetParent(transform, false);
                _relaySource = relayGo.AddComponent<AudioSource>();
                _relaySource.spatialBlend = 0f;
                _relaySource.playOnAwake = false;
                if (relayClickClip == null) relayClickClip = UnlistedProceduralAudioSynth.CreateRelayClickClip();
            }
            if (doorScreechClip == null) doorScreechClip = UnlistedProceduralAudioSynth.CreateDoorScreechClip();
            if (exitDraftClip == null) exitDraftClip = UnlistedProceduralAudioSynth.CreateWindDraftClip();
            if (ballastHumClips == null || ballastHumClips.Length == 0)
            {
                ballastHumClips = new[]
                {
                    UnlistedProceduralAudioSynth.CreateBallastHumClip("Synth_Hum11", 11f, 60f, 11),
                    UnlistedProceduralAudioSynth.CreateBallastHumClip("Synth_Hum13", 13f, 60.4f, 13),
                    UnlistedProceduralAudioSynth.CreateBallastHumClip("Synth_Hum17", 17f, 59.6f, 17)
                };
            }

            if (_extrasRoot == null) return;

            int step = Mathf.Max(1, _allLightPoints.Count / 6);
            for (int i = 0; i < _allLightPoints.Count && _humSources.Count < 6; i += step)
            {
                Vector3 lp = _allLightPoints[i];
                GameObject go = new GameObject($"Hum3D_{_humSources.Count}");
                go.transform.SetParent(_extrasRoot.transform, false);
                go.transform.position = new Vector3(lp.x, lp.y - 0.25f, lp.z);
                AudioSource src = go.AddComponent<AudioSource>();
                src.clip = ballastHumClips[_humSources.Count % ballastHumClips.Length];
                src.loop = true;
                src.spatialBlend = 1f;
                src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 2.0f;
                src.maxDistance = 22f;
                src.pitch = UnityEngine.Random.Range(0.985f, 1.015f);
                src.volume = 0.16f;
                src.Play();
                UnlistedAudioOcclusion occ = go.AddComponent<UnlistedAudioOcclusion>();
                occ.SetBaseVolume(0.16f);
                occ.SetListener(listener);
                _humSources.Add(src);
            }

            GameObject dGo = new GameObject("ExitDraft3D");
            dGo.transform.SetParent(_extrasRoot.transform, false);
            dGo.transform.position = ExitDoorWorldPosition + Vector3.up * 1.4f;
            _exitDraftSource = dGo.AddComponent<AudioSource>();
            _exitDraftSource.clip = exitDraftClip;
            _exitDraftSource.loop = true;
            _exitDraftSource.spatialBlend = 1f;
            _exitDraftSource.rolloffMode = AudioRolloffMode.Linear;
            _exitDraftSource.minDistance = 3f;
            _exitDraftSource.maxDistance = 36f;
            _exitDraftSource.volume = 0.34f;
            _exitDraftSource.Play();
            UnlistedAudioOcclusion dOcc = dGo.AddComponent<UnlistedAudioOcclusion>();
            dOcc.SetBaseVolume(0.34f);
            dOcc.SetListener(listener);
        }

        public void OpenExitDoorWithScreech()
        {
            if (ExitDoorOpened) return;
            ExitDoorOpened = true;
            _exitDoorOpening = true;
            if (_exitDoorCollider != null) _exitDoorCollider.enabled = false;
            if (_relaySource != null && doorScreechClip != null)
                _relaySource.PlayOneShot(doorScreechClip, 0.85f);
        }

        public void PlayRelayClick()
        {
            if (_relaySource != null && relayClickClip != null)
                _relaySource.PlayOneShot(relayClickClip, 0.72f);
        }

        public void SetChunkRowLit(int zRow, bool lit)
        {
            if (zRow < 0 || zRow >= BlackoutBandCount) return;
            _rowTarget[zRow] = lit ? 1f : 0f;
            UpdateHumPitch();
        }

        public void SetAllChunksLit(bool lit)
        {
            _loneOnlyMode = 0f;
            for (int r = 0; r < BlackoutBandCount; r++) _rowTarget[r] = lit ? 1f : 0f;
            UpdateHumPitch();
            PushLightingUniforms();
        }

        public void ActivateWave5LoneExitSquare()
        {
            _loneOnlyMode = 1f;
            PlayRelayClick();
            for (int r = 0; r < BlackoutBandCount; r++) _rowTarget[r] = 0f;
            UpdateHumPitch();
            PushLightingUniforms();
        }

        private void UpdateHumPitch()
        {
            int litRows = 0;
            for (int r = 0; r < BlackoutBandCount; r++) if (_rowTarget[r] > 0.5f) litRows++;
            bool deepOutage = _loneOnlyMode > 0.5f || litRows <= 3;
            float pitch = _loneOnlyMode > 0.5f ? 0.56f : (deepOutage ? 0.72f : 1.0f);
            float vol = _loneOnlyMode > 0.5f ? 0.03f : (deepOutage ? 0.06f : 0.16f);
            for (int i = 0; i < _humSources.Count; i++)
            {
                AudioSource src = _humSources[i];
                if (src == null) continue;
                src.pitch = pitch;
                src.volume = vol;
                UnlistedAudioOcclusion occ = src.GetComponent<UnlistedAudioOcclusion>();
                if (occ != null) occ.SetBaseVolume(vol);
            }
            ApplyAtmosphereForBlackout(deepOutage ? (_loneOnlyMode > 0.5f ? 1f : 0.55f) : 0f, _loneOnlyMode > 0.5f);
        }

        private void ApplyAtmosphereForBlackout(float darkness01, bool wave5)
        {
            if (atmosphere == null) return;
            float ambMult = wave5 ? 0.04f : Mathf.Lerp(1f, 0.35f, darkness01);
            atmosphere.fog = true;
            atmosphere.fogColor = Color.Lerp(_baseFogColor, new Color(0.01f, 0.01f, 0.008f), wave5 ? 0.96f : darkness01 * 0.65f);
            atmosphere.fogDensity = wave5 ? 0.048f : _baseAtmosphereFogDensity;
            atmosphere.floorAmbient = _baseFloorAmb * ambMult;
            atmosphere.wallAmbient = _baseWallAmb * ambMult;
            atmosphere.ceilingAmbient = _baseCeilAmb * ambMult;
            atmosphere.Apply();
        }

        public void SetAnomalyFootstepClips(AudioClip[] clips)
        {
            _anomalyFootstepClips = clips;
            _anomalyController?.SetFootstepClips(clips);
        }

        public void SetAnomalyContext(bool allowAnomalies, float threat01)
        {
            _allowAnomalies = allowAnomalies;
            _anomalyThreat01 = threat01;
            _anomalyController?.SetContext(allowAnomalies, threat01);
        }

        public void Tick(float dt, Vector3 playerWorldPos)
        {
            if (_exitDoorOpening && _exitDoorPivot != null)
            {
                _exitDoorOpenYaw = Mathf.MoveTowards(_exitDoorOpenYaw, 96f, dt * 110f);
                Vector3 e = _exitDoorPivot.localEulerAngles;
                e.y = _exitDoorOpenYaw;
                _exitDoorPivot.localEulerAngles = e;
            }

            for (int r = 0; r < BlackoutBandCount; r++)
                _rowCurrent[r] = Mathf.MoveTowards(_rowCurrent[r], _rowTarget[r], dt * 5.0f);

            _exitFlickerTimer -= dt;
            if (_exitFlickerTimer <= 0f)
            {
                _exitFlickerLit = !_exitFlickerLit;
                _exitFlickerTimer = _exitFlickerLit ? UnityEngine.Random.Range(0.45f, 1.9f) : 0.34f;
            }
            float flickTarget = (_loneOnlyMode > 0.5f) ? (_exitFlickerLit ? 1.35f : 0.72f) : (_exitFlickerLit ? 1.05f : 0.35f);
            _loneFlickerVal = Mathf.Lerp(_loneFlickerVal, flickTarget, 1f - Mathf.Exp(-18f * dt));
            if (_exitLoneSpot != null)
                _exitLoneSpot.intensity = (_loneOnlyMode > 0.5f ? 5.6f : 3.8f) * _loneFlickerVal;

            PushLightingUniforms();
            _anomalyController?.Tick(dt, playerWorldPos);
        }

        private void PushLightingUniforms()
        {
            Shader.SetGlobalVector(IdBandsA, new Vector4(_rowCurrent[0], _rowCurrent[1], _rowCurrent[2], _rowCurrent[3]));
            Shader.SetGlobalVector(IdBandsB, new Vector4(_rowCurrent[4], _rowCurrent[5], 1f, 1f));
            Shader.SetGlobalVector(IdLoneParams, new Vector4(ExitDoorWorldPosition.x, 3.0f, ExitDoorWorldPosition.z, _loneOnlyMode));

            if (blackoutFlicker != null)
                blackoutFlicker.SetBandValues(_rowCurrent, _loneOnlyMode, ExitDoorWorldPosition);

            // Dim EasyBackrooms emissive ceiling panel chunks smoothly in BLACKOUT Wave 5
            if (_panelMpb == null) _panelMpb = new MaterialPropertyBlock();
            float avgLit = 0f;
            for (int r = 0; r < BlackoutBandCount; r++) avgLit += _rowCurrent[r];
            avgLit /= BlackoutBandCount;
            float panelGain = _loneOnlyMode > 0.5f ? 0.04f : Mathf.Lerp(0.18f, 1.0f, avgLit);
            Color hdrGlow = new Color(1f, 0.98f, 0.93f, 1f) * (4.0f * panelGain);
            hdrGlow.a = 1f;
            _panelMpb.SetColor(IdBaseColor, hdrGlow);
            for (int i = 0; i < _panelRenderers.Count; i++)
            {
                Renderer r = _panelRenderers[i];
                if (r != null) r.SetPropertyBlock(_panelMpb);
            }
        }

        public void ClearWorld()
        {
            if (_navInst.valid)
            {
                _navInst.Remove();
                _navInst = default;
            }
            if (_navData != null)
            {
                Destroy(_navData);
                _navData = null;
            }
            if (_anomalyController != null)
            {
                _anomalyController.Dispose();
                _anomalyController = null;
            }
            if (_dustMotesMat != null)
            {
                Destroy(_dustMotesMat);
                _dustMotesMat = null;
            }
            _dustMotesGo = null;
            _humSources.Clear();
            _panelRenderers.Clear();
            _openCells.Clear();
            _allLightPoints.Clear();
            _exitDraftSource = null;
            _exitDoorPivot = null;
            _exitDoorCollider = null;
            _exitLoneSpot = null;
            ExitDoorInteractTarget = null;

            if (_extrasRoot != null)
            {
                MeshFilter[] mfs = _extrasRoot.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < mfs.Length; i++)
                {
                    if (mfs[i] != null && mfs[i].sharedMesh != null && mfs[i].sharedMesh.name.StartsWith("EB_DustMotes", StringComparison.Ordinal))
                        Destroy(mfs[i].sharedMesh);
                }
                Destroy(_extrasRoot);
                _extrasRoot = null;
            }
            if (backroomsWorld != null)
            {
                backroomsWorld.Clear();
            }
        }

        private void OnDestroy()
        {
            ClearWorld();
        }
    }
}
