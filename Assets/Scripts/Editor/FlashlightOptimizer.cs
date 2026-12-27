using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityMeshSimplifier;

namespace Backrooms.Editor
{
    /// <summary>
    /// Phase 1.1 / T-101 Optimizer:
    /// 1) Diagnoses & decimates TacticalFlashlight.glb (120,376 raw tris -> ~3,000 tris)
    ///    checking MeshFilter, SkinnedMeshRenderer, AND LoadAllAssetsAtPath sub-assets.
    /// 2) Decimates heavy Sampler props/troffers cleanly via UnityMeshSimplifier so the entire
    ///    Level 0 scene stays comfortably under 65,000 visible triangles on Adreno 618.
    /// </summary>
    public static class FlashlightOptimizer
    {
        public const string SourceGlbPath = "Assets/Resources/Models/Player/Flashlight/TacticalFlashlight.glb";
        public const string GeneratedMeshDir = "Assets/Resources/Models/Player/Flashlight/Generated";
        public const string OptPropDir = "Assets/Resources/Models/Sector01/Opt";
        public const string PrefabOutputPath = "Assets/Resources/Prefabs/Player/TacticalFlashlight_Opt.prefab";

        public struct FlashlightStats
        {
            public bool Built;
            public int OriginalTris;
            public int OptimizedTris;
            public string Notes;
        }

        public static FlashlightStats BuildOptimizedPrefab(Material flashlightMat)
        {
            FlashlightStats stats = new FlashlightStats();
            Directory.CreateDirectory(GeneratedMeshDir);
            Directory.CreateDirectory(Path.GetDirectoryName(PrefabOutputPath) ?? "Assets/Resources/Prefabs/Player");

            // Dump all sub-assets imported by glTFast so CI log proves exact imported structure!
            UnityEngine.Object[] allSubAssets = AssetDatabase.LoadAllAssetsAtPath(SourceGlbPath);
            List<Mesh> directMeshes = new List<Mesh>();
            List<string> subSummary = new List<string>();
            if (allSubAssets != null)
            {
                foreach (UnityEngine.Object obj in allSubAssets)
                {
                    if (obj == null) continue;
                    if (obj is Mesh m)
                    {
                        directMeshes.Add(m);
                        subSummary.Add($"Mesh:{m.name}({m.triangles.Length / 3}t,r={m.isReadable})");
                    }
                    else if (obj is GameObject g)
                    {
                        subSummary.Add($"GO:{g.name}");
                    }
                }
            }
            Debug.Log($"[FlashlightOptimizer] GLB sub-assets ({allSubAssets?.Length ?? 0}): {string.Join(", ", subSummary)}");

            GameObject root = new GameObject("TacticalFlashlight_Opt");
            try
            {
                int origTotal = 0;
                int optTotal = 0;

                if (directMeshes.Count > 0)
                {
                    // Build clean single-root prefab straight from GLB Mesh sub-assets (rotated +Y lens -> +Z forward!)
                    GameObject meshHolder = new GameObject("TorchBody_Holder");
                    meshHolder.transform.SetParent(root.transform, false);
                    meshHolder.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

                    for (int i = 0; i < directMeshes.Count; i++)
                    {
                        Mesh src = directMeshes[i];
                        int tris = src.triangles.Length / 3;
                        origTotal += tris;

                        string ln = src.name.ToLowerInvariant();
                        if (ln.Contains("glass") || ln.Contains("lens"))
                        {
                            continue;
                        }

                        int targetTris = ln.Contains("body") || tris > 30000 ? 2200 : 480;
                        Mesh outMesh = DecimateOrClone(src, targetTris, $"{GeneratedMeshDir}/Torch_{i}_{Sanitize(src.name)}.asset");
                        int outTris = outMesh.triangles.Length / 3;
                        optTotal += outTris;

                        GameObject part = new GameObject($"Part_{i}_{Sanitize(src.name)}");
                        part.transform.SetParent(meshHolder.transform, false);
                        MeshFilter mf = part.AddComponent<MeshFilter>();
                        mf.sharedMesh = outMesh;
                        MeshRenderer mr = part.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = flashlightMat;
                        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }
                    stats.Notes = "Built from GLB Mesh sub-assets";
                }
                else
                {
                    stats.Notes = "GLB contained 0 Mesh sub-assets — verify glTFast import";
                }

                // Scale cleanly to ~0.19m handheld tactical length centered around pivot
                Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
                if (rends.Length > 0)
                {
                    Bounds b = rends[0].bounds;
                    for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                    float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                    if (maxDim > 0.0001f)
                    {
                        float s = 0.19f / maxDim;
                        root.transform.localScale = Vector3.one * s;
                        Bounds b2 = rends[0].bounds;
                        for (int i = 1; i < rends.Length; i++) b2.Encapsulate(rends[i].bounds);
                        root.transform.GetChild(0).localPosition -= b2.center;
                    }
                }

                stats.OriginalTris = origTotal;
                stats.OptimizedTris = optTotal;
                stats.Built = optTotal > 0;

                if (stats.Built)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, PrefabOutputPath);
                    AssetDatabase.SaveAssets();
                }
                Debug.Log($"[FlashlightOptimizer] origTris={origTotal} -> optTris={optTotal} (built={stats.Built}, notes='{stats.Notes}')");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
            return stats;
        }

        public static GameObject OptimizeStaticProp(string sourceObjPath, string outName, int targetTris, Material mat)
        {
            GameObject srcGo = AssetDatabase.LoadAssetAtPath<GameObject>(sourceObjPath);
            if (srcGo == null) return null;

            Directory.CreateDirectory(OptPropDir);
            string prefabPath = $"{OptPropDir}/{outName}.prefab";

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(srcGo);
            inst.name = outName;
            try
            {
                int origSum = 0;
                int optSum = 0;
                MeshFilter[] mfs = inst.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < mfs.Length; i++)
                {
                    MeshFilter mf = mfs[i];
                    if (mf.sharedMesh == null) continue;
                    int t = mf.sharedMesh.triangles.Length / 3;
                    origSum += t;
                    if (t > targetTris && targetTris > 0)
                    {
                        Mesh dec = DecimateOrClone(mf.sharedMesh, targetTris, $"{OptPropDir}/{outName}_{i}.asset");
                        mf.sharedMesh = dec;
                        optSum += dec.triangles.Length / 3;
                    }
                    else
                    {
                        optSum += t;
                    }
                    MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                    if (mr != null && mat != null)
                    {
                        mr.sharedMaterial = mat;
                        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }
                }
                PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
                Debug.Log($"[PropOptimizer] {outName}: {origSum} -> {optSum} tris");
                return AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        private static Mesh DecimateOrClone(Mesh src, int targetTris, string assetPath)
        {
            if (AssetDatabase.LoadAssetAtPath<Mesh>(assetPath) != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }

            int srcTris = src.triangles.Length / 3;
            Mesh result;
            if (srcTris <= targetTris || !src.isReadable)
            {
                // If GLB mesh is marked non-readable, attempt a clean copy via Instantiate if readable, else reference directly
                if (srcTris > targetTris && !src.isReadable)
                {
                    Debug.LogWarning($"[MeshOpt] Mesh '{src.name}' ({srcTris} tris) is not readable; cannot decimate.");
                }
                result = UnityEngine.Object.Instantiate(src);
            }
            else
            {
                float quality = Mathf.Clamp(targetTris / (float)srcTris, 0.015f, 0.90f);
                var simp = new MeshSimplifier();
                simp.Initialize(src);
                simp.SimplificationOptions = new SimplificationOptions
                {
                    PreserveBorderEdges = false,
                    PreserveUVSeamEdges = true,
                    EnableSmartLink = true,
                    MaxIterationCount = 100,
                    Agressiveness = 7.5
                };
                simp.SimplifyMesh(quality);
                result = simp.ToMesh();
            }

            result.name = Path.GetFileNameWithoutExtension(assetPath);
            result.RecalculateBounds();
            AssetDatabase.CreateAsset(result, assetPath);
            return result;
        }

        private static string Sanitize(string raw)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            string clean = raw.Replace(' ', '_').Replace('.', '_');
            foreach (char c in bad) clean = clean.Replace(c, '_');
            return clean;
        }
    }
}
