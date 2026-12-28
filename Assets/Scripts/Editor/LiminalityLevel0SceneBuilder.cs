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
    /// T-105 Editor Scene Builder + Real Lightmapping.Bake() pipeline:
    /// - Emissive ceiling panels use URP/Unlit warm-white (1.0, 0.98, 0.90) with ShadowCastingMode.Off
    ///   and ContributeGI OFF so baked shadows/lightmaps never darken them into gray squares.
    /// - Deduplicated StaticBatch meshes are spatially chunked (64m XZ cells, whole-submesh grouping)
    ///   with stale overlapping static-batch UV2 discarded and fresh non-overlapping UV2 unwrapped per chunk.
    /// - Compensates Built-in 2022 -> URP 17 inverse-square light falloff (3.6x baked intensity + 1.35x range),
    ///   raises RenderSettings to a soft warm-olive Backrooms fill + gentle ExponentialSquared fog,
    ///   and bakes CombinedDirectional 3-bounce Progressive CPU lightmaps with Gaussian filtering (Denoiser None).
    /// - Restrained _BumpScale (0.35-0.45), matte _Smoothness (0.10-0.18), and soft warm-aged albedo tints
    ///   keep close-up found-footage surfaces cohesive while directional lightmaps + aniso 8 sharpen far corridors.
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
        private const float UrpPointIntensityMultiplier = 3.6f;
        private const float UrpPointRangeMultiplier = 1.35f;
        private const float UrpPointMinRange = 13.5f;
        private const float UrpPointBounceIntensity = 1.4f;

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

            // Place static Baked Lights compensated for URP 17 linear inverse-square falloff
            GameObject lightRoot = new GameObject("BakedLights_lvl0_1");
            lightRoot.transform.SetParent(root.transform, false);
            int bakedLights = 0;
            Color warmFluorescent = new Color(1.0f, 0.95f, 0.80f, 1.0f);
            if (layout.lights != null)
            {
                foreach (LightEntry le in layout.lights)
                {
                    GameObject lgo = new GameObject(string.IsNullOrEmpty(le.name) ? "BakedLight" : le.name);
                    lgo.transform.SetParent(lightRoot.transform, false);
                    lgo.transform.position = ArrToVec3(le.pos, Vector3.zero);
                    lgo.transform.rotation = ArrToQuat(le.rot);

                    Light lt = lgo.AddComponent<Light>();
                    lt.type = le.type == 0 ? LightType.Spot : (le.type == 1 ? LightType.Directional : (le.type == 3 ? LightType.Rectangle : LightType.Point));
                    Color rawCol = ArrToColor(le.color, Color.white);
                    lt.color = Color.Lerp(rawCol, warmFluorescent, 0.42f);

                    float baseIntensity = Mathf.Max(0.05f, le.intensity);
                    if (lt.type == LightType.Point || lt.type == LightType.Spot)
                    {
                        lt.intensity = baseIntensity * UrpPointIntensityMultiplier;
                        lt.range = Mathf.Max(le.range * UrpPointRangeMultiplier, UrpPointMinRange);
                        lt.bounceIntensity = UrpPointBounceIntensity;
                    }
                    else
                    {
                        lt.intensity = baseIntensity;
                        lt.range = Mathf.Max(1f, le.range);
                    }

                    if (lt.type == LightType.Spot)
                    {
                        lt.spotAngle = Mathf.Clamp(le.spotAngle, 5f, 170f);
                        lt.innerSpotAngle = Mathf.Clamp(le.innerSpotAngle, 1f, lt.spotAngle);
                    }
                    lt.lightmapBakeType = LightmapBakeType.Baked;
                    lt.shadows = le.shadows == 0 ? LightShadows.None : LightShadows.Hard;
                    bakedLights++;
                }
            }

            Vector3 bMin = ArrToVec3(layout.boundsMin, new Vector3(-20f, -2f, -20f));
            Vector3 bMax = ArrToVec3(layout.boundsMax, new Vector3(20f, 5f, 20f));
            BuildLightProbeGrid(root.transform, bMin, bMax);

            // Persist scene & meshes before baking so Unity writes Lightmap .exr + dir.png + LightingData.asset next to Boot.unity
            AssetDatabase.SaveAssets();
            if (!string.IsNullOrEmpty(scenePath))
            {
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(targetScene, scenePath);
            }

            LightingSettings ls = CreateOrUpdateLightingSettings();
            Lightmapping.lightingSettings = ls;
            Lightmapping.giWorkflowMode = Lightmapping.GIWorkflowMode.OnDemand;
            Lightmapping.Clear();

            Debug.Log($"[T-105] Starting CombinedDirectional Progressive CPU Lightmapping.Bake() | GIStaticRenderers={staticRenderers} | bakedLights={bakedLights} | uv2Generated={uv2GenCount} | uv2Missing={uv2MissingCount} | res={ls.lightmapResolution} | bounces={ls.maxBounces} | direct={ls.directSampleCount} | indirect={ls.indirectSampleCount} ...");
            Stopwatch sw = Stopwatch.StartNew();
            bool bakeOk = Lightmapping.Bake();
            sw.Stop();
            int lmCount = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;
            float bakeSecs = (float)sw.Elapsed.TotalSeconds;
            Debug.Log($"[T-105] Lightmapping.Bake() finished (ok={bakeOk}) | lightmaps={lmCount} | mode={LightmapSettings.lightmapsMode} | elapsed={bakeSecs:F1}s");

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

                    // Bright evenly lit warm-white fluorescent panel (URP/Unlit guarantees shadows/lightmaps never darken it!)
                    lightMat.SetColor("_BaseColor", new Color(1.0f, 0.98f, 0.90f, 1.0f));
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

                // Gently soften stark digital brightness/saturation into cohesive aged 1998 Backrooms tones
                Color baseCol = ArrToColor(e.baseColor, Color.white);
                if (isRoof)
                {
                    baseCol = new Color(baseCol.r * 0.90f, baseCol.g * 0.88f, baseCol.b * 0.80f, baseCol.a);
                }
                else if (isWall)
                {
                    baseCol = new Color(baseCol.r * 0.94f, baseCol.g * 0.91f, baseCol.b * 0.82f, baseCol.a);
                }
                else if (isCarpet)
                {
                    baseCol = new Color(baseCol.r * 0.92f, baseCol.g * 0.89f, baseCol.b * 0.80f, baseCol.a);
                }
                mat.SetColor("_BaseColor", baseCol);

                // Matte roughness targets so dynamic flashlight never creates distracting plastic sparkle up close
                float smooth = isCarpet || isRoof ? 0.10f : (isWall ? 0.18f : (e.metallic > 0.35f ? Mathf.Clamp(e.smoothness, 0.18f, 0.32f) : Mathf.Clamp(e.smoothness, 0.08f, 0.22f)));
                mat.SetFloat("_Smoothness", smooth);
                if (chosen == lit)
                {
                    mat.SetFloat("_Metallic", Mathf.Clamp01(e.metallic));
                }

                if (!string.IsNullOrEmpty(e.mainTex))
                {
                    Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{e.mainTex}");
                    if (tex != null)
                    {
                        mat.SetTexture("_BaseMap", tex);
                        mat.SetTextureScale("_BaseMap", new Vector2(e.mainScaleX, e.mainScaleY));
                        mat.SetTextureOffset("_BaseMap", new Vector2(e.mainOffsetX, e.mainOffsetY));
                    }
                }

                if (!string.IsNullOrEmpty(e.bumpTex) && !colorTexFiles.Contains(e.bumpTex))
                {
                    Texture2D bump = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{e.bumpTex}");
                    if (bump != null)
                    {
                        mat.SetTexture("_BumpMap", bump);
                        // Keep normal relief grounded (0.35-0.45 instead of crunchy 1.0-1.87 in Ref #2 where _NORMALMAP was off!)
                        float tunedBump = isCarpet || isRoof ? 0.35f : (isWall ? 0.45f : 0.40f);
                        mat.SetFloat("_BumpScale", tunedBump);
                        mat.EnableKeyword("_NORMALMAP");
                    }
                }
                else
                {
                    mat.DisableKeyword("_NORMALMAP");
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
            // Gentle eerie warm-olive haze so distant corridors dissolve smoothly instead of popping flat
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.27f, 0.25f, 0.17f, 1.0f);
            RenderSettings.fogDensity = 0.019f;

            // Soft warm-olive Backrooms ambient floor so dark alcoves stay moody instead of crushing to #000000
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.24f, 0.23f, 0.17f, 1.0f);
            RenderSettings.ambientEquatorColor = new Color(0.20f, 0.19f, 0.14f, 1.0f);
            RenderSettings.ambientGroundColor = new Color(0.14f, 0.13f, 0.09f, 1.0f);
            RenderSettings.ambientIntensity = 1.0f;
            RenderSettings.reflectionIntensity = rs != null ? Mathf.Max(0.28f, rs.reflectionIntensity) : 0.30f;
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

        private static LightingSettings CreateOrUpdateLightingSettings()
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
            ls.directionalityMode = LightmapsMode.CombinedDirectional;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            ls.lightmapResolution = 12.0f;
            ls.lightmapMaxSize = 1024;
            ls.lightmapPadding = 4;
            ls.lightmapCompression = LightmapCompression.NormalQuality;
            ls.ao = true;
            ls.aoMaxDistance = 1.0f;
            ls.aoExponentIndirect = 0.70f;
            ls.aoExponentDirect = 0.30f;
            ls.maxBounces = 3;
            ls.directSampleCount = 32;
            ls.indirectSampleCount = 128;
            ls.environmentSampleCount = 32;

            // Unity 6 Gaussian CPU filtering (zero external OIDN/OptiX denoiser so headless Linux CI never segfaults!)
            ls.filteringMode = LightingSettings.FilterMode.Advanced;
            ls.filterTypeDirect = LightingSettings.FilterType.Gaussian;
            ls.filteringGaussianRadiusDirect = 2.0f;
            ls.filterTypeIndirect = LightingSettings.FilterType.Gaussian;
            ls.filteringGaussianRadiusIndirect = 4.0f;
            ls.filterTypeAO = LightingSettings.FilterType.Gaussian;
            ls.filteringGaussianRadiusAO = 2.0f;
            ls.denoiserTypeDirect = LightingSettings.DenoiserType.None;
            ls.denoiserTypeIndirect = LightingSettings.DenoiserType.None;
            ls.denoiserTypeAO = LightingSettings.DenoiserType.None;

            ls.indirectScale = 1.25f;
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
