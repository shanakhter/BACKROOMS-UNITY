using System;
using UnityEditor;
using UnityEngine;

namespace Backrooms.Editor
{
    /// <summary>
    /// T-107 texture import pipeline (100% pure Liminality assets only):
    /// - mipMapBias = 0.0f across all textures to keep carpet moire rings eliminated.
    /// - anisoLevel = 16, Trilinear filtering, mipmaps ON, ASTC_4x4 (quality 100) for key
    ///   architectural surfaces and ASTC_6x6 (quality 50) for props/UI/dirt masks.
    /// </summary>
    public sealed class BackroomsAssetImportPostprocessor : AssetPostprocessor
    {
        private const string LiminalityTexRoot = "Assets/LiminalityPort/Textures/";
        private const string ArtRoot = "Assets/Resources/Art/";
        private const string PlayerTexRoot = "Assets/Resources/Models/Player/Textures/";
        private const string PlayerModelRoot = "Assets/Resources/Models/Player/Hazmat_NBC_";
        private const string Hi8UiRoot = "Assets/Resources/UI/Hi8/";
        private const string AppIconRoot = "Assets/Art/AppIcon/";
        private const string MobilityProRoot = "Assets/Art/Animations/MobilityPro/";

        public override uint GetVersion() => 7u;

        private void OnPreprocessModel()
        {
            string normPath = assetPath.Replace('\\', '/');
            if (normPath.StartsWith(MobilityProRoot, StringComparison.OrdinalIgnoreCase))
            {
                ModelImporter animImp = (ModelImporter)assetImporter;
                bool isMasterAvatar = normPath.EndsWith("/SK_Mannequin.fbx", StringComparison.OrdinalIgnoreCase);
                animImp.animationType = ModelImporterAnimationType.Human;
                animImp.materialImportMode = ModelImporterMaterialImportMode.None;
                animImp.importCameras = false;
                animImp.importLights = false;
                animImp.importBlendShapes = false;
                animImp.isReadable = false;
                animImp.meshCompression = ModelImporterMeshCompression.High;
                if (isMasterAvatar)
                {
                    animImp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    animImp.importAnimation = false;
                }
                else
                {
                    animImp.importAnimation = true;
                    animImp.animationCompression = ModelImporterAnimationCompression.Optimal;
                }
                return;
            }

            if (!normPath.StartsWith(PlayerModelRoot, StringComparison.OrdinalIgnoreCase))
                return;

            ModelImporter mi = (ModelImporter)assetImporter;
            // Keep ImportStandard so Blender material slot names (GAS_MASK, HAZMAT_SUIT, HAZMAT_SUIT_Glass) survive for URP remapping!
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            mi.isReadable = false;
            mi.animationType = ModelImporterAnimationType.Generic;
            mi.maxBonesPerVertex = 4;
            mi.importBlendShapes = false;
            mi.importCameras = false;
            mi.importLights = false;
            mi.meshCompression = ModelImporterMeshCompression.Medium;
        }

        private void OnPreprocessTexture()
        {
            string normPath = assetPath.Replace('\\', '/');
            bool isHi8Ui = normPath.StartsWith(Hi8UiRoot, StringComparison.OrdinalIgnoreCase);
            bool isAppIcon = normPath.StartsWith(AppIconRoot, StringComparison.OrdinalIgnoreCase);
            if (isHi8Ui || isAppIcon)
            {
                TextureImporter uiImp = (TextureImporter)assetImporter;
                uiImp.textureType = TextureImporterType.Default;
                uiImp.sRGBTexture = true;
                uiImp.alphaIsTransparency = isHi8Ui || normPath.EndsWith("_FG.png", StringComparison.OrdinalIgnoreCase);
                uiImp.wrapMode = TextureWrapMode.Clamp;
                uiImp.filterMode = FilterMode.Bilinear;
                uiImp.mipmapEnabled = false;
                uiImp.isReadable = false;
                uiImp.maxTextureSize = isAppIcon ? 1024 : 128;
                TextureImporterPlatformSettings uiAndroid = uiImp.GetPlatformTextureSettings("Android");
                uiAndroid.name = "Android";
                uiAndroid.overridden = true;
                uiAndroid.maxTextureSize = isAppIcon ? 1024 : 128;
                uiAndroid.format = isAppIcon ? TextureImporterFormat.RGBA32 : TextureImporterFormat.ASTC_4x4;
                uiAndroid.textureCompression = isAppIcon ? TextureImporterCompression.Uncompressed : TextureImporterCompression.Compressed;
                uiAndroid.compressionQuality = 100;
                uiImp.SetPlatformTextureSettings(uiAndroid);
                return;
            }

            bool isLiminality = normPath.StartsWith(LiminalityTexRoot, StringComparison.OrdinalIgnoreCase);
            bool isArt = normPath.StartsWith(ArtRoot, StringComparison.OrdinalIgnoreCase);
            bool isPlayer = normPath.StartsWith(PlayerTexRoot, StringComparison.OrdinalIgnoreCase);
            if (!isLiminality && !isArt && !isPlayer)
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
                          lowName.EndsWith("_metallicsmooth.png") ||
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
                                 lowName.Contains("roof") || lowName.Contains("tile") ||
                                 lowName.Contains("enduit");

            importer.anisoLevel = isArchSurface ? 16 : (isPlayer ? 8 : 4);
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            importer.mipMapBias = 0f;
            importer.streamingMipmaps = false;
            importer.isReadable = false;

            int maxSize = isPlayer ? (isMask ? 1024 : 2048)
                : ((isLiminality && !isArchSurface && lowPath.Contains("sign")) ? 512 : 1024);
            importer.maxTextureSize = maxSize;

            TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
            android.name = "Android";
            android.overridden = true;
            android.maxTextureSize = maxSize;
            android.format = (isArchSurface || isPlayer) ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
            android.compressionQuality = (isArchSurface || isPlayer) ? 100 : 50;
            android.textureCompression = TextureImporterCompression.Compressed;
            android.allowsAlphaSplitting = false;
            importer.SetPlatformTextureSettings(android);
        }
    }
}
