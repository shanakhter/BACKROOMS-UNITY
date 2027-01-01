using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.AI;
using Backrooms.Runtime.Audio;
using Debug = UnityEngine.Debug;
using Material = UnityEngine.Material;

namespace Backrooms.Runtime.World.A24
{
    /// <summary>
    /// Flagship Studio-Grade Runtime World Orchestrator (T-109):
    /// - Builds a unique 128x128m continuous A24 liminal world from one 4-byte mapSeed in < 150 ms!
    /// - Solves a seamless 256x256 linear 2-bounce lightmap (ZERO doorway seams, ZERO LIGHTMAP_ON strip!).
    /// - ZERO chunk pop-in (~10 draw calls for the ENTIRE world!).
    /// - Bakes ONE continuous runtime NavMeshData at STRICT Vector3.zero (y = 0 -> grounded monster!).
    /// - Drives instant 0 ms GPU rolling BLACKOUT waves + Wave 5 lone flickering exit square!
    /// </summary>
    public sealed class A24WorldGenerator : MonoBehaviour
    {
        public const int BlackoutBandCount = 6;

        [Header("Shader & Real Liminality Materials")]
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

        private static readonly int IdLightMap = Shader.PropertyToID("_LiminalLightMap");
        private static readonly int IdMapBounds = Shader.PropertyToID("_LiminalMapBounds");
        private static readonly int IdLightScale = Shader.PropertyToID("_LiminalLightScale");
        private static readonly int IdBandsA = Shader.PropertyToID("_BlackoutBandsA");
        private static readonly int IdBandsB = Shader.PropertyToID("_BlackoutBandsB");
        private static readonly int IdLoneParams = Shader.PropertyToID("_LoneLightParams");
        private static readonly int IdLoneStrength = Shader.PropertyToID("_LoneLightStrength");

        private readonly A24LightSolver _lightSolver = new A24LightSolver();
        private Texture2D _lightmapTex;
        private A24BuiltWorldRefs _built;
        private NavMeshData _navData;
        private NavMeshDataInstance _navInst;

        private readonly List<AudioSource> _humSources = new List<AudioSource>(10);
        private AudioSource _exitDraftSource;
        private AudioSource _relaySource;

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

        private A24MaterialSet BuildMaterialSet()
        {
            return new A24MaterialSet
            {
                WallMat = wallMat,
                CarpetMat = carpetMat,
                RoofMat = roofMat,
                ConcreteMat = concreteMat,
                DoorWoodMat = doorWoodMat,
                DiffuserLitMat = diffuserLitMat,
                DiffuserDarkMat = diffuserDarkMat
            };
        }

        public void GenerateWorld(int mapSeed, int depth, Transform audioListener, bool isBlackoutMode = false)
        {
            Stopwatch swTotal = Stopwatch.StartNew();
            ClearWorld();

            // 1) Pure deterministic A24 architecture plan
            Stopwatch sw = Stopwatch.StartNew();
            ActivePlan = A24LayoutPlanner.Generate(mapSeed, depth, isBlackoutMode);
            double genMs = sw.Elapsed.TotalMilliseconds;

            // 2) Seamless 256x256 continuous CPU 2-bounce lightmap (linear RGBA32, ZERO doorway seams!)
            sw.Restart();
            A24LightSolver.SolveStats lmStats = _lightSolver.SolveIntoTexture(ActivePlan, ref _lightmapTex);
            double lightMs = sw.Elapsed.TotalMilliseconds;

            // Bind shader globals once
            Shader.SetGlobalTexture(IdLightMap, _lightmapTex);
            Shader.SetGlobalVector(IdMapBounds, new Vector4(-A24WorldPlan.HalfWorld, -A24WorldPlan.HalfWorld, 1f / A24WorldPlan.WorldSize, 1f / A24WorldPlan.WorldSize));
            Shader.SetGlobalFloat(IdLightScale, 0.90f);

            // 3) Build single continuous merged mesh + physics colliders (~10 draw calls total!)
            sw.Restart();
            _built = A24MeshBuilder.Build(ActivePlan, BuildMaterialSet(), transform);
            double meshMs = sw.Elapsed.TotalMilliseconds;

            SpawnWorldPosition = ActivePlan.spawnWorldPos;
            ExitDoorInteractTarget = _built.ExitDoorInteractTarget;
            ExitDoorWorldPosition = ActivePlan.exitDoorWorldPos;
            ActiveDrawBatches = _built.DrawBatches;
            ActiveTotalTriangles = _built.TotalTriangles;
            ExitDoorOpened = false;
            _exitDoorOpening = false;
            _exitDoorOpenYaw = 0f;
            _loneOnlyMode = 0f;
            _exitFlickerLit = true;
            _loneFlickerVal = 1.0f;

            for (int r = 0; r < BlackoutBandCount; r++) { _rowTarget[r] = 1f; _rowCurrent[r] = 1f; }
            PushLightingUniforms();

            // 4) Single continuous runtime NavMeshData bake at STRICT Vector3.zero (y = 0 -> grounded AI!)
            sw.Restart();
            Physics.SyncTransforms();
            int navTris = BakeContinuousNavMeshAtZero();
            double navMs = sw.Elapsed.TotalMilliseconds;

            // 5) Attach prime-length 3D occluded ballast hum beds + Exit Draft audio
            SetupAudio(audioListener);

            // 6) Build single-batch ambient dust motes & pre-allocate rare hallway anomalies
            Transform worldRoot = (_built != null && _built.Root != null) ? _built.Root.transform : transform;
            Shader dustSh = dustMotesShader != null ? dustMotesShader : Shader.Find("Unlisted/DustMotes");
            _dustMotesGo = A24DustMotesBuilder.Build(ActivePlan, dustSh, worldRoot);
            if (_dustMotesGo != null)
            {
                MeshRenderer dmr = _dustMotesGo.GetComponent<MeshRenderer>();
                if (dmr != null) _dustMotesMat = dmr.sharedMaterial;
            }

            _anomalyController = new A24HallwayAnomalyController();
            _anomalyController.Initialize(ActivePlan, worldRoot, audioListener, diffuserDarkMat, relayClickClip, _anomalyFootstepClips);
            _anomalyController.SetContext(_allowAnomalies, _anomalyThreat01);

            swTotal.Stop();
            Debug.Log($"[T-109b][A24World] seed={mapSeed} depth={depth} | total={swTotal.Elapsed.TotalMilliseconds:F1}ms (plan={genMs:F1}, lm={lightMs:F1}, mesh={meshMs:F1}, nav={navMs:F1}) | " +
                      $"open={ActivePlan.openCellCount} reach={ActivePlan.reachableCellCount}/{ActivePlan.openCellCount} leaks={ActivePlan.perimeterLeakCount} | " +
                      $"rooms={ActivePlan.roomCount} (big={ActivePlan.bigRoomCount}, tight={ActivePlan.tightCorridorCount}) dividers={ActivePlan.interiorBaffles.Count} pillars={ActivePlan.pillars.Count} " +
                      $"lights={ActivePlan.lights.Count} | batches={_built.DrawBatches} tris={_built.TotalTriangles} navTris={navTris} | exitDist={ActivePlan.exitDirectDistance:F1}m | " +
                      $"lmAvg={lmStats.avgOpenLuminance:F3} lmMax={lmStats.maxLuminance:F3} darkTexels={lmStats.nearBlackOpenTexels}/{lmStats.totalOpenTexels}");
        }

        private int BakeContinuousNavMeshAtZero()
        {
            List<NavMeshBuildMarkup> markups = new List<NavMeshBuildMarkup>();
            List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
            // Collect STRICTLY from the generated world's PhysicsColliders (never Player CharacterController or AI!)
            Transform colRoot = (_built != null && _built.Root != null) ? _built.Root.transform.Find("PhysicsColliders") : null;
            if (colRoot != null)
            {
                NavMeshBuilder.CollectSources(colRoot, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);
            }
            else
            {
                Bounds worldBounds = new Bounds(new Vector3(0f, 1.5f, 0f), new Vector3(A24WorldPlan.WorldSize + 2f, 8.0f, A24WorldPlan.WorldSize + 2f));
                NavMeshBuilder.CollectSources(worldBounds, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);
            }

            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.58f; // Keeps wide Bacteria tendrils cleanly off wall faces while still fitting 2m slits!
            settings.agentHeight = 2.15f;
            settings.agentSlope = 45f;
            settings.agentClimb = 0.35f;

            // CRITICAL: BuildNavMeshData position MUST be Vector3.zero so floor Y stays 0.00m!
            Bounds localBounds = new Bounds(new Vector3(0f, 1.5f, 0f), new Vector3(A24WorldPlan.WorldSize + 2f, 8.0f, A24WorldPlan.WorldSize + 2f));
            _navData = NavMeshBuilder.BuildNavMeshData(settings, sources, localBounds, Vector3.zero, Quaternion.identity);
            if (_navData == null)
            {
                Debug.LogError("[T-109d][NavMesh] BuildNavMeshData returned null!");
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

            if (_built == null || _built.Root == null || ActivePlan == null) return;

            // Attach up to 8 spread-out 3D occluded ballast hums directly below real lit diffusers
            int step = Mathf.Max(1, ActivePlan.lights.Count / 8);
            for (int i = 0; i < ActivePlan.lights.Count && _humSources.Count < 8; i += step)
            {
                A24LightSpec lt = ActivePlan.lights[i];
                if (!lt.isLit || lt.isExitLoneLight) continue;
                GameObject go = new GameObject($"Hum3D_{_humSources.Count}");
                go.transform.SetParent(_built.Root.transform, false);
                go.transform.position = new Vector3(lt.position.x, lt.position.y - 0.30f, lt.position.z);
                AudioSource src = go.AddComponent<AudioSource>();
                src.clip = ballastHumClips[_humSources.Count % ballastHumClips.Length];
                src.loop = true;
                src.spatialBlend = 1f;
                src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 2.5f;
                src.maxDistance = 24f;
                src.pitch = UnityEngine.Random.Range(0.985f, 1.015f);
                src.volume = 0.19f;
                src.Play();

                UnlistedAudioOcclusion occ = go.AddComponent<UnlistedAudioOcclusion>();
                occ.SetBaseVolume(0.19f);
                occ.SetListener(listener);
                _humSources.Add(src);
            }

            // Exit draft cue echoing down hallways toward the concrete door
            GameObject dGo = new GameObject("ExitDraft3D");
            dGo.transform.SetParent(_built.Root.transform, false);
            dGo.transform.position = ActivePlan.exitDoorWorldPos + Vector3.up * 1.4f;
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
            if (_built != null && _built.ExitDoorCollider != null) _built.ExitDoorCollider.enabled = false;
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
            _rowTarget[zRow] = lit ? 1f : 0.0f;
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
            float vol = _loneOnlyMode > 0.5f ? 0.03f : (deepOutage ? 0.06f : 0.19f);
            for (int i = 0; i < _humSources.Count; i++)
            {
                AudioSource src = _humSources[i];
                if (src == null) continue;
                src.pitch = pitch;
                src.volume = vol;
                UnlistedAudioOcclusion occ = src.GetComponent<UnlistedAudioOcclusion>();
                if (occ != null) occ.SetBaseVolume(vol);
            }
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
            if (_exitDoorOpening && _built != null && _built.ExitDoorPivot != null)
            {
                _exitDoorOpenYaw = Mathf.MoveTowards(_exitDoorOpenYaw, 96f, dt * 110f);
                Vector3 e = _built.ExitDoorPivot.localEulerAngles;
                e.y = _exitDoorOpenYaw;
                _built.ExitDoorPivot.localEulerAngles = e;
            }

            // Smooth relay blackout fading (0 ms GPU uniforms!)
            for (int r = 0; r < BlackoutBandCount; r++)
                _rowCurrent[r] = Mathf.MoveTowards(_rowCurrent[r], _rowTarget[r], dt * 5.0f);

            // Eerie <= 3 Hz safe flicker on the lone concrete exit square light
            _exitFlickerTimer -= dt;
            if (_exitFlickerTimer <= 0f)
            {
                _exitFlickerLit = !_exitFlickerLit;
                _exitFlickerTimer = _exitFlickerLit ? UnityEngine.Random.Range(0.45f, 1.9f) : 0.34f;
                if (_built != null && _built.ExitLoneDiffuser != null)
                {
                    Material target = (_loneOnlyMode > 0.5f || _exitFlickerLit) ? diffuserLitMat : diffuserDarkMat;
                    if (target != null) _built.ExitLoneDiffuser.sharedMaterial = target;
                }
            }
            float flickTarget = (_loneOnlyMode > 0.5f) ? (_exitFlickerLit ? 1.45f : 0.85f) : (_exitFlickerLit ? 1.15f : 0.25f);
            _loneFlickerVal = Mathf.Lerp(_loneFlickerVal, flickTarget, 1f - Mathf.Exp(-18f * dt));

            PushLightingUniforms();
            _anomalyController?.Tick(dt, playerWorldPos);
        }

        private void PushLightingUniforms()
        {
            Shader.SetGlobalVector(IdBandsA, new Vector4(_rowCurrent[0], _rowCurrent[1], _rowCurrent[2], _rowCurrent[3]));
            Shader.SetGlobalVector(IdBandsB, new Vector4(_rowCurrent[4], _rowCurrent[5], 1f, 1f));
            Vector3 lp = _built != null ? _built.ExitLoneLightPos : Vector3.zero;
            Shader.SetGlobalVector(IdLoneParams, new Vector4(lp.x, lp.y, lp.z, _loneOnlyMode));
            Shader.SetGlobalVector(IdLoneStrength, new Vector4(0.98f * _loneFlickerVal, 0.95f * _loneFlickerVal, 0.82f * _loneFlickerVal, 15.0f));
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
            if (_dustMotesGo != null && (_built == null || _built.Root == null))
            {
                MeshFilter dmf = _dustMotesGo.GetComponent<MeshFilter>();
                if (dmf != null && dmf.sharedMesh != null) Destroy(dmf.sharedMesh);
                Destroy(_dustMotesGo);
            }
            _dustMotesGo = null;

            _humSources.Clear();
            _exitDraftSource = null;
            ExitDoorInteractTarget = null;

            if (_built != null && _built.Root != null)
            {
                // Destroy dynamically generated runtime meshes so retries / new depths never leak VRAM!
                MeshFilter[] mfs = _built.Root.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < mfs.Length; i++)
                {
                    if (mfs[i] != null && mfs[i].sharedMesh != null)
                        Destroy(mfs[i].sharedMesh);
                }
                Destroy(_built.Root);
            }
            _built = null;
        }

        private void OnDestroy()
        {
            ClearWorld();
            if (_lightmapTex != null)
            {
                Destroy(_lightmapTex);
                _lightmapTex = null;
            }
        }
    }
}
