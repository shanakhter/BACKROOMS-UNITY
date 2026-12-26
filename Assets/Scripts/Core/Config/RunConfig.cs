using System;

namespace Backrooms.Core.Config
{
    public enum GameModeType : byte
    {
        Story = 0,
        Endless = 1,
        Sandbox = 2,
        CoopMultiplayer = 3
    }

    public enum SectorBiome : byte
    {
        OfficeLevelZero = 0,      // Ch.1: Yellow damp office breach (Level 0)
        ShowroomEcho = 1,         // Ch.2: Distorted furniture/memory wing
        OverflowSublevel = 2,     // Ch.3: Flooded utility & drainage tunnels
        HaldaneSurveillance = 3,  // Ch.4: 1991 Haldane CCTV & observation wing
        FloorUnlisted = 4,        // Ch.5: Non-Euclidean Threshold abyss finale
        PoolroomsDlc = 5          // Optional Phase 6 / DLC Pack 01: Tiled aquatic sub-level
    }

    public enum LightingPreset : byte
    {
        FluorescentNormal = 0,
        BrownoutFlicker = 1,
        EmergencyBlackout = 2
    }

    public enum AnomalyIntensity : byte
    {
        Off = 0,
        Low = 1,
        Normal = 2,
        High = 3
    }

    [Serializable]
    public sealed class RunConfig
    {
        public string ChapterId = "endless_random";
        public GameModeType Mode = GameModeType.Endless;
        public SectorBiome Biome = SectorBiome.OfficeLevelZero;
        public int Seed = 199104;
        public int SectorDepth = 1;
        public int ExpectedPlayerCount = 1;

        public bool EntitiesEnabled = true;
        public bool InfiniteFlashlightBattery = false;
        public AnomalyIntensity AnomalyLevel = AnomalyIntensity.Normal;
        public LightingPreset Lighting = LightingPreset.FluorescentNormal;

        // Widescreen gameplay; 4:3 strictly for Blender/archival cutscenes & tapes
        public bool EnableIntroCutscene4x3 = false;

        public int GetRequiredBreakerCount()
        {
            int clampedPlayers = ExpectedPlayerCount < 1 ? 1 : (ExpectedPlayerCount > 6 ? 6 : ExpectedPlayerCount);
            if (clampedPlayers <= 2) return 2;
            if (clampedPlayers <= 4) return 3;
            return 4;
        }

        public static RunConfig CreateCoopRun(int seed, int maxPlayers, SectorBiome biome = SectorBiome.OfficeLevelZero)
        {
            int clamped = maxPlayers < 2 ? 2 : (maxPlayers > 6 ? 6 : maxPlayers);
            return new RunConfig
            {
                ChapterId = "coop_expedition",
                Mode = GameModeType.CoopMultiplayer,
                Biome = biome,
                Seed = seed,
                SectorDepth = 1,
                ExpectedPlayerCount = clamped,
                EntitiesEnabled = true,
                AnomalyLevel = AnomalyIntensity.Normal,
                Lighting = LightingPreset.FluorescentNormal,
                EnableIntroCutscene4x3 = false
            };
        }
    }
}
