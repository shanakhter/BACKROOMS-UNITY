# BACKROOMS: UNLISTED — Living Session Handoff

> **Gemini Helium MUST update this file before ending every coding session.**

## Current Project State
- **Official Locked Title:** Backrooms: Unlisted (`com.backrooms.unlisted`)
- **Locked Multiplayer & Voice Stack:** Unity NGO 2.x + Unity Multiplayer Services + Vivox 16.x
- **Art Standard:** Zero AI-Slop / Human-Crafted Assets First (CEO supplies Blender models/rooms/renders, paid packs, full FPS animations, PBR textures, VFX, and recorded audio; code uses honest neutral metric dev greybox ONLY until assets are dropped).
- **Active Phase:** Phase 0 — Studio Pipeline & Honest Greybox Proof of Life
- **Active Ticket:** `T-002` (Boot crash FIXED on Samsung Galaxy A71 4G; fixing floor fall-through bug in `BackroomsBoot.cs`)
- **Unity Version (Verified on GameCI):** `6000.7.0f1` (`unityci/editor:ubuntu-6000.7.0f1-android-4`)
- **CI Status:** Run `51949932083` (`8e0f4ffb50d7ec948b28a1d5a65fead1ac12a4a7`) **FIXED the instant boot crash** on Samsung A71 4G 8GB — game now launches cleanly into the scene! Pending 1 rebuild for the `BackroomsBoot.cs` floor collision fix.
- **Last Code Commit:** `8e0f4ffb50d7ec948b28a1d5a65fead1ac12a4a7` (`main`, preceding floor-collision fix commit)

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
    - **Authorized Fix Applied (`CEO + Gemini Neon`):** Unlocked `Assets/Plugins/Android/AndroidManifest.xml` for `T-002` ONLY, added `android:theme="@style/BaseUnityGameActivityTheme"`, `android:launchMode="singleTask"`, `android:resizeableActivity="false"`, `<meta-data android:name="unityplayer.UnityActivity" android:value="true" />`, `<meta-data android:name="android.app.lib_name" android:value="game" />`, and `<meta-data android:name="notch_support" android:value="true" />` (NO `android:hardwareAccelerated="true"`, NO changes to `HeadlessAndroidBuilder.cs` or any other locked file). **Re-locked immediately after commit `8e0f4ff`.**
  - **`T-002` Hardware Result (Run `51949932083`, Samsung Galaxy A71 4G 8GB):**
    - **VERIFIED:** Instant boot crash is **100% FIXED** — game boots cleanly past splash and spawns the player.
    - **BUG FOUND:** Player spawns and falls straight through the floor.
    - **Root Cause (`Assets/Scripts/Runtime/Boot/BackroomsBoot.cs`, unlocked):**
      1) `Physics.SyncTransforms()` was never called after creating & scaling `PrimitiveType.Cube` floor (`autoSyncTransforms` defaults to `false` in Unity 6, leaving the `Floor` collider at `1x1x1` origin while the player spawns at `z = -6`).
      2) `Floor` slab was only `0.2f` thick.
      3) Unclamped startup `Time.deltaTime` allowed `CharacterController.Move()` to tunnel past the floor on frame hitch.
  - **`T-002` Full 42-File Audit & Playability Fixes Applied (CEO unlocked all files for Phase 0 playability — Core contracts & architecture kept strictly intact, Phase 1+ remains gated behind `T-002` hardware pass):**
    - Read **all 42 / 42** repository files (`Backrooms.Core/**` math/contracts/catalogs/bridges, `Backrooms.Runtime/**`, `Backrooms.Editor/**`, all 7 docs, tracking, manifests). Zero bugs found in `Backrooms.Core/**` or `PreBuildSelfTests.cs`.
    - **`Assets/Scripts/Runtime/Boot/BackroomsBoot.cs`:** Thickened `Floor` to `1.0m` (top at `y = 0.0f`), thickened outer walls/ceiling, ensured `BoxCollider` exists in `CreateBox`, called `Physics.SyncTransforms()` after room build and player spawn (`y = 1.05f`, `skinWidth = 0.08f`, `stepOffset = 0.3f`, `slopeLimit = 45f`, `minMoveDistance = 0f`), clamped `dt = Mathf.Min(Time.deltaTime, 0.05f)`, forced `QualitySettings.vSyncCount = 0`, `QualitySettings.pixelLightCount = 5`, `_flashlight.renderMode = LightRenderMode.ForcePixel`, and `LightShadowResolution.Medium` so the single shadow-casting flashlight is never demoted to vertex lighting by the 4 fill lights, plus added `Screen.safeArea` + DPI-scaled `OnGUI` with `POS | GROUNDED | FPS` Phase 0 readout.
    - **`Assets/Scripts/Runtime/Input/MobileTouchInputProvider.cs`:** Fixed multi-touch flashlight button lag/double-toggle on `GameActivity` by handling `TouchPhase.Began` directly inside `_flashlightBtnRect` (using `GUI.Box` on Android), added `Screen.safeArea` + DPI scaling for Samsung A71 FHD+ (`2400x1080`), scaled joystick radius, and cleared stale finger IDs when `touchCount == 0`.
    - **`Assets/Scripts/Editor/HeadlessAndroidBuilder.cs`:** Explicitly pinned `PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.GameActivity;` to lock it in sync with `AndroidManifest.xml`.
- **Not Yet Verified:**
  - Rebuild of `build-android.yml` with these `T-002` playability fixes.
  - **Android runtime gameplay (`T-002`)** is pending re-test on Samsung Galaxy A71 4G (verify standing cleanly on the floor with `GROUNDED: YES`, 60 FPS touch movement, look drag, responsive multi-touch `LIGHT: ON/OFF` toggle, crisp flashlight shadows, safe-area HUD, zero crashes).

## Last Session Log
- **Author:** Gemini Helium (Lead Implementation Engineer — Antigravity / Termux)
- **Ticket In Progress:** `T-002` (Full 42-file audit complete; Phase 0 playability fixes ready for 1 clean CI rebuild)
- **Files Changed:**
  - `Assets/Scripts/Runtime/Boot/BackroomsBoot.cs`
  - `Assets/Scripts/Runtime/Input/MobileTouchInputProvider.cs`
  - `Assets/Scripts/Editor/HeadlessAndroidBuilder.cs`
  - `tracking/HANDOFF.md`
- **Next Exact Step for CEO:**
  1. Push `[Phase-0][T-002] Full audit + Phase 0 playability fixes (floor sync, multi-touch HUD, ForcePixel flashlight, pin GameActivity)` and trigger ONE clean `build-android.yml` run.
  2. Install the rebuilt `BackroomsUnlisted.apk` on Samsung Galaxy A71 4G and check the live `POS | GROUNDED | FPS` readout, walking, looking, and flashlight shadows/toggle.
  3. Once `T-002` passes on hardware, clear the **Phase 0 Gate** to unlock **Phase 1** (URP Forward+, handcrafted Level 0 modular kit, real PBR textures, FPS arms rig & animations, real recorded audio).
