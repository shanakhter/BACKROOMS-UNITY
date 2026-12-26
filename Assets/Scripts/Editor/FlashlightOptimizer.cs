using System.IO;
using UnityEditor;
using UnityEngine;
using UnityMeshSimplifier;

namespace Backrooms.Editor
{
    /// <summary>
    /// Decimates the imported 02_Tactical_Flashlight.glb (120,376 raw tris) down to
    /// ~4,800 tris for 60 FPS mobile rendering on Adreno 618, normalizes +Y lens to +Z,
    /// and binds our external 1024px URP Lit anodized metal PBR textures.
    /// </summary>
    public static class FlashlightOptimizer
    {
        public const string SourceGlbPath = "Assets/Resources/Models/Player/Flashlight/TacticalFlashlight.glb";
        public const string GeneratedMeshDir = "Assets/Resources/Models/Player/Flashlight/Generated";
        public const string PrefabOutputPath = "Assets/Resources/Prefabs/Player/TacticalFlashlight_Opt.prefab";

        public struct FlashlightStats
        {
            public bool Built;
            public int OriginalTris;
            public int OptimizedTris;
        }

        public static FlashlightStats BuildOptimizedPrefab(Material flashlightMat)
        {
            FlashlightStats stats = new FlashlightStats();
            GameObject srcAsset = AssetDatabase.LoadAssetAtPath<GameObject>(SourceGlbPath);
            if (srcAsset == null)
            {
                Debug.LogWarning($"[FlashlightOptimizer] GLB not found at {SourceGlbPath} (glTFast import may have failed or asset missing).");
                return stats;
            }

            Directory.CreateDirectory(GeneratedMeshDir);
            Directory.CreateDirectory(Path.GetDirectoryName(PrefabOutputPath) ?? "Assets/Resources/Prefabs/Player");

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(srcAsset);
            inst.name = "TacticalFlashlight_Opt";

            try
            {
                // Rotate root so +Y glass lens (y=0.245) faces +Z forward cleanly
                inst.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                MeshFilter[] filters = inst.GetComponentsInChildren<MeshFilter>(true);
                int origTotal = 0;
                int optTotal = 0;

                foreach (MeshFilter mf in filters)
                {
                    if (mf.sharedMesh == null) continue;
                    int tris = mf.sharedMesh.triangles.Length / 3;
                    origTotal += tris;

                    // Skip clear cover glass mesh (we mount a crisp emissive lens disc at front bezel)
                    if (mf.name.ToLowerInvariant().Contains("glass"))
                    {
                        MeshRenderer gr = mf.GetComponent<MeshRenderer>();
                        if (gr != null) gr.enabled = false;
                        continue;
                    }

                    MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                    if (mr != null && flashlightMat != null)
                    {
                        mr.sharedMaterial = flashlightMat;
                        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }

                    Mesh sourceMesh = mf.sharedMesh;
                    if (tris > 1200 && sourceMesh.isReadable)
                    {
                        float targetTris = mf.name.ToLowerInvariant().Contains("body") ? 3600f : 650f;
                        float quality = Mathf.Clamp(targetTris / tris, 0.03f, 0.5f);
                        string meshPath = $"{GeneratedMeshDir}/Torch_{Sanitize(mf.name)}.asset";
                        if (AssetDatabase.LoadAssetAtPath<Mesh>(meshPath) != null)
                        {
                            AssetDatabase.DeleteAsset(meshPath);
                        }

                        var simp = new MeshSimplifier();
                        simp.Initialize(sourceMesh);
                        simp.SimplificationOptions = new SimplificationOptions
                        {
                            PreserveBorderEdges = false,
                            PreserveUVSeamEdges = true,
                            EnableSmartLink = true,
                            MaxIterationCount = 100,
                            Agressiveness = 7.0
                        };
                        simp.SimplifyMesh(quality);
                        Mesh decimated = simp.ToMesh();
                        decimated.name = $"Torch_{Sanitize(mf.name)}";
                        decimated.RecalculateBounds();
                        AssetDatabase.CreateAsset(decimated, meshPath);
                        mf.sharedMesh = decimated;
                        optTotal += decimated.triangles.Length / 3;
                    }
                    else
                    {
                        optTotal += tris;
                    }
                }

                // Scale cleanly to ~0.19m handheld tactical length
                Renderer[] rends = inst.GetComponentsInChildren<Renderer>(true);
                if (rends.Length > 0)
                {
                    Bounds b = rends[0].bounds;
                    for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                    float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                    if (maxDim > 0.0001f)
                    {
                        inst.transform.localScale *= (0.19f / maxDim);
                    }
                }

                stats.OriginalTris = origTotal;
                stats.OptimizedTris = optTotal;

                PrefabUtility.SaveAsPrefabAsset(inst, PrefabOutputPath);
                AssetDatabase.SaveAssets();
                stats.Built = true;
                Debug.Log($"[FlashlightOptimizer] Built {PrefabOutputPath} | origTris={origTotal} -> optTris={optTotal}");
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }

            return stats;
        }

        private static string Sanitize(string raw)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            string clean = raw.Replace(' ', '_');
            foreach (char c in bad) clean = clean.Replace(c, '_');
            return clean;
        }
    }
}
