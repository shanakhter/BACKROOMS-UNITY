# 05 — BACKROOMS: UNLISTED Master Production Roadmap

Take months or years as needed. **Never skip a Phase Gate and never ship fake AI-slop placeholders past dev greybox.**

---

## PHASE 0 — Pipeline & Honest Greybox Proof of Life (ACTIVE)
*Goal: Prove headless Unity 6000.7.0f1 + GameCI + 8 pre-build self-tests compile a smooth 60 FPS `BackroomsUnlisted.apk`.*
* **Stage 0.1 (`T-001`):** Push Studio Architecture v5, verify all **8 `PreBuildSelfTests` suites** pass in CI, and build `BackroomsUnlisted.apk`.
* **Stage 0.2 (`T-002`):** CEO tests APK on Android (honest metric greybox room, flashlight shadows, touch move/look, zero crashes) and delivers the **Phase 1 Real Asset Pack** (Level 0 modular wall/floor/ceiling meshes + PBR textures + real fluorescent audio + FPS arm/flashlight rig).
* **PHASE 0 GATE:** Clean playable APK verified on CEO's phone.

---

## PHASE 1 — URP Photorealism, Real Hand-Crafted Kits & FPS Animations
*Goal: Replace all dev greybox with real human-crafted art, full PBR shaders, and full rigged FPS animations.*
* **Stage 1.1:** Upgrade to **URP (Forward+)** via code-generated URP Asset (1 shadow light cap, soft shadows, linear color space, ASTC textures).
* **Stage 1.2:** Build `HandcraftedRoomAssembler` consuming `SectorGridMath` + `DeterministicRng` to stitch **CEO-supplied modular architectural kits & sculpted room chunks** (`.glb`/`.fbx` walls with baseboards, drop ceilings, recessed fixtures, doorways, pillars, closets) — zero raw cube walls.
* **Stage 1.3:** Integrate **CEO-supplied full FPS arm rig & paid/custom animation pack** (`PlayerMotor`, `FpsArmsAnimator`, flashlight raise/click, sprint/crouch sway, stamina, real surface footsteps).
* **Stage 1.4:** Build lightweight URP Bodycam/VHS post-processing feature + clean widescreen diegetic REC HUD.
* **PHASE 1 GATE:** Walking through handcrafted, PBR-lit Level 0 corridors with real animated FPS hands and real audio feels indistinguishable from a dedicated PC horror game at 60 FPS on Android.

---

## PHASE 2 — Shifting Architecture, Real VFX & Sculpted Acoustic Entity AI
*Goal: Bring real dread with unseen architecture shifts, sculpted entities, hiding, and physical VFX.*
* **Stage 2.1:** Wire `FrustumAnomalyEvaluator` into `RuntimeAnomalyDirector` to swap handcrafted corridor/door modules behind players' backs + trigger fluorescent flicker VFX & electrical sound cues.
* **Stage 2.2:** Implement hiding spots (utility closets, maintenance desks) with real FPS hide/peek animations and recorded heartbeat/breathing audio.
* **Stage 2.3:** Add runtime `NavMeshSurface` + wire **CEO-supplied sculpted & animated Stalker entity** into the acoustic AI state machine (`Dormant` -> `InvestigateNoise` -> `StalkEdgeOfLight` -> `Pursuit` -> `SearchLastKnown`).
* **Stage 2.4:** Implement exploration gear with real models/VFX (chalk/glowsticks, handheld cassette/radio detector, flashlight dust motes VFX).
* **PHASE 2 GATE:** Tense, grounded cat-and-mouse horror loop with zero fake art.

---

## PHASE 3 — Complete Single-Player Modes (Endless + Sandbox) & Real Biomes
*Goal: Ship a complete, deeply replayable offline Android build before networking.*
* **Stage 3.1:** Build grounded interactive props & puzzles with real 3D models/animations/VFX (circuit breaker lever pulls + spark VFX, Haldane bulkhead overrides).
* **Stage 3.2:** Endless floor descent loop (reach exit bulkhead -> increment depth -> stitch next handcrafted sector).
* **Stage 3.3:** Clean Main Menu, `IContentCatalog` Chapter Select, and **Sandbox Modifier Panel** (Seed, Entities ON/OFF, Anomaly Level, Infinite Battery, Lighting Presets).
* **Stage 3.4:** Integrate CEO-supplied handcrafted architectural kits & PBR packs for **Showroom Echo**, **Flooded Overflow**, and **Haldane Surveillance** biomes.
* **PHASE 3 GATE:** Complete offline Endless + Sandbox build verified on Android.

---

## PHASE 4 — Ultra-Realistic 2–6 Player Android Multiplayer & Proximity Voice (Unity Stack)
*Goal: Add rock-solid 2–6P co-op and wall-occluded proximity voice on top of the proven offline core.*
* **Stage 4.1:** Add UGS UPM packages (`NGO 2.x`, `Multiplayer Services`, `Vivox 16.x`), create `Backrooms.Networking.asmdef`, and verify 2–6P room codes + Vivox Participant Taps + wall occlusion + walkie-talkie on 2 real Android phones.
* **Stage 4.2:** Wire `NgoSessionBridge` syncing the 6 minimal channels + **CEO-supplied rigged 1991 Haldane Hazmat player avatars** with synced locomotion, head pitch, radio raise animation, and volumetric flashlight cones.
* **Stage 4.3:** Wire `VivoxVoiceBridge` + `VoiceOcclusionMath` + biome reverb + real walkie-talkie squelch SFX + `AcousticNoiseFilter`.
* **Stage 4.4:** Co-op polish: squad-scaled puzzles (2–6P), teammate revive animations, host-disconnect recovery, spatialized teammate footsteps.
* **PHASE 4 GATE:** 2–6 Android phones playing together smoothly with realistic muffled voices through walls and analog radio distortion.

---

## PHASE 5 — Full 5-Chapter Story Campaign (~2.5–4 Hours) & Blender 4:3 VHS Cutscenes
*Goal: Deliver the rich handcrafted narrative campaign powered by `IContentCatalog`.*
* **Stage 5.1:** Build `ArchivalVideoCutscenePlayer` supporting **CEO custom Blender-rendered 4:3 VHS `.mp4` cutscenes & found tapes** (via `VideoPlayer` with clean 4:3 pillarboxes + subtitles) + Chapter Checkpoint Save System.
* **Stage 5.2:** Author **Chapter 1: The Seam** & **Chapter 2: The Showroom Echo** using handcrafted landmark rooms, real props, and sculpted Echo simulacra.
* **Stage 5.3:** Author **Chapter 3: The Overflow** & **Chapter 4: The Listening Floor** (flooded acoustic stealth, valve crank animations, live Haldane CRT monitor feeds, Stalker voice mimicry).
* **Stage 5.4:** Author **Chapter 5: Floor Unlisted (The Threshold Finale)** & Blender-rendered 4:3 archival epilogue.
* **PHASE 5 GATE:** Complete **Backrooms: Unlisted v1.0** Android launch candidate.

---

## OPTIONAL PHASE 6 — Stackable DLCs, Binaural Audio, Store Release & Future PC Port
* **Stage 6.1 (Optional — Stackable Free & Paid DLC Engine):** Wire `com.unity.addressables.android` + Play Asset Delivery **On-Demand** packs into `IContentCatalog` for Free DLCs, Paid Expansions (*The Poolrooms Tape*, *Haldane 1988*), and future *Backrooms: Unlisted II* episodes.
* **Stage 6.2 (Optional — Binaural HRTF Audio):** Plug in Google Android XR Audio SDK / Steam Audio / Meta XR Audio on Vivox Participant Taps.
* **Stage 6.3 (Optional — Google Play Release):** Signed keystore, `.aab` Play Store bundle, graphics tiers, sensitivity & mic calibration UI, Google Play Billing entitlements for paid DLCs.
* **Stage 6.4 (Optional Future — PC Port):** Implement `DesktopInputProvider` + Windows/Linux GameCI targets + higher PC lighting/post presets.
