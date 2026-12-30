using System;
using UnityEngine;
using UnityEngine.AI;

namespace Backrooms.Runtime.World
{
    /// <summary>
    /// Stores pre-baked NonDirectional lightmap bindings, standalone NavMeshData,
    /// portal bitmask (N=1, E=2, S=4, W=8), and swappable lit/dark renderer groups
    /// directly on each 24m x 24m Macro-Chunk prefab.
    /// Zero runtime shadow cost; zero per-frame allocations.
    /// </summary>
    public sealed class PrefabLightmapData : MonoBehaviour
    {
        [Serializable]
        public struct RendererLightmapEntry
        {
            public Renderer renderer;
            public int localTexIndex;
            public Vector4 lightmapScaleOffset;
        }

        [Header("Chunk Metadata")]
        public int archetypeIndex; // 1..10
        public string chunkId = "MC_01";
        public int openMask; // N=1, E=2, S=4, W=8
        public bool isExitChunk;

        [Header("Pre-Baked Lightmaps (NonDirectional, Uncompressed)")]
        public Texture2D[] lightmapColorTextures;
        public RendererLightmapEntry[] rendererEntries;

        [Header("Pre-Baked Standalone NavMesh")]
        public NavMeshData navMeshData;

        [Header("Blackout Swap Groups (SRP-Batcher Safe)")]
        public Renderer[] ceilingDiffusers;
        public Renderer[] litWallRenderers;
        public Renderer[] litFloorRenderers;
        public Renderer[] litRoofRenderers;

        [Header("Spatial Audio Anchors")]
        public Vector3[] humLocalPositions;

        [Header("Exit Vestibule (MC_10 Only)")]
        public Transform exitDoorPivot;
        public Collider exitDoorCollider;
        public Transform exitDoorInteractTarget;
        public Renderer exitLoneDiffuser;
        public Vector3 exitDraftLocalPos = new Vector3(0f, 1.5f, -6f);

        private bool _isLit = true;

        public bool IsLit => _isLit;

        public void ApplyLightmaps(int globalLightmapOffset)
        {
            if (rendererEntries == null)
                return;

            for (int i = 0; i < rendererEntries.Length; i++)
            {
                RendererLightmapEntry e = rendererEntries[i];
                if (e.renderer != null)
                {
                    e.renderer.lightmapIndex = globalLightmapOffset + e.localTexIndex;
                    e.renderer.lightmapScaleOffset = e.lightmapScaleOffset;
                }
            }
        }

        public void SetLitState(
            bool lit,
            UnityEngine.Material diffuserLit,
            UnityEngine.Material diffuserDark,
            UnityEngine.Material wallLit,
            UnityEngine.Material wallDark,
            UnityEngine.Material floorLit,
            UnityEngine.Material floorDark,
            UnityEngine.Material roofLit,
            UnityEngine.Material roofDark)
        {
            if (_isLit == lit)
                return;
            _isLit = lit;

            SwapArray(ceilingDiffusers, lit ? diffuserLit : diffuserDark);
            SwapArray(litWallRenderers, lit ? wallLit : wallDark);
            SwapArray(litFloorRenderers, lit ? floorLit : floorDark);
            SwapArray(litRoofRenderers, lit ? roofLit : roofDark);
        }

        public void ForceExitLoneLight(bool lit, UnityEngine.Material diffuserLit, UnityEngine.Material diffuserDark)
        {
            if (exitLoneDiffuser != null)
            {
                UnityEngine.Material mat = lit ? diffuserLit : diffuserDark;
                if (mat != null) exitLoneDiffuser.sharedMaterial = mat;
            }
        }

        private static void SwapArray(Renderer[] arr, UnityEngine.Material target)
        {
            if (arr == null || target == null)
                return;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] != null)
                    arr[i].sharedMaterial = target;
            }
        }
    }
}
