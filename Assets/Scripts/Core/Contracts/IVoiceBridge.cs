using System;

namespace Backrooms.Core.Contracts
{
    public enum VoiceChannelMode : byte
    {
        Disabled = 0,
        ListenOnly = 1,
        Proximity3D = 2,
        WalkieTalkie2D = 3
    }

    public interface IVoiceBridge
    {
        VoiceChannelMode CurrentMode { get; }
        bool IsMicrophoneMuted { get; set; }
        float LocalVoiceEnergy01 { get; }

        event Action<string> OnVoiceStatusChanged;

        void InitializeForRoom(string joinCode, bool microphonePermitted);
        void UpdateListenerPose(UnityEngine.Vector3 worldPos, UnityEngine.Vector3 forward, UnityEngine.Vector3 up);
        void SetRadioTransmitting(bool transmitting);
        void LeaveAllChannels();
    }
}
