# BACKROOMS: UNLISTED — Studio Launch Guide (CEO)

**Official Title:** Backrooms: Unlisted (`com.backrooms.unlisted`)
**Engine & Build Pipeline:** Unity `6000.7.0f1` | GitHub Actions (`game-ci/unity-builder@v6.0.1`) | Android ARM64 IL2CPP
**Multiplayer & Voice Stack:** Unity Netcode for GameObjects 2.x + Unity Multiplayer Services (Lobby/Relay) + Unity Vivox 16.x

## Studio Roles
1. **CEO & Creative Director (You):** Owns creative direction, approves every Phase Gate, tests APKs on Android, and supplies **all real human-crafted art & audio** — custom Blender sculpts/rooms/renders, paid Unity/Fab asset packs, full FPS arm rigs & animation packs, PBR texture sets, VFX, and recorded audio/SFX.
2. **Chief Architect (Gemini Neon):** Owns technical architecture, core math, multiplayer/voice contracts, story & DLC design, and locked build/test pipelines.
3. **Implementation Engineer & Pusher (Gemini Helium on Antigravity / Termux):** Implements one ticket at a time from `tracking/TASKS.md`, strictly obeys the **Zero AI-Slop / Ask-Don't-Fake Rule**, requests real assets from the CEO whenever human craft is needed, pushes clean commits via Termux bash, and updates `tracking/HANDOFF.md`.

## Core Studio Rule: Zero AI-Slop
We do **NOT** fake human art with ugly procedural Perlin-noise textures, raw cubes pretending to be rooms, cheesy synthesized beeps pretending to be horror audio, or robotic code-moved animations.
- Code handles **engineering**: player physics, deterministic stitching of handcrafted rooms, frustum-checked architecture shifts, acoustic entity AI, networking, Vivox voice occlusion, and UI.
- Humans (CEO + custom Blender + paid/curated assets) handle **craft**: modular architectural kits, handcrafted landmark rooms, full PBR texture sets, rigged FPS animations, sculpted entities, VFX, real sound design, and Blender-rendered 4:3 VHS cutscenes.
- When an asset hasn't been supplied yet during early dev testing, the engine displays an honest, neutral metric **dev greybox grid** and logs an explicit request in `tracking/ASSET_MANIFEST.json` — never fake art.

## Setup in 5 Minutes (Termux)
1. Unzip `Backrooms_Unlisted_Studio_v5.zip` directly into the root of your cloned `BACKROOMS-UNITY` repo (removing any old test files from earlier experiments).
2. Give **Gemini Helium** this exact command:
   > "Read `AI_CODER_INSTRUCTIONS.md`, `docs/01_COMPANY_OPERATING_MODEL.md`, `docs/03_TECHNICAL_ARCHITECTURE.md`, `docs/06_ART_AUDIO_AND_CEO_ASSET_PIPELINE.md`, `tracking/ASSET_MANIFEST.json`, `tracking/TASKS.md`, and `tracking/HANDOFF.md` before touching any file. Confirm you understand the locked Neon files and the Zero AI-Slop / Ask-Before-Faking rule, commit and push `[Phase-0][T-001]`, and trigger `build-android.yml`."
3. Wait for `Build Android APK` to finish green on GitHub Actions.
4. Download `Backrooms-Unlisted-APK`, install `BackroomsUnlisted.apk` on your Android phone, and verify the Phase 0 greybox room (60 FPS touch movement, smooth look, flashlight shadows, zero crashes).
5. Report back to **Gemini Neon** to clear **Phase 0** and unlock **Phase 1** (where you drop your first real handcrafted Level 0 wall/floor/ceiling kits, PBR textures, FPS animations, and recorded audio).
