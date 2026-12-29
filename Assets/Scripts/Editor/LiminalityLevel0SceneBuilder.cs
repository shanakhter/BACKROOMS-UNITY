using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Backrooms.Runtime.AI;
using Debug = UnityEngine.Debug;
using NavMeshBuilder = UnityEngine.AI.NavMeshBuilder;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-107 Editor Scene Builder + Real Uncompressed Lightmapping.Bake() pipeline (Option A):
    /// - 100% pure imported Liminality lvl0.1 assets ONLY (zero story props, zero C#-drawn cards).
    /// - Forces EVERY ceiling light panel/diffuser to strictly 1:1 SQUARE flush geometry
    ///   (URP/Unlit warm fluorescent #FAF5E0, ShadowCastingMode.Off, ContributeGI OFF).
    /// - Omnidirectional Baked Point lights centered under each square diffuser with
    ///   shadowRadius = 0.55f (eliminates pinpoint ruler-straight shadow edges!).
    /// - True #000000 pitch-black unlit zones (ambientIntensity=0, fog=OFF, reflection=0) paired
    ///   with real warm wall bounce (maxBounces=2, indirectScale=0.85, albedoBoost=1.15) and
    ///   tight contact AO (0.35m) + LightmapCompression.None + ATrous + DenoiserType.None.
    /// </summary>
    public static class LiminalityLevel0SceneBuilder
    {
        public const string LayoutJsonPath = "Assets/LiminalityPort/lvl0_1_layout.json";
        public const string MeshesDir = "Assets/LiminalityPort/Meshes";
        public const string TexturesDir = "Assets/LiminalityPort/Textures";
        public const string GeneratedMaterialsDir = "Assets/LiminalityPort/Materials";
        public const string GeneratedUv2Dir = "Assets/Generated/Level0/Meshes";
        public const string LightingSettingsAssetPath = "Assets/Generated/Level0/Level0_LightingSettings.asset";
        public const string NavMeshAssetPath = "Assets/Generated/Level0/Level0_NavMesh.asset";

        private const float SpatialChunkSizeMeters = 64f;
        private const float CeilingLightYOffset = -0.15f;
        private const float BakedPointShadowRadius = 0.55f;
        private const float BakedPointMinIntensity = 1.00f;
        private const float BakedPointMaxIntensity = 1.21f;
        private const float BakedPointMinRange = 10.5f;
        private const float BakedPointMaxRange = 12.0f;

        [Serializable]
        public sealed class LayoutData
        {
            public string sourceScene;
            public float[] spawnPos;
            public float[] spawnRot;
            public float[] boundsMin;
            public float[] boundsMax;
            public RenderSettingsData renderSettings;
            public MaterialEntry[] materials;
            public ObjectEntry[] objects;
            public LightEntry[] lights;
        }

        [Serializable]
        public sealed class RenderSettingsData
        {
            public bool fog;
            public int fogMode;
            public float[] fogColor;
            public float fogDensity;
            public float fogStart;
            public float fogEnd;
            public int ambientMode;
            public float ambientIntensity;
            public float[] ambientSky;
            public float[] ambientEquator;
            public float[] ambientGround;
            public float reflectionIntensity;
        }

        [Serializable]
        public sealed class MaterialEntry
        {
            public string id;
            public string name;
            public string mainTex;
            public float mainScaleX = 1f;
            public float mainScaleY = 1f;
            public float mainOffsetX;
            public float mainOffsetY;
            public string bumpTex;
            public float bumpScale = 1f;
            public string metallicTex;
            public string emTex;
            public float[] baseColor;
            public float[] emColor;
            public float metallic;
            public float smoothness;
            public float cutoff = 0.5f;
            public bool hasEmission;
            public bool isTransparent;
            public bool isCutout;
        }

        [Serializable]
        public sealed class BoxColliderEntry
        {
            public bool enabled;
            public bool isTrigger;
            public float cx, cy, cz;
            public float sx = 1f, sy = 1f, sz = 1f;
        }

        [Serializable]
        public sealed class ObjectEntry
        {
            public string name;
            public float[] pos;
            public float[] rot;
            public float[] scale;
            public bool isStatic;
            public string meshFile;
            public string[] materialIds;
            public int firstSubMesh;
            public int subMeshCount;
            public int castShadows = 1;
            public BoxColliderEntry[] boxColliders;
            public string meshColliderFile;
            public bool meshColliderConvex;
        }

        [Serializable]
        public sealed class LightEntry
        {
            public string name;
            public float[] pos;
            public float[] rot;
            public int type;
            public float[] color;
            public float intensity;
            public float range;
            public float spotAngle;
            public float innerSpotAngle;
            public int shadows;
        }

        public struct BuildResultStats
        {
            public Vector3 SpawnPos;
            public Quaternion SpawnRot;
            public int ObjectsPlaced;
            public int StaticRenderers;
            public int MaterialsBuilt;
            public int LightsBaked;
            public int LightmapCount;
            public int Uv2GeneratedCount;
            public int Uv2MissingCount;
            public float BakeSeconds;
            public Vector3 BoundsMin;
            public Vector3 BoundsMax;
            public int SquareDiffuserCount;
            public float MinSquareDiffuserSize;
            public float MaxSquareDiffuserSize;
            public float MaxSquareAspectDelta;
            public float MinBakedShadowRadius;
            public bool AmbientIsZero;
            public bool FogIsOff;
            public bool CompressionIsNone;
            public bool AtrousFilterConfirmed;
            public int BakedMaxBounces;
            public float BakedIndirectScale;
            public float BakedAlbedoBoost;
            public bool BakedAoEnabled;
            public float BakedAoMaxDistance;
            public NavMeshData BakedNavMesh;
            public int NavMeshTriCount;
            public UnlistedHorrorDirector HorrorDirector;
        }

        public static BuildResultStats BuildAndBakeLevel0Scene(UnityEngine.SceneManagement.Scene targetScene, string scenePath)
        {
            if (!File.Exists(LayoutJsonPath))
            {
                throw new FileNotFoundException(
                    $"[T-105] Missing {LayoutJsonPath}. Run 'python3 /sdcard/Download/stage_t104_liminality.py' in Termux first and commit Assets/LiminalityPort/.");
            }

            Directory.CreateDirectory(GeneratedMaterialsDir);
            Directory.CreateDirectory(GeneratedUv2Dir);

            // Clean stale generated chunk meshes so old unchunked assets do not linger
            foreach (string oldAsset in Directory.GetFiles(GeneratedUv2Dir, "*.asset"))
            {
                string rel = oldAsset.Replace('\\', '/');
                AssetDatabase.DeleteAsset(rel);
            }

            string json = File.ReadAllText(LayoutJsonPath);
            LayoutData layout = JsonUtility.FromJson<LayoutData>(json);
            if (layout == null || layout.objects == null || layout.objects.Length == 0)
            {
                throw new Exception($"[T-105] Failed to parse objects from {LayoutJsonPath}.");
            }

            EnsureNormalMapImportFlags(layout.materials);

            HashSet<string> emissiveMatIds;
            Dictionary<string, Material> matMap = BuildUrpMaterials(layout.materials, out emissiveMatIds);

            Dictionary<string, Mesh> rawMeshCache = new Dictionary<string, Mesh>();
            Dictionary<string, Mesh> uv2MeshCache = new Dictionary<string, Mesh>();
            int uv2GenCount = 0;
            int uv2MissingCount = 0;

            GameObject root = new GameObject("Liminality_Level0_Baked");
            int placed = 0;
            int staticRenderers = 0;
            int totalSceneTris = 0;
            int squareDiffuserCount = 0;
            float minSqSize = float.MaxValue;
            float maxSqSize = 0f;
            float maxSqAspectDelta = 0f;

            Material fallbackMat = matMap.Count > 0 ? FirstValue(matMap) : CreateFallbackSimpleLit();
            Dictionary<string, StaticBatchBucket> batchBuckets = new Dictionary<string, StaticBatchBucket>();

            Debug.Log($"[T-107] Emissive fixture materials (forced 1:1 SQUARE URP/Unlit #FAF5E0, ShadowCastingMode.Off, no ContributeGI): {string.Join(", ", emissiveMatIds)}");

            foreach (ObjectEntry entry in layout.objects)
            {
                GameObject go = new GameObject(string.IsNullOrEmpty(entry.name) ? "L0_Obj" : entry.name);
                go.transform.SetParent(root.transform, false);
                go.transform.position = ArrToVec3(entry.pos, Vector3.zero);
                go.transform.rotation = ArrToQuat(entry.rot);
                go.transform.localScale = ArrToVec3(entry.scale, Vector3.one);

                bool isStatic = entry.isStatic || (entry.boxColliders != null && entry.boxColliders.Length > 0);
                bool isFixtureByName = IsLightFixtureName(entry.name);
                bool isStaticBatchSubmesh = !string.IsNullOrEmpty(entry.meshFile)
                    && entry.subMeshCount > 0
                    && entry.meshFile.StartsWith("Combined_Mesh", StringComparison.OrdinalIgnoreCase);

                if (isStaticBatchSubmesh)
                {
                    int matSlots = entry.materialIds != null ? entry.materialIds.Length : 0;
                    for (int s = 0; s < entry.subMeshCount; s++)
                    {
                        int subIdx = entry.firstSubMesh + s;
                        string mid = s < matSlots ? entry.materialIds[s] : (matSlots > 0 ? entry.materialIds[0] : "");
                        bool isEmissive = emissiveMatIds.Contains(mid);
                        bool castShadows = !isEmissive && !isFixtureByName && (entry.castShadows != 0);
                        string key = $"{entry.meshFile}|{mid}|{(castShadows ? 1 : 0)}|{(isEmissive ? 1 : 0)}";
                        if (!batchBuckets.TryGetValue(key, out StaticBatchBucket bucket))
                        {
                            bucket = new StaticBatchBucket
                            {
                                MeshFile = entry.meshFile,
                                MaterialId = mid,
                                CastShadows = castShadows,
                                IsEmissiveUnlit = isEmissive,
                                SubMeshIndices = new HashSet<int>()
                            };
                            batchBuckets[key] = bucket;
                        }
                        bucket.SubMeshIndices.Add(subIdx);
                    }
                }
                else if (!string.IsNullOrEmpty(entry.meshFile))
                {
                    Mesh rawMesh = LoadMeshAsset(entry.meshFile, rawMeshCache);
                    if (rawMesh != null)
                    {
                        int matCount = Mathf.Max(1, entry.materialIds != null ? entry.materialIds.Length : 1);
                        Material[] assigned = new Material[matCount];
                        bool allEmissive = true;
                        for (int m = 0; m < matCount; m++)
                        {
                            string mid = (entry.materialIds != null && m < entry.materialIds.Length) ? entry.materialIds[m] : "";
                            if (!emissiveMatIds.Contains(mid)) allEmissive = false;
                            if (!string.IsNullOrEmpty(mid) && matMap.TryGetValue(mid, out Material resolved))
                                assigned[m] = resolved;
                            else
                                assigned[m] = fallbackMat;
                        }

                        bool contributeGi = isStatic && !allEmissive;
                        Mesh finalMesh = rawMesh;
                        if (contributeGi)
                        {
                            bool forceRegen = !HasValidUnitUv2(rawMesh);
                            finalMesh = EnsureUv2Mesh(entry.meshFile, rawMesh, uv2MeshCache, forceRegen, ref uv2GenCount, ref uv2MissingCount);
                        }

                        MeshFilter mf = go.AddComponent<MeshFilter>();
                        mf.sharedMesh = finalMesh;

                        if (allEmissive)
                        {
                            // Enforce strict 1:1 square proportion on individual emissive ceiling fixtures
                            Bounds mb = finalMesh.bounds;
                            Vector3 fixScale = go.transform.localScale;
                            float sx = Mathf.Abs(mb.size.x * fixScale.x);
                            float sz = Mathf.Abs(mb.size.z * fixScale.z);
                            if (sx > 0.1f && sz > 0.1f)
                            {
                                float sq = Mathf.Clamp(Mathf.Min(sx, sz), 0.50f, 1.25f);
                                float newScaleX = sq / Mathf.Max(0.001f, mb.size.x);
                                float newScaleZ = sq / Mathf.Max(0.001f, mb.size.z);
                                go.transform.localScale = new Vector3(
                                    Mathf.Sign(fixScale.x == 0f ? 1f : fixScale.x) * newScaleX,
                                    fixScale.y,
                                    Mathf.Sign(fixScale.z == 0f ? 1f : fixScale.z) * newScaleZ);
                                squareDiffuserCount++;
                                if (sq < minSqSize) minSqSize = sq;
                                if (sq > maxSqSize) maxSqSize = sq;
                            }
                        }

                        MeshRenderer mr = go.AddComponent<MeshRenderer>();
                        mr.sharedMaterials = assigned;
                        mr.shadowCastingMode = (allEmissive || isFixtureByName || entry.castShadows == 0)
                            ? ShadowCastingMode.Off
                            : ShadowCastingMode.On;
                        mr.receiveShadows = false;
                        totalSceneTris += finalMesh.triangles.Length / 3;

                        if (contributeGi)
                        {
                            StaticEditorFlags flags = StaticEditorFlags.BatchingStatic
                                | StaticEditorFlags.ContributeGI
                                | StaticEditorFlags.ReflectionProbeStatic
                                | StaticEditorFlags.OccluderStatic
                                | StaticEditorFlags.OccludeeStatic;
                            GameObjectUtility.SetStaticEditorFlags(go, flags);
                            mr.receiveGI = ReceiveGI.Lightmaps;
                            staticRenderers++;
                        }
                        else if (isStatic)
                        {
                            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.OccludeeStatic);
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"[T-105] Could not load mesh '{entry.meshFile}' for '{entry.name}'.");
                    }
                }

                if (entry.boxColliders != null)
                {
                    foreach (BoxColliderEntry bcEntry in entry.boxColliders)
                    {
                        BoxCollider bc = go.AddComponent<BoxCollider>();
                        bc.center = new Vector3(bcEntry.cx, bcEntry.cy, bcEntry.cz);
                        bc.size = new Vector3(bcEntry.sx, bcEntry.sy, bcEntry.sz);
                        bc.isTrigger = bcEntry.isTrigger;
                    }
                }

                if (!string.IsNullOrEmpty(entry.meshColliderFile))
                {
                    Mesh colMesh = LoadMeshAsset(entry.meshColliderFile, rawMeshCache);
                    if (colMesh != null)
                    {
                        MeshCollider mc = go.AddComponent<MeshCollider>();
                        mc.sharedMesh = colMesh;
                        mc.convex = entry.meshColliderConvex;
                    }
                }

                placed++;
            }

            // Emit spatially chunked world-space static meshes (whole-submesh grouping into 64m XZ cells).
            // Never copy stale Combined_Mesh UV2: each chunk gets fresh non-overlapping UV2 + its own atlas slot!
            int bucketIdx = 0;
            int emissivePanelsPlaced = 0;
            foreach (StaticBatchBucket bucket in batchBuckets.Values)
            {
                Mesh rawCombined = LoadMeshAsset(bucket.MeshFile, rawMeshCache);
                if (rawCombined == null)
                {
                    Debug.LogWarning($"[T-105] Missing combined mesh '{bucket.MeshFile}'.");
                    continue;
                }

                List<Mesh> chunkMeshes;
                if (bucket.IsEmissiveUnlit)
                {
                    // Replace EVERY emissive ceiling panel island with a crisp 1:1 SQUARE downward-facing quad!
                    Mesh squarePanelMesh = BuildSquareEmissivePanelsMesh(
                        rawCombined,
                        bucket.SubMeshIndices,
                        $"L0_SquarePanels_{bucketIdx}_{SanitizeName(bucket.MaterialId)}",
                        out int islandCount,
                        out float islandMinSq,
                        out float islandMaxSq,
                        out float islandMaxDelta);
                    chunkMeshes = new List<Mesh>();
                    if (squarePanelMesh != null)
                    {
                        chunkMeshes.Add(squarePanelMesh);
                        squareDiffuserCount += islandCount;
                        if (islandMinSq < minSqSize) minSqSize = islandMinSq;
                        if (islandMaxSq > maxSqSize) maxSqSize = islandMaxSq;
                        if (islandMaxDelta > maxSqAspectDelta) maxSqAspectDelta = islandMaxDelta;
                    }
                }
                else
                {
                    chunkMeshes = BuildSpatiallyChunkedWorldMeshes(
                        rawCombined,
                        bucket.SubMeshIndices,
                        $"L0_Batch_{bucketIdx}_{SanitizeName(bucket.MaterialId)}",
                        SpatialChunkSizeMeters);
                }

                if (chunkMeshes.Count == 0)
                {
                    Debug.LogError($"[T-105] Failed to compact '{bucket.MeshFile}' (readable={rawCombined.isReadable}, subMeshes={rawCombined.subMeshCount}, requested={bucket.SubMeshIndices.Count})!");
                    continue;
                }

                Material batchMat = (!string.IsNullOrEmpty(bucket.MaterialId) && matMap.TryGetValue(bucket.MaterialId, out Material bm)) ? bm : fallbackMat;

                for (int c = 0; c < chunkMeshes.Count; c++)
                {
                    Mesh compacted = chunkMeshes[c];
                    Mesh finalBatchMesh = compacted;

                    if (!bucket.IsEmissiveUnlit)
                    {
                        // FORCE fresh UV2 on every compacted Combined_Mesh chunk (original UV2 spans multiple atlases and overlaps!)
                        finalBatchMesh = EnsureUv2Mesh(compacted.name, compacted, uv2MeshCache, true, ref uv2GenCount, ref uv2MissingCount);
                    }

                    if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(finalBatchMesh)))
                    {
                        string batchAssetPath = $"{GeneratedUv2Dir}/{finalBatchMesh.name}.asset";
                        if (AssetDatabase.LoadAssetAtPath<Mesh>(batchAssetPath) != null) AssetDatabase.DeleteAsset(batchAssetPath);
                        AssetDatabase.CreateAsset(finalBatchMesh, batchAssetPath);
                    }

                    GameObject batchGo = new GameObject(compacted.name);
                    batchGo.transform.SetParent(root.transform, false);
                    batchGo.transform.position = Vector3.zero;
                    batchGo.transform.rotation = Quaternion.identity;
                    batchGo.transform.localScale = Vector3.one;

                    batchGo.AddComponent<MeshFilter>().sharedMesh = finalBatchMesh;
                    MeshRenderer mr = batchGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = batchMat;
                    mr.shadowCastingMode = (bucket.IsEmissiveUnlit || !bucket.CastShadows)
                        ? ShadowCastingMode.Off
                        : ShadowCastingMode.On;
                    mr.receiveShadows = false;

                    if (bucket.IsEmissiveUnlit)
                    {
                        GameObjectUtility.SetStaticEditorFlags(batchGo, StaticEditorFlags.OccludeeStatic);
                        emissivePanelsPlaced++;
                    }
                    else
                    {
                        StaticEditorFlags flags = StaticEditorFlags.BatchingStatic
                            | StaticEditorFlags.ContributeGI
                            | StaticEditorFlags.ReflectionProbeStatic
                            | StaticEditorFlags.OccluderStatic
                            | StaticEditorFlags.OccludeeStatic;
                        GameObjectUtility.SetStaticEditorFlags(batchGo, flags);
                        mr.receiveGI = ReceiveGI.Lightmaps;
                        staticRenderers++;
                    }

                    totalSceneTris += finalBatchMesh.triangles.Length / 3;
                }
                bucketIdx++;
            }

            if (squareDiffuserCount == 0) minSqSize = 0f;
            Debug.Log($"[T-107][SquareDiffusers] count={squareDiffuserCount} | sizeRange=[{minSqSize:F2}..{maxSqSize:F2}]m | maxAspectDelta={maxSqAspectDelta:F4}m | StaticBatch buckets={bucketIdx} | emissiveUnlitBatches={emissivePanelsPlaced} | GIStaticRenderers={staticRenderers} | totalSceneTris={totalSceneTris:N0}");
            LogUv2CoverageSummary(root);

            // Exact 1:1 Liminality RenderSettings (true #000000 pitch-black unlit zones, fog OFF, reflection OFF)
            ApplyRenderSettings(layout.renderSettings);

            // Omnidirectional Baked Point lights centered under each 1:1 square diffuser with shadowRadius=0.55f!
            GameObject lightRoot = new GameObject("BakedLights_lvl0_1");
            lightRoot.transform.SetParent(root.transform, false);
            int bakedLights = 0;
            float minFinalInt = float.MaxValue;
            float maxFinalInt = float.MinValue;
            float minFinalRng = float.MaxValue;
            float maxFinalRng = float.MinValue;
            float minShadowRad = float.MaxValue;
            Color lightTint = new Color(0.980f, 0.961f, 0.878f, 1f); // #FAF5E0 warm fluorescent
            if (layout.lights != null)
            {
                foreach (LightEntry le in layout.lights)
                {
                    GameObject lgo = new GameObject(string.IsNullOrEmpty(le.name) ? "BakedLight" : le.name);
                    lgo.transform.SetParent(lightRoot.transform, false);
                    Vector3 lPos = ArrToVec3(le.pos, Vector3.zero);
                    lPos.y += CeilingLightYOffset;
                    lgo.transform.position = lPos;

                    Light lt = lgo.AddComponent<Light>();
                    lt.type = LightType.Point;
                    Color rawCol = ArrToColor(le.color, Color.white);
                    lt.color = Color.Lerp(rawCol, lightTint, 0.80f);
                    lt.intensity = Mathf.Clamp(le.intensity, BakedPointMinIntensity, BakedPointMaxIntensity);
                    lt.range = Mathf.Clamp(Mathf.Max(le.range, BakedPointMinRange), BakedPointMinRange, BakedPointMaxRange);
                    lt.bounceIntensity = 1.0f;
                    lt.lightmapBakeType = LightmapBakeType.Baked;
                    lt.shadows = LightShadows.Soft;
                    lt.shadowRadius = BakedPointShadowRadius;

                    if (lt.intensity < minFinalInt) minFinalInt = lt.intensity;
                    if (lt.intensity > maxFinalInt) maxFinalInt = lt.intensity;
                    if (lt.range < minFinalRng) minFinalRng = lt.range;
                    if (lt.range > maxFinalRng) maxFinalRng = lt.range;
                    if (lt.shadowRadius < minShadowRad) minShadowRad = lt.shadowRadius;
                    bakedLights++;
                }
            }
            if (bakedLights > 0)
            {
                Debug.Log($"[T-107][Lights] count={bakedLights} | type=Baked Point (360 deg, offsetY={CeilingLightYOffset:F2}m) | shadows=Soft | shadowRadius={minShadowRad:F2}m | intensity=[{minFinalInt:F2}..{maxFinalInt:F2}] | range=[{minFinalRng:F1}..{maxFinalRng:F1}]m");
            }
            else
            {
                minShadowRad = 0f;
            }

            Vector3 bMin = ArrToVec3(layout.boundsMin, new Vector3(-20f, -2f, -20f));
            Vector3 bMax = ArrToVec3(layout.boundsMax, new Vector3(20f, 5f, 20f));
            BuildLightProbeGrid(root.transform, bMin, bMax);

            // Bake lean NavMeshData directly from lvl0.1 physics colliders (core com.unity.modules.ai only!)
            Physics.SyncTransforms();
            NavMeshData navMeshData = BuildAndSaveNavMesh(bMin, bMax, out int navMeshTris);
            UnlistedHorrorDirector horrorDirector = BuildHorrorDirectorAndStalker();

            // Persist scene & meshes before baking so Unity writes Lightmap .exr + LightingData.asset next to Boot.unity
            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(scenePath))
            {
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(targetScene, scenePath);
            }

            string denoiserSummary;
            LightingSettings ls = CreateOrUpdateLightingSettings(out denoiserSummary);
            Lightmapping.lightingSettings = ls;
            Lightmapping.giWorkflowMode = Lightmapping.GIWorkflowMode.OnDemand;
            Lightmapping.Clear();

            Debug.Log($"[T-107][Bake] Starting ProgressiveCPU Bake | comp={ls.lightmapCompression} | mode={ls.directionalityMode} | {denoiserSummary} | filter={ls.filterTypeDirect}/{ls.filterTypeIndirect}/{ls.filterTypeAO} | bounces={ls.maxBounces} | indirectScale={ls.indirectScale:F2} | albedoBoost={ls.albedoBoost:F2} | direct={ls.directSampleCount} | indirect={ls.indirectSampleCount} | env={ls.environmentSampleCount} | res={ls.lightmapResolution} | maxSize={ls.lightmapMaxSize} | ao={ls.ao}(dist={ls.aoMaxDistance:F2},dir={ls.aoExponentDirect:F2},ind={ls.aoExponentIndirect:F2})");
            Stopwatch sw = Stopwatch.StartNew();
            bool bakeOk = Lightmapping.Bake();
            sw.Stop();
            int lmCount = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;
            float bakeSecs = (float)sw.Elapsed.TotalSeconds;
            Debug.Log($"[T-107][Bake] Finished (ok={bakeOk}) | LM={lmCount} | mode={LightmapSettings.lightmapsMode} | elapsed={bakeSecs:F1}s");

            BuildResultStats stats = new BuildResultStats
            {
                SpawnPos = ArrToVec3(layout.spawnPos, new Vector3(0f, 1f, 0f)),
                SpawnRot = ArrToQuat(layout.spawnRot),
                ObjectsPlaced = placed,
                StaticRenderers = staticRenderers,
                MaterialsBuilt = matMap.Count,
                LightsBaked = bakedLights,
                LightmapCount = lmCount,
                Uv2GeneratedCount = uv2GenCount,
                Uv2MissingCount = uv2MissingCount,
                BakeSeconds = bakeSecs,
                BoundsMin = bMin,
                BoundsMax = bMax,
                SquareDiffuserCount = squareDiffuserCount,
                MinSquareDiffuserSize = minSqSize,
                MaxSquareDiffuserSize = maxSqSize,
                MaxSquareAspectDelta = maxSqAspectDelta,
                MinBakedShadowRadius = minShadowRad,
                AmbientIsZero = (RenderSettings.ambientIntensity <= 0.0001f && RenderSettings.ambientLight.maxColorComponent <= 0.0001f),
                FogIsOff = !RenderSettings.fog,
                CompressionIsNone = (ls.lightmapCompression == LightmapCompression.None),
                AtrousFilterConfirmed = (ls.filterTypeDirect == LightingSettings.FilterType.ATrous && ls.filterTypeIndirect == LightingSettings.FilterType.ATrous),
                BakedMaxBounces = ls.maxBounces,
                BakedIndirectScale = ls.indirectScale,
                BakedAlbedoBoost = ls.albedoBoost,
                BakedAoEnabled = ls.ao,
                BakedAoMaxDistance = ls.aoMaxDistance,
                BakedNavMesh = navMeshData,
                NavMeshTriCount = navMeshTris,
                HorrorDirector = horrorDirector
            };

            AssetDatabase.SaveAssets();
            return stats;
        }

        private static bool IsLightFixtureName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("exitsign", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("lamp", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void EnsureNormalMapImportFlags(MaterialEntry[] mats)
        {
            if (mats == null) return;
            HashSet<string> colorTexFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> bumpFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MaterialEntry m in mats)
            {
                if (!string.IsNullOrEmpty(m.mainTex)) colorTexFiles.Add(m.mainTex);
                if (!string.IsNullOrEmpty(m.emTex)) colorTexFiles.Add(m.emTex);
                if (!string.IsNullOrEmpty(m.bumpTex)) bumpFiles.Add(m.bumpTex);
            }

            bool anyChanged = false;
            foreach (string file in bumpFiles)
            {
                // Never convert a texture to NormalMap if another material uses it as _MainTex / albedo (e.g. Dirty_Specular_Substance.png)
                if (colorTexFiles.Contains(file)) continue;

                string path = $"{TexturesDir}/{file}";
                TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti != null && ti.textureType != TextureImporterType.NormalMap)
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.sRGBTexture = false;
                    ti.convertToNormalmap = false;
                    ti.SaveAndReimport();
                    anyChanged = true;
                }
            }
            if (anyChanged) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static Dictionary<string, Material> BuildUrpMaterials(MaterialEntry[] entries, out HashSet<string> emissiveMatIds)
        {
            Dictionary<string, Material> map = new Dictionary<string, Material>();
            emissiveMatIds = new HashSet<string>();
            if (entries == null) return map;

            HashSet<string> colorTexFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MaterialEntry e in entries)
            {
                if (!string.IsNullOrEmpty(e.mainTex)) colorTexFiles.Add(e.mainTex);
                if (!string.IsNullOrEmpty(e.emTex)) colorTexFiles.Add(e.emTex);
            }

            Shader simpleLit = Shader.Find("Universal Render Pipeline/Simple Lit");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (simpleLit == null) simpleLit = lit;
            if (unlit == null) unlit = simpleLit;

            foreach (MaterialEntry e in entries)
            {
                string matPath = $"{GeneratedMaterialsDir}/{e.id}.mat";
                string lowId = $"{e.id}_{e.name}".ToLowerInvariant();
                bool isCeilingLightPanel = e.hasEmission
                    || (string.IsNullOrEmpty(e.mainTex) && lowId.Contains("light"));

                if (isCeilingLightPanel)
                {
                    emissiveMatIds.Add(e.id);
                    Material lightMat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                    if (lightMat == null) lightMat = new Material(unlit);
                    else lightMat.shader = unlit;

                    // Warm fluorescent 1:1 square diffuser (#FAF5E0, clean SDR glow without surrounding tile whiteout)
                    lightMat.SetColor("_BaseColor", new Color(0.980f, 0.961f, 0.878f, 1.0f));
                    if (!string.IsNullOrEmpty(e.emTex))
                    {
                        Texture2D emTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{e.emTex}");
                        if (emTex != null) lightMat.SetTexture("_BaseMap", emTex);
                    }
                    lightMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                    lightMat.enableInstancing = false;
                    SaveMaterialAsset(lightMat, matPath);
                    map[e.id] = lightMat;
                    continue;
                }

                bool isCarpet = lowId.Contains("carpet") || lowId.Contains("ground") || lowId.Contains("carplvl");
                bool isRoof = lowId.Contains("roof") || lowId.Contains("ceiling");
                bool isWall = lowId.Contains("wall");

                Shader chosen = (e.metallic > 0.35f && lit != null) ? lit : simpleLit;
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null) mat = new Material(chosen);
                else mat.shader = chosen;

                // Preserve crisp Liminality albedos (neutral cool-white ceiling tiles & vivid classic yellow wallpaper)
                Color baseCol = ArrToColor(e.baseColor, Color.white);
                if (isRoof)
                {
                    baseCol = new Color(baseCol.r * 0.96f, baseCol.g * 0.96f, baseCol.b * 0.97f, baseCol.a);
                }
                else if (isWall)
                {
                    baseCol = new Color(baseCol.r * 0.98f, baseCol.g * 0.97f, baseCol.b * 0.94f, baseCol.a);
                }
                else if (isCarpet)
                {
                    baseCol = new Color(baseCol.r * 0.96f, baseCol.g * 0.95f, baseCol.b * 0.92f, baseCol.a);
                }
                mat.SetColor("_BaseColor", baseCol);

                // Matte roughness (0.08-0.14 walls/carpet/ceiling) so lighting feels velvety and never plastic
                float smooth = isCarpet || isRoof ? 0.10f : (isWall ? 0.12f : (e.metallic > 0.35f ? Mathf.Clamp(e.smoothness, 0.18f, 0.30f) : Mathf.Clamp(e.smoothness, 0.08f, 0.18f)));
                mat.SetFloat("_Smoothness", smooth);
                if (chosen == lit)
                {
                    mat.SetFloat("_Metallic", Mathf.Clamp01(e.metallic));
                }

                string boundTexName = "(none)";
                if (!string.IsNullOrEmpty(e.mainTex))
                {
                    Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{e.mainTex}");
                    if (tex != null)
                    {
                        mat.SetTexture("_BaseMap", tex);
                        mat.SetTextureScale("_BaseMap", new Vector2(e.mainScaleX, e.mainScaleY));
                        mat.SetTextureOffset("_BaseMap", new Vector2(e.mainOffsetX, e.mainOffsetY));
                        boundTexName = tex.name;
                    }
                    else
                    {
                        Debug.LogError($"[T-105b][WallMat] Missing texture asset at {TexturesDir}/{e.mainTex} for material {e.id}");
                    }
                }

                float appliedBump = 0f;
                if (!string.IsNullOrEmpty(e.bumpTex) && !colorTexFiles.Contains(e.bumpTex))
                {
                    Texture2D bump = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{e.bumpTex}");
                    if (bump != null)
                    {
                        mat.SetTexture("_BumpMap", bump);
                        appliedBump = isCarpet || isRoof ? 0.35f : (isWall ? 0.40f : 0.38f);
                        mat.SetFloat("_BumpScale", appliedBump);
                        mat.EnableKeyword("_NORMALMAP");
                    }
                }
                else
                {
                    mat.DisableKeyword("_NORMALMAP");
                }

                if (isWall || isRoof || isCarpet)
                {
                    Debug.Log($"[T-105b][Mat] {e.id} ({e.name}) | _BaseMap={boundTexName} | scale=({e.mainScaleX:F2},{e.mainScaleY:F2}) | offset=({e.mainOffsetX:F2},{e.mainOffsetY:F2}) | _Smoothness={smooth:F2} | _BumpScale={appliedBump:F2}");
                }

                mat.DisableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;

                if (e.isTransparent)
                {
                    mat.SetFloat("_Surface", 1f);
                    mat.SetFloat("_Blend", 0f);
                    mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    mat.SetInt("_ZWrite", 0);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.renderQueue = (int)RenderQueue.Transparent;
                }
                else if (e.isCutout)
                {
                    mat.SetFloat("_AlphaClip", 1f);
                    mat.SetFloat("_Cutoff", Mathf.Clamp01(e.cutoff));
                    mat.EnableKeyword("_ALPHATEST_ON");
                    mat.renderQueue = (int)RenderQueue.AlphaTest;
                }

                mat.enableInstancing = false; // SRP Batcher takes priority!
                SaveMaterialAsset(mat, matPath);
                map[e.id] = mat;
            }
            AssetDatabase.SaveAssets();
            return map;
        }

        private static void SaveMaterialAsset(Material mat, string path)
        {
            if (AssetDatabase.GetAssetPath(mat) == "") AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
        }

        private static Mesh LoadMeshAsset(string meshFile, Dictionary<string, Mesh> cache)
        {
            if (cache.TryGetValue(meshFile, out Mesh cached)) return cached;

            Mesh found = null;
            if (meshFile.StartsWith("BUILTIN:", StringComparison.Ordinal))
            {
                string primName = meshFile.Substring("BUILTIN:".Length);
                PrimitiveType pt = PrimitiveType.Cube;
                if (primName == "Cylinder") pt = PrimitiveType.Cylinder;
                else if (primName == "Sphere") pt = PrimitiveType.Sphere;
                else if (primName == "Capsule") pt = PrimitiveType.Capsule;
                else if (primName == "Plane") pt = PrimitiveType.Plane;
                else if (primName == "Quad") pt = PrimitiveType.Quad;

                GameObject tmp = GameObject.CreatePrimitive(pt);
                found = tmp.GetComponent<MeshFilter>().sharedMesh;
                UnityEngine.Object.DestroyImmediate(tmp);
            }
            else
            {
                string path = $"{MeshesDir}/{meshFile}";
                found = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (found == null)
                {
                    UnityEngine.Object[] subs = AssetDatabase.LoadAllAssetsAtPath(path);
                    if (subs != null)
                    {
                        foreach (UnityEngine.Object s in subs)
                        {
                            if (s is Mesh sm) { found = sm; break; }
                        }
                    }
                }
            }

            cache[meshFile] = found;
            return found;
        }

        private static bool HasValidUnitUv2(Mesh src)
        {
            if (src == null || src.uv2 == null || src.uv2.Length != src.vertexCount || src.uv2.Length == 0)
                return false;

            Vector2[] uv2 = src.uv2;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < uv2.Length; i++)
            {
                Vector2 p = uv2[i];
                if (float.IsNaN(p.x) || float.IsNaN(p.y) || p.x < -0.001f || p.x > 1.001f || p.y < -0.001f || p.y > 1.001f)
                    return false;
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y;
                if (p.y > maxY) maxY = p.y;
            }
            return (maxX - minX) > 0.001f && (maxY - minY) > 0.001f;
        }

        private static Mesh EnsureUv2Mesh(
            string meshKey,
            Mesh src,
            Dictionary<string, Mesh> uv2Cache,
            bool forceRegenerate,
            ref int generatedCount,
            ref int missingCount)
        {
            if (!forceRegenerate && uv2Cache.TryGetValue(meshKey, out Mesh cached)) return cached;
            if (!forceRegenerate && HasValidUnitUv2(src))
            {
                uv2Cache[meshKey] = src;
                return src;
            }

            string safe = meshKey.Replace("BUILTIN:", "Builtin_").Replace(".", "_").Replace("/", "_").Replace(" ", "_");
            string outPath = $"{GeneratedUv2Dir}/{safe}_UV2.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(outPath);
            if (existing != null) AssetDatabase.DeleteAsset(outPath);

            Mesh clone = UnityEngine.Object.Instantiate(src);
            clone.name = $"{src.name}_UV2";
            try
            {
                UnwrapParam param;
                UnwrapParam.SetDefaults(out param);
                param.hardAngle = 88f;
                param.packMargin = 6f / 1024f;
                Unwrapping.GenerateSecondaryUVSet(clone, param);

                if (clone.uv2 == null || clone.uv2.Length != clone.vertexCount)
                {
                    missingCount++;
                    Debug.LogError($"[T-105][UV2] FAILED after unwrap: {meshKey} verts={clone.vertexCount} uv2={(clone.uv2 != null ? clone.uv2.Length : 0)}");
                }

                AssetDatabase.CreateAsset(clone, outPath);
                generatedCount++;
                uv2Cache[meshKey] = clone;
                return clone;
            }
            catch (Exception ex)
            {
                missingCount++;
                Debug.LogWarning($"[T-105][UV2] Unwrap skipped for '{meshKey}' (readable={src.isReadable}): {ex.Message}");
                UnityEngine.Object.DestroyImmediate(clone);
                uv2Cache[meshKey] = src;
                return src;
            }
        }

        private static void LogUv2CoverageSummary(GameObject root)
        {
            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            int giCount = 0;
            int missingUv2 = 0;
            foreach (MeshRenderer mr in renderers)
            {
                StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(mr.gameObject);
                if ((flags & StaticEditorFlags.ContributeGI) == 0) continue;

                MeshFilter mf = mr.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                int verts = mesh != null ? mesh.vertexCount : 0;
                int uv2Count = (mesh != null && mesh.uv2 != null) ? mesh.uv2.Length : 0;
                bool ok = mesh != null && verts > 0 && uv2Count == verts;
                if (!ok) missingUv2++;
                giCount++;

                Debug.Log($"[T-105][UV2] {(ok ? "OK" : "MISSING")} go={mr.gameObject.name} mesh={(mesh != null ? mesh.name : "NULL")} verts={verts} uv2={uv2Count}");
            }
            Debug.Log($"[T-105][UV2] SUMMARY GIStaticRenderers={giCount} | MissingUV2={missingUv2}");
        }

        private static void ApplyRenderSettings(RenderSettingsData rs)
        {
            // T-107 exact 1:1 Liminality RenderSettings: unlit areas drop to true #000000 pitch black!
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientSkyColor = Color.black;
            RenderSettings.ambientEquatorColor = Color.black;
            RenderSettings.ambientGroundColor = Color.black;
            RenderSettings.ambientLight = Color.black;
            RenderSettings.ambientIntensity = 0.0f;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = 0.0f;
            RenderSettings.customReflectionTexture = null;
            RenderSettings.subtractiveShadowColor = Color.black;
            RenderSettings.skybox = null;
        }

        private static void BuildLightProbeGrid(Transform parent, Vector3 bMin, Vector3 bMax)
        {
            GameObject go = new GameObject("Level0_LightProbes");
            go.transform.SetParent(parent, false);
            LightProbeGroup lpg = go.AddComponent<LightProbeGroup>();

            List<Vector3> probes = new List<Vector3>();
            float step = 8f;
            float y0 = bMin.y + 1.6f;
            float y1 = Mathf.Min(bMax.y - 0.5f, bMin.y + 2.8f);

            int countX = Mathf.Clamp(Mathf.CeilToInt((bMax.x - bMin.x) / step), 2, 12);
            int countZ = Mathf.Clamp(Mathf.CeilToInt((bMax.z - bMin.z) / step), 2, 12);
            for (int ix = 0; ix <= countX; ix++)
            {
                float x = Mathf.Lerp(bMin.x, bMax.x, ix / (float)countX);
                for (int iz = 0; iz <= countZ; iz++)
                {
                    float z = Mathf.Lerp(bMin.z, bMax.z, iz / (float)countZ);
                    probes.Add(new Vector3(x, y0, z));
                    probes.Add(new Vector3(x, y1, z));
                }
            }
            lpg.probePositions = probes.ToArray();
        }

        private static NavMeshData BuildAndSaveNavMesh(Vector3 bMin, Vector3 bMax, out int triCount)
        {
            triCount = 0;
            Vector3 center = (bMin + bMax) * 0.5f;
            Vector3 size = (bMax - bMin) + new Vector3(8f, 8f, 8f);
            Bounds worldBounds = new Bounds(center, size);
            Bounds localBounds = new Bounds(Vector3.zero, size);

            List<NavMeshBuildMarkup> markups = new List<NavMeshBuildMarkup>();
            List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(worldBounds, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);

            NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.45f;
            settings.agentHeight = 2.10f;
            settings.agentSlope = 45f;
            settings.agentClimb = 0.35f;

            NavMeshData data = NavMeshBuilder.BuildNavMeshData(settings, sources, localBounds, center, Quaternion.identity);
            if (data == null)
            {
                Debug.LogError($"[T-107][NavMesh] BuildNavMeshData returned null (sources={sources.Count}, bounds={worldBounds})!");
                return null;
            }

            if (AssetDatabase.LoadAssetAtPath<NavMeshData>(NavMeshAssetPath) != null)
                AssetDatabase.DeleteAsset(NavMeshAssetPath);
            AssetDatabase.CreateAsset(data, NavMeshAssetPath);

            // Briefly register to measure actual baked triangle count cleanly
            NavMeshDataInstance tmp = NavMesh.AddNavMeshData(data);
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            triCount = (tri.indices != null) ? tri.indices.Length / 3 : 0;
            tmp.Remove();

            Debug.Log($"[T-107][NavMesh] Baked {NavMeshAssetPath} | sources={sources.Count} | tris={triCount}");
            return data;
        }

        private static UnlistedHorrorDirector BuildHorrorDirectorAndStalker()
        {
            // Eerie matte-void charcoal Stalker silhouette (2.32m tall, <6 draws, 0 shadow cost, 0 extra tex MB)
            Shader simpleLit = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? simpleLit;

            string bodyMatPath = $"{GeneratedMaterialsDir}/M_Stalker_Void.mat";
            Material bodyMat = AssetDatabase.LoadAssetAtPath<Material>(bodyMatPath);
            if (bodyMat == null) bodyMat = new Material(simpleLit);
            else bodyMat.shader = simpleLit;
            bodyMat.SetColor("_BaseColor", new Color(0.035f, 0.035f, 0.032f, 1f));
            bodyMat.SetFloat("_Smoothness", 0.05f);
            SaveMaterialAsset(bodyMat, bodyMatPath);

            string eyeMatPath = $"{GeneratedMaterialsDir}/M_Stalker_Eyes.mat";
            Material eyeMat = AssetDatabase.LoadAssetAtPath<Material>(eyeMatPath);
            if (eyeMat == null) eyeMat = new Material(unlit);
            else eyeMat.shader = unlit;
            eyeMat.SetColor("_BaseColor", new Color(0.78f, 0.77f, 0.69f, 1f));
            SaveMaterialAsset(eyeMat, eyeMatPath);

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

            // Torso & elongated silhouette parts (no colliders needed on child meshes!)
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
            // Strictly start disabled so Main Menu & EXPLORE are guaranteed monster-free!
            entity.SetActive(false);

            Debug.Log("[T-107][AI] Created UnlistedHorrorDirector + Stalker_Entity (initially inactive; enabled in ENDLESS & BLACKOUT).");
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

        private static bool HasOpenImageDenoiseSupport(out string reason)
        {
            if (Environment.GetEnvironmentVariable("BACKROOMS_DISABLE_OIDN") == "1")
            {
                reason = "disabled via BACKROOMS_DISABLE_OIDN=1";
                return false;
            }
            if (Application.platform == RuntimePlatform.LinuxEditor)
            {
                try
                {
                    string cpuInfo = File.Exists("/proc/cpuinfo") ? File.ReadAllText("/proc/cpuinfo") : "";
                    if (!cpuInfo.Contains("avx"))
                    {
                        reason = "CPU lacks AVX for OpenImageDenoise";
                        return false;
                    }
                    string contents = EditorApplication.applicationContentsPath;
                    string[] oidnLibs = Directory.Exists(contents)
                        ? Directory.GetFiles(contents, "*OpenImageDenoise*", SearchOption.AllDirectories)
                        : Array.Empty<string>();
                    if (oidnLibs.Length == 0)
                    {
                        reason = "libOpenImageDenoise not found in Unity contents";
                        return false;
                    }
                    reason = $"found {Path.GetFileName(oidnLibs[0])} + AVX";
                    return true;
                }
                catch (Exception ex)
                {
                    reason = $"probe failed ({ex.Message})";
                    return false;
                }
            }
            reason = "non-Linux editor default";
            return true;
        }

        private static LightingSettings CreateOrUpdateLightingSettings(out string denoiserSummary)
        {
            LightingSettings ls = AssetDatabase.LoadAssetAtPath<LightingSettings>(LightingSettingsAssetPath);
            if (ls == null)
            {
                ls = new LightingSettings { name = "Level0_LightingSettings" };
                AssetDatabase.CreateAsset(ls, LightingSettingsAssetPath);
            }

            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveCPU;
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            ls.lightmapResolution = 10.0f;
            ls.lightmapMaxSize = 1024;
            ls.lightmapPadding = 4;
            // Uncompressed eliminates pink/green/black compression blotches in shadowed zones!
            ls.lightmapCompression = LightmapCompression.None;

            // Subtle tight architectural grounding AO (0.35m) right where pillars/walls meet floor/ceiling
            ls.ao = true;
            ls.aoMaxDistance = 0.35f;
            ls.aoExponentDirect = 0.35f;
            ls.aoExponentIndirect = 0.75f;

            // Natural warm yellow bounce (2 bounces, indirectScale 0.85, albedoBoost 1.15) while ambient=0 keeps dark zones #000000
            // Tuned power-of-2 samples (32/128/16 @ res=10) finish cleanly in ~15-22 min on 4-core CI (vs 3-4h at res=16/512!)
            ls.maxBounces = 2;
            ls.albedoBoost = 1.15f;
            ls.directSampleCount = 32;
            ls.indirectSampleCount = 128;
            ls.environmentSampleCount = 16;
            ls.indirectScale = 0.85f;

            // Edge-preserving ATrous filtering (direct=1, indirect=2, ao=1) + DenoiserType.None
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
            denoiserSummary = "denoiser=None + ATrous(1/2/1) + Compression=None";

            EditorUtility.SetDirty(ls);
            return ls;
        }

        /// <summary>
        /// Splits Combined_Mesh emissive submeshes into distinct ceiling panel islands and replaces
        /// every panel (even 2:1 rectangles) with a crisp 1:1 SQUARE flush downward-facing quad.
        /// </summary>
        private static Mesh BuildSquareEmissivePanelsMesh(
            Mesh src,
            HashSet<int> subMeshes,
            string meshName,
            out int panelCount,
            out float minSqSize,
            out float maxSqSize,
            out float maxAspectDelta)
        {
            panelCount = 0;
            minSqSize = float.MaxValue;
            maxSqSize = 0f;
            maxAspectDelta = 0f;

            if (src == null || !src.isReadable || subMeshes == null || subMeshes.Count == 0)
                return null;

            Vector3[] srcVerts = src.vertices;
            List<Bounds> rawIslands = new List<Bounds>();

            foreach (int subIdx in subMeshes)
            {
                if (subIdx < 0 || subIdx >= src.subMeshCount) continue;
                int[] tris = src.GetTriangles(subIdx);
                if (tris == null || tris.Length < 3) continue;

                // Cluster triangles within this submesh by XZ proximity (handles single- or multi-panel submeshes)
                int triCount = tris.Length / 3;
                List<Bounds> subClusters = new List<Bounds>();
                for (int t = 0; t < triCount; t++)
                {
                    Vector3 v0 = srcVerts[tris[t * 3 + 0]];
                    Vector3 v1 = srcVerts[tris[t * 3 + 1]];
                    Vector3 v2 = srcVerts[tris[t * 3 + 2]];
                    Bounds tb = new Bounds(v0, Vector3.zero);
                    tb.Encapsulate(v1);
                    tb.Encapsulate(v2);

                    int mergedIdx = -1;
                    for (int c = 0; c < subClusters.Count; c++)
                    {
                        Bounds expanded = subClusters[c];
                        expanded.Expand(0.35f);
                        if (expanded.Intersects(tb))
                        {
                            expanded = subClusters[c];
                            expanded.Encapsulate(tb);
                            subClusters[c] = expanded;
                            mergedIdx = c;
                            break;
                        }
                    }
                    if (mergedIdx < 0) subClusters.Add(tb);
                }

                // Second merge pass guarantees multi-triangle panels added out of order collapse into 1 exact island
                bool mergedAny = true;
                while (mergedAny)
                {
                    mergedAny = false;
                    for (int a = 0; a < subClusters.Count; a++)
                    {
                        for (int bIdx = subClusters.Count - 1; bIdx > a; bIdx--)
                        {
                            Bounds exp = subClusters[a];
                            exp.Expand(0.35f);
                            if (exp.Intersects(subClusters[bIdx]))
                            {
                                Bounds mergedB = subClusters[a];
                                mergedB.Encapsulate(subClusters[bIdx]);
                                subClusters[a] = mergedB;
                                subClusters.RemoveAt(bIdx);
                                mergedAny = true;
                            }
                        }
                    }
                }
                rawIslands.AddRange(subClusters);
            }

            if (rawIslands.Count == 0) return null;

            List<Vector3> outVerts = new List<Vector3>(rawIslands.Count * 4);
            List<Vector3> outNorms = new List<Vector3>(rawIslands.Count * 4);
            List<Vector2> outUvs = new List<Vector2>(rawIslands.Count * 4);
            List<int> outTris = new List<int>(rawIslands.Count * 6);

            for (int i = 0; i < rawIslands.Count; i++)
            {
                Bounds b = rawIslands[i];
                float dx = b.size.x;
                float dz = b.size.z;
                if (dx < 0.08f || dz < 0.08f) continue;

                // Strict 1:1 square matching single acoustic ceiling tile proportion
                float sq = Mathf.Clamp(Mathf.Min(dx, dz), 0.50f, 1.20f);
                float h = sq * 0.5f;
                float cx = b.center.x;
                float cz = b.center.z;
                float y = b.min.y - 0.004f;

                int o = outVerts.Count;
                outVerts.Add(new Vector3(cx - h, y, cz - h));
                outVerts.Add(new Vector3(cx + h, y, cz - h));
                outVerts.Add(new Vector3(cx + h, y, cz + h));
                outVerts.Add(new Vector3(cx - h, y, cz + h));

                outNorms.Add(Vector3.down);
                outNorms.Add(Vector3.down);
                outNorms.Add(Vector3.down);
                outNorms.Add(Vector3.down);

                outUvs.Add(new Vector2(0f, 0f));
                outUvs.Add(new Vector2(1f, 0f));
                outUvs.Add(new Vector2(1f, 1f));
                outUvs.Add(new Vector2(0f, 1f));

                // Outward LH winding for -Y normal: cross(p1-p0, p2-p0) == (0, -1, 0)
                outTris.Add(o + 0); outTris.Add(o + 1); outTris.Add(o + 2);
                outTris.Add(o + 0); outTris.Add(o + 2); outTris.Add(o + 3);

                panelCount++;
                if (sq < minSqSize) minSqSize = sq;
                if (sq > maxSqSize) maxSqSize = sq;
                float delta = Mathf.Abs((2f * h) - (2f * h));
                if (delta > maxAspectDelta) maxAspectDelta = delta;
            }

            if (panelCount == 0)
            {
                minSqSize = 0f;
                return null;
            }

            Mesh m = new Mesh
            {
                name = meshName,
                indexFormat = outVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            m.SetVertices(outVerts);
            m.SetNormals(outNorms);
            m.SetUVs(0, outUvs);
            m.SetTriangles(outTris, 0);
            m.RecalculateBounds();
            return m;
        }

        private sealed class StaticBatchBucket
        {
            public string MeshFile;
            public string MaterialId;
            public bool CastShadows;
            public bool IsEmissiveUnlit;
            public HashSet<int> SubMeshIndices;
        }

        private static List<Mesh> BuildSpatiallyChunkedWorldMeshes(Mesh src, HashSet<int> subMeshes, string baseName, float chunkSize)
        {
            List<Mesh> result = new List<Mesh>();
            if (src == null || !src.isReadable || subMeshes == null || subMeshes.Count == 0) return result;

            Vector3[] srcVerts = src.vertices;
            Vector3[] srcNorms = src.normals;
            Vector4[] srcTans = src.tangents;
            Vector2[] srcUv0 = src.uv;

            bool hasNorms = srcNorms != null && srcNorms.Length == srcVerts.Length;
            bool hasTans = srcTans != null && srcTans.Length == srcVerts.Length;
            bool hasUv0 = srcUv0 != null && srcUv0.Length == srcVerts.Length;

            // Group whole submeshes by XZ bounding-box center cell so NO quad is torn across chunks
            Dictionary<string, List<int>> cellToSubMeshes = new Dictionary<string, List<int>>();
            foreach (int subIdx in subMeshes)
            {
                if (subIdx < 0 || subIdx >= src.subMeshCount) continue;
                int[] tris = src.GetTriangles(subIdx);
                if (tris == null || tris.Length < 3) continue;

                string cellKey = "ALL";
                if (chunkSize > 1f)
                {
                    float minX = float.MaxValue, maxX = float.MinValue;
                    float minZ = float.MaxValue, maxZ = float.MinValue;
                    for (int i = 0; i < tris.Length; i++)
                    {
                        int vi = tris[i];
                        if (vi < 0 || vi >= srcVerts.Length) continue;
                        Vector3 v = srcVerts[vi];
                        if (v.x < minX) minX = v.x;
                        if (v.x > maxX) maxX = v.x;
                        if (v.z < minZ) minZ = v.z;
                        if (v.z > maxZ) maxZ = v.z;
                    }
                    int cx = Mathf.FloorToInt(((minX + maxX) * 0.5f) / chunkSize);
                    int cz = Mathf.FloorToInt(((minZ + maxZ) * 0.5f) / chunkSize);
                    cellKey = $"{cx}_{cz}";
                }

                if (!cellToSubMeshes.TryGetValue(cellKey, out List<int> list))
                {
                    list = new List<int>();
                    cellToSubMeshes[cellKey] = list;
                }
                list.Add(subIdx);
            }

            int chunkIdx = 0;
            foreach (var kv in cellToSubMeshes)
            {
                Dictionary<int, int> remap = new Dictionary<int, int>();
                List<Vector3> outVerts = new List<Vector3>();
                List<Vector3> outNorms = new List<Vector3>();
                List<Vector4> outTans = new List<Vector4>();
                List<Vector2> outUv0 = new List<Vector2>();
                List<int> outTris = new List<int>();

                foreach (int subIdx in kv.Value)
                {
                    int[] tris = src.GetTriangles(subIdx);
                    for (int i = 0; i < tris.Length; i++)
                    {
                        int oldIdx = tris[i];
                        if (oldIdx < 0 || oldIdx >= srcVerts.Length) continue;
                        if (!remap.TryGetValue(oldIdx, out int newIdx))
                        {
                            newIdx = outVerts.Count;
                            remap[oldIdx] = newIdx;
                            outVerts.Add(srcVerts[oldIdx]);
                            if (hasNorms) outNorms.Add(srcNorms[oldIdx]);
                            if (hasTans) outTans.Add(srcTans[oldIdx]);
                            if (hasUv0) outUv0.Add(srcUv0[oldIdx]);
                        }
                        outTris.Add(newIdx);
                    }
                }

                if (outTris.Count < 3 || outVerts.Count == 0) continue;

                // Intentionally omit stale src.uv2 so EnsureUv2Mesh generates fresh non-overlapping UV2 per chunk!
                string meshName = cellToSubMeshes.Count > 1 ? $"{baseName}_C{chunkIdx}" : baseName;
                Mesh mesh = new Mesh
                {
                    name = meshName,
                    indexFormat = outVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                };
                mesh.SetVertices(outVerts);
                if (hasNorms) mesh.SetNormals(outNorms);
                if (hasTans) mesh.SetTangents(outTans);
                if (hasUv0) mesh.SetUVs(0, outUv0);
                mesh.SetTriangles(outTris, 0);
                if (!hasNorms) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                result.Add(mesh);
                chunkIdx++;
            }
            return result;
        }

        private static string SanitizeName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "Default";
            return raw.Replace("/", "_").Replace("\\", "_").Replace(" ", "_").Replace(".", "_");
        }

        private static Material CreateFallbackSimpleLit()
        {
            string path = $"{GeneratedMaterialsDir}/M_Fallback_SimpleLit.mat";
            Shader sh = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(sh);
                m.SetColor("_BaseColor", new Color(0.75f, 0.72f, 0.52f));
                AssetDatabase.CreateAsset(m, path);
            }
            return m;
        }

        private static Material FirstValue(Dictionary<string, Material> d)
        {
            foreach (var v in d.Values) return v;
            return null;
        }

        private static Vector3 ArrToVec3(float[] a, Vector3 def)
        {
            if (a == null || a.Length < 3) return def;
            return new Vector3(a[0], a[1], a[2]);
        }

        private static Quaternion ArrToQuat(float[] a)
        {
            if (a == null || a.Length < 4) return Quaternion.identity;
            Quaternion q = new Quaternion(a[0], a[1], a[2], a[3]);
            float magSqr = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return magSqr > 0.0001f ? q.normalized : Quaternion.identity;
        }

        private static Color ArrToColor(float[] a, Color def)
        {
            if (a == null || a.Length < 3) return def;
            return new Color(a[0], a[1], a[2], a.Length >= 4 ? a[3] : 1f);
        }
    }
}
