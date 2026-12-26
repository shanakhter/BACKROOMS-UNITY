# BACKROOMS: UNLISTED — Living Session Handoff

> **Gemini Helium MUST update this file before ending every coding session.**

## Current Project State
- **Official Locked Title:** Backrooms: Unlisted (`com.backrooms.unlisted`)
- **Locked Multiplayer & Voice Stack:** Unity NGO 2.x + Unity Multiplayer Services + Vivox 16.x
- **Art Standard:** Zero AI-Slop / Human-Crafted Assets First (CEO supplies Blender models/rooms/renders, paid packs, full FPS animations, PBR textures, VFX, and recorded audio; code uses honest neutral metric dev greybox ONLY until assets are dropped).
- **Active Phase:** Phase 0 — Studio Pipeline & Honest Greybox Proof of Life
- **Active Ticket:** `T-001` (Install Studio Architecture v5 & Compile First Playable APK)
- **Unity Version (Verified on GameCI):** `6000.7.0f1` (`unityci/editor:ubuntu-6000.7.0f1-android-4`)
- **CI Status:** Unity Personal license + Android SDK/NDK/Gradle 9.3.1 verified in prior dummy run; Phase 0 game code has NOT been compiled on CI yet.

## ACTIVE ASSET REQUESTS FOR CEO
*(Helium: Never fake missing human art. List exact paths and specs here whenever a ticket needs real assets.)*
- **Phase 0 (Optional — Phase 0 intentionally runs in honest neutral dev-greybox if empty; drop anytime to auto-upgrade):**
  - `Assets/Resources/Art/Sector01/L0_Wallpaper_Albedo.png` (+ optional `_Normal.png`, `_Mask.png`)
  - `Assets/Resources/Art/Sector01/L0_Carpet_Albedo.png` (+ optional `_Normal.png`, `_Mask.png`)
  - `Assets/Resources/Art/Sector01/L0_Ceiling_Albedo.png` (+ optional `_Normal.png`)
  - `Assets/Resources/Audio/Ambience/Fluorescent_Hum_Loop.ogg` (real recorded mono ballast hum)
- **Upcoming Phase 1 Requests (Prepare whenever ready):**
  - Handcrafted modular Level 0 architectural kit (`L0_Wall_4m.glb`, `L0_WallDoorway_4m.glb`, `L0_Pillar_1m.glb`, `L0_CeilingTile_4m.glb`, `L0_FluorescentFixture.glb`)
  - Paid/custom rigged FPS arms + full animation pack (`Assets/Resources/Models/Player/FPS_Arms_Rig.fbx`)
  - Real recorded damp carpet footsteps (`Assets/Resources/Audio/SFX/Footsteps/Carpet_01..03.ogg`)

## Measured Facts vs. Unverified Items
- **Verified:**
  - GitHub Secrets (`UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`) activate and return seat cleanly on `game-ci/unity-builder@v6.0.1`.
  - Android toolchain (OpenJDK, SDK, NDK, Gradle 9.3.1) detected automatically on runner.
- **Not Yet Verified:**
  - C# compilation of `Backrooms.Core`, `Backrooms.Runtime`, and `Backrooms.Editor` on Unity `6000.7.0f1`.
  - Execution of all **8 suites** in `PreBuildSelfTests.RunAllOrThrow()` inside GameCI.
  - Runtime installation and gameplay of `BackroomsUnlisted.apk` on CEO's Android phone.

## Last Session Log
- **Author:** Gemini Neon (Mastermind / Chief Architect)
- **Action:** Built Studio Architecture v5 (42 files): enforced strict **Zero AI-Slop / Human-Art-First** standard across all docs and code; removed fake procedural wallpaper/carpet/synth-buzz generators from `BackroomsBoot.cs` in favor of `RealAssetLoader.cs` (auto-loading real PBR sets, handcrafted meshes, real audio, and Blender 4:3 `.mp4` cutscenes, falling back ONLY to an honest neutral metric dev-grid with clear `[DEV GREYBOX]` indicator); added `AssetPipelineContracts.cs`, `com.unity.modules.animation` + `com.unity.modules.video`, and an 8th pre-build self-test suite.
- **Next Exact Step for Helium:**
  1. Place v5 contents cleanly at root of `BACKROOMS-UNITY`.
  2. Commit and push `[Phase-0][T-001]`.
  3. Trigger `.github/workflows/build-android.yml` (`workflow_dispatch`).
  4. Record build run status, exit code, and any errors below.
