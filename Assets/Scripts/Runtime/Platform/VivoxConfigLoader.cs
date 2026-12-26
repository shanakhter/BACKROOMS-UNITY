using System;
using UnityEngine;

namespace Backrooms.Runtime.Platform
{
    [Serializable]
    public sealed class VivoxRuntimeConfig
    {
        public string Server = string.Empty;
        public string Domain = string.Empty;
        public string Issuer = string.Empty;

        public bool IsValid =>
            !string.IsNullOrWhiteSpace(Server) &&
            !string.IsNullOrWhiteSpace(Domain) &&
            !string.IsNullOrWhiteSpace(Issuer);
    }

    public static class VivoxConfigLoader
    {
        private const string ResourceName = "VivoxRuntimeConfig";

        public static bool TryLoad(out VivoxRuntimeConfig config)
        {
            config = new VivoxRuntimeConfig();
            TextAsset asset = Resources.Load<TextAsset>(ResourceName);
            if (asset == null || string.IsNullOrWhiteSpace(asset.text))
            {
                return false;
            }

            try
            {
                VivoxRuntimeConfig parsed = JsonUtility.FromJson<VivoxRuntimeConfig>(asset.text);
                if (parsed != null && parsed.IsValid)
                {
                    config = parsed;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Backrooms: Unlisted] Failed to parse VivoxRuntimeConfig: {ex.Message}");
            }

            return false;
        }
    }
}
