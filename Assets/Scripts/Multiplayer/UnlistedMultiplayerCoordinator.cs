using System;
using System.Collections.Generic;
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

        private A24WorldGenerator _worldGen;
        private UnlistedHorrorDirector _director;
        private UnlistedMatchNetworkState _activeMatchState;
        private Action<Vector3, float, bool, bool> _onTeleportLocalPlayer;
        private Func<bool> _getTorchOn;
        private Func<bool> _getCrouching;
        private Transform _localPlayerTf;
        private Transform _localCamTf;
        private Camera _localCam;
        private bool _localReady;
        private bool _worldReadySent;
        private float _exitEvaluateArmed;
        private readonly List<Transform> _aliveSquadScratch = new List<Transform>(6);
        private float _aiTargetSyncTimer;

        public void Initialize(
            A24WorldGenerator worldGen,
            UnlistedHorrorDirector director,
            Transform localPlayer,
            Transform localCamTf,
            Camera localCam,
            Func<bool> getTorchOn,
            Func<bool> getCrouching,
            Action<Vector3, float, bool, bool> teleportLocalPlayer)
        {
            _worldGen = worldGen;
            _director = director;
            _localPlayerTf = localPlayer;
            _localCamTf = localCamTf;
            _localCam = localCam;
            _getTorchOn = getTorchOn;
            _getCrouching = getCrouching;
            _onTeleportLocalPlayer = teleportLocalPlayer;

            if (sessionManager == null) sessionManager = FindFirstObjectByType<UnlistedSessionManager>() ?? gameObject.AddComponent<UnlistedSessionManager>();
            if (vivox == null) vivox = FindFirstObjectByType<UnlistedVivoxProximity>() ?? gameObject.AddComponent<UnlistedVivoxProximity>();
            if (mimicBuffer == null) mimicBuffer = FindFirstObjectByType<MimicVoiceBuffer>() ?? gameObject.AddComponent<MimicVoiceBuffer>();

            vivox.BindLocalCamera(_localCamTf);
            mimicBuffer.BindListener(_localCamTf);

            sessionManager.OnDisconnectedNotice += HandleDisconnectAbort;

            Ui = new UnlistedMultiplayerUI();
            Ui.OnCloseToMainMenu += HandleCloseToMain;
            Ui.OnCreateLobbyRequested += HandleCreateLobby;
            Ui.OnJoinByCodeRequested += HandleJoinByCode;
            Ui.OnLeaveLobbyRequested += HandleLeaveLobby;
            Ui.OnToggleReadyRequested += HandleToggleReady;
            Ui.OnToggleMicRequested += HandleToggleMic;
            Ui.OnCycleModeRequested += HandleCycleMode;
            Ui.OnStartTapeRequested += HandleStartTape;
            Ui.OnPlayAgainRequested += HandlePlayAgain;

            if (_director != null && _director.primaryEntity != null)
            {
                _director.primaryEntity.OnMimicLureTriggered += HandleHostMimicLure;
                _director.primaryEntity.OnSquadPlayerCaught += HandleHostSquadPlayerCaught;
            }
        }

        private void OnDestroy()
        {
            if (sessionManager != null) sessionManager.OnDisconnectedNotice -= HandleDisconnectAbort;
            if (_director != null && _director.primaryEntity != null)
            {
                _director.primaryEntity.OnMimicLureTriggered -= HandleHostMimicLure;
                _director.primaryEntity.OnSquadPlayerCaught -= HandleHostSquadPlayerCaught;
            }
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

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer && matchStatePrefab != null && UnlistedMatchNetworkState.Instance == null)
            {
                UnlistedMatchNetworkState ms = Instantiate(matchStatePrefab);
                ms.GetComponent<NetworkObject>().Spawn();
            }

            BindMatchStateIfReady();
            _activeMatchState?.ServerSetMode(mode);

            byte slot = 1;
            _activeMatchState?.GetLocalSlot(out slot);
            await vivox.JoinRoomVoiceAsync(sessionManager.SessionId, slot);
            _activeMatchState?.SetMicGrantedServerRpc(vivox.MicPermissionGranted);

            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.LobbyRoom;
        }

        private async void HandleJoinByCode(string code)
        {
            bool ok = await sessionManager.JoinRoomByCodeAsync(code);
            if (!ok) return;

            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.LobbyRoom;
            // Voice joins as soon as MatchState replicates slot index (handled in Update)
            _worldReadySent = false;
        }

        private async void HandleLeaveLobby()
        {
            IsCoopMatchActive = false;
            mimicBuffer?.WipeAllBuffers();
            UnbindMatchStateEvents();
            await vivox.LeaveAndLogoutSafeAsync();
            await sessionManager.LeaveSessionSafeAsync();
            Ui.DisconnectNotice = string.Empty;
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.Closed;
        }

        private async void HandleDisconnectAbort(string notice)
        {
            IsCoopMatchActive = false;
            mimicBuffer?.WipeAllBuffers();
            UnbindMatchStateEvents();
            await vivox.LeaveAndLogoutSafeAsync();
            Ui.DisconnectNotice = notice;
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.Hub;
        }

        private void HandleToggleReady()
        {
            _localReady = !_localReady;
            Ui.LocalReady = _localReady;
            _activeMatchState?.SetReadyStateServerRpc(_localReady);
        }

        private void HandleToggleMic()
        {
            vivox?.ToggleMicMute();
            _activeMatchState?.SetMicGrantedServerRpc(vivox != null && vivox.MicPermissionGranted);
        }

        private void HandleCycleMode()
        {
            _activeMatchState?.ServerCycleMode();
        }

        private void HandleStartTape()
        {
            if (_activeMatchState == null || !sessionManager.IsHost) return;
            int seed = UnityEngine.Random.Range(1000, 999999);
            _activeMatchState.ServerStartTape(seed);
        }

        private void HandlePlayAgain()
        {
            mimicBuffer?.WipeAllBuffers();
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
        }

        private void UnbindMatchStateEvents()
        {
            if (_activeMatchState == null) return;
            _activeMatchState.OnLoadWorldRequested -= HandleLoadWorldFromSeed;
            _activeMatchState.OnMatchStarted -= HandleMatchStarted;
            _activeMatchState.OnBlackoutWaveChanged -= HandleWaveChanged;
            _activeMatchState.OnMatchSummaryReady -= HandleSummaryReady;
            _activeMatchState.OnMimicLureClientReceived -= HandleMimicLureClient;
            _activeMatchState = null;
        }

        private void HandleLoadWorldFromSeed(int mapSeed, UnlistedMultiplayerMode mode)
        {
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.LoadingWorld;
            _worldReadySent = false;

            if (_worldGen != null)
            {
                _worldGen.GenerateWorld(mapSeed, 1, _localCamTf, mode == UnlistedMultiplayerMode.Blackout);
                _worldGen.SetAllChunksLit(true);
            }

            // Scatter players across distinct reachable safe positions in SEPARATED / MIMIC; hub in BLACKOUT!
            byte slot = 1;
            _activeMatchState?.GetLocalSlot(out slot);
            Vector3 spawnPos = ComputeSlotSpawn(mode, slot);
            _onTeleportLocalPlayer?.Invoke(spawnPos, (slot - 1) * 60f, true, false);

            if (mode == UnlistedMultiplayerMode.Mimic)
            {
                mimicBuffer?.BeginCaptureIfPermitted(vivox != null && vivox.MicPermissionGranted);
            }
            else
            {
                mimicBuffer?.StopCaptureOnly();
            }

            if (!_worldReadySent)
            {
                _worldReadySent = true;
                _activeMatchState?.ClientWorldReadyServerRpc();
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
            IsCoopMatchActive = true;
            Ui.CurrentScreen = UnlistedMultiplayerUI.MpScreen.Closed;
            _exitEvaluateArmed = 0f;

            if (sessionManager.IsHost && _director != null)
            {
                UnlistedMultiplayerMode mode = (UnlistedMultiplayerMode)_activeMatchState.ActiveMode.Value;
                _director.ConfigureForMode(true, mode == UnlistedMultiplayerMode.Blackout, _localPlayerTf, _localCam);
                _director.primaryEntity?.SetMimicMode(mode == UnlistedMultiplayerMode.Mimic);
            }
        }

        private void HandleWaveChanged(int wave)
        {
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
            IsCoopMatchActive = false;
            mimicBuffer?.WipeAllBuffers();
            _director?.ConfigureForMode(false, false, _localPlayerTf, _localCam);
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
            if (!sessionManager.IsHost || _activeMatchState == null) return;
            for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
            {
                NetworkedHazmatRig rig = NetworkedHazmatRig.ActivePlayers[i];
                if (rig != null && rig.transform == targetTf)
                {
                    _activeMatchState.ServerMarkPlayerDown(rig.OwnerClientId);
                    return;
                }
            }
            _activeMatchState.ServerMarkPlayerDown(NetworkManager.ServerClientId);
        }

        private void Update()
        {
            if (sessionManager != null && sessionManager.IsInSession)
            {
                BindMatchStateIfReady();

                // Client joins Vivox once slot is replicated
                if (_activeMatchState != null && vivox != null && !vivox.IsConnected && !string.IsNullOrEmpty(sessionManager.SessionId))
                {
                    if (_activeMatchState.GetLocalSlot(out byte mySlot))
                    {
                        _ = vivox.JoinRoomVoiceAsync(sessionManager.SessionId, mySlot);
                    }
                }
            }

            if (!IsCoopMatchActive || _activeMatchState == null || _localPlayerTf == null) return;

            // Push local player state to own NetworkedHazmatRig (~18 Hz)
            for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
            {
                NetworkedHazmatRig rig = NetworkedHazmatRig.ActivePlayers[i];
                if (rig != null && rig.IsOwner)
                {
                    rig.BindLocalSources(_localPlayerTf, _localCamTf);
                    bool torch = _getTorchOn != null && _getTorchOn();
                    bool crouch = _getCrouching != null && _getCrouching();
                    rig.PushLocalState(_localPlayerTf.position, _localPlayerTf.eulerAngles.y, _localCamTf.localEulerAngles.x, torch, 0f, crouch);
                    break;
                }
            }

            // Detect player stepping into Exit doorway zone -> start authoritative 5.0s countdown!
            if (_worldGen != null && Vector3.Distance(_localPlayerTf.position, _worldGen.ExitDoorWorldPosition) <= 3.2f)
            {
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

            // Host periodically updates Entity AI's alive squad target list (zero GC!)
            if (sessionManager.IsHost && _director != null && _director.primaryEntity != null)
            {
                _aiTargetSyncTimer += Time.deltaTime;
                if (_aiTargetSyncTimer >= 0.5f)
                {
                    _aiTargetSyncTimer = 0f;
                    _aliveSquadScratch.Clear();
                    for (int i = 0; i < NetworkedHazmatRig.ActivePlayers.Count; i++)
                    {
                        NetworkedHazmatRig r = NetworkedHazmatRig.ActivePlayers[i];
                        if (r != null) _aliveSquadScratch.Add(r.transform);
                    }
                    _director.primaryEntity.SetSquadTargets(_aliveSquadScratch);
                }
            }
        }
    }
}
