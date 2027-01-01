using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Vivox;
using UnityEngine;

namespace Backrooms.Unlisted.Multiplayer
{
    /// <summary>
    /// Vivox v16 3D positional proximity voice with wall occlusion (Phase 5 / T-109):
    /// - Uses automatic UAS-token auth via Unity Authentication (ZERO hardcoded token keys!).
    /// - Requests Android RECORD_AUDIO gracefully at runtime; muted-listener fallback if denied.
    /// - 3D Channel: audible=26m, conversational=3m, fade=1.6f, InverseByDistance.
    /// - 10 Hz Set3DPosition updates + 0.15s wall occlusion raycasts -> SetLocalVolume (0 / -18 / -32).
    /// </summary>
    public sealed class UnlistedVivoxProximity : MonoBehaviour
    {
        public static UnlistedVivoxProximity Instance { get; private set; }

        public bool IsConnected { get; private set; }
        public bool MicPermissionGranted { get; private set; }
        public bool IsMicMuted { get; private set; }
        public bool ShowMicPromptNotice { get; private set; }
        public float VoiceVolume01 { get; set; } = 1.0f;
        public string ActiveChannelName { get; private set; } = string.Empty;

        private Transform _localCamTf;
        private float _posTimer;
        private float _occTimer;
        private bool _initialized;
        private bool _isConnecting;
        private float _retryBlockedUntil;
        private readonly RaycastHit[] _hitBuf = new RaycastHit[4];

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            _ = LeaveAndLogoutSafeAsync();
            if (Instance == this) Instance = null;
        }

        public void BindLocalCamera(Transform camTf)
        {
            _localCamTf = camTf;
        }

        public bool RequestMicrophonePermissionIfNeeded()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
            {
                MicPermissionGranted = true;
                ShowMicPromptNotice = false;
                return true;
            }
            ShowMicPromptNotice = true;
            UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone);
            MicPermissionGranted = UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone);
            return MicPermissionGranted;
#else
            MicPermissionGranted = true;
            ShowMicPromptNotice = false;
            return true;
#endif
        }

        public void RefreshPermissionStatus()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            MicPermissionGranted = UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone);
            if (MicPermissionGranted) ShowMicPromptNotice = false;
#else
            MicPermissionGranted = true;
            ShowMicPromptNotice = false;
#endif
        }

        public bool IsConnecting => _isConnecting;
        public bool CanAttemptConnect => !IsConnected && !_isConnecting && Time.unscaledTime >= _retryBlockedUntil;

        public async Task<bool> JoinRoomVoiceAsync(string sessionId, byte slotIndex)
        {
            if (string.IsNullOrEmpty(sessionId)) return false;
            if (IsConnected || _isConnecting) return IsConnected;
            if (Time.unscaledTime < _retryBlockedUntil) return false;
            if (UnlistedSessionManager.Instance == null || !UnlistedSessionManager.Instance.IsSignedIn)
                return false;

            _isConnecting = true;
            RequestMicrophonePermissionIfNeeded();

            try
            {
                if (!_initialized)
                {
                    await VivoxService.Instance.InitializeAsync();
                    _initialized = true;
                }

                if (!VivoxService.Instance.IsLoggedIn)
                {
                    LoginOptions loginOpts = new LoginOptions
                    {
                        DisplayName = $"UNIT_{slotIndex:00}"
                    };
                    await VivoxService.Instance.LoginAsync(loginOpts);
                }

                string channel = "unlisted_" + SanitizeChannelId(sessionId);
                if (IsConnected && ActiveChannelName == channel) return true;
                if (IsConnected) await LeaveChannelOnlyAsync();

                Channel3DProperties props = new Channel3DProperties(26, 3, 1.6f, AudioFadeModel.InverseByDistance);

                await VivoxService.Instance.JoinPositionalChannelAsync(channel, ChatCapability.AudioOnly, props);
                ActiveChannelName = channel;
                IsConnected = true;

                RefreshPermissionStatus();
                ApplyMicMute(!MicPermissionGranted || IsMicMuted);
                Debug.Log($"[T-109][Vivox] Joined 3D channel={channel} | micGranted={MicPermissionGranted}");
                return true;
            }
            catch (Exception ex)
            {
                // 12s backoff prevents spamming Vivox if a phone is offline or mic blocked
                _retryBlockedUntil = Time.unscaledTime + 12f;
                Debug.LogWarning($"[T-109][Vivox] JoinRoomVoiceAsync skipped (retry in 12s): {ex.Message}");
                IsConnected = false;
                return false;
            }
            finally
            {
                _isConnecting = false;
            }
        }

        public void ToggleMicMute()
        {
            if (!MicPermissionGranted)
            {
                RequestMicrophonePermissionIfNeeded();
                return;
            }
            ApplyMicMute(!IsMicMuted);
        }

        public void ApplyMicMute(bool muted)
        {
            IsMicMuted = muted;
            try
            {
                if (_initialized && VivoxService.Instance.IsLoggedIn)
                {
                    if (muted) VivoxService.Instance.MuteInputDevice();
                    else VivoxService.Instance.UnmuteInputDevice();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[T-109][Vivox] Mute toggle warning: {ex.Message}");
            }
        }

        public async Task LeaveChannelOnlyAsync()
        {
            _retryBlockedUntil = 0f;
            if (!IsConnected || string.IsNullOrEmpty(ActiveChannelName)) return;
            string ch = ActiveChannelName;
            ActiveChannelName = string.Empty;
            IsConnected = false;
            try
            {
                await VivoxService.Instance.LeaveChannelAsync(ch);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[T-109][Vivox] LeaveChannel warning: {ex.Message}");
            }
        }

        public async Task LeaveAndLogoutSafeAsync()
        {
            _retryBlockedUntil = 0f;
            await LeaveChannelOnlyAsync();
            try
            {
                if (_initialized && VivoxService.Instance.IsLoggedIn)
                    await VivoxService.Instance.LogoutAsync();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[T-109][Vivox] Logout warning: {ex.Message}");
            }
        }

        private void Update()
        {
            if (!IsConnected || string.IsNullOrEmpty(ActiveChannelName) || _localCamTf == null)
                return;

            float dt = Time.deltaTime;
            _posTimer += dt;
            if (_posTimer >= 0.10f) // 10 Hz throttled 3D position sync
            {
                _posTimer = 0f;
                try
                {
                    if (VivoxService.Instance.ActiveChannels.ContainsKey(ActiveChannelName))
                        VivoxService.Instance.Set3DPosition(_localCamTf.gameObject, ActiveChannelName);
                }
                catch { /* transient reconnect guard */ }
            }

            _occTimer += dt;
            if (_occTimer >= 0.15f) // 0.15s wall occlusion attenuation matching UnlistedAudioOcclusion
            {
                _occTimer = 0f;
                UpdateParticipantWallOcclusion();
            }
        }

        private void UpdateParticipantWallOcclusion()
        {
            if (!VivoxService.Instance.ActiveChannels.TryGetValue(ActiveChannelName, out System.Collections.ObjectModel.ReadOnlyCollection<VivoxParticipant> participants))
                return;

            Vector3 ear = _localCamTf.position;
            for (int i = 0; i < participants.Count; i++)
            {
                VivoxParticipant p = participants[i];
                if (p == null || p.IsSelf) continue;

                int wallCount = CountWallsToDisplayName(ear, p.DisplayName);
                // Vivox v16 local volume range: -50 (quiet/muffled) .. 0 (normal)
                int wallBase = wallCount <= 0 ? 0 : (wallCount == 1 ? -18 : -32);
                int targetVol = VoiceVolume01 <= 0.01f
                    ? -50
                    : Mathf.Clamp(wallBase + Mathf.RoundToInt(Mathf.Lerp(-38f, 0f, Mathf.Clamp01(VoiceVolume01))), -50, 0);
                try { p.SetLocalVolume(targetVol); }
                catch { /* ignore transient leave */ }
            }
        }

        private int CountWallsToDisplayName(Vector3 ear, string displayName)
        {
            if (string.IsNullOrEmpty(displayName)) return 0;
            byte targetSlot = 0;
            if (displayName.Length >= 2)
            {
                string tail = displayName.Substring(displayName.Length - 2);
                byte.TryParse(tail, out targetSlot);
            }
            if (targetSlot == 0) return 0;

            for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
            {
                NetworkedHazmatRig rig = NetworkedHazmatRig.ActivePlayers[i];
                if (rig == null || rig.IsOwner || rig.NetSlotIndex.Value != targetSlot) continue;

                Vector3 delta = rig.HeadWorldPosition - ear;
                float dist = delta.magnitude;
                if (dist < 0.8f || dist > 26f) return 0;

                int hits = Physics.RaycastNonAlloc(ear, delta / dist, _hitBuf, dist - 0.35f, ~0, QueryTriggerInteraction.Ignore);
                int walls = 0;
                for (int h = 0; h < hits; h++)
                {
                    Collider col = _hitBuf[h].collider;
                    if (col == null || col is CharacterController) continue;
                    Transform ht = col.transform;
                    if (ht == _localCamTf || ht.IsChildOf(_localCamTf) || _localCamTf.IsChildOf(ht)) continue;
                    if (ht == rig.transform || ht.IsChildOf(rig.transform)) continue;
                    walls++;
                }
                return walls;
            }
            return 0;
        }

        private static string SanitizeChannelId(string raw)
        {
            char[] buf = new char[Mathf.Min(raw.Length, 24)];
            int len = 0;
            for (int i = 0; i < raw.Length && len < buf.Length; i++)
            {
                char c = raw[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                    buf[len++] = char.ToLowerInvariant(c);
            }
            return len > 0 ? new string(buf, 0, len) : "squad";
        }
    }
}
