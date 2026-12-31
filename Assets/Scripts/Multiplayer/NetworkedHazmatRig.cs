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

        private MaterialPropertyBlock _mpb;
        private Transform _localPlayerSource;
        private Transform _localCamSource;
        private float _sendTimer;
        private float _animPhase;

        public Vector3 HeadWorldPosition => headPivot != null ? headPivot.position : transform.position + Vector3.up * 1.65f;

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            if (remoteTorchLight != null)
            {
                // STRICT 60 FPS Android guard: remote flashlights NEVER cast realtime shadows!
                remoteTorchLight.shadows = LightShadows.None;
            }
        }

        public override void OnNetworkSpawn()
        {
            if (!ActivePlayers.Contains(this)) ActivePlayers.Add(this);
            NetSlotIndex.OnValueChanged += HandleSlotChanged;
            ApplyDiegeticSlotPatch(NetSlotIndex.Value);

            if (IsOwner)
            {
                SetLocalMeshVisibility(false);
                if (remoteTorchLight != null) remoteTorchLight.enabled = false;
                if (remoteBeamCone != null) remoteBeamCone.SetActive(false);
            }
            else
            {
                SetLocalMeshVisibility(true);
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
            _sendTimer += Time.deltaTime;
            if (_sendTimer < 0.055f) return; // ~18 Hz low-bandwidth snapshot rate
            _sendTimer = 0f;

            NetPosition.Value = worldPos;
            NetYaw.Value = yawDeg;
            NetPitch.Value = pitchDeg;
            NetFlashlightOn.Value = torchOn;
            NetMoveSpeed.Value = speed;
            NetCrouching.Value = crouching;
            transform.position = worldPos;
            transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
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
                if (_localPlayerSource != null)
                {
                    transform.position = _localPlayerSource.position;
                    transform.rotation = Quaternion.Euler(0f, _localPlayerSource.eulerAngles.y, 0f);
                }
                return;
            }

            // Smooth interpolation for remote teammates (zero GC allocations)
            float t = 1f - Mathf.Exp(-14f * Time.deltaTime);
            transform.position = Vector3.Lerp(transform.position, NetPosition.Value, t);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, NetYaw.Value, 0f), t);

            float pitch = NetPitch.Value;
            if (headPivot != null)
                headPivot.localRotation = Quaternion.Lerp(headPivot.localRotation, Quaternion.Euler(pitch * 0.65f, 0f, 0f), t);
            if (torchPivot != null)
                torchPivot.localRotation = Quaternion.Lerp(torchPivot.localRotation, Quaternion.Euler(pitch, 0f, 0f), t);

            // Simple procedural walk stride for Hazmat placeholder legs
            float spd = NetMoveSpeed.Value;
            if (legLPivot != null && legRPivot != null)
            {
                float ratio = Mathf.Clamp01(spd / 4.2f);
                _animPhase += Time.deltaTime * (ratio > 0.05f ? 3.5f + ratio * 6.5f : 0.4f);
                float amp = ratio * 26f;
                legLPivot.localRotation = Quaternion.Euler(Mathf.Sin(_animPhase) * amp, 0f, 0f);
                legRPivot.localRotation = Quaternion.Euler(-Mathf.Sin(_animPhase) * amp, 0f, 0f);
            }

            // Cull remote teammate flashlight beyond 28m for locked 60 FPS on Adreno 618!
            bool showTorch = NetFlashlightOn.Value;
            Camera mainCam = Camera.main;
            if (showTorch && mainCam != null)
            {
                float dSq = (mainCam.transform.position - transform.position).sqrMagnitude;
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
    }
}
