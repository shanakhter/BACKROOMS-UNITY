using System;
using Unity.Collections;
using Unity.Netcode;

namespace Backrooms.Unlisted.Multiplayer
{
    public enum UnlistedMultiplayerMode : byte
    {
        Separated = 0,
        Mimic = 1,
        Blackout = 2
    }

    public enum MatchPhase : byte
    {
        Lobby = 0,
        LoadingWorld = 1,
        InMatch = 2,
        ExitCountdown = 3,
        VcrStopSummary = 4
    }

    public struct PlayerRosterEntry : INetworkSerializable, IEquatable<PlayerRosterEntry>
    {
        public ulong ClientId;
        public byte SlotIndex; // 1..6 (rendered diegetically as 01..06)
        public FixedString32Bytes Callsign;
        public bool IsHost;
        public bool IsReady;
        public bool IsAlive;
        public bool IsEscaped;
        public bool MicGranted;
        public byte MicStatus; // 0=NoMic, 1=Linking, 2=Muted, 3=Live (MicStatusResolver.MicUiState)
        public bool WorldLoaded;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref ClientId);
            serializer.SerializeValue(ref SlotIndex);
            serializer.SerializeValue(ref Callsign);
            serializer.SerializeValue(ref IsHost);
            serializer.SerializeValue(ref IsReady);
            serializer.SerializeValue(ref IsAlive);
            serializer.SerializeValue(ref IsEscaped);
            serializer.SerializeValue(ref MicGranted);
            serializer.SerializeValue(ref MicStatus);
            serializer.SerializeValue(ref WorldLoaded);
        }

        public bool Equals(PlayerRosterEntry other)
        {
            return ClientId == other.ClientId &&
                   SlotIndex == other.SlotIndex &&
                   Callsign.Equals(other.Callsign) &&
                   IsHost == other.IsHost &&
                   IsReady == other.IsReady &&
                   IsAlive == other.IsAlive &&
                   IsEscaped == other.IsEscaped &&
                   MicGranted == other.MicGranted &&
                   MicStatus == other.MicStatus &&
                   WorldLoaded == other.WorldLoaded;
        }
    }

    public static class UnlistedUgsConfig
    {
        // Locked public non-secret UGS Production identifiers (ZERO token keys!)
        public const string ProjectId = "6dae8c5d-6312-4bab-bb0b-031794a0ab1d";
        public const string EnvironmentName = "production";
        public const string EnvironmentId = "f9c5929c-5047-4c25-beb8-ab17a73965de";
        public const string VivoxServer = "https://unity.vivox.com/appconfig/24761-backr-85192";
        public const string VivoxDomain = "mtu1xp.vivox.com";
        public const string VivoxIssuer = "24761-backr-85192";
        public const int MaxSquadPlayers = 6;
        public const int MinSquadPlayers = 2;
        public const float ExitHoldSeconds = 5.0f;
        public const float WorldReadyTimeoutSeconds = 5.0f;
    }
}
