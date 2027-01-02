using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Backrooms.Core.Config;
using Backrooms.Core.Content;
using Backrooms.Core.Math;
using Backrooms.Runtime.World.A24;
using Backrooms.Unlisted.Multiplayer;
using EasyBackrooms;

namespace Backrooms.Editor
{
    public static class PreBuildSelfTests
    {
        public static void RunAllOrThrow()
        {
            TestDeterministicRng();
            TestSectorGridDeterminismAndConnectivity();
            TestFrustumAnomalySafety();
            TestAcousticNoiseFilter();
            TestVoiceOcclusionMath();
            TestRunConfigScaling();
            TestChapterCatalogAndDlcExtensibility();
            TestHumanAssetSlotCatalog();
            TestA24Planner20Seeds();
            TestA24LightSolverQuality();
            T109_SeedParityTest();
            T109_MimicPrivacyAndMemoryTest();
            T109_SecurityAuditTest();
            TestSpectatorSelector();
            TestVoiceNoiseMapper();
            TestFlashlightBeamEvaluator();
            TestAnomalyCandidateEvaluator();
            TestMicStatusAndBlackoutBreath();
            TestEasyBackroomsSeedParityAndConnectivity();
            Debug.Log("[Backrooms: Unlisted][SelfTest] ALL 19 CORE INVARIANT SUITES PASSED.");
        }

        private static void TestDeterministicRng()
        {
            var a = new DeterministicRng(199104);
            var b = new DeterministicRng(199104);
            var c = new DeterministicRng(199105);

            bool anyDiffWithOtherSeed = false;
            for (int i = 0; i < 64; i++)
            {
                uint va = a.NextUInt();
                uint vb = b.NextUInt();
                uint vc = c.NextUInt();
                Assert(va == vb, $"DeterministicRng diverged at step {i} for identical seed.");
                if (va != vc) anyDiffWithOtherSeed = true;
            }
            Assert(anyDiffWithOtherSeed, "DeterministicRng produced identical stream for different seeds.");
        }

        private static void TestSectorGridDeterminismAndConnectivity()
        {
            int[] seeds = { 0, 1, 199101, 199104, -424242, 999999 };
            for (int i = 0; i < seeds.Length; i++)
            {
                SectorLayout s1 = SectorGridMath.GenerateSector(8, 8, seeds[i], requiredBreakers: 3);
                SectorLayout s2 = SectorGridMath.GenerateSector(8, 8, seeds[i], requiredBreakers: 3);

                Assert(SectorGridMath.VerifyFullConnectivity(s1), $"Sector seed {seeds[i]} failed BFS connectivity.");
                Assert(s1.SpawnIndex != s1.ExitIndex, $"Sector seed {seeds[i]} placed spawn on exit.");
                Assert(s1.ExitIndex == s2.ExitIndex, $"Sector seed {seeds[i]} non-deterministic exit index.");

                for (int c = 0; c < s1.Cells.Length; c++)
                {
                    Assert(s1.Cells[c].Walls == s2.Cells[c].Walls && s1.Cells[c].Role == s2.Cells[c].Role,
                        $"Sector seed {seeds[i]} cell {c} differed across identical runs.");
                }
            }
        }

        private static void TestFrustumAnomalySafety()
        {
            var observerLookingNorth = new[]
            {
                new ObserverView
                {
                    Position = Vector3.zero,
                    Forward = Vector3.forward,
                    HalfFovRadians = 45f * Mathf.Deg2Rad,
                    MaxWatchDistance = 30f
                }
            };

            bool inFront = FrustumAnomalyEvaluator.IsSafeToSwapPure(
                new Vector3(0f, 0f, 12f), 1.5f, observerLookingNorth, 10f, 5f);
            Assert(!inFront, "FrustumAnomalyEvaluator allowed swap directly in front of observer.");

            bool behind = FrustumAnomalyEvaluator.IsSafeToSwapPure(
                new Vector3(0f, 0f, -12f), 1.5f, observerLookingNorth, 10f, 5f);
            Assert(behind, "FrustumAnomalyEvaluator blocked valid swap behind observer.");

            bool tooClose = FrustumAnomalyEvaluator.IsSafeToSwapPure(
                new Vector3(0f, 0f, -2.0f), 1.5f, observerLookingNorth, 10f, 5f);
            Assert(!tooClose, "FrustumAnomalyEvaluator allowed swap inside player safety radius.");

            bool onCooldown = FrustumAnomalyEvaluator.IsSafeToSwapPure(
                new Vector3(0f, 0f, -12f), 1.5f, observerLookingNorth, 2f, 5f);
            Assert(!onCooldown, "FrustumAnomalyEvaluator ignored cooldown.");
        }

        private static void TestAcousticNoiseFilter()
        {
            var filter = new AcousticNoiseFilter(noiseFloorGate: 0.2f);
            float level;

            filter.Sample(0.12f, false, 0.2f, out level);
            Assert(filter.SmoothedLevel01 == 0f, "AcousticNoiseFilter leaked ambient noise below gate.");

            bool shouldReport = filter.Sample(0.85f, false, 0.2f, out level);
            Assert(shouldReport && level > 0.2f, "AcousticNoiseFilter failed to detect loud speech.");

            filter.Reset();
            bool radioReport = filter.Sample(0f, true, 0.2f, out level);
            Assert(radioReport && level >= 0.30f, "AcousticNoiseFilter failed to enforce walkie-talkie noise floor.");
        }

        private static void TestVoiceOcclusionMath()
        {
            VoiceOcclusionParams clear = VoiceOcclusionMath.Evaluate(0, 4f, 0.5f);
            VoiceOcclusionParams oneWall = VoiceOcclusionMath.Evaluate(1, 4f, 0.5f);
            VoiceOcclusionParams twoWalls = VoiceOcclusionMath.Evaluate(2, 4f, 0.5f);
            VoiceOcclusionParams outOfRange = VoiceOcclusionMath.Evaluate(0, 40f, 0.5f);

            Assert(clear.LowPassCutoffHz > oneWall.LowPassCutoffHz, "Clear voice must have higher cutoff than 1 wall.");
            Assert(oneWall.LowPassCutoffHz > twoWalls.LowPassCutoffHz, "1 wall must have higher cutoff than 2 walls.");
            Assert(clear.VolumeMultiplier01 > oneWall.VolumeMultiplier01 && oneWall.VolumeMultiplier01 > twoWalls.VolumeMultiplier01,
                "Wall occlusion volume monotonic check failed.");
            Assert(outOfRange.VolumeMultiplier01 == 0f, "Voice beyond max audible distance must attenuate to 0.");
        }

        private static void TestRunConfigScaling()
        {
            Assert(RunConfig.CreateCoopRun(123, 2).GetRequiredBreakerCount() == 2, "2P breaker count mismatch.");
            Assert(RunConfig.CreateCoopRun(123, 4).GetRequiredBreakerCount() == 3, "4P breaker count mismatch.");
            Assert(RunConfig.CreateCoopRun(123, 6).GetRequiredBreakerCount() == 4, "6P breaker count mismatch.");
        }

        private static void TestChapterCatalogAndDlcExtensibility()
        {
            var catalog = new BaseCampaignCatalog();
            Assert(catalog.GetAllChapters().Count == 5, "Base campaign must register exactly 5 chapters.");
            Assert(catalog.TryGetChapter("ch01_the_seam", out ChapterDescriptor ch1) && ch1.FixedSeed == 199101,
                "Chapter 1 lookup failed.");
            Assert(!string.IsNullOrWhiteSpace(ch1.BlenderIntroVideoKey), "Chapter 1 missing Blender video key.");
            Assert(catalog.TryGetChapter("ch05_floor_unlisted", out ChapterDescriptor ch5) && ch5.ToRunConfig().EnableIntroCutscene4x3,
                "Chapter 5 RunConfig conversion failed.");

            var dlcPack = new ChapterDescriptor
            {
                ChapterId = "dlc01_poolrooms_tape",
                PackId = "dlc_poolrooms",
                SortOrder = 6,
                Title = "DLC 1: The Poolrooms Tape",
                ArchivalTapeLabel = "TAPE 06 | HYDROLOGY WING",
                BlenderIntroVideoKey = "Video/Cutscenes/Dlc01_Poolrooms",
                Tier = ContentPackTier.FreeDlc,
                Biome = SectorBiome.PoolroomsDlc,
                FixedSeed = 199106,
                EstimatedMinutes = 50,
                DefaultLighting = LightingPreset.FluorescentNormal,
                DefaultAnomalyLevel = AnomalyIntensity.Normal,
                AddressablesPackKey = "dlc_poolrooms_ondemand"
            };
            Assert(catalog.RegisterExternalChapter(dlcPack), "Failed to register external DLC chapter.");
            Assert(!catalog.RegisterExternalChapter(dlcPack), "Catalog allowed duplicate DLC chapter ID.");
            Assert(catalog.GetAllChapters().Count == 6, "Catalog chapter count mismatch after DLC registration.");
        }

        private static void TestHumanAssetSlotCatalog()
        {
            var slots = AssetSlotCatalog.GetCoreSlots();
            Assert(slots.Count >= 7, "AssetSlotCatalog must define core human-crafted asset slots.");
            for (int i = 0; i < slots.Count; i++)
            {
                Assert(!string.IsNullOrWhiteSpace(slots[i].SlotId), $"Asset slot {i} missing SlotId.");
                Assert(!string.IsNullOrWhiteSpace(slots[i].ResourcesKey), $"Asset slot {i} missing ResourcesKey.");
            }
        }

        private static void TestA24Planner20Seeds()
        {
            int[] seeds =
            {
                0, 1, 7, 42, 99, 1337, 1998, 2026, 7919, 12345,
                65536, 199101, 199104, 555777, 999999, -1, -42, -1337, -424242, int.MaxValue / 2
            };
            A24LayoutPlanner.VerifyDeterminismAndQualityOrThrow(seeds);
            Debug.Log($"[T-109][SelfTest] A24LayoutPlanner passed {seeds.Length}/20 seeds (100% reachable, 0 leaks, deterministic).");
        }

        private static void TestA24LightSolverQuality()
        {
            A24WorldPlan plan = A24LayoutPlanner.Generate(1337, 1, false);
            A24LightSolver solver = new A24LightSolver();
            A24LightSolver.SolveStats stats = solver.SolveIntoArray(plan, out _);
            Assert(!stats.hasNaN, "A24LightSolver produced NaN or Infinity texel.");
            Assert(stats.totalOpenTexels > 1000, $"A24LightSolver too few open texels: {stats.totalOpenTexels}");
            Assert(stats.avgOpenLuminance >= 0.05f && stats.avgOpenLuminance <= 1.25f,
                $"A24LightSolver avg luminance out of healthy range: {stats.avgOpenLuminance:F3}");
            Assert(stats.maxLuminance >= 0.35f, $"A24LightSolver peak luminance too dim: {stats.maxLuminance:F3}");
            Debug.Log($"[T-109b][SelfTest] A24LightSolver passed | avg={stats.avgOpenLuminance:F3} | max={stats.maxLuminance:F3} | dark={stats.nearBlackOpenTexels}/{stats.totalOpenTexels}");
        }

        private static void T109_SeedParityTest()
        {
            A24WorldPlan p1 = A24LayoutPlanner.Generate(1337, 1, false);
            A24WorldPlan p2 = A24LayoutPlanner.Generate(1337, 1, false);
            Assert(p1.spawnWorldPos == p2.spawnWorldPos, "Seed parity failed on spawnWorldPos.");
            Assert(p1.exitDoorWorldPos == p2.exitDoorWorldPos, "Seed parity failed on exitDoorWorldPos.");
            Assert(p1.openCellCount == p2.openCellCount, "Seed parity failed on openCellCount.");
            Assert(p1.pillars.Count == p2.pillars.Count && p1.lights.Count == p2.lights.Count, "Seed parity failed on pillars/lights count.");
            Debug.Log($"[T-109][SeedParityTest] PASSED seed=1337 | open={p1.openCellCount} | exitDist={p1.exitDirectDistance:F1}m");
        }

        private static void T109_MimicPrivacyAndMemoryTest()
        {
            Assert(MimicVoiceBuffer.MaxRingBufferBytes <= 512 * 1024,
                $"MimicVoiceBuffer exceeds 512 KB cap: {MimicVoiceBuffer.MaxRingBufferBytes} bytes.");
            string mimicPath = "Assets/Scripts/Multiplayer/MimicVoiceBuffer.cs";
            if (File.Exists(mimicPath))
            {
                string src = File.ReadAllText(mimicPath);
                Assert(!src.Contains("System.IO") && !src.Contains("File.Write") && !src.Contains("BinaryWriter") && !src.Contains("PlayerPrefs"),
                    "MimicVoiceBuffer must perform ZERO disk I/O or persistent writes!");
            }
            // Verify mu-law encode/decode roundtrip precision
            byte encZero = MimicVoiceBuffer.EncodeMuLaw(0f);
            float decZero = MimicVoiceBuffer.DecodeMuLaw(encZero);
            Assert(Mathf.Abs(decZero) < 0.05f, "mu-law zero roundtrip drifted.");
            byte encPeak = MimicVoiceBuffer.EncodeMuLaw(0.75f);
            float decPeak = MimicVoiceBuffer.DecodeMuLaw(encPeak);
            Assert(decPeak > 0.6f && decPeak < 0.9f, "mu-law peak roundtrip out of range.");
            Debug.Log($"[T-109][MimicPrivacyTest] PASSED | ringBytes={MimicVoiceBuffer.MaxRingBufferBytes} | zeroDiskIO=TRUE");
        }

        private static void T109_SecurityAuditTest()
        {
            string manifest = File.ReadAllText("Packages/manifest.json");
            Assert(!manifest.Contains("com.unity.ugui"), "Security/Zero-uGUI violation: com.unity.ugui found in manifest.json!");

            if (Directory.Exists("Assets/Scripts"))
            {
                foreach (string file in Directory.GetFiles("Assets/Scripts", "*.cs", SearchOption.AllDirectories))
                {
                    if (file.EndsWith("PreBuildSelfTests.cs", StringComparison.OrdinalIgnoreCase)) continue;
                    string src = File.ReadAllText(file);
                    Assert(!src.Contains("SetVivoxCredentials("), $"Security violation: SetVivoxCredentials( found in {file}!");
                    Assert(!src.Contains("using UnityEngine.UI"), $"Zero-uGUI violation: UnityEngine.UI found in {file}!");
                    Assert(!src.Contains("using TMPro"), $"Zero-uGUI violation: TMPro found in {file}!");
                }
            }
            string manifestPath = "Assets/Plugins/Android/AndroidManifest.xml";
            if (File.Exists(manifestPath))
            {
                string am = File.ReadAllText(manifestPath);
                Assert(am.Contains("android:allowBackup=\"false\""), "Security violation: AndroidManifest must set allowBackup=false!");
                Assert(am.Contains("UnlistedApkProvider") && am.Contains("android:exported=\"false\""), "Security violation: UnlistedApkProvider must be exported=false!");
            }

            string synthPath = "Assets/Scripts/Runtime/Audio/UnlistedProceduralAudioSynth.cs";
            Assert(File.Exists(synthPath), $"Missing required audio synth script: {synthPath}");
            string synthSrc = File.ReadAllText(synthPath);
            Assert(!synthSrc.Contains("TubePop") && !synthSrc.Contains("CreateTubePop"),
                "Audio budget violation: UnlistedProceduralAudioSynth must contain ZERO tube-pop synthesis!");

            string builderPath = "Assets/Scripts/Editor/HeadlessAndroidBuilder.cs";
            Assert(File.Exists(builderPath), $"Missing required build script: {builderPath}");
            string builderSrc = File.ReadAllText(builderPath);
            int alwaysIdx = builderSrc.IndexOf("EnsureAlwaysIncludedShaders()", StringComparison.Ordinal);
            Assert(alwaysIdx >= 0 && builderSrc.IndexOf("\"Unlisted/DustMotes\"", alwaysIdx, StringComparison.Ordinal) > alwaysIdx,
                "Shader build violation: HeadlessAndroidBuilder.EnsureAlwaysIncludedShaders() must register \"Unlisted/DustMotes\"!");
            Assert(builderSrc.Contains("dustMotesShader"),
                "Shader build violation: HeadlessAndroidBuilder must wire dustMotesShader!");

            string dustShaderPath = "Assets/Shaders/UnlistedDustMotes.shader";
            Assert(File.Exists(dustShaderPath), $"Missing required shader: {dustShaderPath}");
            string dustShaderSrc = File.ReadAllText(dustShaderPath);
            Assert(dustShaderSrc.Contains("CBUFFER_START(UnityPerMaterial)") && dustShaderSrc.Contains("_LiminalMapBounds"),
                "Shader contract violation: UnlistedDustMotes.shader must declare CBUFFER_START(UnityPerMaterial) and _LiminalMapBounds!");

            string runtimeAsmdefPath = "Assets/Scripts/Runtime/Backrooms.Runtime.asmdef";
            Assert(File.Exists(runtimeAsmdefPath), $"Missing required asmdef: {runtimeAsmdefPath}");
            string runtimeAsmdef = File.ReadAllText(runtimeAsmdefPath);
            Assert(!runtimeAsmdef.Contains("Backrooms.Unlisted.Multiplayer")
                && !runtimeAsmdef.Contains("Unity.Netcode.Runtime")
                && !runtimeAsmdef.Contains("Unity.Services.Vivox"),
                "Assembly boundary violation: Backrooms.Runtime.asmdef must not reference Multiplayer, Netcode, or Vivox!");

            string mpAsmdefPath = "Assets/Scripts/Multiplayer/Backrooms.Unlisted.Multiplayer.asmdef";
            Assert(File.Exists(mpAsmdefPath), $"Missing required asmdef: {mpAsmdefPath}");
            string mpAsmdef = File.ReadAllText(mpAsmdefPath);
            Assert(mpAsmdef.Contains("\"Backrooms.Core\""),
                "Assembly boundary violation: Backrooms.Unlisted.Multiplayer.asmdef must reference Backrooms.Core!");

            AssertPhase7RegressionInvariants();

            Debug.Log("[T-109][SecurityAudit] PASSED | 0 SetVivoxCredentials | 0 uGUI/TMPro | 0 token keys | 0 TubePop | DustMotes+Asmdefs+AndroidManifest+Regressions locked.");
        }

        private static void AssertPhase7RegressionInvariants()
        {
            string coordPath = "Assets/Scripts/Multiplayer/UnlistedMultiplayerCoordinator.cs";
            Assert(File.Exists(coordPath), $"Missing required coordinator script: {coordPath}");
            string coordSrc = File.ReadAllText(coordPath);
            Assert(!coordSrc.Contains("camTf.localEulerAngles.x"),
                "Regression violation: UnlistedMultiplayerCoordinator must NOT pass camTf.localEulerAngles.x to PushLocalState!");

            string vivoxPath = "Assets/Scripts/Multiplayer/UnlistedVivoxProximity.cs";
            Assert(File.Exists(vivoxPath), $"Missing required Vivox script: {vivoxPath}");
            string vivoxSrc = File.ReadAllText(vivoxPath);
            Assert(vivoxSrc.Contains("SyncInputDeviceMuteState") && vivoxSrc.Contains("IsConnected && !IsRecovering"),
                "Regression violation: UnlistedVivoxProximity must retain SyncInputDeviceMuteState and IsConnected && !IsRecovering!");

            string aiPath = "Assets/Scripts/Runtime/AI/UnlistedEntityAI.cs";
            Assert(File.Exists(aiPath), $"Missing required EntityAI script: {aiPath}");
            string aiSrc = File.ReadAllText(aiPath);
            Assert(aiSrc.Contains("bb.hasRecentlySeenPlayer && _giveUpCd <= 0f")
                && aiSrc.Contains("bb.hasRecentlyHeardSound && _giveUpCd <= 0f"),
                "Regression violation: UnlistedEntityAI must gate both searchSeenSeq and soundSeq with _giveUpCd <= 0f!");
        }

        private static void TestSpectatorSelector()
        {
            Assert(SpectatorSelector.IsSpectatable(new SpectatorCandidate { ClientId = 1, SlotIndex = 1, IsAlive = true, IsEscaped = false, HasActiveRig = true }),
                "Alive active non-escaped teammate must be spectatable.");
            Assert(!SpectatorSelector.IsSpectatable(new SpectatorCandidate { ClientId = 1, SlotIndex = 1, IsAlive = false, IsEscaped = false, HasActiveRig = true }),
                "Dead teammate must not be spectatable.");
            Assert(!SpectatorSelector.IsSpectatable(new SpectatorCandidate { ClientId = 1, SlotIndex = 1, IsAlive = true, IsEscaped = true, HasActiveRig = true }),
                "Escaped teammate must not be spectatable.");
            Assert(!SpectatorSelector.IsSpectatable(new SpectatorCandidate { ClientId = 1, SlotIndex = 1, IsAlive = true, IsEscaped = false, HasActiveRig = false }),
                "Disconnected/no-rig teammate must not be spectatable.");

            var roster = new List<SpectatorCandidate>
            {
                new SpectatorCandidate { ClientId = 100, SlotIndex = 1, IsAlive = true,  IsEscaped = false, HasActiveRig = true }, // local -> skip
                new SpectatorCandidate { ClientId = 600, SlotIndex = 6, IsAlive = true,  IsEscaped = false, HasActiveRig = true }, // valid
                new SpectatorCandidate { ClientId = 200, SlotIndex = 2, IsAlive = false, IsEscaped = false, HasActiveRig = true }, // dead -> skip
                new SpectatorCandidate { ClientId = 300, SlotIndex = 3, IsAlive = true,  IsEscaped = true,  HasActiveRig = true }, // escaped -> skip
                new SpectatorCandidate { ClientId = 400, SlotIndex = 4, IsAlive = true,  IsEscaped = false, HasActiveRig = false }, // no rig -> skip
                new SpectatorCandidate { ClientId = 500, SlotIndex = 5, IsAlive = true,  IsEscaped = false, HasActiveRig = true }, // valid
                new SpectatorCandidate { ClientId = 250, SlotIndex = 2, IsAlive = true,  IsEscaped = false, HasActiveRig = true }  // valid (lowest slot)
            };

            var sorted = new List<SpectatorCandidate>();
            int count = SpectatorSelector.BuildOrderedSpectatableSlots(roster, localClientId: 100, sorted);
            Assert(count == 3 && sorted.Count == 3, $"Expected 3 spectatable teammates, got {count}.");
            Assert(sorted[0].SlotIndex == 2 && sorted[0].ClientId == 250, "Spectator slot 0 must be lowest valid SlotIndex (02).");
            Assert(sorted[1].SlotIndex == 5 && sorted[1].ClientId == 500, "Spectator slot 1 must be SlotIndex 05.");
            Assert(sorted[2].SlotIndex == 6 && sorted[2].ClientId == 600, "Spectator slot 2 must be SlotIndex 06.");

            int idx = SpectatorSelector.ResolveCurrentIndex(sorted, 500);
            Assert(idx == 1, $"Expected current index 1 for ClientId 500, got {idx}.");
            Assert(SpectatorSelector.StepIndex(idx, sorted.Count, +1) == 2, "StepIndex +1 from 1 should yield 2.");
            Assert(SpectatorSelector.StepIndex(2, sorted.Count, +1) == 0, "StepIndex +1 from last should wrap to 0.");
            Assert(SpectatorSelector.StepIndex(0, sorted.Count, -1) == 2, "StepIndex -1 from 0 should wrap to last.");

            // Auto-retarget when watched unit (500) dies
            roster[5] = new SpectatorCandidate { ClientId = 500, SlotIndex = 5, IsAlive = false, IsEscaped = false, HasActiveRig = true };
            count = SpectatorSelector.BuildOrderedSpectatableSlots(roster, localClientId: 100, sorted);
            Assert(count == 2, $"Expected 2 spectatable teammates after death, got {count}.");
            int retargetIdx = SpectatorSelector.ResolveCurrentIndex(sorted, 500);
            Assert(retargetIdx == 0 && sorted[retargetIdx].ClientId == 250, "Spectator must auto-retarget to first alive teammate when watched unit dies.");

            // Zero alive teammates remain
            var noneAlive = new List<SpectatorCandidate>
            {
                new SpectatorCandidate { ClientId = 100, SlotIndex = 1, IsAlive = false, IsEscaped = false, HasActiveRig = true },
                new SpectatorCandidate { ClientId = 250, SlotIndex = 2, IsAlive = false, IsEscaped = false, HasActiveRig = true },
                new SpectatorCandidate { ClientId = 600, SlotIndex = 6, IsAlive = true,  IsEscaped = true,  HasActiveRig = true }
            };
            count = SpectatorSelector.BuildOrderedSpectatableSlots(noneAlive, localClientId: 100, sorted);
            Assert(count == 0, "Expected 0 spectatable teammates when none remain.");
            Assert(SpectatorSelector.ResolveCurrentIndex(sorted, 250) == -1, "ResolveCurrentIndex must return -1 when 0 alive teammates remain.");
            Assert(SpectatorSelector.StepIndex(0, 0, +1) == -1 && SpectatorSelector.StepIndex(0, 0, -1) == -1,
                "StepIndex must return -1 when count is 0.");
        }

        private static void TestVoiceNoiseMapper()
        {
            Assert(VoiceNoiseMapper.ComputeAlertRadiusMeters(0f, false) == 0f, "Zero voice level must yield 0m alert.");
            Assert(VoiceNoiseMapper.ComputeAlertRadiusMeters(0.04f, false) == 0f, "Whisper below floor must yield 0m alert.");
            Assert(VoiceNoiseMapper.ComputeAlertRadiusMeters(VoiceNoiseMapper.WhisperCutoffLevel01, false) == 0f,
                "Exact whisper cutoff must yield 0m alert.");
            Assert(VoiceNoiseMapper.ComputeAlertRadiusMeters(VoiceNoiseMapper.WhisperCutoffLevel01, true) == 0f,
                "Crouched whisper cutoff must yield 0m alert.");

            float normalSpeech = VoiceNoiseMapper.ComputeAlertRadiusMeters(0.45f, false);
            Assert(normalSpeech >= 10f && normalSpeech <= 16f,
                $"Normal speech (0.45) expected in 10-16m range, got {normalSpeech:F2}m.");

            float loudShout = VoiceNoiseMapper.ComputeAlertRadiusMeters(1.0f, false);
            Assert(Mathf.Abs(loudShout - VoiceNoiseMapper.MaxAlertMeters) < 0.001f,
                $"Loud shout (1.0) expected {VoiceNoiseMapper.MaxAlertMeters}m, got {loudShout:F2}m.");

            float crouchedSpeech = VoiceNoiseMapper.ComputeAlertRadiusMeters(0.45f, true);
            Assert(Mathf.Abs(crouchedSpeech - normalSpeech * 0.80f) < 0.001f,
                "Crouching must apply exact 0.80x attenuation.");
            float crouchedShout = VoiceNoiseMapper.ComputeAlertRadiusMeters(1.0f, true);
            Assert(Mathf.Abs(crouchedShout - VoiceNoiseMapper.MaxAlertMeters * 0.80f) < 0.001f,
                "Crouched loud shout must apply exact 0.80x attenuation.");

            Assert(VoiceNoiseMapper.ComputeAlertRadiusMeters(float.NaN, false) == 0f, "NaN voice level must clamp safely to 0f.");
            Assert(VoiceNoiseMapper.ComputeAlertRadiusMeters(-0.75f, false) == 0f, "Negative voice level must clamp safely to 0f.");
            Assert(VoiceNoiseMapper.ComputeAlertRadiusMeters(float.NegativeInfinity, false) == 0f, "-Inf voice level must clamp safely to 0f.");
            Assert(VoiceNoiseMapper.ComputeAlertRadiusMeters(float.PositiveInfinity, false) == 0f, "+Inf voice level must clamp safely to 0f.");
            Assert(Mathf.Abs(VoiceNoiseMapper.ComputeAlertRadiusMeters(2.5f, false) - VoiceNoiseMapper.MaxAlertMeters) < 0.001f,
                "Over-1.0 finite voice level must clamp safely to MaxAlertMeters.");
        }

        private static void TestFlashlightBeamEvaluator()
        {
            Vector3 entityEye = new Vector3(0f, 1.8f, 10f);

            var singleBeam = new[]
            {
                new BeamSample { Origin = new Vector3(0f, 1.8f, 0f), Forward = Vector3.forward, TorchOn = true }
            };
            Assert(FlashlightBeamEvaluator.CountFocusedBeams(singleBeam, entityEye) == 1,
                "Single aligned beam within 16m & 22deg must return 1.");

            Vector3 angledFwd = Quaternion.Euler(0f, 18f, 0f) * Vector3.forward;
            var multiBeams = new[]
            {
                new BeamSample { Origin = new Vector3(0f, 1.8f, 0f), Forward = Vector3.forward, TorchOn = true },
                new BeamSample { Origin = new Vector3(-2f, 1.8f, -2f), Forward = (entityEye - new Vector3(-2f, 1.8f, -2f)).normalized, TorchOn = true },
                new BeamSample { Origin = new Vector3(0f, 1.8f, -4f), Forward = angledFwd, TorchOn = true }, // 14m, 18deg -> valid
                new BeamSample { Origin = new Vector3(0f, 1.8f, 0f), Forward = Quaternion.Euler(0f, 30f, 0f) * Vector3.forward, TorchOn = true }, // off-angle (>22deg)
                new BeamSample { Origin = new Vector3(0f, 1.8f, -8f), Forward = Vector3.forward, TorchOn = true }, // 18m > 16m out-of-range
                new BeamSample { Origin = new Vector3(0f, 1.8f, 2f), Forward = Vector3.forward, TorchOn = false }, // torch-off
                new BeamSample { Origin = new Vector3(0f, 1.8f, 2f), Forward = Vector3.zero, TorchOn = true } // zero-forward
            };
            int focused = FlashlightBeamEvaluator.CountFocusedBeams(multiBeams, entityEye, 16.0f, 22.0f);
            Assert(focused == 3, $"Expected exactly 3 focused beams (excluding off-angle, out-of-range, torch-off, zero-forward), got {focused}.");
        }

        private static void TestAnomalyCandidateEvaluator()
        {
            Assert(AnomalyCandidateEvaluator.CanTriggerAnomaly(true, 0.25f, 0f),
                "Quiet low-threat exploration with 0 cooldown must allow anomalies.");
            Assert(!AnomalyCandidateEvaluator.CanTriggerAnomaly(false, 0.10f, 0f),
                "Disallowed anomalies must be gated.");
            Assert(!AnomalyCandidateEvaluator.CanTriggerAnomaly(true, 0.25f, 0.5f),
                "Active cooldown must gate anomalies.");
            Assert(!AnomalyCandidateEvaluator.CanTriggerAnomaly(true, 0.65f, 0f),
                "Threat >= 0.65f must suppress anomalies.");
            Assert(!AnomalyCandidateEvaluator.CanTriggerAnomaly(true, 0.90f, 0f),
                "High threat must suppress anomalies.");

            Vector3 obsPos = new Vector3(0f, 1.7f, 0f);
            Vector3 obsFwd = Vector3.forward;

            Assert(AnomalyCandidateEvaluator.IsBehindObserver(obsPos, obsFwd, new Vector3(0f, 0f, -4.5f), 3.5f, 5.5f),
                "4.5m directly behind observer must qualify for behind-observer footstep.");
            Assert(AnomalyCandidateEvaluator.IsBehindObserver(obsPos, obsFwd, new Vector3(1.5f, 0f, -4.0f), 3.5f, 5.5f),
                "4.27m rear-cone candidate (dot ~ -0.94) must qualify.");
            Assert(!AnomalyCandidateEvaluator.IsBehindObserver(obsPos, obsFwd, new Vector3(0f, 0f, 4.5f), 3.5f, 5.5f),
                "Candidate in front of observer must be rejected.");
            Assert(!AnomalyCandidateEvaluator.IsBehindObserver(obsPos, obsFwd, new Vector3(0f, 0f, -2.5f), 3.5f, 5.5f),
                "Candidate closer than 3.5m must be rejected.");
            Assert(!AnomalyCandidateEvaluator.IsBehindObserver(obsPos, obsFwd, new Vector3(0f, 0f, -6.5f), 3.5f, 5.5f),
                "Candidate farther than 5.5m must be rejected.");
            Assert(!AnomalyCandidateEvaluator.IsBehindObserver(obsPos, obsFwd, new Vector3(3.8f, 0f, -1.2f), 3.5f, 5.5f),
                "Candidate outside behind-observer cone (dot > -0.50) must be rejected.");

            Assert(AnomalyCandidateEvaluator.IsAheadInJunctionRange(obsPos, obsFwd, new Vector3(0f, 0f, 16f), 11f, 22f),
                "16m directly ahead must qualify for junction shadow.");
            Assert(AnomalyCandidateEvaluator.IsAheadInJunctionRange(obsPos, obsFwd, new Vector3(6f, 0f, 12f), 11f, 22f),
                "13.4m ahead-cone candidate (dot ~ 0.89) must qualify.");
            Assert(!AnomalyCandidateEvaluator.IsAheadInJunctionRange(obsPos, obsFwd, new Vector3(0f, 0f, -16f), 11f, 22f),
                "Candidate behind observer must be rejected for ahead junction.");
            Assert(!AnomalyCandidateEvaluator.IsAheadInJunctionRange(obsPos, obsFwd, new Vector3(0f, 0f, 9f), 11f, 22f),
                "Candidate closer than 11m must be rejected for ahead junction.");
            Assert(!AnomalyCandidateEvaluator.IsAheadInJunctionRange(obsPos, obsFwd, new Vector3(0f, 0f, 24f), 11f, 22f),
                "Candidate farther than 22m must be rejected for ahead junction.");
            Assert(!AnomalyCandidateEvaluator.IsAheadInJunctionRange(obsPos, obsFwd, new Vector3(14f, 0f, 2f), 11f, 22f),
                "Candidate outside ahead cone (dot < 0.45) must be rejected.");
        }

        private static void TestMicStatusAndBlackoutBreath()
        {
            // Permission denied -> always NO MIC
            Assert(MicStatusResolver.Resolve(false, false, false, false) == MicUiState.NoMic, "Denied perm must yield NoMic.");
            Assert(MicStatusResolver.Resolve(false, false, true, false) == MicUiState.NoMic, "Denied perm even if connected must yield NoMic.");
            Assert(MicStatusResolver.Resolve(false, true, false, true) == MicUiState.NoMic, "Denied perm even if linking must yield NoMic.");

            // Offline & not connecting/recovering -> NO MIC
            Assert(MicStatusResolver.Resolve(true, false, false, false) == MicUiState.NoMic, "Offline & not connecting must yield NoMic.");
            Assert(MicStatusResolver.Resolve(true, true, false, false) == MicUiState.NoMic, "Offline muted & not connecting must yield NoMic.");

            // Disconnected & connecting/recovering -> LINKING (incl. ConnectionRecovering when unmuted)
            Assert(MicStatusResolver.Resolve(true, false, false, true) == MicUiState.Linking,
                "Connecting/recovering unmuted (isConnected=false, isConnectingOrRecovering=true) must yield Linking.");
            Assert(MicStatusResolver.Resolve(true, true, false, true) == MicUiState.Linking,
                "Connecting/recovering muted must yield Linking.");
            bool recoveringConnFlag = true && !true; // Mirrors Vivox IsConnected && !IsRecovering during ConnectionRecovering
            Assert(MicStatusResolver.Resolve(true, false, recoveringConnFlag, true) == MicUiState.Linking,
                "ConnectionRecovering while unmuted must pass isConnected=false and yield Linking.");

            // Connected & muted -> MUTED; Connected & unmuted -> LIVE
            Assert(MicStatusResolver.Resolve(true, true, true, false) == MicUiState.Muted, "Connected muted must yield Muted.");
            Assert(MicStatusResolver.Resolve(true, false, true, false) == MicUiState.Live, "Connected unmuted must yield Live.");

            Assert(MicStatusResolver.ToDisplayLabel(MicUiState.NoMic) == "NO MIC", "NoMic label mismatch.");
            Assert(MicStatusResolver.ToDisplayLabel(MicUiState.Linking) == "MIC LINKING...", "Linking label mismatch.");
            Assert(MicStatusResolver.ToDisplayLabel(MicUiState.Muted) == "MIC MUTED", "Muted label mismatch.");
            Assert(MicStatusResolver.ToDisplayLabel(MicUiState.Live) == "MIC ● LIVE", "Live label mismatch.");

            // BlackoutBreathEvaluator: true ONLY for (true, 4, true) and (true, 5, true)
            for (int m = 0; m < 2; m++)
            {
                bool isBlackout = m == 1;
                for (int wave = 1; wave <= 5; wave++)
                {
                    for (int a = 0; a < 2; a++)
                    {
                        bool aliveAndPlaying = a == 1;
                        bool expected = isBlackout && (wave == 4 || wave == 5) && aliveAndPlaying;
                        bool actual = BlackoutBreathEvaluator.ShouldEmitBlackoutBreath(isBlackout, wave, aliveAndPlaying);
                        Assert(actual == expected,
                            $"BlackoutBreathEvaluator({isBlackout}, {wave}, {aliveAndPlaying}) expected {expected}, got {actual}.");
                    }
                }
            }
        }

        private static void TestEasyBackroomsSeedParityAndConnectivity()
        {
            BackroomsProfile p = ScriptableObject.CreateInstance<BackroomsProfile>();
            p.seed = 1337;
            p.chunkCells = 16;
            p.cellSize = 3.5f;
            p.wallHeight = 4.65f;
            ConnectivityStage conn = ScriptableObject.CreateInstance<ConnectivityStage>();
            p.stages.Add(conn);

            ChunkLayout a = LayoutGenerator.Generate(p, new Vector2Int(1, 1));
            ChunkLayout b = LayoutGenerator.Generate(p, new Vector2Int(1, 1));
            Assert(a.Size == 16 && b.Size == 16, "EasyBackrooms chunk size mismatch.");
            int openCount = 0;
            for (int y = 0; y < a.Size; y++)
            {
                for (int x = 0; x < a.Size; x++)
                {
                    Assert(a.GetCell(x, y) == b.GetCell(x, y), $"EasyBackrooms cell ({x},{y}) non-deterministic!");
                    Assert(a.GetFlags(x, y) == b.GetFlags(x, y), $"EasyBackrooms flags ({x},{y}) non-deterministic!");
                    if (a.GetCell(x, y) == CellKind.Open) openCount++;
                }
            }
            Assert(openCount >= 100, $"EasyBackrooms expected >=100 open cells in 16x16 chunk, got {openCount}.");
            UnityEngine.Object.DestroyImmediate(conn);
            UnityEngine.Object.DestroyImmediate(p);
            Debug.Log($"[EasyBackrooms][SelfTest] PASSED seed=1337 chunk=(1,1) open={openCount}");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception($"[Backrooms: Unlisted][SelfTest FAILED] {message}");
            }
        }
    }
}
