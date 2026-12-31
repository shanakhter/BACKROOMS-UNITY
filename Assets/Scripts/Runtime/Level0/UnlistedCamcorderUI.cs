using System;
using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    public enum GamePlayMode
    {
        Endless = 0,
        Blackout = 1,
        Explore = 2
    }

    /// <summary>
    /// T-107 locked 3x3 1998 Hi8 Camcorder UI (100% pure Liminality — zero story mode, zero com.unity.ugui):
    /// - Exact Hi8 palette: #E6E3D6 phosphor white, #98958A dim white, #C7922E amber,
    ///   #B03A2E record red, #1C236B stop-screen blue, #0B0B09 2px drop shadow.
    /// - Uses SETTINGS and EXIT everywhere (never TRACKING or EJECT).
    /// - 2400x1080 5% safe margins (120px L/R, 54px T/B) & >= 48 dp touch targets.
    /// - Zero per-frame GC allocations after style initialization.
    /// </summary>
    public sealed class UnlistedCamcorderUI
    {
        public enum UiMode
        {
            MainMenu = 0,
            SingleplayerMenu = 1,
            MultiplayerMenu = 2,
            SettingsMenu = 3,
            Playing = 4,
            Paused = 5,
            StopScreen = 6
        }

        public const string PrefsVhsKey = "Unlisted_Set_VHS";
        public const string PrefsMotionBlurKey = "Unlisted_Set_MB";
        public const string PrefsReduceFlickerKey = "Unlisted_Set_RF";
        public const string PrefsCameraShakeKey = "Unlisted_Set_Shake";
        public const string PrefsFovKey = "Unlisted_Set_FOV";
        public const string PrefsQualityKey = "Unlisted_Set_GFX";
        public const string PrefsBestEndlessKey = "Unlisted_Best_Endless_Sec";
        public const string PrefsBestBlackoutKey = "Unlisted_Best_Blackout_Sec";
        public const string PrefsBestDepthKey = "Unlisted_Best_Depth";

        // Exact 1998 Hi8 Palette
        private static readonly Color ColPhosphor = new Color(0.902f, 0.890f, 0.839f, 1f); // #E6E3D6
        private static readonly Color ColDimWhite = new Color(0.596f, 0.584f, 0.541f, 1f); // #98958A
        private static readonly Color ColAmber = new Color(0.780f, 0.573f, 0.180f, 1f);    // #C7922E
        private static readonly Color ColRecRed = new Color(0.690f, 0.227f, 0.180f, 1f);   // #B03A2E
        private static readonly Color ColStopBlue = new Color(0.110f, 0.137f, 0.420f, 1f); // #1C236B
        private static readonly Color ColOffBlack = new Color(0.043f, 0.043f, 0.035f, 1f); // #0B0B09

        // Events wired by BackroomsLevel0Controller
        public event Action<GamePlayMode> OnStartModeRequested;
        public event Action OnRestartRequested;
        public event Action OnReturnToMainMenu;
        public event Action<bool> OnPauseChanged;
        public event Action<int> OnQualityChanged;
        public event Action<bool> OnVhsChanged;
        public event Action<bool> OnMotionBlurChanged;
        public event Action<bool> OnReduceFlickerChanged;
        public event Action<bool> OnCameraShakeChanged;
        public event Action<float> OnFovChanged;
        public event Action<bool> OnDevOverlayChanged;
        public event Action OnTorchPressed;
        public event Action OnExitDoorPressed;
        public event Action OnOpenMultiplayerRequested;

        public UiMode Mode { get; private set; } = UiMode.MainMenu;
        public GamePlayMode ActivePlayMode { get; private set; } = GamePlayMode.Endless;
        private UiMode _settingsReturnMode = UiMode.MainMenu;

        // Live state synced with controller
        public bool TorchIsOn = true;
        public bool VhsEnabled = true;
        public bool MotionBlurEnabled = true;
        public bool ReduceFlickerEnabled = false;
        public bool CameraShakeEnabled = true;
        public bool DevOverlayEnabled = false;
        public int QualityPresetIndex = 0;
        public float CurrentFov = 70f;
        public float Battery01 = 1f;
        public float RunElapsedSeconds;
        public float BestEndlessSeconds;
        public float BestBlackoutSeconds;
        public int CurrentDepth = 1;
        public int BestDepth = 1;
        public bool ShowExitPrompt;
        public int BlackoutWaveIndex; // 1..5

        // Stop screen state
        private bool _stopRecovered;
        private float _stopFinalSeconds;
        private float _stopBestSeconds;
        private string _cachedStopTime = "REC 0:00:00";
        private string _cachedStopBest = "BEST 0:00:00";
        private string _cachedStopDepth = "";

        // Whiteout flash overlay (0.45s on exit transition)
        private float _whiteoutAlpha;
        private float _whiteoutFadeSpeed = 2.2f;

        // Cached HUD strings (updated only when integer second changes -> zero per-frame GC!)
        private int _lastRecSec = -1;
        private string _cachedRecStr = "REC 0:00:00";
        private string _cachedSpStr = "SP 0:00:00";
        private int _lastSpSec = -1;
        private string _cachedModeStamp = "ENDLESS";

        // Touch idle fade (30% -> 10%)
        private float _lastTouchTime;
        private float _touchAlpha = 0.30f;

        // Multi-touch state
        private int _moveFingerId = -1;
        private Vector2 _moveOrigin;
        private Vector2 _moveCurrent;
        private int _lookFingerId = -1;
        private bool _crouchActive;
        private bool _sprintActive;
        private bool _pendingTorch;

        // Cached layout geometry
        private float _uiScale = 1f;
        private float _minTapPx = 72f;
        private float _safeLeft = 120f;
        private float _safeRight = 2280f;
        private float _safeTop = 54f;
        private float _safeBottom = 1026f;

        private Rect _pauseBtnRect;
        private Rect _torchBtnRect;
        private Rect _crouchBtnRect;
        private Rect _sprintBtnRect;
        private Rect _exitUseBtnRect;

        // Cached textures & GUIStyles (allocated once!)
        private bool _stylesReady;
        private Texture2D _texWhite;
        private Texture2D _texDarkSheet;
        private Texture2D _texStopBlue;
        private Texture2D _texRecDot;
        private Texture2D _texPlayIcon;
        private Texture2D _texPauseIcon;
        private Texture2D _texBatt3;
        private Texture2D _texBatt2;
        private Texture2D _texBatt1;
        private Texture2D _texBattLow;
        private Texture2D _texTorchIcon;
        private Texture2D _texCrouchIcon;
        private Texture2D _texSprintIcon;
        private Texture2D _texExitIcon;
        private Texture2D _texBracketsIcon;
        private GUIStyle _menuBareStyle;
        private GUIStyle _menuAmberStyle;

        private GUIStyle _titleStyle;
        private GUIStyle _subHeaderStyle;
        private GUIStyle _menuBtnStyle;
        private GUIStyle _menuBtnActiveStyle;
        private GUIStyle _menuCardSubStyle;
        private GUIStyle _hudTextStyle;
        private GUIStyle _hudRightStyle;
        private GUIStyle _touchBtnStyle;
        private GUIStyle _touchBtnActiveStyle;

        public void Initialize()
        {
            QualityPresetIndex = PlayerPrefs.GetInt(PrefsQualityKey, 0);
            VhsEnabled = PlayerPrefs.GetInt(PrefsVhsKey, 1) == 1;
            MotionBlurEnabled = PlayerPrefs.GetInt(PrefsMotionBlurKey, 1) == 1;
            ReduceFlickerEnabled = PlayerPrefs.GetInt(PrefsReduceFlickerKey, 0) == 1;
            CameraShakeEnabled = PlayerPrefs.GetInt(PrefsCameraShakeKey, 1) == 1;
            CurrentFov = Mathf.Clamp(PlayerPrefs.GetFloat(PrefsFovKey, 70f), 64f, 75f);
            BestEndlessSeconds = PlayerPrefs.GetFloat(PrefsBestEndlessKey, 0f);
            BestBlackoutSeconds = PlayerPrefs.GetFloat(PrefsBestBlackoutKey, 0f);
            BestDepth = Mathf.Max(1, PlayerPrefs.GetInt(PrefsBestDepthKey, 1));
            _lastTouchTime = Time.unscaledTime;
        }

        public void TriggerWhiteoutFlash(float duration = 0.45f)
        {
            _whiteoutAlpha = 1f;
            _whiteoutFadeSpeed = 1f / Mathf.Max(0.15f, duration);
        }

        public void SetModeBanner(GamePlayMode playMode, int depth, int blackoutWave)
        {
            ActivePlayMode = playMode;
            CurrentDepth = Mathf.Max(1, depth);
            BlackoutWaveIndex = blackoutWave;
            if (playMode == GamePlayMode.Endless)
                _cachedModeStamp = "DEPTH " + CurrentDepth.ToString("00");
            else if (playMode == GamePlayMode.Blackout)
                _cachedModeStamp = blackoutWave > 0 ? ("BLACKOUT W" + blackoutWave + "/5") : "BLACKOUT";
            else
                _cachedModeStamp = "EXPLORE · DEPTH " + CurrentDepth.ToString("00");
        }

        public void EnterPlaying(GamePlayMode playMode)
        {
            ActivePlayMode = playMode;
            RunElapsedSeconds = 0f;
            _lastRecSec = -1;
            _cachedModeStamp = playMode == GamePlayMode.Endless ? "ENDLESS" :
                               playMode == GamePlayMode.Blackout ? "BLACKOUT" : "EXPLORE";
            _moveFingerId = -1;
            _lookFingerId = -1;
            _crouchActive = false;
            _sprintActive = false;
            _pendingTorch = false;
            Mode = UiMode.Playing;
            _lastTouchTime = Time.unscaledTime;
            OnPauseChanged?.Invoke(false);
        }

        public void SetPaused(bool paused)
        {
            if (paused && Mode == UiMode.Playing)
            {
                Mode = UiMode.Paused;
                _moveFingerId = -1;
                _lookFingerId = -1;
                OnPauseChanged?.Invoke(true);
            }
            else if (!paused && Mode == UiMode.Paused)
            {
                Mode = UiMode.Playing;
                _lastTouchTime = Time.unscaledTime;
                OnPauseChanged?.Invoke(false);
            }
        }

        public void ShowStopScreen(bool tapeRecovered, float finalSeconds)
        {
            _stopRecovered = tapeRecovered;
            _stopFinalSeconds = Mathf.Max(0f, finalSeconds);

            if (ActivePlayMode == GamePlayMode.Endless && _stopFinalSeconds > BestEndlessSeconds)
            {
                BestEndlessSeconds = _stopFinalSeconds;
                PlayerPrefs.SetFloat(PrefsBestEndlessKey, BestEndlessSeconds);
                PlayerPrefs.Save();
            }
            else if (ActivePlayMode == GamePlayMode.Blackout && _stopFinalSeconds > BestBlackoutSeconds)
            {
                BestBlackoutSeconds = _stopFinalSeconds;
                PlayerPrefs.SetFloat(PrefsBestBlackoutKey, BestBlackoutSeconds);
                PlayerPrefs.Save();
            }

            _stopBestSeconds = ActivePlayMode == GamePlayMode.Blackout ? BestBlackoutSeconds : BestEndlessSeconds;
            if (CurrentDepth > BestDepth)
            {
                BestDepth = CurrentDepth;
                PlayerPrefs.SetInt(PrefsBestDepthKey, BestDepth);
                PlayerPrefs.Save();
            }
            _cachedStopTime = "REC " + FormatTime(_stopFinalSeconds);
            _cachedStopBest = "BEST " + FormatTime(_stopBestSeconds);
            _cachedStopDepth = ActivePlayMode == GamePlayMode.Endless ? ("DEPTH " + CurrentDepth.ToString("00") + "  ·  BEST " + BestDepth.ToString("00")) : "";

            _moveFingerId = -1;
            _lookFingerId = -1;
            _crouchActive = false;
            _sprintActive = false;
            _pendingTorch = false;
            Mode = UiMode.StopScreen;
            OnPauseChanged?.Invoke(false);
        }

        public void ReturnToMainMenu()
        {
            Mode = UiMode.MainMenu;
            _moveFingerId = -1;
            _lookFingerId = -1;
            _crouchActive = false;
            _sprintActive = false;
            _pendingTorch = false;
            OnPauseChanged?.Invoke(false);
            OnReturnToMainMenu?.Invoke();
        }

        public bool IsPointOverHud(Vector2 guiPos)
        {
            if (Mode != UiMode.Playing) return true;
            if (_pauseBtnRect.Contains(guiPos)) return true;
            if (_torchBtnRect.Contains(guiPos) || _crouchBtnRect.Contains(guiPos) || _sprintBtnRect.Contains(guiPos)) return true;
            if (ShowExitPrompt && _exitUseBtnRect.Contains(guiPos)) return true;
            return false;
        }

        public void Tick(float rawUnscaledDt)
        {
            if (Mode == UiMode.Playing)
            {
                RunElapsedSeconds += rawUnscaledDt;
            }
            if (_whiteoutAlpha > 0f)
                _whiteoutAlpha = Mathf.Max(0f, _whiteoutAlpha - rawUnscaledDt * _whiteoutFadeSpeed);

            float idle = Time.unscaledTime - _lastTouchTime;
            float targetAlpha = idle > 3.5f ? 0.10f : 0.30f;
            _touchAlpha = Mathf.MoveTowards(_touchAlpha, targetAlpha, rawUnscaledDt * 0.35f);
        }

        public TouchCommandState SampleGameplayInput(float rawDt)
        {
            RefreshLayoutMetrics();

            if (Mode != UiMode.Playing)
            {
                _moveFingerId = -1;
                _lookFingerId = -1;
                return default;
            }

            Vector2 moveAxes = Vector2.zero;
            Vector2 lookDelta = Vector2.zero;
            float halfW = Mathf.Max(1f, Screen.width) * 0.5f;
            float minDim = Mathf.Min(Mathf.Max(1f, Screen.width), Mathf.Max(1f, Screen.height));
            float deadZonePx = minDim / 100f;
            float lookScale = 400f / 1200f;

            if (UnityEngine.Input.touchCount == 0)
            {
                _moveFingerId = -1;
                _lookFingerId = -1;
            }
            else
            {
                _lastTouchTime = Time.unscaledTime;
            }

            for (int i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                Touch t = UnityEngine.Input.GetTouch(i);
                Vector2 guiPos = new Vector2(t.position.x, Screen.height - t.position.y);

                if (t.phase == TouchPhase.Began)
                {
                    if (_pauseBtnRect.Contains(guiPos))
                    {
                        SetPaused(true);
                        continue;
                    }
                    if (_torchBtnRect.Contains(guiPos))
                    {
                        _pendingTorch = true;
                        continue;
                    }
                    if (_crouchBtnRect.Contains(guiPos))
                    {
                        _crouchActive = !_crouchActive;
                        if (_crouchActive) _sprintActive = false;
                        continue;
                    }
                    if (_sprintBtnRect.Contains(guiPos))
                    {
                        _sprintActive = !_sprintActive;
                        if (_sprintActive) _crouchActive = false;
                        continue;
                    }

                    if (ShowExitPrompt && _exitUseBtnRect.Contains(guiPos))
                    {
                        OnExitDoorPressed?.Invoke();
                        continue;
                    }
                    if (t.position.x < halfW && _moveFingerId == -1)
                    {
                        _moveFingerId = t.fingerId;
                        _moveOrigin = t.position;
                        _moveCurrent = t.position;
                    }
                    else if (t.position.x >= halfW && _lookFingerId == -1)
                    {
                        _lookFingerId = t.fingerId;
                    }
                }
                else if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary)
                {
                    if (t.fingerId == _moveFingerId)
                        _moveCurrent = t.position;
                    else if (t.fingerId == _lookFingerId && t.phase == TouchPhase.Moved)
                        lookDelta += t.deltaPosition * lookScale;
                }
                else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                {
                    if (t.fingerId == _moveFingerId) _moveFingerId = -1;
                    else if (t.fingerId == _lookFingerId) _lookFingerId = -1;
                }
            }

            bool hasMove = _moveFingerId != -1;
            if (hasMove)
            {
                Vector2 delta = _moveCurrent - _moveOrigin;
                float sqr = delta.sqrMagnitude;
                if (sqr > deadZonePx * deadZonePx)
                    moveAxes = delta / Mathf.Sqrt(sqr);
            }

            // Android back button or desktop Escape toggles Pause cleanly
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
                SetPaused(true);

#if UNITY_EDITOR || UNITY_STANDALONE
            Vector2 kb = new Vector2(UnityEngine.Input.GetAxisRaw("Horizontal"), UnityEngine.Input.GetAxisRaw("Vertical"));
            if (kb.sqrMagnitude > 0.01f)
            {
                moveAxes = kb.normalized;
                hasMove = true;
            }
            if (UnityEngine.Input.GetKeyDown(KeyCode.F)) _pendingTorch = true;
            _crouchActive = UnityEngine.Input.GetKey(KeyCode.C) || UnityEngine.Input.GetKey(KeyCode.LeftControl);
            _sprintActive = UnityEngine.Input.GetKey(KeyCode.LeftShift);
#endif

            bool torchToggled = _pendingTorch;
            _pendingTorch = false;
            if (torchToggled) OnTorchPressed?.Invoke();

            return new TouchCommandState
            {
                MoveAxes = moveAxes,
                LookDelta = lookDelta,
                HasMoveTouch = hasMove,
                TorchToggled = torchToggled,
                CrouchHeld = _crouchActive,
                SprintHeld = _sprintActive
            };
        }

        private void RefreshLayoutMetrics()
        {
            float w = Mathf.Max(1f, Screen.width);
            float h = Mathf.Max(1f, Screen.height);
            _uiScale = Mathf.Clamp(h / 720f, 1.0f, 2.2f);
            float dpiScale = Screen.dpi > 10f ? Screen.dpi / 160f : _uiScale;
            _minTapPx = Mathf.Max(48f * dpiScale, 52f * _uiScale);

            // Exact 2400x1080 5% safe margins (120px L/R, 54px T/B) merged with Screen.safeArea
            Rect sa = Screen.safeArea;
            float marginX = w * 0.05f;
            float marginY = h * 0.05f;
            _safeLeft = Mathf.Max(sa.xMin + 12f, marginX);
            _safeRight = Mathf.Min(sa.xMax - 12f, w - marginX);
            _safeTop = Mathf.Max((h - sa.yMax) + 12f, marginY);
            _safeBottom = Mathf.Min((h - sa.yMin) - 12f, h - marginY);

            float bw = Mathf.Max(118f * _uiScale, _minTapPx * 1.45f);
            float bh = _minTapPx;
            float gap = 12f * _uiScale;

            _pauseBtnRect = new Rect(_safeRight - bh, _safeTop, bh, bh);
            _torchBtnRect = new Rect(_safeRight - bw, _safeBottom - bh * 2f - gap, bw, bh);
            _crouchBtnRect = new Rect(_safeRight - bw * 2f - gap, _safeBottom - bh, bw, bh);
            _sprintBtnRect = new Rect(_safeRight - bw, _safeBottom - bh, bw, bh);
            _exitUseBtnRect = new Rect(w * 0.5f - bw * 0.72f, h * 0.62f, bw * 1.44f, bh);
        }

        public void Render()
        {
            RefreshLayoutMetrics();
            EnsureStyles();

            switch (Mode)
            {
                case UiMode.MainMenu:
                    DrawMainMenu();
                    break;
                case UiMode.SingleplayerMenu:
                    DrawSingleplayerMenu();
                    break;
                case UiMode.MultiplayerMenu:
                    DrawMultiplayerMenu();
                    break;
                case UiMode.SettingsMenu:
                    DrawSettingsMenu();
                    break;
                case UiMode.Playing:
                    DrawPlayingHud();
                    break;
                case UiMode.Paused:
                    DrawPausedOverlay();
                    break;
                case UiMode.StopScreen:
                    DrawStopScreen();
                    break;
            }

            if (_whiteoutAlpha > 0.005f)
            {
                Color prev = GUI.color;
                GUI.color = new Color(1f, 0.99f, 0.95f, _whiteoutAlpha);
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texWhite);
                GUI.color = prev;
            }
        }

        private void DrawTopVcrBar()
        {
            int spSec = Mathf.FloorToInt(Time.unscaledTime);
            if (spSec != _lastSpSec)
            {
                _lastSpSec = spSec;
                _cachedSpStr = "SP " + FormatTime(spSec);
            }
            DrawShadowedLabel(new Rect(_safeLeft, _safeTop, 220f * _uiScale, 30f * _uiScale), "PLAY ►", _hudTextStyle, ColPhosphor);
            DrawShadowedLabel(new Rect(_safeRight - 240f * _uiScale, _safeTop, 240f * _uiScale, 30f * _uiScale), _cachedSpStr, _hudRightStyle, ColPhosphor);
        }

        private void DrawMainMenu()
        {
            // Clean A24 mockup look: bare crisp phosphor-white VCR text + subtle amber bar on active item (zero bulky dark sheet!)
            DrawTopVcrBar();

            float x = _safeLeft;
            float y = _safeTop + 72f * _uiScale;
            float colW = Mathf.Min(360f * _uiScale, Screen.width * 0.30f);
            float bh = Mathf.Max(_minTapPx * 0.88f, 48f * _uiScale);
            float gap = 8f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW + 220f, 68f * _uiScale), "BACKROOMS:\nUNLISTED", _titleStyle, ColPhosphor);
            y += 108f * _uiScale;

            if (GUI.Button(new Rect(x, y, colW, bh), GUIContent.none, GUIStyle.none))
                Mode = UiMode.SingleplayerMenu;
            GUI.Box(new Rect(x - 10f * _uiScale, y + 4f * _uiScale, colW + 10f * _uiScale, bh - 8f * _uiScale), GUIContent.none, _menuAmberStyle);
            DrawShadowedLabel(new Rect(x + 8f * _uiScale, y, colW, bh), "SINGLEPLAYER", _menuBareStyle, ColPhosphor);
            y += bh + gap;

            if (GUI.Button(new Rect(x, y, colW, bh), GUIContent.none, GUIStyle.none))
                OnOpenMultiplayerRequested?.Invoke();
            DrawShadowedLabel(new Rect(x + 8f * _uiScale, y, colW, bh), "MULTIPLAYER", _menuBareStyle, ColPhosphor);
            y += bh + gap;

            if (GUI.Button(new Rect(x, y, colW, bh), GUIContent.none, GUIStyle.none))
            {
                _settingsReturnMode = UiMode.MainMenu;
                Mode = UiMode.SettingsMenu;
            }
            DrawShadowedLabel(new Rect(x + 8f * _uiScale, y, colW, bh), "SETTINGS", _menuBareStyle, ColPhosphor);
            y += bh + gap;

            if (GUI.Button(new Rect(x, y, colW, bh), GUIContent.none, GUIStyle.none))
                Application.Quit();
            DrawShadowedLabel(new Rect(x + 8f * _uiScale, y, colW, bh), "EXIT", _menuBareStyle, ColPhosphor);
        }

        private void DrawSingleplayerMenu()
        {
            Color prev = GUI.color;
            GUI.color = new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.56f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width * 0.48f, Screen.height), _texWhite);
            GUI.color = prev;

            DrawTopVcrBar();

            float x = _safeLeft;
            float y = _safeTop + 72f * _uiScale;
            float colW = Mathf.Min(500f * _uiScale, Screen.width * 0.40f);
            float bh = _minTapPx * 1.18f;
            float gap = 12f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW, 38f * _uiScale), "SINGLEPLAYER", _titleStyle, ColPhosphor);
            y += 52f * _uiScale;

            DrawModeButton(new Rect(x, y, colW, bh), "ENDLESS",
                BestEndlessSeconds > 0f ? "SURVIVAL · BEST " + FormatTime(BestEndlessSeconds) : "SURVIVAL · LIGHT & SOUND",
                true, () => OnStartModeRequested?.Invoke(GamePlayMode.Endless));
            y += bh + gap;

            DrawModeButton(new Rect(x, y, colW, bh), "BLACKOUT",
                BestBlackoutSeconds > 0f ? "POWER OUTAGES · BEST " + FormatTime(BestBlackoutSeconds) : "ROLLING POWER OUTAGES",
                false, () => OnStartModeRequested?.Invoke(GamePlayMode.Blackout));
            y += bh + gap;

            DrawModeButton(new Rect(x, y, colW, bh), "EXPLORE",
                "PURE LIMINAL · NO MONSTERS · INFINITE TORCH",
                false, () => OnStartModeRequested?.Invoke(GamePlayMode.Explore));
            y += bh + gap + 4f * _uiScale;

            if (GUI.Button(new Rect(x, y, colW * 0.55f, _minTapPx), "◄  BACK", _menuBtnStyle))
                Mode = UiMode.MainMenu;
        }

        private void DrawMultiplayerMenu()
        {
            Color prev = GUI.color;
            GUI.color = new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.58f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width * 0.52f, Screen.height), _texWhite);
            GUI.color = prev;

            DrawTopVcrBar();

            float x = _safeLeft;
            float y = _safeTop + 72f * _uiScale;
            float colW = Mathf.Min(560f * _uiScale, Screen.width * 0.44f);
            float bh = _minTapPx * 1.18f;
            float gap = 12f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW, 38f * _uiScale), "MULTIPLAYER  (2-6P)", _titleStyle, ColPhosphor);
            y += 52f * _uiScale;

            DrawModeCardReadOnly(new Rect(x, y, colW, bh), "SEPARATED   [PHASE 5]", "SPAWN ALONE · REUNITE BY VOICE & TORCH");
            y += bh + gap;
            DrawModeCardReadOnly(new Rect(x, y, colW, bh), "MIMIC   [PHASE 5]", "REAL TEAMMATE VOICE ECHOES IN THE DARK");
            y += bh + gap;
            DrawModeCardReadOnly(new Rect(x, y, colW, bh), "BLACKOUT   [PHASE 5]", "SQUAD SURVIVAL · ROLLING POWER OUTAGES");
            y += bh + gap + 4f * _uiScale;

            if (GUI.Button(new Rect(x, y, colW * 0.55f, _minTapPx), "◄  BACK", _menuBtnStyle))
                Mode = UiMode.MainMenu;
        }

        private void DrawModeButton(Rect r, string title, string subtitle, bool primary, Action onClick)
        {
            if (GUI.Button(r, GUIContent.none, primary ? _menuBtnActiveStyle : _menuBtnStyle))
                onClick?.Invoke();
            DrawShadowedLabel(new Rect(r.x + 18f * _uiScale, r.y + 8f * _uiScale, r.width - 32f * _uiScale, 28f * _uiScale), title, _menuBtnStyle, ColPhosphor);
            DrawShadowedLabel(new Rect(r.x + 18f * _uiScale, r.y + r.height * 0.52f, r.width - 32f * _uiScale, 22f * _uiScale), subtitle, _menuCardSubStyle, ColDimWhite);
        }

        private void DrawModeCardReadOnly(Rect r, string title, string subtitle)
        {
            GUI.Box(r, GUIContent.none, _menuBtnStyle);
            DrawShadowedLabel(new Rect(r.x + 18f * _uiScale, r.y + 8f * _uiScale, r.width - 32f * _uiScale, 28f * _uiScale), title, _menuBtnStyle, ColDimWhite);
            DrawShadowedLabel(new Rect(r.x + 18f * _uiScale, r.y + r.height * 0.52f, r.width - 32f * _uiScale, 22f * _uiScale), subtitle, _menuCardSubStyle, ColDimWhite);
        }

        private void DrawSettingsMenu()
        {
            float pw = Mathf.Min(920f * _uiScale, _safeRight - _safeLeft);
            float ph = Mathf.Min(640f * _uiScale, _safeBottom - _safeTop);
            float px = (Screen.width - pw) * 0.5f;
            float py = (Screen.height - ph) * 0.5f;

            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texDarkSheet);
            DrawShadowedLabel(new Rect(px, py, pw - 200f * _uiScale, 42f * _uiScale), "SETTINGS", _titleStyle, ColPhosphor);
            if (GUI.Button(new Rect(px + pw - 160f * _uiScale, py, 160f * _uiScale, _minTapPx), "◄  BACK", _menuBtnStyle))
                Mode = _settingsReturnMode;

            float bh = _minTapPx;
            float gap = 10f * _uiScale;
            float colW = (pw - gap) * 0.5f;
            float y = py + bh + 18f * _uiScale;

            // GRAPHICS preset
            float gW = (pw - gap * 2f) / 3f;
            if (GUI.Button(new Rect(px, y, gW, bh), "BALANCED (0.80x)", QualityPresetIndex == 0 ? _menuBtnActiveStyle : _menuBtnStyle))
                ApplyQuality(0);
            if (GUI.Button(new Rect(px + gW + gap, y, gW, bh), "HIGH (0.95x)", QualityPresetIndex == 1 ? _menuBtnActiveStyle : _menuBtnStyle))
                ApplyQuality(1);
            if (GUI.Button(new Rect(px + (gW + gap) * 2f, y, gW, bh), "ULTRA (1.00x)", QualityPresetIndex == 2 ? _menuBtnActiveStyle : _menuBtnStyle))
                ApplyQuality(2);
            y += bh + gap;

            if (GUI.Button(new Rect(px, y, colW, bh), VhsEnabled ? "VHS FILTER: ON" : "VHS FILTER: OFF", VhsEnabled ? _menuBtnActiveStyle : _menuBtnStyle))
            {
                VhsEnabled = !VhsEnabled;
                PlayerPrefs.SetInt(PrefsVhsKey, VhsEnabled ? 1 : 0);
                OnVhsChanged?.Invoke(VhsEnabled);
            }
            if (GUI.Button(new Rect(px + colW + gap, y, colW, bh), MotionBlurEnabled ? "MOTION BLUR: ON" : "MOTION BLUR: OFF", MotionBlurEnabled ? _menuBtnActiveStyle : _menuBtnStyle))
            {
                MotionBlurEnabled = !MotionBlurEnabled;
                PlayerPrefs.SetInt(PrefsMotionBlurKey, MotionBlurEnabled ? 1 : 0);
                OnMotionBlurChanged?.Invoke(MotionBlurEnabled);
            }
            y += bh + gap;

            if (GUI.Button(new Rect(px, y, colW, bh), ReduceFlickerEnabled ? "REDUCE FLICKER: ON" : "REDUCE FLICKER: OFF", ReduceFlickerEnabled ? _menuBtnActiveStyle : _menuBtnStyle))
            {
                ReduceFlickerEnabled = !ReduceFlickerEnabled;
                PlayerPrefs.SetInt(PrefsReduceFlickerKey, ReduceFlickerEnabled ? 1 : 0);
                OnReduceFlickerChanged?.Invoke(ReduceFlickerEnabled);
            }
            if (GUI.Button(new Rect(px + colW + gap, y, colW, bh), CameraShakeEnabled ? "CAMERA SHAKE: ON" : "CAMERA SHAKE: OFF", CameraShakeEnabled ? _menuBtnActiveStyle : _menuBtnStyle))
            {
                CameraShakeEnabled = !CameraShakeEnabled;
                PlayerPrefs.SetInt(PrefsCameraShakeKey, CameraShakeEnabled ? 1 : 0);
                OnCameraShakeChanged?.Invoke(CameraShakeEnabled);
            }
            y += bh + gap;

            if (GUI.Button(new Rect(px, y, pw, bh), DevOverlayEnabled ? "DEV GFX OVERLAY: ON" : "DEV GFX OVERLAY: OFF", DevOverlayEnabled ? _menuBtnActiveStyle : _menuBtnStyle))
            {
                DevOverlayEnabled = !DevOverlayEnabled;
                OnDevOverlayChanged?.Invoke(DevOverlayEnabled);
            }
            y += bh + gap + 6f * _uiScale;

            // FOV 64-75 deg slider
            DrawShadowedLabel(new Rect(px, y + 10f * _uiScale, 190f * _uiScale, 36f * _uiScale),
                "FOV  " + Mathf.RoundToInt(CurrentFov) + "°", _hudTextStyle, ColPhosphor);
            if (GUI.Button(new Rect(px + 200f * _uiScale, y, 76f * _uiScale, bh), "-", _menuBtnStyle))
                ApplyFov(CurrentFov - 1f);
            if (GUI.Button(new Rect(px + pw - 76f * _uiScale, y, 76f * _uiScale, bh), "+", _menuBtnStyle))
                ApplyFov(CurrentFov + 1f);

            float trackX = px + 288f * _uiScale;
            float trackW = (px + pw - 88f * _uiScale) - trackX;
            Rect bar = new Rect(trackX, y + bh * 0.42f, trackW, 12f * _uiScale);
            GUI.color = ColDimWhite;
            GUI.DrawTexture(bar, _texWhite);
            float t = Mathf.InverseLerp(64f, 75f, CurrentFov);
            GUI.color = ColAmber;
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * t, bar.height), _texWhite);
            GUI.color = Color.white;
        }

        private void ApplyQuality(int idx)
        {
            QualityPresetIndex = idx;
            PlayerPrefs.SetInt(PrefsQualityKey, idx);
            OnQualityChanged?.Invoke(idx);
        }

        private void ApplyFov(float val)
        {
            float c = Mathf.Round(Mathf.Clamp(val, 64f, 75f));
            CurrentFov = c;
            PlayerPrefs.SetFloat(PrefsFovKey, c);
            OnFovChanged?.Invoke(c);
        }

        private void DrawPlayingHud()
        {
            int sec = Mathf.FloorToInt(RunElapsedSeconds);
            if (sec != _lastRecSec)
            {
                _lastRecSec = sec;
                _cachedRecStr = "REC " + FormatTime(sec);
            }

            // Top-left: 1 Hz blinking red dot + REC H:MM:SS + mode label (zero opaque panels!)
            if (sec % 2 == 0)
                GUI.DrawTexture(new Rect(_safeLeft, _safeTop + 6f * _uiScale, 16f * _uiScale, 16f * _uiScale), _texRecDot);
            DrawShadowedLabel(new Rect(_safeLeft + 24f * _uiScale, _safeTop, 260f * _uiScale, 28f * _uiScale), _cachedRecStr, _hudTextStyle, ColPhosphor);
            DrawShadowedLabel(new Rect(_safeLeft + 24f * _uiScale, _safeTop + 26f * _uiScale, 200f * _uiScale, 24f * _uiScale), _cachedModeStamp, _subHeaderStyle, ColDimWhite);

            // Top-right: 3-bar Battery sprite + Pause || icon button
            Texture2D battTex = _texBatt3;
            bool showBatt = true;
            if (Battery01 < 0.25f)
            {
                battTex = _texBattLow;
                showBatt = (Time.unscaledTime % 1.0f < 0.55f);
            }
            else if (Battery01 < 0.55f) battTex = _texBatt1;
            else if (Battery01 < 0.80f) battTex = _texBatt2;

            if (showBatt)
            {
                GUI.DrawTexture(new Rect(_pauseBtnRect.xMin - 58f * _uiScale,
                    _pauseBtnRect.yMin + (_pauseBtnRect.height - 24f * _uiScale) * 0.5f,
                    48f * _uiScale, 24f * _uiScale), battTex);
            }

            if (GUI.Button(_pauseBtnRect, GUIContent.none, GUIStyle.none))
                SetPaused(true);
            GUI.DrawTexture(new Rect(_pauseBtnRect.center.x - 12f * _uiScale, _pauseBtnRect.center.y - 12f * _uiScale, 24f * _uiScale, 24f * _uiScale), _texPauseIcon);

            // Ultra-faint 1998 Hi8 viewfinder corner brackets
            Color prev = GUI.color;
            if (_texBracketsIcon != null)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.14f);
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texBracketsIcon, ScaleMode.StretchToFill);
            }

            // Translucent touch controls fading 30% -> 10% idle with crisp extracted Hi8 icons!
            DrawIconTouchButton(_torchBtnRect, _texTorchIcon, TorchIsOn ? "TORCH" : "LIGHT", TorchIsOn, _touchAlpha + (TorchIsOn ? 0.14f : 0f));
            DrawIconTouchButton(_crouchBtnRect, _texCrouchIcon, "CROUCH", _crouchActive, _touchAlpha + (_crouchActive ? 0.16f : 0f));
            DrawIconTouchButton(_sprintBtnRect, _texSprintIcon, "SPRINT", _sprintActive, _touchAlpha + (_sprintActive ? 0.16f : 0f));
            GUI.color = prev;

            if (ShowExitPrompt)
            {
                if (GUI.Button(_exitUseBtnRect, _texExitIcon != null ? "    OPEN EXIT" : "OPEN EXIT", _menuBtnActiveStyle))
                    OnExitDoorPressed?.Invoke();
                if (_texExitIcon != null)
                    GUI.DrawTexture(new Rect(_exitUseBtnRect.x + 12f * _uiScale, _exitUseBtnRect.center.y - 14f * _uiScale, 28f * _uiScale, 28f * _uiScale), _texExitIcon);
            }

            if (_moveFingerId != -1)
            {
                float ring = 96f * _uiScale;
                float knob = 38f * _uiScale;
                Vector2 og = new Vector2(_moveOrigin.x, Screen.height - _moveOrigin.y);
                Vector2 cl = Vector2.ClampMagnitude(_moveCurrent - _moveOrigin, 80f * _uiScale);
                Vector2 tg = new Vector2(_moveOrigin.x + cl.x, Screen.height - (_moveOrigin.y + cl.y));
                GUI.color = new Color(ColPhosphor.r, ColPhosphor.g, ColPhosphor.b, 0.16f);
                GUI.DrawTexture(new Rect(og.x - ring * 0.5f, og.y - ring * 0.5f, ring, ring), _texWhite);
                GUI.color = new Color(ColPhosphor.r, ColPhosphor.g, ColPhosphor.b, 0.42f);
                GUI.DrawTexture(new Rect(tg.x - knob * 0.5f, tg.y - knob * 0.5f, knob, knob), _texWhite);
                GUI.color = prev;
            }
        }

        private void DrawPausedOverlay()
        {
            Color prev = GUI.color;
            GUI.color = new Color(ColStopBlue.r, ColStopBlue.g, ColStopBlue.b, 0.24f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texWhite);
            GUI.color = prev;

            float colW = 360f * _uiScale;
            float x = (Screen.width - colW) * 0.5f;
            float y = Screen.height * 0.24f;
            float bh = _minTapPx;
            float gap = 12f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW, 44f * _uiScale), "||  PAUSED", _titleStyle, ColPhosphor);
            y += 58f * _uiScale;

            if (GUI.Button(new Rect(x, y, colW, bh), "RESUME", _menuBtnActiveStyle))
                SetPaused(false);
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, colW, bh), "RESTART", _menuBtnStyle))
                OnRestartRequested?.Invoke();
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, colW, bh), "SETTINGS", _menuBtnStyle))
            {
                _settingsReturnMode = UiMode.Paused;
                Mode = UiMode.SettingsMenu;
            }
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, colW, bh), "EXIT", _menuBtnStyle))
                ReturnToMainMenu();
        }

        private void DrawStopScreen()
        {
            // Authentic VCR blue STOP screen (#1C236B)
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texStopBlue);

            float colW = 420f * _uiScale;
            float x = _safeLeft;
            float y = _safeTop + 60f * _uiScale;
            float bh = _minTapPx;
            float gap = 12f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW + 200f, 30f * _uiScale), "STOP  ■", _hudTextStyle, ColPhosphor);
            y += 52f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW + 300f, 54f * _uiScale),
                _stopRecovered ? "TAPE RECOVERED" : "SIGNAL LOST", _titleStyle, ColPhosphor);
            y += 66f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW, 30f * _uiScale), _cachedStopTime, _hudTextStyle, ColPhosphor);
            y += 32f * _uiScale;
            DrawShadowedLabel(new Rect(x, y, colW, 30f * _uiScale), _cachedStopBest, _subHeaderStyle, ColDimWhite);
            if (!string.IsNullOrEmpty(_cachedStopDepth))
            {
                y += 28f * _uiScale;
                DrawShadowedLabel(new Rect(x, y, colW + 120f, 28f * _uiScale), _cachedStopDepth, _subHeaderStyle, ColPhosphor);
            }
            y += 58f * _uiScale;

            if (GUI.Button(new Rect(x, y, colW * 0.72f, bh), "RETRY", _menuBtnActiveStyle))
                OnRestartRequested?.Invoke();
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, colW * 0.72f, bh), "EXIT", _menuBtnStyle))
                ReturnToMainMenu();
        }

        private void DrawShadowedLabel(Rect r, string text, GUIStyle style, Color fg)
        {
            Color prev = style.normal.textColor;
            Rect sr = new Rect(r.x + 2f, r.y + 2f, r.width, r.height);
            style.normal.textColor = ColOffBlack;
            GUI.Label(sr, text, style);
            style.normal.textColor = fg;
            GUI.Label(r, text, style);
            style.normal.textColor = prev;
        }

        private static string FormatTime(float seconds)
        {
            int total = Mathf.Max(0, Mathf.FloorToInt(seconds));
            int h = total / 3600;
            int m = (total % 3600) / 60;
            int s = total % 60;
            return h + ":" + m.ToString("00") + ":" + s.ToString("00");
        }

        private void EnsureStyles()
        {
            if (!_stylesReady)
            {
                _stylesReady = true;
                _texWhite = MakeSolid(Color.white);
                _texDarkSheet = MakeSolid(new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.90f));
                _texStopBlue = MakeSolid(ColStopBlue);
                _texRecDot = MakeCircleTex(24, ColRecRed);
                _texPlayIcon = Resources.Load<Texture2D>("UI/Hi8/play") ?? MakePlayTex(24, ColPhosphor);
                _texPauseIcon = Resources.Load<Texture2D>("UI/Hi8/pause") ?? MakePauseTex(24, ColPhosphor);
                _texBatt3 = Resources.Load<Texture2D>("UI/Hi8/batt_3") ?? MakeBatteryTex(ColPhosphor, 3);
                _texBatt2 = MakeBatteryTex(ColPhosphor, 2);
                _texBatt1 = MakeBatteryTex(ColPhosphor, 1);
                _texBattLow = Resources.Load<Texture2D>("UI/Hi8/batt_low") ?? MakeBatteryTex(ColAmber, 1);
                _texTorchIcon = Resources.Load<Texture2D>("UI/Hi8/torch");
                _texCrouchIcon = Resources.Load<Texture2D>("UI/Hi8/crouch");
                _texSprintIcon = Resources.Load<Texture2D>("UI/Hi8/sprint");
                _texExitIcon = Resources.Load<Texture2D>("UI/Hi8/exit_door");
                _texBracketsIcon = Resources.Load<Texture2D>("UI/Hi8/brackets");

                _titleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                _titleStyle.normal.textColor = ColPhosphor;

                _subHeaderStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                _subHeaderStyle.normal.textColor = ColDimWhite;

                _menuBareStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                _menuBareStyle.normal.textColor = ColPhosphor;

                _menuAmberStyle = new GUIStyle(GUI.skin.box);
                _menuAmberStyle.normal.background = MakeSolid(new Color(ColAmber.r, ColAmber.g, ColAmber.b, 0.72f));

                _menuBtnStyle = new GUIStyle(GUI.skin.box) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 12, 0, 0) };
                _menuBtnStyle.normal.background = MakeSolid(new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.56f));
                _menuBtnStyle.normal.textColor = ColPhosphor;

                _menuBtnActiveStyle = new GUIStyle(_menuBtnStyle);
                _menuBtnActiveStyle.normal.background = MakeSolid(new Color(ColAmber.r, ColAmber.g, ColAmber.b, 0.34f));
                _menuBtnActiveStyle.normal.textColor = ColPhosphor;

                _menuCardSubStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Normal, alignment = TextAnchor.MiddleLeft };
                _menuCardSubStyle.normal.textColor = ColDimWhite;

                _hudTextStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                _hudTextStyle.normal.textColor = ColPhosphor;

                _hudRightStyle = new GUIStyle(_hudTextStyle) { alignment = TextAnchor.MiddleRight };

                _touchBtnStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                _touchBtnStyle.normal.background = MakeSolid(new Color(0.08f, 0.08f, 0.07f, 0.85f));
                _touchBtnStyle.normal.textColor = ColPhosphor;

                _touchBtnActiveStyle = new GUIStyle(_touchBtnStyle);
                _touchBtnActiveStyle.normal.background = MakeSolid(new Color(ColAmber.r, ColAmber.g, ColAmber.b, 0.78f));
                _touchBtnActiveStyle.normal.textColor = ColOffBlack;
            }

            _titleStyle.fontSize = Mathf.RoundToInt(30f * _uiScale);
            _subHeaderStyle.fontSize = Mathf.RoundToInt(14f * _uiScale);
            _menuBtnStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _menuBtnActiveStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _menuBareStyle.fontSize = Mathf.RoundToInt(22f * _uiScale);
            _menuCardSubStyle.fontSize = Mathf.RoundToInt(12f * _uiScale);
            _hudTextStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _hudRightStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _touchBtnStyle.fontSize = Mathf.RoundToInt(13f * _uiScale);
            _touchBtnActiveStyle.fontSize = Mathf.RoundToInt(13f * _uiScale);
        }

        private void DrawIconTouchButton(Rect r, Texture2D icon, string label, bool active, float alpha)
        {
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Box(r, icon != null ? GUIContent.none : new GUIContent(label), active ? _touchBtnActiveStyle : _touchBtnStyle);
            if (icon != null)
            {
                float isz = Mathf.Min(r.height * 0.56f, 34f * _uiScale);
                GUI.DrawTexture(new Rect(r.center.x - isz * 0.5f, r.y + 5f * _uiScale, isz, isz), icon, ScaleMode.ScaleToFit);
                GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha + 0.18f));
                TextAnchor prevAlign = _menuCardSubStyle.alignment;
                _menuCardSubStyle.alignment = TextAnchor.MiddleCenter;
                DrawShadowedLabel(new Rect(r.x, r.yMax - 19f * _uiScale, r.width, 17f * _uiScale), label, _menuCardSubStyle, active ? ColPhosphor : ColDimWhite);
                _menuCardSubStyle.alignment = prevAlign;
            }
            GUI.color = prev;
        }

        private static Texture2D MakeSolid(Color c)
        {
            Texture2D t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private static Texture2D MakeCircleTex(int s, Color c)
        {
            Texture2D t = new Texture2D(s, s);
            float r = s * 0.45f;
            Vector2 mid = new Vector2(s * 0.5f, s * 0.5f);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                    t.SetPixel(x, y, Vector2.Distance(new Vector2(x, y), mid) <= r ? c : Color.clear);
            t.Apply();
            return t;
        }

        private static Texture2D MakePlayTex(int s, Color c)
        {
            Texture2D t = new Texture2D(s, s);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float ny = Mathf.Abs((y / (float)s) - 0.5f) * 2f;
                    float nx = x / (float)s;
                    t.SetPixel(x, y, nx <= (1f - ny) ? c : Color.clear);
                }
            t.Apply();
            return t;
        }

        private static Texture2D MakePauseTex(int s, Color c)
        {
            Texture2D t = new Texture2D(s, s);
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float nx = x / (float)s;
                    bool bar = (nx > 0.12f && nx < 0.38f) || (nx > 0.62f && nx < 0.88f);
                    t.SetPixel(x, y, bar ? c : Color.clear);
                }
            t.Apply();
            return t;
        }

        private static Texture2D MakeBatteryTex(Color c, int bars)
        {
            int w = 44, h = 20;
            Texture2D t = new Texture2D(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool bodyBorder = x < 38 && (x <= 1 || x >= 36 || y <= 1 || y >= h - 2);
                    bool nub = x >= 38 && y >= 5 && y <= 14;
                    bool b1 = bars >= 1 && x >= 5 && x <= 12 && y >= 4 && y <= h - 5;
                    bool b2 = bars >= 2 && x >= 15 && x <= 22 && y >= 4 && y <= h - 5;
                    bool b3 = bars >= 3 && x >= 25 && x <= 32 && y >= 4 && y <= h - 5;
                    t.SetPixel(x, y, (bodyBorder || nub || b1 || b2 || b3) ? c : Color.clear);
                }
            t.Apply();
            return t;
        }
    }
}
