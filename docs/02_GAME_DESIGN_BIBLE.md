# 02 — BACKROOMS: UNLISTED — Game Design Bible

## 1. Identity & Vision
* **Official Title:** **Backrooms: Unlisted** (`com.backrooms.unlisted`)
* **Standard:** Zero AI-slop, zero cheap box-maze filler. Grounded, human-crafted visual realism paired with tight analog-horror gameplay on Android (with future PC support kept clean behind `IInputProvider`).

## 2. Five-Influence Pillar Matrix (Strict Job Per Inspiration)
| Influence | What Backrooms: Unlisted Keeps | What We Cut |
| :--- | :--- | :--- |
| **A24 *Backrooms* Film (Kane Parsons)** | Grounded 1990s human drama, the glowing seam behind a basement panel, Haldane surveillance mystery, spaces twisting around memory & dread, silent Echoes | Passive walking-simulator pacing |
| ***Backrooms Liminality*** | Realistic bodycam optics, auto-exposure delay, physical handheld camera/arm weight, authentic fluorescent room acoustics | Empty featureless halls with no progression |
| ***Backrooms: Escape Together*** | High-tension squad problem-solving, physical interactive props, corridors shifting when nobody is looking | Heavy PC-only real-time GI that kills mobile FPS |
| ***Escape the Backrooms*** | Distinct handcrafted biomes, practical tools (flashlight, walkie-talkie, chalk/glowsticks, VHS tapes) | Generic wiki lore overload & arcade UI clutter |
| ***Noclip: Backrooms Multiplayer*** | Seamless 2–6 player mobile co-op, proximity voice, crisp hiding spots, comfortable phone controls | Goofy arcade chase loops |

## 3. World-Building Standard: Hand-Crafted Craft, Not Code-Generated Boxes
* **Story Mode (100% Hand-Crafted Levels):** Every chapter is built from real sculpted architectural kits and hand-authored Blender / paid room setpieces (baseboards, sagging ceiling panels, wall stains, power conduits, furniture showrooms, flooded drainage basins, wired-glass Haldane CRT booths).
* **Endless & Co-op Mode (Hand-Crafted Modular Room Stitching):** Instead of generating raw cube walls in code, the deterministic seed engine stitches together **real human-crafted modular room chunks** (`.glb`/`.fbx`/prefabs supplied by the CEO) with guaranteed BFS connectivity so every run looks sculpted while staying 100% synced across 2–6 Android phones.
* **Full FPS Hands & Paid/Custom Animations:** First-person gameplay uses real rigged arms and human-animated state machines (holding/clicking the flashlight, raising the 1991 walkie-talkie, cranking valves, pulling heavy breaker levers, peeking through closet vents) — never invisible floating cameras or jerky code-tweened blocks.
* **Visual Framing:** Native full-screen **widescreen** during active gameplay (clean `● REC` corner stamp, battery bar, radio channel indicator). **Pillarboxed 4:3 archival VHS** strictly for chapter cutscenes and recovered tapes—supporting **custom Blender-rendered `.mp4` videos** played natively via `VideoPlayer`.

## 4. Three Modes Sharing One Core (`RunConfig` + `IContentCatalog`)
| Mode | Players | Scope | Details |
| :--- | :--- | :--- | :--- |
| **1. Story Campaign** | 1P (Offline) | **~2.5 to 4-hour AA/AAA campaign** across **5 chapters** + stackable Free/Paid DLCs | Full narrative in `docs/07_STORY_CAMPAIGN_AND_DLC_BIBLE.md`. |
| **2. Endless & Sandbox** | 1P (Offline) | Infinite / Custom | Seeded stitching of handcrafted modular rooms + Sandbox Modifiers (Entities ON/OFF, Anomaly Frequency, Infinite Battery, Lighting Presets). |
| **3. Multiplayer Co-op** | 2–6P (Android) | 15–25 min expeditions | 6-character room codes, identical stitched layout from 1 seed, squad-scaled objectives (2–4 breakers), wall-occluded 3D proximity voice + 1991 walkie-talkies, teammate revives. |
