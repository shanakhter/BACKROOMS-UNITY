using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityMeshSimplifier;
using Backrooms.Runtime.Level0;

namespace Backrooms.Editor
{
    /// <summary>
    /// Optimizes SKM_ClassAHazmat.fbx into a 3-tier bone-weight-preserving LODGroup prefab
    /// (LOD0 ~20k tris 4-bone, LOD1 ~9k tris 2-bone, LOD2 ~3.5k tris 2-bone) with shared
    /// URP Lit materials supporting MaterialPropertyBlock co-op tint slots 0-5.
    /// </summary>
    public static class HazmatOptimizer
    {
        public const string SourceFbxPath = "Assets/Resources/Models/Player/Hazmat/SKM_ClassAHazmat.fbx";
        public const string GeneratedMeshDir = "Assets/Resources/Models/Player/Hazmat/GeneratedLODs";
        public const string PrefabOutputPath = "Assets/Resources/Prefabs/Player/HazmatExplorer_CoOp.prefab";
        public const string SuitMatPath = "Assets/Resources/Art/Player/Hazmat/M_HazmatSuit.mat";
        public const string MaskMatPath = "Assets/Resources/Art/Player/Hazmat/M_HazmatMask.mat";

        public struct HazmatStats
        {
            public bool Built;
            public int OriginalTris;
            public int Lod0Tris;
            public int Lod1Tris;
            public int Lod2Tris;
            public string HeadOrVisorBonesFound;
        }

        [MenuItem("Backrooms/Optimize Class A Hazmat LOD Prefab")]
        public static HazmatStats BuildLodPrefab()
        {
            HazmatStats stats = new HazmatStats();
            GameObject sourceAsset = AssetDatabase.LoadAssetAtPath<GameObject>(SourceFbxPath);
            if (sourceAsset == null)
            {
                Debug.LogWarning($"[HazmatOptimizer] Source FBX not found at {SourceFbxPath}. Skipping LOD prefab build.");
                return stats;
            }

            Directory.CreateDirectory(GeneratedMeshDir);
            Directory.CreateDirectory(Path.GetDirectoryName(PrefabOutputPath) ?? "Assets/Resources/Prefabs/Player");

            Material suitMat = EnsurePbrMaterial(
                SuitMatPath,
                "Assets/Resources/Art/Player/Hazmat/HazmatSuit",
                smoothness: 1.0f,
                bumpScale: 1.0f);
            Material maskMat = EnsurePbrMaterial(
                MaskMatPath,
                "Assets/Resources/Art/Player/Hazmat/HazmatMask",
                smoothness: 1.0f,
                bumpScale: 1.0f);

            GameObject root = (GameObject)PrefabUtility.InstantiatePrefab(sourceAsset);
            root.name = "HazmatExplorer_CoOp";

            try
            {
                SkinnedMeshRenderer[] origSmrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (origSmrs.Length == 0)
                {
                    Debug.LogWarning("[HazmatOptimizer] No SkinnedMeshRenderer found inside SKM_ClassAHazmat.fbx.");
                    return stats;
                }

                // Detect Head / Hood / Visor bones for future True First-Person camera hiding
                List<string> headBones = new List<string>();
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    string ln = t.name.ToLowerInvariant();
                    if (ln.Contains("head") || ln.Contains("hood") || ln.Contains("visor") || ln.Contains("mask") || ln.Contains("neck"))
                    {
                        headBones.Add(t.name);
                    }
                }
                stats.HeadOrVisorBonesFound = string.Join(", ", headBones);

                int origTotalTris = 0;
                foreach (SkinnedMeshRenderer smr in origSmrs)
                {
                    if (smr.sharedMesh != null)
                        origTotalTris += smr.sharedMesh.triangles.Length / 3;
                }
                stats.OriginalTris = origTotalTris;

                // Target ratios relative to original mesh count so total character hits ~20k / 9k / 3.5k tris
                float q0 = origTotalTris > 0 ? Mathf.Clamp(20000f / origTotalTris, 0.25f, 1.0f) : 0.40f;
                float q1 = origTotalTris > 0 ? Mathf.Clamp(9000f / origTotalTris, 0.10f, 0.65f) : 0.18f;
                float q2 = origTotalTris > 0 ? Mathf.Clamp(3500f / origTotalTris, 0.04f, 0.35f) : 0.07f;

                List<Renderer> lod0R = new List<Renderer>();
                List<Renderer> lod1R = new List<Renderer>();
                List<Renderer> lod2R = new List<Renderer>();

                for (int i = 0; i < origSmrs.Length; i++)
                {
                    SkinnedMeshRenderer srcSmr = origSmrs[i];
                    Mesh srcMesh = srcSmr.sharedMesh;
                    if (srcMesh == null) continue;

                    bool isMask = srcSmr.name.ToLowerInvariant().Contains("mask") ||
                                  srcSmr.name.ToLowerInvariant().Contains("glass") ||
                                  srcSmr.name.ToLowerInvariant().Contains("visor") ||
                                  (srcSmr.sharedMaterial != null && srcSmr.sharedMaterial.name.ToLowerInvariant().Contains("mask"));
                    Material assignedMat = isMask ? maskMat : suitMat;

                    // Build LOD0 / LOD1 / LOD2 meshes using UnityMeshSimplifier (preserves bone weights & UV seams!)
                    Mesh m0 = SimplifySkinned(srcMesh, q0, $"Hazmat_{i}_LOD0");
                    Mesh m1 = SimplifySkinned(srcMesh, q1, $"Hazmat_{i}_LOD1");
                    Mesh m2 = SimplifySkinned(srcMesh, q2, $"Hazmat_{i}_LOD2");

                    stats.Lod0Tris += m0.triangles.Length / 3;
                    stats.Lod1Tris += m1.triangles.Length / 3;
                    stats.Lod2Tris += m2.triangles.Length / 3;

                    // Assign LOD0 in-place on original SMR
                    srcSmr.sharedMesh = m0;
                    srcSmr.sharedMaterial = assignedMat;
                    srcSmr.quality = SkinQuality.Bone4;
                    srcSmr.updateWhenOffscreen = false;
                    srcSmr.gameObject.name = $"{srcSmr.name}_LOD0";
                    lod0R.Add(srcSmr);

                    // Clone lightweight sibling SMRs sharing exact skeleton bones & rootBone
                    lod1R.Add(CreateLodSibling(srcSmr, m1, assignedMat, SkinQuality.Bone2, "_LOD1"));
                    lod2R.Add(CreateLodSibling(srcSmr, m2, assignedMat, SkinQuality.Bone2, "_LOD2"));
                }

                LODGroup lodGroup = root.GetComponent<LODGroup>();
                if (lodGroup == null)
                {
                    lodGroup = root.AddComponent<LODGroup>();
                }
                LOD[] lods = new LOD[3];
                lods[0] = new LOD(0.35f, lod0R.ToArray());
                lods[1] = new LOD(0.14f, lod1R.ToArray());
                lods[2] = new LOD(0.02f, lod2R.ToArray());
                lodGroup.SetLODs(lods);
                lodGroup.RecalculateBounds();

                if (root.GetComponent<HazmatSlotTint>() == null)
                {
                    root.AddComponent<HazmatSlotTint>();
                }

                // Ensure root stands roughly ~1.8m human scale with feet at y = 0
                Bounds b = CalculateCombinedBounds(root);
                if (b.size.y > 0.01f && (b.size.y < 0.5f || b.size.y > 4.0f))
                {
                    float scale = 1.82f / b.size.y;
                    root.transform.localScale *= scale;
                }

                PrefabUtility.SaveAsPrefabAsset(root, PrefabOutputPath);
                AssetDatabase.SaveAssets();
                stats.Built = true;

                Debug.Log(
                    $"[HazmatOptimizer] Built {PrefabOutputPath} | origTris={stats.OriginalTris} | " +
                    $"LOD0={stats.Lod0Tris} | LOD1={stats.Lod1Tris} | LOD2={stats.Lod2Tris} | " +
                    $"head/visor bones=[{stats.HeadOrVisorBonesFound}]");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            return stats;
        }

        private static SkinnedMeshRenderer CreateLodSibling(
            SkinnedMeshRenderer src,
            Mesh mesh,
            Material mat,
            SkinQuality quality,
            string suffix)
        {
            GameObject go = new GameObject(src.name.Replace("_LOD0", "") + suffix);
            go.transform.SetParent(src.transform.parent, false);
            go.transform.localPosition = src.transform.localPosition;
            go.transform.localRotation = src.transform.localRotation;
            go.transform.localScale = src.transform.localScale;

            SkinnedMeshRenderer smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.sharedMaterial = mat;
            smr.bones = src.bones;
            smr.rootBone = src.rootBone;
            smr.localBounds = src.localBounds;
            smr.quality = quality;
            smr.updateWhenOffscreen = false;
            return smr;
        }

        private static Mesh SimplifySkinned(Mesh src, float quality, string assetName)
        {
            string outPath = $"{GeneratedMeshDir}/{assetName}.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(outPath);
            if (existing != null)
            {
                AssetDatabase.DeleteAsset(outPath);
            }

            Mesh result;
            if (quality >= 0.99f)
            {
                result = UnityEngine.Object.Instantiate(src);
            }
            else
            {
                MeshSimplifier simplifier = new MeshSimplifier();
                simplifier.Initialize(src);
                simplifier.SimplificationOptions = new SimplificationOptions
                {
                    PreserveBorderEdges = true,
                    PreserveUVSeamEdges = true,
                    PreserveUVFoldoverEdges = false,
                    PreserveSurfaceCurvature = false,
                    EnableSmartLink = true,
                    VertexLinkDistance = double.Epsilon,
                    MaxIterationCount = 100,
                    Agressiveness = 7.0,
                    ManualUVComponentCount = false
                };
                simplifier.SimplifyMesh(quality);
                result = simplifier.ToMesh();
            }

            result.name = assetName;
            result.RecalculateBounds();
            AssetDatabase.CreateAsset(result, outPath);
            return result;
        }

        private static Material EnsurePbrMaterial(string matPath, string texPrefix, float smoothness, float bumpScale)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(urpLit);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = urpLit;
            }

            Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Albedo.png");
            Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Normal.png");
            Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(texPrefix + "_Mask.png");

            mat.SetColor("_BaseColor", Color.white);
            if (albedo != null) mat.SetTexture("_BaseMap", albedo);
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }
            if (mask != null)
            {
                mat.SetTexture("_MetallicGlossMap", mask);
                mat.SetFloat("_Smoothness", smoothness);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Bounds CalculateCombinedBounds(GameObject root)
        {
            SkinnedMeshRenderer[] smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Bounds b = new Bounds(root.transform.position, Vector3.zero);
            bool init = false;
            foreach (SkinnedMeshRenderer s in smrs)
            {
                if (!init)
                {
                    b = s.bounds;
                    init = true;
                }
                else
                {
                    b.Encapsulate(s.bounds);
                }
            }
            return b;
        }
    }
}
