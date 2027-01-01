using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Backrooms.Unlisted.Multiplayer
{
    /// <summary>
    /// Host-authoritative Match State Machine replicated via NGO 2.x:
    /// - Replicates 4-byte MapSeed, ActiveMode, MatchPhase, BlackoutWave, ExitCountdownRemaining,
    ///   and 6-slot PlayerRosterEntry list.
    /// - Runs world-ready handshake (12s fallback timeout), BLACKOUT Wave 1..5 clock,
    ///   and the 5.0-second Leave-Behind Exit countdown (ESCAPED vs MISSING).
    /// </summary>
    public sealed class UnlistedMatchNetworkState : NetworkBehaviour
    {
        public static UnlistedMatchNetworkState Instance { get; private set; }

        public NetworkVariable<int> MapSeed = new NetworkVariable<int>(1337, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<byte> ActiveMode = new NetworkVariable<byte>((byte)UnlistedMultiplayerMode.Separated, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<byte> CurrentPhase = new NetworkVariable<byte>((byte)MatchPhase.Lobby, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<int> BlackoutWave = new NetworkVariable<int>(1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<float> ExitCountdownRemaining = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // Live Host -> Client monster replication (zero extra prefab / zero spawn race!)
        public NetworkVariable<bool> EntityActive = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<Vector3> EntityPosition = new NetworkVariable<Vector3>(Vector3.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<float> EntityYaw = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<float> EntitySpeed = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public NetworkVariable<bool> EntityChasing = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public NetworkList<PlayerRosterEntry> Roster;

        public event Action<int, UnlistedMultiplayerMode> OnLoadWorldRequested;
        public event Action OnMatchStarted;
        public event Action<int> OnBlackoutWaveChanged;
        public event Action OnMatchSummaryReady;
        public event Action<Vector3, byte[], float> OnMimicLureClientReceived;
        public event Action<ulong, float> OnClientVoiceNoiseReported;

        private float _worldWaitTimer;
        private float _blackoutClock;
        private float _exitTimer;
        private float _slotSyncTimer;
        private bool _exitActive;

        private void Awake()
        {
            Roster = new NetworkList<PlayerRosterEntry>();
            Instance = this;
        }

        public override void OnNetworkSpawn()
        {
            Instance = this;
            CurrentPhase.OnValueChanged += HandlePhaseChanged;
            BlackoutWave.OnValueChanged += HandleWaveChanged;

            if (IsServer)
            {
                NetworkManager.Singleton.OnClientConnectedCallback += ServerAddClient;
                NetworkManager.Singleton.OnClientDisconnectCallback += ServerRemoveClient;
                foreach (ulong cid in NetworkManager.Singleton.ConnectedClientsIds)
                    ServerAddClient(cid);
            }
        }

        public override void OnNetworkDespawn()
        {
            CurrentPhase.OnValueChanged -= HandlePhaseChanged;
            BlackoutWave.OnValueChanged -= HandleWaveChanged;
            if (IsServer && NetworkManager.Singleton != null)
            {
                NetworkManager.Singleton.OnClientConnectedCallback -= ServerAddClient;
                NetworkManager.Singleton.OnClientDisconnectCallback -= ServerRemoveClient;
            }
            if (Instance == this) Instance = null;
        }

        private void HandlePhaseChanged(byte oldVal, byte newVal)
        {
            MatchPhase p = (MatchPhase)newVal;
            if (p == MatchPhase.LoadingWorld)
                OnLoadWorldRequested?.Invoke(MapSeed.Value, (UnlistedMultiplayerMode)ActiveMode.Value);
            else if (p == MatchPhase.InMatch && (MatchPhase)oldVal == MatchPhase.LoadingWorld)
                OnMatchStarted?.Invoke();
            else if (p == MatchPhase.VcrStopSummary)
                OnMatchSummaryReady?.Invoke();
        }

        private void HandleWaveChanged(int oldVal, int newVal)
        {
            OnBlackoutWaveChanged?.Invoke(newVal);
        }

        private void ServerAddClient(ulong clientId)
        {
            for (int i = 0; i < Roster.Count; i++)
                if (Roster[i].ClientId == clientId) return;

            byte slot = FindNextFreeSlot();
            bool isHost = clientId == NetworkManager.ServerClientId;
            bool inLobby = (MatchPhase)CurrentPhase.Value == MatchPhase.Lobby;
            Roster.Add(new PlayerRosterEntry
            {
                ClientId = clientId,
                SlotIndex = slot,
                Callsign = new FixedString32Bytes($"UNIT {slot:00}"),
                IsHost = isHost,
                IsReady = isHost,
                IsAlive = inLobby,
                IsEscaped = false,
                MicGranted = false,
                MicStatus = 0,
                WorldLoaded = false
            });
            SyncRigSlotForClient(clientId, slot);
        }

        private void SyncRigSlotForClient(ulong clientId, byte slot)
        {
            if (!IsServer || NetworkManager.Singleton == null) return;
            if (NetworkManager.Singleton.ConnectedClients.TryGetValue(clientId, out NetworkClient nc) && nc.PlayerObject != null)
            {
                NetworkedHazmatRig rig = nc.PlayerObject.GetComponent<NetworkedHazmatRig>();
                if (rig != null && rig.NetSlotIndex.Value != slot)
                    rig.NetSlotIndex.Value = slot;
            }
        }

        private void ServerRemoveClient(ulong clientId)
        {
            for (int i = Roster.Count - 1; i >= 0; i--)
            {
                if (Roster[i].ClientId == clientId)
                    Roster.RemoveAt(i);
            }
            MatchPhase p = (MatchPhase)CurrentPhase.Value;
            if (p == MatchPhase.InMatch || p == MatchPhase.ExitCountdown)
            {
                int aliveCount = 0;
                for (int i = 0; i < Roster.Count; i++)
                    if (Roster[i].IsAlive && !Roster[i].IsEscaped) aliveCount++;
                if (aliveCount == 0 && Roster.Count > 0)
                    CurrentPhase.Value = (byte)MatchPhase.VcrStopSummary;
            }
        }

        private byte FindNextFreeSlot()
        {
            for (byte s = 1; s <= UnlistedUgsConfig.MaxSquadPlayers; s++)
            {
                bool used = false;
                for (int i = 0; i < Roster.Count; i++)
                    if (Roster[i].SlotIndex == s) { used = true; break; }
                if (!used) return s;
            }
            return 6;
        }

        public void ServerCycleMode()
        {
            if (!IsServer || (MatchPhase)CurrentPhase.Value != MatchPhase.Lobby) return;
            byte next = (byte)((ActiveMode.Value + 1) % 3);
            ActiveMode.Value = next;
        }

        public void ServerSetMode(UnlistedMultiplayerMode mode)
        {
            if (!IsServer || (MatchPhase)CurrentPhase.Value != MatchPhase.Lobby) return;
            ActiveMode.Value = (byte)mode;
        }

        public void ServerStartTape(int seed)
        {
            if (!IsServer) return;
            MapSeed.Value = seed;
            BlackoutWave.Value = 1;
            ExitCountdownRemaining.Value = 0f;
            _worldWaitTimer = 0f;
            _blackoutClock = 0f;
            _exitTimer = 0f;
            _exitActive = false;

            for (int i = 0; i < Roster.Count; i++)
            {
                PlayerRosterEntry e = Roster[i];
                e.IsAlive = true;
                e.IsEscaped = false;
                e.WorldLoaded = false;
                Roster[i] = e;
            }

            CurrentPhase.Value = (byte)MatchPhase.LoadingWorld;
        }

        public void ServerReturnToLobby()
        {
            if (!IsServer) return;
            _exitActive = false;
            ExitCountdownRemaining.Value = 0f;
            EntityActive.Value = false;
            CurrentPhase.Value = (byte)MatchPhase.Lobby;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void SetReadyStateServerRpc(bool ready, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            for (int i = 0; i < Roster.Count; i++)
            {
                if (Roster[i].ClientId == sender)
                {
                    PlayerRosterEntry e = Roster[i];
                    e.IsReady = ready;
                    Roster[i] = e;
                    break;
                }
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void SetMicGrantedServerRpc(bool granted, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            for (int i = 0; i < Roster.Count; i++)
            {
                if (Roster[i].ClientId == sender)
                {
                    PlayerRosterEntry e = Roster[i];
                    e.MicGranted = granted;
                    if (!granted)
                        e.MicStatus = 0;
                    else if (e.MicStatus == 0)
                        e.MicStatus = 2;
                    Roster[i] = e;
                    break;
                }
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void SetMicStatusServerRpc(byte status, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            byte clamped = (byte)Mathf.Clamp(status, 0, 3);
            for (int i = 0; i < Roster.Count; i++)
            {
                if (Roster[i].ClientId == sender)
                {
                    PlayerRosterEntry e = Roster[i];
                    e.MicStatus = clamped;
                    e.MicGranted = clamped != 0;
                    Roster[i] = e;
                    break;
                }
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void ReportVoiceNoiseServerRpc(float filteredLevel01, RpcParams rpcParams = default)
        {
            if (float.IsNaN(filteredLevel01) || float.IsInfinity(filteredLevel01)) return;
            OnClientVoiceNoiseReported?.Invoke(rpcParams.Receive.SenderClientId, Mathf.Clamp01(filteredLevel01));
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void ClientWorldReadyServerRpc(RpcParams rpcParams = default)
        {
            ServerMarkClientWorldLoaded(rpcParams.Receive.SenderClientId);
        }

        public void ServerMarkClientWorldLoaded(ulong sender)
        {
            if (!IsServer) return;
            for (int i = 0; i < Roster.Count; i++)
            {
                if (Roster[i].ClientId == sender)
                {
                    PlayerRosterEntry e = Roster[i];
                    if (!e.WorldLoaded)
                    {
                        e.WorldLoaded = true;
                        Roster[i] = e;
                    }
                    break;
                }
            }
            TryBeginMatchIfAllReady();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void NotifyPlayerEnteredExitServerRpc(RpcParams rpcParams = default)
        {
            if (!IsServer) return;
            if (!IsClientAlive(rpcParams.Receive.SenderClientId)) return;
            MatchPhase p = (MatchPhase)CurrentPhase.Value;
            if (p != MatchPhase.InMatch && p != MatchPhase.ExitCountdown) return;

            if (!_exitActive)
            {
                _exitActive = true;
                _exitTimer = UnlistedUgsConfig.ExitHoldSeconds;
                ExitCountdownRemaining.Value = _exitTimer;
                CurrentPhase.Value = (byte)MatchPhase.ExitCountdown;
            }
        }

        public void ServerMarkPlayerDown(ulong clientId)
        {
            if (!IsServer) return;
            int aliveCount = 0;
            for (int i = 0; i < Roster.Count; i++)
            {
                PlayerRosterEntry e = Roster[i];
                if (e.ClientId == clientId)
                {
                    e.IsAlive = false;
                    Roster[i] = e;
                }
                if (e.IsAlive && !e.IsEscaped) aliveCount++;
            }
            if (aliveCount == 0 && (MatchPhase)CurrentPhase.Value != MatchPhase.VcrStopSummary)
            {
                CurrentPhase.Value = (byte)MatchPhase.VcrStopSummary;
            }
        }

        public void ServerEvaluateExitZoneAndFinish(Vector3 exitWorldPos, float exitRadius)
        {
            if (!IsServer) return;
            float rSq = exitRadius * exitRadius;
            for (int i = 0; i < Roster.Count; i++)
            {
                PlayerRosterEntry e = Roster[i];
                if (!e.IsAlive) { e.IsEscaped = false; Roster[i] = e; continue; }

                if (NetworkManager.Singleton.ConnectedClients.TryGetValue(e.ClientId, out NetworkClient nc) && nc.PlayerObject != null)
                {
                    NetworkedHazmatRig rig = nc.PlayerObject.GetComponent<NetworkedHazmatRig>();
                    Vector3 p = rig != null ? rig.NetPosition.Value : nc.PlayerObject.transform.position;
                    float dSq = (p - exitWorldPos).sqrMagnitude;
                    e.IsEscaped = dSq <= rSq;
                }
                Roster[i] = e;
            }
            _exitActive = false;
            ExitCountdownRemaining.Value = 0f;
            CurrentPhase.Value = (byte)MatchPhase.VcrStopSummary;
            EntityActive.Value = false;
        }

        [Rpc(SendTo.ClientsAndHost)]
        public void PlayMimicLureClientRpc(Vector3 worldPos, byte[] ulawPayload, float pitchJitter)
        {
            OnMimicLureClientReceived?.Invoke(worldPos, ulawPayload, pitchJitter);
        }

        private void TryBeginMatchIfAllReady()
        {
            if ((MatchPhase)CurrentPhase.Value != MatchPhase.LoadingWorld) return;
            for (int i = 0; i < Roster.Count; i++)
            {
                if (!Roster[i].WorldLoaded) return;
            }
            CurrentPhase.Value = (byte)MatchPhase.InMatch;
        }

        private void Update()
        {
            if (!IsServer) return;
            _slotSyncTimer += Time.deltaTime;
            if (_slotSyncTimer >= 0.5f)
            {
                _slotSyncTimer = 0f;
                for (int i = 0; i < Roster.Count; i++)
                    SyncRigSlotForClient(Roster[i].ClientId, Roster[i].SlotIndex);
            }

            MatchPhase phase = (MatchPhase)CurrentPhase.Value;

            if (phase == MatchPhase.LoadingWorld)
            {
                _worldWaitTimer += Time.deltaTime;
                if (_worldWaitTimer >= UnlistedUgsConfig.WorldReadyTimeoutSeconds)
                    CurrentPhase.Value = (byte)MatchPhase.InMatch;
            }
            else if (phase == MatchPhase.InMatch || phase == MatchPhase.ExitCountdown)
            {
                if ((UnlistedMultiplayerMode)ActiveMode.Value == UnlistedMultiplayerMode.Blackout && BlackoutWave.Value < 5)
                {
                    _blackoutClock += Time.deltaTime;
                    if (_blackoutClock >= 28f)
                    {
                        _blackoutClock = 0f;
                        BlackoutWave.Value = Mathf.Min(5, BlackoutWave.Value + 1);
                    }
                }

                if (_exitActive)
                {
                    _exitTimer = Mathf.Max(0f, _exitTimer - Time.deltaTime);
                    ExitCountdownRemaining.Value = _exitTimer;
                }
            }
        }

        public bool GetLocalSlot(out byte slotIndex)
        {
            slotIndex = 1;
            if (NetworkManager.Singleton == null) return false;
            ulong myId = NetworkManager.Singleton.LocalClientId;
            for (int i = 0; i < Roster.Count; i++)
            {
                if (Roster[i].ClientId == myId)
                {
                    slotIndex = Roster[i].SlotIndex;
                    return true;
                }
            }
            return false;
        }

        public bool IsLocalPlayerAlive(out bool found)
        {
            found = false;
            if (NetworkManager.Singleton == null || Roster == null) return true;
            ulong myId = NetworkManager.Singleton.LocalClientId;
            for (int i = 0; i < Roster.Count; i++)
            {
                if (Roster[i].ClientId == myId)
                {
                    found = true;
                    return Roster[i].IsAlive;
                }
            }
            return true;
        }

        public bool IsClientAlive(ulong clientId)
        {
            if (Roster == null) return true;
            for (int i = 0; i < Roster.Count; i++)
                if (Roster[i].ClientId == clientId)
                    return Roster[i].IsAlive && !Roster[i].IsEscaped;
            return true;
        }

        public void GetSummaryCounts(out int escaped, out int missing, out int total)
        {
            escaped = 0;
            missing = 0;
            total = Roster != null ? Roster.Count : 0;
            if (Roster == null) return;
            for (int i = 0; i < Roster.Count; i++)
            {
                if (Roster[i].IsEscaped) escaped++;
                else missing++;
            }
        }
    }
}
