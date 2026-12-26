# BACKROOMS: UNLISTED — Session Handoff

## Project Identity
- **Title:** Backrooms: Unlisted (`com.backrooms.unlisted`)
- **Engine:** Unity `6000.7.0f1` | URP **`17.7.0` Forward+** | `com.unity.cloud.gltfast` **`6.22.0`**
- **Target Device:** Samsung Galaxy A71 4G (Snapdragon 730, Adreno 618, 8 GB RAM, 1080×2400 @ 60 Hz AMOLED)
- **Graphics API / Arch:** Vulkan primary (OpenGLES3 fallback) | Linear | ASTC 6×6 | ARM64 IL2CPP | `minSdk 26` | `GameActivity`
- **Audio:** Steam Audio `4.8.1` (`libphonon.so` 20.52 MB + `libaudioplugin_phonon.so` 2.65 MB, Android ARM64 only)

## Phase 0 Status (DONE & VERIFIED ON HARDWARE)
- `T-001` & `T-002` passed: GameCI pipeline green, boot crash fixed (`BaseUnityGameActivityTheme` + `UnityActivity` metadata), floor fall-through fixed (`Physics.SyncTransforms()`, `1.0m` slab, clamped `dt`, multi-touch safeArea HUD), confirmed working on Samsung A71 4G by CEO.

## Phase 1 / T-100 Status (READY FOR COMMIT & CI BUILD)
- **All 13/13 raw downloads extracted outside repo** (Termux staging: `/data/data/com.termux/files/usr/tmp/backrooms_staging`, 0 raw archives in Git).
- **Curated optimized assets packed into repo:** **`82.52 MB` across `327` files**, **largest file `20.52 MB` (`libphonon.so`) — ZERO files > 25 MB.**
- **Implemented Systems & Files:**
  - `Packages/manifest.json`: Added `com.unity.render-pipelines.universal: 17.7.0`, `com.unity.cloud.gltfast: 6.22.0`, `com.unity.modules.particlesystem: 1.0.0`.
  - `.asmdef` references updated: `Backrooms.Runtime` (`URP`, `SteamAudioUnity`), `Backrooms.Editor` (`URP`, `Whinarn.UnityMeshSimplifier.Runtime`, `SteamAudioUnity`).
  - `Assets/Scripts/Editor/BackroomsAssetImportPostprocessor.cs`: `_Normal` → NormalMap, `_Mask`/`_Height`/`_AO` → Linear, `anisoLevel = 4` arch surfaces, `ASTC_6x6` (`1024px`, `512px` outlets/switches/cookies), readable flag only under `/hazmat/`.
  - `Assets/Scripts/Editor/UrpSetupBuilder.cs`: Builds 3 Forward+ presets (`A71_Balanced` default `0.85x` 1024 shadows 1 cascade, `A71_High` `1.0x`, `Showcase_Ultra` `1.0x` 2048 shadows), half-res SSAO, ScreenSpace Decals, ACES Filmic Global Volume (`Bloom` HQ off, A24 `ColorAdjustments`, `Vignette`, `FilmGrain Thin1`).
  - `Assets/Shaders/VolumetricFlashlightBeam.shader`: ~0.4 ms URP unlit additive Fresnel + distance fade + subtle haze noise.
  - `Assets/Shaders/LeanLeakDecal.shader`: URP Forward/Forward+ (`_CLUSTER_LIGHT_LOOP`) `+0.004m` polygon-offset `ZTest LEqual` fallback leak decal shader with damp gloss specular & fog.
  - `Assets/Scripts/Editor/HazmatOptimizer.cs` + `Assets/Scripts/Runtime/Level0/HazmatSlotTint.cs`: Bone-preserving 3-tier `LODGroup` prefab (`LOD0 ~20k / LOD1 ~9k / LOD2 ~3.5k`), `updateWhenOffscreen = false`, `MaterialPropertyBlock` tint slots `0–5`.
  - `Assets/Scripts/Editor/FlashlightOptimizer.cs` + `Assets/Scripts/Runtime/Level0/FlashlightRig.cs`: Decimates `TacticalFlashlight.glb` (`120,376` raw tris → `~4.5k` tris), `+Y → +Z` forward normalized, `1024px` soft shadow SpotLight (~4800K, 24m), `512×512` optical multi-ring Light Cookie, emissive lens disc, Fresnel volumetric cone, 52 dust motes, wrist-lag inertia, recoil dip + LED ramp, exposure dip callback, wall-proximity raycast pullback.
  - `Assets/Scripts/Runtime/Level0/Level0DiagnosticsHud.cs`: `safeArea` + DPI-scaled minimalist multi-touch controls (`Torch`, `Crouch`, `Sprint`, thumbstick, right drag, `HUD` toggle) + toggleable `GFX` overlay (`FPS`, `ms`, `Balanced/High/Ultra`, `Beam`, `SSAO`, `Decals`, `Torch`, `Hazmat`, `Render Scale`, `Draw Calls`, `SetPass`, `Tris`, `RAM MB`).
  - `Assets/Scripts/Runtime/Level0/BackroomsLevel0Controller.cs`: Watertight `28×28m` Level 0 showcase (`2.85m` ceiling, `0.12m` baseboards, SRP-Batcher-safe scaled cube UVs), Yasu PBR (`Wallpaper_01` + `06` alt + damp `Carpet_01`), mixed drop ceiling (`Ceiling_01` + warm-tinted `OfficeCeiling001`), flush 3D Sampler 2×4 troffers (2 animated ballast-flicker units synced 1:1 with emission, light, and 3D Steam Audio hum/crackle + 5 Hz raycast LPF fallback), outlets (`0.35m`), switch (`1.25m`), smoke detectors, alcove props (wet floor sign, cabinet, VCR), `Leaking001`/`Leaking016A` decals, 1 `HazmatExplorer_CoOp` preview, Trilight ambient + `#2A2516` ExpSq fog + `128px` HDR `ReflectionProbe`, inertia movement/bob/crouch/strafe-roll, dampened JDSherbert footsteps.
  - `Assets/Scripts/Editor/HeadlessAndroidBuilder.cs`: Runs all 8 `PreBuildSelfTests`, sets Steam Audio spatializer + `STEAMAUDIO_ENABLED` + mobile ray settings, builds URP presets & `.mat` assets, locks `AlwaysIncludedShaders`, runs `HazmatOptimizer` + `FlashlightOptimizer`, prints full tri/ASTC verification report, builds `BackroomsUnlisted.apk`.

## Important Notes & Follow-Ups
- **Repo Visibility Reminder:** `Free Backrooms Sampler` (`AssetsFactory License v2.0`) prohibits sharing raw extractable asset files publicly — switch `shanakhter/BACKROOMS-UNITY` to **Private** on GitHub.
- **Asset Substitutions Logged Transparently:**
  - `electrical_outlet_pack.glb` (`202,780 tris`) skipped for Adreno 618 60 FPS; used `Free Backrooms Sampler` wall outlet (`468 tris`) & light switch (`276 tris`).
  - `JDSherbert` FREE has no Carpet clips; used softly low-passed (`1550 Hz`) mono `Concrete`/`Stone`/`Sand` foley. Drop real carpet foley anytime to swap zero-code.
  - `BackroomsLikeAsset-RE.fbx` staged cleanly (`2.02 MB`); Phase 1 showcase walls/floors use watertight Yasu-textured geometry to prevent collider gaps or pivot drift.
  - Verify original attribution links for `tactical-flashlight-4k-pbr`, `class-a-nbc-hazmat`, and `juanjo_sound` Vol. 2 before public Play Store launch.
  - `SteamAudio` uses live `SteamAudioSource` (`libphonon.so`) + lightweight 5 Hz raycast `AudioLowPassFilter` fallback because no desktop-baked `.steamscene` exists in headless CI.
- **Cleanup Reminder:** After pushing & verifying CI, delete temporary Termux staging (`/data/data/com.termux/files/usr/tmp/backrooms_staging`) and helper scripts outside the repo when desired.
- **Next Step:** Commit with exact `[Phase-1][T-100]` message, push to `main`, trigger `build-android.yml`, inspect logs + APK (`libil2cpp.so`, `libphonon.so`, `AndroidManifest.xml`), and test live on Samsung Galaxy A71 4G.
