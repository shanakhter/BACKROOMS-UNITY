# BACKROOMS: UNLISTED — Session Handoff

## Project Identity
- **Title:** Backrooms: Unlisted (`com.backrooms.unlisted`)
- **Engine:** Unity `6000.7.0f1` | URP **`17.7.0` Forward+** | `com.unity.cloud.gltfast` **`6.22.0`**
- **Target Device:** Samsung Galaxy A71 4G (Snapdragon 730, Adreno 618, 8 GB RAM, 1080×2400 @ 60 Hz AMOLED)
- **Graphics API / Arch:** Vulkan primary (OpenGLES3 fallback) | Linear | ASTC 6×6 | ARM64 IL2CPP | `minSdk 26` | `GameActivity`
- **Audio:** Steam Audio `4.8.1` (`libphonon.so` 20.52 MB + `libaudioplugin_phonon.so` 2.65 MB, Android ARM64 only)

## Phase 1 / T-100 Baseline (Built Green, Run `51984202455`, APK `59.81 MB`)
- **Hardware Benchmark (A71 Screenshot):** `17.3 FPS (66.4 ms) | 439 Draws | 46 SetPass | 247,993 Tris`
- **Root Causes Diagnosed:** 196 separate ceiling quads + unbatched walls/baseboards/troffers/outlets/decals, `DepthNormals` prepass from `SSAO` + `ScreenSpace DecalFeature` on `A71_Balanced`, missing `m_AdditionalLightShadowsSupported`, Hazmat ON by default, un-decimated props/troffers, `FlashlightOptimizer` missing `LoadAllAssetsAtPath` sub-asset check, and missing circular alpha `DustMote_SoftCircle.png` / saved `FX_DustMotes.mat`.

## Phase 1.1 / T-101 Overhaul (Target: `55–60 FPS`, `<90 Draws`, `<65k Tris`)
- **Draw-Call & Tri Cuts:**
  - `Mesh.CombineMeshes` static batching grouped by material → **~14–18 static batches** (`WallsMain`, `WallsAlt`, `Floor`, `SingleCeilingQuad`, `Baseboards`, `Troffer_Clean/Dirty/Aband`, `Outlets`, `LeakSeep`, `LeakDrips`, `CornerAO`).
  - `A71_Balanced` has **NO Depth prepass** (`supportsCameraDepthTexture = false`, `SSAO OFF`, no `DecalFeature`), `m_AdditionalLightShadowsSupported = true` (`512px` flashlight SpotLight shadow, `16m`, 1 cascade), soft `0.1 ms` `CornerAO` strips.
  - `FlashlightOptimizer` reads GLB `Mesh` sub-assets (`LoadAllAssetsAtPath`), decimates `120,376` raw tris → `~3,000` tris; Sampler troffers decimated (`1,824–1,912` → `~780`), smoke (`1,656` → `~340`), VCR (`1,072` → `~360`), cabinet (`808` → `~360`), outlet (`468` → `~260`).
  - `HazmatExplorer_CoOp` trimmed to `~18k / ~8k / ~3.5k` LODs and set **`OFF` by default** on boot (toggleable in `GFX`).
- **Visual Overhaul:**
  - **100% `OfficeCeiling001` (`6×6` tiles, `3.66m` repeat = exact `0.61m` 2ft×2ft tiles)**, zero black borders (`min_lum >= 165`), warm light-grey satin metal T-bars (`Smoothness 0.45–0.55`) vs matte creamy `#DCD8C8` tiles (`0.09–0.15`), `_BumpScale = 1.35`, troffers snapped to `0.61m` grid.
  - **Dust & Beam FX:** `64×64` Gaussian `DustMote_SoftCircle.png` + saved `Resources/Materials/FX_DustMotes.mat` (additive, `maxParticles = 35`, `0.006–0.016m`, `0.85m` ahead of lens) + `Custom/URP_VolumetricBeamCone` saved as `Resources/Materials/FX_VolumetricBeamCone.mat` (`opacity ~0.055`).
  - **Lighting & Materials:** Trilight ambient dropped to ~35% (`#3B3420` / `#282315` / `#14110A`), fog `#1A160B` (`0.040`), 6 spaced `4000K` lights (`#FFF0C8`) with 18m distance culling, HDR `2.7–2.9×` diffusers, `#2D251C` scuffed walnut/rubber baseboard PBR (`Smoothness 0.30–0.40`), sharp `1.35m` carpet UV (`BumpScale 1.35`, `Parallax 0.02`, dry matte `0.09–0.15` vs damp sheen `0.38–0.52`).
  - **Camcorder Optics (Global Volume):** ACES Filmic, `Contrast +14`, `Saturation -8`, `PostExposure 0.14`, `Bloom (0.95 / 0.28 / 0.68, HQ off)`, `ChromaticAberration 0.07`, `FilmGrain Thin1 (0.16)`, `Vignette (0.24 / 0.50)`. GFX panel collapsed to small pill on boot.

## Next Step
- Re-run `fix_t101_textures.py` (using AO + 6×6 T-bar seam mask), commit `[Phase-1][T-101]`, push, trigger `build-android.yml`, inspect logs/APK, and verify **55–60 FPS** on Samsung Galaxy A71 4G.

## Locked Plan — Lightmap Baking (`T-105b` → `T-106`, Approved 2026-12-29)
- **Architecture kept locked:** Unity `6000.7.0f1` | URP `17.7.0` **Forward SDR** (no HDR, no SSAO, no real-time shadows) | single-pass RenderGraph `UnlistedVhsUber` (`59.5 FPS / 16.8 ms` verified on Samsung Galaxy A71 4G with `VHS: ON`) | `ASTC_4x4`, `anisoLevel = 16`, `Trilinear`, `mipMapBias = -0.35` (`-0.15` normals), `QualitySettings.anisotropicFiltering = ForceEnable`.
- **Right now (`T-105b`):** Leave as-is — `NonDirectional`, `maxBounces = 1`, `direct = 64`, `indirect = 512` (Unity rounded `384 -> 512`), `env = 64`, `res = 10`, `aoMaxDistance = 0.45`, `ATrous` + Intel `OpenImageDenoise` (verified `libOpenImageDenoise.so + AVX`), downward-facing `Baked Spot` ceiling lights (`148°` outer / `72°` inner, `1.65–2.00`), `Bloom 0.97 / 0.14 / 0.45`, `timeout-minutes: 90` (`~34.8 min` bake + `~15 min` IL2CPP).
- **Phase 3 / Final Level 0 Map (`T-106`):**
  - Use **`512–1,024 spp` indirect** (do NOT waste ~5 hrs on `4,096 spp`), **`lightmapResolution = 16–20`** (sharper shadows at pillar bases, doorways, and corners), **`maxBounces = 2`** (richer warm yellow bounce onto ceilings/corners), **`ATrous` + `OpenImageDenoise`**.
  - **Bake-once workflow:** Bake the finished `T-106` lightmaps **once** and save/reuse the baked light files (`Lightmap-*.exr` + `LightingData.asset` / baked scene artifact) so normal code and gameplay APK builds skip re-baking and finish in **`~8–10 minutes`**.
  - Also in `T-106`: add real `LODGroup`s on detailed props, troffers, and Hazmat rigs (not on 2-tri flat walls), and evaluate Yasu PBR striped wallpaper + dark rubber baseboards alongside calibrated `lvl0.1` lighting.
