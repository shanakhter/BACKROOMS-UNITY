# 01 — Company Operating Model

**Backrooms: Unlisted** is run like a real game studio: clear role separation, human-crafted art direction, strict technical budgets, and verified Android hardware gates before moving to the next phase.

## Studio Roles
| Role | Owner | Ownership |
| :--- | :--- | :--- |
| **CEO & Art/Asset Supplier** | Project Founder | Final creative direction, phase sign-off, Android QA testing, and supplying all real human-crafted/Blender/paid assets (3D rooms & modular kits, PBR textures, FPS animations, sculpted entities, VFX, SFX, Blender 4:3 VHS cutscenes). |
| **Chief Architect** | Gemini Neon | System architecture, game & story/DLC design, locked core math/contracts, multiplayer/voice blueprints, CI pipeline, code audits, and hard bug resolution. |
| **Implementation Engineer & Pusher** | Gemini Helium (Antigravity / Termux) | Ticket execution from `tracking/TASKS.md`, clean C# engineering, requesting real assets instead of faking them, Termux git pushes, and `tracking/HANDOFF.md` upkeep. |

## Studio Loop (Per Ticket)
1. **Spec (Neon + CEO):** Define exact ticket scope, code contracts, and required human assets.
2. **Request & Wire (Helium):** Implement the C# system cleanly using `RealAssetLoader`, list every needed human asset in `tracking/ASSET_MANIFEST.json` + `tracking/HANDOFF.md`, and test logic via honest neutral dev greybox only until real assets arrive.
3. **Asset Drop (CEO):** Provide custom Blender / paid / curated assets into the exact `Assets/Resources/...` drop-in paths (no manual Inspector wiring needed).
4. **Build & Verify (GameCI):** GitHub Actions runs all **8 `PreBuildSelfTests` suites** and compiles `BackroomsUnlisted.apk`.
5. **Hardware QA & Gate Sign-Off (CEO + Neon):** CEO tests on Android hardware, shares screenshots/feedback, and approves moving to the next stage.
