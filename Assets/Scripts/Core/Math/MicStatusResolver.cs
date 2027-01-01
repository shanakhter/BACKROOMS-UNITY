namespace Backrooms.Core.Math
{
    public enum MicUiState
    {
        NoMic = 0,
        Linking = 1,
        Muted = 2,
        Live = 3
    }

    public static class MicStatusResolver
    {
        public static MicUiState Resolve(
            bool hasMicPermission,
            bool isMuted,
            bool isConnected,
            bool isConnectingOrRecovering)
        {
            if (!hasMicPermission)
            {
                return MicUiState.NoMic;
            }

            if (!isConnected)
            {
                return isConnectingOrRecovering ? MicUiState.Linking : MicUiState.NoMic;
            }

            if (isMuted)
            {
                return MicUiState.Muted;
            }

            return MicUiState.Live;
        }

        public static string ToDisplayLabel(MicUiState state)
        {
            switch (state)
            {
                case MicUiState.Live:
                    return "MIC ● LIVE";
                case MicUiState.Muted:
                    return "MIC MUTED";
                case MicUiState.Linking:
                    return "MIC LINKING...";
                case MicUiState.NoMic:
                default:
                    return "NO MIC";
            }
        }
    }
}
