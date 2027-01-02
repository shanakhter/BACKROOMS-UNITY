using System;
using SteamAudio;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Backrooms.Core.Math;
using Backrooms.Runtime.AI;
using Backrooms.Runtime.Audio;
using Backrooms.Runtime.World.A24;
using Material = UnityEngine.Material;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// T-108 runtime controller for the 24m x 24m Pre-Baked Procedural Macro-Chunk Engine (144m x 144m):
    /// - Single 4-byte mapSeed drives deterministic 6x6 layouts (Phase 5 multiplayer ready!).
    /// - ENDLESS: DEPTH 01 -> 02 -> ... exit door metallic screech alerts entity, 0.45s whiteout, harder depth.
    /// - BLACKOUT: 5 escalating rolling blackout waves; Wave 5 leaves ONLY MC_10's lone square light burning.
    /// - EXPLORE: Zero monsters, infinite battery, full 3D occluded hum + footsteps, endless wing cycling.
    /// </summary>
    public sealed class BackroomsLevel0Controller : MonoBehaviour
    {
        [Header("URP SDR Forward Presets & Renderers")]
        public UniversalRenderPipelineAsset presetBalanced;
        public UniversalRenderPipelineAsset presetHigh;
        public UniversalRenderPipelineAsset presetUltra;
        public UniversalRendererData[] rendererDataAssets;
        public VolumeProfile globalVolumeProfile;

        [Header("Single-Pass VHS Material (Resources/Materials)")]
        public Material vhsUberMaterial;

        [Header("T-109 Continuous A24 World Engine & AI")]
        public A24WorldGenerator worldGenerator;
        public UnlistedHorrorDirector horrorDirector;

        // Clean decoupled hooks bound by Backrooms.Unlisted.Multiplayer (zero circular asmdef dep!)
        public event Action OnOpenMultiplayerRequested;
        public event Action OnLeaveCoopRequested;
        public Func<bool> IsExternalOverlayActive;
        public Func<bool> IsExternalInputBlocked;
        public Action OnDrawExternalOverlay;
        public Func<bool> IsExternalCoopActive;
        public Func<bool> IsExternalSpectatorActive;
        public Action<float, float, float> OnDrawExternalInMatchHud;

        public Transform LocalPlayerTransform => _playerTf;
        public Transform LocalCameraTransform => _cameraTf;
        public Camera LocalCamera => _cam;
        public bool LocalTorchIsOn => _torch != null && _torch.IsOn;
        public bool LocalIsCrouching => _isCrouching;
        public float LocalVoiceVolume => _ui != null ? _ui.VoiceVolume : 1.0f;
        public float LocalMoveSpeed => _controller != null ? new Vector2(_controller.velocity.x, _controller.velocity.z).magnitude : 0f;
        public bool IsInPlayingUi => _ui != null && _ui.Mode == UnlistedCamcorderUI.UiMode.Playing;

        [Header("Audio Assets")]
        public AudioClip[] footstepClips;
        public AudioClip roomToneLoop;
        public AudioClip entityPresenceLoop;
        public AudioClip entityStingerClip;
        public AudioClip entityCatchScream;
        public AudioClip flashlightClickClip;

        [Header("Verified Movement Constants")]
        public float walkSpeed = 3.0f;
        public float crouchSpeed = 1.75f;
        public float sprintSpeed = 4.8f;
        public float lookSmoothness = 20f;
        public float mouseSensitivity = 200f;
        public float standingEyeOffset = 0.86f;
        public float crouchEyeOffset = 0.46f;

        private const float DefaultGameplayFov = 70f;
        private const float StandingHeight = 2.0f;
        private const float CrouchHeight = 1.25f;
        private const float CapsuleRadius = 0.5f;
        private const float ExitInteractDistance = 2.4f;

        private static readonly float[] MenuVantageYaws = { 22f, 112f, 202f, 292f };

        private UnlistedCamcorderUI _ui;
        private Level0DiagnosticsHud _hud;
        private CharacterController _controller;
        private Transform _playerTf;
        private Transform _headMountTf;
        private Transform _bodyCamPivotTf;
        private Transform _cameraTf;
        private Camera _cam;
        private BodyCamMotionRig _bodyCam;
        private CinematicZoomController _zoom;
        private FlashlightRig _torch;
        private FlashlightFlickerController _torchFlicker;
        private UnlistedVhsController _vhs;
        private UnlistedAutoUpdater _updater;
        private BlackoutBreathEffect _breath;

        private Volume _globalVolume;
        private ColorAdjustments _colorAdjust;
        private float _baseExposure = 0.0f;
        private float _exposureOffsetTarget;
        private float _exposureOffsetCurrent;
        private bool _invertY;

        private AudioSource _footstepSource;
        private AudioLowPassFilter _footstepLpf;
        private AudioSource _stingerSource;

        private Vector2 _targetLook;
        private Vector2 _currentLook;
        private float _cameraPitch;
        private float _verticalVel;
        private float _currentEyeOffset;
        private float _bobPhase;
        private Vector2 _head;
        private Vector2 _headVel;
        private float _stepAmp = 1f;
        private float _stepSide = 1f;
        private bool _isCrouching;
        private bool _cameraShakeEnabled = true;

        private int _menuVantageIdx;
        private float _battery01 = 1f;
        private bool _panicActive;
        private bool _spectatorActive;
        private int _externalBlackoutWave = 1;
        private float _externalCoopThreat01;

        // T-108 run state
        private int _baseSeed = 1337;
        private int _currentDepth = 1;
        private int _blackoutWave = 1;
        private float _blackoutWaveTimer;
        private bool _blackoutWave5Active;
        private float _exitTransitionTimer;
        private bool _pendingExitAdvance;
        private float _lastExitInteractTime = -10f;

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            QualitySettings.lodBias = 1.5f;
            QualitySettings.maximumLODLevel = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Time.timeScale = 1f;

            if (worldGenerator == null)
                worldGenerator = FindFirstObjectByType<A24WorldGenerator>();
            if (horrorDirector == null)
                horrorDirector = FindFirstObjectByType<UnlistedHorrorDirector>();

            _currentEyeOffset = standingEyeOffset;
            EnsureSteamAudioManager();
            EnsureGlobalVolume();
            SpawnPlayerRig();
            StartGlobalRoomTone();

            // Build initial live menu A24 liminal world deterministically
            _baseSeed = UnityEngine.Random.Range(1000, 999999);
            if (worldGenerator != null)
            {
                worldGenerator.SetAnomalyFootstepClips(footstepClips);
                worldGenerator.GenerateWorld(_baseSeed, 1, _cameraTf, false);
            }

            if (horrorDirector != null)
            {
                horrorDirector.OnPlayerCaught += TriggerSignalLost;
                if (horrorDirector.primaryEntity != null)
                {
                    horrorDirector.primaryEntity.OnPlayerSpotted += PlayEntityStinger;
                    EnsureEntitySpatialAudio(horrorDirector.primaryEntity.gameObject);
                }
            }

            Debug.Log($"[EasyBackrooms] Runtime boot complete | Seed={_baseSeed} | Engine=EasyBackrooms_Fixed3x3_ForwardPlus | Fog={RenderSettings.fog}");

            _ui = new UnlistedCamcorderUI();
            _ui.Initialize();
            _ui.TorchIsOn = _torch == null || _torch.IsOn;

            _hud = new Level0DiagnosticsHud
            {
                ShowDiagnostics = false,
                ShowChrome = false,
                CurrentPresetIndex = _ui.QualityPresetIndex,
                CurrentZone = 1,
                TorchIsOn = _ui.TorchIsOn,
                FlickerEnabled = false,
                VhsEnabled = _ui.VhsEnabled,
                FfwdEnabled = false,
                CurrentFov = _ui.CurrentFov,
                CurrentRenderScale = presetBalanced != null ? presetBalanced.renderScale : 0.80f,
                LightmapCount = 1
            };

            WireUiAndHud();
            WireZoomAndVhs();
            _updater = gameObject.GetComponent<UnlistedAutoUpdater>() ?? gameObject.AddComponent<UnlistedAutoUpdater>();
            ApplyQualityPreset(_ui.QualityPresetIndex);
            PositionCameraForMenu();
            Physics.SyncTransforms();
        }

        public void TeleportLocalPlayerForMp(Vector3 pos, float yawDeg, bool enterPlaying, bool isBlackout)
        {
            Time.timeScale = 1f;
            if (_spectatorActive) ExitSpectatorMode();
            _externalCoopThreat01 = 0f;
            worldGenerator?.SetAnomalyContext(false, 0f);
            _breath?.Tick(0f, false, 0f);
            _controller.enabled = false;
            _playerTf.position = pos;
            _playerTf.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            _controller.height = StandingHeight;
            _controller.enabled = true;
            _cameraPitch = 0f;
            _verticalVel = 0f;
            _isCrouching = false;
            _currentEyeOffset = standingEyeOffset;
            _headMountTf.localPosition = new Vector3(0f, standingEyeOffset, 0f);
            _headMountTf.localRotation = Quaternion.identity;
            _bodyCamPivotTf.localPosition = Vector3.zero;
            _bodyCamPivotTf.localRotation = Quaternion.identity;
            if (enterPlaying)
            {
                _battery01 = 1f;
                _blackoutWave = 1;
                _externalBlackoutWave = 1;
                _blackoutWaveTimer = 0f;
                _blackoutWave5Active = false;
                _pendingExitAdvance = false;
                _exitTransitionTimer = 0f;
                _exposureOffsetTarget = 0f;
                _exposureOffsetCurrent = 0f;
                if (_torch != null && !_torch.IsOn) _torch.Toggle();
                _ui.TorchIsOn = _torch == null || _torch.IsOn;
                _ui.Battery01 = _battery01;
                _ui.ShowExitPrompt = false;
                _torchFlicker?.SetFlickerActive(isBlackout);
                _vhs?.SetPauseMode(false);
                _vhs?.SetPanicLevel(0f);
                _bodyCam?.ClearPanicOverride(0.15f);
                _panicActive = false;
                _ui.EnterPlaying(isBlackout ? GamePlayMode.Blackout : GamePlayMode.Endless);
                _ui.SetModeBanner(isBlackout ? GamePlayMode.Blackout : GamePlayMode.Endless, 1, isBlackout ? 1 : 0);
            }
            Physics.SyncTransforms();
        }

        public void ReturnToMenuForMp()
        {
            Time.timeScale = 1f;
            if (_spectatorActive) ExitSpectatorMode();
            _externalCoopThreat01 = 0f;
            _externalBlackoutWave = 1;
            worldGenerator?.SetAnomalyContext(false, 0f);
            _breath?.Tick(0f, false, 0f);
            _pendingExitAdvance = false;
            _isCrouching = false;
            _torchFlicker?.SetFlickerActive(false);
            _vhs?.SetPauseMode(false);
            _vhs?.SetPanicLevel(0f);
            _bodyCam?.ClearPanicOverride(0.2f);
            _panicActive = false;
            if (_ui != null && _ui.Mode != UnlistedCamcorderUI.UiMode.MainMenu)
                _ui.ReturnToMainMenu();
        }

        public void TriggerLocalMpDownFeedback()
        {
            if (_stingerSource != null && entityCatchScream != null)
                _stingerSource.PlayOneShot(entityCatchScream, 0.80f);
            _vhs?.TriggerGlitchBurst(0.95f, 0.85f);
            _bodyCam?.SetPanicOverride(0.06f, 0.14f, 2.5f, 8.0f, 0.15f);
        }

        public void ApplyLocalMpThreatFeedback(float threat01, bool playStinger)
        {
            _externalCoopThreat01 = Mathf.Clamp01(threat01);
            if (playStinger) PlayEntityStinger();
            float vhsPanic = Mathf.InverseLerp(0.45f, 1.0f, threat01) * 0.55f;
            _vhs?.SetPanicLevel(vhsPanic);
            if (threat01 > 0.25f && !_panicActive)
            {
                _panicActive = true;
                _bodyCam?.SetPanicOverride(0.042f, 0.088f, 1.85f, 6.8f, 0.6f);
            }
            else if (threat01 <= 0.15f && _panicActive)
            {
                _panicActive = false;
                _bodyCam?.ClearPanicOverride(1.0f);
            }
        }

        public void EnterSpectatorMode()
        {
            _spectatorActive = true;
            if (_controller != null) _controller.enabled = false;
            _head = Vector2.zero;
            _headVel = Vector2.zero;
            if (_bodyCam != null)
            {
                _bodyCam.SetMotionState(Vector3.zero, false, true, Vector2.zero);
                _bodyCam.IsEnabled = false;
            }
            _zoom?.ResetZoomImmediate();
            if (_zoom != null) _zoom.enabled = false;
            _torch?.SetExternalForceOff(true);
            if (_ui != null)
            {
                _ui.SuppressGameplayControlsForSpectator = true;
                _ui.ShowExitPrompt = false;
            }
            _breath?.Tick(0f, false, 0f);
            _vhs?.TriggerGlitchBurst(0.75f, 0.50f);
        }

        public void ApplySpectatorPose(Vector3 eyePos, Quaternion eyeRot)
        {
            if (_playerTf == null || _headMountTf == null || _bodyCamPivotTf == null) return;
            Vector3 euler = eyeRot.eulerAngles;
            _playerTf.position = eyePos - Vector3.up * standingEyeOffset;
            _playerTf.rotation = Quaternion.Euler(0f, euler.y, 0f);
            _headMountTf.localPosition = new Vector3(0f, standingEyeOffset, 0f);
            _headMountTf.localRotation = Quaternion.Euler(euler.x, 0f, 0f);
            _bodyCamPivotTf.localPosition = Vector3.zero;
            _bodyCamPivotTf.localRotation = Quaternion.identity;
        }

        public void TriggerSpectatorSwitchGlitch()
        {
            _vhs?.TriggerGlitchBurst(0.65f, 0.35f);
        }

        public void ApplySpectatorThreatFeedback(float threat01)
        {
            float vhsPanic = Mathf.InverseLerp(0.45f, 1.0f, threat01) * 0.45f;
            _vhs?.SetPanicLevel(vhsPanic);
        }

        public void ExitSpectatorMode()
        {
            _spectatorActive = false;
            if (_bodyCam != null) _bodyCam.IsEnabled = true;
            if (_zoom != null) _zoom.enabled = true;
            _torch?.SetExternalForceOff(false);
            if (_ui != null) _ui.SuppressGameplayControlsForSpectator = false;
            _vhs?.SetPanicLevel(0f);
        }

        public void SetExternalBlackoutWave(int wave)
        {
            _externalBlackoutWave = Mathf.Max(1, wave);
            bool coopActive = IsExternalCoopActive != null && IsExternalCoopActive();
            if (_ui != null && coopActive && _ui.Mode == UnlistedCamcorderUI.UiMode.Playing && _ui.ActivePlayMode == GamePlayMode.Blackout)
            {
                _ui.SetModeBanner(GamePlayMode.Blackout, _currentDepth, _externalBlackoutWave);
            }
        }

        private void OnDestroy()
        {
            if (horrorDirector != null)
            {
                horrorDirector.OnPlayerCaught -= TriggerSignalLost;
                if (horrorDirector.primaryEntity != null)
                    horrorDirector.primaryEntity.OnPlayerSpotted -= PlayEntityStinger;
            }
            _hud?.Dispose();
            Time.timeScale = 1f;
        }

        private void EnsureEntitySpatialAudio(GameObject entityGo)
        {
            AudioSource entSrc = entityGo.GetComponent<AudioSource>();
            if (entSrc == null) entSrc = entityGo.AddComponent<AudioSource>();
            entSrc.clip = entityPresenceLoop != null
                ? entityPresenceLoop
                : UnlistedProceduralAudioSynth.CreateBallastHumClip("Entity_SubPresence", 7f, 44f, 4401);
            entSrc.loop = true;
            entSrc.spatialBlend = 1f;
            entSrc.rolloffMode = AudioRolloffMode.Linear;
            entSrc.minDistance = 2.0f;
            entSrc.maxDistance = 22f;
            entSrc.volume = 0.28f;
            entSrc.playOnAwake = true;

            UnlistedAudioOcclusion occ = entityGo.GetComponent<UnlistedAudioOcclusion>();
            if (occ == null) occ = entityGo.AddComponent<UnlistedAudioOcclusion>();
            occ.SetBaseVolume(0.28f);
            occ.SetListener(_cameraTf);
        }

        private void PlayEntityStinger()
        {
            if (_stingerSource == null) return;
            if (entityStingerClip == null)
                entityStingerClip = UnlistedProceduralAudioSynth.CreateEntityStingerClip();
            _stingerSource.PlayOneShot(entityStingerClip, 0.72f);
        }

        private void WireUiAndHud()
        {
            _ui.OnStartModeRequested += mode => StartPlayMode(mode, true);
            _ui.OnOpenMultiplayerRequested += () => OnOpenMultiplayerRequested?.Invoke();
            _ui.OnRestartRequested += () =>
            {
                if (IsExternalCoopActive != null && IsExternalCoopActive()) return;
                StartPlayMode(_ui.ActivePlayMode, true);
            };
            _ui.OnReturnToMainMenu += HandleReturnToMainMenu;
            _ui.OnExitDoorPressed += HandleExitDoorInteract;
            _ui.OnPauseChanged += paused =>
            {
                bool coop = IsExternalCoopActive != null && IsExternalCoopActive();
                // NEVER freeze Time.timeScale during live co-op matches!
                Time.timeScale = (!coop && paused) ? 0f : 1f;
                _vhs?.SetPauseMode(paused);
            };
            _ui.OnQualityChanged += ApplyQualityPreset;
            _ui.OnVhsChanged += enabled =>
            {
                if (_hud != null) _hud.VhsEnabled = enabled;
                _vhs?.SetMasterEnabled(enabled);
            };
            _ui.OnMotionBlurChanged += enabled => _vhs?.SetMotionBlurEnabled(enabled);
            _ui.OnReduceFlickerChanged += enabled =>
            {
                _vhs?.SetReduceFlicker(enabled);
                _torchFlicker?.SetReduceFlicker(enabled);
                worldGenerator?.SetReduceFlicker(enabled);
            };
            _ui.OnRealLightsChanged += count =>
            {
                worldGenerator?.ApplyLiveLightingBudget(count, _ui.LivePanelShadows, _ui.QualityPresetIndex == 0 ? 24f : (_ui.QualityPresetIndex == 1 ? 28f : 32f));
            };
            _ui.OnPanelShadowsChanged += count =>
            {
                worldGenerator?.ApplyLiveLightingBudget(_ui.LiveRealLights, count, _ui.QualityPresetIndex == 0 ? 24f : (_ui.QualityPresetIndex == 1 ? 28f : 32f));
            };
            _ui.OnCameraShakeChanged += enabled => _cameraShakeEnabled = enabled;
            _ui.OnFovChanged += fov =>
            {
                if (_hud != null) _hud.CurrentFov = fov;
                _zoom?.SetBaseFov(fov);
            };
            _ui.OnDevOverlayChanged += enabled =>
            {
                if (_hud != null) _hud.ShowDiagnostics = enabled;
            };
            _ui.InstalledVersionLabel = "v" + Application.version;
            _invertY = _ui.InvertY;
            AudioListener.volume = _ui.MasterVolume;
            Application.targetFrameRate = _ui.FpsLimit;
            UnlistedUiSkin.FrostPanelHook = (rect, rad, tint, blur) => _vhs?.SetFrostPanel(rect, rad, tint, blur);
            UnlistedUiSkin.ClearFrostHook = () => _vhs?.ClearFrostPanel();
            _ui.OnMasterVolumeChanged += v => AudioListener.volume = Mathf.Clamp01(v);
            _ui.OnFpsCapChanged += fps => Application.targetFrameRate = fps;
            _ui.OnInvertYChanged += inv => _invertY = inv;
            _ui.OnCheckUpdateRequested += () => _updater?.CheckForUpdates(false);

            _hud.OnQualityPresetSelected += idx =>
            {
                _ui.QualityPresetIndex = idx;
                ApplyQualityPreset(idx);
            };
            _hud.OnTorchToggled += () =>
            {
                if (_torch != null)
                {
                    _torch.Toggle();
                    _ui.TorchIsOn = _torch.IsOn;
                    _hud.TorchIsOn = _torch.IsOn;
                }
            };
            _hud.OnFlickerToggled += enabled => _torchFlicker?.SetFlickerActive(enabled);
            _hud.OnVhsToggled += enabled =>
            {
                _ui.VhsEnabled = enabled;
                _vhs?.SetMasterEnabled(enabled);
            };
            _hud.OnGlitchBurstPressed += () => _vhs?.TriggerGlitchBurst(0.90f, 0.85f);
            _hud.OnFfwdToggled += enabled => _vhs?.SetFastForwardActive(enabled, 0.7f);
            _hud.OnFovChanged += fov =>
            {
                _ui.CurrentFov = fov;
                _zoom?.SetBaseFov(fov);
            };
        }

        private void StartPlayMode(GamePlayMode mode, bool freshRun)
        {
            Time.timeScale = 1f;
            if (_spectatorActive) ExitSpectatorMode();
            _externalCoopThreat01 = 0f;
            worldGenerator?.SetAnomalyContext(false, 0f);
            _breath?.Tick(0f, false, 0f);
            _pendingExitAdvance = false;
            _exitTransitionTimer = 0f;

            if (freshRun)
            {
                _currentDepth = 1;
                _baseSeed = UnityEngine.Random.Range(1000, 999999);
            }

            _blackoutWave = 1;
            _blackoutWaveTimer = 0f;
            _blackoutWave5Active = false;
            _battery01 = 1f;
            _isCrouching = false;
            _exposureOffsetTarget = 0f;
            _exposureOffsetCurrent = 0f;

            int mapSeed = unchecked(_baseSeed + _currentDepth * 7919);
            if (worldGenerator != null)
            {
                worldGenerator.GenerateWorld(mapSeed, _currentDepth, _cameraTf, mode == GamePlayMode.Blackout);
                worldGenerator.SetAllChunksLit(true);
            }

            Vector3 spawn = worldGenerator != null ? worldGenerator.SpawnWorldPosition : new Vector3(0f, 1.0f, 0f);
            _controller.enabled = false;
            _playerTf.position = spawn;
            _playerTf.rotation = Quaternion.Euler(0f, 0f, 0f);
            _controller.height = StandingHeight;
            _controller.enabled = true;

            _cameraPitch = 0f;
            _verticalVel = 0f;
            _headMountTf.localPosition = new Vector3(0f, standingEyeOffset, 0f);
            _headMountTf.localRotation = Quaternion.identity;
            _bodyCamPivotTf.localPosition = Vector3.zero;
            _bodyCamPivotTf.localRotation = Quaternion.identity;

            if (_torch != null && !_torch.IsOn) _torch.Toggle();
            _ui.TorchIsOn = _torch == null || _torch.IsOn;
            _ui.Battery01 = _battery01;
            _ui.ShowExitPrompt = false;
            if (_hud != null)
            {
                _hud.TorchIsOn = _ui.TorchIsOn;
                _hud.CurrentZone = _currentDepth;
            }

            _torchFlicker?.SetFlickerActive(mode == GamePlayMode.Blackout);
            _vhs?.SetPauseMode(false);
            _vhs?.SetPanicLevel(0f);
            _bodyCam?.ClearPanicOverride(0.15f);
            _panicActive = false;

            bool enableAi = (mode == GamePlayMode.Endless || mode == GamePlayMode.Blackout);
            if (horrorDirector != null)
            {
                horrorDirector.SetDepthScaling(_currentDepth);
                horrorDirector.ConfigureForMode(enableAi, mode == GamePlayMode.Blackout, _playerTf, _cam);
            }

            if (freshRun) _ui.EnterPlaying(mode);
            _ui.SetModeBanner(mode, _currentDepth, mode == GamePlayMode.Blackout ? _blackoutWave : 0);
            Physics.SyncTransforms();
        }

        private void HandleReturnToMainMenu()
        {
            if (IsExternalCoopActive != null && IsExternalCoopActive())
            {
                OnLeaveCoopRequested?.Invoke();
            }
            Time.timeScale = 1f;
            if (_spectatorActive) ExitSpectatorMode();
            _externalCoopThreat01 = 0f;
            _externalBlackoutWave = 1;
            worldGenerator?.SetAnomalyContext(false, 0f);
            _breath?.Tick(0f, false, 0f);
            _pendingExitAdvance = false;
            _isCrouching = false;
            _torchFlicker?.SetFlickerActive(false);
            _vhs?.SetPauseMode(false);
            _vhs?.SetPanicLevel(0f);
            _bodyCam?.ClearPanicOverride(0.2f);
            _panicActive = false;
            worldGenerator?.SetAllChunksLit(true);
            horrorDirector?.ConfigureForMode(false, false, _playerTf, _cam);
            _menuVantageIdx = (_menuVantageIdx + 1) % MenuVantageYaws.Length;
            PositionCameraForMenu();
        }

        private void PositionCameraForMenu()
        {
            if (_playerTf == null || _headMountTf == null || _controller == null) return;
            Vector3 spawn = worldGenerator != null ? worldGenerator.SpawnWorldPosition : new Vector3(0f, 1.0f, 0f);
            _controller.enabled = false;
            _playerTf.position = spawn;
            _playerTf.rotation = Quaternion.Euler(0f, MenuVantageYaws[_menuVantageIdx], 0f);
            _headMountTf.localPosition = new Vector3(0f, standingEyeOffset, 0f);
            _headMountTf.localRotation = Quaternion.Euler(2f, 0f, 0f);
            _controller.enabled = true;
        }

        private void HandleExitDoorInteract()
        {
            if (_ui == null || _ui.Mode != UnlistedCamcorderUI.UiMode.Playing) return;
            if (Time.unscaledTime - _lastExitInteractTime < 0.45f) return;
            _lastExitInteractTime = Time.unscaledTime;

            if (worldGenerator == null || worldGenerator.ExitDoorOpened) return;

            worldGenerator.OpenExitDoorWithScreech();
            _ui.ShowExitPrompt = false;

            if (_ui.ActivePlayMode == GamePlayMode.Endless)
            {
                // Loud echoing metallic screech alerts the Stalker right toward the doorway!
                horrorDirector?.AlertEntityToPosition(worldGenerator.ExitDoorWorldPosition);
                _ui.TriggerWhiteoutFlash(0.45f);
                _pendingExitAdvance = true;
                _exitTransitionTimer = 0.50f;
            }
            else if (_ui.ActivePlayMode == GamePlayMode.Blackout)
            {
                worldGenerator.PlayRelayClick();
                _ui.TriggerWhiteoutFlash(0.45f);
                TriggerTapeRecovered();
            }
            else
            {
                // EXPLORE: smooth quiet loop into a brand-new seeded wing!
                _ui.TriggerWhiteoutFlash(0.45f);
                _pendingExitAdvance = true;
                _exitTransitionTimer = 0.50f;
            }
        }

        public void TriggerSignalLost()
        {
            if (_ui == null || _ui.Mode != UnlistedCamcorderUI.UiMode.Playing) return;
            if (_stingerSource != null && entityCatchScream != null)
                _stingerSource.PlayOneShot(entityCatchScream, 0.80f);
            _vhs?.TriggerGlitchBurst(0.95f, 0.85f);
            _bodyCam?.SetPanicOverride(0.06f, 0.14f, 2.5f, 8.0f, 0.15f);
            horrorDirector?.ConfigureForMode(false, false, _playerTf, _cam);
            _ui.ShowStopScreen(false, _ui.RunElapsedSeconds);
        }

        public void TriggerTapeRecovered()
        {
            if (_ui == null || _ui.Mode != UnlistedCamcorderUI.UiMode.Playing) return;
            horrorDirector?.ConfigureForMode(false, false, _playerTf, _cam);
            _ui.ShowStopScreen(true, _ui.RunElapsedSeconds);
        }

        private void EnsureSteamAudioManager()
        {
            if (FindFirstObjectByType<SteamAudioManager>() != null) return;
            new GameObject("SteamAudioManager").AddComponent<SteamAudioManager>();
        }

        private void EnsureGlobalVolume()
        {
            GameObject volGo = new GameObject("GlobalPostProcessVolume");
            _globalVolume = volGo.AddComponent<Volume>();
            _globalVolume.isGlobal = true;
            _globalVolume.priority = 10f;
            if (globalVolumeProfile != null)
            {
                _globalVolume.sharedProfile = globalVolumeProfile;
                if (_globalVolume.profile.TryGet(out _colorAdjust))
                    _baseExposure = _colorAdjust.postExposure.value;
            }
            UpdateVolumeNow();
        }

        private void UpdateVolumeNow()
        {
            if (VolumeManager.instance != null && _cameraTf != null)
                VolumeManager.instance.Update(_cameraTf, ~0);
        }

        private void SpawnPlayerRig()
        {
            GameObject player = new GameObject("Player");
            player.transform.position = new Vector3(0f, 1.0f, 0f);
            _playerTf = player.transform;

            _controller = player.AddComponent<CharacterController>();
            _controller.height = StandingHeight;
            _controller.radius = CapsuleRadius;
            _controller.center = Vector3.zero;
            _controller.skinWidth = 0.08f;
            _controller.stepOffset = 0.30f;
            _controller.slopeLimit = 45f;
            _controller.minMoveDistance = 0f;

            GameObject headMount = new GameObject("HeadMount");
            headMount.transform.SetParent(_playerTf, false);
            headMount.transform.localPosition = new Vector3(0f, standingEyeOffset, 0f);
            _headMountTf = headMount.transform;

            GameObject bodyCamPivot = new GameObject("BodyCamPivot");
            bodyCamPivot.transform.SetParent(_headMountTf, false);
            bodyCamPivot.transform.localPosition = Vector3.zero;
            bodyCamPivot.transform.localRotation = Quaternion.identity;
            _bodyCamPivotTf = bodyCamPivot.transform;

            GameObject camObj = new GameObject("PlayerCamera");
            camObj.tag = "MainCamera";
            camObj.transform.SetParent(_bodyCamPivotTf, false);
            camObj.transform.localPosition = Vector3.zero;
            camObj.transform.localRotation = Quaternion.identity;
            _cam = camObj.AddComponent<Camera>();
            _cam.nearClipPlane = 0.06f;
            _cam.farClipPlane = 95f;
            _cam.fieldOfView = DefaultGameplayFov;
            _cam.allowHDR = false;
            _cam.allowMSAA = false;
            _cam.backgroundColor = Color.black;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            camObj.AddComponent<AudioListener>();
            camObj.AddComponent<SteamAudioListener>();
            _cameraTf = camObj.transform;
            _breath = camObj.AddComponent<BlackoutBreathEffect>();

            _footstepSource = player.AddComponent<AudioSource>();
            _footstepSource.spatialBlend = 0f;
            _footstepSource.playOnAwake = false;
            _footstepLpf = player.AddComponent<AudioLowPassFilter>();
            _footstepLpf.cutoffFrequency = 18000f;

            _stingerSource = player.AddComponent<AudioSource>();
            _stingerSource.spatialBlend = 0f;
            _stingerSource.playOnAwake = false;

            GameObject torchGo = new GameObject("FlashlightRig");
            _torch = torchGo.AddComponent<FlashlightRig>();
            _torch.toggleClickClip = flashlightClickClip;
            _torch.OnExposureShiftTarget += delta => _exposureOffsetTarget = delta;
            _torch.Initialize(_cameraTf);

            _torchFlicker = torchGo.AddComponent<FlashlightFlickerController>();
            _torchFlicker.Initialize(_torch);

            _bodyCam = bodyCamPivot.AddComponent<BodyCamMotionRig>();
            _bodyCam.Initialize(_bodyCamPivotTf, _playerTf, _headMountTf, _controller);
        }

        private void WireZoomAndVhs()
        {
            if (_cam == null) return;

            _zoom = gameObject.AddComponent<CinematicZoomController>();
            _zoom.Initialize(_cam, guiPos => (_ui != null && _ui.IsPointOverHud(guiPos)) || (_hud != null && _hud.IsPointOverHud(guiPos)));
            _zoom.SetBaseFov(_ui != null ? _ui.CurrentFov : DefaultGameplayFov);

            _vhs = gameObject.AddComponent<UnlistedVhsController>();
            _vhs.Initialize(vhsUberMaterial, rendererDataAssets);
            if (_ui != null)
            {
                _vhs.SetMasterEnabled(_ui.VhsEnabled);
                _vhs.SetMotionBlurEnabled(_ui.MotionBlurEnabled);
                _vhs.SetReduceFlicker(_ui.ReduceFlickerEnabled);
                _torchFlicker?.SetReduceFlicker(_ui.ReduceFlickerEnabled);
            }
        }

        private void StartGlobalRoomTone()
        {
            if (roomToneLoop == null) return;
            GameObject go = new GameObject("GlobalRoomTone2D");
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = roomToneLoop;
            src.loop = true;
            src.spatialBlend = 0f;
            src.volume = 0.16f;
            src.Play();
        }

        private void Update()
        {
            float rawUnscaledDt = Time.unscaledDeltaTime;
            _ui?.Tick(rawUnscaledDt);
            _hud?.HandleDevTouchOnly(rawUnscaledDt);
            if (_updater != null && _ui != null)
                _ui.UpdateStatusInline = _updater.StatusHint;

            if (_ui == null || _ui.Mode != UnlistedCamcorderUI.UiMode.Playing)
            {
                worldGenerator?.SetAnomalyContext(false, 0f);
                _breath?.Tick(rawUnscaledDt, false, 0f);
                _vhs?.SetTurnVelocity(0f, 0f, Mathf.Max(0.001f, rawUnscaledDt));
                if (_ui != null && (_ui.Mode == UnlistedCamcorderUI.UiMode.MainMenu ||
                                    _ui.Mode == UnlistedCamcorderUI.UiMode.SingleplayerMenu ||
                                    _ui.Mode == UnlistedCamcorderUI.UiMode.MultiplayerMenu))
                {
                    float sway = Mathf.Sin(Time.unscaledTime * 0.42f) * 1.4f;
                    _headMountTf.localRotation = Quaternion.Euler(2f + Mathf.Sin(Time.unscaledTime * 0.28f) * 0.5f, sway, 0f);
                }
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (_controller == null || _headMountTf == null || dt <= 0f) return;

            if (_pendingExitAdvance)
            {
                _exitTransitionTimer -= dt;
                if (_exitTransitionTimer <= 0f)
                {
                    _pendingExitAdvance = false;
                    _currentDepth++;
                    if (_ui.ActivePlayMode == GamePlayMode.Endless && _currentDepth > _ui.BestDepth)
                    {
                        _ui.BestDepth = _currentDepth;
                        PlayerPrefs.SetInt(UnlistedCamcorderUI.PrefsBestDepthKey, _ui.BestDepth);
                        PlayerPrefs.Save();
                    }
                    StartPlayMode(_ui.ActivePlayMode, false);
                    return;
                }
            }

            if (IsExternalSpectatorActive != null && IsExternalSpectatorActive())
            {
                worldGenerator?.Tick(dt, _playerTf.position);
                worldGenerator?.SetAnomalyContext(false, 0f);
                _breath?.Tick(dt, false, 0f);
                _vhs?.SetTurnVelocity(0f, 0f, dt);
                return;
            }

            TouchCommandState cmd = _ui.SampleGameplayInput(rawUnscaledDt);
            if (cmd.TorchToggled && _torch != null)
            {
                _torch.Toggle();
                _ui.TorchIsOn = _torch.IsOn;
                if (_hud != null) _hud.TorchIsOn = _torch.IsOn;
            }

            // Battery drain in ENDLESS / BLACKOUT (EXPLORE infinite 100%)
            if (_ui.ActivePlayMode == GamePlayMode.Explore)
            {
                _battery01 = 1f;
            }
            else if (_torch != null && _torch.IsOn)
            {
                float drainRate = _ui.ActivePlayMode == GamePlayMode.Blackout ? 0.0018f : 0.0011f;
                _battery01 = Mathf.Max(0f, _battery01 - dt * drainRate);
                if (_battery01 <= 0.001f)
                {
                    _torch.Toggle();
                    _ui.TorchIsOn = false;
                    if (_hud != null) _hud.TorchIsOn = false;
                }
            }
            _ui.Battery01 = _battery01;

            // Update 2-hop chunk culling & lone exit flicker
            worldGenerator?.Tick(dt, _playerTf.position);

            bool coopActive = IsExternalCoopActive != null && IsExternalCoopActive();
            if (IsExternalInputBlocked != null && IsExternalInputBlocked())
            {
                _ui.ShowExitPrompt = false;
                worldGenerator?.SetAnomalyContext(false, 0f);
                _breath?.Tick(dt, false, 0f);
                return;
            }

            // BLACKOUT 5 escalating waves (in Co-op, UnlistedMatchNetworkState is authoritative!)
            if (_ui.ActivePlayMode == GamePlayMode.Blackout && !coopActive)
                UpdateBlackout5Waves(dt);

            // Exit door proximity check (single-player only; Co-op uses automatic 5.0s Leave-Behind zone!)
            bool showExit = false;
            if (!coopActive && worldGenerator != null && !worldGenerator.ExitDoorOpened && worldGenerator.ExitDoorInteractTarget != null)
            {
                float dist = Vector3.Distance(_cameraTf.position, worldGenerator.ExitDoorWorldPosition);
                if (dist <= ExitInteractDistance)
                {
                    Vector3 toDoor = (worldGenerator.ExitDoorWorldPosition - _cameraTf.position).normalized;
                    if (Vector3.Dot(_cameraTf.forward, toDoor) > 0.45f)
                    {
                        showExit = true;
                        if (UnityEngine.Input.GetKeyDown(KeyCode.E))
                            HandleExitDoorInteract();
                    }
                }
            }
            _ui.ShowExitPrompt = showExit;

            // Feed torch & crouch stealth state to Horror Director / dynamic Stalker AI
            if (horrorDirector != null && horrorDirector.IsActiveMode)
            {
                bool torchOn = _torch != null && _torch.IsOn;
                horrorDirector.ReportPlayerTorchState(torchOn);
                horrorDirector.primaryEntity?.SetPlayerStealthState(torchOn, _isCrouching);
                float threat = horrorDirector.Threat01;
                // Strict deadzone prevents stray horizontal static lines during calm exploration
                float vhsPanic = Mathf.InverseLerp(0.45f, 1.0f, threat) * 0.55f;
                _vhs?.SetPanicLevel(vhsPanic);
                if (threat > 0.25f && !_panicActive)
                {
                    _panicActive = true;
                    _bodyCam?.SetPanicOverride(0.042f, 0.088f, 1.85f, 6.8f, 0.6f);
                }
                else if (threat <= 0.15f && _panicActive)
                {
                    _panicActive = false;
                    _bodyCam?.ClearPanicOverride(1.0f);
                }
            }

            float threat01 = (horrorDirector != null && horrorDirector.IsActiveMode)
                ? horrorDirector.Threat01
                : _externalCoopThreat01;
            worldGenerator?.SetAnomalyContext(!(IsExternalInputBlocked != null && IsExternalInputBlocked()), threat01);

            bool isBlackout = _ui.ActivePlayMode == GamePlayMode.Blackout;
            int activeWave = coopActive ? _externalBlackoutWave : _blackoutWave;
            bool emitBreath = BlackoutBreathEvaluator.ShouldEmitBlackoutBreath(isBlackout, activeWave, true);
            float speed01 = Mathf.Clamp01(LocalMoveSpeed / Mathf.Max(0.1f, sprintSpeed));
            float activity01 = Mathf.Max(speed01, Mathf.InverseLerp(0.25f, 0.85f, threat01));
            _breath?.Tick(dt, emitBreath, activity01);

            _targetLook = cmd.LookDelta;
#if UNITY_EDITOR || UNITY_STANDALONE
            if (UnityEngine.Input.GetMouseButton(0) && !_ui.IsPointOverHud(new Vector2(UnityEngine.Input.mousePosition.x, Screen.height - UnityEngine.Input.mousePosition.y)) && !_hud.IsPointOverHud(new Vector2(UnityEngine.Input.mousePosition.x, Screen.height - UnityEngine.Input.mousePosition.y)))
            {
                _targetLook += new Vector2(
                    UnityEngine.Input.GetAxis("Mouse X") * mouseSensitivity * dt,
                    UnityEngine.Input.GetAxis("Mouse Y") * mouseSensitivity * dt);
            }
#endif
            float smoothT = Mathf.Clamp01(lookSmoothness * dt);
            _currentLook = Vector2.Lerp(_currentLook, _targetLook, smoothT);
            if (_currentLook.sqrMagnitude > 0.00001f)
            {
                float pitchDelta = _invertY ? _currentLook.y : -_currentLook.y;
                _cameraPitch = Mathf.Clamp(_cameraPitch + pitchDelta, -90f, 90f);
                _headMountTf.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
                _playerTf.Rotate(Vector3.up * _currentLook.x);
            }

            _vhs?.SetTurnVelocity(_currentLook.x / Mathf.Max(0.001f, dt), _currentLook.y / Mathf.Max(0.001f, dt), dt);

            bool wantCrouch = cmd.CrouchHeld;
            if (!wantCrouch && _isCrouching)
            {
                float headRoomNeeded = StandingHeight - CrouchHeight;
                Vector3 castStart = _playerTf.position + Vector3.up * (CrouchHeight * 0.5f - CapsuleRadius);
                if (Physics.SphereCast(castStart, CapsuleRadius * 0.85f, Vector3.up, out _, headRoomNeeded, ~0, QueryTriggerInteraction.Ignore))
                    wantCrouch = true;
            }
            _isCrouching = wantCrouch;

            float targetHeight = _isCrouching ? CrouchHeight : StandingHeight;
            _controller.height = Mathf.Lerp(_controller.height, targetHeight, 1f - Mathf.Exp(-10f * dt));
            float targetEye = _isCrouching ? crouchEyeOffset : standingEyeOffset;
            _currentEyeOffset = Mathf.Lerp(_currentEyeOffset, targetEye, 1f - Mathf.Exp(-10f * dt));

            float activeSpeed = _isCrouching ? crouchSpeed : (cmd.SprintHeld ? sprintSpeed : walkSpeed);
            Vector3 moveHoriz = (_playerTf.right * cmd.MoveAxes.x + _playerTf.forward * cmd.MoveAxes.y) * activeSpeed;

            if (_controller.isGrounded && _verticalVel < 0f) _verticalVel = -2f;
            _verticalVel -= 18f * dt;
            _controller.Move((moveHoriz + Vector3.up * _verticalVel) * dt);

            float speed = new Vector2(_controller.velocity.x, _controller.velocity.z).magnitude;
            Vector2 headTarget = Vector2.zero;
            if (_cameraShakeEnabled && _controller.isGrounded && speed > 0.25f)
            {
                float strideLen = _isCrouching ? 0.75f : (cmd.SprintHeld ? 1.25f : 0.90f);
                _bobPhase += speed * dt / strideLen * Mathf.PI;
                if (_bobPhase >= Mathf.PI)
                {
                    _bobPhase %= Mathf.PI;
                    _stepSide = -_stepSide;
                    _stepAmp = UnityEngine.Random.Range(0.75f, 1.25f);
                    _headVel.y -= (cmd.SprintHeld ? 0.28f : 0.14f) * _stepAmp;
                    PlayFootstep(_isCrouching, cmd.SprintHeld);
                }
                float amp = (_isCrouching ? 0.020f : (cmd.SprintHeld ? 0.048f : 0.032f)) * _stepAmp;
                float arc = Mathf.Sin(_bobPhase);
                headTarget = new Vector2(_stepSide * arc * amp * 0.8f, arc * amp);
            }
            else if (_controller.isGrounded && speed > 0.25f)
            {
                float strideLen = _isCrouching ? 0.75f : (cmd.SprintHeld ? 1.25f : 0.90f);
                _bobPhase += speed * dt / strideLen * Mathf.PI;
                if (_bobPhase >= Mathf.PI)
                {
                    _bobPhase %= Mathf.PI;
                    PlayFootstep(_isCrouching, cmd.SprintHeld);
                }
            }

            float h = Mathf.Min(dt, 0.04f);
            _headVel += ((headTarget - _head) * 140f - _headVel * 17f) * h;
            _head += _headVel * h;

            _headMountTf.localPosition = new Vector3(0f, _currentEyeOffset, 0f);
            _bodyCam?.SetMotionState(_controller.velocity, cmd.HasMoveTouch && cmd.MoveAxes.sqrMagnitude > 0.01f, _controller.isGrounded, _cameraShakeEnabled ? _head : Vector2.zero);

            _torch?.Tick(dt);

            if (_colorAdjust != null && Mathf.Abs(_exposureOffsetCurrent - _exposureOffsetTarget) > 0.002f)
            {
                _exposureOffsetCurrent = Mathf.Lerp(_exposureOffsetCurrent, _exposureOffsetTarget, 1f - Mathf.Exp(-3.5f * dt));
                _colorAdjust.postExposure.value = _baseExposure + _exposureOffsetCurrent;
                UpdateVolumeNow();
            }
        }

        private void UpdateBlackout5Waves(float dt)
        {
            if (_blackoutWave5Active || worldGenerator == null)
                return;

            _blackoutWaveTimer += dt;
            float waveDuration = 28f; // Escalating waves 1..4 -> Wave 5 climax (~112s in)
            if (_blackoutWaveTimer >= waveDuration)
            {
                _blackoutWaveTimer = 0f;
                _blackoutWave++;
                _ui.SetModeBanner(GamePlayMode.Blackout, _currentDepth, _blackoutWave);

                if (_blackoutWave >= 5)
                {
                    // WAVE 5 CLIMAX: Every chunk goes #000000 EXCEPT MC_10's lone glowing 1.20x1.20m square light!
                    _blackoutWave5Active = true;
                    worldGenerator.ActivateWave5LoneExitSquare();
                    horrorDirector?.SetOutageActive(true);
                    horrorDirector?.SetDepthScaling(8); // Peak hunt speed!
                    _vhs?.TriggerAutofocusHunt(0.65f, 0.75f);
                }
                else
                {
                    worldGenerator.PlayRelayClick();
                    int darkRowA = (_blackoutWave - 1) % A24WorldGenerator.BlackoutBandCount;
                    int darkRowB = (_blackoutWave + 2) % A24WorldGenerator.BlackoutBandCount;
                    for (int r = 0; r < A24WorldGenerator.BlackoutBandCount; r++)
                        worldGenerator.SetChunkRowLit(r, r != darkRowA && r != darkRowB);
                    horrorDirector?.SetOutageActive(true);
                    _vhs?.TriggerAutofocusHunt(0.50f, 0.55f);
                }
            }
        }

        private void PlayFootstep(bool crouch, bool sprint)
        {
            if (_footstepSource == null || footstepClips == null || footstepClips.Length == 0) return;
            AudioClip clip = footstepClips[UnityEngine.Random.Range(0, footstepClips.Length)];
            if (clip == null) return;
            _footstepSource.pitch = UnityEngine.Random.Range(0.90f, 1.09f) * (crouch ? 0.92f : (sprint ? 1.06f : 1f));
            _footstepLpf.cutoffFrequency = crouch ? 950f : (sprint ? 2600f : 1550f);
            _footstepSource.PlayOneShot(clip, crouch ? 0.16f : (sprint ? 0.42f : 0.36f));

            // Real NavMesh corridor-distance hearing!
            horrorDirector?.ReportPlayerNoise(_playerTf.position, crouch ? 3.5f : (sprint ? 22f : 10f));
        }

        private void ApplyQualityPreset(int idx)
        {
            UniversalRenderPipelineAsset target = presetBalanced;
            if (idx == 1 && presetHigh != null) target = presetHigh;
            else if (idx == 2 && presetUltra != null) target = presetUltra;

            if (target != null)
            {
                QualitySettings.renderPipeline = target;
                GraphicsSettings.defaultRenderPipeline = target;
                if (_hud != null)
                {
                    _hud.CurrentPresetIndex = idx;
                    _hud.CurrentRenderScale = target.renderScale;
                }
            }

            _vhs?.SetQualityTier(idx);
            int defLights = idx == 0 ? 32 : (idx == 1 ? 96 : 192);
            int defShd = idx == 0 ? 2 : (idx == 1 ? 6 : 12);
            float defDist = idx == 0 ? 24f : (idx == 1 ? 28f : 32f);
            if (_ui != null)
            {
                defLights = _ui.LiveRealLights;
                defShd = _ui.LivePanelShadows;
            }
            worldGenerator?.ApplyLiveLightingBudget(defLights, defShd, defDist);
            UpdateVolumeNow();
        }

        private void OnGUI()
        {
            if (IsExternalOverlayActive != null && IsExternalOverlayActive())
            {
                OnDrawExternalOverlay?.Invoke();
                return;
            }

            _ui?.Render();
            if (_ui != null && _ui.Mode == UnlistedCamcorderUI.UiMode.MainMenu)
                _updater?.RenderMainMenuBanner();
            if (IsExternalCoopActive != null && IsExternalCoopActive() && _ui != null && _ui.Mode == UnlistedCamcorderUI.UiMode.Playing)
            {
                float sc = Mathf.Clamp(Mathf.Max(1f, Screen.height) / 720f, 1.0f, 2.2f);
                float safeL = Mathf.Max(Screen.safeArea.xMin + 12f, Screen.width * 0.05f);
                float safeT = Mathf.Max((Screen.height - Screen.safeArea.yMax) + 12f, Screen.height * 0.05f);
                OnDrawExternalInMatchHud?.Invoke(sc, safeL, safeT);
            }
            if (_hud != null && _hud.ShowDiagnostics && _controller != null)
            {
                _hud.Render(_playerTf.position, _controller.isGrounded);
            }
        }
    }
}
