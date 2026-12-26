# 06 — Art, Audio & Human-Crafted CEO Asset Pipeline (Zero AI-Slop)

## 1. The Core Philosophy: Real Human Craft Only
AI is great at writing clean C# systems, networking, AI state machines, and build pipelines — and **terrible** at faking human art, sculpting believable horror spaces, animating first-person hands, and crafting cinema-grade sound design.

Therefore, **Backrooms: Unlisted** strictly separates responsibilities:
* **AI Engineers (Neon & Helium):** Build rock-solid C# systems, modular room assemblers, animation controllers, VFX hooks, audio mixers, and video cutscene players. **NEVER fake finished art in code.**
* **CEO (Human Art Director & Asset Provider):** Provides **any and all real human-crafted, custom Blender, or paid assets** whenever a system needs them — including:
  1. **Custom Blender Models & Hand-Crafted Rooms:** Sculpted walls with baseboards/outlets/seams, sagging drop ceilings, recessed fluorescent housings, doorways, pillars, furniture showrooms, flooded tunnels, Haldane wired-glass CRT booths, full handcrafted story landmark rooms (`.glb` / `.fbx`).
  2. **Real Full PBR Material Sets:** Seamless 1024x1024 (or 2048x2048 hero) Albedo + Normal + Roughness/Metallic + AO maps for every surface.
  3. **Paid / Custom FPS Rig & Full Animation Sets:** Rigged first-person arms/hands + props (flashlight, 1991 walkie-talkie, camcorder, glowstick) with complete human-animated clips (Idle, Walk, Sprint, Crouch, ToggleLight, RadioRaise, BreakerPull, ValveCrank, DoorOpen, ClosetHide, Revive).
  4. **Sculpted Entities & Co-op Character Models:** Hand-sculpted, rigged, animated Stalker, Echoes, and 1991 Haldane Hazmat player avatars.
  5. **Real Sound Design & Recorded Audio:** Authentic fluorescent hum loops, multi-variation damp carpet / concrete / water footsteps, breathing, heartbeats, metallic breaker clanks, valve creaks, analog walkie-talkie squelches, ambient room tones, and real voice acting / tape narration.
  6. **Real VFX Assets:** Flashlight dust particles, electrical breaker spark bursts, ceiling water drips, CRT scanline/static overlays.
  7. **Custom Blender-Rendered 4:3 VHS Cutscenes & Found Tapes:** Real `.mp4` / `.webm` video renders played natively through Unity's `VideoPlayer` in true 4:3 framing.

---

## 2. How the "Ask, Never Fake" Pipeline Works in Practice
1. **Before building any visual/audio feature, Helium checks `tracking/ASSET_MANIFEST.json`.**
2. **If the real asset is not in `Assets/Resources/...` yet:**
   - Helium writes the full loading & animation/audio/VFX wiring using `RealAssetLoader` (pointing to the exact agreed resource path).
   - Helium sets `"status": "REQUESTED_FROM_CEO"` in `tracking/ASSET_MANIFEST.json` and lists the exact file path, format, rig/scale rules, and mobile budget under **`ACTIVE ASSET REQUESTS FOR CEO`** in `tracking/HANDOFF.md`.
   - For early code verification ONLY, the build falls back to an **honest neutral grey metric dev-grid** (never fake Perlin-noise yellow wallpaper or cheesy synthesized buzz).
3. **When the CEO drops the real asset into the repo:**
   - Drop the file into the exact `Assets/Resources/...` path listed in `tracking/ASSET_MANIFEST.json` (and mark status `"DELIVERED_BY_CEO"` or tell Helium it's ready).
   - Next GameCI APK build automatically binds the real PBR texture set, 3D mesh, animation, VFX, audio clip, or Blender video with **zero manual Unity Editor clicking**.

---

## 3. Technical Import Standards (For CEO's Blender Exports & Paid Assets)
Follow these simple specs so every asset you drop in works cleanly on Android ARM64 at 60 FPS:
* **3D Models (`.glb` or `.fbx`):**
  * Scale: `1.0 unit = 1 meter` (wall height standard: `3.2 meters`, corridor module grid footprint: `4.0m x 4.0m` wide so 6 players never jam).
  * Orientation: `Y-up`, front facing `+Z`, pivot at bottom-center (or corner-snap origin for modular wall pieces as noted per slot).
  * Poly Budgets: Modular wall/floor/ceiling kit piece `< 1,500 tris`; interactive prop `< 2,500 tris`; Co-op Hazmat character `< 6,000 tris`; FPS arms + held item `< 10,000 tris`; Hero Stalker Entity `< 10,000 tris`.
* **PBR Textures (`.png` / `.tga`):**
  * Power-of-two (`512`, `1024`, max `2048` for hero walls).
  * Naming convention inside folder: `Name_Albedo.png`, `Name_Normal.png`, `Name_Mask.png` (or `Name_Roughness.png`), `Name_AO.png`.
* **Animations & Rigs (`.fbx`):**
  * Humanoid rig for characters/entities (or Generic rig for FPS arms with matching bone hierarchy); export animations at 30 FPS to keep APK size lean.
* **Audio (`.ogg` / `.wav`):**
  * Loops (ambience/hum): `.ogg` mono (or stereo for non-positional room tone), 44.1 kHz.
  * 3D spatial SFX (footsteps, breakers, entity, squelch): `.wav` or `.ogg` **mono** (Unity 3D spatialization requires mono clips).
* **Blender-Rendered 4:3 VHS Cutscenes (`.mp4`):**
  * H.264 video + AAC audio, `1440x1080` or `960x720` (native 4:3 aspect ratio), 24 or 30 FPS, ~4–6 Mbps bitrate for crisp playback and small mobile APK footprint.
