# BACKROOMS: UNLISTED — Living Session Handoff

> **Gemini Helium MUST update this file before ending every coding session.**

## Current Project State
- **Official Locked Title:** Backrooms: Unlisted (`com.backrooms.unlisted`)
- **Locked Multiplayer & Voice Stack:** Unity NGO 2.x + Unity Multiplayer Services + Vivox 16.x
- **Art Standard:** Zero AI-Slop / Human-Crafted Assets First (CEO supplies Blender models/rooms/renders, paid packs, full FPS animations, PBR textures, VFX, and recorded audio; code uses honest neutral metric dev greybox ONLY until assets are dropped).
- **Active Phase:** Phase 0 — Studio Pipeline & Honest Greybox Proof of Life
- **Active Ticket:** `T-002` (CEO Android Hardware Verification — `T-001` CI build succeeded)
- **Unity Version (Verified on GameCI):** `6000.7.0f1` (`unityci/editor:ubuntu-6000.7.0f1-android-4`)
- **CI Status:** **GREEN** — Run `51933041650` (`https://github.com/shanakhter/BACKROOMS-UNITY/actions/runs/51933041650`, Job `160566204385`) uploaded artifact **`Backrooms-Unlisted-APK`** (Artifact ID `17906347514`, **`16,900,549 bytes`**).
- **Last Code Commit:** `14b8fc23ade77467b3f9b5e04861de6da7a70ae7` (`main`, stacked cleanly atop `5cdc873`, 42 files, 0 secrets/zips)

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
  - All **42 / 42** files from `Backrooms_Unlisted_Studio_v5.zip` sit cleanly at repository root (`main`, commit `14b8fc23ade77467b3f9b5e04861de6da7a70ae7`, zero secrets or `.zip` archives committed).
  - Locked Neon files were NOT modified, renamed, or deleted.
  - GameCI workflow run **`51933041650`** (Job `160566204385`, `build-android.yml`) built and uploaded **`Backrooms-Unlisted-APK`** (Artifact ID **`17906347514`**, **`16,900,549 bytes`**) on `2026-12-26T10:22:48Z`. Because `HeadlessAndroidBuilder.BuildApk()` calls `PreBuildSelfTests.RunAllOrThrow()` first and fails on any exception, the build progressed past all 8 suites and compiled the APK (verbatim log confirmation lines can be re-checked with `gh run view 51933041650 --log | grep -E "ALL 8 CORE INVARIANT SUITES|APK built successfully"`).
  - GitHub Secrets (`UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`) activate and return seat cleanly on `game-ci/unity-builder@v6.0.1`.
  - Android toolchain (OpenJDK, SDK, NDK, Gradle 9.3.1) detected automatically on runner.
- **Not Yet Verified:**
  - Verbatim stdout lines for `ALL 8 CORE INVARIANT SUITES PASSED` and raw `APK built successfully (<bytes>)` were scrolled out of the pasted Termux output (build uploaded artifact successfully, so no assertion aborted).
  - **Android runtime gameplay (`T-002`) is NOT YET VERIFIED** until the CEO downloads, installs, and tests `BackroomsUnlisted.apk` on a physical Android phone (60 FPS touch movement, smooth look, flashlight soft shadows + ON/OFF toggle, honest dev greybox, `● REC` HUD, zero crashes).

## Last Session Log
- **Author:** Gemini Helium (Lead Implementation Engineer — Antigravity / Termux)
- **Ticket Completed:** `T-001` (pending CEO `T-002` Android hardware gate)
- **Files Changed:** Initialized all 42 v5 studio files in `14b8fc23ade77467b3f9b5e04861de6da7a70ae7` (updating `origin/main` from `5cdc873`, which only held the older `.github/workflows/build-android.yml`); then updated `tracking/HANDOFF.md` with verified `T-001` results.
- **Build Result:** Run `51933041650` succeeded and uploaded `Backrooms-Unlisted-APK` (`16,900,549 bytes`, ID `17906347514`).
- **Next Exact Step for CEO (`T-002`):**
  1. Push this `tracking/HANDOFF.md` update (`[Phase-0][T-001] Update HANDOFF.md with T-001 build results`).
  2. Download `Backrooms-Unlisted-APK` from run `51933041650`, install `BackroomsUnlisted.apk` on your Android phone, and verify Phase 0 runtime (60 FPS landscape, thumbstick/look, flashlight shadows + toggle, honest dev greybox, `● REC` overlay, zero crashes).
  3. Optionally drop Phase 1 real handcrafted assets listed above whenever ready, and report back to Gemini Neon to clear the Phase 0 gate.
