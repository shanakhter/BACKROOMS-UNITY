using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-104 Editor Scene Builder + Real Lightmapping.Bake() pipeline:
    /// Reads Assets/LiminalityPort/lvl0_1_layout.json (exported from Ref #2 Scenes/lvl0.1.unity),
    /// creates fresh URP 17.7.0 SimpleLit/Lit materials wired to the copied Liminality textures,
    /// generates UV2 lightmap UVs for static meshes missing UV2, places exact baked lights +
    /// LightProbeGroup grid, runs Progressive CPU Lightmapping.Bake() with AO ON & NonDirectional
    /// mode, and logs exact lightmap count and room dimensions.
    /// </summary>
    public static class LiminalityLevel0SceneBuilder
    {
        public const string LayoutJsonPath = "Assets/LiminalityPort/lvl0_1_layout.json";
        public const string MeshesDir = "Assets/LiminalityPort/Meshes";
        public const string TexturesDir = "Assets/LiminalityPort/Textures";
        public const string GeneratedMaterialsDir = "Assets/LiminalityPort/Materials";
        public const string GeneratedUv2Dir = "Assets/Generated/Level0/Meshes";
        public const string LightingSettingsAssetPath = "Assets/Generated/Level0/Level0_LightingSettings.asset";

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
            public Vector3 BoundsMin;
            public Vector3 BoundsMax;
        }

        public static BuildResultStats BuildAndBakeLevel0Scene(UnityEngine.SceneManagement.Scene targetScene, string scenePath)
        {
            if (!File.Exists(LayoutJsonPath))
            {
                throw new FileNotFoundException(
                    $"[T-104] Missing {LayoutJsonPath}. Run 'python3 /sdcard/Download/stage_t104_liminality.py' in Termux first and commit Assets/LiminalityPort/.");
            }

            Directory.CreateDirectory(GeneratedMaterialsDir);
            Directory.CreateDirectory(GeneratedUv2Dir);

            string json = File.ReadAllText(LayoutJsonPath);
            LayoutData layout = JsonUtility.FromJson<LayoutData>(json);
            if (layout == null || layout.objects == null || layout.objects.Length == 0)
            {
                throw new Exception($"[T-104] Failed to parse objects from {LayoutJsonPath}.");
            }

            // Force NormalMap import type on every texture referenced as _BumpMap
            EnsureNormalMapImportFlags(layout.materials);

            // Build fresh URP 17.7.0 materials (Simple Lit default for fast Adreno 618 shading + Baked Lightmaps!)
            Dictionary<string, Material> matMap = BuildUrpMaterials(layout.materials);

            // Cache meshes (with UV2 generated where missing)
            Dictionary<string, Mesh> rawMeshCache = new Dictionary<string, Mesh>();
            Dictionary<string, Mesh> uv2MeshCache = new Dictionary<string, Mesh>();
            int uv2GenCount = 0;

            GameObject root = new GameObject("Liminality_Level0_Baked");
            int placed = 0;
            int staticRenderers = 0;
            int totalSceneTris = 0;

            Material fallbackMat = matMap.Count > 0 ? FirstValue(matMap) : CreateFallbackSimpleLit();

            // Deduplicate Unity StaticBatchInfo submeshes (Combined_Mesh__root__scene__*.asset holds world-space vertices!)
            // Key = "meshFile|matId|castShadows" -> unique subMesh indices belonging to that exact world-space batch
            Dictionary<string, StaticBatchBucket> batchBuckets = new Dictionary<string, StaticBatchBucket>();

            foreach (ObjectEntry entry in layout.objects)
            {
                GameObject go = new GameObject(string.IsNullOrEmpty(entry.name) ? "L0_Obj" : entry.name);
                go.transform.SetParent(root.transform, false);
                go.transform.position = ArrToVec3(entry.pos, Vector3.zero);
                go.transform.rotation = ArrToQuat(entry.rot);
                go.transform.localScale = ArrToVec3(entry.scale, Vector3.one);

                bool isStatic = entry.isStatic || (entry.boxColliders != null && entry.boxColliders.Length > 0);
                bool isStaticBatchSubmesh = !string.IsNullOrEmpty(entry.meshFile)
                    && entry.subMeshCount > 0
                    && entry.meshFile.StartsWith("Combined_Mesh", StringComparison.OrdinalIgnoreCase);

                if (isStaticBatchSubmesh)
                {
                    // Collect submeshes only once per (meshFile, materialId) — NEVER duplicate the full Combined_Mesh!
                    int matSlots = entry.materialIds != null ? entry.materialIds.Length : 0;
                    for (int s = 0; s < entry.subMeshCount; s++)
                    {
                        int subIdx = entry.firstSubMesh + s;
                        string mid = s < matSlots ? entry.materialIds[s] : (matSlots > 0 ? entry.materialIds[0] : "");
                        string key = $"{entry.meshFile}|{mid}|{(entry.castShadows == 0 ? 0 : 1)}";
                        if (!batchBuckets.TryGetValue(key, out StaticBatchBucket bucket))
                        {
                            bucket = new StaticBatchBucket
                            {
                                MeshFile = entry.meshFile,
                                MaterialId = mid,
                                CastShadows = entry.castShadows != 0,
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
                        Mesh finalMesh = rawMesh;
                        if (isStatic)
                        {
                            finalMesh = EnsureUv2Mesh(entry.meshFile, rawMesh, uv2MeshCache, ref uv2GenCount);
                        }

                        MeshFilter mf = go.AddComponent<MeshFilter>();
                        mf.sharedMesh = finalMesh;

                        MeshRenderer mr = go.AddComponent<MeshRenderer>();
                        int matCount = Mathf.Max(1, entry.materialIds != null ? entry.materialIds.Length : 1);
                        Material[] assigned = new Material[matCount];
                        for (int m = 0; m < matCount; m++)
                        {
                            string mid = (entry.materialIds != null && m < entry.materialIds.Length) ? entry.materialIds[m] : "";
                            if (!string.IsNullOrEmpty(mid) && matMap.TryGetValue(mid, out Material resolved))
                                assigned[m] = resolved;
                            else
                                assigned[m] = fallbackMat;
                        }
                        mr.sharedMaterials = assigned;
                        mr.shadowCastingMode = entry.castShadows == 0 ? ShadowCastingMode.Off : ShadowCastingMode.On;
                        mr.receiveShadows = false;
                        totalSceneTris += finalMesh.triangles.Length / 3;

                        if (isStatic)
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
                    }
                    else
                    {
                        Debug.LogWarning($"[T-104] Could not load mesh '{entry.meshFile}' for '{entry.name}'.");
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

            // Emit ONE compact world-space static renderer per unique (Combined_Mesh, Material) bucket!
            int bucketIdx = 0;
            foreach (StaticBatchBucket bucket in batchBuckets.Values)
            {
                Mesh rawCombined = LoadMeshAsset(bucket.MeshFile, rawMeshCache);
                if (rawCombined == null)
                {
                    Debug.LogWarning($"[T-104] Missing combined mesh '{bucket.MeshFile}'.");
                    continue;
                }

                Mesh compacted = BuildCompactedWorldMesh(rawCombined, bucket.SubMeshIndices, $"L0_Batch_{bucketIdx}_{SanitizeName(bucket.MaterialId)}");
                if (compacted == null)
                {
                    Debug.LogError($"[T-104] Failed to compact '{bucket.MeshFile}' (readable={rawCombined.isReadable}, subMeshes={rawCombined.subMeshCount}, requested={bucket.SubMeshIndices.Count})!");
                    continue;
                }

                // Always persist compacted in-memory meshes to disk so Boot.unity never drops Missing Mesh refs!
                Mesh finalBatchMesh = EnsureUv2Mesh(compacted.name, compacted, uv2MeshCache, ref uv2GenCount);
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
                mr.sharedMaterial = (!string.IsNullOrEmpty(bucket.MaterialId) && matMap.TryGetValue(bucket.MaterialId, out Material bm)) ? bm : fallbackMat;
                mr.shadowCastingMode = bucket.CastShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                mr.receiveShadows = false;

                StaticEditorFlags flags = StaticEditorFlags.BatchingStatic
                    | StaticEditorFlags.ContributeGI
                    | StaticEditorFlags.ReflectionProbeStatic
                    | StaticEditorFlags.OccluderStatic
                    | StaticEditorFlags.OccludeeStatic;
                GameObjectUtility.SetStaticEditorFlags(batchGo, flags);
                mr.receiveGI = ReceiveGI.Lightmaps;

                totalSceneTris += finalBatchMesh.triangles.Length / 3;
                staticRenderers++;
                bucketIdx++;
            }
            Debug.Log($"[T-104] Deduplicated static batches={bucketIdx} | totalStaticRenderers={staticRenderers} | totalSceneTris={totalSceneTris:N0}");

            // Apply exact lvl0.1.unity RenderSettings
            ApplyRenderSettings(layout.renderSettings);

            // Place static Baked Lights matching lvl0.1.unity
            GameObject lightRoot = new GameObject("BakedLights_lvl0_1");
            lightRoot.transform.SetParent(root.transform, false);
            int bakedLights = 0;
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
                    lt.color = ArrToColor(le.color, Color.white);
                    lt.intensity = Mathf.Max(0.05f, le.intensity);
                    lt.range = Mathf.Max(1f, le.range);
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

            // Save scene to disk BEFORE baking so Unity persists Lightmap .exr + LightingData.asset next to Boot.unity
            if (!string.IsNullOrEmpty(scenePath))
            {
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(targetScene, scenePath);
            }

            // Configure LightingSettings and bake synchronously!
            LightingSettings ls = CreateOrUpdateLightingSettings();
            Lightmapping.lightingSettings = ls;
            Lightmapping.giWorkflowMode = Lightmapping.GIWorkflowMode.OnDemand;
            Lightmapping.Clear();

            Debug.Log($"[T-104] Starting Progressive CPU Lightmapping.Bake() | staticRenderers={staticRenderers} | bakedLights={bakedLights} | uv2Generated={uv2GenCount} ...");
            bool bakeOk = Lightmapping.Bake();
            int lmCount = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;
            Debug.Log($"[T-104] Lightmapping.Bake() completed (ok={bakeOk}) | lightmaps={lmCount}");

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
                BoundsMin = bMin,
                BoundsMax = bMax
            };

            AssetDatabase.SaveAssets();
            return stats;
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

        private static Dictionary<string, Material> BuildUrpMaterials(MaterialEntry[] entries)
        {
            Dictionary<string, Material> map = new Dictionary<string, Material>();
            if (entries == null) return map;

            HashSet<string> colorTexFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MaterialEntry e in entries)
            {
                if (!string.IsNullOrEmpty(e.mainTex)) colorTexFiles.Add(e.mainTex);
                if (!string.IsNullOrEmpty(e.emTex)) colorTexFiles.Add(e.emTex);
            }

            Shader simpleLit = Shader.Find("Universal Render Pipeline/Simple Lit");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (simpleLit == null) simpleLit = lit;

            foreach (MaterialEntry e in entries)
            {
                string matPath = $"{GeneratedMaterialsDir}/{e.id}.mat";
                Shader chosen = (e.metallic > 0.35f && lit != null) ? lit : simpleLit;
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null) mat = new Material(chosen);
                else mat.shader = chosen;

                Color baseCol = ArrToColor(e.baseColor, Color.white);
                mat.SetColor("_BaseColor", baseCol);
                mat.SetFloat("_Smoothness", Mathf.Clamp01(e.smoothness));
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
                        mat.SetFloat("_BumpScale", e.bumpScale);
                        mat.EnableKeyword("_NORMALMAP");
                    }
                }

                if (e.hasEmission)
                {
                    Color emCol = ArrToColor(e.emColor, Color.white);
                    mat.SetColor("_EmissionColor", emCol);
                    if (!string.IsNullOrEmpty(e.emTex))
                    {
                        Texture2D emTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexturesDir}/{e.emTex}");
                        if (emTex != null) mat.SetTexture("_EmissionMap", emTex);
                    }
                    mat.EnableKeyword("_EMISSION");
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                }
                else
                {
                    mat.DisableKeyword("_EMISSION");
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                }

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
                if (AssetDatabase.GetAssetPath(mat) == "") AssetDatabase.CreateAsset(mat, matPath);
                else EditorUtility.SetDirty(mat);
                map[e.id] = mat;
            }
            AssetDatabase.SaveAssets();
            return map;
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

        private static Mesh EnsureUv2Mesh(string meshKey, Mesh src, Dictionary<string, Mesh> uv2Cache, ref int generatedCount)
        {
            if (uv2Cache.TryGetValue(meshKey, out Mesh cached)) return cached;
            if (src.uv2 != null && src.uv2.Length == src.vertexCount && src.uv2.Length > 0)
            {
                uv2Cache[meshKey] = src;
                return src;
            }

            string safe = meshKey.Replace("BUILTIN:", "Builtin_").Replace(".", "_").Replace("/", "_");
            string outPath = $"{GeneratedUv2Dir}/{safe}_UV2.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(outPath);
            if (existing != null) AssetDatabase.DeleteAsset(outPath);

            Mesh clone = UnityEngine.Object.Instantiate(src);
            clone.name = $"{src.name}_UV2";
            try
            {
                Unwrapping.GenerateSecondaryUVSet(clone);
                AssetDatabase.CreateAsset(clone, outPath);
                generatedCount++;
                uv2Cache[meshKey] = clone;
                return clone;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[T-104] UV2 unwrap skipped for '{meshKey}' (readable={src.isReadable}): {ex.Message}");
                UnityEngine.Object.DestroyImmediate(clone);
                uv2Cache[meshKey] = src;
                return src;
            }
        }

        private static void ApplyRenderSettings(RenderSettingsData rs)
        {
            if (rs == null) return;
            RenderSettings.fog = rs.fog;
            RenderSettings.fogMode = rs.fogMode == 1 ? FogMode.Linear : (rs.fogMode == 2 ? FogMode.Exponential : FogMode.ExponentialSquared);
            RenderSettings.fogColor = ArrToColor(rs.fogColor, Color.gray);
            RenderSettings.fogDensity = rs.fogDensity;
            RenderSettings.fogStartDistance = rs.fogStart;
            RenderSettings.fogEndDistance = rs.fogEnd;

            RenderSettings.ambientMode = rs.ambientMode == 1 ? AmbientMode.Trilight : (rs.ambientMode == 3 ? AmbientMode.Flat : AmbientMode.Skybox);
            RenderSettings.ambientIntensity = rs.ambientIntensity;
            RenderSettings.ambientSkyColor = ArrToColor(rs.ambientSky, Color.black);
            RenderSettings.ambientEquatorColor = ArrToColor(rs.ambientEquator, new Color(0.114f, 0.125f, 0.133f));
            RenderSettings.ambientGroundColor = ArrToColor(rs.ambientGround, new Color(0.047f, 0.043f, 0.035f));
            RenderSettings.reflectionIntensity = rs.reflectionIntensity;
            RenderSettings.skybox = null;
        }

        private static void BuildLightProbeGrid(Transform parent, Vector3 bMin, Vector3 bMax)
        {
            GameObject go = new GameObject("Level0_LightProbes");
            go.transform.SetParent(parent, false);
            LightProbeGroup lpg = go.AddComponent<LightProbeGroup>();

            List<Vector3> probes = new List<Vector3>();
            float step = 6f;
            float y0 = bMin.y + 1.0f;
            float y1 = Mathf.Min(bMax.y - 0.5f, bMin.y + 2.4f);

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
            ls.directionalityMode = LightmapsMode.NonDirectional;
            ls.mixedBakeMode = MixedLightingMode.IndirectOnly;
            ls.lightmapResolution = 2.0f; // Fast, crisp 1-2x 1024 atlases for the deduplicated ~201x204m lvl0.1 labyrinth
            ls.lightmapMaxSize = 1024;
            ls.lightmapPadding = 4;
            ls.lightmapCompression = LightmapCompression.NormalQuality;
            ls.ao = true;
            ls.aoMaxDistance = 1.0f;
            ls.aoExponentIndirect = 1.0f;
            ls.aoExponentDirect = 0.5f;
            ls.maxBounces = 1;
            ls.directSampleCount = 8;
            ls.indirectSampleCount = 12;
            ls.environmentSampleCount = 8;
            ls.filteringMode = LightingSettings.FilterMode.Auto;
            // Disable external CPU denoisers so headless Linux CI Docker never segfaults
            ls.denoiserTypeDirect = LightingSettings.DenoiserType.None;
            ls.denoiserTypeIndirect = LightingSettings.DenoiserType.None;
            ls.denoiserTypeAO = LightingSettings.DenoiserType.None;
            ls.indirectScale = 0.55f; // Balanced between Light.lighting (0.1) and MYSET (1.0); m_BounceScale defaults to 1.0
            EditorUtility.SetDirty(ls);
            return ls;
        }

        private sealed class StaticBatchBucket
        {
            public string MeshFile;
            public string MaterialId;
            public bool CastShadows;
            public HashSet<int> SubMeshIndices;
        }

        private static Mesh BuildCompactedWorldMesh(Mesh src, HashSet<int> subMeshes, string assetName)
        {
            if (src == null || !src.isReadable || subMeshes == null || subMeshes.Count == 0) return null;

            Vector3[] srcVerts = src.vertices;
            Vector3[] srcNorms = src.normals;
            Vector4[] srcTans = src.tangents;
            Vector2[] srcUv0 = src.uv;
            Vector2[] srcUv2 = src.uv2;

            bool hasNorms = srcNorms != null && srcNorms.Length == srcVerts.Length;
            bool hasTans = srcTans != null && srcTans.Length == srcVerts.Length;
            bool hasUv0 = srcUv0 != null && srcUv0.Length == srcVerts.Length;
            bool hasUv2 = srcUv2 != null && srcUv2.Length == srcVerts.Length;

            Dictionary<int, int> remap = new Dictionary<int, int>();
            List<Vector3> outVerts = new List<Vector3>();
            List<Vector3> outNorms = new List<Vector3>();
            List<Vector4> outTans = new List<Vector4>();
            List<Vector2> outUv0 = new List<Vector2>();
            List<Vector2> outUv2 = new List<Vector2>();
            List<int> outTris = new List<int>();

            foreach (int subIdx in subMeshes)
            {
                if (subIdx < 0 || subIdx >= src.subMeshCount) continue;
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
                        if (hasUv2) outUv2.Add(srcUv2[oldIdx]);
                    }
                    outTris.Add(newIdx);
                }
            }

            if (outTris.Count < 3 || outVerts.Count == 0) return null;

            Mesh mesh = new Mesh
            {
                name = assetName,
                indexFormat = outVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(outVerts);
            if (hasNorms) mesh.SetNormals(outNorms);
            if (hasTans) mesh.SetTangents(outTans);
            if (hasUv0) mesh.SetUVs(0, outUv0);
            if (hasUv2) mesh.SetUVs(1, outUv2);
            mesh.SetTriangles(outTris, 0);
            if (!hasNorms) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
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
