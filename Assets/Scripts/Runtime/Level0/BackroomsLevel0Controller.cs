using SteamAudio;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Material = UnityEngine.Material;
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// T-106 runtime Level 0 controller for the original 5-zone 26x20 Backrooms: Unlisted map:
    /// - Drives Main Menu (live evolving Zone 1 camera) -> 1.2s Loading -> Playing -> Pause -> Eject.
    /// - 1:1 Liminality movement constants (H=2.0m, R=0.5m, stepOffset=0.30m, slopeLimit=45 deg,
    ///   walk=3.0, crouch=1.75, sprint=4.8, lookSmoothness=20, pitch=[-90, 90], FOV=70 default).
    /// - 2.6m interact raycast to Level0Interactable / Doors / Breakers / Evidence / Checkpoints.
    /// - Wires UnlistedCamcorderUI + Level0WorldDirector + UnlistedVhsController + BodyCamMotionRig
    ///   + FlashlightRig + optional DEV GFX OVERLAY (Level0DiagnosticsHud).
    /// </summary>
    public sealed class BackroomsLevel0Controller : MonoBehaviour
    {
        [Header("URP SDR Forward Presets & Renderers")]
        public UniversalRenderPipelineAsset presetBalanced;
        public UniversalRenderPipelineAsset presetHigh;
        public UniversalRenderPipelineAsset presetUltra;
        public UniversalRendererData[] rendererDataAssets;
        public VolumeProfile globalVolumeProfile;

        [Header("Phase 2/3 Single-Pass VHS Material (Resources/Materials)")]
        public Material vhsUberMaterial;

        [Header("World Director (original 26x20 map)")]
        public Level0WorldDirector worldDirector;

        [Header("Spawn Transform S (02,02)")]
        public Vector3 spawnPosition = new Vector3(7.5f, 1.0f, 7.5f);
        public float spawnEulerY = 38f;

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
        private const float InteractDistance = 2.6f;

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

        private Level0Interactable _focusedInteractable;
        private float _raycastAccum;

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            QualitySettings.lodBias = 1.5f;
            QualitySettings.maximumLODLevel = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Time.timeScale = 1f;

            if (worldDirector == null)
                worldDirector = FindFirstObjectByType<Level0WorldDirector>();

            _currentEyeOffset = standingEyeOffset;
            EnsureSteamAudioManager();
            EnsureGlobalVolume();
            SpawnPlayerRig();
            StartGlobalRoomTone();

            int lmCount = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;
            Debug.Log($"[T-106] Runtime boot complete | Spawn={spawnPosition} | BakedLightmaps={lmCount} | Ambient={RenderSettings.ambientIntensity:F2} | Fog={RenderSettings.fog}");

            _ui = new UnlistedCamcorderUI();
            _ui.Initialize(worldDirector);
            _ui.HighestCheckpoint = worldDirector != null ? worldDirector.HighestCheckpoint : 0;
            _ui.TorchIsOn = _torch == null || _torch.IsOn;

            _hud = new Level0DiagnosticsHud
            {
                ShowDiagnostics = false,
                ShowChrome = false,
                CurrentPresetIndex = _ui.QualityPresetIndex,
                CurrentZone = worldDirector != null ? worldDirector.CurrentZone : 1,
                TorchIsOn = _ui.TorchIsOn,
                FlickerEnabled = false,
                VhsEnabled = _ui.VhsEnabled,
                FfwdEnabled = false,
                CurrentFov = _ui.CurrentFov,
                CurrentRenderScale = presetBalanced != null ? presetBalanced.renderScale : 0.80f,
                LightmapCount = lmCount
            };

            WireUiAndDirector();
            WireZoomAndVhs();
            ApplyQualityPreset(_ui.QualityPresetIndex);
            PositionCameraForMenu();
            Physics.SyncTransforms();
        }

        private void OnDestroy()
        {
            _hud?.Dispose();
            Time.timeScale = 1f;
        }

        private void WireUiAndDirector()
        {
            _ui.OnPlayRequested += BeginGameplayRun;
            _ui.OnEjectRequested += HandleEjectToMenu;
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
            _ui.OnInteractPressed += TryInteractFocused;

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

            if (worldDirector != null)
            {
                worldDirector.playerTransform = _playerTf;
                worldDirector.OnZoneChanged += (zone, stamp) =>
                {
                    if (_hud != null) _hud.CurrentZone = zone;
                    _ui?.ShowZoneStamp(stamp, 8.0f);
                };
                worldDirector.OnSubtitleRequested += (text, dur) => _ui?.ShowSubtitle(text, dur);
                worldDirector.OnAutofocusPulse += peak => _vhs?.TriggerAutofocusHunt(peak, 0.65f);
                worldDirector.OnGlitchBurstRequested += dur => _vhs?.TriggerGlitchBurst(0.85f, dur);
                worldDirector.OnWhiteBalanceShift += (dur, col) => _vhs?.TriggerFluorescentWhiteBalanceShift(1.0f);
                worldDirector.OnStressExposureOffset += delta => _exposureOffsetTarget = delta;
                worldDirector.OnCheckpointActivated += cp =>
                {
                    if (_ui != null) _ui.HighestCheckpoint = worldDirector.HighestCheckpoint;
                };
                worldDirector.OnLevel1ExitReached += () =>
                {
                    _ui?.ShowSubtitle("FLOOR 1 REACHED · END OF TAPE 00", 5.0f);
                    _vhs?.TriggerGlitchBurst(0.65f, 1.2f);
                };
            }
        }

        private void BeginGameplayRun(bool resumeFromCheckpoint)
        {
            Time.timeScale = 1f;
            if (worldDirector != null)
            {
                worldDirector.ResetRunForNewTape();
                Vector3 dest = (resumeFromCheckpoint && worldDirector.HighestCheckpoint > 0)
                    ? worldDirector.GetCheckpointSpawnPosition(worldDirector.HighestCheckpoint)
                    : spawnPosition;

                _controller.enabled = false;
                _playerTf.position = dest;
                _playerTf.rotation = Quaternion.Euler(0f, spawnEulerY, 0f);
                _controller.enabled = true;
            }
            _cameraPitch = 0f;
            _verticalVel = 0f;
            _headMountTf.localPosition = new Vector3(0f, standingEyeOffset, 0f);
            _headMountTf.localRotation = Quaternion.identity;
            _bodyCamPivotTf.localPosition = Vector3.zero;
            _bodyCamPivotTf.localRotation = Quaternion.identity;
            _ui.RemainingTapeMinutes = 37f;
            _vhs?.SetPauseMode(false);
            Physics.SyncTransforms();
        }

        private void HandleEjectToMenu()
        {
            Time.timeScale = 1f;
            _vhs?.SetPauseMode(false);
            worldDirector?.AdvanceMenuMutation();
            PositionCameraForMenu();
        }

        private void PositionCameraForMenu()
        {
            if (worldDirector != null && worldDirector.menuCameraAnchor != null && _playerTf != null && _headMountTf != null)
            {
                _controller.enabled = false;
                _playerTf.position = worldDirector.menuCameraAnchor.position - new Vector3(0f, standingEyeOffset, 0f);
                _playerTf.rotation = Quaternion.Euler(0f, worldDirector.menuCameraAnchor.eulerAngles.y, 0f);
                _headMountTf.localPosition = new Vector3(0f, standingEyeOffset, 0f);
                _headMountTf.localRotation = Quaternion.Euler(worldDirector.menuCameraAnchor.eulerAngles.x, 0f, 0f);
                _controller.enabled = true;
            }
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
                // Gentle handheld idle sway on Main Menu live camera
                if (_ui != null && _ui.Mode == UnlistedCamcorderUI.UiMode.MainMenu && worldDirector != null && worldDirector.menuCameraAnchor != null)
                {
                    float sway = Mathf.Sin(Time.unscaledTime * 0.45f) * 1.6f;
                    _headMountTf.localRotation = Quaternion.Euler(worldDirector.menuCameraAnchor.eulerAngles.x + Mathf.Sin(Time.unscaledTime * 0.31f) * 0.6f, sway, 0f);
                }
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (_controller == null || _headMountTf == null || dt <= 0f) return;

            TouchCommandState cmd = _ui.SampleGameplayInput(rawUnscaledDt, out _);
            if (cmd.TorchToggled && _torch != null)
            {
                _torch.Toggle();
                _ui.TorchIsOn = _torch.IsOn;
                if (_hud != null) _hud.TorchIsOn = _torch.IsOn;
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

            if (_colorAdjust != null && Mathf.Abs(_exposureOffsetCurrent - _exposureOffsetTarget) > 0.002f)
            {
                _exposureOffsetCurrent = Mathf.Lerp(_exposureOffsetCurrent, _exposureOffsetTarget, 1f - Mathf.Exp(-4.5f * dt));
                _colorAdjust.postExposure.value = _baseExposure + _exposureOffsetCurrent;
                UpdateVolumeNow();
            }

            // Periodic 2.6m interaction raycast (low frequency, zero GC)
            _raycastAccum += dt;
            if (_raycastAccum >= 0.08f)
            {
                _raycastAccum = 0f;
                UpdateInteractRaycast();
            }
        }

        private void UpdateInteractRaycast()
        {
            _focusedInteractable = null;
            if (_cameraTf == null)
            {
                _ui.ActivePromptLabel = "";
                return;
            }
            if (Physics.Raycast(_cameraTf.position, _cameraTf.forward, out RaycastHit hit, InteractDistance, ~0, QueryTriggerInteraction.Collide))
            {
                Level0Interactable inter = hit.collider.GetComponent<Level0Interactable>();
                if (inter == null) inter = hit.collider.GetComponentInParent<Level0Interactable>();
                if (inter != null && inter.CanInteract(worldDirector))
                {
                    _focusedInteractable = inter;
                    _ui.ActivePromptLabel = inter.GetPrompt(worldDirector);
                    return;
                }
            }
            _ui.ActivePromptLabel = "";
        }

        private void TryInteractFocused()
        {
            if (_focusedInteractable != null && worldDirector != null)
            {
                _focusedInteractable.Interact(worldDirector);
                UpdateInteractRaycast();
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
