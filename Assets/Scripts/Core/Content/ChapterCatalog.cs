using System;
using System.Collections.Generic;
using Backrooms.Core.Config;

namespace Backrooms.Core.Content
{
    public enum ContentPackTier : byte
    {
        BaseCampaign = 0,
        FreeDlc = 1,
        PaidExpansion = 2,
        SequelEpisode = 3
    }

    [Serializable]
    public sealed class ChapterDescriptor
    {
        public string ChapterId;
        public string PackId;
        public int SortOrder;
        public string Title;
        public string ArchivalTapeLabel;
        public string BlenderIntroVideoKey; // Resources/Video/Cutscenes/... (4:3 Blender MP4)
        public ContentPackTier Tier;
        public SectorBiome Biome;
        public int FixedSeed;
        public int EstimatedMinutes;
        public LightingPreset DefaultLighting;
        public AnomalyIntensity DefaultAnomalyLevel;
        public string AddressablesPackKey;

        public RunConfig ToRunConfig()
        {
            return new RunConfig
            {
                ChapterId = ChapterId,
                Mode = GameModeType.Story,
                Biome = Biome,
                Seed = FixedSeed,
                SectorDepth = SortOrder,
                ExpectedPlayerCount = 1,
                EntitiesEnabled = true,
                InfiniteFlashlightBattery = false,
                AnomalyLevel = DefaultAnomalyLevel,
                Lighting = DefaultLighting,
                EnableIntroCutscene4x3 = true
            };
        }
    }

    public interface IContentCatalog
    {
        IReadOnlyList<ChapterDescriptor> GetAllChapters();
        bool TryGetChapter(string chapterId, out ChapterDescriptor chapter);
        bool RegisterExternalChapter(ChapterDescriptor chapter);
    }

    public sealed class BaseCampaignCatalog : IContentCatalog
    {
        private readonly List<ChapterDescriptor> _chapters = new List<ChapterDescriptor>();
        private readonly Dictionary<string, ChapterDescriptor> _byId = new Dictionary<string, ChapterDescriptor>(StringComparer.OrdinalIgnoreCase);

        public BaseCampaignCatalog()
        {
            RegisterInternal(new ChapterDescriptor
            {
                ChapterId = "ch01_the_seam",
                PackId = "base_unlisted",
                SortOrder = 1,
                Title = "Chapter 1: The Seam",
                ArchivalTapeLabel = "TAPE 01 | NOV 14 1991 | LEVEL 0",
                BlenderIntroVideoKey = "Video/Cutscenes/Ch01_Intro_TheSeam",
                Tier = ContentPackTier.BaseCampaign,
                Biome = SectorBiome.OfficeLevelZero,
                FixedSeed = 199101,
                EstimatedMinutes = 35,
                DefaultLighting = LightingPreset.FluorescentNormal,
                DefaultAnomalyLevel = AnomalyIntensity.Low,
                AddressablesPackKey = "base_install"
            });

            RegisterInternal(new ChapterDescriptor
            {
                ChapterId = "ch02_showroom_echo",
                PackId = "base_unlisted",
                SortOrder = 2,
                Title = "Chapter 2: The Showroom Echo",
                ArchivalTapeLabel = "TAPE 02 | NOV 14 1991 | MEMORY WING",
                BlenderIntroVideoKey = "Video/Cutscenes/Ch02_Tape_Showroom",
                Tier = ContentPackTier.BaseCampaign,
                Biome = SectorBiome.ShowroomEcho,
                FixedSeed = 199102,
                EstimatedMinutes = 40,
                DefaultLighting = LightingPreset.FluorescentNormal,
                DefaultAnomalyLevel = AnomalyIntensity.Normal,
                AddressablesPackKey = "base_install"
            });

            RegisterInternal(new ChapterDescriptor
            {
                ChapterId = "ch03_the_overflow",
                PackId = "base_unlisted",
                SortOrder = 3,
                Title = "Chapter 3: The Overflow",
                ArchivalTapeLabel = "TAPE 03 | NOV 15 1991 | DRAINAGE SUBLEVEL",
                BlenderIntroVideoKey = "Video/Cutscenes/Ch03_Tape_Overflow",
                Tier = ContentPackTier.BaseCampaign,
                Biome = SectorBiome.OverflowSublevel,
                FixedSeed = 199103,
                EstimatedMinutes = 45,
                DefaultLighting = LightingPreset.BrownoutFlicker,
                DefaultAnomalyLevel = AnomalyIntensity.Normal,
                AddressablesPackKey = "base_install"
            });

            RegisterInternal(new ChapterDescriptor
            {
                ChapterId = "ch04_listening_floor",
                PackId = "base_unlisted",
                SortOrder = 4,
                Title = "Chapter 4: The Listening Floor",
                ArchivalTapeLabel = "TAPE 04 | NOV 15 1991 | HALDANE WING",
                BlenderIntroVideoKey = "Video/Cutscenes/Ch04_Tape_HaldaneAudit",
                Tier = ContentPackTier.BaseCampaign,
                Biome = SectorBiome.HaldaneSurveillance,
                FixedSeed = 199104,
                EstimatedMinutes = 45,
                DefaultLighting = LightingPreset.BrownoutFlicker,
                DefaultAnomalyLevel = AnomalyIntensity.High,
                AddressablesPackKey = "base_install"
            });

            RegisterInternal(new ChapterDescriptor
            {
                ChapterId = "ch05_floor_unlisted",
                PackId = "base_unlisted",
                SortOrder = 5,
                Title = "Chapter 5: Floor Unlisted",
                ArchivalTapeLabel = "TAPE 05 | NOV 16 1991 | THRESHOLD",
                BlenderIntroVideoKey = "Video/Cutscenes/Ch05_Outro_Unlisted",
                Tier = ContentPackTier.BaseCampaign,
                Biome = SectorBiome.FloorUnlisted,
                FixedSeed = 199105,
                EstimatedMinutes = 40,
                DefaultLighting = LightingPreset.EmergencyBlackout,
                DefaultAnomalyLevel = AnomalyIntensity.High,
                AddressablesPackKey = "base_install"
            });
        }

        public IReadOnlyList<ChapterDescriptor> GetAllChapters() => _chapters;

        public bool TryGetChapter(string chapterId, out ChapterDescriptor chapter)
        {
            if (string.IsNullOrWhiteSpace(chapterId))
            {
                chapter = null;
                return false;
            }
            return _byId.TryGetValue(chapterId, out chapter);
        }

        public bool RegisterExternalChapter(ChapterDescriptor chapter)
        {
            if (chapter == null || string.IsNullOrWhiteSpace(chapter.ChapterId))
            {
                return false;
            }

            if (_byId.ContainsKey(chapter.ChapterId))
            {
                return false;
            }

            RegisterInternal(chapter);
            _chapters.Sort((a, b) => a.SortOrder.CompareTo(b.SortOrder));
            return true;
        }

        private void RegisterInternal(ChapterDescriptor chapter)
        {
            _chapters.Add(chapter);
            _byId[chapter.ChapterId] = chapter;
        }
    }
}
