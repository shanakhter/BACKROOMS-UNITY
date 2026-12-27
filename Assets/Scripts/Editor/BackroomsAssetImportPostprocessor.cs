using System;
using UnityEditor;
using UnityEngine;

namespace Backrooms.Editor
{
    /// <summary>
    /// Enforces consistent PBR import settings, color spaces, wrap modes, anisotropy,
    /// and Android ASTC 6x6 compression across all textures under Assets/Resources/Art/.
    /// Also sets sensible mobile mesh import flags under Assets/Resources/Models/.
    /// </summary>
    public sealed class BackroomsAssetImportPostprocessor : AssetPostprocessor
    {
        private const string ArtRoot = "Assets/Resources/Art/";
        private const string ModelsRoot = "Assets/Resources/Models/";

        private void OnPreprocessTexture()
        {
            string normPath = assetPath.Replace('\\', '/');
            if (!normPath.StartsWith(ArtRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            TextureImporter importer = (TextureImporter)assetImporter;
            string fileName = System.IO.Path.GetFileName(normPath);
            string lowName = fileName.ToLowerInvariant();
            string lowPath = normPath.ToLowerInvariant();

            bool isNormal = lowName.EndsWith("_normal.png") || lowName.EndsWith("_normal.jpg") || lowName.EndsWith("_normalgl.png");
            bool isMask = lowName.EndsWith("_mask.png") || lowName.EndsWith("_metallicgloss.png") ||
                          lowName.EndsWith("_height.png") || lowName.EndsWith("_ao.png") ||
                          lowName.EndsWith("_roughness.png") || lowName.EndsWith("_metallic.png");
            bool isDecal = lowPath.Contains("/decals/");
            bool isCookie = lowPath.Contains("/cookies/") || lowName.Contains("cookie");
            bool isDustFx = lowPath.Contains("/fx/") || lowName.Contains("dustmote");
            bool isOutletOrTinyProp = lowPath.Contains("/outlets/") || lowPath.Contains("/tiny/");
            bool isBaseboard = lowName.Contains("baseboard");
            bool isHazmatAlbedo = lowPath.Contains("/hazmat/") && lowName.Contains("albedo");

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

            if (isDustFx)
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaIsTransparency = true;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.anisoLevel = 1;
            }
            else if (isDecal)
            {
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.anisoLevel = 2;
            }
            else if (isCookie)
            {
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.anisoLevel = 1;
            }
            else
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                bool isArchSurface = lowName.Contains("carpet") || lowName.Contains("wallpaper") || lowName.Contains("ceiling");
                importer.anisoLevel = isArchSurface ? 4 : 2;
            }

            importer.mipmapEnabled = !isDustFx;
            importer.streamingMipmaps = false;
            importer.isReadable = false;

            int maxSize = 1024;
            if (isDustFx) maxSize = 64;
            else if (isBaseboard) maxSize = 256;
            else if (isCookie) maxSize = 512;
            else if (isOutletOrTinyProp) maxSize = 512;
            else if (isHazmatAlbedo) maxSize = 1024;

            importer.maxTextureSize = maxSize;

            TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
            android.name = "Android";
            android.overridden = true;
            android.maxTextureSize = maxSize;
            android.format = TextureImporterFormat.ASTC_6x6;
            android.compressionQuality = 50;
            android.textureCompression = TextureImporterCompression.Compressed;
            android.allowsAlphaSplitting = false;
            importer.SetPlatformTextureSettings(android);
        }

        private void OnPreprocessModel()
        {
            string normPath = assetPath.Replace('\\', '/');
            if (!normPath.StartsWith(ModelsRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ModelImporter importer = (ModelImporter)assetImporter;
            string lowPath = normPath.ToLowerInvariant();
            bool isHazmat = lowPath.Contains("/hazmat/");

            // HazmatOptimizer needs readable mesh data for UnityMeshSimplifier bone-preserving LOD generation.
            importer.isReadable = isHazmat;
            importer.meshCompression = isHazmat ? ModelImporterMeshCompression.Off : ModelImporterMeshCompression.Medium;
            importer.optimizeMeshPolygons = !isHazmat;
            importer.optimizeMeshVertices = !isHazmat;
            importer.importBlendShapes = false;
            importer.importVisibility = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.addCollider = false;
        }
    }
}
