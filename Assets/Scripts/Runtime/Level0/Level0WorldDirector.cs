using System;
using System.Collections.Generic;
using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// Orchestrates the original 5-zone 26x20 Level 0 map:
    /// - Zone detection (1..5), date stamps & Auto-WB transitions
    /// - Chalk checkpoints (C1..C5) & 15-item Evidence Box persistence
    /// - Scripted environmental beats (vanishing entry, wet tile drop, 5-step blackout wave,
    ///   ceiling tile settle, breaker B1..B8 puzzle, 120s sodium ramp)
    /// - Strict global cap of <= 3 active dynamic room lights (+ 1 player torch = <= 4 total)
    /// - Evolving Zone 1 Tape Deck menu background mutations (0..4)
    /// </summary>
    public sealed class Level0WorldDirector : MonoBehaviour
    {
        public const float CellSize = 3.0f;
        public const float CeilingHeight = 3.416f;
        public const int MapWidth = 26;
        public const int MapDepth = 20;
        public const int MaxDynamicRoomLights = 3;

        public const string PrefsEvidencePrefix = "Unlisted_Ev_";
        public const string PrefsCheckpointKey = "Unlisted_Checkpoint";
        public const string PrefsMenuMutationKey = "Unlisted_MenuMutation";
        public const string PrefsRosterIndexKey = "Unlisted_RosterIdx";

        [Serializable]
        public struct EvidenceDefinition
        {
            public string id;
            public string title;
            public int zone;
            public string note;
        }

        [Header("Player & Mode")]
        public Transform playerTransform;
        public bool isCoopSplitActive;

        [Header("Zone 1 - Vanishing Entry & Menu")]
        public GameObject entryExitWallClosed;
        public GameObject entryExitFrameOpen;
        public GameObject[] menuMutationObjects = new GameObject[5];
        public Transform menuCameraAnchor;

        [Header("Zone 2 - Wet Hall & Archive")]
        public Transform wetTileDropTransform;
        public GameObject archiveTapeLog1Prop;

        [Header("Zone 3 - Blackout Wave (Pooled <= 3 Dynamic Lights)")]
        public Light[] blackoutWaveLights = new Light[3];
        public Renderer[] blackoutWaveDiffusers = new Renderer[5];
        public UnityEngine.Material diffuserLitZ3Mat;
        public UnityEngine.Material diffuserWarmNewMat;
        public UnityEngine.Material diffuserDeadMat;
        public Light f3NewWarmLight;
        public Transform zone3DropTile;
        public GameObject tapeLog2Prop;

        [Header("Zone 4 - Doors & Breakers")]
        public Level0DoorInteractable fireDoorD;
        public Level0DoorInteractable magLockM;
        public Level0DoorInteractable glassDoorG;
        public Level0DoorInteractable soloBypassShutter;
        public Level0DoorInteractable patchedWallP;
        public Level0DoorInteractable exitSteelX;
        public Light zone4HallLight;
        public Light zone4WestLight;
        public Level0BreakerSwitch[] breakerSwitches = new Level0BreakerSwitch[8];

        [Header("Zone 5 - Stairwell & Level 1 Threshold")]
        public Light sodiumLampLeft;
        public Light sodiumLampRight;
        public Renderer sodiumTubeLeft;
        public Renderer sodiumTubeRight;
        public UnityEngine.Material sodiumTubeMat;

        [Header("Checkpoints")]
        public Transform[] checkpointSpawns = new Transform[5];

        [Header("All Managed Dynamic Room Lights")]
        public List<Light> managedDynamicLights = new List<Light>();

        // Cached callbacks for BackroomsLevel0Controller / UnlistedCamcorderUI / UnlistedVhsController
        public event Action<int, string> OnZoneChanged;
        public event Action<string, float> OnSubtitleRequested;
        public event Action<string, string, int> OnEvidenceLogged;
        public event Action<float> OnAutofocusPulse;
        public event Action<float> OnGlitchBurstRequested;
        public event Action<float, Color> OnWhiteBalanceShift;
        public event Action<float> OnStressExposureOffset;
        public event Action<int> OnCheckpointActivated;
        public event Action OnLevel1ExitReached;

        // Public live state
        public int CurrentZone { get; private set; } = 1;
        public int HighestCheckpoint { get; private set; }
        public int MenuMutationIndex { get; private set; }
        public int DiscoveredEvidenceCount { get; private set; }
        public bool IsExitUnlocked { get; private set; }
        public bool HasReachedExit { get; private set; }

        // Internal trigger flags (no per-frame allocations)
        private bool _entryVanished;
        private bool _z1BallastFalseAlarmFired;
        private bool _z2WetTileDropped;
        private bool _z3BlackoutStarted;
        private int _z3BlackoutStep;
        private float _z3BlackoutTimer;
        private bool _z3TileDropTriggered;
        private float _z3TileDropDelay;
        private bool _z3TileDropped;
        private bool _z3PowerReturned;
        private bool _z3ExitCutFired;
        private bool _z5Log3Fired;
        private bool _z5SodiumActive;
        private float _z5SodiumTimer;
        private float _z1BallastTimer;
        private bool _z1BallastActive;
        private float _z4TrapDarkTimer;
        private float _z4HallToggleFlicker;
        private float _wetTileStartY;
        private float _z3DropTileStartY;
        private int _lastCellX = -1;
        private int _lastCellZ = -1;
        private bool _b4On = true;
        private bool _b1On = true;
        private float _zoneCheckAccum;
        private float _darkAutofocusCooldown = 4.0f;

        private readonly Color _sodiumStart = new Color(0.851f, 0.420f, 0.541f, 1f); // #D96B8A
        private readonly Color _sodiumEnd = new Color(1.000f, 0.604f, 0.180f, 1f);   // #FF9A2E

        private static readonly string[] ZoneStampLabels =
        {
            "",
            "ZONE 1 · INTAKE BAY · 98-11-04",
            "ZONE 2 · WET HALL · 98-11-04",
            "ZONE 3 · BLACKOUT CORR · 98-11-04",
            "ZONE 4 · BREAKER WING · 98-11-04",
            "ZONE 5 · FLOOR 1 STAIR · 98-11-04"
        };

        // 15 canonical micro-detail definitions matching the Blueprint verbatim
        public static readonly EvidenceDefinition[] CanonicalEvidence =
        {
            new EvidenceDefinition { id = "ev01_pencil", title = "Pencil Measurements", zone = 1, note = "58' 0\", 58' 9\", and 61' 4\" crossed out by hand." },
            new EvidenceDefinition { id = "ev02_deskcrush", title = "Desk Leg Crush Marks", zone = 1, note = "Four square indentations left by heavy steel legs." },
            new EvidenceDefinition { id = "ev03_extinguisher", title = "Signed Fire Extinguisher", zone = 1, note = "Inspection tag stops abruptly in February." },
            new EvidenceDefinition { id = "ev04_stickynote", title = "BACK IN 5 Note", zone = 1, note = "Sun-faded yellow slip curled at the bottom edge." },
            new EvidenceDefinition { id = "ev05_outlet", title = "Shoulder-Height Outlet", zone = 1, note = "Mounted sideways with a looped brown power cord." },
            new EvidenceDefinition { id = "ev06_offsetgrid", title = "Offset Ceiling Grid", zone = 2, note = "Tile seams shifted 30 cm off the adjoining corridor." },
            new EvidenceDefinition { id = "ev07_tideline", title = "40 cm Tide Line", zone = 2, note = "Uniform brown waterline along both lower walls." },
            new EvidenceDefinition { id = "ev08_papercup", title = "Full Paper Cup", zone = 2, note = "Placed under the damp stain and completely full." },
            new EvidenceDefinition { id = "ev09_tubebreak", title = "Broken Tube Pattern", zone = 2, note = "Only the sixth fixture lights its north tube." },
            new EvidenceDefinition { id = "ev10_wipedtubes", title = "Seven Wiped Tubes", zone = 2, note = "Dead 4 ft tubes stacked at 12 degrees, spotless." },
            new EvidenceDefinition { id = "ev11_arrows", title = "Scratched Key Arrows", zone = 2, note = "Two parallel gouges dragged low near the baseboard." },
            new EvidenceDefinition { id = "ev12_wallphone", title = "Taut Wall Phone", zone = 3, note = "Coiled handset cord stretched tight round the pillar." },
            new EvidenceDefinition { id = "ev13_exitsign", title = "Red Battery EXIT", zone = 3, note = "Sole lit fixture left running on backup cells." },
            new EvidenceDefinition { id = "ev14_swingdoor", title = "Wallpapered Swing Door", zone = 4, note = "Hinged flush into matching wallpaper with worn arc." },
            new EvidenceDefinition { id = "ev15_visitorlog", title = "Whited-Out Visitor Log", zone = 4, note = "Correction fluid still tacky on the final row." }
        };

        private readonly List<Light> _activePoolCache = new List<Light>(8);

        private void Awake()
        {
            HighestCheckpoint = PlayerPrefs.GetInt(PrefsCheckpointKey, 0);
            MenuMutationIndex = PlayerPrefs.GetInt(PrefsMenuMutationKey, 0) % 5;
            RecountEvidence();

            if (wetTileDropTransform != null)
                _wetTileStartY = wetTileDropTransform.localPosition.y;
            if (zone3DropTile != null)
                _z3DropTileStartY = zone3DropTile.localPosition.y;

            ApplyMenuMutationVisuals();
            ApplyCoopBypassState();
            RegisterAllManagedLights();
            DisableAllDynamicRoomLights();
            EnforceDynamicLightCap();
        }

        private void Start()
        {
            if (playerTransform != null)
            {
                int cx = Mathf.FloorToInt(playerTransform.position.x / CellSize);
                int cz = Mathf.FloorToInt(playerTransform.position.z / CellSize);
                CurrentZone = EvaluateZone(cx, cz, playerTransform.position.y);
                OnZoneChanged?.Invoke(CurrentZone, ZoneStampLabels[CurrentZone]);
            }
        }

        public static Vector3 CellToWorldCenter(int cx, int cz, float y = 0f)
        {
            return new Vector3((cx + 0.5f) * CellSize, y, (cz + 0.5f) * CellSize);
        }

        public Vector3 GetCheckpointSpawnPosition(int checkpointIdx)
        {
            if (checkpointIdx >= 1 && checkpointIdx <= 5 && checkpointSpawns != null && checkpointIdx - 1 < checkpointSpawns.Length)
            {
                Transform t = checkpointSpawns[checkpointIdx - 1];
                if (t != null)
                    return t.position;
            }
            return CellToWorldCenter(2, 2, 0f);
        }

        public string GetZoneStamp(int zone)
        {
            if (zone >= 1 && zone < ZoneStampLabels.Length)
                return ZoneStampLabels[zone];
            return ZoneStampLabels[1];
        }

        public bool IsEvidenceFound(string id)
        {
            if (string.IsNullOrEmpty(id))
                return false;
            return PlayerPrefs.GetInt(PrefsEvidencePrefix + id, 0) == 1;
        }

        public void RegisterEvidence(string id, string title, int zone, string note)
        {
            if (string.IsNullOrEmpty(id))
                return;
            if (PlayerPrefs.GetInt(PrefsEvidencePrefix + id, 0) == 0)
            {
                PlayerPrefs.SetInt(PrefsEvidencePrefix + id, 1);
                PlayerPrefs.Save();
                RecountEvidence();
                OnEvidenceLogged?.Invoke(id, title, zone);
                RequestSubtitle("LOGGED · " + title.ToUpperInvariant(), 2.8f);
            }
            else
            {
                RequestSubtitle(title + " (Already logged)", 2.2f);
            }
        }

        public void RecountEvidence()
        {
            int count = 0;
            for (int i = 0; i < CanonicalEvidence.Length; i++)
            {
                if (PlayerPrefs.GetInt(PrefsEvidencePrefix + CanonicalEvidence[i].id, 0) == 1)
                    count++;
            }
            DiscoveredEvidenceCount = count;
        }

        public void ActivateCheckpoint(int index, Vector3 worldPos)
        {
            if (index > HighestCheckpoint)
            {
                HighestCheckpoint = index;
                PlayerPrefs.SetInt(PrefsCheckpointKey, HighestCheckpoint);
                PlayerPrefs.Save();
            }
            OnCheckpointActivated?.Invoke(index);
            RequestSubtitle("CHALK MARK C" + index + " RECORDED", 2.4f);
        }

        public void TriggerFoundTapeLog(int tapeIndex)
        {
            if (tapeIndex == 1)
                RequestSubtitle("[TAPE 01] \"Measure twice. Unit 7 keeps shifting six inches north.\"", 5.0f);
            else if (tapeIndex == 2)
                RequestSubtitle("[TAPE 02] \"Someone wiped every dead tube clean. Not a speck of dust.\"", 5.0f);
            else if (tapeIndex == 3)
                RequestSubtitle("[TAPE 03] \"Stairs stop at Floor 1. Do not trust the sodium lights yet.\"", 5.2f);
        }

        public void RequestSubtitle(string line, float duration = 3.5f)
        {
            if (!string.IsNullOrEmpty(line))
                OnSubtitleRequested?.Invoke(line, duration);
        }

        public void TriggerLevel1ExitReached()
        {
            HasReachedExit = true;
            RequestSubtitle("FLOOR 1 THRESHOLD · TAPE END", 4.5f);
            OnLevel1ExitReached?.Invoke();
        }

        public void AdvanceMenuMutation()
        {
            MenuMutationIndex = (MenuMutationIndex + 1) % 5;
            PlayerPrefs.SetInt(PrefsMenuMutationKey, MenuMutationIndex);
            PlayerPrefs.Save();
            ApplyMenuMutationVisuals();
        }

        public void ApplyMenuMutationVisuals()
        {
            if (menuMutationObjects == null)
                return;
            for (int i = 0; i < menuMutationObjects.Length; i++)
            {
                if (menuMutationObjects[i] != null)
                    menuMutationObjects[i].SetActive(i == MenuMutationIndex);
            }
        }

        public void ApplyCoopBypassState()
        {
            if (soloBypassShutter != null)
                soloBypassShutter.SetLocked(isCoopSplitActive);
        }

        public void ResetRunForNewTape()
        {
            HasReachedExit = false;
            IsExitUnlocked = false;
            _entryVanished = false;
            _z1BallastFalseAlarmFired = false;
            _z2WetTileDropped = false;
            _z3BlackoutStarted = false;
            _z3BlackoutStep = 0;
            _z3BlackoutTimer = 0f;
            _z3TileDropTriggered = false;
            _z3TileDropDelay = 0f;
            _z3TileDropped = false;
            _z3PowerReturned = false;
            _z3ExitCutFired = false;
            _z5Log3Fired = false;
            _z5SodiumActive = false;
            _z5SodiumTimer = 0f;
            _z1BallastTimer = 0f;
            _z1BallastActive = false;
            _z4TrapDarkTimer = 0f;
            _z4HallToggleFlicker = 0f;
            _b1On = true;
            _b4On = true;
            _lastCellX = -1;
            _lastCellZ = -1;

            if (entryExitWallClosed != null) entryExitWallClosed.SetActive(false);
            if (entryExitFrameOpen != null) entryExitFrameOpen.SetActive(true);
            if (wetTileDropTransform != null)
            {
                Vector3 lp = wetTileDropTransform.localPosition;
                lp.y = _wetTileStartY;
                wetTileDropTransform.localPosition = lp;
            }
            if (zone3DropTile != null)
            {
                Vector3 lp = zone3DropTile.localPosition;
                lp.y = _z3DropTileStartY;
                zone3DropTile.localPosition = lp;
            }

            if (fireDoorD != null) { fireDoorD.SetLocked(true); fireDoorD.SetOpenImmediate(false); }
            if (magLockM != null) { magLockM.SetLocked(true); magLockM.SetOpenImmediate(false); }
            if (glassDoorG != null) { glassDoorG.SetLocked(false); glassDoorG.SetOpenImmediate(false); }
            if (patchedWallP != null) { patchedWallP.SetLocked(false); patchedWallP.SetOpenImmediate(false); }
            if (exitSteelX != null) { exitSteelX.SetLocked(false); exitSteelX.SetOpenImmediate(false); }

            for (int i = 0; i < breakerSwitches.Length; i++)
            {
                if (breakerSwitches[i] != null)
                    breakerSwitches[i].SetSwitchState(false, true, this);
            }

            ResetBlackoutDiffusers();
            ApplyCoopBypassState();
            DisableAllDynamicRoomLights();
            EnforceDynamicLightCap();
        }

        public void OnBreakerToggled(int switchIndex, bool isOn)
        {
            switch (switchIndex)
            {
                case 1:
                    _b1On = isOn;
                    if (zone4HallLight != null)
                    {
                        zone4HallLight.enabled = _b1On;
                        _z4HallToggleFlicker = 0.25f;
                    }
                    RequestSubtitle("B1 flipped. Hall ballast clicks.", 2.4f);
                    break;
                case 2:
                    OnStressExposureOffset?.Invoke(isOn ? -0.06f : 0.0f);
                    RequestSubtitle("B2 hums dead. Label does not match.", 2.6f);
                    break;
                case 3:
                    if (fireDoorD != null)
                        fireDoorD.TriggerAirHandlerNudge();
                    RequestSubtitle("Air handler kicks on down the hall.", 3.0f);
                    break;
                case 4:
                    _b4On = isOn;
                    if (zone4WestLight != null)
                        zone4WestLight.enabled = _b4On;
                    RequestSubtitle("West corridor fixture toggled.", 2.4f);
                    break;
                case 5:
                    OnAutofocusPulse?.Invoke(0.55f);
                    RequestSubtitle("Sub-circuit load drops. Wrong feed.", 2.5f);
                    break;
                case 6:
                    if (isOn)
                    {
                        IsExitUnlocked = true;
                        if (magLockM != null) magLockM.SetLocked(false);
                        if (fireDoorD != null) fireDoorD.SetLocked(false);
                        RequestSubtitle("Heavy magnetic thunk from the stairwell door.", 4.0f);
                        OnWhiteBalanceShift?.Invoke(1.4f, new Color(0.95f, 1.0f, 0.96f, 1f));
                    }
                    else
                    {
                        IsExitUnlocked = false;
                        if (magLockM != null) magLockM.SetLocked(true);
                        if (fireDoorD != null) fireDoorD.SetLocked(true);
                        RequestSubtitle("Mag-lock re-engaged.", 2.6f);
                    }
                    break;
                case 7:
                    RequestSubtitle("Glass-wall pilot line buzzes. No latch.", 2.5f);
                    break;
                case 8:
                    if (isOn)
                    {
                        _z4TrapDarkTimer = 1.2f;
                        OnGlitchBurstRequested?.Invoke(1.2f);
                        OnAutofocusPulse?.Invoke(0.85f);
                        RequestSubtitle("UNL tripped — breaker resists latch.", 3.4f);
                    }
                    break;
            }

            EnforceDynamicLightCap();
        }

        public void OnBreakerSnapBack(int switchIndex)
        {
            if (switchIndex == 8)
            {
                OnGlitchBurstRequested?.Invoke(0.55f);
                RequestSubtitle("B8 UNL snapped back open.", 2.8f);
                EnforceDynamicLightCap();
            }
        }

        private void RegisterAllManagedLights()
        {
            AddManagedUnique(f3NewWarmLight);
            AddManagedUnique(zone4HallLight);
            AddManagedUnique(zone4WestLight);
            AddManagedUnique(sodiumLampLeft);
            AddManagedUnique(sodiumLampRight);
            for (int i = 0; i < blackoutWaveLights.Length; i++)
                AddManagedUnique(blackoutWaveLights[i]);
        }

        private void AddManagedUnique(Light l)
        {
            if (l != null && !managedDynamicLights.Contains(l))
                managedDynamicLights.Add(l);
        }

        private void DisableAllDynamicRoomLights()
        {
            for (int i = 0; i < managedDynamicLights.Count; i++)
            {
                if (managedDynamicLights[i] != null)
                {
                    managedDynamicLights[i].shadows = LightShadows.None;
                    managedDynamicLights[i].enabled = false;
                }
            }
        }

        /// <summary>
        /// Guarantees at most 3 dynamic room lights are enabled at once (plus 1 player flashlight = <= 4 total).
        /// </summary>
        public void EnforceDynamicLightCap()
        {
            _activePoolCache.Clear();
            for (int i = 0; i < managedDynamicLights.Count; i++)
            {
                Light l = managedDynamicLights[i];
                if (l != null && l.enabled)
                {
                    l.shadows = LightShadows.None;
                    _activePoolCache.Add(l);
                }
            }

            if (_activePoolCache.Count <= MaxDynamicRoomLights)
                return;

            Vector3 refPos = playerTransform != null ? playerTransform.position : Vector3.zero;
            // Simple insertion/selection sort by distance to player (max 8 items, zero alloc)
            for (int i = 0; i < _activePoolCache.Count - 1; i++)
            {
                int best = i;
                float bestD = (_activePoolCache[i].transform.position - refPos).sqrMagnitude;
                for (int j = i + 1; j < _activePoolCache.Count; j++)
                {
                    float d = (_activePoolCache[j].transform.position - refPos).sqrMagnitude;
                    if (d < bestD)
                    {
                        best = j;
                        bestD = d;
                    }
                }
                if (best != i)
                {
                    Light tmp = _activePoolCache[i];
                    _activePoolCache[i] = _activePoolCache[best];
                    _activePoolCache[best] = tmp;
                }
            }

            for (int i = MaxDynamicRoomLights; i < _activePoolCache.Count; i++)
                _activePoolCache[i].enabled = false;
        }

        private void ResetBlackoutDiffusers()
        {
            if (blackoutWaveDiffusers == null)
                return;
            for (int i = 0; i < blackoutWaveDiffusers.Length; i++)
            {
                if (blackoutWaveDiffusers[i] != null && diffuserLitZ3Mat != null)
                    blackoutWaveDiffusers[i].sharedMaterial = diffuserLitZ3Mat;
            }
        }

        private int EvaluateZone(int cx, int cz, float y)
        {
            if (y < -1.1f || (cx <= 3 && cz >= 11 && cz <= 18))
                return 5;
            if (cx >= 4 && cx <= 13 && cz >= 11 && cz <= 16)
                return 4;
            if (cx >= 14 && cz >= 10 && cz <= 16)
                return 3;
            if (cx >= 11 && cz <= 9)
                return 2;
            return 1;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            UpdateTimers(dt);

            _zoneCheckAccum += dt;
            if (_zoneCheckAccum >= 0.12f)
            {
                _zoneCheckAccum = 0f;
                UpdatePlayerTriggers();
            }
        }

        private void UpdateTimers(float dt)
        {
            if (_z1BallastActive)
            {
                _z1BallastTimer -= dt;
                if (_z1BallastTimer <= 0f)
                {
                    _z1BallastActive = false;
                    OnStressExposureOffset?.Invoke(0f);
                }
            }

            if (_z4TrapDarkTimer > 0f)
            {
                _z4TrapDarkTimer -= dt;
                bool dark = _z4TrapDarkTimer > 0.25f;
                if (zone4HallLight != null)
                    zone4HallLight.enabled = !dark && _b1On;
                if (_z4TrapDarkTimer <= 0f)
                {
                    if (zone4HallLight != null)
                        zone4HallLight.enabled = _b1On;
                    EnforceDynamicLightCap();
                }
            }

            if (_z4HallToggleFlicker > 0f)
            {
                _z4HallToggleFlicker -= dt;
                if (_z4HallToggleFlicker <= 0f)
                    EnforceDynamicLightCap();
            }

            if (_z2WetTileDropped && wetTileDropTransform != null)
            {
                Vector3 lp = wetTileDropTransform.localPosition;
                float targetY = _wetTileStartY - 0.045f;
                if (lp.y > targetY)
                {
                    lp.y = Mathf.MoveTowards(lp.y, targetY, dt * 0.28f);
                    wetTileDropTransform.localPosition = lp;
                }
            }

            if (_z3BlackoutStarted && _z3BlackoutStep < 5)
            {
                _z3BlackoutTimer += dt;
                float targetTime = _z3BlackoutStep * 0.75f; // 0.00, 0.75, 1.50, 2.25, 3.00s
                if (_z3BlackoutTimer >= targetTime)
                {
                    ApplyBlackoutStep(_z3BlackoutStep);
                    _z3BlackoutStep++;
                }
            }

            if (_z3TileDropTriggered && !_z3TileDropped)
            {
                _z3TileDropDelay -= dt;
                if (_z3TileDropDelay <= 0f)
                {
                    _z3TileDropped = true;
                    RequestSubtitle("A wet ceiling tile settles behind you.", 2.6f);
                }
            }
            if (_z3TileDropped && zone3DropTile != null)
            {
                Vector3 lp = zone3DropTile.localPosition;
                float targetY = _z3DropTileStartY - 0.02f; // exact 2 cm drop
                if (lp.y > targetY)
                {
                    lp.y = Mathf.MoveTowards(lp.y, targetY, dt * 0.14f);
                    zone3DropTile.localPosition = lp;
                }
            }

            if (_z5SodiumActive && _z5SodiumTimer < 120f)
            {
                _z5SodiumTimer = Mathf.Min(120f, _z5SodiumTimer + dt);
                float t = _z5SodiumTimer / 120f;
                Color c = Color.Lerp(_sodiumStart, _sodiumEnd, t);
                if (sodiumLampLeft != null)
                {
                    sodiumLampLeft.color = c;
                    sodiumLampLeft.intensity = Mathf.Lerp(0.75f, 1.35f, t);
                }
                if (sodiumLampRight != null)
                {
                    sodiumLampRight.color = c;
                    sodiumLampRight.intensity = Mathf.Lerp(0.75f, 1.35f, t);
                }
                if (sodiumTubeMat != null)
                    sodiumTubeMat.SetColor("_BaseColor", c);
            }

            if (CurrentZone == 3 && _darkAutofocusCooldown > 0f)
            {
                _darkAutofocusCooldown -= dt;
                if (_darkAutofocusCooldown <= 0f)
                {
                    _darkAutofocusCooldown = 6.5f;
                    OnAutofocusPulse?.Invoke(0.45f);
                }
            }
        }

        private void ApplyBlackoutStep(int step)
        {
            if (blackoutWaveDiffusers != null && step < blackoutWaveDiffusers.Length)
            {
                if (blackoutWaveDiffusers[step] != null && diffuserDeadMat != null)
                    blackoutWaveDiffusers[step].sharedMaterial = diffuserDeadMat;
            }

            // Use up to 2 pooled dynamic lights trailing down the corridor as the wave cuts off.
            for (int i = 0; i < blackoutWaveLights.Length; i++)
            {
                if (blackoutWaveLights[i] == null)
                    continue;
                int targetCellX = 21 - step * 2 - i * 2;
                if (step >= 4 || targetCellX < 14)
                {
                    blackoutWaveLights[i].enabled = false;
                }
                else
                {
                    blackoutWaveLights[i].transform.position = CellToWorldCenter(targetCellX, 11, 3.22f);
                    blackoutWaveLights[i].intensity = 1.0f - (step * 0.14f);
                    blackoutWaveLights[i].enabled = true;
                }
            }

            if (step == 0)
            {
                OnAutofocusPulse?.Invoke(0.65f);
                RequestSubtitle("Overhead fixtures drop out down the corridor.", 3.2f);
            }
            else if (step == 4)
            {
                if (f3NewWarmLight != null)
                    f3NewWarmLight.enabled = true;
            }

            EnforceDynamicLightCap();
        }

        private void UpdatePlayerTriggers()
        {
            if (playerTransform == null)
                return;

            Vector3 p = playerTransform.position;
            int cx = Mathf.FloorToInt(p.x / CellSize);
            int cz = Mathf.FloorToInt(p.z / CellSize);

            if (cx == _lastCellX && cz == _lastCellZ)
                return;
            _lastCellX = cx;
            _lastCellZ = cz;

            int nextZone = EvaluateZone(cx, cz, p.y);
            if (nextZone != CurrentZone)
            {
                CurrentZone = nextZone;
                OnZoneChanged?.Invoke(CurrentZone, GetZoneStamp(CurrentZone));
                ApplyZoneDynamicLights(CurrentZone);

                if (CurrentZone == 2)
                    OnWhiteBalanceShift?.Invoke(2.0f, new Color(0.91f, 1.0f, 0.90f, 1f));
                else if (CurrentZone == 3)
                    OnWhiteBalanceShift?.Invoke(2.2f, new Color(0.88f, 1.0f, 0.91f, 1f));
                else if (CurrentZone == 4)
                    OnWhiteBalanceShift?.Invoke(1.8f, new Color(0.90f, 0.98f, 0.93f, 1f));
                else if (CurrentZone == 5)
                    OnWhiteBalanceShift?.Invoke(2.2f, new Color(0.94f, 0.97f, 0.96f, 1f));
            }

            // Zone 1: (06,06) silent vanishing entry E (02,01) + 0.8s ballast false alarm
            if (cx == 6 && cz == 6)
            {
                if (!_entryVanished)
                {
                    _entryVanished = true;
                    if (entryExitWallClosed != null) entryExitWallClosed.SetActive(true);
                    if (entryExitFrameOpen != null) entryExitFrameOpen.SetActive(false);
                }
                if (!_z1BallastFalseAlarmFired)
                {
                    _z1BallastFalseAlarmFired = true;
                    _z1BallastActive = true;
                    _z1BallastTimer = 0.8f;
                    OnStressExposureOffset?.Invoke(-0.18f);
                }
            }

            // Zone 2: (19,06) wet ceiling tile drop
            if (cx == 19 && cz == 6 && !_z2WetTileDropped)
            {
                _z2WetTileDropped = true;
                RequestSubtitle("Damp drywall ticks above the wet hall.", 2.6f);
            }

            // Zone 3: (21,11) 5-step blackout wave
            if (cx == 21 && cz == 11 && !_z3BlackoutStarted)
            {
                _z3BlackoutStarted = true;
                _z3BlackoutStep = 0;
                _z3BlackoutTimer = 0f;
                if (f3NewWarmLight != null)
                    f3NewWarmLight.enabled = true;
                EnforceDynamicLightCap();
            }

            // Zone 3: (18,15) triggers 2cm ceiling tile drop 0.4s later
            if (cx == 18 && cz == 15 && !_z3TileDropTriggered)
            {
                _z3TileDropTriggered = true;
                _z3TileDropDelay = 0.4f;
            }

            // Zone 3: (15,14) brief power return
            if (cx == 15 && cz == 14 && !_z3PowerReturned)
            {
                _z3PowerReturned = true;
                if (blackoutWaveLights.Length > 0 && blackoutWaveLights[0] != null)
                {
                    blackoutWaveLights[0].transform.position = CellToWorldCenter(14, 14, 3.22f);
                    blackoutWaveLights[0].intensity = 0.90f;
                    blackoutWaveLights[0].enabled = true;
                }
                if (f3NewWarmLight != null)
                    f3NewWarmLight.enabled = true;
                OnWhiteBalanceShift?.Invoke(1.4f, new Color(0.92f, 1.0f, 0.90f, 1f));
                EnforceDynamicLightCap();
            }

            // Zone 3 -> 4: (12,13) exit cutoff
            if (cx == 12 && cz == 13 && !_z3ExitCutFired)
            {
                _z3ExitCutFired = true;
                if (f3NewWarmLight != null)
                    f3NewWarmLight.enabled = false;
                for (int i = 0; i < blackoutWaveLights.Length; i++)
                {
                    if (blackoutWaveLights[i] != null)
                        blackoutWaveLights[i].enabled = false;
                }
                if (zone4HallLight != null)
                    zone4HallLight.enabled = _b1On;
                EnforceDynamicLightCap();
            }

            // Zone 5: Landing 2 (01,12), Y ~ -6.8m auto-trigger Log 3
            if (cx <= 2 && cz >= 11 && cz <= 13 && p.y <= -5.2f && p.y >= -8.8f && !_z5Log3Fired)
            {
                _z5Log3Fired = true;
                TriggerFoundTapeLog(3);
            }

            // Zone 5: Threshold (01..03, 15..18), Y <= -11.5m activate 120s sodium ramp
            if (cx <= 3 && cz >= 15 && p.y <= -11.5f && !_z5SodiumActive)
            {
                _z5SodiumActive = true;
                _z5SodiumTimer = 0f;
                DisableAllDynamicRoomLights();
                if (sodiumLampLeft != null)
                {
                    sodiumLampLeft.color = _sodiumStart;
                    sodiumLampLeft.intensity = 0.75f;
                    sodiumLampLeft.enabled = true;
                }
                if (sodiumLampRight != null)
                {
                    sodiumLampRight.color = _sodiumStart;
                    sodiumLampRight.intensity = 0.75f;
                    sodiumLampRight.enabled = true;
                }
                if (sodiumTubeMat != null)
                    sodiumTubeMat.SetColor("_BaseColor", _sodiumStart);
                RequestSubtitle("Sodium lamps warm slowly overhead.", 3.6f);
                EnforceDynamicLightCap();
            }
        }

        private void ApplyZoneDynamicLights(int zone)
        {
            if (zone <= 2)
            {
                DisableAllDynamicRoomLights();
            }
            else if (zone == 3)
            {
                DisableAllDynamicRoomLights();
                if (f3NewWarmLight != null)
                    f3NewWarmLight.enabled = true;
            }
            else if (zone == 4)
            {
                DisableAllDynamicRoomLights();
                if (zone4HallLight != null)
                    zone4HallLight.enabled = _b1On;
                if (zone4WestLight != null)
                    zone4WestLight.enabled = _b4On;
            }
            else if (zone == 5)
            {
                DisableAllDynamicRoomLights();
                if (_z5SodiumActive)
                {
                    if (sodiumLampLeft != null) sodiumLampLeft.enabled = true;
                    if (sodiumLampRight != null) sodiumLampRight.enabled = true;
                }
            }
            EnforceDynamicLightCap();
        }
    }
}
