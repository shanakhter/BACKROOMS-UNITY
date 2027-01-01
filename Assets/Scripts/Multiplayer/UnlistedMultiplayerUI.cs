using System;
using Backrooms.Core.Math;
using Backrooms.Runtime.Level0;
using Unity.Netcode;
using UnityEngine;

namespace Backrooms.Unlisted.Multiplayer
{
    /// <summary>
    /// Zero-UGUI 1998 Sony Hi8 Camcorder Multiplayer UI (Phase 5 / T-109):
    /// - Exact Hi8 palette: #E6E3D6 phosphor white, #98958A dim white, #C7922E amber,
    ///   #B03A2E record red, #1C236B stop-screen blue, #0B0B09 2px drop shadow.
    /// - MP Hub, 6-char Join Screen (native TouchScreenKeyboard), Lobby Ready Room (COPY CODE,
    ///   mode cycle, 6-slot roster, READY, MIC toggle, START TAPE, DEV SOLO MP TEST),
    ///   plus in-match MIC indicator, EXIT SEALING countdown, and #1C236B VCR STOP squad summary.
    /// </summary>
    public sealed class UnlistedMultiplayerUI
    {
        public enum MpScreen
        {
            Closed = 0,
            Hub = 1,
            JoinCode = 2,
            LobbyRoom = 3,
            LoadingWorld = 4,
            VcrStopSummary = 5
        }

        private static readonly Color ColPhosphor = new Color(0.902f, 0.890f, 0.839f, 1f);
        private static readonly Color ColDimWhite = new Color(0.596f, 0.584f, 0.541f, 1f);
        private static readonly Color ColAmber = new Color(0.780f, 0.573f, 0.180f, 1f);
        private static readonly Color ColRecRed = new Color(0.690f, 0.227f, 0.180f, 1f);
        private static readonly Color ColStopBlue = new Color(0.110f, 0.137f, 0.420f, 1f);
        private static readonly Color ColOffBlack = new Color(0.043f, 0.043f, 0.035f, 1f);

        public event Action OnCloseToMainMenu;
        public event Action<UnlistedMultiplayerMode> OnCreateLobbyRequested;
        public event Action<string> OnJoinByCodeRequested;
        public event Action OnLeaveLobbyRequested;
        public event Action OnToggleReadyRequested;
        public event Action OnToggleMicRequested;
        public event Action OnCycleModeRequested;
        public event Action<UnlistedMultiplayerMode> OnSelectModeRequested;
        public event Action OnSpectatePrevRequested;
        public event Action OnSpectateNextRequested;
        public event Action OnStartTapeRequested;
        public event Action OnPlayAgainRequested;

        public MpScreen CurrentScreen { get; set; } = MpScreen.Closed;
        public string JoinCodeInput { get; set; } = string.Empty;
        public string DisconnectNotice { get; set; } = string.Empty;
        public bool LocalReady { get; set; }

        private TouchScreenKeyboard _kb;
        private float _copiedToastTimer;
        private bool _stylesReady;
        private Texture2D _texMicOn;
        private Texture2D _texMicOff;
        private GUIStyle _titleStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _subStyle;

        public void RenderOverlay(UnlistedSessionManager session, UnlistedMatchNetworkState netState, UnlistedVivoxProximity vivox)
        {
            EnsureStyles();
            float w = Mathf.Max(1f, Screen.width);
            float h = Mathf.Max(1f, Screen.height);
            float sc = Mathf.Clamp(h / 720f, 1.0f, 2.2f);
            float dpi = Screen.dpi > 10f ? Screen.dpi / 160f : sc;
            float bh = Mathf.Max(48f * dpi, 54f * sc);
            float safeL = Mathf.Max(Screen.safeArea.xMin + 12f, w * 0.05f);
            float safeR = Mathf.Min(Screen.safeArea.xMax - 12f, w * 0.95f);
            float safeT = Mathf.Max((h - Screen.safeArea.yMax) + 12f, h * 0.05f);
            float gap = 12f * sc;

            ScaleFonts(sc);

            if (CurrentScreen == MpScreen.Hub)
                DrawHub(safeL, safeT, w, h, sc, bh, gap, session);
            else if (CurrentScreen == MpScreen.JoinCode)
                DrawJoinCode(safeL, safeT, w, h, sc, bh, gap, session);
            else if (CurrentScreen == MpScreen.LobbyRoom)
                DrawLobbyRoom(safeL, safeR, safeT, w, h, sc, bh, gap, session, netState, vivox);
            else if (CurrentScreen == MpScreen.LoadingWorld)
                DrawLoadingOverlay(w, h, sc, netState);
            else if (CurrentScreen == MpScreen.VcrStopSummary)
                DrawStopSummary(safeL, safeT, w, h, sc, bh, gap, session, netState);
        }

        public void RenderInMatchHudExtras(
            UnlistedMatchNetworkState netState,
            UnlistedVivoxProximity vivox,
            bool localPlayerDown,
            float sc,
            float safeL,
            float safeT,
            byte spectatedSlot = 0,
            int spectateIdx = 0,
            int spectateCount = 0)
        {
            EnsureStyles();
            ScaleFonts(sc);

            if (localPlayerDown)
            {
                UnlistedUiSkin.ClearFrost();
                UnlistedUiSkin skin = UnlistedUiSkin.Shared;
                skin.ApplyScale(sc);

                float w = Mathf.Max(1f, Screen.width);
                float h = Mathf.Max(1f, Screen.height);
                float dpi = Screen.dpi > 10f ? Screen.dpi / 160f : sc;
                float bh = Mathf.Max(48f * dpi, 54f * sc);
                float safeR = Mathf.Min(Screen.safeArea.xMax - 12f, w * 0.95f);
                float safeB = Mathf.Min(h - Screen.safeArea.yMin - 12f, h * 0.95f);

                if (spectateCount > 0 && spectatedSlot > 0)
                {
                    if (Mathf.PingPong(Time.unscaledTime * 2.0f, 1.0f) > 0.35f)
                        GUI.DrawTexture(new Rect(safeL, safeT + 56f * sc, 16f * sc, 16f * sc), skin.RecDot);

                    DrawShadowed(new Rect(safeL + 24f * sc, safeT + 48f * sc, 520f * sc, 34f * sc),
                        $"CAM {spectatedSlot:00}  ·  UNIT {spectatedSlot:00}", _labelStyle, UnlistedUiSkin.ColAmberBright);
                    DrawShadowed(new Rect(safeL + 24f * sc, safeT + 82f * sc, 320f * sc, 26f * sc),
                        $"FEED {spectateIdx + 1}/{spectateCount}", _subStyle, ColDimWhite);
                }
                else
                {
                    DrawShadowed(new Rect(safeL, safeT + 50f * sc, 520f * sc, 36f * sc),
                        "SIGNAL SEARCHING...", _labelStyle, ColAmber);
                }

                float leaveW = 200f * sc;
                float leaveH = Mathf.Max(48f * dpi, 50f * sc);
                if (GUI.Button(new Rect(safeR - leaveW, safeT, leaveW, leaveH), "LEAVE TAPE", skin.BtnDarkStyle))
                    OnLeaveLobbyRequested?.Invoke();

                float bw = 210f * sc;
                float by = safeB - bh;
                if (spectateCount > 1)
                {
                    if (GUI.Button(new Rect(safeL, by, bw, bh), "< PREV CAM", skin.BtnDarkStyle))
                        OnSpectatePrevRequested?.Invoke();
                    if (GUI.Button(new Rect(safeR - bw, by, bw, bh), "NEXT CAM >", skin.BtnDarkStyle))
                        OnSpectateNextRequested?.Invoke();

                    Event ev = Event.current;
                    if (ev != null && ev.type == EventType.KeyDown)
                    {
                        if (ev.keyCode == KeyCode.LeftBracket || ev.keyCode == KeyCode.LeftArrow)
                        {
                            ev.Use();
                            OnSpectatePrevRequested?.Invoke();
                        }
                        else if (ev.keyCode == KeyCode.RightBracket || ev.keyCode == KeyCode.RightArrow)
                        {
                            ev.Use();
                            OnSpectateNextRequested?.Invoke();
                        }
                    }
                }
                else if (spectateCount == 1)
                {
                    DrawShadowed(new Rect(safeL, by + 10f * sc, 300f * sc, 32f * sc), "ONLY SURVIVOR", _subStyle, ColDimWhite);
                }

                if (netState != null && (MatchPhase)netState.CurrentPhase.Value == MatchPhase.ExitCountdown)
                {
                    float rem = Mathf.Max(0f, netState.ExitCountdownRemaining.Value);
                    string banner = $"EXIT SEALING: {rem:00.0}s";
                    float banW = 420f * sc;
                    DrawShadowed(new Rect((Screen.width - banW) * 0.5f, safeT + 10f * sc, banW, 44f * sc), banner, _titleStyle, ColAmber);
                }

                if (!string.IsNullOrEmpty(DisconnectNotice))
                {
                    UnlistedUiSkin.ClearFrost();
                    UnlistedUiSkin.Shared.DrawStopBlueBackdrop(Screen.width, Screen.height);
                    DrawShadowed(new Rect(safeL, safeT + 120f * sc, 800f * sc, 56f * sc), DisconnectNotice, _titleStyle, ColPhosphor);
                }
                return;
            }

            // Unified corner Hi8 mic indicator matching Lobby status 100%
            MicUiState micState = vivox != null ? vivox.GetLocalMicUiState() : MicUiState.NoMic;
            bool micLive = micState == MicUiState.Live;
            Texture2D micTex = micLive ? _texMicOn : _texMicOff;
            string micLabel = MicStatusResolver.ToDisplayLabel(micState);
            Color micCol = micLive
                ? ColRecRed
                : (micState == MicUiState.Linking || micState == MicUiState.Muted ? ColAmber : ColDimWhite);
            float tx = safeL + 24f * sc;
            if (micTex != null)
            {
                GUI.DrawTexture(new Rect(tx, safeT + 51f * sc, 20f * sc, 20f * sc), micTex, ScaleMode.ScaleToFit);
                tx += 24f * sc;
            }
            DrawShadowed(new Rect(tx, safeT + 50f * sc, 220f * sc, 24f * sc), micLabel, _subStyle, micCol);

            if (netState != null && (MatchPhase)netState.CurrentPhase.Value == MatchPhase.ExitCountdown)
            {
                float rem = Mathf.Max(0f, netState.ExitCountdownRemaining.Value);
                string banner = $"EXIT SEALING: {rem:00.0}s";
                float bw = 420f * sc;
                DrawShadowed(new Rect((Screen.width - bw) * 0.5f, safeT + 10f * sc, bw, 44f * sc), banner, _titleStyle, ColAmber);
            }

            if (vivox != null && vivox.ShowMicPromptNotice)
            {
                float pw = 560f * sc;
                DrawShadowed(new Rect((Screen.width - pw) * 0.5f, Screen.height - 90f * sc, pw, 36f * sc),
                    "ALLOW MIC FOR 3D PROXIMITY VOICE (MUTED LISTENER IF DENIED)", _subStyle, ColAmber);
            }

            if (!string.IsNullOrEmpty(DisconnectNotice))
            {
                UnlistedUiSkin.ClearFrost();
                UnlistedUiSkin.Shared.DrawStopBlueBackdrop(Screen.width, Screen.height);
                DrawShadowed(new Rect(safeL, safeT + 120f * sc, 800f * sc, 56f * sc), DisconnectNotice, _titleStyle, ColPhosphor);
            }
        }

        private void DrawHub(float x, float yBase, float w, float h, float sc, float bh, float gap, UnlistedSessionManager session)
        {
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            float splitW = w * 0.48f;
            UnlistedUiSkin.RequestFrost(new Rect(0f, 0f, splitW, h), 0f, 0.56f, 1.35f);
            Color prev = GUI.color;
            GUI.color = new Color(0.055f, 0.052f, 0.042f, 0.46f);
            GUI.DrawTexture(new Rect(0f, 0f, splitW, h), skin.White);
            GUI.color = prev;

            float colW = splitW - x * 1.4f;
            float y = yBase + 66f * sc;

            DrawShadowed(new Rect(x, y, colW, 44f * sc), "MULTIPLAYER (2-6P)", _titleStyle, ColPhosphor);
            y += 62f * sc;

            bool busy = session != null && session.IsBusy;
            if (!busy && skin.ButtonGlowingAmber(new Rect(x, y, colW, bh * 1.15f), "CREATE LOBBY", _labelStyle))
                OnCreateLobbyRequested?.Invoke(session != null ? session.PendingMode : UnlistedMultiplayerMode.Separated);
            else if (busy)
                GUI.Box(new Rect(x, y, colW, bh * 1.15f), "CREATING...", skin.BoxDarkCard);
            y += bh * 1.15f + gap;

            if (GUI.Button(new Rect(x, y, colW, bh * 1.15f), "JOIN BY CODE", skin.BoxDarkCard) && !busy)
            {
                CurrentScreen = MpScreen.JoinCode;
                DisconnectNotice = string.Empty;
            }
            y += bh * 1.15f + gap;

            if (GUI.Button(new Rect(x, y, 160f * sc, bh * 0.90f), "◄  BACK", skin.BtnDarkStyle))
                OnCloseToMainMenu?.Invoke();

            if (session != null && !string.IsNullOrEmpty(session.LastError))
                DrawShadowed(new Rect(x, y + bh + 16f * sc, colW, 30f * sc), session.LastError, _subStyle, ColAmber);
            else if (session != null)
                DrawShadowed(new Rect(x, y + bh + 16f * sc, colW, 30f * sc), session.StatusMessage, _subStyle, ColDimWhite);
        }

        private void DrawJoinCode(float x, float yBase, float w, float h, float sc, float bh, float gap, UnlistedSessionManager session)
        {
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            float pw = Mathf.Min(580f * sc, w * 0.62f);
            float ph = 360f * sc;
            Rect card = new Rect((w - pw) * 0.5f, (h - ph) * 0.5f, pw, ph);
            UnlistedUiSkin.RequestFrost(card, 18f * sc, 0.58f, 1.4f);
            GUI.Box(card, GUIContent.none, skin.BoxGlassCard);

            float pad = 32f * sc;
            float colW = pw - pad * 2f;
            float cx = card.x + pad;
            float y = card.y + 28f * sc;

            DrawShadowed(new Rect(cx, y, colW, 42f * sc), "JOIN BY TAPE CODE", _titleStyle, ColPhosphor);
            y += 58f * sc;

            string displayCode = string.IsNullOrEmpty(JoinCodeInput) ? "______" : JoinCodeInput.PadRight(6, '_');
            if (GUI.Button(new Rect(cx, y, colW, bh * 1.25f), "CODE:   " + displayCode, skin.BoxAmberCard))
                _kb = TouchScreenKeyboard.Open(JoinCodeInput, TouchScreenKeyboardType.ASCIICapable, false, false, false, false, "6-CHAR CODE");
            if (_kb != null)
            {
                if (_kb.status == TouchScreenKeyboard.Status.Visible || _kb.status == TouchScreenKeyboard.Status.Done)
                {
                    if (session != null) JoinCodeInput = session.NormalizeCode(_kb.text);
                }
                if (_kb.status == TouchScreenKeyboard.Status.Done || _kb.status == TouchScreenKeyboard.Status.Canceled)
                    _kb = null;
            }
            y += bh * 1.25f + gap;

            bool busy = session != null && session.IsBusy;
            if (!busy && skin.ButtonGlowingAmber(new Rect(cx, y, colW * 0.58f, bh), "CONNECT", _labelStyle))
                OnJoinByCodeRequested?.Invoke(JoinCodeInput);
            else if (busy)
                GUI.Box(new Rect(cx, y, colW * 0.58f, bh), "CONNECTING...", skin.BoxDarkCard);

            if (GUI.Button(new Rect(cx + colW * 0.62f, y, colW * 0.38f, bh), "◄  BACK", skin.BtnDarkStyle))
                CurrentScreen = MpScreen.Hub;

            if (session != null && !string.IsNullOrEmpty(session.LastError))
                DrawShadowed(new Rect(cx, y + bh + 14f * sc, colW, 30f * sc), session.LastError, _subStyle, ColAmber);
            else if (session != null)
                DrawShadowed(new Rect(cx, y + bh + 14f * sc, colW, 30f * sc), session.StatusMessage, _subStyle, ColDimWhite);
        }

        private void DrawLobbyRoom(float x, float safeR, float yBase, float w, float h, float sc, float bh, float gap, UnlistedSessionManager session, UnlistedMatchNetworkState netState, UnlistedVivoxProximity vivox)
        {
            // Exact match to approved SQUAD LOBBY (2-6P) frosted liquid-glass card + 3x2 grid + dashed EMPTY SLOTS!
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            bool isHost = session != null && session.IsHost;
            string code = session != null ? session.JoinCode : "------";

            float pw = Mathf.Min(1180f * sc, safeR - x);
            float ph = Mathf.Min(650f * sc, h * 0.88f);
            float px = (w - pw) * 0.5f;
            float py = (h - ph) * 0.5f;
            Rect card = new Rect(px, py, pw, ph);
            UnlistedUiSkin.RequestFrost(card, 20f * sc, 0.58f, 1.45f);
            GUI.Box(card, GUIContent.none, skin.BoxGlassCard);

            float pad = 32f * sc;
            float innerW = pw - pad * 2f;
            float y = py + 24f * sc;

            if (Event.current != null && Event.current.type == EventType.Repaint && _copiedToastTimer > 0f)
                _copiedToastTimer = Mathf.Max(0f, _copiedToastTimer - Time.unscaledDeltaTime);
            DrawShadowed(new Rect(px + pad, y, 520f * sc, 48f * sc), "SQUAD LOBBY (2-6P)", _titleStyle, ColPhosphor);
            string codeBtnLabel = _copiedToastTimer > 0f ? "COPIED!" : $"ROOM CODE: {code}";
            if (GUI.Button(new Rect(px + pw - pad - 360f * sc, y, 360f * sc, 50f * sc), codeBtnLabel, skin.BtnAmberOutlineStyle))
            {
                GUIUtility.systemCopyBuffer = code;
                _copiedToastTimer = 1.6f;
            }
            y += 62f * sc;

            // Segmented mode bar (SEPARATED | MIMIC | BLACKOUT) — Host direct tap, Clients read-only
            UnlistedMultiplayerMode mode = netState != null ? (UnlistedMultiplayerMode)netState.ActiveMode.Value : UnlistedMultiplayerMode.Separated;
            Rect modePill = new Rect(px + pad, y, 520f * sc, 44f * sc);
            GUI.Box(modePill, GUIContent.none, skin.PillDarkStyle);
            if (isHost)
            {
                Rect segSep = new Rect(modePill.x, modePill.y, 182f * sc, modePill.height);
                Rect segMim = new Rect(modePill.x + 182f * sc, modePill.y, 126f * sc, modePill.height);
                Rect segBlk = new Rect(modePill.x + 308f * sc, modePill.y, 212f * sc, modePill.height);

                if (GUI.Button(segSep, GUIContent.none, GUIStyle.none))
                    OnSelectModeRequested?.Invoke(UnlistedMultiplayerMode.Separated);
                if (GUI.Button(segMim, GUIContent.none, GUIStyle.none))
                    OnSelectModeRequested?.Invoke(UnlistedMultiplayerMode.Mimic);
                if (GUI.Button(segBlk, GUIContent.none, GUIStyle.none))
                    OnSelectModeRequested?.Invoke(UnlistedMultiplayerMode.Blackout);
            }
            DrawShadowed(new Rect(modePill.x + 22f * sc, modePill.y, 158f * sc, modePill.height), "SEPARATED", _subStyle, mode == UnlistedMultiplayerMode.Separated ? ColPhosphor : ColDimWhite);
            DrawShadowed(new Rect(modePill.x + 182f * sc, modePill.y, 18f * sc, modePill.height), "|", _subStyle, ColDimWhite);
            DrawShadowed(new Rect(modePill.x + 204f * sc, modePill.y, 102f * sc, modePill.height), "MIMIC", _subStyle, mode == UnlistedMultiplayerMode.Mimic ? ColPhosphor : ColDimWhite);
            DrawShadowed(new Rect(modePill.x + 308f * sc, modePill.y, 18f * sc, modePill.height), "|", _subStyle, ColDimWhite);
            DrawShadowed(new Rect(modePill.x + 330f * sc, modePill.y, 166f * sc, modePill.height), "BLACKOUT", _subStyle, mode == UnlistedMultiplayerMode.Blackout ? ColPhosphor : ColDimWhite);

            Rect activeUnderline = mode == UnlistedMultiplayerMode.Separated
                ? new Rect(modePill.x + 20f * sc, modePill.yMax - 5f * sc, 150f * sc, 3f * sc)
                : mode == UnlistedMultiplayerMode.Mimic
                    ? new Rect(modePill.x + 202f * sc, modePill.yMax - 5f * sc, 94f * sc, 3f * sc)
                    : new Rect(modePill.x + 328f * sc, modePill.yMax - 5f * sc, 166f * sc, 3f * sc);
            Color prevLine = GUI.color;
            GUI.color = UnlistedUiSkin.ColAmberBright;
            GUI.DrawTexture(activeUnderline, skin.White);
            GUI.color = prevLine;
            y += 60f * sc;

            // Exact 3x2 grid of unit cards & dashed EMPTY SLOT cards
            int sessionPlayerCount = (session != null && session.ActiveSession != null && session.ActiveSession.Players != null)
                ? session.ActiveSession.Players.Count : 0;
            int ngoCount = (netState != null && netState.Roster != null) ? netState.Roster.Count : 0;
            int displayCount = ngoCount > 0 ? ngoCount : sessionPlayerCount;
            ulong localCid = NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : ulong.MaxValue;

            float gGap = 18f * sc;
            float slotW = (innerW - gGap * 2f) / 3f;
            float slotH = Mathf.Clamp((ph - 258f * sc) * 0.5f, 118f * sc, 152f * sc);

            for (int i = 0; i < 6; i++)
            {
                int col = i % 3;
                int row = i / 3;
                Rect sr = new Rect(px + pad + col * (slotW + gGap), y + row * (slotH + gGap), slotW, slotH);

                if (ngoCount > 0 && i < ngoCount)
                {
                    PlayerRosterEntry e = netState.Roster[i];
                    GUI.Box(sr, GUIContent.none, skin.BoxDarkCard);
                    DrawShadowed(new Rect(sr.x + 18f * sc, sr.y + 18f * sc, sr.width - 32f * sc, 30f * sc), e.Callsign.ToString(), _labelStyle, ColPhosphor);
                    string roleTxt = e.IsHost ? "HOST  ·  READY" : (e.IsReady ? "·  READY" : "·  WAITING");
                    DrawShadowed(new Rect(sr.x + 18f * sc, sr.y + 52f * sc, sr.width - 32f * sc, 24f * sc), roleTxt, _subStyle, e.IsHost ? UnlistedUiSkin.ColAmberBright : ColDimWhite);

                    bool isLocalCard = e.ClientId == localCid;
                    MicUiState cardMic = (isLocalCard && vivox != null) ? vivox.GetLocalMicUiState() : (MicUiState)e.MicStatus;
                    bool speaking = vivox != null && vivox.IsSlotSpeaking(e.SlotIndex);

                    Color prevDot = GUI.color;
                    GUI.color = speaking
                        ? new Color(0.32f, 0.92f, 0.48f, 1f)
                        : (cardMic == MicUiState.Live
                            ? new Color(UnlistedUiSkin.ColAmberBright.r, UnlistedUiSkin.ColAmberBright.g, UnlistedUiSkin.ColAmberBright.b, 0.85f)
                            : new Color(0.60f, 0.58f, 0.52f, 0.25f));
                    GUI.DrawTexture(new Rect(sr.x + 18f * sc, sr.y + 82f * sc, 12f * sc, 12f * sc), skin.AmberDot);
                    GUI.color = prevDot;

                    string micCardTxt = speaking ? "SPEAKING" : MicStatusResolver.ToDisplayLabel(cardMic);
                    Color micCardCol = speaking
                        ? new Color(0.45f, 0.95f, 0.58f, 1f)
                        : (cardMic == MicUiState.Live ? ColPhosphor : (cardMic == MicUiState.Linking || cardMic == MicUiState.Muted ? ColAmber : ColDimWhite));
                    DrawShadowed(new Rect(sr.x + 36f * sc, sr.y + 76f * sc, sr.width - 48f * sc, 24f * sc), micCardTxt, _subStyle, micCardCol);
                }
                else if (i < sessionPlayerCount)
                {
                    string pid = session.ActiveSession.Players[i].Id;
                    bool slotHost = session.ActiveSession.Host != null && pid == session.ActiveSession.Host;
                    GUI.Box(sr, GUIContent.none, skin.BoxDarkCard);
                    DrawShadowed(new Rect(sr.x + 18f * sc, sr.y + 18f * sc, sr.width - 32f * sc, 30f * sc), $"UNIT {(i + 1):00}", _labelStyle, ColPhosphor);
                    DrawShadowed(new Rect(sr.x + 18f * sc, sr.y + 52f * sc, sr.width - 32f * sc, 24f * sc), slotHost ? "HOST  ·  LINKED" : "·  LINKED", _subStyle, slotHost ? UnlistedUiSkin.ColAmberBright : ColDimWhite);
                    DrawShadowed(new Rect(sr.x + 18f * sc, sr.y + 76f * sc, sr.width - 32f * sc, 24f * sc), "·  SYNCING...", _subStyle, ColDimWhite);
                }
                else
                {
                    GUI.Box(sr, "EMPTY SLOT", skin.BoxDashedSlot);
                }
            }

            // Bottom divider + action bar matching screenshot pixel-for-pixel
            float footY = py + ph - 66f * sc;
            Color prev = GUI.color;
            GUI.color = new Color(0.45f, 0.43f, 0.39f, 0.35f);
            GUI.DrawTexture(new Rect(px + pad, footY - 14f * sc, innerW, 1.5f), skin.White);
            GUI.color = prev;

            float abH = 52f * sc;
            float ax = px + pad;
            if (isHost)
            {
                bool canStart = displayCount >= 2;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                canStart = displayCount >= 1;
#endif
                if (canStart)
                {
                    if (skin.ButtonGlowingAmber(new Rect(ax, footY - 4f * sc, 232f * sc, abH), displayCount >= 2 ? "START TAPE" : "START SOLO", _labelStyle))
                        OnStartTapeRequested?.Invoke();
                }
                else
                {
                    GUI.Box(new Rect(ax, footY - 4f * sc, 260f * sc, abH), "WAITING 2+ UNITS", skin.BtnDarkStyle);
                }
                ax += 280f * sc;
            }
            else
            {
                if (GUI.Button(new Rect(ax, footY - 4f * sc, 168f * sc, abH), LocalReady ? "READY ✓" : "READY", LocalReady ? skin.BtnAmberOutlineStyle : skin.BtnDarkStyle))
                    OnToggleReadyRequested?.Invoke();
                ax += 186f * sc;
            }

            MicUiState localMic = vivox != null ? vivox.GetLocalMicUiState() : MicUiState.NoMic;
            string micBtnLabel = MicStatusResolver.ToDisplayLabel(localMic);
            if (GUI.Button(new Rect(ax, footY - 4f * sc, 220f * sc, abH), micBtnLabel, localMic == MicUiState.Live ? skin.BtnAmberOutlineStyle : skin.BtnDarkStyle))
                OnToggleMicRequested?.Invoke();

            if (GUI.Button(new Rect(px + pw - pad - 154f * sc, footY - 4f * sc, 154f * sc, abH), "LEAVE", skin.BtnDarkStyle))
                OnLeaveLobbyRequested?.Invoke();
        }

        private void DrawLoadingOverlay(float w, float h, float sc, UnlistedMatchNetworkState netState)
        {
            UnlistedUiSkin.ClearFrost();
            UnlistedUiSkin.Shared.DrawStopBlueBackdrop(w, h);
            int seed = netState != null ? netState.MapSeed.Value : 0;
            DrawShadowed(new Rect(w * 0.1f, h * 0.42f, w * 0.8f, 48f * sc),
                $"LOADING TAPE  SEED: {seed:X8}...", _titleStyle, ColPhosphor);
        }

        private void DrawStopSummary(float x, float yBase, float w, float h, float sc, float bh, float gap, UnlistedSessionManager session, UnlistedMatchNetworkState netState)
        {
            UnlistedUiSkin.ClearFrost();
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            skin.DrawStopBlueBackdrop(w, h);
            float y = yBase + 40f * sc;

            UnlistedMultiplayerMode mode = netState != null ? (UnlistedMultiplayerMode)netState.ActiveMode.Value : UnlistedMultiplayerMode.Separated;
            int seed = netState != null ? netState.MapSeed.Value : 0;
            string mName = mode == UnlistedMultiplayerMode.Separated ? "SEPARATED" :
                           mode == UnlistedMultiplayerMode.Mimic ? "MIMIC" : "BLACKOUT";

            DrawShadowed(new Rect(x, y, 800f * sc, 42f * sc), $"STOP ■   {mName}   SEED: {seed:X8}", _titleStyle, ColPhosphor);
            y += 58f * sc;

            int escaped = 0, missing = 0, total = 0;
            if (netState != null) netState.GetSummaryCounts(out escaped, out missing, out total);
            DrawShadowed(new Rect(x, y, 700f * sc, 30f * sc), $"SQUAD {escaped}/{total} ESCAPED   ·   {missing} MISSING", _labelStyle, UnlistedUiSkin.ColAmberBright);
            y += 42f * sc;

            if (netState != null && netState.Roster != null)
            {
                for (int i = 0; i < netState.Roster.Count; i++)
                {
                    PlayerRosterEntry e = netState.Roster[i];
                    string status = e.IsEscaped ? "ESCAPED" : "MISSING";
                    DrawShadowed(new Rect(x, y, 520f * sc, 28f * sc), $"{e.Callsign}  ...  {status}", _labelStyle, e.IsEscaped ? ColPhosphor : UnlistedUiSkin.ColRecRed);
                    y += 30f * sc;
                }
            }

            y += 32f * sc;
            bool isHost = session != null && session.IsHost;
            if (isHost && skin.ButtonGlowingAmber(new Rect(x, y, 220f * sc, 46f * sc), "PLAY AGAIN", _labelStyle))
                OnPlayAgainRequested?.Invoke();
            if (GUI.Button(new Rect(x + (isHost ? 238f : 0f) * sc, y, 190f * sc, 46f * sc), "EXIT", skin.BtnDarkStyle))
                OnLeaveLobbyRequested?.Invoke();
        }

        private void DrawShadowed(Rect r, string text, GUIStyle style, Color fg)
        {
            Color prev = style.normal.textColor;
            style.normal.textColor = ColOffBlack;
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, style);
            style.normal.textColor = fg;
            GUI.Label(r, text, style);
            style.normal.textColor = prev;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;
            _texMicOn = Resources.Load<Texture2D>("UI/Hi8/mic_on");
            _texMicOff = Resources.Load<Texture2D>("UI/Hi8/mic_off");

            _titleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _labelStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _subStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
        }

        private void ScaleFonts(float sc)
        {
            UnlistedUiSkin.Shared.ApplyScale(sc);
            _titleStyle.fontSize = Mathf.RoundToInt(34f * sc);
            _labelStyle.fontSize = Mathf.RoundToInt(22f * sc);
            _subStyle.fontSize = Mathf.RoundToInt(18f * sc);
        }
    }
}
