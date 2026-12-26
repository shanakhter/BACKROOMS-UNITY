# 03 — Technical Architecture Specification

## 1. Platform & Build Stack
* **Title & Package:** **Backrooms: Unlisted** (`com.backrooms.unlisted`)
* **Engine:** Unity `6000.7.0f1` (`ProjectSettings/ProjectVersion.txt`)
* **CI/CD:** GitHub Actions + `game-ci/unity-builder@v6.0.1` (`unityci/editor:ubuntu-6000.7.0f1-android-4`)
* **Launch Target:** Android ONLY (`IL2CPP`, `ARM64`, Landscape). PC stays cleanly decoupled via `IInputProvider` for Optional Phase 6.
* **Core Modules Pre-Enabled (`Packages/manifest.json`):** `androidjni`, `animation` (full paid/custom FPS & entity rigs), `audio` (real recorded SFX/ambience), `imgui`, `jsonserialize`, `physics`, `ui`, `video` (custom Blender-rendered 4:3 VHS cutscenes).

## 2. Mobile 60 FPS Realism Budget (Strict Caps)
* **Target Frame Rate:** Locked 60 FPS on mid-range Android devices (6–8 GB RAM).
* **Real-Time Shadow Lights:** **MAX 1** (local player's flashlight ONLY). Overhead fluorescents and remote teammates' flashlights use `LightShadows.None` + volumetric light-beam cone meshes.
* **Draw Calls:** < 150 per frame (SRP Batcher + GPU instancing on modular architectural kits).
* **Visible Triangles:** < 120,000 on screen at once (enforced by room/distance culling).
* **Textures:** Full PBR sets (Albedo + Normal + Metallic/Roughness + AO) capped at 1024x1024 (2048x2048 max for hero landmark walls) compressed to ASTC 6x6 on Android.
* **Rendering Upgrade:** Phase 0 uses Built-in `Standard` for instant zero-risk APK verification; Phase 1 upgrades cleanly to **URP (Forward+)** with code-generated URP Asset + lightweight bodycam/VHS Renderer Feature.

## 3. Code-Driven Headless Pipeline & Strict Assemblies
1. **No Fragile Hand-Edited Scenes:** `HeadlessAndroidBuilder.cs` builds `Assets/Scenes/Boot.unity` cleanly on every CI run.
2. **8 Automated Pre-Build Self-Tests (`PreBuildSelfTests.cs`):** Run automatically before every APK compile: Deterministic RNG, Grid BFS Connectivity, Frustum Anomaly Safety, Acoustic Noise Filter, Voice Wall Occlusion, RunConfig Scaling, Chapter/DLC Catalog Extensibility, and Human Asset Slot Registry.
3. **Assembly Separation (`.asmdef`):**
   * `Backrooms.Core` — Pure C# contracts, math, RNG, chapter/DLC catalog, asset registry, offline bridges. Zero Editor/Netcode/Vivox dependencies.
   * `Backrooms.Runtime` — MonoBehaviours, `RealAssetLoader`, modular room stitcher, FPS animation controller, AI, audio, video player, UI, Android gates.
   * `Backrooms.Editor` — Headless Android builder, pre-build self-tests, URP asset generator.
   * *(Phase 4)* `Backrooms.Networking` — Isolated Unity NGO 2.x + Multiplayer Services + Vivox 16.x implementation.
4. **Stackable DLCs (Optional Phase 6):** `IContentCatalog` + **Unity Addressables for Android** (`com.unity.addressables.android`) with Play Asset Delivery **On-Demand** packs so Free/Paid DLCs and sequel episodes install cleanly without bloating the base APK.
