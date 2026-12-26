# 04 — Ultra-Realistic Multiplayer (2–6P) & Proximity Voice (UNITY LOCKED)

**LOCKED STACK:** Unity Netcode for GameObjects 2.x + Unity Multiplayer Services (Sessions/Lobby/Relay) + Unity Vivox 16.x. Photon is NOT used.
**TIMING:** Installed in **Phase 4** after offline Story/Endless/Sandbox core is verified solid on Android. All core interfaces (`IGameSessionBridge`, `IVoiceBridge`, `AcousticNoiseFilter`, `VoiceOcclusionMath`) are already locked in `Backrooms.Core`.

## 1. Cost Summary (Verified Dec 2026)
* **Offline Story / Endless / Sandbox:** **$0 forever**.
* **Unity Lobby & Friends:** **$0 (Free)**.
* **Unity Relay:** First **50 average monthly CCU** (~2.16M online minutes/mo, covering ~1,000–2,400 daily players doing 20–30 min matches) + **150 GiB/mo** free. Above free tier: `$0.16` per extra avg CCU + `$0.09/GiB` (US/EU) or `$0.16/GiB` (Asia/India). Set spend alerts in Unity Dashboard before public launch.
* **Unity Vivox (3D Proximity + Walkie-Talkie):** **Up to 5,000 Peak Concurrent Users (PCU) FREE commercially.**

## 2. Ultra-Realistic Proximity Voice & 2–6P Co-op Design
1. **Wall & Door Voice Muffling (`VoiceOcclusionMath.cs` + `VivoxParticipantTap`):**
   * Mount each remote teammate's `VivoxParticipantTap` `AudioSource` on their avatar's head (`silenceInChannelAudioMix: true`).
   * Raycast 5x/sec against `Wall` and `Door` layers:
     * 0 walls -> crisp 22,000 Hz.
     * 1 wall -> ~1,350 Hz low-pass + 32% gain drop (muffled through drywall).
     * 2+ walls / closed Haldane bulkhead -> ~580 Hz low-pass + 64% gain drop (eerie distant shouts).
2. **Biome-Matched Hallway Reverb (`AudioReverbFilter`):** Damp short decay in Level 0 Offices (~0.55s), long wet metallic tunnel echo in Chapter 3 Overflow (~1.8s), crisp concrete slapback in Haldane Wing.
3. **1991 Analog Walkie-Talkie (`VivoxChannelAudioTap`):** Join 3D `{joinCode}_prox` first and 2D `{joinCode}_radio` second (muted by default). Route radio audio through Unity high-pass (480 Hz) + low-pass (2,700 Hz) + distortion (0.35) + real CEO-supplied squelch click SFX + dynamic proximity static when an entity is near.
4. **Whisper-to-Survive Stealth (`AcousticNoiseFilter.cs`):** Speakerphone echo gate prevents ambient noise false alarms; whispering stays hidden while yelling or keying the walkie-talkie alerts the Stalker (throttled 150 ms scalar reports). Denied mic permission falls back cleanly to **Listen-Only Mode** via `AndroidPermissionGate.cs`.
5. **60 FPS 6-Player Sync (6 Minimal Channels):**
   * (1) 1 `int` seed + rules (every phone stitches identical handcrafted rooms), (2) 6 interpolated transforms + head pitch + 1-byte state flags driving real rigged hazmat animations, (3) `NetworkList<byte>` for doors/breakers/valves/anomalies, (4) Host-authoritative Entity AI, (5) Max 64 dropped markers, (6) Throttled voice loudness floats.
   * Teammates project unshadowed spotlights + soft volumetric light cones and emit 3D surface-matched footsteps + breathing.
