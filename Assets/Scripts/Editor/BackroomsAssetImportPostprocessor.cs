using System;
using UnityEditor;
using UnityEngine;

namespace Backrooms.Editor
{
    /// <summary>
    /// Enforces mobile-friendly ASTC 6x6 compression, mipmaps, color spaces, and anisotropy
    /// across Assets/LiminalityPort/Textures/ (direct T-104 Level 0 textures) and legacy
    /// Assets/Resources/Art/ paths. Normal maps are tagged cleanly.
    /// </summary>
    public sealed class BackroomsAssetImportPostprocessor : AssetPostprocessor
    {
        private const string LiminalityTexRoot = "Assets/LiminalityPort/Textures/";
        private const string ArtRoot = "Assets/Resources/Art/";

        // Bump version so cached CI Library reimports textures with ASTC 4x4 + Aniso 16 + Trilinear + mipMapBias
        public override uint GetVersion() => 2u;

        private void OnPreprocessTexture()
        {
            string normPath = assetPath.Replace('\\', '/');
            bool isLiminality = normPath.StartsWith(LiminalityTexRoot, StringComparison.OrdinalIgnoreCase);
            bool isArt = normPath.StartsWith(ArtRoot, StringComparison.OrdinalIgnoreCase);
            if (!isLiminality && !isArt)
            {
                return;
            }

            TextureImporter importer = (TextureImporter)assetImporter;
            string fileName = System.IO.Path.GetFileName(normPath);
            string lowName = fileName.ToLowerInvariant();
            string lowPath = normPath.ToLowerInvariant();

            bool isNormal = lowName.Contains("_normal") || lowName.Contains("normalmap") ||
                            lowName.Contains("_nm") || lowName.Contains("_bump") ||
                            lowName.EndsWith("_n.png") || lowName.EndsWith("_n.tga") || lowName.EndsWith("_n.jpg");
            bool isMask = lowName.EndsWith("_mask.png") || lowName.EndsWith("_metallicgloss.png") ||
                          lowName.EndsWith("_ao.png") || lowName.EndsWith("_roughness.png") ||
                          lowName.EndsWith("_metallic.png");

            if (isNormal)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
                importer.convertToNormalmap = false;
            }
            else if (isMask)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
            }
            else
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
            }

            importer.wrapMode = TextureWrapMode.Repeat;
            bool isArchSurface = lowName.Contains("carpet") || lowName.Contains("carplvl") ||
                                 lowName.Contains("ground") || lowName.Contains("floor") ||
                                 lowName.Contains("wall") || lowName.Contains("ceiling") ||
                                 lowName.Contains("roof") || lowName.Contains("tile");
            importer.anisoLevel = isArchSurface ? 16 : 4;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            // Subtle negative mip bias keeps distant corridors & carpet crisp instead of dropping to mushy low-res mips
            importer.mipMapBias = isArchSurface ? (isNormal ? -0.15f : -0.35f) : 0f;
            importer.streamingMipmaps = false;
            importer.isReadable = false;

            int maxSize = (isLiminality && !isArchSurface && lowPath.Contains("sign")) ? 512 : 1024;
            importer.maxTextureSize = maxSize;

            TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
            android.name = "Android";
            android.overridden = true;
            android.maxTextureSize = maxSize;
            android.format = isArchSurface ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
            android.compressionQuality = isArchSurface ? 100 : 50;
            android.textureCompression = TextureImporterCompression.Compressed;
            android.allowsAlphaSplitting = false;
            importer.SetPlatformTextureSettings(android);
        }
    }
}
