# BACKROOMS: UNLISTED — Atomic Task Backlog

**Rule for Gemini Helium:** Work on **ONE** ticket at a time. Obey the **Zero AI-Slop Law**: never fake human art, animations, VFX, or audio—always wire `RealAssetLoader` and request real assets from the CEO in `tracking/ASSET_MANIFEST.json` and `tracking/HANDOFF.md`.

---

## PHASE 0 — Pipeline & Honest Dev Greybox Proof of Life

### [T-001] Install Studio Architecture v5 & Compile First Playable APK
- **Status:** `READY`
- **Owner:** Gemini Helium (Antigravity)
- **Scope:**
  1. Place all 42 files from `Backrooms_Unlisted_Studio_v5.zip` cleanly at the root of `BACKROOMS-UNITY` (remove any leftover older test files).
  2. Verify `.github/workflows/build-android.yml`, `Packages/manifest.json`, and `ProjectSettings/ProjectVersion.txt` (`6000.7.0f1`).
  3. Commit with `[Phase-0][T-001] Initialize Backrooms: Unlisted studio architecture v5 and Phase 0 build` and push to `main`.
  4. Trigger `.github/workflows/build-android.yml` (`workflow_dispatch`) and monitor until completion.
- **Acceptance Criteria:**
  - `PreBuildSelfTests.RunAllOrThrow()` passes all **8 suites** inside the CI log.
  - `HeadlessAndroidBuilder.BuildApk()` exits cleanly with 0 errors.
  - `Backrooms-Unlisted-APK` artifact uploads containing `BackroomsUnlisted.apk`.
  - `tracking/HANDOFF.md` is updated with commit hash and CI run URL/result.

### [T-002] CEO Android Hardware Verification & Phase 1 Asset Drop (Phase 0 Gate)
- **Status:** `WAITING_ON_T-001`
- **Owner:** CEO (Executor)
- **Scope:**
  1. Install `BackroomsUnlisted.apk` on Android phone.
  2. Verify: smooth 60 FPS landscape gameplay, honest metric dev-greybox room (or real PBR textures if already dropped), crisp shadow-casting flashlight + ON/OFF toggle, left virtual thumbstick, right camera look, `● REC` overlay, zero crashes.
  3. Approve Phase 0 and supply Phase 1 real handcrafted assets (`KIT_L0_MODULAR_ARCH`, `PBR_L0_*`, `RIG_FPS_ARMS_FULL_ANIMS`, `AUD_L0_FLUORESCENT_HUM`, `AUD_SFX_FOOTSTEPS_PACK`).

---

## PHASE 1 — URP Photorealism, Hand-Crafted Modular Kits & Full FPS Animations (LOCKED UNTIL PHASE 0 GATE)

### [T-101] Upgrade to URP (Code-Generated Forward+ URP Asset)
- **Status:** `LOCKED_PENDING_PHASE_0`
- **Owner:** Neon (package version check) -> Helium (implementation)
- **Scope:** Pin Unity `6000.7.0f1`-verified URP version in `Packages/manifest.json`, generate `BackroomsURPAsset` via Editor script (Forward+, 1 shadow light, soft shadows, MSAA 2x), upgrade `RealAssetLoader` PBR material binding to `Universal Render Pipeline/Lit`.

### [T-102] Hand-Crafted Modular Room Stitcher (`HandcraftedRoomAssembler.cs`)
- **Status:** `LOCKED_PENDING_PHASE_0`
- **Owner:** Helium
- **Scope:** Consume `SectorGridMath` + `DeterministicRng` to instantiate **CEO-supplied modular architectural `.glb`/`.fbx` meshes & PBR material sets** (walls with baseboards, doorways, drop ceilings, recessed fluorescent housings, pillars, closets). Use honest metric greybox ONLY for any specific slot not yet dropped by the CEO, and log every missing slot explicitly.

### [T-103] Full Rigged FPS Arms, Paid/Custom Animations & Player Motor
- **Status:** `LOCKED_PENDING_PHASE_0`
- **Owner:** Helium
- **Scope:** Wire CEO-supplied `FPS_Arms_Rig.fbx` and animation clips (Idle, Walk, Sprint, Crouch, FlashlightToggle, Interact) into `PlayerMotor.cs`, `FpsArmsAnimator.cs`, `FlashlightController.cs`, and `FootstepAudioController.cs` (loading real recorded footsteps).

### [T-104] Diegetic Widescreen Viewfinder HUD & Touch Controls Polish
- **Status:** `LOCKED_PENDING_PHASE_0`
- **Owner:** Helium
- **Scope:** Clean battery bar, sprint/crouch/interact context buttons, pause/sandbox menu trigger, and safe-area margins for notched Android screens.

---

## PHASE 2–5 (CORE QUEUE — DETAILED BY NEON AT EACH PHASE GATE)
- **T-201:** Wire `FrustumAnomalyEvaluator` into `RuntimeAnomalyDirector` (unseen swaps of handcrafted corridor modules + real flicker/spark VFX).
- **T-202:** Hiding closet system with real FPS hide/peek animations + recorded breathing/heartbeat audio.
- **T-203:** Runtime `NavMeshSurface` + wire CEO-supplied sculpted & animated **Stalker Entity** into acoustic AI state machine.
- **T-301:** Grounded Sector 01 interactive props & puzzles (CEO BreakerBox, BulkheadDoor, spark VFX, recorded audio) + Endless depth loop.
- **T-302:** Main Menu + `IContentCatalog` Chapter Select + Sandbox Modifier UI + handcrafted biome kits (Showroom Echo, Overflow, Haldane Wing).
- **T-401:** Isolated 2–6P Unity NGO 2.x + Multiplayer Services + Vivox 16.x Audio Taps greybox lobby verification on 2 Android phones.
- **T-402:** Wire `NgoSessionBridge` + CEO rigged 1991 Haldane Hazmat avatars + `VivoxVoiceBridge` + `VoiceOcclusionMath` + biome reverb + real walkie-talkie squelch SFX + `AcousticNoiseFilter`.
- **T-501:** Build `ArchivalVideoCutscenePlayer` (native 4:3 playback of CEO custom Blender-rendered `.mp4` VHS cutscenes via `VideoPlayer` + subtitles) & Chapter Checkpoint Save System.
- **T-502:** Handcrafted Story Chapters 1 & 2 (**The Seam** & **The Showroom Echo**).
- **T-503:** Handcrafted Story Chapters 3 & 4 (**The Overflow** & **The Listening Floor**).
- **T-504:** Handcrafted Story Chapter 5 (**Floor Unlisted**) & Blender 4:3 archival epilogue.

---

## OPTIONAL PHASE 6 (STACKABLE DLCS, EXPANSIONS & RELEASE QUEUE)
- **T-601 (Optional — DLC Engine):** Integrate `com.unity.addressables.android` + Play Asset Delivery (On-Demand packs) wired to `IContentCatalog` for Free DLCs, Paid Expansions, and future Sequel Episodes.
- **T-602 (Optional — Binaural Audio):** Integrate HRTF Binaural Audio Spatializer (Google Android XR Audio SDK / Steam Audio / Meta XR Audio) on Vivox Participant Taps.
- **T-603 (Optional — DLC Pack 01):** Author handcrafted *The Poolrooms Tape* standalone DLC chapter + Stalker voice-mimicry upgrade.
- **T-604 (Optional — Google Play Release):** Signed `.aab` release workflow, graphics presets, mic calibration UI, and Google Play Billing entitlements for paid DLC packs.
- **T-605 (Optional Future — PC Port):** Implement `DesktopInputProvider` (keyboard/mouse/gamepad) + Windows/Linux GameCI targets.
