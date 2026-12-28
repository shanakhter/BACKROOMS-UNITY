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
    /// T-104 runtime Level 0 controller for the pre-built, real-lightmapped Liminality lvl0.1 scene:
    /// - Zero procedural room spawning, zero real-time FillLights, zero Decals, zero Beam,
    ///   zero Hazmat, zero SSAO, zero DepthOfField / CameraDepthFocusHunt.
    /// - 1:1 port of verified global FirstPersonController + CameraController movement constants:
    ///   CharacterController H=2.0m, R=0.5m, Center=(0,0,0), stepOffset=0.30m, slopeLimit=45 deg,
    ///   moveSpeed=3.0f, cameraSensitivity=400f (/1200f), lookSmoothness=20f, pitch=[-90, 90].
    /// - Hosts BodyCamMotionRig, invisible FlashlightRig + Flicker, FOV-only CinematicZoomController,
    ///   and Phase 2 UnlistedVhsController (single-pass RenderGraph VHS + UI overlay).
    /// </summary>
    public sealed class BackroomsLevel0Controller : MonoBehaviour
    {
        [Header("URP SDR Forward Presets & Renderers")]
        public UniversalRenderPipelineAsset presetBalanced;
        public UniversalRenderPipelineAsset presetHigh;
        public UniversalRenderPipelineAsset presetUltra;
        public UniversalRendererData[] rendererDataAssets;
        public VolumeProfile globalVolumeProfile;

        [Header("Phase 2 VHS Materials (Resources/Materials)")]
        public Material vhsUberMaterial;
        public Material vhsOverlayMaterial;

        [Header("Extracted lvl0.1.unity Spawn Transform")]
        public Vector3 spawnPosition = Vector3.zero;
        public float spawnEulerY;

        [Header("Audio Assets")]
        public AudioClip[] footstepClips;
        public AudioClip roomToneLoop;

        [Header("Verified Movement Constants (Global FirstPersonController + CameraController)")]
        public float walkSpeed = 3.0f;
        public float crouchSpeed = 1.75f;
        public float sprintSpeed = 4.8f;
        public float lookSmoothness = 20f;
        public float mouseSensitivity = 200f;
        public float standingEyeOffset = 0.77f; // Verified lvl0.1 Main Camera local Y above center (1.77m above feet)
        public float crouchEyeOffset = 0.425f;  // 1.05m above feet with CrouchHeight=1.25m center=(0,0,0)

        private const float DefaultGameplayFov = 70f;
        private const float StandingHeight = 2.0f;
        private const float CrouchHeight = 1.25f;
        private const float CapsuleRadius = 0.5f;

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
        private float _baseExposure = 0.15f;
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

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            _currentEyeOffset = standingEyeOffset;
            EnsureSteamAudioManager();
            EnsureGlobalVolume();
            SpawnPlayerRig();
            StartGlobalRoomTone();

            int lmCount = LightmapSettings.lightmaps != null ? LightmapSettings.lightmaps.Length : 0;
            Debug.Log($"[T-104] Runtime boot complete | Spawn={spawnPosition} | BakedLightmaps={lmCount}");

            _hud = new Level0DiagnosticsHud
            {
                ShowDiagnostics = false,
                CurrentPresetIndex = 0,
                TorchIsOn = _torch == null || _torch.IsOn,
                FlickerEnabled = false,
                VhsEnabled = true,
                FfwdEnabled = false,
                CurrentFov = DefaultGameplayFov,
                CurrentRenderScale = presetBalanced != null ? presetBalanced.renderScale : 0.80f,
                LightmapCount = lmCount
            };
            _hud.OnQualityPresetSelected += ApplyQualityPreset;
            _hud.OnFlickerToggled += enabled => _torchFlicker?.SetFlickerActive(enabled);
            _hud.OnVhsToggled += enabled => _vhs?.SetMasterEnabled(enabled);
            _hud.OnGlitchBurstPressed += () => _vhs?.TriggerGlitchBurst(0.95f, 0.85f);
            _hud.OnFfwdToggled += enabled => _vhs?.SetFastForwardActive(enabled, 0.7f);
            _hud.OnFovChanged += fov => _zoom?.SetBaseFov(fov);

            WireZoomAndVhs();
            ApplyQualityPreset(0);
            Physics.SyncTransforms();
        }

        private void OnDestroy()
        {
            _hud?.Dispose();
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
                {
                    _baseExposure = _colorAdjust.postExposure.value;
                }
            }
            UpdateVolumeNow();
        }

        private void UpdateVolumeNow()
        {
            if (VolumeManager.instance != null && _cameraTf != null)
            {
                VolumeManager.instance.Update(_cameraTf, ~0);
            }
        }

        private void SpawnPlayerRig()
        {
            GameObject player = new GameObject("Player");
            player.transform.position = spawnPosition;
            player.transform.rotation = Quaternion.Euler(0f, spawnEulerY, 0f);
            _playerTf = player.transform;

            // Exact verified Liminality CharacterController proportions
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
            _cam.backgroundColor = RenderSettings.fog ? RenderSettings.fogColor : Color.black;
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
            _zoom.Initialize(_cam, guiPos => _hud != null && _hud.IsPointOverHud(guiPos));
            _zoom.SetBaseFov(DefaultGameplayFov);

            _vhs = gameObject.AddComponent<UnlistedVhsController>();
            _vhs.Initialize(vhsUberMaterial, vhsOverlayMaterial, rendererDataAssets);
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
            float rawDt = Time.deltaTime;
            float dt = Mathf.Min(rawDt, 0.05f);
            if (_controller == null || _headMountTf == null || _hud == null) return;

            TouchCommandState cmd = _hud.Sample(rawDt);

            if (cmd.TorchToggled && _torch != null)
            {
                _torch.Toggle();
                _hud.TorchIsOn = _torch.IsOn;
            }

            // Verified global FirstPersonController look smoothing & pitch clamp [-90, 90]
            _targetLook = cmd.LookDelta;
#if UNITY_EDITOR || UNITY_STANDALONE
            if (UnityEngine.Input.GetMouseButton(0) && (_hud == null || !_hud.IsPointOverHud(new Vector2(UnityEngine.Input.mousePosition.x, Screen.height - UnityEngine.Input.mousePosition.y))))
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

            // Crouch toggle with ceiling clearance SphereCast before standing back up
            bool wantCrouch = cmd.CrouchHeld;
            if (!wantCrouch && _isCrouching)
            {
                float headRoomNeeded = StandingHeight - CrouchHeight;
                Vector3 castStart = _playerTf.position + Vector3.up * (CrouchHeight * 0.5f - CapsuleRadius);
                if (Physics.SphereCast(castStart, CapsuleRadius * 0.85f, Vector3.up, out _, headRoomNeeded, ~0, QueryTriggerInteraction.Ignore))
                {
                    wantCrouch = true;
                }
            }
            _isCrouching = wantCrouch;

            float targetHeight = _isCrouching ? CrouchHeight : StandingHeight;
            _controller.height = Mathf.Lerp(_controller.height, targetHeight, 1f - Mathf.Exp(-10f * dt));
            float targetEye = _isCrouching ? crouchEyeOffset : standingEyeOffset;
            _currentEyeOffset = Mathf.Lerp(_currentEyeOffset, targetEye, 1f - Mathf.Exp(-10f * dt));

            // 1:1 Global FirstPersonController movement: normalized constant-speed vector once past deadzone
            float activeSpeed = _isCrouching ? crouchSpeed : (cmd.SprintHeld ? sprintSpeed : walkSpeed);
            Vector3 moveHoriz = (_playerTf.right * cmd.MoveAxes.x + _playerTf.forward * cmd.MoveAxes.y) * activeSpeed;

            if (_controller.isGrounded && _verticalVel < 0f) _verticalVel = -2f;
            _verticalVel -= 18f * dt;
            _controller.Move((moveHoriz + Vector3.up * _verticalVel) * dt);

            float speed = new Vector2(_controller.velocity.x, _controller.velocity.z).magnitude;
            Vector2 headTarget = Vector2.zero;
            if (_controller.isGrounded && speed > 0.25f)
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

            float h = Mathf.Min(dt, 0.04f);
            _headVel += ((headTarget - _head) * 140f - _headVel * 17f) * h;
            _head += _headVel * h;

            _headMountTf.localPosition = new Vector3(0f, _currentEyeOffset, 0f);
            _bodyCam?.SetMotionState(_controller.velocity, cmd.HasMoveTouch && cmd.MoveAxes.sqrMagnitude > 0.01f, _controller.isGrounded, _head);

            _torch?.Tick(dt);

            if (_colorAdjust != null && Mathf.Abs(_exposureOffsetCurrent - _exposureOffsetTarget) > 0.002f)
            {
                _exposureOffsetCurrent = Mathf.Lerp(_exposureOffsetCurrent, _exposureOffsetTarget, 1f - Mathf.Exp(-4.5f * dt));
                _colorAdjust.postExposure.value = _baseExposure + _exposureOffsetCurrent;
                UpdateVolumeNow();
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
            // Render VHS UI overlay strictly underneath the HUD controls & diagnostics panel
            _vhs?.RenderOverlay();
            if (_hud != null && _controller != null)
            {
                _hud.Render(_playerTf.position, _controller.isGrounded);
            }
        }
    }
}
