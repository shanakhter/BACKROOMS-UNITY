using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Backrooms.Runtime.World;
using Debug = UnityEngine.Debug;
using Material = UnityEngine.Material;
using NavMeshBuilder = UnityEngine.AI.NavMeshBuilder;
using Object = UnityEngine.Object;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-108 Automated 24m x 24m Macro-Chunk Prefab Builder + Isolated Per-Chunk Lightmap & NavMesh Baker:
    /// - Builds all 10 monumental archetypes (MC_01..MC_10) strictly from real Liminality textures
    ///   and 1.20m x 1.20m 1:1 SQUARE flush ceiling diffusers.
    /// - Universal 6.0m centered outer portals (N/E/S/W) with world-space UV tiling -> ZERO seams on 90 deg rotation.
    /// - Bakes each chunk independently with exact T-107 settings (ambient=0, fog=OFF, shadowRadius=0.55,
    ///   maxBounces=2, indirectScale=0.85, albedoBoost=1.15, ao=0.35m, Compression=None, ATrous(1/2/1)).
    /// - Persists lightmap EXRs + PrefabLightmapData + standalone NavMeshData (Assets/NavMeshes/MC_xx.asset).
    /// </summary>
    public static class MacroChunkBuilder
    {
        public const float ChunkSize = 24.0f;
        public const float HalfChunk = 12.0f;
        public const float StdCeilingY = 4.65f;    // Verified 1:1 Liminality lvl0.1 ceiling height (4.626m-4.676m)
        public const float CofferCeilingY = 5.80f; // Monumental grand hall coffered bay height
        public const float WallThick = 0.60f;
        public const float PortalHalfWidth = 3.0f; // 6.0m universal portal width
        public const float DiffuserSize = 1.20f;   // Strict 1:1 square

        public const string PrefabsDir = "Assets/Prefabs/MacroChunks";
        public const string NavMeshDir = "Assets/NavMeshes";
        public const string GenRoot = "Assets/Generated/MacroChunks";
        public const string GenMeshesDir = GenRoot + "/Meshes";
        public const string GenMatsDir = GenRoot + "/Materials";
        public const string GenLmDir = GenRoot + "/Lightmaps";
        public const string LightingAssetPath = GenRoot + "/MacroChunk_LightingSettings.lighting";

        public struct ChunkMaterialSet
        {
            public Material WallLit;
            public Material WallDark;
            public Material CarpetLit;
            public Material CarpetDark;
            public Material RoofLit;
            public Material RoofDark;
            public Material Concrete;
            public Material DoorWood;
            public Material DiffuserLit;
            public Material DiffuserDark;
        }

        public struct BakeSummary
        {
            public PrefabLightmapData[] Prefabs;
            public ChunkMaterialSet Materials;
            public int TotalLightmaps;
            public int TotalNavMeshTris;
            public int TotalDiffusers;
            public float MaxDiffuserAspectDelta;
            public float TotalBakeSeconds;
        }

        private sealed class BuiltRefs
        {
            public List<Renderer> Diffusers;
            public List<Renderer> Walls;
            public List<Renderer> Floors;
            public List<Renderer> Roofs;
            public List<Light> BakedLights;
            public List<Vector3> HumPositions;
            public Transform ExitDoorPivot;
            public Collider ExitDoorCollider;
            public Transform ExitDoorTarget;
            public Renderer ExitLoneDiffuser;
            public int DiffuserCount;
            public float MaxDelta;
        }

        public static readonly string[] ChunkIds =
        {
            "MC_01_GrandPillarHall",
            "MC_02_WideGallery_NS",
            "MC_03_SplitMezzanineHall",
            "MC_04_CornerAtrium_NE",
            "MC_05_OffsetPartitions_4Way",
            "MC_06_DarkVoidCrossing",
            "MC_07_DoubleArchBay_NS",
            "MC_08_TIntersection_Grand",
            "MC_09_DeadEndAlcove_N",
            "MC_10_ExitVestibule_N"
        };

        public static PrefabLightmapData[] LoadSavedChunkPrefabs()
        {
            PrefabLightmapData[] arr = new PrefabLightmapData[ChunkIds.Length];
            for (int i = 0; i < ChunkIds.Length; i++)
            {
                string prefabPath = $"{PrefabsDir}/{ChunkIds[i]}.prefab";
                GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                PrefabLightmapData pld = go != null ? go.GetComponent<PrefabLightmapData>() : null;
                if (pld == null)
                    throw new Exception($"[T-108] LoadSavedChunkPrefabs failed at {prefabPath} (go={go != null})!");
                arr[i] = pld;
            }
            return arr;
        }

        public static ChunkMaterialSet LoadSavedMaterialSet()
        {
            return new ChunkMaterialSet
            {
                WallLit = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Wall_Lit.mat"),
                WallDark = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Wall_Dark.mat"),
                CarpetLit = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Carpet_Lit.mat"),
                CarpetDark = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Carpet_Dark.mat"),
                RoofLit = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Roof_Lit.mat"),
                RoofDark = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Roof_Dark.mat"),
                Concrete = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Concrete.mat"),
                DoorWood = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Door.mat"),
                DiffuserLit = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Diffuser_Lit.mat"),
                DiffuserDark = AssetDatabase.LoadAssetAtPath<Material>($"{GenMatsDir}/M_MC_Diffuser_Dark.mat")
            };
        }

        public static BakeSummary BuildAll10ChunksAndNavMeshes()
        {
            Directory.CreateDirectory(PrefabsDir);
            Directory.CreateDirectory(NavMeshDir);
            Directory.CreateDirectory(GenMeshesDir);
            Directory.CreateDirectory(GenMatsDir);
            Directory.CreateDirectory(GenLmDir);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            ChunkMaterialSet mats = BuildSharedMaterials();
            LightingSettings ls = CreateChunkLightingSettings();

            string[] ids = ChunkIds;

            int[] masks = { 15, 5, 11, 3, 15, 15, 5, 11, 1, 1 };

            BakeSummary summary = new BakeSummary
            {
                Prefabs = new PrefabLightmapData[10],
                Materials = mats
            };

            Stopwatch totalSw = Stopwatch.StartNew();

            for (int i = 0; i < 10; i++)
            {
                int archIdx = i + 1;
                string id = ids[i];
                int mask = masks[i];

                Scene stage = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                ApplyLiminalityRenderSettings();

                GameObject root = new GameObject(id);
                BuiltRefs refs = new BuiltRefs
                {
                    Diffusers = new List<Renderer>(),
                    Walls = new List<Renderer>(),
                    Floors = new List<Renderer>(),
                    Roofs = new List<Renderer>(),
                    BakedLights = new List<Light>(),
                    HumPositions = new List<Vector3>()
                };

                bool hasCoffer = (archIdx == 1 || archIdx == 3);
                BuildChunkShell(root.transform, id, mask, hasCoffer, archIdx == 10, mats, refs);
                BuildArchetypeInterior(archIdx, root.transform, id, mats, refs);

                // Persist staging scene so Unity writes lightmap EXRs cleanly into a chunk folder
                string stageScenePath = $"{GenRoot}/_stage_{id}.unity";
                EditorSceneManager.SaveScene(stage, stageScenePath);
                AssetDatabase.SaveAssets();

                Lightmapping.lightingSettings = ls;
                Lightmapping.giWorkflowMode = Lightmapping.GIWorkflowMode.OnDemand;
                Lightmapping.Clear();
                Lightmapping.Bake();

                // Copy baked color lightmaps to permanent assets (Uncompressed Lightmap!)
                LightmapData[] bakedLms = LightmapSettings.lightmaps;
                List<Texture2D> savedTexList = new List<Texture2D>();
                if (bakedLms != null)
                {
                    for (int l = 0; l < bakedLms.Length; l++)
                    {
                        Texture2D srcTex = bakedLms[l].lightmapColor;
                        if (srcTex == null) continue;
                        string srcPath = AssetDatabase.GetAssetPath(srcTex);
                        string dstPath = $"{GenLmDir}/{id}_LM_{l}.exr";
                        if (File.Exists(dstPath)) AssetDatabase.DeleteAsset(dstPath);
                        if (!string.IsNullOrEmpty(srcPath) && File.Exists(srcPath))
                        {
                            AssetDatabase.CopyAsset(srcPath, dstPath);
                            AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceSynchronousImport);
                            TextureImporter ti = AssetImporter.GetAtPath(dstPath) as TextureImporter;
                            if (ti != null)
                            {
                                ti.textureType = TextureImporterType.Lightmap;
                                ti.textureCompression = TextureImporterCompression.Uncompressed;
                                ti.mipmapEnabled = false;
                                ti.SaveAndReimport();
                            }
                            Texture2D permTex = AssetDatabase.LoadAssetAtPath<Texture2D>(dstPath);
                            if (permTex != null) savedTexList.Add(permTex);
                        }
                    }
                }

                // Record every GI static renderer's exact lightmapIndex & scaleOffset
                List<PrefabLightmapData.RendererLightmapEntry> lmEntries = new List<PrefabLightmapData.RendererLightmapEntry>();
                foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.lightmapIndex >= 0 && mr.lightmapIndex < savedTexList.Count)
                    {
                        lmEntries.Add(new PrefabLightmapData.RendererLightmapEntry
                        {
                            renderer = mr,
                            localTexIndex = mr.lightmapIndex,
                            lightmapScaleOffset = mr.lightmapScaleOffset
                        });
                    }
                }

                // Destroy temporary baked Light objects so runtime prefabs hold ZERO dynamic lights!
                for (int l = 0; l < refs.BakedLights.Count; l++)
                {
                    if (refs.BakedLights[l] != null)
                        Object.DestroyImmediate(refs.BakedLights[l].gameObject);
                }

                // Bake standalone per-chunk NavMeshData directly from chunk physics colliders
                Physics.SyncTransforms();
                NavMeshData navData = BakeStandaloneChunkNavMesh(id, out int navTris);

                PrefabLightmapData pld = root.AddComponent<PrefabLightmapData>();
                pld.archetypeIndex = archIdx;
                pld.chunkId = id;
                pld.openMask = mask;
                pld.isExitChunk = (archIdx == 10);
                pld.lightmapColorTextures = savedTexList.ToArray();
                pld.rendererEntries = lmEntries.ToArray();
                pld.navMeshData = navData;
                pld.ceilingDiffusers = refs.Diffusers.ToArray();
                pld.litWallRenderers = refs.Walls.ToArray();
                pld.litFloorRenderers = refs.Floors.ToArray();
                pld.litRoofRenderers = refs.Roofs.ToArray();
                pld.humLocalPositions = refs.HumPositions.ToArray();
                pld.exitDoorPivot = refs.ExitDoorPivot;
                pld.exitDoorCollider = refs.ExitDoorCollider;
                pld.exitDoorInteractTarget = refs.ExitDoorTarget;
                pld.exitLoneDiffuser = refs.ExitLoneDiffuser;

                string prefabPath = $"{PrefabsDir}/{id}.prefab";
                GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool saveOk);
                if (!saveOk || savedPrefab == null)
                    throw new Exception($"[T-108] SaveAsPrefabAsset failed for {prefabPath} (saveOk={saveOk})!");
                PrefabLightmapData savedPld = savedPrefab.GetComponent<PrefabLightmapData>();
                if (savedPld == null)
                    throw new Exception($"[T-108] Saved prefab {prefabPath} missing PrefabLightmapData component!");
                summary.Prefabs[i] = savedPld;
                summary.TotalLightmaps += savedTexList.Count;
                summary.TotalNavMeshTris += navTris;
                summary.TotalDiffusers += refs.DiffuserCount;
                if (refs.MaxDelta > summary.MaxDiffuserAspectDelta)
                    summary.MaxDiffuserAspectDelta = refs.MaxDelta;

                // Clean up temporary staging scene + its baked subfolder to keep repo tiny!
                AssetDatabase.DeleteAsset(stageScenePath);
                string stageFolder = $"{GenRoot}/_stage_{id}";
                if (AssetDatabase.IsValidFolder(stageFolder))
                    AssetDatabase.DeleteAsset(stageFolder);

                Debug.Log($"[T-108][Chunk] {id} | mask={mask} | LM={savedTexList.Count} | diffusers={refs.DiffuserCount} | navTris={navTris} | entries={lmEntries.Count} | exitDoor={(refs.ExitDoorPivot != null)}");
            }

            totalSw.Stop();
            summary.TotalBakeSeconds = (float)totalSw.Elapsed.TotalSeconds;
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // Reload all 10 saved prefab assets cleanly from disk so post-refresh references are guaranteed valid
            for (int i = 0; i < 10; i++)
            {
                string prefabPath = $"{PrefabsDir}/{ids[i]}.prefab";
                GameObject diskGo = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                PrefabLightmapData diskPld = diskGo != null ? diskGo.GetComponent<PrefabLightmapData>() : null;
                if (diskPld == null)
                    throw new Exception($"[T-108] Post-refresh LoadAssetAtPath failed for {prefabPath} (diskGo={diskGo != null})!");
                summary.Prefabs[i] = diskPld;
            }

            Debug.Log($"[T-108][ChunkBakeComplete] chunks=10 | totalLM={summary.TotalLightmaps} | totalDiffusers={summary.TotalDiffusers} | maxAspectDelta={summary.MaxDiffuserAspectDelta:F4} | totalNavTris={summary.TotalNavMeshTris} | elapsed={summary.TotalBakeSeconds:F1}s");
            return summary;
        }

        private static void BuildChunkShell(Transform parent, string id, int mask, bool cofferBay, bool concreteInner, ChunkMaterialSet mats, BuiltRefs refs)
        {
            Material wallMat = concreteInner ? mats.Concrete : mats.WallLit;
            Material floorMat = concreteInner ? mats.Concrete : mats.CarpetLit;

            // Floor slab: Y = [-0.25 .. 0.00]
            AddStaticBox(parent, $"{id}_Floor", new Vector3(0f, -0.125f, 0f), new Vector3(ChunkSize, 0.25f, ChunkSize),
                floorMat, 3.6f, 3.6f, concreteInner ? null : refs.Floors, true);

            // Ceiling (standard 3.4m or coffered 4.5m central bay!)
            if (!cofferBay)
            {
                AddStaticBox(parent, $"{id}_Ceil", new Vector3(0f, StdCeilingY + 0.125f, 0f), new Vector3(ChunkSize, 0.25f, ChunkSize),
                    mats.RoofLit, 2.4f, 2.4f, refs.Roofs, true);
            }
            else
            {
                // 4 outer ceiling strips leaving a monumental 14m x 14m raised 4.5m bay at center!
                float bandW = (ChunkSize - 14f) * 0.5f; // 5m
                float midOff = 14f * 0.5f + bandW * 0.5f; // 9.5m
                AddStaticBox(parent, $"{id}_CeilN", new Vector3(0f, StdCeilingY + 0.125f, midOff), new Vector3(ChunkSize, 0.25f, bandW), mats.RoofLit, 2.4f, 2.4f, refs.Roofs, true);
                AddStaticBox(parent, $"{id}_CeilS", new Vector3(0f, StdCeilingY + 0.125f, -midOff), new Vector3(ChunkSize, 0.25f, bandW), mats.RoofLit, 2.4f, 2.4f, refs.Roofs, true);
                AddStaticBox(parent, $"{id}_CeilE", new Vector3(midOff, StdCeilingY + 0.125f, 0f), new Vector3(bandW, 0.25f, 14f), mats.RoofLit, 2.4f, 2.4f, refs.Roofs, true);
                AddStaticBox(parent, $"{id}_CeilW", new Vector3(-midOff, StdCeilingY + 0.125f, 0f), new Vector3(bandW, 0.25f, 14f), mats.RoofLit, 2.4f, 2.4f, refs.Roofs, true);
                // Raised coffer ceiling cap at Y = 4.5m
                AddStaticBox(parent, $"{id}_CofferCap", new Vector3(0f, CofferCeilingY + 0.125f, 0f), new Vector3(14.6f, 0.25f, 14.6f), mats.RoofLit, 2.4f, 2.4f, refs.Roofs, true);
                // 4 coffer fascia walls (Y = 3.4 .. 4.5)
                float cofferH = CofferCeilingY - StdCeilingY;
                float cofferMidY = StdCeilingY + cofferH * 0.5f;
                AddStaticBox(parent, $"{id}_CofferWallN", new Vector3(0f, cofferMidY, 7.15f), new Vector3(14.6f, cofferH, 0.30f), wallMat, 3.0f, StdCeilingY, concreteInner ? null : refs.Walls, false);
                AddStaticBox(parent, $"{id}_CofferWallS", new Vector3(0f, cofferMidY, -7.15f), new Vector3(14.6f, cofferH, 0.30f), wallMat, 3.0f, StdCeilingY, concreteInner ? null : refs.Walls, false);
                AddStaticBox(parent, $"{id}_CofferWallE", new Vector3(7.15f, cofferMidY, 0f), new Vector3(0.30f, cofferH, 14.0f), wallMat, 3.0f, StdCeilingY, concreteInner ? null : refs.Walls, false);
                AddStaticBox(parent, $"{id}_CofferWallW", new Vector3(-7.15f, cofferMidY, 0f), new Vector3(0.30f, cofferH, 14.0f), wallMat, 3.0f, StdCeilingY, concreteInner ? null : refs.Walls, false);
            }

            // Perimeter walls along N (+Z), E (+X), S (-Z), W (-X) with universal centered 6.0m portals!
            BuildEdgeWall(parent, $"{id}_EdgeN", (mask & 1) != 0, true, HalfChunk - WallThick * 0.5f, wallMat, concreteInner ? null : refs.Walls);
            BuildEdgeWall(parent, $"{id}_EdgeS", (mask & 4) != 0, true, -(HalfChunk - WallThick * 0.5f), wallMat, concreteInner ? null : refs.Walls);
            BuildEdgeWall(parent, $"{id}_EdgeE", (mask & 2) != 0, false, HalfChunk - WallThick * 0.5f, wallMat, concreteInner ? null : refs.Walls);
            BuildEdgeWall(parent, $"{id}_EdgeW", (mask & 8) != 0, false, -(HalfChunk - WallThick * 0.5f), wallMat, concreteInner ? null : refs.Walls);
        }

        private static void BuildEdgeWall(Transform parent, string name, bool openPortal, bool alongX, float offset, Material mat, List<Renderer> wallTrack)
        {
            float cy = StdCeilingY * 0.5f;
            if (!openPortal)
            {
                Vector3 pos = alongX ? new Vector3(0f, cy, offset) : new Vector3(offset, cy, 0f);
                Vector3 size = alongX ? new Vector3(ChunkSize, StdCeilingY, WallThick) : new Vector3(WallThick, StdCeilingY, ChunkSize);
                AddStaticBox(parent, name, pos, size, mat, 3.0f, StdCeilingY, wallTrack, true);
            }
            else
            {
                // Two 9.0m wing walls leaving a universal centered 6.0m open portal ([-3..+3])
                float segLen = HalfChunk - PortalHalfWidth; // 9.0m
                float segOff = PortalHalfWidth + segLen * 0.5f; // 7.5m
                Vector3 pA = alongX ? new Vector3(-segOff, cy, offset) : new Vector3(offset, cy, -segOff);
                Vector3 pB = alongX ? new Vector3(segOff, cy, offset) : new Vector3(offset, cy, segOff);
                Vector3 sz = alongX ? new Vector3(segLen, StdCeilingY, WallThick) : new Vector3(WallThick, StdCeilingY, segLen);
                AddStaticBox(parent, name + "_A", pA, sz, mat, 3.0f, StdCeilingY, wallTrack, true);
                AddStaticBox(parent, name + "_B", pB, sz, mat, 3.0f, StdCeilingY, wallTrack, true);
            }
        }

        private static void BuildArchetypeInterior(int archIdx, Transform parent, string id, ChunkMaterialSet mats, BuiltRefs refs)
        {
            Color warmCol = new Color(0.980f, 0.961f, 0.878f, 1f); // #FAF5E0

            switch (archIdx)
            {
                case 1: // MC_01_GrandPillarHall (4-way, 5.8m coffered bay, asymmetric 2x2m pillars, 5 evenly lit square panels)
                    AddPillar(parent, $"{id}_P1", -5.2f, -4.4f, 2.0f, CofferCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_P2", 5.0f, -5.0f, 2.0f, CofferCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_P3", -4.6f, 5.1f, 2.0f, CofferCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_P4", 5.3f, 4.2f, 2.0f, CofferCeilingY, mats.WallLit, refs.Walls);
                    AddSquareFixture(parent, $"{id}_L1", 0f, CofferCeilingY, 0f, warmCol, 1.48f, 17.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L2", 0f, StdCeilingY, 8.8f, warmCol, 1.32f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L3", 0f, StdCeilingY, -8.8f, warmCol, 1.32f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L4", 8.8f, StdCeilingY, 0f, warmCol, 1.32f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L5", -8.8f, StdCeilingY, 0f, warmCol, 1.32f, 15.0f, mats, refs);
                    break;

                case 2: // MC_02_WideGallery_NS (9m gallery flanked by shadowed alcove pillars)
                    AddPillar(parent, $"{id}_W1", -6.0f, -5.5f, 1.4f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_W2", -6.0f, 5.5f, 1.4f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_E1", 6.0f, -5.5f, 1.4f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_E2", 6.0f, 5.5f, 1.4f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddSquareFixture(parent, $"{id}_L1", 0f, StdCeilingY, -7.2f, warmCol, 1.35f, 15.5f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L2", 0f, StdCeilingY, 0f, warmCol, 1.42f, 16.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L3", 0f, StdCeilingY, 7.2f, warmCol, 1.35f, 15.5f, mats, refs);
                    break;

                case 3: // MC_03_SplitMezzanineHall (3-way N/E/W, 5.8m coffered bay + full-height divider)
                    AddStaticBox(parent, $"{id}_LowDivider", new Vector3(0f, StdCeilingY * 0.5f, -4.5f), new Vector3(8.5f, StdCeilingY, 0.7f), mats.WallLit, 3.0f, StdCeilingY, refs.Walls, true);
                    AddPillar(parent, $"{id}_P1", -5.2f, 4.5f, 1.8f, CofferCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_P2", 5.2f, 4.5f, 1.8f, CofferCeilingY, mats.WallLit, refs.Walls);
                    AddSquareFixture(parent, $"{id}_L1", 0f, CofferCeilingY, 1.5f, warmCol, 1.48f, 17.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L2", 8.2f, StdCeilingY, 0f, warmCol, 1.32f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L3", -8.2f, StdCeilingY, 0f, warmCol, 1.32f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L4", 0f, StdCeilingY, 8.8f, warmCol, 1.30f, 15.0f, mats, refs);
                    break;

                case 4: // MC_04_CornerAtrium_NE (open diagonal sightline + huge corner void pillar)
                    AddPillar(parent, $"{id}_PCenter", -3.2f, -3.2f, 2.2f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddSquareFixture(parent, $"{id}_L1", 2.2f, StdCeilingY, 2.2f, warmCol, 1.40f, 16.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L2", -6.5f, StdCeilingY, 6.5f, warmCol, 1.30f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L3", 6.5f, StdCeilingY, -6.5f, warmCol, 1.28f, 14.5f, mats, refs);
                    break;

                case 5: // MC_05_OffsetPartitions_4Way (sprawling office partitions with 6-8m lanes)
                    AddStaticBox(parent, $"{id}_PartA", new Vector3(-4.8f, StdCeilingY * 0.5f, -1.8f), new Vector3(0.55f, StdCeilingY, 7.2f), mats.WallLit, 3.0f, StdCeilingY, refs.Walls, true);
                    AddStaticBox(parent, $"{id}_PartB", new Vector3(4.8f, StdCeilingY * 0.5f, 2.0f), new Vector3(0.55f, StdCeilingY, 7.2f), mats.WallLit, 3.0f, StdCeilingY, refs.Walls, true);
                    AddSquareFixture(parent, $"{id}_L1", 0f, StdCeilingY, 0f, warmCol, 1.38f, 15.5f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L2", -7.8f, StdCeilingY, 6.8f, warmCol, 1.30f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L3", 7.8f, StdCeilingY, -6.8f, warmCol, 1.30f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L4", 0f, StdCeilingY, 8.8f, warmCol, 1.28f, 14.5f, mats, refs);
                    break;

                case 6: // MC_06_DarkVoidCrossing (4-way, ONLY 1 lit square panel -> massive true #000000 void!)
                    AddPillar(parent, $"{id}_PV1", -6.5f, -6.5f, 1.6f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_PV2", 6.5f, 6.5f, 1.6f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddSquareFixture(parent, $"{id}_L1", 0f, StdCeilingY, 0f, warmCol, 1.24f, 14.0f, mats, refs);
                    break;

                case 7: // MC_07_DoubleArchBay_NS (twin deep 6m wide interior archways)
                    AddStaticBox(parent, $"{id}_Arch1L", new Vector3(-7.6f, StdCeilingY * 0.5f, -4.0f), new Vector3(8.2f, StdCeilingY, 0.7f), mats.WallLit, 3.0f, StdCeilingY, refs.Walls, true);
                    AddStaticBox(parent, $"{id}_Arch1R", new Vector3(7.6f, StdCeilingY * 0.5f, -4.0f), new Vector3(8.2f, StdCeilingY, 0.7f), mats.WallLit, 3.0f, StdCeilingY, refs.Walls, true);
                    AddStaticBox(parent, $"{id}_Arch2L", new Vector3(-7.6f, StdCeilingY * 0.5f, 4.0f), new Vector3(8.2f, StdCeilingY, 0.7f), mats.WallLit, 3.0f, StdCeilingY, refs.Walls, true);
                    AddStaticBox(parent, $"{id}_Arch2R", new Vector3(7.6f, StdCeilingY * 0.5f, 4.0f), new Vector3(8.2f, StdCeilingY, 0.7f), mats.WallLit, 3.0f, StdCeilingY, refs.Walls, true);
                    AddSquareFixture(parent, $"{id}_L1", 0f, StdCeilingY, -7.8f, warmCol, 1.36f, 15.5f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L2", 0f, StdCeilingY, 0f, warmCol, 1.32f, 15.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L3", 0f, StdCeilingY, 7.8f, warmCol, 1.36f, 15.5f, mats, refs);
                    break;

                case 8: // MC_08_TIntersection_Grand (long 24m cross-axis sightline N/E/W)
                    AddStaticBox(parent, $"{id}_BackBaffle", new Vector3(0f, StdCeilingY * 0.5f, -8.8f), new Vector3(7.5f, StdCeilingY, 0.6f), mats.WallLit, 3.0f, StdCeilingY, refs.Walls, true);
                    AddSquareFixture(parent, $"{id}_L1", -7.8f, StdCeilingY, 0f, warmCol, 1.34f, 15.5f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L2", 0f, StdCeilingY, 2.0f, warmCol, 1.40f, 16.0f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L3", 7.8f, StdCeilingY, 0f, warmCol, 1.34f, 15.5f, mats, refs);
                    AddSquareFixture(parent, $"{id}_L4", 0f, StdCeilingY, 8.8f, warmCol, 1.30f, 15.0f, mats, refs);
                    break;

                case 9: // MC_09_DeadEndAlcove_N (1-way cap, dark back ambush pocket)
                    AddPillar(parent, $"{id}_PL", -5.0f, 1.0f, 1.6f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddPillar(parent, $"{id}_PR", 5.0f, 1.0f, 1.6f, StdCeilingY, mats.WallLit, refs.Walls);
                    AddSquareFixture(parent, $"{id}_L1", 0f, StdCeilingY, 6.2f, warmCol, 1.28f, 14.5f, mats, refs);
                    break;

                case 10: // MC_10_ExitVestibule_N (real Old_white_wooden_door + ONE lone controllable 1.20x1.20m square light!)
                    // Concrete frame framing the exit doorway along z = -8.5 up to 4.65m
                    AddStaticBox(parent, $"{id}_FrameL", new Vector3(-6.2f, StdCeilingY * 0.5f, -8.5f), new Vector3(11.0f, StdCeilingY, 0.55f), mats.Concrete, 3.0f, StdCeilingY, null, true);
                    AddStaticBox(parent, $"{id}_FrameR", new Vector3(6.2f, StdCeilingY * 0.5f, -8.5f), new Vector3(11.0f, StdCeilingY, 0.55f), mats.Concrete, 3.0f, StdCeilingY, null, true);
                    float hdrH = StdCeilingY - 2.38f;
                    AddStaticBox(parent, $"{id}_Header", new Vector3(0f, 2.38f + hdrH * 0.5f, -8.5f), new Vector3(1.60f, hdrH, 0.55f), mats.Concrete, 3.0f, StdCeilingY, null, true);

                    // Real Old_white_wooden_door leaf on hinge pivot
                    GameObject pivot = new GameObject("ExitDoorPivot");
                    pivot.transform.SetParent(parent, false);
                    pivot.transform.localPosition = new Vector3(-0.68f, 0f, -8.45f);
                    Mesh leafMesh = GetOrCreateBoxMesh($"{id}_ExitLeafMesh", 1.36f, 2.38f, 0.12f, 1.36f, 2.38f);
                    GameObject leaf = new GameObject("OldWhiteWoodenDoor");
                    leaf.transform.SetParent(pivot.transform, false);
                    leaf.transform.localPosition = new Vector3(0.68f, 1.19f, 0f);
                    leaf.AddComponent<MeshFilter>().sharedMesh = leafMesh;
                    MeshRenderer leafMr = leaf.AddComponent<MeshRenderer>();
                    leafMr.sharedMaterial = mats.DoorWood;
                    leafMr.shadowCastingMode = ShadowCastingMode.On;
                    BoxCollider leafCol = leaf.AddComponent<BoxCollider>();
                    leaf.tag = "Untagged";

                    refs.ExitDoorPivot = pivot.transform;
                    refs.ExitDoorCollider = leafCol;
                    refs.ExitDoorTarget = leaf.transform;

                    // Exactly ONE lone 1.20 x 1.20m controllable square ceiling light directly over the door!
                    Renderer lone = AddSquareFixture(parent, $"{id}_ExitLoneLight", 0f, StdCeilingY, -6.4f, warmCol, 1.20f, 12.0f, mats, refs);
                    refs.ExitLoneDiffuser = lone;
                    break;
            }
        }

        private static void AddPillar(Transform parent, string name, float x, float z, float size, float height, Material mat, List<Renderer> track)
        {
            AddStaticBox(parent, name, new Vector3(x, height * 0.5f, z), new Vector3(size, height, size), mat, 3.0f, StdCeilingY, track, true);
        }

        private static Renderer AddSquareFixture(Transform parent, string name, float x, float ceilY, float z, Color color, float intensity, float range, ChunkMaterialSet mats, BuiltRefs refs)
        {
            // Strictly 1.20m x 1.20m 1:1 SQUARE flush downward-facing quad (normal = -Y, ShadowCastingMode.Off, no ContributeGI!)
            Mesh quad = GetOrCreateDownwardSquareQuad(DiffuserSize);
            GameObject qGo = new GameObject(name + "_Diffuser");
            qGo.transform.SetParent(parent, false);
            qGo.transform.localPosition = new Vector3(x, ceilY - 0.006f, z);
            qGo.AddComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer mr = qGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mats.DiffuserLit;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            refs.Diffusers.Add(mr);
            refs.HumPositions.Add(new Vector3(x, ceilY - 0.25f, z));
            refs.DiffuserCount++;
            float actualDelta = Mathf.Abs(mr.bounds.size.x - mr.bounds.size.z);
            if (actualDelta > refs.MaxDelta) refs.MaxDelta = actualDelta;

            GameObject lGo = new GameObject(name + "_BakedPoint");
            lGo.transform.SetParent(parent, false);
            lGo.transform.localPosition = new Vector3(x, ceilY - 0.16f, z);
            Light lt = lGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.lightmapBakeType = LightmapBakeType.Baked;
            lt.color = color;
            lt.intensity = intensity;
            lt.range = range;
            lt.bounceIntensity = 1.0f;
            lt.shadows = LightShadows.Soft;
            lt.shadowRadius = 0.55f;
            refs.BakedLights.Add(lt);

            return mr;
        }

        private static void AddStaticBox(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, float tileU, float tileV, List<Renderer> track, bool addCollider)
        {
            Mesh mesh = GetOrCreateBoxMesh($"Box_{size.x:F2}_{size.y:F2}_{size.z:F2}_{tileU:F1}_{tileV:F1}", size.x, size.y, size.z, tileU, tileV);
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = false;
            mr.receiveGI = ReceiveGI.Lightmaps;
            if (addCollider) go.AddComponent<BoxCollider>();
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI | StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            if (track != null) track.Add(mr);
        }

        private static NavMeshData BakeStandaloneChunkNavMesh(string id, out int triCount)
        {
            triCount = 0;
            Vector3 size = new Vector3(ChunkSize + 0.4f, 6.0f, ChunkSize + 0.4f);
            Bounds bounds = new Bounds(new Vector3(0f, 1.5f, 0f), size);

            List<NavMeshBuildMarkup> markups = new List<NavMeshBuildMarkup>();
            List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(bounds, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);

            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.45f;
            settings.agentHeight = 2.10f;
            settings.agentSlope = 45f;
            settings.agentClimb = 0.35f;

            NavMeshData data = NavMeshBuilder.BuildNavMeshData(settings, sources, new Bounds(Vector3.zero, size), new Vector3(0f, 1.5f, 0f), Quaternion.identity);
            if (data == null)
            {
                Debug.LogError($"[T-108][NavMesh] Failed to bake {id}!");
                return null;
            }

            string path = $"{NavMeshDir}/{id}.asset";
            if (AssetDatabase.LoadAssetAtPath<NavMeshData>(path) != null)
                AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(data, path);

            NavMeshDataInstance tmp = NavMesh.AddNavMeshData(data);
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            triCount = tri.indices != null ? tri.indices.Length / 3 : 0;
            tmp.Remove();
            return data;
        }

        private static void ApplyLiminalityRenderSettings()
        {
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientIntensity = 0f;
            RenderSettings.ambientSkyColor = Color.black;
            RenderSettings.ambientEquatorColor = Color.black;
            RenderSettings.ambientGroundColor = Color.black;
            RenderSettings.ambientLight = Color.black;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = 0f;
            RenderSettings.customReflectionTexture = null;
            RenderSettings.subtractiveShadowColor = Color.black;
            RenderSettings.skybox = null;
        }

        private static LightingSettings CreateChunkLightingSettings()
        {
            LightingSettings ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingAssetPath);
            if (ls == null)
            {
                ls = new LightingSettings { name = "MacroChunk_LightingSettings" };
                AssetDatabase.CreateAsset(ls, LightingAssetPath);
            }
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU;
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            ls.lightmapResolution = 10f;
            ls.lightmapMaxSize = 1024;
            ls.lightmapPadding = 4;
            ls.lightmapCompression = LightmapCompression.None;
            ls.ao = true;
            ls.aoMaxDistance = 0.35f;
            ls.aoExponentDirect = 0.35f;
            ls.aoExponentIndirect = 0.75f;
            ls.maxBounces = 2;
            ls.albedoBoost = 1.15f;
            ls.directSampleCount = 32;
            ls.indirectSampleCount = 128;
            ls.environmentSampleCount = 16;
            ls.indirectScale = 0.85f;
            ls.filteringMode = LightingSettings.FilterMode.Advanced;
            ls.filterTypeDirect = LightingSettings.FilterType.ATrous;
            ls.filterTypeIndirect = LightingSettings.FilterType.ATrous;
            ls.filterTypeAO = LightingSettings.FilterType.ATrous;
            ls.filteringAtrousPositionSigmaDirect = 1.0f;
            ls.filteringAtrousPositionSigmaIndirect = 2.0f;
            ls.filteringAtrousPositionSigmaAO = 1.0f;
            ls.denoiserTypeDirect = LightingSettings.DenoiserType.None;
            ls.denoiserTypeIndirect = LightingSettings.DenoiserType.None;
            ls.denoiserTypeAO = LightingSettings.DenoiserType.None;
            EditorUtility.SetDirty(ls);
            return ls;
        }

        private static ChunkMaterialSet BuildSharedMaterials()
        {
            Shader simpleLit = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? simpleLit;

            Texture2D wallTex = LoadTex("WallTexture_LVL0.png");
            Texture2D wallNm = LoadTex("WallTexture_NM_0.png");
            Texture2D carpetTex = LoadTex("backrooms_ground.png");
            Texture2D carpetNm = LoadTex("CarpetTexture_NM.png");
            Texture2D roofTex = LoadTex("RoofTexture.png");
            Texture2D roofNm = LoadTex("RoofTexture_MN.png");
            Texture2D concTex = LoadTex("enduit_004.png");
            Texture2D doorTex = LoadTex("Old_white_wooden_doort_BaseColor.png");
            Texture2D doorNm = LoadTex("Old_white_wooden_door_Normal.png");

            ChunkMaterialSet s = new ChunkMaterialSet
            {
                WallLit = MakeLit("M_MC_Wall_Lit", simpleLit, wallTex, wallNm, new Color(0.98f, 0.97f, 0.94f), 0.12f, 0.40f),
                WallDark = MakeLit("M_MC_Wall_Dark", simpleLit, wallTex, wallNm, new Color(0.06f, 0.06f, 0.05f), 0.12f, 0.40f),
                CarpetLit = MakeLit("M_MC_Carpet_Lit", simpleLit, carpetTex, carpetNm, new Color(0.96f, 0.95f, 0.92f), 0.10f, 0.35f),
                CarpetDark = MakeLit("M_MC_Carpet_Dark", simpleLit, carpetTex, carpetNm, new Color(0.05f, 0.05f, 0.04f), 0.10f, 0.35f),
                RoofLit = MakeLit("M_MC_Roof_Lit", simpleLit, roofTex, roofNm, new Color(0.96f, 0.96f, 0.97f), 0.10f, 0.35f),
                RoofDark = MakeLit("M_MC_Roof_Dark", simpleLit, roofTex, roofNm, new Color(0.05f, 0.05f, 0.05f), 0.10f, 0.35f),
                Concrete = MakeLit("M_MC_Concrete", simpleLit, concTex, null, new Color(0.84f, 0.84f, 0.82f), 0.10f, 0f),
                DoorWood = MakeLit("M_MC_Door", simpleLit, doorTex, doorNm, new Color(0.92f, 0.90f, 0.86f), 0.18f, 0.40f),
                DiffuserLit = MakeUnlit("M_MC_Diffuser_Lit", unlit, new Color(0.980f, 0.961f, 0.878f, 1f)),
                DiffuserDark = MakeUnlit("M_MC_Diffuser_Dark", unlit, new Color(0.08f, 0.08f, 0.07f, 1f))
            };
            AssetDatabase.SaveAssets();
            return s;
        }

        private static Texture2D LoadTex(string name)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/LiminalityPort/Textures/{name}");
        }

        private static Material MakeLit(string name, Shader sh, Texture2D albedo, Texture2D normal, Color tint, float smooth, float bump)
        {
            string path = $"{GenMatsDir}/{name}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) m = new Material(sh);
            else m.shader = sh;
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", smooth);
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
            if (AssetDatabase.GetAssetPath(m) == "") AssetDatabase.CreateAsset(m, path);
            else EditorUtility.SetDirty(m);
            return m;
        }

        private static Material MakeUnlit(string name, Shader sh, Color color)
        {
            string path = $"{GenMatsDir}/{name}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) m = new Material(sh);
            else m.shader = sh;
            m.SetColor("_BaseColor", color);
            m.enableInstancing = false;
            if (AssetDatabase.GetAssetPath(m) == "") AssetDatabase.CreateAsset(m, path);
            else EditorUtility.SetDirty(m);
            return m;
        }

        private static Mesh GetOrCreateDownwardSquareQuad(float side)
        {
            string path = $"{GenMeshesDir}/Msh_SquareDiffuser_{side:F2}.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null) return existing;

            float h = side * 0.5f;
            Mesh m = new Mesh
            {
                name = $"SquareDiffuser_{side:F2}",
                vertices = new[] { new Vector3(-h, 0f, -h), new Vector3(h, 0f, -h), new Vector3(h, 0f, h), new Vector3(-h, 0f, h) },
                normals = new[] { Vector3.down, Vector3.down, Vector3.down, Vector3.down },
                uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
                // Outward LH winding for -Y normal: cross(p1-p0, p2-p0) == (0, -1, 0)
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static Mesh GetOrCreateBoxMesh(string key, float sx, float sy, float sz, float tileU, float tileV)
        {
            string safe = key.Replace(".", "_").Replace(" ", "_");
            string path = $"{GenMeshesDir}/{safe}.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null && existing.uv2 != null && existing.uv2.Length > 0)
                return existing;

            float hx = sx * 0.5f, hy = sy * 0.5f, hz = sz * 0.5f;
            float ux = sx / Mathf.Max(0.1f, tileU);
            float uy = sy / Mathf.Max(0.1f, tileV);
            float uz = sz / Mathf.Max(0.1f, tileU);

            Vector3[] v =
            {
                // +Z
                new(-hx,-hy,hz), new(hx,-hy,hz), new(hx,hy,hz), new(-hx,hy,hz),
                // -Z
                new(hx,-hy,-hz), new(-hx,-hy,-hz), new(-hx,hy,-hz), new(hx,hy,-hz),
                // +X
                new(hx,-hy,hz), new(hx,-hy,-hz), new(hx,hy,-hz), new(hx,hy,hz),
                // -X
                new(-hx,-hy,-hz), new(-hx,-hy,hz), new(-hx,hy,hz), new(-hx,hy,-hz),
                // +Y
                new(-hx,hy,hz), new(hx,hy,hz), new(hx,hy,-hz), new(-hx,hy,-hz),
                // -Y
                new(-hx,-hy,-hz), new(hx,-hy,-hz), new(hx,-hy,hz), new(-hx,-hy,hz)
            };
            Vector2[] uv =
            {
                new(0,0),new(ux,0),new(ux,uy),new(0,uy),
                new(0,0),new(ux,0),new(ux,uy),new(0,uy),
                new(0,0),new(uz,0),new(uz,uy),new(0,uy),
                new(0,0),new(uz,0),new(uz,uy),new(0,uy),
                new(0,0),new(ux,0),new(ux,uz),new(0,uz),
                new(0,0),new(ux,0),new(ux,uz),new(0,uz)
            };
            int[] tris = new int[36];
            for (int f = 0; f < 6; f++)
            {
                int o = f * 4, t = f * 6;
                // Verified Unity LH outward winding: cross(p1-p0, p2-p0) == outward normal
                tris[t + 0] = o + 0; tris[t + 1] = o + 1; tris[t + 2] = o + 2;
                tris[t + 3] = o + 0; tris[t + 4] = o + 2; tris[t + 5] = o + 3;
            }

            Mesh m = new Mesh { name = safe, vertices = v, uv = uv, triangles = tris };
            m.RecalculateNormals();
            m.RecalculateBounds();
            Unwrapping.GenerateSecondaryUVSet(m);
            if (AssetDatabase.GetAssetPath(m) == "") AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
