using System;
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
        public event Action OnStartTapeRequested;
        public event Action OnPlayAgainRequested;

        public MpScreen CurrentScreen { get; set; } = MpScreen.Closed;
        public string JoinCodeInput { get; set; } = string.Empty;
        public string DisconnectNotice { get; set; } = string.Empty;
        public bool LocalReady { get; set; }

        private TouchScreenKeyboard _kb;
        private bool _stylesReady;
        private Texture2D _texWhite;
        private Texture2D _texStopBlue;
        private Texture2D _texMicOn;
        private Texture2D _texMicOff;
        private GUIStyle _titleStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _btnActiveStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _codeStyle;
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

        public void RenderInMatchHudExtras(UnlistedMatchNetworkState netState, UnlistedVivoxProximity vivox, bool localPlayerDown, float sc, float safeL, float safeT)
        {
            EnsureStyles();
            ScaleFonts(sc);

            if (localPlayerDown)
            {
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texStopBlue);
                DrawShadowed(new Rect(safeL, safeT + 60f * sc, 720f * sc, 50f * sc), "SIGNAL LOST — MISSING", _titleStyle, ColRecRed);
                DrawShadowed(new Rect(safeL, safeT + 116f * sc, 720f * sc, 34f * sc), "WAITING FOR SQUAD TO ESCAPE OR FALL...", _labelStyle, ColPhosphor);
                if (GUI.Button(new Rect(safeL, safeT + 172f * sc, 220f * sc, 56f * sc), "LEAVE TAPE", _btnStyle))
                    OnLeaveLobbyRequested?.Invoke();
                return;
            }

            // Subtle corner Hi8 mic indicator with crisp extracted icon
            bool micLive = vivox != null && vivox.MicPermissionGranted && !vivox.IsMicMuted && vivox.IsConnected;
            Texture2D micTex = micLive ? _texMicOn : _texMicOff;
            string micLabel = micLive ? "MIC ● LIVE" : "MIC OFF";
            float tx = safeL + 24f * sc;
            if (micTex != null)
            {
                GUI.DrawTexture(new Rect(tx, safeT + 51f * sc, 20f * sc, 20f * sc), micTex, ScaleMode.ScaleToFit);
                tx += 24f * sc;
            }
            DrawShadowed(new Rect(tx, safeT + 50f * sc, 180f * sc, 24f * sc), micLabel, _subStyle, micLive ? ColRecRed : ColDimWhite);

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
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texStopBlue);
                DrawShadowed(new Rect(safeL, safeT + 120f * sc, 800f * sc, 56f * sc), DisconnectNotice, _titleStyle, ColPhosphor);
            }
        }

        private void DrawHub(float x, float yBase, float w, float h, float sc, float bh, float gap, UnlistedSessionManager session)
        {
            DrawShade(w * 0.50f, h);
            float colW = Mathf.Min(520f * sc, w * 0.42f);
            float y = yBase + 66f * sc;

            DrawShadowed(new Rect(x, y, colW, 40f * sc), "MULTIPLAYER (2-6P)", _titleStyle, ColPhosphor);
            y += 52f * sc;

            bool busy = session != null && session.IsBusy;
            if (GUI.Button(new Rect(x, y, colW, bh * 1.15f), busy ? "  ...  CREATING..." : "  ►  CREATE LOBBY", busy ? _btnStyle : _btnActiveStyle) && !busy)
                OnCreateLobbyRequested?.Invoke(session != null ? session.PendingMode : UnlistedMultiplayerMode.Separated);
            y += bh * 1.15f + gap;

            if (GUI.Button(new Rect(x, y, colW, bh * 1.15f), "     JOIN BY CODE", _btnStyle) && !busy)
            {
                CurrentScreen = MpScreen.JoinCode;
                DisconnectNotice = string.Empty;
            }
            y += bh * 1.15f + gap;

            if (GUI.Button(new Rect(x, y, colW * 0.55f, bh), "◄  BACK", _btnStyle))
                OnCloseToMainMenu?.Invoke();

            if (session != null && !string.IsNullOrEmpty(session.LastError))
                DrawShadowed(new Rect(x, y + bh + 16f * sc, colW, 30f * sc), session.LastError, _subStyle, ColAmber);
            else if (session != null)
                DrawShadowed(new Rect(x, y + bh + 16f * sc, colW, 30f * sc), "STATUS: " + session.StatusMessage, _subStyle, ColDimWhite);
        }

        private void DrawJoinCode(float x, float yBase, float w, float h, float sc, float bh, float gap, UnlistedSessionManager session)
        {
            DrawShade(w * 0.55f, h);
            float colW = Mathf.Min(560f * sc, w * 0.46f);
            float y = yBase + 66f * sc;

            DrawShadowed(new Rect(x, y, colW, 40f * sc), "JOIN BY TAPE CODE", _titleStyle, ColPhosphor);
            y += 54f * sc;

            string displayCode = string.IsNullOrEmpty(JoinCodeInput) ? "______" : JoinCodeInput.PadRight(6, '_');
            if (GUI.Button(new Rect(x, y, colW, bh * 1.25f), "CODE:  " + displayCode, _btnStyle))
            {
                _kb = TouchScreenKeyboard.Open(JoinCodeInput, TouchScreenKeyboardType.ASCIICapable, false, false, false, false, "6-CHAR CODE");
            }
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
            if (GUI.Button(new Rect(x, y, colW, bh * 1.15f), busy ? "  ...  CONNECTING..." : "  ►  CONNECT", busy ? _btnStyle : _btnActiveStyle) && !busy)
                OnJoinByCodeRequested?.Invoke(JoinCodeInput);
            y += bh * 1.15f + gap;

            if (GUI.Button(new Rect(x, y, colW * 0.55f, bh), "◄  BACK", _btnStyle))
                CurrentScreen = MpScreen.Hub;

            if (session != null && !string.IsNullOrEmpty(session.LastError))
                DrawShadowed(new Rect(x, y + bh + 14f * sc, colW, 30f * sc), session.LastError, _subStyle, ColAmber);
            else if (session != null)
                DrawShadowed(new Rect(x, y + bh + 14f * sc, colW, 30f * sc), session.StatusMessage, _subStyle, ColDimWhite);
        }

        private void DrawLobbyRoom(float x, float safeR, float yBase, float w, float h, float sc, float bh, float gap, UnlistedSessionManager session, UnlistedMatchNetworkState netState, UnlistedVivoxProximity vivox)
        {
            DrawShade(w, h);
            bool isHost = session != null && session.IsHost;
            string code = session != null ? session.JoinCode : "------";
            float y = yBase + 26f * sc;

            DrawShadowed(new Rect(x, y, 520f * sc, 54f * sc), "CODE: " + code, _codeStyle, ColAmber);
            if (GUI.Button(new Rect(x + 480f * sc, y + 6f * sc, 180f * sc, bh * 0.85f), "COPY CODE", _btnStyle))
                GUIUtility.systemCopyBuffer = code;
            y += 68f * sc;

            UnlistedMultiplayerMode mode = netState != null ? (UnlistedMultiplayerMode)netState.ActiveMode.Value : UnlistedMultiplayerMode.Separated;
            string modeTitle = mode == UnlistedMultiplayerMode.Separated ? "MODE: SEPARATED" :
                               mode == UnlistedMultiplayerMode.Mimic ? "MODE: MIMIC" : "MODE: BLACKOUT";

            if (isHost)
            {
                if (GUI.Button(new Rect(x, y, 360f * sc, bh), modeTitle + "  ↻", _btnActiveStyle))
                    OnCycleModeRequested?.Invoke();
            }
            else
            {
                GUI.Box(new Rect(x, y, 360f * sc, bh), modeTitle, _btnStyle);
            }

            bool micOn = vivox != null && vivox.MicPermissionGranted && !vivox.IsMicMuted;
            if (GUI.Button(new Rect(x + 374f * sc, y, 220f * sc, bh), micOn ? "MIC: ON ●" : "MIC: MUTE", micOn ? _btnActiveStyle : _btnStyle))
                OnToggleMicRequested?.Invoke();
            y += bh + gap;

            // Live sync status readout for instant two-phone diagnostics
            int sessionPlayerCount = (session != null && session.ActiveSession != null && session.ActiveSession.Players != null)
                ? session.ActiveSession.Players.Count : 0;
            int ngoCount = (netState != null && netState.Roster != null) ? netState.Roster.Count : 0;
            string roleTag = isHost ? "HOST" : "CLIENT";
            string ngoTag = netState != null ? "NGO:UP" : "NGO:WAIT";
            string voxTag = vivox == null ? "VOX:OFF" : (vivox.IsConnected ? "VOX:LIVE" : (vivox.IsConnecting ? "VOX:CONN" : "VOX:IDLE"));
            DrawShadowed(new Rect(x, y, 640f * sc, 24f * sc),
                $"{roleTag}  ·  {ngoTag}  ·  P:{Mathf.Max(ngoCount, sessionPlayerCount)}/6  ·  {voxTag}", _subStyle, ColDimWhite);
            y += 28f * sc;

            // 6-slot squad roster (prefers live NGO Roster, falls back immediately to ISession.Players so clients NEVER see empty lobby!)
            int displayCount = ngoCount > 0 ? ngoCount : sessionPlayerCount;
            for (int i = 0; i < 6; i++)
            {
                string rowText;
                Color rowColor = ColDimWhite;
                if (ngoCount > 0 && i < ngoCount)
                {
                    PlayerRosterEntry e = netState.Roster[i];
                    string tag = e.IsHost ? "[HOST]" : (e.IsReady ? "READY" : "WAITING");
                    string micTag = e.MicGranted ? "MIC" : "NO-MIC";
                    rowText = $"{e.Callsign}  {tag}  ·  {micTag}";
                    rowColor = e.IsReady ? ColPhosphor : ColAmber;
                }
                else if (i < sessionPlayerCount)
                {
                    string pid = session.ActiveSession.Players[i].Id;
                    bool slotHost = session.ActiveSession.Host != null && pid == session.ActiveSession.Host;
                    string tag = slotHost ? "[HOST]" : "LINKED";
                    rowText = $"UNIT {(i + 1):00}  {tag}  ·  SESSION";
                    rowColor = ColPhosphor;
                }
                else
                {
                    rowText = $"UNIT {(i + 1):00}  —  EMPTY SLOT";
                }
                DrawShadowed(new Rect(x, y, 560f * sc, 28f * sc), rowText, _labelStyle, rowColor);
                y += 30f * sc;
            }

            y += 12f * sc;
            if (!isHost)
            {
                if (GUI.Button(new Rect(x, y, 250f * sc, bh), LocalReady ? "UNREADY" : "READY", LocalReady ? _btnActiveStyle : _btnStyle))
                    OnToggleReadyRequested?.Invoke();
            }
            else
            {
                bool canStart = displayCount >= 2;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                canStart = displayCount >= 1; // DEV SOLO MP TEST support!
#endif
                if (canStart)
                {
                    if (GUI.Button(new Rect(x, y, 280f * sc, bh), displayCount >= 2 ? "► START TAPE" : "► DEV SOLO MP TEST", _btnActiveStyle))
                        OnStartTapeRequested?.Invoke();
                }
                else
                {
                    GUI.Box(new Rect(x, y, 280f * sc, bh), "WAITING FOR 2+ UNITS", _btnStyle);
                }
            }

            if (GUI.Button(new Rect(safeR - 200f * sc, y, 200f * sc, bh), "LEAVE", _btnStyle))
                OnLeaveLobbyRequested?.Invoke();
        }

        private void DrawLoadingOverlay(float w, float h, float sc, UnlistedMatchNetworkState netState)
        {
            GUI.DrawTexture(new Rect(0f, 0f, w, h), _texStopBlue);
            int seed = netState != null ? netState.MapSeed.Value : 0;
            DrawShadowed(new Rect(w * 0.1f, h * 0.4f, w * 0.8f, 48f * sc),
                $"LOADING TAPE  SEED: {seed:X8}...", _titleStyle, ColPhosphor);
        }

        private void DrawStopSummary(float x, float yBase, float w, float h, float sc, float bh, float gap, UnlistedSessionManager session, UnlistedMatchNetworkState netState)
        {
            GUI.DrawTexture(new Rect(0f, 0f, w, h), _texStopBlue);
            float y = yBase + 40f * sc;

            UnlistedMultiplayerMode mode = netState != null ? (UnlistedMultiplayerMode)netState.ActiveMode.Value : UnlistedMultiplayerMode.Separated;
            int seed = netState != null ? netState.MapSeed.Value : 0;
            string mName = mode == UnlistedMultiplayerMode.Separated ? "SEPARATED" :
                           mode == UnlistedMultiplayerMode.Mimic ? "MIMIC" : "BLACKOUT";

            DrawShadowed(new Rect(x, y, 800f * sc, 42f * sc), $"STOP ■   {mName}   SEED: {seed:X8}", _titleStyle, ColPhosphor);
            y += 54f * sc;

            int escaped = 0, missing = 0, total = 0;
            if (netState != null) netState.GetSummaryCounts(out escaped, out missing, out total);
            DrawShadowed(new Rect(x, y, 700f * sc, 30f * sc), $"ESCAPED: {escaped} / {total}   |   MISSING: {missing} / {total}", _labelStyle, ColAmber);
            y += 42f * sc;

            if (netState != null && netState.Roster != null)
            {
                for (int i = 0; i < netState.Roster.Count; i++)
                {
                    PlayerRosterEntry e = netState.Roster[i];
                    string status = e.IsEscaped ? "ESCAPED" : "MISSING";
                    DrawShadowed(new Rect(x, y, 520f * sc, 28f * sc), $"{e.Callsign}  ...  {status}", _labelStyle, e.IsEscaped ? ColPhosphor : ColRecRed);
                    y += 30f * sc;
                }
            }

            y += 28f * sc;
            bool isHost = session != null && session.IsHost;
            if (isHost)
            {
                if (GUI.Button(new Rect(x, y, 320f * sc, bh), "PLAY AGAIN (HOST)", _btnActiveStyle))
                    OnPlayAgainRequested?.Invoke();
                y += bh + gap;
            }
            if (GUI.Button(new Rect(x, y, 320f * sc, bh), "RETURN TO TAPE MENU", _btnStyle))
                OnLeaveLobbyRequested?.Invoke();
        }

        private void DrawShade(float width, float height)
        {
            Color prev = GUI.color;
            GUI.color = new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.78f);
            GUI.DrawTexture(new Rect(0f, 0f, width, height), _texWhite);
            GUI.color = prev;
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
            _texWhite = MakeSolid(Color.white);
            _texStopBlue = MakeSolid(ColStopBlue);
            _texMicOn = Resources.Load<Texture2D>("UI/Hi8/mic_on");
            _texMicOff = Resources.Load<Texture2D>("UI/Hi8/mic_off");

            _titleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _codeStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _labelStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _subStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };

            _btnStyle = new GUIStyle(GUI.skin.box) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(16, 12, 0, 0) };
            _btnStyle.normal.background = MakeSolid(new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.65f));
            _btnStyle.normal.textColor = ColPhosphor;

            _btnActiveStyle = new GUIStyle(_btnStyle);
            _btnActiveStyle.normal.background = MakeSolid(new Color(ColAmber.r, ColAmber.g, ColAmber.b, 0.42f));
            _btnActiveStyle.normal.textColor = ColPhosphor;
        }

        private void ScaleFonts(float sc)
        {
            _titleStyle.fontSize = Mathf.RoundToInt(28f * sc);
            _codeStyle.fontSize = Mathf.RoundToInt(36f * sc);
            _labelStyle.fontSize = Mathf.RoundToInt(17f * sc);
            _subStyle.fontSize = Mathf.RoundToInt(13f * sc);
            _btnStyle.fontSize = Mathf.RoundToInt(16f * sc);
            _btnActiveStyle.fontSize = Mathf.RoundToInt(16f * sc);
        }

        private static Texture2D MakeSolid(Color c)
        {
            Texture2D t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }
    }
}
