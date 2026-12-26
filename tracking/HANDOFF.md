# BACKROOMS: UNLISTED — Living Session Handoff

> **Gemini Helium MUST update this file before ending every coding session.**

## Current Project State
- **Official Locked Title:** Backrooms: Unlisted (`com.backrooms.unlisted`)
- **Locked Multiplayer & Voice Stack:** Unity NGO 2.x + Unity Multiplayer Services + Vivox 16.x
- **Art Standard:** Zero AI-Slop / Human-Crafted Assets First (CEO supplies Blender models/rooms/renders, paid packs, full FPS animations, PBR textures, VFX, and recorded audio; code uses honest neutral metric dev greybox ONLY until assets are dropped).
- **Active Phase:** Phase 0 — Studio Pipeline & Honest Greybox Proof of Life
- **Active Ticket:** `T-002` (Fixing instant Android boot crash on Samsung Galaxy A71 4G 8GB — manifest patch applied & re-locked)
- **Unity Version (Verified on GameCI):** `6000.7.0f1` (`unityci/editor:ubuntu-6000.7.0f1-android-4`)
- **CI Status:** Previous run `51933041650` uploaded `Backrooms-Unlisted-APK` (`17,283,742 bytes` unzipped APK), which crashed immediately on boot due to missing `BaseUnityGameActivityTheme`. Pending one clean rebuild after `T-002` manifest fix.
- **Last Code Commit:** `14b8fc23ade77467b3f9b5e04861de6da7a70ae7` (preceding `T-002` manifest patch commit)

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
  - **`T-002` APK Inspection Proof (Run `51933041650`, Samsung Galaxy A71 4G 8GB instant crash):**
    - `BackroomsUnlisted.apk` (`17,283,742 bytes`) contained all ARM64 IL2CPP + `GameActivity` native libs (`classes.dex`, `libc++_shared.so`, `libgame.so`, `libil2cpp.so`, `libswappywrapper.so`, `libunity.so`).
    - Binary `AndroidManifest.xml` string scan showed `UnityPlayerGameActivity`, `com.backrooms.unlisted`, and `game`, **with NO `theme` / `BaseUnityGameActivityTheme` attribute and NO `unityplayer.UnityActivity` metadata** — causing instant `AppCompatActivity` startup crash inside `onCreate()`.
    - **Authorized Fix Applied (`CEO + Gemini Neon`):** Unlocked `Assets/Plugins/Android/AndroidManifest.xml` for `T-002` ONLY, added `android:theme="@style/BaseUnityGameActivityTheme"`, `android:launchMode="singleTask"`, `android:resizeableActivity="false"`, `<meta-data android:name="unityplayer.UnityActivity" android:value="true" />`, `<meta-data android:name="android.app.lib_name" android:value="game" />`, and `<meta-data android:name="notch_support" android:value="true" />` (NO `android:hardwareAccelerated="true"`, NO changes to `HeadlessAndroidBuilder.cs` or any other locked file). **Re-locked immediately after this commit.**
- **Not Yet Verified:**
  - Rebuild of `build-android.yml` with the `T-002` manifest fix (confirm Gradle resolves `@style/BaseUnityGameActivityTheme`, all 8 `PreBuildSelfTests` pass, and APK uploads cleanly).
  - **Android runtime gameplay (`T-002`) is NOT YET VERIFIED** until the CEO uninstalls the crashing APK, installs the rebuilt `BackroomsUnlisted.apk` on Samsung Galaxy A71 4G, and confirms launch into the 60 FPS dev greybox room.

## Last Session Log
- **Author:** Gemini Helium (Lead Implementation Engineer — Antigravity / Termux)
- **Ticket In Progress:** `T-002` (Boot crash fix patched & queued for 1 clean CI rebuild)
- **Files Changed:**
  - `Assets/Plugins/Android/AndroidManifest.xml` (temporary CEO+Neon unlock for `<activity>` patch ONLY; **RE-LOCKED**)
  - `tracking/HANDOFF.md` (recorded APK inspection proof and `T-002` patch)
- **Next Exact Step for CEO:**
  1. Push `[Phase-0][T-002] Fix instant Android boot crash (GameActivity theme, lib_name, and metadata)` and trigger ONE clean `build-android.yml` run.
  2. Uninstall the old crashing app, install the rebuilt `BackroomsUnlisted.apk` on Samsung Galaxy A71 4G, and verify launch + 60 FPS controls + flashlight shadows + `● REC` overlay.
