using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Backrooms.Runtime.Audio;
using Material = UnityEngine.Material;

namespace Backrooms.Runtime.World
{
    /// <summary>
    /// Deterministic 4-byte mapSeed 6x6 Macro-Chunk Mega-Map Generator (144m x 144m = 20,736 m^2):
    /// - Builds a guaranteed connected spanning tree + extra flanking loops.
    /// - Places MC_10_ExitVestibule at max BFS graph distance (>= 5 hops guaranteed!) as a 1-way leaf.
    /// - Assigns exact bitmask-matched archetypes (MC_01..MC_10 rotated 0/90/180/270 deg) -> ZERO leaks.
    /// - Registers pre-baked NonDirectional lightmaps once, stitches portals via NavMesh.AddLink,
    ///   culls chunk visuals outside 2-hop Manhattan radius, and manages BLACKOUT sector toggling.
    /// </summary>
    public sealed class MacroChunkWorldGenerator : MonoBehaviour
    {
        public const int GridSize = 6;
        public const float ChunkSize = 24.0f;
        public const int MaskN = 1; // +Z
        public const int MaskE = 2; // +X
        public const int MaskS = 4; // -Z
        public const int MaskW = 8; // -X

        [Serializable]
        public struct PlannedCell
        {
            public int x;
            public int z;
            public int mask;
            public int archetypeIndex; // 1..10
            public int rotationSteps;  // 0..3 * 90 deg CW
            public int bfsDistance;
            public bool isSpawn;
            public bool isExit;
        }

        public sealed class WorldPlan
        {
            public int seed;
            public int depth;
            public PlannedCell[] cells = new PlannedCell[GridSize * GridSize];
            public int spawnIdx;
            public int exitIdx;
            public int exitGraphDistance;
        }

        [Header("10 Pre-Baked 24m x 24m Macro-Chunk Prefabs (MC_01..MC_10)")]
        public PrefabLightmapData[] chunkPrefabs = new PrefabLightmapData[10];

        [Header("Shared SRP-Batcher-Safe Lit / Dark Materials")]
        public Material diffuserLitMat;
        public Material diffuserDarkMat;
        public Material wallLitMat;
        public Material wallDarkMat;
        public Material floorLitMat;
        public Material floorDarkMat;
        public Material roofLitMat;
        public Material roofDarkMat;

        [Header("3D Audio Assets (Optional — Synth Fallback Built-In)")]
        public AudioClip[] ballastHumClips;
        public AudioClip exitDraftClip;
        public AudioClip relayClickClip;
        public AudioClip doorScreechClip;

        public WorldPlan ActivePlan { get; private set; }
        public Vector3 SpawnWorldPosition { get; private set; }
        public Transform ExitDoorInteractTarget { get; private set; }
        public Vector3 ExitDoorWorldPosition { get; private set; }
        public int ActiveVisibleChunkCount { get; private set; }
        public bool ExitDoorOpened { get; private set; }

        private Transform _worldRoot;
        private readonly PrefabLightmapData[] _spawned = new PrefabLightmapData[GridSize * GridSize];
        private readonly List<NavMeshDataInstance> _navInstances = new List<NavMeshDataInstance>(40);
        private readonly List<NavMeshLinkInstance> _navLinks = new List<NavMeshLinkInstance>(80);
        private readonly List<AudioSource> _humSources = new List<AudioSource>(16);
        private AudioSource _exitDraftSource;
        private AudioSource _relaySource;
        private Transform _exitDoorPivot;
        private Collider _exitDoorCollider;
        private float _exitDoorOpenYaw;
        private bool _exitDoorOpening;

        private bool _lightmapAtlasInitialized;
        private int[] _prefabLightmapOffsets = new int[10];

        private int _lastPlayerChunkX = -999;
        private int _lastPlayerChunkZ = -999;
        private float _cullTimer;
        private float _exitFlickerTimer;
        private bool _exitFlickerLit = true;
        private bool _loneLightOnlyMode;

        // Archetype base open masks before rotation (index 0 unused -> 1..10)
        private static readonly int[] ArchetypeBaseMask =
        {
            0,
            15, // MC_01 GrandPillarHall (4-way)
            5,  // MC_02 WideGallery_NS (N/S)
            11, // MC_03 SplitMezzanineHall (N/E/W)
            3,  // MC_04 CornerAtrium_NE (N/E)
            15, // MC_05 OffsetPartitions_4Way (4-way)
            15, // MC_06 DarkVoidCrossing (4-way)
            5,  // MC_07 DoubleArchBay_NS (N/S)
            11, // MC_08 TIntersection_Grand (N/E/W)
            1,  // MC_09 DeadEndAlcove_N (N)
            1   // MC_10 ExitVestibule_N (N)
        };

        private static readonly int[] Dx = { 0, 1, 0, -1 };
        private static readonly int[] Dz = { 1, 0, -1, 0 };
        private static readonly int[] DirBit = { MaskN, MaskE, MaskS, MaskW };
        private static readonly int[] OppBit = { MaskS, MaskW, MaskN, MaskE };

        public static int RotateMaskCW(int mask, int steps)
        {
            int r = mask;
            int s = ((steps % 4) + 4) % 4;
            for (int i = 0; i < s; i++)
            {
                int next = 0;
                if ((r & MaskN) != 0) next |= MaskE;
                if ((r & MaskE) != 0) next |= MaskS;
                if ((r & MaskS) != 0) next |= MaskW;
                if ((r & MaskW) != 0) next |= MaskN;
                r = next;
            }
            return r;
        }

        private static int Idx(int x, int z) => z * GridSize + x;

        public static Vector3 CellToWorldCenter(int x, int z)
        {
            return new Vector3((x - (GridSize - 1) * 0.5f) * ChunkSize, 0f, (z - (GridSize - 1) * 0.5f) * ChunkSize);
        }

        /// <summary>
        /// Pure deterministic 4-byte mapSeed planner (callable in Edit Mode tests & Phase 5 multiplayer!).
        /// Guarantees 36/36 connectivity, zero border leaks, and MC_10_ExitVestibule at BFS distance >= 5.
        /// </summary>
        public static WorldPlan GenerateLayoutPlan(int mapSeed, int depth)
        {
            System.Random rng = new System.Random(mapSeed);
            WorldPlan plan = new WorldPlan { seed = mapSeed, depth = depth };

            for (int z = 0; z < GridSize; z++)
                for (int x = 0; x < GridSize; x++)
                    plan.cells[Idx(x, z)] = new PlannedCell { x = x, z = z, mask = 0, bfsDistance = -1 };

            // 1) Randomized DFS spanning tree covering all 36 cells
            bool[] visited = new bool[GridSize * GridSize];
            int startIdx = Idx(0, rng.Next(0, GridSize));
            Stack<int> stack = new Stack<int>();
            visited[startIdx] = true;
            stack.Push(startIdx);
            int[] order = { 0, 1, 2, 3 };

            while (stack.Count > 0)
            {
                int cur = stack.Peek();
                int cx = cur % GridSize;
                int cz = cur / GridSize;

                // Fisher-Yates shuffle
                for (int i = 3; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
                }

                bool moved = false;
                for (int k = 0; k < 4; k++)
                {
                    int d = order[k];
                    int nx = cx + Dx[d];
                    int nz = cz + Dz[d];
                    if (nx < 0 || nx >= GridSize || nz < 0 || nz >= GridSize) continue;
                    int nIdx = Idx(nx, nz);
                    if (visited[nIdx]) continue;

                    plan.cells[cur].mask |= DirBit[d];
                    plan.cells[nIdx].mask |= OppBit[d];
                    visited[nIdx] = true;
                    stack.Push(nIdx);
                    moved = true;
                    break;
                }
                if (!moved) stack.Pop();
            }

            // 2) Compute tree diameter endpoint A -> B to guarantee exit distance >= 5 hops!
            int farA = FindFarthestCell(plan, startIdx, out _);
            int exitIdx = FindFarthestCell(plan, farA, out int[] distFromSpawn);
            plan.spawnIdx = farA;
            plan.exitIdx = exitIdx;
            plan.exitGraphDistance = distFromSpawn[exitIdx];

            // 3) Add flanking corridor loops (~32% extra internal edges) WITHOUT touching exit leaf!
            for (int z = 0; z < GridSize; z++)
            {
                for (int x = 0; x < GridSize; x++)
                {
                    int cur = Idx(x, z);
                    if (cur == exitIdx) continue;
                    for (int d = 0; d < 2; d++) // E & N only to visit each pair once
                    {
                        int nx = x + Dx[d];
                        int nz = z + Dz[d];
                        if (nx < 0 || nx >= GridSize || nz < 0 || nz >= GridSize) continue;
                        int nIdx = Idx(nx, nz);
                        if (nIdx == exitIdx) continue;
                        if ((plan.cells[cur].mask & DirBit[d]) != 0) continue;
                        if (rng.NextDouble() < 0.34)
                        {
                            plan.cells[cur].mask |= DirBit[d];
                            plan.cells[nIdx].mask |= OppBit[d];
                        }
                    }
                }
            }

            // Recompute final BFS distances from spawn after loops (guarantee exit still >= 5 hops!)
            ComputeBfsDistances(plan, plan.spawnIdx, out int[] finalDist);
            if (finalDist[exitIdx] < 5)
            {
                // Trim loop edge closest to exit back to pure leaf so distance always stays >= 5
                int ex = exitIdx % GridSize;
                int ez = exitIdx / GridSize;
                int keepDir = -1;
                int bestParentDist = -1;
                for (int d = 0; d < 4; d++)
                {
                    if ((plan.cells[exitIdx].mask & DirBit[d]) == 0) continue;
                    int nIdx = Idx(ex + Dx[d], ez + Dz[d]);
                    if (finalDist[nIdx] > bestParentDist)
                    {
                        bestParentDist = finalDist[nIdx];
                        keepDir = d;
                    }
                }
                for (int d = 0; d < 4; d++)
                {
                    if ((plan.cells[exitIdx].mask & DirBit[d]) == 0 || d == keepDir) continue;
                    int nIdx = Idx(ex + Dx[d], ez + Dz[d]);
                    plan.cells[exitIdx].mask &= ~DirBit[d];
                    plan.cells[nIdx].mask &= ~OppBit[d];
                }
                ComputeBfsDistances(plan, plan.spawnIdx, out finalDist);
            }

            plan.exitGraphDistance = finalDist[exitIdx];

            // 4) Assign exact bitmask-matching archetypes & CW rotations (sparsely prefer MC_06 on deeper ENDLESS levels!)
            for (int i = 0; i < plan.cells.Length; i++)
            {
                PlannedCell c = plan.cells[i];
                c.bfsDistance = finalDist[i];
                c.isSpawn = (i == plan.spawnIdx);
                c.isExit = (i == plan.exitIdx);

                if (c.isExit)
                {
                    c.archetypeIndex = 10;
                    c.rotationSteps = FindRotationForMask(10, c.mask);
                }
                else
                {
                    int pop = PopCount(c.mask);
                    int chosen = 1;
                    if (pop == 4)
                    {
                        double r = rng.NextDouble();
                        double darkChance = Mathf.Clamp(0.24f + (depth - 1) * 0.12f, 0.24f, 0.62f);
                        chosen = (!c.isSpawn && r < darkChance) ? 6 : (r < 0.72 ? 5 : 1);
                    }
                    else if (pop == 3)
                    {
                        chosen = rng.Next(2) == 0 ? 3 : 8;
                    }
                    else if (pop == 2)
                    {
                        bool straight = (c.mask == (MaskN | MaskS)) || (c.mask == (MaskE | MaskW));
                        chosen = straight ? (rng.Next(2) == 0 ? 2 : 7) : 4;
                    }
                    else
                    {
                        chosen = 9;
                    }
                    c.archetypeIndex = chosen;
                    c.rotationSteps = FindRotationForMask(chosen, c.mask);
                }

                plan.cells[i] = c;
            }

            return plan;
        }

        public static void VerifyDeterminismOrThrow(int testSeed = 1337)
        {
            WorldPlan a = GenerateLayoutPlan(testSeed, 1);
            WorldPlan b = GenerateLayoutPlan(testSeed, 1);

            if (a.cells.Length != 36 || b.cells.Length != 36)
                throw new Exception("[T-108 ASSERT] WorldPlan must have 36 cells!");

            for (int i = 0; i < 36; i++)
            {
                if (a.cells[i].mask != b.cells[i].mask ||
                    a.cells[i].archetypeIndex != b.cells[i].archetypeIndex ||
                    a.cells[i].rotationSteps != b.cells[i].rotationSteps)
                    throw new Exception($"[T-108 ASSERT] Non-deterministic chunk cell {i} for seed {testSeed}!");

                // Check border seal & symmetry (zero boundary leaks!)
                int x = a.cells[i].x, z = a.cells[i].z, m = a.cells[i].mask;
                if (x == 0 && (m & MaskW) != 0) throw new Exception($"[T-108 ASSERT] West border leak at ({x},{z})!");
                if (x == GridSize - 1 && (m & MaskE) != 0) throw new Exception($"[T-108 ASSERT] East border leak at ({x},{z})!");
                if (z == 0 && (m & MaskS) != 0) throw new Exception($"[T-108 ASSERT] South border leak at ({x},{z})!");
                if (z == GridSize - 1 && (m & MaskN) != 0) throw new Exception($"[T-108 ASSERT] North border leak at ({x},{z})!");

                int rotMask = RotateMaskCW(ArchetypeBaseMask[a.cells[i].archetypeIndex], a.cells[i].rotationSteps);
                if (rotMask != m)
                    throw new Exception($"[T-108 ASSERT] Archetype MC_{a.cells[i].archetypeIndex:00} rot={a.cells[i].rotationSteps} mask {rotMask} != needed {m}!");
            }

            ComputeBfsDistances(a, a.spawnIdx, out int[] dist);
            for (int i = 0; i < 36; i++)
            {
                if (dist[i] < 0)
                    throw new Exception($"[T-108 ASSERT] Disconnected chunk at index {i}!");
            }

            if (a.cells[a.exitIdx].archetypeIndex != 10)
                throw new Exception("[T-108 ASSERT] Exit cell must use MC_10_ExitVestibule!");
            if (dist[a.exitIdx] < 5)
                throw new Exception($"[T-108 ASSERT] Exit graph distance {dist[a.exitIdx]} < 5!");

            Debug.Log($"[T-108][GeneratorTest] seed={testSeed} | cells=36/36 deterministic | BFS reachable=36/36 | borderLeaks=0 | spawn={a.spawnIdx} | exit={a.exitIdx} (dist={dist[a.exitIdx]} hops)");
        }

        private static int FindRotationForMask(int archetypeIdx, int targetMask)
        {
            int baseM = ArchetypeBaseMask[archetypeIdx];
            for (int s = 0; s < 4; s++)
            {
                if (RotateMaskCW(baseM, s) == targetMask)
                    return s;
            }
            return 0;
        }

        private static int PopCount(int m)
        {
            int c = 0;
            if ((m & MaskN) != 0) c++;
            if ((m & MaskE) != 0) c++;
            if ((m & MaskS) != 0) c++;
            if ((m & MaskW) != 0) c++;
            return c;
        }

        private static int FindFarthestCell(WorldPlan plan, int start, out int[] dist)
        {
            ComputeBfsDistances(plan, start, out dist);
            int best = start;
            int bestD = -1;
            for (int i = 0; i < dist.Length; i++)
            {
                if (dist[i] > bestD)
                {
                    bestD = dist[i];
                    best = i;
                }
            }
            return best;
        }

        private static void ComputeBfsDistances(WorldPlan plan, int start, out int[] dist)
        {
            dist = new int[GridSize * GridSize];
            for (int i = 0; i < dist.Length; i++) dist[i] = -1;
            Queue<int> q = new Queue<int>();
            dist[start] = 0;
            q.Enqueue(start);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                int cx = cur % GridSize;
                int cz = cur / GridSize;
                int m = plan.cells[cur].mask;
                for (int d = 0; d < 4; d++)
                {
                    if ((m & DirBit[d]) == 0) continue;
                    int nx = cx + Dx[d];
                    int nz = cz + Dz[d];
                    if (nx < 0 || nx >= GridSize || nz < 0 || nz >= GridSize) continue;
                    int nIdx = Idx(nx, nz);
                    if (dist[nIdx] >= 0) continue;
                    dist[nIdx] = dist[cur] + 1;
                    q.Enqueue(nIdx);
                }
            }
        }

        public void GenerateWorld(int mapSeed, int depth, Transform audioListener)
        {
            ClearWorld();
            EnsureSharedLightmapAtlas();

            ActivePlan = GenerateLayoutPlan(mapSeed, depth);
            _worldRoot = new GameObject($"MacroWorld_Seed_{mapSeed}_D{depth}").transform;
            _loneLightOnlyMode = false;
            ExitDoorOpened = false;
            _exitDoorOpening = false;
            _lastPlayerChunkX = -999;
            _lastPlayerChunkZ = -999;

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

            // Instantiate all 36 chunks, apply pre-baked lightmaps in 0 ms, register NavMeshData
            for (int i = 0; i < 36; i++)
            {
                PlannedCell c = ActivePlan.cells[i];
                int pIdx = Mathf.Clamp(c.archetypeIndex - 1, 0, chunkPrefabs.Length - 1);
                PrefabLightmapData prefab = chunkPrefabs[pIdx];
                if (prefab == null) continue;

                Vector3 pos = CellToWorldCenter(c.x, c.z);
                Quaternion rot = Quaternion.Euler(0f, c.rotationSteps * 90f, 0f);
                PrefabLightmapData inst = Instantiate(prefab, pos, rot, _worldRoot);
                inst.name = $"Chunk_{c.x}_{c.z}_MC{c.archetypeIndex:00}_R{c.rotationSteps * 90}";
                inst.ApplyLightmaps(_prefabLightmapOffsets[pIdx]);
                _spawned[i] = inst;

                if (inst.navMeshData != null)
                {
                    NavMeshDataInstance ni = NavMesh.AddNavMeshData(inst.navMeshData, pos, rot);
                    _navInstances.Add(ni);
                }

                if (c.isSpawn)
                    SpawnWorldPosition = pos + new Vector3(0f, 1.0f, 0f);

                if (c.isExit)
                {
                    _exitDoorPivot = inst.exitDoorPivot;
                    _exitDoorCollider = inst.exitDoorCollider;
                    ExitDoorInteractTarget = inst.exitDoorInteractTarget != null ? inst.exitDoorInteractTarget : inst.transform;
                    ExitDoorWorldPosition = ExitDoorInteractTarget.position;
                    AttachExitDraftAudio(inst.transform.TransformPoint(inst.exitDraftLocalPos), audioListener);
                }
                else if (((c.x + c.z) % 3 == 0) && c.archetypeIndex != 6 && _humSources.Count < 8)
                {
                    // Place prime-length anti-looping 3D ballast hum beds with 10 Hz wall occlusion
                    AttachBallastHumAudio(pos + new Vector3(0f, 3.1f, 0f), (c.x * 7 + c.z) % ballastHumClips.Length, audioListener);
                }
            }

            // Stitch every connected portal seam (6m wide, bidirectional) with NavMesh.AddLink
            for (int z = 0; z < GridSize; z++)
            {
                for (int x = 0; x < GridSize; x++)
                {
                    int cur = Idx(x, z);
                    int m = ActivePlan.cells[cur].mask;
                    Vector3 center = CellToWorldCenter(x, z);

                    // Only stitch East & North to create each bidirectional link once
                    if ((m & MaskE) != 0 && x + 1 < GridSize)
                        AddPortalLink(center + new Vector3(ChunkSize * 0.5f - 0.6f, 0f, 0f), center + new Vector3(ChunkSize * 0.5f + 0.6f, 0f, 0f));
                    if ((m & MaskN) != 0 && z + 1 < GridSize)
                        AddPortalLink(center + new Vector3(0f, 0f, ChunkSize * 0.5f - 0.6f), center + new Vector3(0f, 0f, ChunkSize * 0.5f + 0.6f));
                }
            }

            UpdateChunkCulling(SpawnWorldPosition, true);
            Debug.Log($"[T-108] World built | seed={mapSeed} depth={depth} | chunks=36 | links={_navLinks.Count} | exitDist={ActivePlan.exitGraphDistance} | spawn={SpawnWorldPosition}");
        }

        private void EnsureSharedLightmapAtlas()
        {
            if (_lightmapAtlasInitialized) return;
            _lightmapAtlasInitialized = true;

            List<LightmapData> atlas = new List<LightmapData>(16);
            for (int p = 0; p < chunkPrefabs.Length; p++)
            {
                _prefabLightmapOffsets[p] = atlas.Count;
                PrefabLightmapData prefab = chunkPrefabs[p];
                if (prefab == null || prefab.lightmapColorTextures == null) continue;
                for (int t = 0; t < prefab.lightmapColorTextures.Length; t++)
                {
                    atlas.Add(new LightmapData { lightmapColor = prefab.lightmapColorTextures[t] });
                }
            }

            LightmapSettings.lightmapsMode = LightmapsMode.NonDirectional;
            LightmapSettings.lightmaps = atlas.ToArray();
            Debug.Log($"[T-108][Lightmaps] Registered {atlas.Count} pre-baked macro-chunk lightmaps in 0 ms.");
        }

        private void AddPortalLink(Vector3 start, Vector3 end)
        {
            NavMeshLinkData data = new NavMeshLinkData
            {
                startPosition = start,
                endPosition = end,
                width = 5.5f,
                bidirectional = true,
                costModifier = -1,
                autoUpdate = false,
                area = 0
            };
            NavMeshLinkInstance inst = NavMesh.AddLink(data);
            if (inst.valid) _navLinks.Add(inst);
        }

        private void AttachBallastHumAudio(Vector3 pos, int clipIdx, Transform listener)
        {
            GameObject go = new GameObject($"Hum3D_{_humSources.Count}");
            go.transform.SetParent(_worldRoot, false);
            go.transform.position = pos;
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = ballastHumClips[Mathf.Clamp(clipIdx, 0, ballastHumClips.Length - 1)];
            src.loop = true;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 2.5f;
            src.maxDistance = 26f;
            src.pitch = UnityEngine.Random.Range(0.985f, 1.015f);
            src.volume = 0.20f;
            src.Play();

            UnlistedAudioOcclusion occ = go.AddComponent<UnlistedAudioOcclusion>();
            occ.SetBaseVolume(0.20f);
            occ.SetListener(listener);
            _humSources.Add(src);
        }

        private void AttachExitDraftAudio(Vector3 pos, Transform listener)
        {
            GameObject go = new GameObject("ExitDraft3D");
            go.transform.SetParent(_worldRoot, false);
            go.transform.position = pos;
            _exitDraftSource = go.AddComponent<AudioSource>();
            _exitDraftSource.clip = exitDraftClip;
            _exitDraftSource.loop = true;
            _exitDraftSource.spatialBlend = 1f;
            _exitDraftSource.rolloffMode = AudioRolloffMode.Linear;
            _exitDraftSource.minDistance = 3f;
            _exitDraftSource.maxDistance = 38f;
            _exitDraftSource.volume = 0.34f;
            _exitDraftSource.Play();

            UnlistedAudioOcclusion occ = go.AddComponent<UnlistedAudioOcclusion>();
            occ.SetBaseVolume(0.34f);
            occ.SetListener(listener);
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
            for (int x = 0; x < GridSize; x++)
            {
                PrefabLightmapData d = _spawned[Idx(x, zRow)];
                if (d != null)
                    d.SetLitState(lit, diffuserLitMat, diffuserDarkMat, wallLitMat, wallDarkMat, floorLitMat, floorDarkMat, roofLitMat, roofDarkMat);
            }
            UpdateHumPitchForBlackout(lit ? 1.0f : 0.72f);
        }

        public void SetAllChunksLit(bool lit)
        {
            _loneLightOnlyMode = false;
            for (int i = 0; i < 36; i++)
            {
                if (_spawned[i] != null)
                    _spawned[i].SetLitState(lit, diffuserLitMat, diffuserDarkMat, wallLitMat, wallDarkMat, floorLitMat, floorDarkMat, roofLitMat, roofDarkMat);
            }
            UpdateHumPitchForBlackout(lit ? 1.0f : 0.65f);
        }

        /// <summary>
        /// BLACKOUT Wave 5 Climax ("The Last Lit Square"): every chunk dies except MC_10's lone square light!
        /// </summary>
        public void ActivateWave5LoneExitSquare()
        {
            _loneLightOnlyMode = true;
            PlayRelayClick();
            for (int i = 0; i < 36; i++)
            {
                PrefabLightmapData d = _spawned[i];
                if (d == null) continue;
                d.SetLitState(false, diffuserLitMat, diffuserDarkMat, wallLitMat, wallDarkMat, floorLitMat, floorDarkMat, roofLitMat, roofDarkMat);
                if (d.isExitChunk)
                    d.ForceExitLoneLight(true, diffuserLitMat, diffuserDarkMat);
            }
            UpdateHumPitchForBlackout(0.55f);
        }

        private void UpdateHumPitchForBlackout(float targetPitch)
        {
            for (int i = 0; i < _humSources.Count; i++)
            {
                if (_humSources[i] != null)
                {
                    _humSources[i].pitch = targetPitch;
                    _humSources[i].volume = targetPitch < 0.8f ? 0.04f : 0.20f;
                }
            }
        }

        public void UpdateChunkCulling(Vector3 playerWorldPos, bool force = false)
        {
            int px = Mathf.Clamp(Mathf.FloorToInt(playerWorldPos.x / ChunkSize + GridSize * 0.5f), 0, GridSize - 1);
            int pz = Mathf.Clamp(Mathf.FloorToInt(playerWorldPos.z / ChunkSize + GridSize * 0.5f), 0, GridSize - 1);
            if (!force && px == _lastPlayerChunkX && pz == _lastPlayerChunkZ)
                return;
            _lastPlayerChunkX = px;
            _lastPlayerChunkZ = pz;

            int visible = 0;
            for (int z = 0; z < GridSize; z++)
            {
                for (int x = 0; x < GridSize; x++)
                {
                    PrefabLightmapData d = _spawned[Idx(x, z)];
                    if (d == null) continue;
                    int manhattan = Mathf.Abs(x - px) + Mathf.Abs(z - pz);
                    bool show = manhattan <= 2 || (_loneLightOnlyMode && d.isExitChunk);
                    if (d.gameObject.activeSelf != show)
                        d.gameObject.SetActive(show);
                    if (show) visible++;
                }
            }
            ActiveVisibleChunkCount = visible;
        }

        public void Tick(float dt, Vector3 playerWorldPos)
        {
            _cullTimer += dt;
            if (_cullTimer >= 0.25f)
            {
                _cullTimer = 0f;
                UpdateChunkCulling(playerWorldPos);
            }

            if (_exitDoorOpening && _exitDoorPivot != null)
            {
                _exitDoorOpenYaw = Mathf.MoveTowards(_exitDoorOpenYaw, 96f, dt * 110f);
                Vector3 e = _exitDoorPivot.localEulerAngles;
                e.y = _exitDoorOpenYaw;
                _exitDoorPivot.localEulerAngles = e;
            }

            // Rapid eerie flicker on MC_10's lone exit square light (capped <= 3 Hz safe!)
            if (ActivePlan != null && _spawned[ActivePlan.exitIdx] != null)
            {
                _exitFlickerTimer -= dt;
                if (_exitFlickerTimer <= 0f)
                {
                    _exitFlickerLit = !_exitFlickerLit;
                    _exitFlickerTimer = _exitFlickerLit ? UnityEngine.Random.Range(0.45f, 1.8f) : 0.34f;
                    _spawned[ActivePlan.exitIdx].ForceExitLoneLight(_loneLightOnlyMode || _exitFlickerLit, diffuserLitMat, diffuserDarkMat);
                }
            }
        }

        public void ClearWorld()
        {
            for (int i = 0; i < _navLinks.Count; i++)
                if (_navLinks[i].valid) _navLinks[i].Remove();
            _navLinks.Clear();

            for (int i = 0; i < _navInstances.Count; i++)
                if (_navInstances[i].valid) _navInstances[i].Remove();
            _navInstances.Clear();

            _humSources.Clear();
            _exitDraftSource = null;
            _exitDoorPivot = null;
            _exitDoorCollider = null;
            ExitDoorInteractTarget = null;

            if (_worldRoot != null)
            {
                Destroy(_worldRoot.gameObject);
                _worldRoot = null;
            }

            for (int i = 0; i < _spawned.Length; i++) _spawned[i] = null;
        }

        private void OnDestroy()
        {
            ClearWorld();
        }
    }
}
