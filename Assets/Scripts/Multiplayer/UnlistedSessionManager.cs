using System;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Core.Environments;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace Backrooms.Unlisted.Multiplayer
{
    /// <summary>
    /// UGS Production Auth + Unified Sessions (Relay-backed, 2-6P private room codes).
    /// - ZERO hardcoded secrets or Vivox token keys.
    /// - Offline-safe: single-player modes work with zero internet and zero unhandled exceptions.
    /// - Clean host-disconnect / error code translation into crisp 1998 Hi8 strings.
    /// </summary>
    public sealed class UnlistedSessionManager : MonoBehaviour
    {
        public static UnlistedSessionManager Instance { get; private set; }

        public ISession ActiveSession { get; private set; }
        public bool IsSignedIn => UnityServices.State == ServicesInitializationState.Initialized &&
                                  AuthenticationService.Instance.IsSignedIn;
        public string LocalPlayerId => IsSignedIn ? AuthenticationService.Instance.PlayerId : string.Empty;
        public bool IsInSession => ActiveSession != null;
        public bool IsHost => ActiveSession != null && ActiveSession.IsHost;
        public string JoinCode { get; private set; } = string.Empty;
        public string SessionId { get; private set; } = string.Empty;
        public string StatusMessage { get; private set; } = "OFFLINE";
        public string LastError { get; private set; } = string.Empty;
        public bool IsBusy { get; private set; }
        public UnlistedMultiplayerMode PendingMode { get; set; } = UnlistedMultiplayerMode.Separated;

        public event Action<string> OnStatusChanged;
        public event Action<string> OnDisconnectedNotice;

        private bool _isQuitting;
        private bool _suppressDisconnectNotice;
        private Task<bool> _signInTask;
        private readonly StringBuilder _sanitizeSb = new StringBuilder(16);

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

        private void Start()
        {
            if (NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientDisconnectCallback += HandleNetworkDisconnect;
            }
            // Pre-warm UGS anonymous auth silently at boot (zero mic prompt, offline-safe -> near-instant lobby!)
            if (Application.internetReachability != NetworkReachability.NotReachable)
            {
                _ = EnsureSignedInAsync();
            }
        }

        private void OnDestroy()
        {
            if (NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientDisconnectCallback -= HandleNetworkDisconnect;
            }
            if (Instance == this) Instance = null;
        }

        private void OnApplicationQuit()
        {
            _isQuitting = true;
            _ = LeaveSessionSafeAsync();
        }

        public Task<bool> EnsureSignedInAsync()
        {
            if (IsSignedIn)
            {
                LastError = string.Empty;
                return Task.FromResult(true);
            }
            if (_signInTask != null)
                return _signInTask;

            _signInTask = EnsureSignedInInternalAsync();
            return _signInTask;
        }

        private async Task<bool> EnsureSignedInInternalAsync()
        {
            LastError = string.Empty;

            if (Application.internetReachability == NetworkReachability.NotReachable)
            {
                SetStatus("OFFLINE");
                LastError = "ERR: NO SIGNAL DETECTED";
                _signInTask = null;
                return false;
            }

            try
            {
                SetStatus("LINKING UGS...");
                if (UnityServices.State != ServicesInitializationState.Initialized)
                {
                    InitializationOptions initOpts = new InitializationOptions()
                        .SetEnvironmentName(UnlistedUgsConfig.EnvironmentName);
                    await UnityServices.InitializeAsync(initOpts);
                }

                if (!AuthenticationService.Instance.IsSignedIn)
                {
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                }

                SetStatus("READY");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[T-109][Session] UGS Sign-In unavailable (offline fallback active): {ex.Message}");
                SetStatus("OFFLINE");
                LastError = "ERR: SIGNAL LOST";
                return false;
            }
            finally
            {
                _signInTask = null;
            }
        }

        public async Task<bool> CreateRoomAsync(UnlistedMultiplayerMode mode, int maxPlayers = UnlistedUgsConfig.MaxSquadPlayers)
        {
            if (IsBusy) return false;
            IsBusy = true;
            LastError = string.Empty;
            PendingMode = mode;

            try
            {
                if (!await EnsureSignedInAsync()) return false;

                if (ActiveSession != null || (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening))
                    await LeaveSessionSafeAsync();
                SetStatus("ALLOCATING TAPE...");

                int clampedMax = Mathf.Clamp(maxPlayers, UnlistedUgsConfig.MinSquadPlayers, UnlistedUgsConfig.MaxSquadPlayers);
                SessionOptions opts = new SessionOptions
                {
                    MaxPlayers = clampedMax,
                    IsPrivate = true,
                    IsLocked = false
                }.WithRelayNetwork();

                ActiveSession = await MultiplayerService.Instance.CreateSessionAsync(opts);
                JoinCode = NormalizeCode(ActiveSession.Code);
                SessionId = ActiveSession.Id ?? Guid.NewGuid().ToString("N");

                if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsListening)
                {
                    NetworkManager.Singleton.StartHost();
                }

                SetStatus("CODE: " + JoinCode);
                Debug.Log($"[T-109][Session] Created {mode} room | code={JoinCode} | max={clampedMax} | env={UnlistedUgsConfig.EnvironmentName}");
                return true;
            }
            catch (Exception ex)
            {
                LastError = MapSessionError(ex);
                SetStatus("IDLE");
                Debug.LogWarning($"[T-109][Session] CreateRoomAsync failed: {ex.Message}");
                await LeaveSessionSafeAsync();
                return false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task<bool> JoinRoomByCodeAsync(string rawCode)
        {
            if (IsBusy) return false;
            string code = NormalizeCode(rawCode);
            if (code.Length != 6)
            {
                LastError = "ERR: ENTER 6-CHAR TAPE CODE";
                return false;
            }

            IsBusy = true;
            LastError = string.Empty;

            try
            {
                if (!await EnsureSignedInAsync()) return false;

                if (ActiveSession != null || (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening))
                    await LeaveSessionSafeAsync();
                SetStatus("TUNING " + code + "...");

                ActiveSession = await MultiplayerService.Instance.JoinSessionByCodeAsync(code);
                JoinCode = code;
                SessionId = ActiveSession.Id ?? code;

                if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsListening)
                {
                    NetworkManager.Singleton.StartClient();
                }

                SetStatus("LINKED: " + JoinCode);
                Debug.Log($"[T-109][Session] Joined session code={JoinCode}");
                return true;
            }
            catch (Exception ex)
            {
                LastError = MapSessionError(ex);
                SetStatus("IDLE");
                Debug.LogWarning($"[T-109][Session] JoinRoomByCodeAsync failed: {ex.Message}");
                await LeaveSessionSafeAsync();
                return false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task LeaveSessionSafeAsync()
        {
            _suppressDisconnectNotice = true;
            try
            {
                try
                {
                    if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                    {
                        NetworkManager.Singleton.Shutdown();
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[T-109][Session] NGO Shutdown warning: {ex.Message}");
                }

                ISession old = ActiveSession;
                ActiveSession = null;
                JoinCode = string.Empty;
                SessionId = string.Empty;

                if (old != null)
                {
                    try
                    {
                        await old.LeaveAsync();
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[T-109][Session] Session leave warning: {ex.Message}");
                    }
                }

                if (!_isQuitting) SetStatus("IDLE");
            }
            finally
            {
                _suppressDisconnectNotice = false;
            }
        }

        public string NormalizeCode(string raw)
        {
            _sanitizeSb.Length = 0;
            if (!string.IsNullOrEmpty(raw))
            {
                for (int i = 0; i < raw.Length && _sanitizeSb.Length < 6; i++)
                {
                    char c = char.ToUpperInvariant(raw[i]);
                    if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                        _sanitizeSb.Append(c);
                }
            }
            return _sanitizeSb.ToString();
        }

        private void HandleNetworkDisconnect(ulong clientId)
        {
            if (_isQuitting || _suppressDisconnectNotice || NetworkManager.Singleton == null) return;
            // If local client dropped or host left mid-match, trigger clean Hi8 abort notice
            if (!NetworkManager.Singleton.IsServer && clientId == NetworkManager.Singleton.LocalClientId)
            {
                OnDisconnectedNotice?.Invoke("SIGNAL LOST — HOST DISCONNECTED");
            }
            else if (!NetworkManager.Singleton.IsServer && clientId == NetworkManager.ServerClientId)
            {
                OnDisconnectedNotice?.Invoke("SIGNAL LOST — HOST DISCONNECTED");
            }
        }

        private void SetStatus(string msg)
        {
            StatusMessage = msg;
            OnStatusChanged?.Invoke(msg);
        }

        private static string MapSessionError(Exception ex)
        {
            string m = ex.Message != null ? ex.Message.ToLowerInvariant() : string.Empty;
            if (m.Contains("not found") || m.Contains("invalid") || m.Contains("404"))
                return "ERR: TAPE CODE NOT FOUND";
            if (m.Contains("full") || m.Contains("max"))
                return "ERR: SQUAD FULL";
            if (m.Contains("timeout") || m.Contains("network") || m.Contains("offline"))
                return "ERR: SIGNAL LOST";
            return "ERR: LINK FAILED";
        }
    }
}
