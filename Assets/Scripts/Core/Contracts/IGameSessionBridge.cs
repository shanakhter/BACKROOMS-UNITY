using System;
using Backrooms.Core.Config;

namespace Backrooms.Core.Contracts
{
    public enum SessionConnectionState : byte
    {
        Offline = 0,
        Connecting = 1,
        ConnectedAsHost = 2,
        ConnectedAsClient = 3,
        Disconnected = 4
    }

    public interface IGameSessionBridge
    {
        SessionConnectionState State { get; }
        bool IsAuthoritative { get; }
        int LocalPlayerSlot { get; }
        int ActivePlayerCount { get; }
        string CurrentJoinCode { get; }

        event Action<RunConfig> OnRunConfigSynced;
        event Action<int, byte> OnWorldPropStateChanged;
        event Action<string> OnSessionError;

        void StartOfflineSession(RunConfig config);
        void RequestPropStateChange(int propId, byte newState);
        void ReportLocalAcousticLevel(float normalizedLevel01);
        void Shutdown();
    }
}
