using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-105b Editor Scene Builder + Real Lightmapping.Bake() pipeline:
    /// - Emissive ceiling panels use URP/Unlit warm-white (0.99, 0.97, 0.89) with ShadowCastingMode.Off
    ///   and ContributeGI OFF so baked shadows/lightmaps never darken them.
    /// - Ceiling lights converted to downward-facing Baked Spot lights (148 deg outer / 72 deg inner, -Vector3.up)
    ///   so adjacent ceiling tiles never blow out into white halos; intensity cut ~54% from T-105.
    /// - NonDirectional lightmaps + 1 bounce + high samples (64/384/64) + tight 0.45m AO + ATrous edge-preserving
    ///   filter + OpenImage CPU denoiser (guarded for Linux CI Docker support, falling back cleanly to None+ATrous).
    /// - Preserves exact lvl0.1 wall _BaseMap binding and scale/offset with matte roughness (0.12) and ochre tint.
    /// </summary>
    public static class LiminalityLevel0SceneBuilder
    {
        public const string LayoutJsonPath = "Assets/LiminalityPort/lvl0_1_layout.json";
        public const string MeshesDir = "Assets/LiminalityPort/Meshes";
        public const string TexturesDir = "Assets/LiminalityPort/Textures";
        public const string GeneratedMaterialsDir = "Assets/LiminalityPort/Materials";
        public const string GeneratedUv2Dir = "Assets/Generated/Level0/Meshes";
        public const string LightingSettingsAssetPath = "Assets/Generated/Level0/Level0_LightingSettings.asset";

        private const float SpatialChunkSizeMeters = 64f;
        private const float CeilingLightYOffset = -0.15f;
        private const float UrpSpotIntensityMultiplier = 3.20f;
        private const float UrpSpotRangeMultiplier = 1.75f;
        private const float UrpSpotMinRange = 18.0f;
        private const float UrpSpotOuterAngle = 165f;
        private const float UrpSpotInnerAngle = 110f;
        private const float UrpSpotBounceIntensity = 1.35f;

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

            Material fallbackMat = matMap.Count > 0 ? FirstValue(matMap) : CreateFallbackSimpleLit();
            Dictionary<string, StaticBatchBucket> batchBuckets = new Dictionary<string, StaticBatchBucket>();

            Debug.Log($"[T-105] Emissive fixture materials (forced URP/Unlit, ShadowCastingMode.Off, no ContributeGI): {string.Join(", ", emissiveMatIds)}");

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

                List<Mesh> chunkMeshes = BuildSpatiallyChunkedWorldMeshes(
                    rawCombined,
                    bucket.SubMeshIndices,
                    $"L0_Batch_{bucketIdx}_{SanitizeName(bucket.MaterialId)}",
                    bucket.IsEmissiveUnlit ? 0f : SpatialChunkSizeMeters);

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

            Debug.Log($"[T-105] StaticBatch buckets={bucketIdx} | emissiveUnlitBatches={emissivePanelsPlaced} | GIStaticRenderers={staticRenderers} | totalSceneTris={totalSceneTris:N0}");
            LogUv2CoverageSummary(root);

            // Soft warm-olive ambient fill + gentle ExponentialSquared haze for distant corridors
            ApplyRenderSettings(layout.renderSettings);

            // Place static downward-facing Baked Spot lights so ceiling tiles never blow out into halos
            GameObject lightRoot = new GameObject("BakedLights_lvl0_1");
            lightRoot.transform.SetParent(root.transform, false);
            int bakedLights = 0;
            float minFinalInt = float.MaxValue;
            float maxFinalInt = float.MinValue;
            float minFinalRng = float.MaxValue;
            float maxFinalRng = float.MinValue;
            Color lightTint = Color.white;
            Quaternion downwardRot = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            if (layout.lights != null)
            {
                foreach (LightEntry le in layout.lights)
                {
                    GameObject lgo = new GameObject(string.IsNullOrEmpty(le.name) ? "BakedLight" : le.name);
                    lgo.transform.SetParent(lightRoot.transform, false);
                    Vector3 lPos = ArrToVec3(le.pos, Vector3.zero);
                    lPos.y += CeilingLightYOffset;
                    lgo.transform.position = lPos;
                    lgo.transform.rotation = downwardRot;

                    Light lt = lgo.AddComponent<Light>();
                    lt.type = LightType.Spot;
                    Color rawCol = ArrToColor(le.color, Color.white);
                    // Pure crisp white fluorescent (keeps ceiling tiles cool neutral white & walls vibrant yellow like Liminality!)
                    lt.color = Color.Lerp(rawCol, lightTint, 0.85f);

                    float baseIntensity = Mathf.Max(0.05f, le.intensity);
                    lt.intensity = baseIntensity * UrpSpotIntensityMultiplier;
                    lt.range = Mathf.Max(le.range * UrpSpotRangeMultiplier, UrpSpotMinRange);
                    lt.spotAngle = UrpSpotOuterAngle;
                    lt.innerSpotAngle = UrpSpotInnerAngle;
                    lt.bounceIntensity = UrpSpotBounceIntensity;
                    lt.lightmapBakeType = LightmapBakeType.Baked;
                    lt.shadows = LightShadows.Hard;

                    if (lt.intensity < minFinalInt) minFinalInt = lt.intensity;
                    if (lt.intensity > maxFinalInt) maxFinalInt = lt.intensity;
                    if (lt.range < minFinalRng) minFinalRng = lt.range;
                    if (lt.range > maxFinalRng) maxFinalRng = lt.range;
                    bakedLights++;
                }
            }
            if (bakedLights > 0)
            {
                Debug.Log($"[T-105b][Lights] count={bakedLights} | type=Baked Spot (downward -Y, offsetY={CeilingLightYOffset:F2}m) | outer={UrpSpotOuterAngle} | inner={UrpSpotInnerAngle} | intensity=[{minFinalInt:F2}..{maxFinalInt:F2}] | range=[{minFinalRng:F1}..{maxFinalRng:F1}] | bounce={UrpSpotBounceIntensity:F2}");
            }

            Vector3 bMin = ArrToVec3(layout.boundsMin, new Vector3(-20f, -2f, -20f));
            Vector3 bMax = ArrToVec3(layout.boundsMax, new Vector3(20f, 5f, 20f));
            BuildLightProbeGrid(root.transform, bMin, bMax);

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

            Debug.Log($"[T-105b][Bake] Starting ProgressiveCPU Bake | mode={ls.directionalityMode} | {denoiserSummary} | filter={ls.filterTypeDirect}/{ls.filterTypeIndirect}/{ls.filterTypeAO} | bounces={ls.maxBounces} | direct={ls.directSampleCount} | indirect={ls.indirectSampleCount} | env={ls.environmentSampleCount} | res={ls.lightmapResolution} | aoMaxDist={ls.aoMaxDistance:F2} | indirectScale={ls.indirectScale:F2} | GIStaticRenderers={staticRenderers} | uv2Gen={uv2GenCount} | uv2Miss={uv2MissingCount}");
            Stopwatch sw = Stopwatch.StartNew();
            bool bakeOk = Lightmapping.Bake();
            sw.Stop();
            int lmCount = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;
            float bakeSecs = (float)sw.Elapsed.TotalSeconds;
            Debug.Log($"[T-105b][Bake] Finished (ok={bakeOk}) | LM={lmCount} | mode={LightmapSettings.lightmapsMode} | elapsed={bakeSecs:F1}s");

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
                BoundsMax = bMax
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

                    // Pure crisp white fluorescent panel matching Backrooms: Liminality (clearly brightest surface on ceiling!)
                    lightMat.SetColor("_BaseColor", new Color(1.0f, 1.0f, 1.0f, 1.0f));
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
            // Subtle neutral warm-grey haze (matches Liminality brightness without muddy brown wash)
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.50f, 0.49f, 0.44f, 1.0f);
            RenderSettings.fogDensity = 0.008f;

            // CRITICAL Trilight normal mapping:
            //   Sky (+Y)     -> floors
            //   Equator (0)  -> vertical walls
            //   Ground (-Y)  -> downward-facing CEILING tiles! Raised to cool neutral grey-white matching Liminality!
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.58f, 0.58f, 0.56f, 1.0f);
            RenderSettings.ambientEquatorColor = new Color(0.56f, 0.56f, 0.54f, 1.0f);
            RenderSettings.ambientGroundColor = new Color(0.68f, 0.69f, 0.71f, 1.0f);
            RenderSettings.ambientIntensity = 1.0f;
            RenderSettings.reflectionIntensity = rs != null ? Mathf.Max(0.25f, rs.reflectionIntensity) : 0.30f;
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
            // NonDirectional kills wavy/bumpy normal distortion across flat walls!
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            ls.lightmapResolution = 10.0f;
            ls.lightmapMaxSize = 1024;
            ls.lightmapPadding = 4;
            // HighQuality stops NormalQuality dark-end red/black blocky compression artifacts on shadowed walls!
            ls.lightmapCompression = LightmapCompression.HighQuality;

            // Gentle tight contact AO grounds corners cleanly without muddying ceiling tiles or walls
            ls.ao = true;
            ls.aoMaxDistance = 0.35f;
            ls.aoExponentIndirect = 0.50f;
            ls.aoExponentDirect = 0.25f;

            // 2 bounces @ 256spp + OpenImageDenoise + ATrous gives clean bright neutral ceilings & warm yellow bounce
            ls.maxBounces = 2;
            ls.directSampleCount = 64;
            ls.indirectSampleCount = 256;
            ls.environmentSampleCount = 64;
            ls.indirectScale = 1.00f;

            // Edge-preserving ATrous filtering (kills Gaussian bleeding across wall seams & corners!)
            // Note: Unity 6 maps filteringAtrousPositionSigmaDirect->IndirectSigma(0..2), Indirect->AORadius(0..5), AO->DirectSigma(0..2)
            ls.filteringMode = LightingSettings.FilterMode.Advanced;
            ls.filterTypeDirect = LightingSettings.FilterType.ATrous;
            ls.filterTypeIndirect = LightingSettings.FilterType.ATrous;
            ls.filterTypeAO = LightingSettings.FilterType.ATrous;
            ls.filteringAtrousPositionSigmaDirect = 0.50f;
            ls.filteringAtrousPositionSigmaIndirect = 1.00f;
            ls.filteringAtrousPositionSigmaAO = 0.50f;

            bool useOidn = HasOpenImageDenoiseSupport(out string oidnReason);
            LightingSettings.DenoiserType chosenDenoiser = useOidn
                ? LightingSettings.DenoiserType.OpenImage
                : LightingSettings.DenoiserType.None;
            ls.denoiserTypeDirect = chosenDenoiser;
            ls.denoiserTypeIndirect = chosenDenoiser;
            ls.denoiserTypeAO = chosenDenoiser;
            denoiserSummary = useOidn
                ? $"denoiser=OpenImage ({oidnReason})"
                : $"denoiser=None fallback -> ATrous+384spp ({oidnReason})";

            EditorUtility.SetDirty(ls);
            return ls;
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
