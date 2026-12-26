using System;
using UnityEngine;
using Backrooms.Core.Config;
using Backrooms.Core.Contracts;

namespace Backrooms.Core.Systems
{
    public sealed class OfflineSessionBridge : IGameSessionBridge
    {
        public SessionConnectionState State { get; private set; } = SessionConnectionState.Offline;
        public bool IsAuthoritative => true;
        public int LocalPlayerSlot => 0;
        public int ActivePlayerCount => 1;
        public string CurrentJoinCode => string.Empty;

        public event Action<RunConfig> OnRunConfigSynced;
        public event Action<int, byte> OnWorldPropStateChanged;
        public event Action<string> OnSessionError;

        public void StartOfflineSession(RunConfig config)
        {
            if (config == null)
            {
                OnSessionError?.Invoke("RunConfig cannot be null.");
                return;
            }

            State = SessionConnectionState.Offline;
            OnRunConfigSynced?.Invoke(config);
        }

        public void RequestPropStateChange(int propId, byte newState)
        {
            OnWorldPropStateChanged?.Invoke(propId, newState);
        }

        public void ReportLocalAcousticLevel(float normalizedLevel01) { }

        public void Shutdown()
        {
            State = SessionConnectionState.Offline;
        }
    }

    public sealed class OfflineVoiceBridge : IVoiceBridge
    {
        public VoiceChannelMode CurrentMode => VoiceChannelMode.Disabled;
        public bool IsMicrophoneMuted { get; set; } = true;
        public float LocalVoiceEnergy01 => 0f;

        public event Action<string> OnVoiceStatusChanged;

        public void InitializeForRoom(string joinCode, bool microphonePermitted)
        {
            OnVoiceStatusChanged?.Invoke("Offline mode: Voice chat disabled.");
        }

        public void UpdateListenerPose(Vector3 worldPos, Vector3 forward, Vector3 up) { }
        public void SetRadioTransmitting(bool transmitting) { }
        public void LeaveAllChannels() { }
    }
}
