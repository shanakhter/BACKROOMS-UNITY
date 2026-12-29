using System;
using UnityEditor;
using UnityEngine;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-106 texture import pipeline:
    /// - mipMapBias = 0.0f across all textures to eliminate concentric carpet moire rings.
    /// - anisoLevel = 16, Trilinear filtering, mipmaps ON, ASTC_4x4 (quality 100) for key
    ///   architectural surfaces and ASTC_6x6 (quality 50) for props/UI/dirt masks.
    /// </summary>
    public sealed class BackroomsAssetImportPostprocessor : AssetPostprocessor
    {
        private const string LiminalityTexRoot = "Assets/LiminalityPort/Textures/";
        private const string GeneratedTexRoot = "Assets/Generated/UnlistedL0/Textures/";
        private const string ArtRoot = "Assets/Resources/Art/";

        public override uint GetVersion() => 3u;

        private void OnPreprocessTexture()
        {
            string normPath = assetPath.Replace('\\', '/');
            bool isLiminality = normPath.StartsWith(LiminalityTexRoot, StringComparison.OrdinalIgnoreCase);
            bool isGenerated = normPath.StartsWith(GeneratedTexRoot, StringComparison.OrdinalIgnoreCase);
            bool isArt = normPath.StartsWith(ArtRoot, StringComparison.OrdinalIgnoreCase);
            if (!isLiminality && !isGenerated && !isArt)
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

            bool isCard = isGenerated && (lowName.Contains("card_") || lowName.Contains("chalk_") || lowName.Contains("exit_") || lowName.Contains("note_") || lowName.Contains("log_") || lowName.Contains("tag_") || lowName.Contains("arrows_") || lowName.Contains("pencil_"));
            importer.wrapMode = isCard ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;

            bool isArchSurface = lowName.Contains("carpet") || lowName.Contains("carplvl") ||
                                 lowName.Contains("ground") || lowName.Contains("floor") ||
                                 lowName.Contains("wall") || lowName.Contains("ceiling") ||
                                 lowName.Contains("roof") || lowName.Contains("tile") ||
                                 lowName.Contains("enduit") || lowName.Contains("tideline");

            importer.anisoLevel = isArchSurface ? 16 : 4;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            // T-106: reset to 0.0f so fine carpet weave never aliases into concentric moire rings
            importer.mipMapBias = 0f;
            importer.streamingMipmaps = false;
            importer.isReadable = false;

            int maxSize = (isLiminality && !isArchSurface && lowPath.Contains("sign")) ? 512 : (isCard ? 512 : 1024);
            importer.maxTextureSize = maxSize;

            TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
            android.name = "Android";
            android.overridden = true;
            android.maxTextureSize = maxSize;
            android.format = (isArchSurface || isCard) ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
            android.compressionQuality = (isArchSurface || isCard) ? 100 : 50;
            android.textureCompression = TextureImporterCompression.Compressed;
            android.allowsAlphaSplitting = false;
            importer.SetPlatformTextureSettings(android);
        }
    }
}
