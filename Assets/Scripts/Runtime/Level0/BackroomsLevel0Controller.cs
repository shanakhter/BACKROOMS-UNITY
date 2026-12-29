using SteamAudio;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Backrooms.Runtime.AI;
using Material = UnityEngine.Material;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// T-107 runtime Level 0 controller for pure imported Liminality lvl0.1 (Option A — zero story mode):
    /// - Locked 3x3 menu flow: SINGLEPLAYER (ENDLESS / BLACKOUT / EXPLORE), MULTIPLAYER (Phase 5 cards),
    ///   SETTINGS, EXIT, PAUSED (2 crawling tracking bands), and #1C236B VCR STOP screen.
    /// - Cycles live lit lvl0.1 camera vantage angle each time the player returns via EXIT.
    /// - BLACKOUT mode runs timed rolling outages via exposure dip + <= 3 pooled non-shadow Point lights.
    /// - EXPLORE mode runs infinite battery and zero monsters for pure 60 FPS liminal atmosphere.
    /// - ENDLESS mode tracks survival timer, battery tension, persistent BEST TIME, and exposes
    ///   TriggerSignalLost() for monster catch once Horror AI Toolkit is audited & integrated.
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

        [Header("Extracted lvl0.1.unity Spawn Transform")]
        public Vector3 spawnPosition = new Vector3(144.078f, -16.636f, 157.63f);
        public float spawnEulerY;

        [Header("T-107 Horror AI & Baked NavMeshData")]
        public NavMeshData level0NavMeshData;
        public UnlistedHorrorDirector horrorDirector;

        [Header("Audio Assets")]
        public AudioClip[] footstepClips;
        public AudioClip roomToneLoop;

        [Header("Verified Movement Constants")]
        public float walkSpeed = 3.0f;
        public float crouchSpeed = 1.75f;
        public float sprintSpeed = 4.8f;
        public float lookSmoothness = 20f;
        public float mouseSensitivity = 200f;
        public float standingEyeOffset = 0.77f;
        public float crouchEyeOffset = 0.425f;

        private const float DefaultGameplayFov = 70f;
        private const float StandingHeight = 2.0f;
        private const float CrouchHeight = 1.25f;
        private const float CapsuleRadius = 0.5f;

        private static readonly float[] MenuVantageYaws = { 18f, 108f, 198f, 288f };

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

        private Volume _globalVolume;
        private ColorAdjustments _colorAdjust;
        private float _baseExposure = 0.0f;
        private float _exposureOffsetTarget;
        private float _exposureOffsetCurrent;

        private AudioSource _footstepSource;
        private AudioLowPassFilter _footstepLpf;

        // Pooled non-shadow dynamic lights used exclusively in BLACKOUT mode (<= 3 + 1 torch <= 4 total!)
        private readonly Light[] _blackoutPool = new Light[3];
        private float _blackoutPhaseTimer;
        private bool _blackoutOutageActive;
        private float _blackoutExposureDip;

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
        private NavMeshDataInstance _navMeshInstance;
        private bool _panicActive;

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            QualitySettings.lodBias = 1.5f;
            QualitySettings.maximumLODLevel = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Time.timeScale = 1f;

            _currentEyeOffset = standingEyeOffset;
            EnsureSteamAudioManager();
            EnsureGlobalVolume();
            RegisterNavMeshData();
            SpawnPlayerRig();
            BuildBlackoutLightPool();
            StartGlobalRoomTone();

            if (horrorDirector == null)
                horrorDirector = FindFirstObjectByType<UnlistedHorrorDirector>();
            if (horrorDirector != null)
                horrorDirector.OnPlayerCaught += TriggerSignalLost;

            int lmCount = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;
            Debug.Log($"[T-107] Runtime boot complete | Spawn={spawnPosition} | BakedLightmaps={lmCount} | NavMesh={(level0NavMeshData != null)} | AI={(horrorDirector != null)} | Ambient={RenderSettings.ambientIntensity:F2} | Fog={RenderSettings.fog}");

            _ui = new UnlistedCamcorderUI();
            _ui.Initialize();
            _ui.TorchIsOn = _torch == null || _torch.IsOn;

            _hud = new Level0DiagnosticsHud
            {
                ShowDiagnostics = false,
                ShowChrome = false,
                CurrentPresetIndex = _ui.QualityPresetIndex,
                CurrentZone = 0,
                TorchIsOn = _ui.TorchIsOn,
                FlickerEnabled = false,
                VhsEnabled = _ui.VhsEnabled,
                FfwdEnabled = false,
                CurrentFov = _ui.CurrentFov,
                CurrentRenderScale = presetBalanced != null ? presetBalanced.renderScale : 0.80f,
                LightmapCount = lmCount
            };

            WireUiAndHud();
            WireZoomAndVhs();
            ApplyQualityPreset(_ui.QualityPresetIndex);
            PositionCameraForMenu();
            Physics.SyncTransforms();
        }

        private void RegisterNavMeshData()
        {
            if (level0NavMeshData != null && !_navMeshInstance.valid)
                _navMeshInstance = NavMesh.AddNavMeshData(level0NavMeshData);
        }

        private void OnDestroy()
        {
            if (horrorDirector != null)
                horrorDirector.OnPlayerCaught -= TriggerSignalLost;
            if (_navMeshInstance.valid)
                _navMeshInstance.Remove();
            _hud?.Dispose();
            Time.timeScale = 1f;
        }

        private void BuildBlackoutLightPool()
        {
            GameObject poolRoot = new GameObject("BlackoutDynamicLightPool");
            for (int i = 0; i < _blackoutPool.Length; i++)
            {
                GameObject go = new GameObject($"BlackoutPoolLight_{i}");
                go.transform.SetParent(poolRoot.transform, false);
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.lightmapBakeType = LightmapBakeType.Realtime;
                l.color = new Color(0.96f, 0.94f, 0.86f, 1f);
                l.intensity = 0.85f;
                l.range = 9.0f;
                l.shadows = LightShadows.None;
                l.enabled = false;
                _blackoutPool[i] = l;
            }
        }

        private void DisableBlackoutPool()
        {
            for (int i = 0; i < _blackoutPool.Length; i++)
            {
                if (_blackoutPool[i] != null)
                    _blackoutPool[i].enabled = false;
            }
            _blackoutOutageActive = false;
            _blackoutExposureDip = 0f;
        }

        private void WireUiAndHud()
        {
            _ui.OnStartModeRequested += StartPlayMode;
            _ui.OnRestartRequested += () => StartPlayMode(_ui.ActivePlayMode);
            _ui.OnReturnToMainMenu += HandleReturnToMainMenu;
            _ui.OnPauseChanged += paused =>
            {
                Time.timeScale = paused ? 0f : 1f;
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

        private void StartPlayMode(GamePlayMode mode)
        {
            Time.timeScale = 1f;
            DisableBlackoutPool();
            _battery01 = 1f;
            _blackoutPhaseTimer = 0f;
            _exposureOffsetTarget = 0f;
            _exposureOffsetCurrent = 0f;

            _controller.enabled = false;
            _playerTf.position = spawnPosition;
            _playerTf.rotation = Quaternion.Euler(0f, spawnEulerY, 0f);
            _controller.enabled = true;

            _cameraPitch = 0f;
            _verticalVel = 0f;
            _headMountTf.localPosition = new Vector3(0f, standingEyeOffset, 0f);
            _headMountTf.localRotation = Quaternion.identity;
            _bodyCamPivotTf.localPosition = Vector3.zero;
            _bodyCamPivotTf.localRotation = Quaternion.identity;

            if (_torch != null && !_torch.IsOn)
                _torch.Toggle();
            _ui.TorchIsOn = _torch == null || _torch.IsOn;
            _ui.Battery01 = _battery01;
            if (_hud != null) _hud.TorchIsOn = _ui.TorchIsOn;

            _torchFlicker?.SetFlickerActive(mode == GamePlayMode.Blackout);
            _vhs?.SetPauseMode(false);
            _vhs?.SetPanicLevel(0f);
            _bodyCam?.ClearPanicOverride(0.15f);
            _panicActive = false;

            // Enable customized Horror AI strictly in ENDLESS & BLACKOUT (zero monsters in EXPLORE!)
            bool enableAi = (mode == GamePlayMode.Endless || mode == GamePlayMode.Blackout);
            horrorDirector?.ConfigureForMode(enableAi, mode == GamePlayMode.Blackout, _playerTf, _cam);

            _ui.EnterPlaying(mode);
            Physics.SyncTransforms();
        }

        private void HandleReturnToMainMenu()
        {
            Time.timeScale = 1f;
            DisableBlackoutPool();
            _torchFlicker?.SetFlickerActive(false);
            _vhs?.SetPauseMode(false);
            _vhs?.SetPanicLevel(0f);
            _bodyCam?.ClearPanicOverride(0.2f);
            _panicActive = false;
            horrorDirector?.ConfigureForMode(false, false, _playerTf, _cam);
            _menuVantageIdx = (_menuVantageIdx + 1) % MenuVantageYaws.Length;
            PositionCameraForMenu();
        }

        private void PositionCameraForMenu()
        {
            if (_playerTf == null || _headMountTf == null || _controller == null) return;
            _controller.enabled = false;
            _playerTf.position = spawnPosition;
            _playerTf.rotation = Quaternion.Euler(0f, MenuVantageYaws[_menuVantageIdx], 0f);
            _headMountTf.localPosition = new Vector3(0f, standingEyeOffset, 0f);
            _headMountTf.localRotation = Quaternion.Euler(2f, 0f, 0f);
            _controller.enabled = true;
        }

        /// <summary>
        /// Public catch/death hook ready for Horror AI Toolkit monster integration.
        /// Triggers VHS tracking tear + panic shake -> #1C236B VCR STOP screen.
        /// </summary>
        public void TriggerSignalLost()
        {
            if (_ui == null || _ui.Mode != UnlistedCamcorderUI.UiMode.Playing) return;
            _vhs?.TriggerGlitchBurst(0.95f, 0.85f);
            _bodyCam?.SetPanicOverride(0.06f, 0.14f, 2.5f, 8.0f, 0.15f);
            horrorDirector?.ConfigureForMode(false, false, _playerTf, _cam);
            DisableBlackoutPool();
            _ui.ShowStopScreen(false, _ui.RunElapsedSeconds);
        }

        public void TriggerTapeRecovered()
        {
            if (_ui == null || _ui.Mode != UnlistedCamcorderUI.UiMode.Playing) return;
            horrorDirector?.ConfigureForMode(false, false, _playerTf, _cam);
            DisableBlackoutPool();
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
            player.transform.position = spawnPosition;
            player.transform.rotation = Quaternion.Euler(0f, spawnEulerY, 0f);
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
            _cam.farClipPlane = 100f;
            _cam.fieldOfView = DefaultGameplayFov;
            _cam.allowHDR = false;
            _cam.allowMSAA = false;
            _cam.backgroundColor = Color.black;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            camObj.AddComponent<AudioListener>();
            camObj.AddComponent<SteamAudioListener>();
            _cameraTf = camObj.transform;

            _footstepSource = player.AddComponent<AudioSource>();
            _footstepSource.spatialBlend = 0f;
            _footstepSource.playOnAwake = false;
            _footstepLpf = player.AddComponent<AudioLowPassFilter>();
            _footstepLpf.cutoffFrequency = 18000f;

            GameObject torchGo = new GameObject("FlashlightRig");
            _torch = torchGo.AddComponent<FlashlightRig>();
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
            src.volume = 0.24f;
            src.Play();
        }

        private void Update()
        {
            float rawUnscaledDt = Time.unscaledDeltaTime;
            _ui?.Tick(rawUnscaledDt);
            _hud?.HandleDevTouchOnly(rawUnscaledDt);

            if (_ui == null || _ui.Mode != UnlistedCamcorderUI.UiMode.Playing)
            {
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

            TouchCommandState cmd = _ui.SampleGameplayInput(rawUnscaledDt);
            if (cmd.TorchToggled && _torch != null)
            {
                _torch.Toggle();
                _ui.TorchIsOn = _torch.IsOn;
                if (_hud != null) _hud.TorchIsOn = _torch.IsOn;
            }

            // Battery drain in ENDLESS / BLACKOUT (EXPLORE stays infinite 100%)
            if (_ui.ActivePlayMode == GamePlayMode.Explore)
            {
                _battery01 = 1f;
            }
            else if (_torch != null && _torch.IsOn)
            {
                float drainRate = _ui.ActivePlayMode == GamePlayMode.Blackout ? 0.0022f : 0.0014f;
                _battery01 = Mathf.Max(0f, _battery01 - dt * drainRate);
                if (_battery01 <= 0.001f)
                {
                    _torch.Toggle();
                    _ui.TorchIsOn = false;
                    if (_hud != null) _hud.TorchIsOn = false;
                    if (_ui.ActivePlayMode == GamePlayMode.Endless)
                        TriggerSignalLost();
                }
            }
            _ui.Battery01 = _battery01;

            // Rolling ceiling power-outage waves strictly inside BLACKOUT mode (<= 3 pooled non-shadow lights)
            if (_ui.ActivePlayMode == GamePlayMode.Blackout)
            {
                UpdateBlackoutWave(dt);
                horrorDirector?.SetOutageActive(_blackoutOutageActive);
            }

            // Feed torch visibility & drive subtle camcorder dread from Horror Director Threat01
            if (horrorDirector != null && horrorDirector.IsActiveMode)
            {
                horrorDirector.ReportPlayerTorchState(_torch != null && _torch.IsOn);
                float threat = horrorDirector.Threat01;
                _vhs?.SetPanicLevel(threat * 0.65f);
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
                _cameraPitch = Mathf.Clamp(_cameraPitch - _currentLook.y, -90f, 90f);
                _headMountTf.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
                _playerTf.Rotate(Vector3.up * _currentLook.x);
            }

            float yawDegPerSec = _currentLook.x / Mathf.Max(0.001f, dt);
            float pitchDegPerSec = _currentLook.y / Mathf.Max(0.001f, dt);
            _vhs?.SetTurnVelocity(yawDegPerSec, pitchDegPerSec, dt);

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

            float combinedOffsetTarget = _exposureOffsetTarget + _blackoutExposureDip;
            if (_colorAdjust != null && Mathf.Abs(_exposureOffsetCurrent - combinedOffsetTarget) > 0.002f)
            {
                _exposureOffsetCurrent = Mathf.Lerp(_exposureOffsetCurrent, combinedOffsetTarget, 1f - Mathf.Exp(-3.5f * dt));
                _colorAdjust.postExposure.value = _baseExposure + _exposureOffsetCurrent;
                UpdateVolumeNow();
            }
        }

        private void UpdateBlackoutWave(float dt)
        {
            _blackoutPhaseTimer += dt;
            // 18s cycle: 9s lit -> 9s deep outage with <= 3 pooled non-shadow corridor pulse lights
            bool outage = (_blackoutPhaseTimer % 18f) >= 9f;
            if (outage != _blackoutOutageActive)
            {
                _blackoutOutageActive = outage;
                _vhs?.TriggerAutofocusHunt(0.55f, 0.60f);
                _vhs?.TriggerFluorescentWhiteBalanceShift(outage ? 1.0f : 0.65f);
            }

            _blackoutExposureDip = outage ? -1.10f : 0f;
            if (_playerTf != null)
            {
                Vector3 fwd = _playerTf.forward;
                for (int i = 0; i < _blackoutPool.Length; i++)
                {
                    Light l = _blackoutPool[i];
                    if (l == null) continue;
                    if (!outage)
                    {
                        l.enabled = false;
                        continue;
                    }
                    // Pulse pool lights slowly down the corridor ahead of the player (<= 3 Hz safe)
                    float wave = Mathf.Sin((_blackoutPhaseTimer * 1.4f) - i * 1.2f);
                    l.transform.position = _playerTf.position + fwd * (4.5f + i * 5.0f) + Vector3.up * 2.2f;
                    l.intensity = 0.70f * Mathf.Clamp01(wave * 0.5f + 0.5f);
                    l.enabled = l.intensity > 0.08f;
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

            // Real NavMesh corridor-distance acoustic alert (sprint carries 22m, walk 10m, crouch 3.5m)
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
            UpdateVolumeNow();
        }

        private void OnGUI()
        {
            _ui?.Render();
            if (_hud != null && _hud.ShowDiagnostics && _controller != null)
            {
                _hud.Render(_playerTf.position, _controller.isGrounded);
            }
        }
    }
}
