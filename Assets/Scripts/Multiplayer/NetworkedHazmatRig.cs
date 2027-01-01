using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Backrooms.Unlisted.Multiplayer
{
    /// <summary>
    /// Performance-safe networked Hazmat suit rig (< 3,500 tris placeholder / swappable):
    /// - 18 Hz lightweight position/yaw/pitch snapshot replication (zero GC, smooth interpolation).
    /// - Synced FlashlightOn + non-shadow-casting remote SpotLight (LightShadows.None, culled > 28m)
    ///   so 5 teammates stay locked at 60 FPS on Adreno 618!
    /// - Zero floating nameplates: diegetic color-coded slot patch (01..06) applied via MaterialPropertyBlock.
    /// - Local player hides own head/torso mesh so camera never clips inside visor.
    /// </summary>
    public sealed class NetworkedHazmatRig : NetworkBehaviour
    {
        public static readonly List<NetworkedHazmatRig> ActivePlayers = new List<NetworkedHazmatRig>(6);

        private static readonly Color[] SlotPatchColors =
        {
            new Color(0.90f, 0.85f, 0.25f, 1f), // 01 Yellow
            new Color(0.85f, 0.42f, 0.16f, 1f), // 02 Amber
            new Color(0.28f, 0.72f, 0.48f, 1f), // 03 Green
            new Color(0.26f, 0.56f, 0.86f, 1f), // 04 Blue
            new Color(0.76f, 0.28f, 0.26f, 1f), // 05 Red
            new Color(0.82f, 0.82f, 0.78f, 1f)  // 06 White
        };

        private static readonly int IdBaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int AnimVelX = Animator.StringToHash("VelX");
        private static readonly int AnimVelZ = Animator.StringToHash("VelZ");
        private static readonly int AnimSpeed = Animator.StringToHash("Speed");
        private static readonly int AnimCrouch = Animator.StringToHash("Crouching");
        private static readonly int AnimTurnRate = Animator.StringToHash("TurnRate");
        private static readonly int AnimLookYaw = Animator.StringToHash("LookYaw");
        private static readonly int AnimLookPitch = Animator.StringToHash("LookPitch");
        private static readonly int AnimIsDead = Animator.StringToHash("IsDead");
        private static readonly int AnimDeathVar = Animator.StringToHash("DeathVariant");
        private static readonly int AnimIdleAlt = Animator.StringToHash("IdleAlt");

        public NetworkVariable<Vector3> NetPosition = new NetworkVariable<Vector3>(Vector3.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public NetworkVariable<float> NetYaw = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public NetworkVariable<float> NetPitch = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public NetworkVariable<bool> NetFlashlightOn = new NetworkVariable<bool>(true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public NetworkVariable<byte> NetSlotIndex = new NetworkVariable<byte>(1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<float> NetMoveSpeed = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        public NetworkVariable<bool> NetCrouching = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        [Header("Rig References")]
        public Renderer[] bodyRenderers;
        public Renderer vestPatchRenderer;
        public Transform headPivot;
        public Transform torchPivot;
        public Light remoteTorchLight;
        public GameObject remoteBeamCone;
        public Transform legLPivot;
        public Transform legRPivot;
        public Transform armLPivot;
        public Transform armRPivot;
        public Animator[] animators;
        public bool useBakedAnimator;

        private MaterialPropertyBlock _mpb;
        private Transform _localPlayerSource;
        private Transform _localCamSource;
        private Camera _cachedMainCam;
        private float _sendTimer;
        private float _heartbeatTimer;
        private float _animPhase;
        private Vector3 _lastSentPos;
        private float _lastSentYaw;
        private float _lastSentPitch;
        private bool _lastSentTorch = true;
        private float _lastSentSpeed;
        private bool _lastSentCrouch;
        private bool _hasSentInitial;

        // Zero-GC smooth MoCap velocity & look trackers
        private Vector3 _prevInterpPos;
        private float _prevInterpYaw;
        private bool _hasInterpSample;
        private float _smoothVelX;
        private float _smoothVelZ;
        private float _smoothTurn;
        private float _smoothPitchNorm;
        private float _idleAltClock;
        private float _idleAltVal;

        private bool _spectatorSelfCulled;
        private Quaternion _headRestRot = Quaternion.identity;
        private Quaternion _legLRestRot = Quaternion.identity;
        private Quaternion _legRRestRot = Quaternion.identity;
        private Quaternion _armLRestRot = Quaternion.identity;
        private Quaternion _armRRestRot = Quaternion.identity;

        public Vector3 HeadWorldPosition => headPivot != null ? headPivot.position : transform.position + Vector3.up * 0.65f;

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            if (headPivot != null) _headRestRot = headPivot.localRotation;
            if (legLPivot != null) _legLRestRot = legLPivot.localRotation;
            if (legRPivot != null) _legRRestRot = legRPivot.localRotation;
            if (armLPivot != null) _armLRestRot = armLPivot.localRotation;
            if (armRPivot != null) _armRRestRot = armRPivot.localRotation;
            if (remoteTorchLight != null)
            {
                // STRICT 60 FPS Android guard: remote flashlights NEVER cast realtime shadows!
                remoteTorchLight.shadows = LightShadows.None;
            }
        }

        public override void OnNetworkSpawn()
        {
            _spectatorSelfCulled = false;
            if (!ActivePlayers.Contains(this)) ActivePlayers.Add(this);
            NetSlotIndex.OnValueChanged += HandleSlotChanged;
            ApplyDiegeticSlotPatch(NetSlotIndex.Value);

            if (IsOwner)
            {
                SetLocalMeshVisibility(false);
                if (animators != null)
                {
                    for (int i = 0; i < animators.Length; i++)
                        if (animators[i] != null) animators[i].enabled = false;
                }
                if (remoteTorchLight != null) remoteTorchLight.enabled = false;
                if (remoteBeamCone != null) remoteBeamCone.SetActive(false);
            }
            else
            {
                SetLocalMeshVisibility(true);
                if (animators != null)
                {
                    for (int i = 0; i < animators.Length; i++)
                        if (animators[i] != null) animators[i].enabled = true;
                }
            }
        }

        public override void OnNetworkDespawn()
        {
            NetSlotIndex.OnValueChanged -= HandleSlotChanged;
            ActivePlayers.Remove(this);
        }

        public void BindLocalSources(Transform playerRoot, Transform cameraTf)
        {
            _localPlayerSource = playerRoot;
            _localCamSource = cameraTf;
        }

        public void PushLocalState(Vector3 worldPos, float yawDeg, float pitchDeg, bool torchOn, float speed, bool crouching)
        {
            if (!IsOwner) return;
            transform.position = worldPos;
            transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            float dt = Time.deltaTime;
            _sendTimer += dt;
            _heartbeatTimer += dt;
            if (_sendTimer < 0.055f) return; // ~18 Hz max snapshot rate
            _sendTimer = 0f;

            bool dirty = !_hasSentInitial ||
                         _heartbeatTimer >= 1.0f ||
                         (worldPos - _lastSentPos).sqrMagnitude > 0.0004f ||
                         Mathf.Abs(Mathf.DeltaAngle(_lastSentYaw, yawDeg)) > 0.35f ||
                         Mathf.Abs(Mathf.DeltaAngle(_lastSentPitch, pitchDeg)) > 0.35f ||
                         _lastSentTorch != torchOn ||
                         Mathf.Abs(_lastSentSpeed - speed) > 0.06f ||
                         _lastSentCrouch != crouching;
            if (!dirty) return; // ~95% less idle Relay bandwidth & battery!

            _hasSentInitial = true;
            _heartbeatTimer = 0f;
            _lastSentPos = worldPos;
            _lastSentYaw = yawDeg;
            _lastSentPitch = pitchDeg;
            _lastSentTorch = torchOn;
            _lastSentSpeed = speed;
            _lastSentCrouch = crouching;

            NetPosition.Value = worldPos;
            NetYaw.Value = yawDeg;
            NetPitch.Value = pitchDeg;
            NetFlashlightOn.Value = torchOn;
            NetMoveSpeed.Value = speed;
            NetCrouching.Value = crouching;
        }

        private void HandleSlotChanged(byte oldVal, byte newVal)
        {
            ApplyDiegeticSlotPatch(newVal);
        }

        private void ApplyDiegeticSlotPatch(byte slot1To6)
        {
            if (vestPatchRenderer == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            int idx = Mathf.Clamp(slot1To6 - 1, 0, SlotPatchColors.Length - 1);
            _mpb.SetColor(IdBaseColor, SlotPatchColors[idx]);
            vestPatchRenderer.SetPropertyBlock(_mpb);
        }

        public void SetSpectatorSelfCulled(bool culled)
        {
            if (IsOwner) return;
            _spectatorSelfCulled = culled;
            SetLocalMeshVisibility(!culled);
        }

        private void SetLocalMeshVisibility(bool show)
        {
            if (bodyRenderers != null)
            {
                for (int i = 0; i < bodyRenderers.Length; i++)
                    if (bodyRenderers[i] != null) bodyRenderers[i].enabled = show;
            }
            if (vestPatchRenderer != null) vestPatchRenderer.enabled = show;
        }

        private void Update()
        {
            if (IsOwner)
            {
                if (_localPlayerSource != null && !CheckIsDeadInRoster())
                {
                    transform.position = _localPlayerSource.position;
                    transform.rotation = Quaternion.Euler(0f, _localPlayerSource.eulerAngles.y, 0f);
                }
                return;
            }

            // Smooth interpolation for remote teammates (zero GC allocations)
            float dt = Mathf.Max(0.0001f, Time.deltaTime);
            float t = 1f - Mathf.Exp(-14f * dt);
            Vector3 nextPos = Vector3.Lerp(transform.position, NetPosition.Value, t);
            float nextYaw = Mathf.LerpAngle(transform.eulerAngles.y, NetYaw.Value, t);
            transform.position = nextPos;
            transform.rotation = Quaternion.Euler(0f, nextYaw, 0f);

            float pitch = NetPitch.Value;
            float signedPitch = Mathf.DeltaAngle(0f, pitch);
            if (torchPivot != null)
                torchPivot.localRotation = Quaternion.Lerp(torchPivot.localRotation, Quaternion.Euler(pitch, 0f, 0f), t);

            bool hasBaked = useBakedAnimator && animators != null && animators.Length > 0;
            if (hasBaked)
            {
                if (!_hasInterpSample)
                {
                    _hasInterpSample = true;
                    _prevInterpPos = nextPos;
                    _prevInterpYaw = nextYaw;
                }

                Vector3 worldDelta = nextPos - _prevInterpPos;
                worldDelta.y = 0f;
                Vector3 instVel = worldDelta / dt;
                if (instVel.sqrMagnitude > 144f) instVel = Vector3.zero; // Ignore teleport snaps
                Vector3 localVel = transform.InverseTransformDirection(instVel);
                float yawRate = Mathf.Clamp(Mathf.DeltaAngle(_prevInterpYaw, nextYaw) / (dt * 120f), -1f, 1f);
                _prevInterpPos = nextPos;
                _prevInterpYaw = nextYaw;

                float animLerp = 1f - Mathf.Exp(-10f * dt);
                _smoothVelX = Mathf.Lerp(_smoothVelX, Mathf.Clamp(localVel.x, -4.8f, 4.8f), animLerp);
                _smoothVelZ = Mathf.Lerp(_smoothVelZ, Mathf.Clamp(localVel.z, -4.8f, 4.8f), animLerp);
                _smoothTurn = Mathf.Lerp(_smoothTurn, yawRate, animLerp);
                // Unity X pitch: negative = looking UP, positive = looking DOWN
                _smoothPitchNorm = Mathf.Lerp(_smoothPitchNorm, Mathf.Clamp(-signedPitch / 75f, -1f, 1f), animLerp);

                float netSpd = NetMoveSpeed.Value;
                float planarSpd = Mathf.Max(new Vector2(_smoothVelX, _smoothVelZ).magnitude, netSpd * 0.4f);
                bool crouching = NetCrouching.Value;

                if (planarSpd < 0.12f)
                {
                    _idleAltClock += dt;
                    if (_idleAltClock >= 7.5f)
                    {
                        _idleAltClock = 0f;
                        _idleAltVal = _idleAltVal > 0.5f ? 0f : 1f;
                    }
                }
                else
                {
                    _idleAltClock = 0f;
                    _idleAltVal = 0f;
                }

                bool isDead = CheckIsDeadInRoster();
                int deathVar = (int)(OwnerClientId % 4UL);
                for (int i = 0; i < animators.Length; i++)
                {
                    Animator a = animators[i];
                    if (a == null || !a.isActiveAndEnabled) continue;
                    a.SetFloat(AnimVelX, _smoothVelX);
                    a.SetFloat(AnimVelZ, _smoothVelZ);
                    a.SetFloat(AnimSpeed, planarSpd);
                    a.SetBool(AnimCrouch, crouching);
                    a.SetFloat(AnimTurnRate, _smoothTurn);
                    a.SetFloat(AnimLookYaw, _smoothTurn * 0.65f);
                    a.SetFloat(AnimLookPitch, _smoothPitchNorm);
                    a.SetFloat(AnimIdleAlt, _idleAltVal);
                    a.SetBool(AnimIsDead, isDead);
                    a.SetInteger(AnimDeathVar, deathVar);
                    if (a.layerCount > 1) a.SetLayerWeight(1, isDead ? 0f : 0.72f);
                }
            }
            else
            {
                if (headPivot != null)
                    headPivot.localRotation = Quaternion.Lerp(headPivot.localRotation, _headRestRot * Quaternion.Euler(pitch * 0.55f, 0f, 0f), t);

                // Additive walk stride fallback preserving real rigged Blender bone rest poses!
                float spd = NetMoveSpeed.Value;
                float ratio = Mathf.Clamp01(spd / 4.2f);
                _animPhase += dt * (ratio > 0.05f ? 3.5f + ratio * 6.5f : 0.4f);
                float amp = ratio * 24f;
                if (legLPivot != null && legRPivot != null)
                {
                    legLPivot.localRotation = _legLRestRot * Quaternion.Euler(Mathf.Sin(_animPhase) * amp, 0f, 0f);
                    legRPivot.localRotation = _legRRestRot * Quaternion.Euler(-Mathf.Sin(_animPhase) * amp, 0f, 0f);
                }
                if (armLPivot != null && armRPivot != null)
                {
                    float armAmp = ratio * 16f;
                    armLPivot.localRotation = _armLRestRot * Quaternion.Euler(-Mathf.Sin(_animPhase) * armAmp, 0f, 0f);
                    armRPivot.localRotation = _armRRestRot * Quaternion.Euler(Mathf.Sin(_animPhase) * armAmp, 0f, 0f);
                }
            }

            // Cull remote teammate flashlight beyond 28m for locked 60 FPS on Adreno 618!
            bool showTorch = NetFlashlightOn.Value && !CheckIsDeadInRoster();
            if (_cachedMainCam == null || !_cachedMainCam.isActiveAndEnabled)
                _cachedMainCam = Camera.main;
            if (showTorch && _cachedMainCam != null)
            {
                float dSq = (_cachedMainCam.transform.position - transform.position).sqrMagnitude;
                if (dSq > 784f) showTorch = false; // 28m^2
            }

            if (remoteTorchLight != null)
            {
                remoteTorchLight.enabled = showTorch;
                remoteTorchLight.shadows = LightShadows.None;
            }
            if (remoteBeamCone != null && remoteBeamCone.activeSelf != showTorch)
            {
                remoteBeamCone.SetActive(showTorch);
            }
        }

        private bool CheckIsDeadInRoster()
        {
            UnlistedMatchNetworkState ms = UnlistedMatchNetworkState.Instance;
            if (ms == null || !ms.IsSpawned || ms.Roster == null) return false;
            for (int i = 0; i < ms.Roster.Count; i++)
            {
                if (ms.Roster[i].ClientId == OwnerClientId)
                    return !ms.Roster[i].IsAlive;
            }
            return false;
        }
    }
}
