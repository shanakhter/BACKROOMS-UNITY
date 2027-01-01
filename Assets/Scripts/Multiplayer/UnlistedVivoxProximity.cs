using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Backrooms.Core.Math;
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
        public bool IsRecovering { get; private set; }
        public bool MicPermissionGranted { get; private set; }
        public bool IsMicMuted { get; private set; }
        public bool ShowMicPromptNotice { get; private set; }
        public float VoiceVolume01 { get; set; } = 1.0f;
        public string ActiveChannelName { get; private set; } = string.Empty;
        public string LastDisconnectReason { get; private set; } = string.Empty;
        public float LocalVoiceLevel01 => _voiceFilter.SmoothedLevel01;

        public event Action<float> OnLocalVoiceNoiseSample;

        private Transform _localCamTf;
        private float _posTimer;
        private float _occTimer;
        private float _permPollTimer;
        private bool _initialized;
        private bool _eventsHooked;
        private bool _isConnecting;
        private float _retryBlockedUntil;
        private readonly RaycastHit[] _hitBuf = new RaycastHit[4];
        private readonly bool[] _slotSpeaking = new bool[7];
        private readonly float[] _slotEnergy01 = new float[7];
        private readonly AcousticNoiseFilter _voiceFilter = new AcousticNoiseFilter(
            noiseFloorGate: 0.22f,
            attackRatePerSec: 8.0f,
            releaseRatePerSec: 2.5f,
            networkReportIntervalSec: 0.15f);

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
            UnhookVivoxEvents();
            _ = LeaveAndLogoutSafeAsync();
            if (Instance == this) Instance = null;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus) return;
            CheckPermissionTransitionAndSync();
        }

        private void CheckPermissionTransitionAndSync()
        {
            bool wasGranted = MicPermissionGranted;
            RefreshPermissionStatus();
            if (!wasGranted && MicPermissionGranted)
            {
                SyncInputDeviceMuteState();
            }
        }

        public bool IsSlotSpeaking(byte slot)
        {
            return slot >= 1 && slot < _slotSpeaking.Length && _slotSpeaking[slot];
        }

        public float GetSlotEnergy01(byte slot)
        {
            return slot >= 1 && slot < _slotEnergy01.Length ? _slotEnergy01[slot] : 0f;
        }

        public MicUiState GetLocalMicUiState()
        {
            return MicStatusResolver.Resolve(
                MicPermissionGranted,
                IsMicMuted,
                IsConnected && !IsRecovering,
                _isConnecting || IsRecovering);
        }

        private void ClearSlotVoiceStates()
        {
            Array.Clear(_slotSpeaking, 0, _slotSpeaking.Length);
            Array.Clear(_slotEnergy01, 0, _slotEnergy01.Length);
        }

        private void LogOfflineDiagnostic()
        {
            Debug.LogWarning($"[T-109][Vivox] Disconnected/Offline: reason={LastDisconnectReason} | channel={ActiveChannelName} | micPerm={MicPermissionGranted} | muted={IsMicMuted}");
        }

        private void HookVivoxEvents()
        {
            if (_eventsHooked || !_initialized) return;
            try
            {
                VivoxService.Instance.ChannelLeft += HandleChannelLeft;
                VivoxService.Instance.LoggedOut += HandleLoggedOut;
                VivoxService.Instance.ConnectionRecovering += HandleConnectionRecovering;
                VivoxService.Instance.ConnectionRecovered += HandleConnectionRecovered;
                VivoxService.Instance.ConnectionFailedToRecover += HandleConnectionFailedToRecover;
                _eventsHooked = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[T-109][Vivox] Event hook warning: {ex.Message}");
            }
        }

        private void UnhookVivoxEvents()
        {
            if (!_eventsHooked) return;
            _eventsHooked = false;
            try
            {
                if (_initialized && VivoxService.Instance != null)
                {
                    VivoxService.Instance.ChannelLeft -= HandleChannelLeft;
                    VivoxService.Instance.LoggedOut -= HandleLoggedOut;
                    VivoxService.Instance.ConnectionRecovering -= HandleConnectionRecovering;
                    VivoxService.Instance.ConnectionRecovered -= HandleConnectionRecovered;
                    VivoxService.Instance.ConnectionFailedToRecover -= HandleConnectionFailedToRecover;
                }
            }
            catch { /* Vivox singleton may already be torn down on quit */ }
        }

        private void HandleChannelLeft(string channelName)
        {
            // Intentional leaves clear ActiveChannelName & IsConnected BEFORE LeaveChannelAsync.
            if (IsConnected && string.Equals(channelName, ActiveChannelName, StringComparison.Ordinal))
            {
                IsConnected = false;
                ActiveChannelName = string.Empty;
                ClearSlotVoiceStates();
                _voiceFilter.Reset();
                LastDisconnectReason = $"Unexpected ChannelLeft ({channelName})";
                LogOfflineDiagnostic();
            }
        }

        private void HandleLoggedOut()
        {
            IsConnected = false;
            IsRecovering = false;
            ActiveChannelName = string.Empty;
            ClearSlotVoiceStates();
            _voiceFilter.Reset();
            LastDisconnectReason = "LoggedOut";
            LogOfflineDiagnostic();
        }

        private void HandleConnectionRecovering()
        {
            IsRecovering = true;
            LastDisconnectReason = "ConnectionRecovering";
            LogOfflineDiagnostic();
        }

        private void HandleConnectionRecovered()
        {
            IsRecovering = false;
            LastDisconnectReason = string.Empty;
        }

        private void HandleConnectionFailedToRecover()
        {
            IsRecovering = false;
            IsConnected = false;
            ActiveChannelName = string.Empty;
            ClearSlotVoiceStates();
            _voiceFilter.Reset();
            _retryBlockedUntil = Time.unscaledTime + 10f;
            LastDisconnectReason = "ConnectionFailedToRecover";
            LogOfflineDiagnostic();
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
        public bool CanAttemptConnect => !IsConnected && !_isConnecting && !IsRecovering && Time.unscaledTime >= _retryBlockedUntil;

        public async Task<bool> JoinRoomVoiceAsync(string sessionId, byte slotIndex)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                LastDisconnectReason = "Missing sessionId";
                LogOfflineDiagnostic();
                return false;
            }
            if (IsConnected || _isConnecting) return IsConnected;
            if (Time.unscaledTime < _retryBlockedUntil) return false;
            if (UnlistedSessionManager.Instance == null || !UnlistedSessionManager.Instance.IsSignedIn)
            {
                LastDisconnectReason = "UGS not signed in";
                _retryBlockedUntil = Time.unscaledTime + 4f;
                LogOfflineDiagnostic();
                return false;
            }

            _isConnecting = true;
            RequestMicrophonePermissionIfNeeded();

            try
            {
                if (!_initialized)
                {
                    await VivoxService.Instance.InitializeAsync();
                    _initialized = true;
                    HookVivoxEvents();
                }
                else if (!_eventsHooked)
                {
                    HookVivoxEvents();
                }

                if (!VivoxService.Instance.IsLoggedIn)
                {
                    LoginOptions loginOpts = new LoginOptions
                    {
                        DisplayName = $"UNIT_{slotIndex:00}",
                        ParticipantUpdateFrequency = ParticipantPropertyUpdateFrequency.TenPerSecond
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
                IsRecovering = false;
                LastDisconnectReason = string.Empty;

                RefreshPermissionStatus();
                SyncInputDeviceMuteState();
                Debug.Log($"[T-109][Vivox] Joined 3D channel={channel} | micGranted={MicPermissionGranted}");
                return true;
            }
            catch (Exception ex)
            {
                // 12s backoff prevents spamming Vivox if a phone is offline or mic blocked
                _retryBlockedUntil = Time.unscaledTime + 12f;
                IsConnected = false;
                LastDisconnectReason = ex.Message;
                LogOfflineDiagnostic();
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
                if (RequestMicrophonePermissionIfNeeded())
                    SyncInputDeviceMuteState();
                return;
            }
            ApplyMicMute(!IsMicMuted);
        }

        public void ApplyMicMute(bool muted)
        {
            IsMicMuted = muted;
            SyncInputDeviceMuteState();
        }

        private void SyncInputDeviceMuteState()
        {
            bool effectiveMute = !MicPermissionGranted || IsMicMuted;
            try
            {
                if (_initialized && VivoxService.Instance.IsLoggedIn)
                {
                    if (effectiveMute) VivoxService.Instance.MuteInputDevice();
                    else VivoxService.Instance.UnmuteInputDevice();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[T-109][Vivox] Mute sync warning: {ex.Message}");
            }
        }

        public async Task LeaveChannelOnlyAsync()
        {
            _retryBlockedUntil = 0f;
            string ch = ActiveChannelName;
            bool wasConnected = IsConnected;
            ActiveChannelName = string.Empty;
            IsConnected = false;
            IsRecovering = false;
            ClearSlotVoiceStates();
            _voiceFilter.Reset();
            if (!wasConnected || string.IsNullOrEmpty(ch)) return;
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
            float dt = Time.deltaTime;
            if (!MicPermissionGranted)
            {
                _permPollTimer += Time.unscaledDeltaTime;
                if (_permPollTimer >= 1.0f)
                {
                    _permPollTimer = 0f;
                    CheckPermissionTransitionAndSync();
                }
            }

            if (!IsConnected || string.IsNullOrEmpty(ActiveChannelName))
                return;

            PollParticipantsVoiceState(dt);

            if (_localCamTf == null)
                return;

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

        private void PollParticipantsVoiceState(float dt)
        {
            ClearSlotVoiceStates();
            if (!_initialized || !VivoxService.Instance.ActiveChannels.TryGetValue(ActiveChannelName, out ReadOnlyCollection<VivoxParticipant> participants))
            {
                _voiceFilter.Sample(0f, false, dt, out _);
                return;
            }

            bool foundSelf = false;
            for (int i = 0; i < participants.Count; i++)
            {
                VivoxParticipant p = participants[i];
                if (p == null) continue;

                bool speaking = !p.IsMuted && (p.SpeechDetected || p.AudioEnergy >= 0.16);
                if (p.IsSelf)
                {
                    speaking = speaking && MicPermissionGranted && !IsMicMuted;
                    foundSelf = true;

                    float rawEnergy = (!MicPermissionGranted || IsMicMuted || p.IsMuted)
                        ? 0f
                        : ((p.SpeechDetected || p.AudioEnergy >= 0.26) ? Mathf.Clamp01((float)p.AudioEnergy) : 0f);

                    if (_voiceFilter.Sample(rawEnergy, false, dt, out float reportLevel01) &&
                        reportLevel01 > VoiceNoiseMapper.WhisperCutoffLevel01)
                    {
                        OnLocalVoiceNoiseSample?.Invoke(reportLevel01);
                    }
                }

                if (TryParseSlotFromDisplayName(p.DisplayName, out byte slot) && slot >= 1 && slot < _slotSpeaking.Length)
                {
                    _slotSpeaking[slot] = speaking;
                    _slotEnergy01[slot] = speaking ? Mathf.Clamp01((float)p.AudioEnergy) : 0f;
                }
            }

            if (!foundSelf)
            {
                _voiceFilter.Sample(0f, false, dt, out _);
            }
        }

        private static bool TryParseSlotFromDisplayName(string displayName, out byte slot)
        {
            slot = 0;
            if (string.IsNullOrEmpty(displayName) || displayName.Length < 2) return false;
            char c0 = displayName[displayName.Length - 2];
            char c1 = displayName[displayName.Length - 1];
            if (c0 < '0' || c0 > '9' || c1 < '0' || c1 > '9') return false;
            int val = (c0 - '0') * 10 + (c1 - '0');
            if (val < 1 || val > UnlistedUgsConfig.MaxSquadPlayers) return false;
            slot = (byte)val;
            return true;
        }

        private void UpdateParticipantWallOcclusion()
        {
            if (!VivoxService.Instance.ActiveChannels.TryGetValue(ActiveChannelName, out ReadOnlyCollection<VivoxParticipant> participants))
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
            if (!TryParseSlotFromDisplayName(displayName, out byte targetSlot)) return 0;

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
