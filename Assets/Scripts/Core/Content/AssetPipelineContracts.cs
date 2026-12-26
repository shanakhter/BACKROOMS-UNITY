using System;
using System.Collections.Generic;

namespace Backrooms.Core.Content
{
    public enum HumanAssetCategory : byte
    {
        PbrMaterialSet = 0,
        HandcraftedModularKit = 1,
        HandcraftedProp = 2,
        FpsArmsAndAnimations = 3,
        SculptedEntityRig = 4,
        CoopCharacterRig = 5,
        RealAudioClip = 6,
        ArtistVfxPrefab = 7,
        BlenderRenderedVideo4x3 = 8
    }

    [Serializable]
    public sealed class AssetSlotSpec
    {
        public string SlotId;
        public HumanAssetCategory Category;
        public string ResourcesKey;
        public string Description;
        public bool RequiredForShip;
    }

    /// <summary>
    /// Canonical registry of human-crafted asset slots.
    /// Enforces our Zero AI-Slop law: code loads real CEO-supplied PBR materials,
    /// Blender meshes, paid FPS animation rigs, VFX, audio, and 4:3 videos from known keys
    /// instead of faking them procedurally.
    /// </summary>
    public static class AssetSlotCatalog
    {
        public const string L0WallpaperBase = "Art/Sector01/L0_Wallpaper";
        public const string L0CarpetBase = "Art/Sector01/L0_Carpet";
        public const string L0CeilingBase = "Art/Sector01/L0_Ceiling";
        public const string L0FluorescentHumAudio = "Audio/Ambience/Fluorescent_Hum_Loop";
        public const string FpsArmsRigKey = "Models/Player/FPS_Arms_Rig";
        public const string StalkerRigKey = "Models/Entities/Stalker_Rigged";
        public const string CoopHazmatRigKey = "Models/Characters/Haldane_Hazmat_Coop";

        public static IReadOnlyList<AssetSlotSpec> GetCoreSlots()
        {
            return new[]
            {
                new AssetSlotSpec
                {
                    SlotId = "PBR_L0_WALLPAPER",
                    Category = HumanAssetCategory.PbrMaterialSet,
                    ResourcesKey = L0WallpaperBase,
                    Description = "Authentic Level 0 yellow wallpaper PBR set (_Albedo, _Normal, _Mask)",
                    RequiredForShip = true
                },
                new AssetSlotSpec
                {
                    SlotId = "PBR_L0_CARPET",
                    Category = HumanAssetCategory.PbrMaterialSet,
                    ResourcesKey = L0CarpetBase,
                    Description = "Authentic damp office carpet PBR set (_Albedo, _Normal, _Mask)",
                    RequiredForShip = true
                },
                new AssetSlotSpec
                {
                    SlotId = "PBR_L0_CEILING",
                    Category = HumanAssetCategory.PbrMaterialSet,
                    ResourcesKey = L0CeilingBase,
                    Description = "Authentic drop-ceiling acoustic grid PBR set (_Albedo, _Normal)",
                    RequiredForShip = true
                },
                new AssetSlotSpec
                {
                    SlotId = "AUD_L0_FLUORESCENT_HUM",
                    Category = HumanAssetCategory.RealAudioClip,
                    ResourcesKey = L0FluorescentHumAudio,
                    Description = "Real recorded seamless mono fluorescent ballast buzz loop",
                    RequiredForShip = true
                },
                new AssetSlotSpec
                {
                    SlotId = "RIG_FPS_ARMS",
                    Category = HumanAssetCategory.FpsArmsAndAnimations,
                    ResourcesKey = FpsArmsRigKey,
                    Description = "Paid/custom rigged FPS arms + full human animation set",
                    RequiredForShip = true
                },
                new AssetSlotSpec
                {
                    SlotId = "MOD_STALKER",
                    Category = HumanAssetCategory.SculptedEntityRig,
                    ResourcesKey = StalkerRigKey,
                    Description = "Sculpted & rigged Stalker entity with real animations",
                    RequiredForShip = true
                },
                new AssetSlotSpec
                {
                    SlotId = "MOD_COOP_HAZMAT",
                    Category = HumanAssetCategory.CoopCharacterRig,
                    ResourcesKey = CoopHazmatRigKey,
                    Description = "1991 Haldane yellow hazmat Co-op avatar rig",
                    RequiredForShip = true
                }
            };
        }
    }
}
