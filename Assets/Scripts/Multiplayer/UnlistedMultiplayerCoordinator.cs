using System;
using System.Collections.Generic;
using Backrooms.Core.Math;
using Unity.Netcode;
using UnityEngine;
using Backrooms.Runtime.AI;
using Backrooms.Runtime.Level0;
using Backrooms.Runtime.World.A24;

namespace Backrooms.Unlisted.Multiplayer
{
    /// <summary>
    /// Thin bridge wiring Phase 5 Multiplayer (Session, MatchState, Vivox, MimicVoiceBuffer,
    /// NetworkedHazmatRig, zero-UGUI Hi8 Lobby UI) into our live T-109d A24 Engine without
    /// breaking offline single-player (EXPLORE, ENDLESS, solo BLACKOUT).
    /// </summary>
    public sealed class UnlistedMultiplayerCoordinator : MonoBehaviour
    {
        public UnlistedSessionManager sessionManager;
        public UnlistedVivoxProximity vivox;
        public MimicVoiceBuffer mimicBuffer;
        public UnlistedMatchNetworkState matchStatePrefab;

        public UnlistedMultiplayerUI Ui { get; private set; }
        public bool IsCoopMatchActive { get; private set; }
        public bool IsLocalPlayerDown { get; private set; }

        private BackroomsLevel0Controller _ctrl;
        private A24WorldGenerator _worldGen;
        private UnlistedHorrorDirector _director;
        private UnlistedMatchNetworkState _activeMatchState;
        private bool _initialized;
        private bool _localReady;
        private bool _syncedReadyState;
        private byte _syncedMicStatus;
        private bool _hasSyncedMic;
        private bool _worldReadySent;
        private bool _ctrlMsgRegistered;
        private float _exitEvaluateArmed;
        private float _exitRpcCooldown;
        private MatchPhase _lastObservedPhase = MatchPhase.Lobby;
        private int _lastLoadedSeed;
        private readonly List<Transform> _aliveSquadScratch = new List<Transform>(6);
        private readonly List<bool> _aliveTorchScratch = new List<bool>(6);
        private readonly List<bool> _aliveCrouchScratch = new List<bool>(6);
        private readonly List<Vector3> _aliveAimOriginScratch = new List<Vector3>(6);
        private readonly List<Vector3> _aliveAimForwardScratch = new List<Vector3>(6);
        private readonly List<SpectatorCandidate> _spectateRosterScratch = new List<SpectatorCandidate>(6);
        private readonly List<SpectatorCandidate> _spectatableSlots = new List<SpectatorCandidate>(6);
        private readonly Dictionary<ulong, float> _voiceNoiseCooldownByClient = new Dictionary<ulong, float>(6);
        private ulong _spectatedClientId;
        private byte _spectatedSlot;
        private int _spectatedIndex = -1;
        private NetworkedHazmatRig _spectatedRig;
        private bool _spectatorModeEntered;
        private float _spectatorThreatSmoothed;
        private float _aiTargetSyncTimer;
        private float _entitySyncTimer;
        private float _entityHeartbeatTimer;
        private bool _lastSentEntityActive;
        private Vector3 _lastSentEntityPos;
        private float _lastSentEntityYaw;
        private float _lastSentEntitySpeed;
        private bool _lastSentEntityChasing;
        private float _clientThreatSmoothed;
        private float _clientStingerCooldown;

        private bool MatchStateReady => _activeMatchState != null && _activeMatchState.IsSpawned;

        private const string CtrlMsgChannel = "Unlisted_MatchCtrl";

        private void Start()
        {
            TryAutoBind();
        }

        private void TryAutoBind()
        {
            if (_initialized) return;
            _ctrl = FindFirstObjectByType<BackroomsLevel0Controller>();
            if (_ctrl == null || _ctrl.LocalPlayerTransform == null || _ctrl.LocalCamera == null) return;

            _initialized = true;
            _worldGen = _ctrl.worldGenerator;
            _director = _ctrl.horrorDirector;

            if (sessionManager == null) sessionManager = FindFirstObjectByType<UnlistedSessionManager>() ?? gameObject.AddComponent<UnlistedSessionManager>();
            if (vivox == null) vivox = FindFirstObjectByType<UnlistedVivoxProximity>() ?? gameObject.AddComponent<UnlistedVivoxProximity>();
            if (mimicBuffer == null) mimicBuffer = FindFirstObjectByType<MimicVoiceBuffer>() ?? gameObject.AddComponent<MimicVoiceBuffer>();

            vivox.BindLocalCamera(_ctrl.LocalCameraTransform);
            vivox.OnLocalVoiceNoiseSample += HandleLocalVoiceNoiseSample;
            mimicBuffer.BindListener(_ctrl.LocalCameraTransform);
            sessionManager.OnDisconnectedNotice += HandleDisconnectAbort;

            Ui = new UnlistedMultiplayerUI();
            Ui.OnCloseToMainMenu += HandleCloseToMain;
            Ui.OnCreateLobbyRequested += HandleCreateLobby;
            Ui.OnJoinByCodeRequested += HandleJoinByCode;
            Ui.OnLeaveLobbyRequested += HandleLeaveLobby;
            Ui.OnToggleReadyRequested += HandleToggleReady;
            Ui.OnToggleMicRequested += HandleToggleMic;
            Ui.OnCycleModeRequested += HandleCycleMode;
            Ui.OnSelectModeRequested += HandleSelectMode;
            Ui.OnSpectatePrevRequested += HandleSpectatePrev;
            Ui.OnSpectateNextRequested += HandleSpectateNext;
            Ui.OnStartTapeRequested += HandleStartTape;
            Ui.OnPlayAgainRequested += HandlePlayAgain;

            _ctrl.OnOpenMultiplayerRequested += OpenMultiplayerHub;
            _ctrl.OnLeaveCoopRequested += HandleLeaveLobby;
            _ctrl.IsExternalOverlayActive = () => Ui != null && Ui.CurrentScreen != UnlistedMultiplayerUI.MpScreen.Closed;
            _ctrl.IsExternalInputBlocked = () => IsCoopMatchActive && IsLocalPlayerDown;
            _ctrl.IsExternalSpectatorActive = () => IsCoopMatchActive && IsLocalPlayerDown && _spectatorModeEntered;
            _ctrl.OnDrawExternalOverlay = () => Ui?.RenderOverlay(sessionManager, UnlistedMatchNetworkState.Instance, vivox);
            _ctrl.IsExternalCoopActive = () => IsCoopMatchActive;
            _ctrl.OnDrawExternalInMatchHud = (sc, safeL, safeT) => Ui?.RenderInMatchHudExtras(
                UnlistedMatchNetworkState.Instance,
                vivox,
                IsLocalPlayerDown,
                sc,
                safeL,
                safeT,
                _spectatedSlot,
                _spectatedIndex,
                _spectatableSlots.Count);

            if (_director != null && _director.primaryEntity != null)
            {
                _director.primaryEntity.OnMimicLureTriggered += HandleHostMimicLure;
                _director.primaryEntity.OnSquadPlayerCaught += HandleHostSquadPlayerCaught;
            }
        }

        private void OnDestroy()
        {
            if (_ctrl != null)
            {
                _ctrl.OnOpenMultiplayerRequested -= OpenMultiplayerHub;
                _ctrl.OnLeaveCoopRequested -= HandleLeaveLobby;
            }
            if (sessionManager != null) sessionManager.OnDisconnectedNotice -= HandleDisconnectAbort;
            if (vivox != null) vivox.OnLocalVoiceNoiseSample -= HandleLocalVoiceNoiseSample;
            if (_director != null && _director.primaryEntity != null)
            {
                _director.primaryEntity.OnMimicLureTriggered -= HandleHostMimicLure;
                _director.primaryEntity.OnSquadPlayerCaught -= HandleHostSquadPlayerCaught;
            }
            UnregisterCtrlMessaging();
            UnbindMatchStateEvents();
            mimicBuffer?.WipeAllBuffers();
        }

        public void OpenMultiplayerHub()
        {
            Ui.DisconnectNotice = string.Empty;
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.Hub;
            _ = sessionManager.EnsureSignedInAsync();
        }

        private void HandleCloseToMain()
        {
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.Closed;
        }

        private async void HandleCreateLobby(UnlistedMultiplayerMode mode)
        {
            bool ok = await sessionManager.CreateRoomAsync(mode, UnlistedUgsConfig.MaxSquadPlayers);
            if (!ok) return;

            RegisterCtrlMessaging();

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer && matchStatePrefab != null && UnlistedMatchNetworkState.Instance == null)
            {
                UnlistedMatchNetworkState ms = Instantiate(matchStatePrefab);
                ms.GetComponent<NetworkObject>().Spawn();
            }

            BindMatchStateIfReady();
            if (MatchStateReady) _activeMatchState.ServerSetMode(mode);
            _lastObservedPhase = MatchPhase.Lobby;
            _lastLoadedSeed = 0;
            _worldReadySent = false;
            _localReady = true;
            _syncedReadyState = true;
            _hasSyncedMic = false;
            Ui.LocalReady = true;

            // Open Lobby screen INSTANTLY (0 ms!) — Vivox connects silently in the background!
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.LobbyRoom;
            _ = ConnectVoiceInBackgroundAsync(GetBestLocalSlot(1));
        }

        private async void HandleJoinByCode(string code)
        {
            bool ok = await sessionManager.JoinRoomByCodeAsync(code);
            if (!ok) return;

            RegisterCtrlMessaging();
            _lastObservedPhase = MatchPhase.Lobby;
            _lastLoadedSeed = 0;
            _worldReadySent = false;
            _localReady = false;
            _syncedReadyState = false;
            _hasSyncedMic = false;
            Ui.LocalReady = false;
            // Open Lobby screen INSTANTLY (0 ms!) — never block UI waiting on Vivox or MatchState spawn!
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.LobbyRoom;
            _ = ConnectVoiceInBackgroundAsync(GetBestLocalSlot(2));
        }

        private byte GetBestLocalSlot(byte fallback)
        {
            if (MatchStateReady && _activeMatchState.GetLocalSlot(out byte s))
                return s;
            if (sessionManager != null && sessionManager.ActiveSession != null && sessionManager.ActiveSession.Players != null)
            {
                string myId = sessionManager.LocalPlayerId;
                if (!string.IsNullOrEmpty(myId))
                {
                    for (int i = 0; i < sessionManager.ActiveSession.Players.Count; i++)
                    {
                        if (sessionManager.ActiveSession.Players[i].Id == myId)
                            return (byte)Mathf.Clamp(i + 1, 1, 6);
                    }
                }
            }
            return fallback;
        }

        private async System.Threading.Tasks.Task ConnectVoiceInBackgroundAsync(byte fallbackSlot)
        {
            if (vivox == null || sessionManager == null || string.IsNullOrEmpty(sessionManager.SessionId)) return;
            await vivox.JoinRoomVoiceAsync(sessionManager.SessionId, fallbackSlot);
            if (MatchStateReady)
            {
                byte micByte = (byte)vivox.GetLocalMicUiState();
                _activeMatchState.SetMicStatusServerRpc(micByte);
                _syncedMicStatus = micByte;
                _hasSyncedMic = true;
            }
        }

        private void RegisterCtrlMessaging()
        {
            if (_ctrlMsgRegistered || NetworkManager.Singleton == null || NetworkManager.Singleton.CustomMessagingManager == null)
                return;
            try
            {
                NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(CtrlMsgChannel, OnCtrlMessageReceived);
                _ctrlMsgRegistered = true;
            }
            catch { }
        }

        private void UnregisterCtrlMessaging()
        {
            if (!_ctrlMsgRegistered || NetworkManager.Singleton == null || NetworkManager.Singleton.CustomMessagingManager == null)
                return;
            try
            {
                NetworkManager.Singleton.CustomMessagingManager.UnregisterNamedMessageHandler(CtrlMsgChannel);
            }
            catch { }
            _ctrlMsgRegistered = false;
        }

        private void BroadcastStartTapeBackup(int seed, UnlistedMultiplayerMode mode)
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer || NetworkManager.Singleton.CustomMessagingManager == null)
                return;
            using (var writer = new FastBufferWriter(16, Unity.Collections.Allocator.Temp))
            {
                writer.WriteValueSafe((byte)1); // cmd = StartTape
                writer.WriteValueSafe(seed);
                writer.WriteValueSafe((byte)mode);
                NetworkManager.Singleton.CustomMessagingManager.SendNamedMessageToAll(CtrlMsgChannel, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        private void SendClientReadyAckBackup(int seed)
        {
            if (NetworkManager.Singleton == null || NetworkManager.Singleton.IsServer || !NetworkManager.Singleton.IsClient || NetworkManager.Singleton.CustomMessagingManager == null)
                return;
            using (var writer = new FastBufferWriter(8, Unity.Collections.Allocator.Temp))
            {
                writer.WriteValueSafe((byte)2); // cmd = ClientReadyAck
                writer.WriteValueSafe(seed);
                NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(CtrlMsgChannel, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        private void OnCtrlMessageReceived(ulong senderClientId, FastBufferReader reader)
        {
            if (!reader.TryBeginRead(1)) return;
            reader.ReadValueSafe(out byte cmd);
            if (cmd == 1) // Direct StartTape fallback -> GUARANTEES client never stays stuck in lobby!
            {
                if (!reader.TryBeginRead(5)) return;
                reader.ReadValueSafe(out int seed);
                reader.ReadValueSafe(out byte modeByte);
                if (!IsCoopMatchActive && (sessionManager == null || !sessionManager.IsHost))
                {
                    UnlistedMultiplayerMode m = (UnlistedMultiplayerMode)modeByte;
                    HandleLoadWorldFromSeed(seed, m);
                    HandleMatchStarted();
                }
            }
            else if (cmd == 2 && sessionManager != null && sessionManager.IsHost)
            {
                // Sub-second host sync when client finishes generating the same seed world
                if (MatchStateReady)
                    _activeMatchState.ServerMarkClientWorldLoaded(senderClientId);
            }
        }

        private async void HandleLeaveLobby()
        {
            IsCoopMatchActive = false;
            IsLocalPlayerDown = false;
            ResetSpectatorState();
            _ctrl?.SetExternalBlackoutWave(1);
            _lastObservedPhase = MatchPhase.Lobby;
            _lastLoadedSeed = 0;
            _worldReadySent = false;
            _localReady = false;
            _syncedReadyState = false;
            _hasSyncedMic = false;
            if (_director != null)
            {
                if (sessionManager != null && sessionManager.IsHost && MatchStateReady)
                    _activeMatchState.EntityActive.Value = false;
                _director.IsCoopMatch = false;
                if (_director.primaryEntity != null) _director.primaryEntity.ClearNetworkReplicaMode();
                if (_ctrl != null) _director.ConfigureForMode(false, false, _ctrl.LocalPlayerTransform, _ctrl.LocalCamera);
            }
            if (Ui != null)
            {
                Ui.LocalReady = false;
                Ui.DisconnectNotice = string.Empty;
                Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.Closed; // Instant 0ms leave!
            }
            _ctrl?.ReturnToMenuForMp();
            UnregisterCtrlMessaging();
            mimicBuffer?.WipeAllBuffers();
            UnbindMatchStateEvents();
            await vivox.LeaveAndLogoutSafeAsync();
            await sessionManager.LeaveSessionSafeAsync();
        }

        private async void HandleDisconnectAbort(string notice)
        {
            IsCoopMatchActive = false;
            IsLocalPlayerDown = false;
            ResetSpectatorState();
            _ctrl?.SetExternalBlackoutWave(1);
            _lastObservedPhase = MatchPhase.Lobby;
            _lastLoadedSeed = 0;
            _worldReadySent = false;
            _localReady = false;
            _syncedReadyState = false;
            _hasSyncedMic = false;
            if (_director != null)
            {
                if (sessionManager != null && sessionManager.IsHost && MatchStateReady)
                    _activeMatchState.EntityActive.Value = false;
                _director.IsCoopMatch = false;
                if (_director.primaryEntity != null) _director.primaryEntity.ClearNetworkReplicaMode();
                if (_ctrl != null) _director.ConfigureForMode(false, false, _ctrl.LocalPlayerTransform, _ctrl.LocalCamera);
            }
            if (Ui != null)
            {
                Ui.LocalReady = false;
                Ui.DisconnectNotice = notice;
                Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.Hub; // Instant UI recovery!
            }
            _ctrl?.ReturnToMenuForMp();
            UnregisterCtrlMessaging();
            mimicBuffer?.WipeAllBuffers();
            UnbindMatchStateEvents();
            await vivox.LeaveAndLogoutSafeAsync();
        }

        private void HandleToggleReady()
        {
            _localReady = !_localReady;
            Ui.LocalReady = _localReady;
            if (MatchStateReady)
            {
                _activeMatchState.SetReadyStateServerRpc(_localReady);
                _syncedReadyState = _localReady;
            }
        }

        private void HandleToggleMic()
        {
            vivox?.ToggleMicMute();
            if (MatchStateReady)
            {
                byte micByte = (byte)(vivox != null ? vivox.GetLocalMicUiState() : MicUiState.NoMic);
                _activeMatchState.SetMicStatusServerRpc(micByte);
                _syncedMicStatus = micByte;
                _hasSyncedMic = true;
            }
        }

        private void HandleCycleMode()
        {
            if (MatchStateReady) _activeMatchState.ServerCycleMode();
        }

        private void HandleSelectMode(UnlistedMultiplayerMode mode)
        {
            if (MatchStateReady) _activeMatchState.ServerSetMode(mode);
        }

        private void HandleSpectatePrev()
        {
            StepSpectatorTarget(-1);
        }

        private void HandleSpectateNext()
        {
            StepSpectatorTarget(1);
        }

        private void HandleStartTape()
        {
            if (sessionManager == null || !sessionManager.IsHost) return;
            int seed = UnityEngine.Random.Range(1000, 999999);
            UnlistedMultiplayerMode mode = _activeMatchState != null
                ? (UnlistedMultiplayerMode)_activeMatchState.ActiveMode.Value
                : sessionManager.PendingMode;

            // Fire BOTH NGO NetworkVariable state machine AND direct CustomMessaging StartTape broadcast!
            if (MatchStateReady)
            {
                _activeMatchState.ServerStartTape(seed);
            }
            else
            {
                HandleLoadWorldFromSeed(seed, mode);
                HandleMatchStarted();
            }
            BroadcastStartTapeBackup(seed, mode);
        }

        private void HandlePlayAgain()
        {
            mimicBuffer?.WipeAllBuffers();
            _lastObservedPhase = MatchPhase.Lobby;
            _lastLoadedSeed = 0;
            _worldReadySent = false;
            _activeMatchState?.ServerReturnToLobby();
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.LobbyRoom;
        }

        private void BindMatchStateIfReady()
        {
            if (_activeMatchState != null || UnlistedMatchNetworkState.Instance == null) return;
            _activeMatchState = UnlistedMatchNetworkState.Instance;
            _activeMatchState.OnLoadWorldRequested += HandleLoadWorldFromSeed;
            _activeMatchState.OnMatchStarted += HandleMatchStarted;
            _activeMatchState.OnBlackoutWaveChanged += HandleWaveChanged;
            _activeMatchState.OnMatchSummaryReady += HandleSummaryReady;
            _activeMatchState.OnMimicLureClientReceived += HandleMimicLureClient;
            _activeMatchState.OnClientVoiceNoiseReported += HandleClientVoiceNoiseReported;
        }

        private void UnbindMatchStateEvents()
        {
            if (_activeMatchState == null) return;
            _activeMatchState.OnLoadWorldRequested -= HandleLoadWorldFromSeed;
            _activeMatchState.OnMatchStarted -= HandleMatchStarted;
            _activeMatchState.OnBlackoutWaveChanged -= HandleWaveChanged;
            _activeMatchState.OnMatchSummaryReady -= HandleSummaryReady;
            _activeMatchState.OnMimicLureClientReceived -= HandleMimicLureClient;
            _activeMatchState.OnClientVoiceNoiseReported -= HandleClientVoiceNoiseReported;
            _activeMatchState = null;
        }

        private void HandleLoadWorldFromSeed(int mapSeed, UnlistedMultiplayerMode mode)
        {
            if (_worldReadySent && _lastLoadedSeed == mapSeed && mapSeed != 0)
                return;

            ResetSpectatorState();
            _ctrl?.SetExternalBlackoutWave(1);
            _lastObservedPhase = MatchPhase.LoadingWorld;
            _lastLoadedSeed = mapSeed;
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.LoadingWorld;
            _worldReadySent = false;

            if (_worldGen != null)
            {
                _worldGen.GenerateWorld(mapSeed, 1, _ctrl != null ? _ctrl.LocalCameraTransform : null, mode == UnlistedMultiplayerMode.Blackout);
                _worldGen.SetAllChunksLit(true);
            }

            // Scatter players across distinct reachable safe positions in SEPARATED / MIMIC; hub in BLACKOUT!
            byte slot = GetBestLocalSlot(1);
            Vector3 spawnPos = ComputeSlotSpawn(mode, slot);
            _ctrl?.TeleportLocalPlayerForMp(spawnPos, (slot - 1) * 60f, true, mode == UnlistedMultiplayerMode.Blackout);

            if (mode == UnlistedMultiplayerMode.Mimic)
            {
                // Always register Host receive channel even if Host denied own mic!
                if (sessionManager != null && sessionManager.IsHost)
                    mimicBuffer?.RegisterMessaging();
                mimicBuffer?.BeginCaptureIfPermitted(vivox != null && vivox.MicPermissionGranted);
            }
            else
            {
                mimicBuffer?.StopCaptureOnly();
            }

            if (!_worldReadySent)
            {
                _worldReadySent = true;
                if (MatchStateReady) _activeMatchState.ClientWorldReadyServerRpc();
                SendClientReadyAckBackup(mapSeed);
            }
        }

        private Vector3 ComputeSlotSpawn(UnlistedMultiplayerMode mode, byte slot)
        {
            if (_worldGen == null || _worldGen.ActivePlan == null) return Vector3.up;
            A24WorldPlan plan = _worldGen.ActivePlan;
            if (mode == UnlistedMultiplayerMode.Blackout || slot <= 1)
                return plan.spawnWorldPos + new Vector3((slot - 1) * 0.9f, 0f, 0f);

            // Deterministically scatter units across open cells >= 36m apart from spawn & exit
            int chosenX = plan.spawnCellX;
            int chosenZ = plan.spawnCellZ;
            int stride = 11 * slot;
            for (int i = 0; i < plan.cellOpen.Length; i++)
            {
                int idx = (stride * 37 + i * 19) % plan.cellOpen.Length;
                if (!plan.cellOpen[idx]) continue;
                Vector3 wp = A24WorldPlan.CellCenterToWorld(idx % A24WorldPlan.GridSize, idx / A24WorldPlan.GridSize);
                if (Vector3.Distance(wp, plan.spawnWorldPos) >= 36f &&
                    Vector3.Distance(wp, plan.exitDoorWorldPos) >= 24f)
                {
                    chosenX = idx % A24WorldPlan.GridSize;
                    chosenZ = idx / A24WorldPlan.GridSize;
                    break;
                }
            }
            return A24WorldPlan.CellCenterToWorld(chosenX, chosenZ) + new Vector3(0f, 1.0f, 0f);
        }

        private void HandleMatchStarted()
        {
            ResetSpectatorState();
            _voiceNoiseCooldownByClient.Clear();
            _lastObservedPhase = MatchPhase.InMatch;
            IsCoopMatchActive = true;
            IsLocalPlayerDown = false;
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.Closed;
            _exitEvaluateArmed = 0f;
            _exitRpcCooldown = 0f;
            _ctrl?.SetExternalBlackoutWave(_activeMatchState != null ? _activeMatchState.BlackoutWave.Value : 1);

            if (sessionManager != null && sessionManager.IsHost && _director != null && _ctrl != null)
            {
                UnlistedMultiplayerMode mode = _activeMatchState != null
                    ? (UnlistedMultiplayerMode)_activeMatchState.ActiveMode.Value
                    : sessionManager.PendingMode;
                _director.IsCoopMatch = true;
                if (_director.primaryEntity != null)
                {
                    _director.primaryEntity.isNetworkReplica = false;
                    _director.primaryEntity.isCoopMatch = true;
                }
                _director.ConfigureForMode(true, mode == UnlistedMultiplayerMode.Blackout, _ctrl.LocalPlayerTransform, _ctrl.LocalCamera);
                _director.primaryEntity?.SetMimicMode(mode == UnlistedMultiplayerMode.Mimic);
                PushAliveSquadTargetsToAi();
                PushEntitySnapshotToNetwork(true);
            }
            else if (_director != null && _director.primaryEntity != null)
            {
                _clientThreatSmoothed = 0f;
                _clientStingerCooldown = 0f;
            }
        }

        private void HandleWaveChanged(int wave)
        {
            _ctrl?.SetExternalBlackoutWave(wave);
            if (_worldGen == null) return;
            if (wave >= 5)
            {
                _worldGen.ActivateWave5LoneExitSquare();
                _director?.SetOutageActive(true);
            }
            else if (wave > 1)
            {
                _worldGen.PlayRelayClick();
                int darkA = (wave - 1) % A24WorldGenerator.BlackoutBandCount;
                int darkB = (wave + 2) % A24WorldGenerator.BlackoutBandCount;
                for (int r = 0; r < A24WorldGenerator.BlackoutBandCount; r++)
                    _worldGen.SetChunkRowLit(r, r != darkA && r != darkB);
                _director?.SetOutageActive(true);
            }
        }

        private void HandleSummaryReady()
        {
            _lastObservedPhase = MatchPhase.VcrStopSummary;
            IsCoopMatchActive = false;
            IsLocalPlayerDown = false;
            ResetSpectatorState();
            _ctrl?.SetExternalBlackoutWave(1);
            mimicBuffer?.WipeAllBuffers();
            if (_ctrl != null && _director != null)
            {
                if (sessionManager != null && sessionManager.IsHost && MatchStateReady)
                    _activeMatchState.EntityActive.Value = false;
                _director.IsCoopMatch = false;
                if (_director.primaryEntity != null) _director.primaryEntity.ClearNetworkReplicaMode();
                _director.ConfigureForMode(false, false, _ctrl.LocalPlayerTransform, _ctrl.LocalCamera);
            }
            _ctrl?.ReturnToMenuForMp();
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.VcrStopSummary;
        }

        private void HandleHostMimicLure(Vector3 worldPos, Transform targetPlayer)
        {
            if (!sessionManager.IsHost || _activeMatchState == null || mimicBuffer == null) return;
            ulong targetCid = NetworkManager.ServerClientId;
            for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
            {
                NetworkedHazmatRig rig = NetworkedHazmatRig.ActivePlayers[i];
                if (rig != null && rig.transform == targetPlayer) { targetCid = rig.OwnerClientId; break; }
            }
            byte[] payload = null;
            mimicBuffer.TrySelectCrossPlayerClip(targetCid, out payload);
            float jitter = UnityEngine.Random.Range(-0.02f, 0.02f);
            _activeMatchState.PlayMimicLureClientRpc(worldPos, payload ?? Array.Empty<byte>(), jitter);
        }

        private void HandleMimicLureClient(Vector3 worldPos, byte[] ulawPayload, float pitchJitter)
        {
            mimicBuffer?.PlayMimicAtWorldPos(worldPos, ulawPayload, pitchJitter);
        }

        private void HandleHostSquadPlayerCaught(Transform targetTf)
        {
            if (sessionManager == null || !sessionManager.IsHost || !MatchStateReady || targetTf == null) return;
            for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
            {
                NetworkedHazmatRig rig = NetworkedHazmatRig.ActivePlayers[i];
                if (rig != null && rig.transform == targetTf)
                {
                    _activeMatchState.ServerMarkPlayerDown(rig.OwnerClientId);
                    PushAliveSquadTargetsToAi();
                    return;
                }
            }
            // NEVER fall back to killing the Host if target didn't match a real rig!
            Debug.LogWarning($"[T-109][Coop] Caught target '{targetTf.name}' did not match any NetworkedHazmatRig; ignoring safely.");
        }

        private void HandleLocalVoiceNoiseSample(float level01)
        {
            if (!IsCoopMatchActive || IsLocalPlayerDown || _ctrl == null || _ctrl.LocalPlayerTransform == null)
                return;

            if (sessionManager != null && sessionManager.IsHost)
            {
                float radius = VoiceNoiseMapper.ComputeAlertRadiusMeters(level01, _ctrl.LocalIsCrouching);
                if (radius > 0.5f)
                    _director?.ReportPlayerNoise(_ctrl.LocalPlayerTransform.position, radius);
            }
            else if (MatchStateReady && level01 > VoiceNoiseMapper.WhisperCutoffLevel01)
            {
                _activeMatchState.ReportVoiceNoiseServerRpc(level01);
            }
        }

        private void HandleClientVoiceNoiseReported(ulong senderId, float level01)
        {
            if (sessionManager == null || !sessionManager.IsHost || !MatchStateReady)
                return;

            MatchPhase phase = (MatchPhase)_activeMatchState.CurrentPhase.Value;
            if (phase != MatchPhase.InMatch && phase != MatchPhase.ExitCountdown)
                return;

            if (!_activeMatchState.IsClientAlive(senderId))
                return;

            float now = Time.unscaledTime;
            if (_voiceNoiseCooldownByClient.TryGetValue(senderId, out float lastAt) && (now - lastAt) < 0.12f)
                return;
            _voiceNoiseCooldownByClient[senderId] = now;

            NetworkedHazmatRig rig = FindRigByClientId(senderId);
            if (rig == null)
                return;

            float radius = VoiceNoiseMapper.ComputeAlertRadiusMeters(level01, rig.NetCrouching.Value);
            if (radius > 0.5f)
                _director?.ReportPlayerNoise(rig.transform.position, radius);
        }

        private void PushAliveSquadTargetsToAi()
        {
            if (_director == null || _director.primaryEntity == null) return;
            _aliveSquadScratch.Clear();
            _aliveTorchScratch.Clear();
            _aliveCrouchScratch.Clear();
            _aliveAimOriginScratch.Clear();
            _aliveAimForwardScratch.Clear();
            for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
            {
                NetworkedHazmatRig r = NetworkedHazmatRig.ActivePlayers[i];
                if (r == null) continue;
                if (MatchStateReady && !_activeMatchState.IsClientAlive(r.OwnerClientId)) continue;
                // Ignore un-synced remote rigs still sitting at world origin (0,0,0)!
                if (!r.IsOwner && r.NetPosition.Value.sqrMagnitude < 0.01f) continue;

                _aliveSquadScratch.Add(r.transform);
                _aliveTorchScratch.Add(r.IsOwner && _ctrl != null ? _ctrl.LocalTorchIsOn : r.NetFlashlightOn.Value);
                _aliveCrouchScratch.Add(r.IsOwner && _ctrl != null ? _ctrl.LocalIsCrouching : r.NetCrouching.Value);

                if (r.IsOwner && _ctrl != null && _ctrl.LocalCameraTransform != null)
                {
                    _aliveAimOriginScratch.Add(_ctrl.LocalCameraTransform.position);
                    _aliveAimForwardScratch.Add(_ctrl.LocalCameraTransform.forward);
                }
                else
                {
                    Quaternion aimRot = Quaternion.Euler(Mathf.DeltaAngle(0f, r.NetPitch.Value), r.transform.eulerAngles.y, 0f);
                    _aliveAimOriginScratch.Add(r.HeadWorldPosition);
                    _aliveAimForwardScratch.Add(aimRot * Vector3.forward);
                }
            }
            _director.primaryEntity.SetSquadTargets(
                _aliveSquadScratch,
                _aliveTorchScratch,
                _aliveCrouchScratch,
                _aliveAimOriginScratch,
                _aliveAimForwardScratch);
        }

        private void Update()
        {
            if (!_initialized)
            {
                TryAutoBind();
                if (!_initialized) return;
            }

            if (sessionManager != null && sessionManager.IsInSession)
            {
                if (vivox != null && _ctrl != null) vivox.VoiceVolume01 = _ctrl.LocalVoiceVolume;
                RegisterCtrlMessaging();
                BindMatchStateIfReady();

                // Poll NetworkVariable phase directly so late-spawning clients NEVER miss LoadingWorld / InMatch!
                if (MatchStateReady)
                {
                    if (_syncedReadyState != _localReady && !sessionManager.IsHost)
                    {
                        _activeMatchState.SetReadyStateServerRpc(_localReady);
                        _syncedReadyState = _localReady;
                    }
                    byte curMicByte = (byte)(vivox != null ? vivox.GetLocalMicUiState() : MicUiState.NoMic);
                    if (!_hasSyncedMic || _syncedMicStatus != curMicByte)
                    {
                        _activeMatchState.SetMicStatusServerRpc(curMicByte);
                        _syncedMicStatus = curMicByte;
                        _hasSyncedMic = true;
                    }

                    MatchPhase cur = (MatchPhase)_activeMatchState.CurrentPhase.Value;
                    if (cur != _lastObservedPhase)
                    {
                        _lastObservedPhase = cur;
                        if (cur == MatchPhase.LoadingWorld)
                            HandleLoadWorldFromSeed(_activeMatchState.MapSeed.Value, (UnlistedMultiplayerMode)_activeMatchState.ActiveMode.Value);
                        else if (cur == MatchPhase.InMatch && !IsCoopMatchActive)
                        {
                            if (!_worldReadySent)
                                HandleLoadWorldFromSeed(_activeMatchState.MapSeed.Value, (UnlistedMultiplayerMode)_activeMatchState.ActiveMode.Value);
                            HandleMatchStarted();
                        }
                        else if (cur == MatchPhase.VcrStopSummary && IsCoopMatchActive)
                            HandleSummaryReady();
                        else if (cur == MatchPhase.ExitCountdown)
                            _worldGen?.OpenExitDoorWithScreech();
                        else if (cur == MatchPhase.Lobby && Ui != null && Ui.CurrentScreen == UnlistedMultiplayerUI.MpScreen.VcrStopSummary)
                        {
                            _worldReadySent = false;
                            _lastLoadedSeed = 0;
                            _localReady = sessionManager.IsHost;
                            _syncedReadyState = sessionManager.IsHost;
                            Ui.LocalReady = _localReady;
                            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.LobbyRoom;
                        }
                    }
                }

                // Single non-spamming background voice join attempt (strictly respects CanAttemptConnect!)
                if (vivox != null && vivox.CanAttemptConnect && !string.IsNullOrEmpty(sessionManager.SessionId))
                {
                    _ = vivox.JoinRoomVoiceAsync(sessionManager.SessionId, GetBestLocalSlot(1));
                }
            }

            Transform localTf = _ctrl != null ? _ctrl.LocalPlayerTransform : null;
            Transform camTf = _ctrl != null ? _ctrl.LocalCameraTransform : null;
            if (!IsCoopMatchActive || !MatchStateReady || localTf == null || camTf == null) return;

            // Mirror authoritative Roster life state locally so ONLY the caught player goes down!
            bool foundLocal;
            bool localAlive = _activeMatchState.IsLocalPlayerAlive(out foundLocal);
            if (foundLocal && !localAlive && !IsLocalPlayerDown)
            {
                IsLocalPlayerDown = true;
                _ctrl?.TriggerLocalMpDownFeedback();
                _spectatorModeEntered = true;
                _ctrl?.EnterSpectatorMode();
                UpdateSpectatorMode(0f);
            }
            else if (IsLocalPlayerDown)
            {
                UpdateSpectatorMode(Time.deltaTime);
            }

            // Push local player state to own NetworkedHazmatRig (~18 Hz, delta-compressed!)
            if (!IsLocalPlayerDown)
            {
                for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
                {
                    NetworkedHazmatRig rig = NetworkedHazmatRig.ActivePlayers[i];
                    if (rig != null && rig.IsOwner)
                    {
                        rig.BindLocalSources(localTf, camTf);
                        float pitchDeg = Mathf.Clamp(Mathf.DeltaAngle(0f, camTf.eulerAngles.x), -90f, 90f);
                        rig.PushLocalState(localTf.position, localTf.eulerAngles.y, pitchDeg, _ctrl.LocalTorchIsOn, _ctrl.LocalMoveSpeed, _ctrl.LocalIsCrouching);
                        break;
                    }
                }
            }

            // Detect alive player stepping into Exit doorway zone -> fire ONCE (1.0s cooldown, zero 60 Hz spam!)
            if (_exitRpcCooldown > 0f) _exitRpcCooldown -= Time.deltaTime;
            if (!IsLocalPlayerDown && _worldGen != null &&
                (MatchPhase)_activeMatchState.CurrentPhase.Value == MatchPhase.InMatch &&
                _exitRpcCooldown <= 0f &&
                (localTf.position - _worldGen.ExitDoorWorldPosition).sqrMagnitude <= 10.24f)
            {
                _exitRpcCooldown = 1.0f;
                _activeMatchState.NotifyPlayerEnteredExitServerRpc();
            }

            // Host resolves Leave-Behind Exit summary cleanly when countdown hits 0.0s
            if (sessionManager.IsHost && (MatchPhase)_activeMatchState.CurrentPhase.Value == MatchPhase.ExitCountdown)
            {
                _exitEvaluateArmed += Time.deltaTime;
                if (_activeMatchState.ExitCountdownRemaining.Value <= 0.01f && _exitEvaluateArmed > 0.25f && _worldGen != null)
                {
                    _activeMatchState.ServerEvaluateExitZoneAndFinish(_worldGen.ExitDoorWorldPosition, 4.5f);
                }
            }

            // Host periodically updates Entity AI's alive squad target list & replicates monster pose to Clients!
            if (sessionManager.IsHost && _director != null && _director.primaryEntity != null)
            {
                _aiTargetSyncTimer += Time.deltaTime;
                if (_aiTargetSyncTimer >= 0.4f)
                {
                    _aiTargetSyncTimer = 0f;
                    PushAliveSquadTargetsToAi();
                }

                float dtHost = Time.deltaTime;
                _entitySyncTimer += dtHost;
                _entityHeartbeatTimer += dtHost;
                if (_entitySyncTimer >= 0.055f)
                {
                    _entitySyncTimer = 0f;
                    PushEntitySnapshotToNetwork(false);
                }
            }
            else if (!sessionManager.IsHost && _director != null && _director.primaryEntity != null)
            {
                // Clients render & animate the exact real Bacteria.glb monster at Host's live position!
                float dtCli = Time.deltaTime;
                bool entActive = _activeMatchState.EntityActive.Value;
                Vector3 entPos = _activeMatchState.EntityPosition.Value;
                float entYaw = _activeMatchState.EntityYaw.Value;
                float entSpd = _activeMatchState.EntitySpeed.Value;
                bool entChasing = _activeMatchState.EntityChasing.Value;
                _director.primaryEntity.ApplyNetworkReplicaPose(entActive, entPos, entYaw, entSpd, entChasing, dtCli);

                if (_clientStingerCooldown > 0f) _clientStingerCooldown -= dtCli;
                if (!IsLocalPlayerDown)
                {
                    if (entActive && _ctrl != null)
                    {
                        float d = Vector3.Distance(localTf.position, _director.primaryEntity.transform.position);
                        float distThreat = Mathf.Clamp01(1f - Mathf.InverseLerp(3.0f, 22.0f, d));
                        float chaseBonus = (entChasing && d < 20f) ? 0.35f : 0f;
                        float targetThreat = Mathf.Clamp01(distThreat * 0.78f + chaseBonus);
                        _clientThreatSmoothed = Mathf.Lerp(_clientThreatSmoothed, targetThreat, 1f - Mathf.Exp(-3.5f * dtCli));
                        bool playStinger = entChasing && d <= 16f && _clientStingerCooldown <= 0f;
                        if (playStinger) _clientStingerCooldown = 10f;
                        _ctrl.ApplyLocalMpThreatFeedback(_clientThreatSmoothed, playStinger);
                    }
                    else
                    {
                        _clientThreatSmoothed = Mathf.Lerp(_clientThreatSmoothed, 0f, 1f - Mathf.Exp(-4f * dtCli));
                        _ctrl?.ApplyLocalMpThreatFeedback(_clientThreatSmoothed, false);
                    }
                }
            }
        }

        private void UpdateSpectatorMode(float dt)
        {
            if (!IsCoopMatchActive || !IsLocalPlayerDown || !MatchStateReady || NetworkManager.Singleton == null)
                return;

            _spectateRosterScratch.Clear();
            ulong localCid = NetworkManager.Singleton.LocalClientId;
            for (int i = 0; i < _activeMatchState.Roster.Count; i++)
            {
                PlayerRosterEntry e = _activeMatchState.Roster[i];
                NetworkedHazmatRig rig = FindRigByClientId(e.ClientId);
                bool hasRig = rig != null && (rig.IsOwner || rig.NetPosition.Value.sqrMagnitude >= 0.01f);
                _spectateRosterScratch.Add(new SpectatorCandidate
                {
                    ClientId = e.ClientId,
                    SlotIndex = e.SlotIndex,
                    IsAlive = e.IsAlive,
                    IsEscaped = e.IsEscaped,
                    HasActiveRig = hasRig
                });
            }

            int count = SpectatorSelector.BuildOrderedSpectatableSlots(_spectateRosterScratch, localCid, _spectatableSlots);
            if (count == 0)
            {
                if (_spectatedRig != null)
                {
                    _spectatedRig.SetSpectatorSelfCulled(false);
                    _spectatedRig = null;
                }
                _spectatedClientId = 0;
                _spectatedSlot = 0;
                _spectatedIndex = -1;
                _spectatorThreatSmoothed = Mathf.Lerp(_spectatorThreatSmoothed, 0f, 1f - Mathf.Exp(-4f * Mathf.Max(0.001f, dt)));
                _ctrl?.ApplySpectatorThreatFeedback(_spectatorThreatSmoothed);
                return;
            }

            int idx = SpectatorSelector.ResolveCurrentIndex(_spectatableSlots, _spectatedClientId);
            SpectatorCandidate target = _spectatableSlots[idx];
            if (target.ClientId != _spectatedClientId || _spectatedRig == null)
            {
                if (_spectatedClientId != 0 && target.ClientId != _spectatedClientId)
                    _ctrl?.TriggerSpectatorSwitchGlitch();

                if (_spectatedRig != null)
                    _spectatedRig.SetSpectatorSelfCulled(false);

                _spectatedClientId = target.ClientId;
                _spectatedSlot = target.SlotIndex;
                _spectatedIndex = idx;
                _spectatedRig = FindRigByClientId(_spectatedClientId);
                if (_spectatedRig != null)
                    _spectatedRig.SetSpectatorSelfCulled(true);
            }
            else
            {
                _spectatedIndex = idx;
                _spectatedSlot = target.SlotIndex;
            }

            if (_spectatedRig == null) return;

            float eyeY = _spectatedRig.NetCrouching.Value ? 0.46f : 0.86f;
            Quaternion lookRot = Quaternion.Euler(
                Mathf.DeltaAngle(0f, _spectatedRig.NetPitch.Value),
                _spectatedRig.transform.eulerAngles.y,
                0f);
            Vector3 eyePos = _spectatedRig.transform.position + new Vector3(0f, eyeY, 0f) + lookRot * new Vector3(0.05f, 0.04f, 0.14f);
            _ctrl?.ApplySpectatorPose(eyePos, lookRot);

            float targetThreat = 0f;
            bool isHost = sessionManager != null && sessionManager.IsHost;
            if (_director != null && _director.primaryEntity != null)
            {
                bool entActive = isHost
                    ? _director.primaryEntity.gameObject.activeInHierarchy
                    : _activeMatchState.EntityActive.Value;
                if (entActive)
                {
                    Vector3 entPos = isHost ? _director.primaryEntity.transform.position : _activeMatchState.EntityPosition.Value;
                    bool entChasing = isHost ? _director.primaryEntity.IsChasingVisible : _activeMatchState.EntityChasing.Value;
                    float d = Vector3.Distance(_spectatedRig.transform.position, entPos);
                    float distThreat = Mathf.Clamp01(1f - Mathf.InverseLerp(3.0f, 22.0f, d));
                    float chaseBonus = (entChasing && d < 20f) ? 0.35f : 0f;
                    targetThreat = Mathf.Clamp01(distThreat * 0.78f + chaseBonus);
                }
            }
            float clampedDt = Mathf.Max(0.001f, dt);
            _spectatorThreatSmoothed = Mathf.Lerp(_spectatorThreatSmoothed, targetThreat, 1f - Mathf.Exp(-3.5f * clampedDt));
            _ctrl?.ApplySpectatorThreatFeedback(_spectatorThreatSmoothed);
        }

        private void StepSpectatorTarget(int delta)
        {
            if (!IsCoopMatchActive || !IsLocalPlayerDown || _spectatableSlots.Count <= 1)
                return;

            int nextIdx = SpectatorSelector.StepIndex(_spectatedIndex, _spectatableSlots.Count, delta);
            if (nextIdx < 0 || nextIdx >= _spectatableSlots.Count || nextIdx == _spectatedIndex)
                return;

            if (_spectatedRig != null)
                _spectatedRig.SetSpectatorSelfCulled(false);

            SpectatorCandidate next = _spectatableSlots[nextIdx];
            _spectatedIndex = nextIdx;
            _spectatedClientId = next.ClientId;
            _spectatedSlot = next.SlotIndex;
            _spectatedRig = FindRigByClientId(_spectatedClientId);
            if (_spectatedRig != null)
                _spectatedRig.SetSpectatorSelfCulled(true);

            _ctrl?.TriggerSpectatorSwitchGlitch();
        }

        private void ResetSpectatorState()
        {
            _spectatedClientId = 0;
            _spectatedSlot = 0;
            _spectatedIndex = -1;
            _spectatorThreatSmoothed = 0f;
            _spectatedRig = null;
            _spectatableSlots.Clear();
            _spectateRosterScratch.Clear();

            for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
            {
                NetworkedHazmatRig rig = NetworkedHazmatRig.ActivePlayers[i];
                if (rig != null) rig.SetSpectatorSelfCulled(false);
            }

            if (_spectatorModeEntered)
            {
                _spectatorModeEntered = false;
                _ctrl?.ExitSpectatorMode();
            }
        }

        private static NetworkedHazmatRig FindRigByClientId(ulong clientId)
        {
            for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
            {
                NetworkedHazmatRig rig = NetworkedHazmatRig.ActivePlayers[i];
                if (rig != null && rig.OwnerClientId == clientId)
                    return rig;
            }
            return null;
        }

        private void PushEntitySnapshotToNetwork(bool force)
        {
            if (sessionManager == null || !sessionManager.IsHost || !MatchStateReady || _director == null || _director.primaryEntity == null)
                return;
            UnlistedEntityAI ent = _director.primaryEntity;
            bool active = ent.gameObject.activeInHierarchy;
            Vector3 pos = ent.transform.position;
            float yaw = ent.transform.eulerAngles.y;
            float spd = ent.CurrentHorizontalSpeed;
            bool chasing = ent.IsChasingVisible;

            bool dirty = force ||
                         _entityHeartbeatTimer >= 0.5f ||
                         _lastSentEntityActive != active ||
                         (pos - _lastSentEntityPos).sqrMagnitude > 0.0025f ||
                         Mathf.Abs(Mathf.DeltaAngle(_lastSentEntityYaw, yaw)) > 1.0f ||
                         Mathf.Abs(_lastSentEntitySpeed - spd) > 0.12f ||
                         _lastSentEntityChasing != chasing;
            if (!dirty) return;

            _entityHeartbeatTimer = 0f;
            _lastSentEntityActive = active;
            _lastSentEntityPos = pos;
            _lastSentEntityYaw = yaw;
            _lastSentEntitySpeed = spd;
            _lastSentEntityChasing = chasing;

            _activeMatchState.EntityActive.Value = active;
            _activeMatchState.EntityPosition.Value = pos;
            _activeMatchState.EntityYaw.Value = yaw;
            _activeMatchState.EntitySpeed.Value = spd;
            _activeMatchState.EntityChasing.Value = chasing;
        }
    }
}
