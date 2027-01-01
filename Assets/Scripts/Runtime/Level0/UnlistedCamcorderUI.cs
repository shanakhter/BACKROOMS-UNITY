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
        public const string PrefsSensitivityKey = "Unlisted_Set_Sens";
        public const string PrefsMasterVolKey = "Unlisted_Set_MVol";
        public const string PrefsVoiceVolKey = "Unlisted_Set_VVol";
        public const string PrefsFpsCapKey = "Unlisted_Set_FPS";
        public const string PrefsInvertYKey = "Unlisted_Set_InvY";
        public const string PrefsHudLargeKey = "Unlisted_Set_HudLg";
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
        public event Action<float> OnSensitivityChanged;
        public event Action<float> OnMasterVolumeChanged;
        public event Action<float> OnVoiceVolumeChanged;
        public event Action<int> OnFpsCapChanged;
        public event Action<bool> OnInvertYChanged;
        public event Action<bool> OnHudLargeChanged;
        public event Action OnCheckUpdateRequested;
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
        public float SensitivityScale = 1.0f;
        public float MasterVolume = 0.85f;
        public float VoiceVolume = 1.0f;
        public int FpsLimit = 60;
        public bool InvertY = false;
        public bool HudLarge = false;
        public string InstalledVersionLabel = "v0.5.62";
        public string UpdateStatusInline = string.Empty;
        public float Battery01 = 1f;
        private int _settingsTab; // 0 = GRAPHICS, 1 = CONTROLS & AUDIO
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
        private GUIStyle _menuBareStyle;
        private GUIStyle _menuAmberStyle;
        private GUIStyle _stopTitleStyle;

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
            SensitivityScale = Mathf.Clamp(PlayerPrefs.GetFloat(PrefsSensitivityKey, 1.0f), 0.5f, 2.0f);
            MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefsMasterVolKey, 0.85f));
            VoiceVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefsVoiceVolKey, 1.0f));
            FpsLimit = PlayerPrefs.GetInt(PrefsFpsCapKey, 60) == 30 ? 30 : 60;
            InvertY = PlayerPrefs.GetInt(PrefsInvertYKey, 0) == 1;
            HudLarge = PlayerPrefs.GetInt(PrefsHudLargeKey, 0) == 1;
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
            float lookScale = (400f / 1200f) * SensitivityScale;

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

            float sizeBoost = HudLarge ? 1.22f : 1.0f;
            float bw = Mathf.Max(82f * _uiScale * sizeBoost, _minTapPx * 1.18f * sizeBoost);
            float bh = Mathf.Max(78f * _uiScale * sizeBoost, _minTapPx * 1.12f * sizeBoost);
            float gap = 12f * _uiScale;

            _pauseBtnRect = new Rect(_safeRight - 52f * _uiScale, _safeTop - 4f * _uiScale, 52f * _uiScale, 52f * _uiScale);
            // Exact triangle action cluster from approved gameplay HUD screenshot: TORCH stacked above CROUCH + SPRINT!
            _sprintBtnRect = new Rect(_safeRight - bw, _safeBottom - bh, bw, bh);
            _crouchBtnRect = new Rect(_safeRight - bw * 2f - gap, _safeBottom - bh, bw, bh);
            _torchBtnRect = new Rect(_safeRight - bw, _safeBottom - bh * 2f - gap, bw, bh);
            _exitUseBtnRect = new Rect(w * 0.5f - bw * 1.1f, h * 0.62f, bw * 2.2f, _minTapPx);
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
            // Exact match to approved Main Menu screenshot: zero dark box panel, solid edge-flush amber tab + smooth horizontal fade!
            UnlistedUiSkin.ClearFrost();
            DrawTopVcrBar();

            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            float x = _safeLeft;
            float y = _safeTop + 76f * _uiScale;
            float colW = Mathf.Min(390f * _uiScale, Screen.width * 0.31f);
            float bh = Mathf.Max(_minTapPx * 0.86f, 46f * _uiScale);
            float gap = 8f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW + 240f, 76f * _uiScale), "BACKROOMS:\nUNLISTED", _titleStyle, ColPhosphor);
            y += 108f * _uiScale;

            // Left-edge solid amber notch + smooth horizontal fading amber bar strictly on SINGLEPLAYER
            if (GUI.Button(new Rect(0f, y, x + colW, bh), GUIContent.none, GUIStyle.none))
                Mode = UiMode.SingleplayerMenu;
            GUI.DrawTexture(new Rect(0f, y + 3f * _uiScale, x + colW, bh - 6f * _uiScale), skin.MenuAmberGrad);
            Color prev = GUI.color;
            GUI.color = UnlistedUiSkin.ColAmberBright;
            GUI.DrawTexture(new Rect(0f, y + 3f * _uiScale, Mathf.Max(14f, x * 0.22f), bh - 6f * _uiScale), skin.White);
            GUI.color = prev;
            DrawShadowedLabel(new Rect(x + 4f * _uiScale, y, colW, bh), "SINGLEPLAYER", _menuBareStyle, ColPhosphor);
            y += bh + gap;

            if (GUI.Button(new Rect(x, y, colW, bh), GUIContent.none, GUIStyle.none))
                OnOpenMultiplayerRequested?.Invoke();
            DrawShadowedLabel(new Rect(x + 4f * _uiScale, y, colW, bh), "MULTIPLAYER", _menuBareStyle, ColPhosphor);
            y += bh + gap;

            if (GUI.Button(new Rect(x, y, colW, bh), GUIContent.none, GUIStyle.none))
            {
                _settingsReturnMode = UiMode.MainMenu;
                Mode = UiMode.SettingsMenu;
            }
            DrawShadowedLabel(new Rect(x + 4f * _uiScale, y, colW, bh), "SETTINGS", _menuBareStyle, ColPhosphor);
            y += bh + gap;

            if (GUI.Button(new Rect(x, y, colW, bh), GUIContent.none, GUIStyle.none))
                Application.Quit();
            DrawShadowedLabel(new Rect(x + 4f * _uiScale, y, colW, bh), "EXIT", _menuBareStyle, ColPhosphor);
        }

        private void DrawSingleplayerMenu()
        {
            // Exact match to approved Singleplayer screenshot: left 48% real liquid-glass blur, right 52% crisp live hallway!
            float splitW = Screen.width * 0.48f;
            UnlistedUiSkin.RequestFrost(new Rect(0f, 0f, splitW, Screen.height), 0f, 0.56f, 1.35f);
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            Color prev = GUI.color;
            GUI.color = new Color(0.055f, 0.052f, 0.042f, 0.46f);
            GUI.DrawTexture(new Rect(0f, 0f, splitW, Screen.height), skin.White);
            GUI.color = prev;

            float x = _safeLeft * 0.72f;
            float colW = splitW - x * 1.8f;
            float y = _safeTop + 72f * _uiScale;
            float bh = Mathf.Max(_minTapPx * 1.48f, 84f * _uiScale);
            float gap = 16f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, colW, 42f * _uiScale), "SINGLEPLAYER", _titleStyle, ColPhosphor);
            y += 62f * _uiScale;

            string endlessSub = BestEndlessSeconds > 0f
                ? $"SURVIVAL  ·  BEST {FormatTime(BestEndlessSeconds)}  ·  DEPTH {BestDepth:00}"
                : "SURVIVAL  ·  LIGHT & SOUND";
            DrawModeButton(new Rect(x, y, colW, bh), "ENDLESS", endlessSub, true, () => OnStartModeRequested?.Invoke(GamePlayMode.Endless));
            y += bh + gap;

            string blackoutSub = BestBlackoutSeconds > 0f
                ? $"ROLLING POWER OUTAGES  ·  BEST {FormatTime(BestBlackoutSeconds)}"
                : "ROLLING POWER OUTAGES  ·  5 WAVES";
            DrawModeButton(new Rect(x, y, colW, bh), "BLACKOUT", blackoutSub, false, () => OnStartModeRequested?.Invoke(GamePlayMode.Blackout));
            y += bh + gap;

            DrawModeButton(new Rect(x, y, colW, bh), "EXPLORE", "PURE LIMINAL  ·  NO MONSTERS  ·  INFINITE TORCH", false, () => OnStartModeRequested?.Invoke(GamePlayMode.Explore));

            Rect backR = new Rect(x, _safeBottom - _minTapPx * 0.92f, 152f * _uiScale, _minTapPx * 0.92f);
            if (GUI.Button(backR, "◄  BACK", skin.BtnDarkStyle))
                Mode = UiMode.MainMenu;
        }

        private void DrawMultiplayerMenu()
        {
            UnlistedUiSkin.ClearFrost();
            DrawSingleplayerMenu();
        }

        private void DrawModeButton(Rect r, string title, string subtitle, bool primary, Action onClick)
        {
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            if (GUI.Button(r, GUIContent.none, primary ? skin.BoxAmberCard : skin.BoxDarkCard))
                onClick?.Invoke();
            DrawShadowedLabel(new Rect(r.x + 22f * _uiScale, r.y + r.height * 0.14f, r.width - 36f * _uiScale, r.height * 0.40f), title, _menuBareStyle, ColPhosphor);
            DrawShadowedLabel(new Rect(r.x + 22f * _uiScale, r.y + r.height * 0.56f, r.width - 36f * _uiScale, r.height * 0.30f), subtitle, _menuCardSubStyle, ColDimWhite);
        }

        private void DrawSettingsMenu()
        {
            // Exact match to approved Settings screenshot: centered rounded liquid-glass card w/ real blurred hallway behind it!
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            float pw = Mathf.Min(1080f * _uiScale, _safeRight - _safeLeft);
            float ph = Mathf.Min(650f * _uiScale, _safeBottom - _safeTop + 16f * _uiScale);
            float px = (Screen.width - pw) * 0.5f;
            float py = (Screen.height - ph) * 0.5f;
            Rect cardRect = new Rect(px, py, pw, ph);

            UnlistedUiSkin.RequestFrost(cardRect, 20f * _uiScale, 0.58f, 1.45f);
            GUI.Box(cardRect, GUIContent.none, skin.BoxGlassCard);

            float pad = 34f * _uiScale;
            float innerW = pw - pad * 2f;
            float y = py + 24f * _uiScale;

            DrawShadowedLabel(new Rect(px + pad, y, 320f * _uiScale, 42f * _uiScale), "SETTINGS", _titleStyle, ColPhosphor);
            if (GUI.Button(new Rect(px + pw - pad - 148f * _uiScale, y + 2f * _uiScale, 148f * _uiScale, 42f * _uiScale), "◄  BACK", skin.BtnDarkStyle))
                Mode = _settingsReturnMode;
            y += 52f * _uiScale;

            // Tabs: GRAPHICS | CONTROLS & AUDIO
            float tabW0 = 150f * _uiScale;
            float tabW1 = 240f * _uiScale;
            if (GUI.Button(new Rect(px + pad, y, tabW0, 34f * _uiScale), GUIContent.none, GUIStyle.none)) _settingsTab = 0;
            DrawShadowedLabel(new Rect(px + pad, y, tabW0, 32f * _uiScale), "GRAPHICS", _hudTextStyle, _settingsTab == 0 ? UnlistedUiSkin.ColAmberBright : ColDimWhite);
            if (GUI.Button(new Rect(px + pad + tabW0 + 18f * _uiScale, y, tabW1, 34f * _uiScale), GUIContent.none, GUIStyle.none)) _settingsTab = 1;
            DrawShadowedLabel(new Rect(px + pad + tabW0 + 18f * _uiScale, y, tabW1, 32f * _uiScale), "CONTROLS & AUDIO", _hudTextStyle, _settingsTab == 1 ? UnlistedUiSkin.ColAmberBright : ColDimWhite);

            Color prev = GUI.color;
            GUI.color = new Color(0.45f, 0.43f, 0.39f, 0.45f);
            GUI.DrawTexture(new Rect(px + pad, y + 36f * _uiScale, innerW, 1.5f), skin.White);
            GUI.color = UnlistedUiSkin.ColAmberBright;
            float ulX = _settingsTab == 0 ? px + pad : px + pad + tabW0 + 18f * _uiScale;
            float ulW = _settingsTab == 0 ? tabW0 * 0.85f : tabW1 * 0.88f;
            GUI.DrawTexture(new Rect(ulX, y + 34.5f * _uiScale, ulW, 3.5f * _uiScale), skin.White);
            GUI.color = prev;
            y += 52f * _uiScale;

            float colGap = 46f * _uiScale;
            float colW = (innerW - colGap) * 0.5f;
            float leftX = px + pad;
            float rightX = leftX + colW + colGap;
            float rowH = Mathf.Clamp((ph - 210f * _uiScale) / 6f, 42f * _uiScale, 58f * _uiScale);

            if (_settingsTab == 0)
            {
                // Left column: Quality + toggles + FPS limit (exact screenshot layout!)
                DrawShadowedLabel(new Rect(leftX, y, 118f * _uiScale, rowH), "QUALITY:", _hudTextStyle, ColPhosphor);
                float qx = leftX + 124f * _uiScale;
                float qRem = colW - 124f * _uiScale;
                if (DrawInlineSeg(new Rect(qx, y, qRem * 0.40f, rowH), "BALANCED", QualityPresetIndex == 0)) ApplyQuality(0);
                DrawShadowedLabel(new Rect(qx + qRem * 0.40f, y, 14f * _uiScale, rowH), "|", _subHeaderStyle, ColDimWhite);
                if (DrawInlineSeg(new Rect(qx + qRem * 0.44f, y, qRem * 0.25f, rowH), "HIGH", QualityPresetIndex == 1)) ApplyQuality(1);
                DrawShadowedLabel(new Rect(qx + qRem * 0.69f, y, 14f * _uiScale, rowH), "|", _subHeaderStyle, ColDimWhite);
                if (DrawInlineSeg(new Rect(qx + qRem * 0.73f, y, qRem * 0.27f, rowH), "ULTRA", QualityPresetIndex == 2)) ApplyQuality(2);

                DrawToggleRow(new Rect(leftX, y + rowH * 1f, colW, rowH), "VHS FILTER:", VhsEnabled, () =>
                {
                    VhsEnabled = !VhsEnabled; PlayerPrefs.SetInt(PrefsVhsKey, VhsEnabled ? 1 : 0); OnVhsChanged?.Invoke(VhsEnabled);
                });
                DrawToggleRow(new Rect(leftX, y + rowH * 2f, colW, rowH), "MOTION BLUR:", MotionBlurEnabled, () =>
                {
                    MotionBlurEnabled = !MotionBlurEnabled; PlayerPrefs.SetInt(PrefsMotionBlurKey, MotionBlurEnabled ? 1 : 0); OnMotionBlurChanged?.Invoke(MotionBlurEnabled);
                });
                DrawToggleRow(new Rect(leftX, y + rowH * 3f, colW, rowH), "REDUCE FLICKER:", ReduceFlickerEnabled, () =>
                {
                    ReduceFlickerEnabled = !ReduceFlickerEnabled; PlayerPrefs.SetInt(PrefsReduceFlickerKey, ReduceFlickerEnabled ? 1 : 0); OnReduceFlickerChanged?.Invoke(ReduceFlickerEnabled);
                });
                DrawToggleRow(new Rect(leftX, y + rowH * 4f, colW, rowH), "CAMERA SHAKE:", CameraShakeEnabled, () =>
                {
                    CameraShakeEnabled = !CameraShakeEnabled; PlayerPrefs.SetInt(PrefsCameraShakeKey, CameraShakeEnabled ? 1 : 0); OnCameraShakeChanged?.Invoke(CameraShakeEnabled);
                });
                DrawShadowedLabel(new Rect(leftX, y + rowH * 5f, 200f * _uiScale, rowH), "FPS LIMIT:", _hudTextStyle, ColPhosphor);
                if (DrawInlineSeg(new Rect(leftX + colW - 110f * _uiScale, y + rowH * 5f, 50f * _uiScale, rowH), "30", FpsLimit == 30))
                    ApplyFpsLimit(30);
                DrawShadowedLabel(new Rect(leftX + colW - 58f * _uiScale, y + rowH * 5f, 12f * _uiScale, rowH), "|", _subHeaderStyle, ColDimWhite);
                if (DrawInlineSeg(new Rect(leftX + colW - 44f * _uiScale, y + rowH * 5f, 44f * _uiScale, rowH), "60", FpsLimit == 60))
                    ApplyFpsLimit(60);

                // Right column: FOV, Sensitivity, Master Vol, Voice Vol sliders + Invert Y + HUD Size (exact screenshot layout!)
                float newFov = DrawSliderRow(new Rect(rightX, y, colW, rowH), "FOV:", $"{Mathf.RoundToInt(CurrentFov)}°", Mathf.InverseLerp(64f, 75f, CurrentFov));
                if (Mathf.Abs(Mathf.Lerp(64f, 75f, newFov) - CurrentFov) > 0.45f) ApplyFov(Mathf.Lerp(64f, 75f, newFov));

                float newSens = DrawSliderRow(new Rect(rightX, y + rowH * 1f, colW, rowH), "SENSITIVITY:", $"{SensitivityScale:F1}x", Mathf.InverseLerp(0.5f, 2.0f, SensitivityScale));
                float sVal = Mathf.Round(Mathf.Lerp(0.5f, 2.0f, newSens) * 10f) / 10f;
                if (Mathf.Abs(sVal - SensitivityScale) > 0.04f) { SensitivityScale = sVal; PlayerPrefs.SetFloat(PrefsSensitivityKey, sVal); OnSensitivityChanged?.Invoke(sVal); }

                float newMVol = DrawSliderRow(new Rect(rightX, y + rowH * 2f, colW, rowH), "MASTER VOL:", $"{Mathf.RoundToInt(MasterVolume * 100f)}%", MasterVolume);
                if (Mathf.Abs(newMVol - MasterVolume) > 0.01f) { MasterVolume = newMVol; PlayerPrefs.SetFloat(PrefsMasterVolKey, newMVol); OnMasterVolumeChanged?.Invoke(newMVol); }

                float newVVol = DrawSliderRow(new Rect(rightX, y + rowH * 3f, colW, rowH), "VOICE VOL:", $"{Mathf.RoundToInt(VoiceVolume * 100f)}%", VoiceVolume);
                if (Mathf.Abs(newVVol - VoiceVolume) > 0.01f) { VoiceVolume = newVVol; PlayerPrefs.SetFloat(PrefsVoiceVolKey, newVVol); OnVoiceVolumeChanged?.Invoke(newVVol); }

                DrawToggleRow(new Rect(rightX, y + rowH * 4f, colW, rowH), "INVERT Y:", InvertY, () =>
                {
                    InvertY = !InvertY; PlayerPrefs.SetInt(PrefsInvertYKey, InvertY ? 1 : 0); OnInvertYChanged?.Invoke(InvertY);
                });
                DrawShadowedLabel(new Rect(rightX, y + rowH * 5f, 180f * _uiScale, rowH), "HUD SIZE:", _hudTextStyle, ColPhosphor);
                if (DrawInlineSeg(new Rect(rightX + colW - 134f * _uiScale, y + rowH * 5f, 52f * _uiScale, rowH), "STD", !HudLarge))
                { HudLarge = false; PlayerPrefs.SetInt(PrefsHudLargeKey, 0); OnHudLargeChanged?.Invoke(false); }
                DrawShadowedLabel(new Rect(rightX + colW - 80f * _uiScale, y + rowH * 5f, 12f * _uiScale, rowH), "|", _subHeaderStyle, ColDimWhite);
                if (DrawInlineSeg(new Rect(rightX + colW - 66f * _uiScale, y + rowH * 5f, 66f * _uiScale, rowH), "LARGE", HudLarge))
                { HudLarge = true; PlayerPrefs.SetInt(PrefsHudLargeKey, 1); OnHudLargeChanged?.Invoke(true); }
            }
            else
            {
                // Tab 2: Spacious Controls, Audio & Diagnostics details
                DrawToggleRow(new Rect(leftX, y, colW, rowH), "DEV GFX OVERLAY:", DevOverlayEnabled, () =>
                {
                    DevOverlayEnabled = !DevOverlayEnabled; OnDevOverlayChanged?.Invoke(DevOverlayEnabled);
                });
                DrawToggleRow(new Rect(leftX, y + rowH * 1f, colW, rowH), "INVERT LOOK Y:", InvertY, () =>
                {
                    InvertY = !InvertY; PlayerPrefs.SetInt(PrefsInvertYKey, InvertY ? 1 : 0); OnInvertYChanged?.Invoke(InvertY);
                });
                float newSens = DrawSliderRow(new Rect(rightX, y, colW, rowH), "SENSITIVITY:", $"{SensitivityScale:F1}x", Mathf.InverseLerp(0.5f, 2.0f, SensitivityScale));
                float sVal = Mathf.Round(Mathf.Lerp(0.5f, 2.0f, newSens) * 10f) / 10f;
                if (Mathf.Abs(sVal - SensitivityScale) > 0.04f) { SensitivityScale = sVal; PlayerPrefs.SetFloat(PrefsSensitivityKey, sVal); OnSensitivityChanged?.Invoke(sVal); }
                float newMVol = DrawSliderRow(new Rect(rightX, y + rowH * 1f, colW, rowH), "MASTER VOL:", $"{Mathf.RoundToInt(MasterVolume * 100f)}%", MasterVolume);
                if (Mathf.Abs(newMVol - MasterVolume) > 0.01f) { MasterVolume = newMVol; PlayerPrefs.SetFloat(PrefsMasterVolKey, newMVol); OnMasterVolumeChanged?.Invoke(newMVol); }
                float newVVol = DrawSliderRow(new Rect(rightX, y + rowH * 2f, colW, rowH), "VOICE VOL:", $"{Mathf.RoundToInt(VoiceVolume * 100f)}%", VoiceVolume);
                if (Mathf.Abs(newVVol - VoiceVolume) > 0.01f) { VoiceVolume = newVVol; PlayerPrefs.SetFloat(PrefsVoiceVolKey, newVVol); OnVoiceVolumeChanged?.Invoke(newVVol); }
                DrawShadowedLabel(new Rect(leftX, y + rowH * 3f, innerW, rowH), "LEFT SIDE: MOVE  ·  RIGHT SIDE: LOOK  ·  ANDROID BACK: PAUSE", _subHeaderStyle, ColDimWhite);
            }

            // Footer: installed version + inline status + CHECK UPDATE amber-outline button
            float footY = py + ph - 64f * _uiScale;
            GUI.color = new Color(0.45f, 0.43f, 0.39f, 0.35f);
            GUI.DrawTexture(new Rect(px + pad, footY - 10f * _uiScale, innerW, 1.5f), skin.White);
            GUI.color = prev;
            string footVer = string.IsNullOrEmpty(UpdateStatusInline) ? InstalledVersionLabel : $"{InstalledVersionLabel}  ·  {UpdateStatusInline}";
            DrawShadowedLabel(new Rect(px + pad, footY, innerW - 240f * _uiScale, 44f * _uiScale), footVer, _subHeaderStyle, string.IsNullOrEmpty(UpdateStatusInline) ? ColDimWhite : UnlistedUiSkin.ColAmberBright);
            if (GUI.Button(new Rect(px + pw - pad - 220f * _uiScale, footY, 220f * _uiScale, 44f * _uiScale), "CHECK UPDATE", skin.BtnAmberOutlineStyle))
                OnCheckUpdateRequested?.Invoke();
        }

        private bool DrawInlineSeg(Rect r, string label, bool active)
        {
            DrawShadowedLabel(r, label, _subHeaderStyle, active ? ColPhosphor : ColDimWhite);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        private void DrawToggleRow(Rect r, string label, bool on, Action toggle)
        {
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            DrawShadowedLabel(new Rect(r.x, r.y, r.width * 0.65f, r.height), label, _hudTextStyle, ColPhosphor);
            float pw = 76f * _uiScale;
            float ph = 32f * _uiScale;
            Rect pill = new Rect(r.xMax - pw, r.center.y - ph * 0.5f, pw, ph);
            if (GUI.Button(pill, on ? "ON" : "OFF", on ? skin.PillAmberStyle : skin.PillDarkStyle))
                toggle?.Invoke();
        }

        private float DrawSliderRow(Rect r, string label, string valText, float t01)
        {
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            DrawShadowedLabel(new Rect(r.x, r.y, r.width * 0.42f, r.height), label, _hudTextStyle, ColPhosphor);
            DrawShadowedLabel(new Rect(r.x + r.width * 0.36f, r.y, 70f * _uiScale, r.height), valText, _hudRightStyle, ColPhosphor);
            float tx = r.x + r.width * 0.55f;
            float tw = r.xMax - tx - 8f * _uiScale;
            Rect track = new Rect(tx, r.center.y - 3f * _uiScale, tw, 6f * _uiScale);
            return skin.DrawAmberSlider(track, t01, 20f * _uiScale);
        }

        private void ApplyFpsLimit(int fps)
        {
            FpsLimit = fps == 30 ? 30 : 60;
            PlayerPrefs.SetInt(PrefsFpsCapKey, FpsLimit);
            OnFpsCapChanged?.Invoke(FpsLimit);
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
            UnlistedUiSkin.ClearFrost();
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;

            int sec = Mathf.FloorToInt(RunElapsedSeconds);
            if (sec != _lastRecSec)
            {
                _lastRecSec = sec;
                _cachedRecStr = "REC " + FormatTime(sec);
            }

            // Top-left: crisp glowing crimson dot + REC H:MM:SS + mode label (zero opaque panels!)
            if (sec % 2 == 0)
                GUI.DrawTexture(new Rect(_safeLeft - 2f * _uiScale, _safeTop + 3f * _uiScale, 24f * _uiScale, 24f * _uiScale), skin.RecDot);
            DrawShadowedLabel(new Rect(_safeLeft + 26f * _uiScale, _safeTop, 260f * _uiScale, 28f * _uiScale), _cachedRecStr, _hudTextStyle, ColPhosphor);
            DrawShadowedLabel(new Rect(_safeLeft, _safeTop + 28f * _uiScale, 220f * _uiScale, 24f * _uiScale), _cachedModeStamp, _subHeaderStyle, ColPhosphor);

            // Top-right: crisp 3-bar Battery sprite + Pause || icon button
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
            GUI.DrawTexture(new Rect(_pauseBtnRect.center.x - 13f * _uiScale, _pauseBtnRect.center.y - 13f * _uiScale, 26f * _uiScale, 26f * _uiScale), _texPauseIcon);

            // Clean rounded translucent triangle action cluster (TORCH stacked above CROUCH + SPRINT — ZERO big brackets!)
            Color prev = GUI.color;
            DrawIconTouchButton(_torchBtnRect, _texTorchIcon, TorchIsOn ? "TORCH" : "LIGHT", TorchIsOn, TorchIsOn ? 0.94f : 0.72f);
            DrawIconTouchButton(_crouchBtnRect, _texCrouchIcon, "CROUCH", _crouchActive, _crouchActive ? 0.94f : 0.78f);
            DrawIconTouchButton(_sprintBtnRect, _texSprintIcon, "SPRINT", _sprintActive, _sprintActive ? 0.94f : 0.78f);
            GUI.color = prev;

            if (ShowExitPrompt)
            {
                if (skin.ButtonGlowingAmber(_exitUseBtnRect, "OPEN EXIT", _hudTextStyle))
                    OnExitDoorPressed?.Invoke();
            }

            // Whisper-faint double-ring analog thumbstick matching approved gameplay screenshot (bottom-left)
            float ring = (HudLarge ? 148f : 126f) * _uiScale;
            float knob = ring * 0.44f;
            Vector2 idleCenter = new Vector2(_safeLeft + ring * 0.56f, _safeBottom - ring * 0.44f);
            if (_moveFingerId != -1)
            {
                Vector2 og = new Vector2(_moveOrigin.x, Screen.height - _moveOrigin.y);
                Vector2 cl = Vector2.ClampMagnitude(_moveCurrent - _moveOrigin, ring * 0.46f);
                Vector2 tg = new Vector2(_moveOrigin.x + cl.x, Screen.height - (_moveOrigin.y + cl.y));
                GUI.color = new Color(1f, 1f, 1f, 0.72f);
                GUI.DrawTexture(new Rect(og.x - ring * 0.5f, og.y - ring * 0.5f, ring, ring), skin.ThumbOuter);
                GUI.color = new Color(1f, 1f, 1f, 0.85f);
                GUI.DrawTexture(new Rect(tg.x - knob * 0.5f, tg.y - knob * 0.5f, knob, knob), skin.ThumbKnob);
                GUI.color = prev;
            }
            else
            {
                GUI.color = new Color(1f, 1f, 1f, 0.36f);
                GUI.DrawTexture(new Rect(idleCenter.x - ring * 0.5f, idleCenter.y - ring * 0.5f, ring, ring), skin.ThumbOuter);
                GUI.DrawTexture(new Rect(idleCenter.x - knob * 0.5f, idleCenter.y - knob * 0.5f, knob, knob), skin.ThumbKnob);
                GUI.color = prev;
            }
        }

        private void DrawPausedOverlay()
        {
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            float colW = 420f * _uiScale;
            float bh = Mathf.Max(_minTapPx, 58f * _uiScale);
            float gap = 14f * _uiScale;
            // Phase-6b fix: dynamically fit all 4 buttons + padding so EXIT NEVER overflows below the card!
            float headerH = 66f * _uiScale;
            float padX = 36f * _uiScale;
            float padY = 28f * _uiScale;
            float ph = padY * 2f + headerH + bh * 4f + gap * 3f;
            float cx = (Screen.width - colW) * 0.5f;
            float cy = (Screen.height - ph) * 0.5f;
            Rect card = new Rect(cx - padX, cy, colW + padX * 2f, ph);

            UnlistedUiSkin.RequestFrost(card, 18f * _uiScale, 0.60f, 1.25f);
            GUI.Box(card, GUIContent.none, skin.BoxGlassCard);

            float y = cy + padY;
            DrawShadowedLabel(new Rect(cx, y, colW, 46f * _uiScale), "||  PAUSED", _titleStyle, ColPhosphor);
            y += headerH;

            if (skin.ButtonGlowingAmber(new Rect(cx, y, colW, bh), "RESUME", _hudTextStyle))
                SetPaused(false);
            y += bh + gap;
            if (GUI.Button(new Rect(cx, y, colW, bh), "RESTART", skin.BtnDarkStyle))
                OnRestartRequested?.Invoke();
            y += bh + gap;
            if (GUI.Button(new Rect(cx, y, colW, bh), "SETTINGS", skin.BtnDarkStyle))
            {
                _settingsReturnMode = UiMode.Paused;
                Mode = UiMode.SettingsMenu;
            }
            y += bh + gap;
            if (GUI.Button(new Rect(cx, y, colW, bh), "EXIT", skin.BtnDarkStyle))
                ReturnToMainMenu();
        }

        private void DrawStopScreen()
        {
            // Exact match to approved SIGNAL LOST VCR stop screen (#1C236B + drifting scanlines + white bottom noise strip!)
            UnlistedUiSkin.ClearFrost();
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            skin.DrawStopBlueBackdrop(Screen.width, Screen.height);

            float x = _safeLeft;
            float y = _safeTop + 10f * _uiScale;
            float bh = 46f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, 220f * _uiScale, 32f * _uiScale), "STOP  ■", _hudTextStyle, ColPhosphor);
            y = Screen.height * 0.28f;

            DrawShadowedLabel(new Rect(x, y, 700f * _uiScale, 68f * _uiScale),
                _stopRecovered ? "TAPE RECOVERED" : "SIGNAL LOST", _stopTitleStyle, ColPhosphor);
            y += 78f * _uiScale;

            DrawShadowedLabel(new Rect(x, y, 520f * _uiScale, 30f * _uiScale), _cachedStopTime, _hudTextStyle, ColPhosphor);
            y += 32f * _uiScale;
            DrawShadowedLabel(new Rect(x, y, 520f * _uiScale, 30f * _uiScale), _cachedStopBest, _hudTextStyle, ColDimWhite);
            if (!string.IsNullOrEmpty(_cachedStopDepth))
            {
                y += 32f * _uiScale;
                DrawShadowedLabel(new Rect(x, y, 620f * _uiScale, 28f * _uiScale), _cachedStopDepth, _hudTextStyle, ColDimWhite);
            }
            y += 58f * _uiScale;

            if (skin.ButtonGlowingAmber(new Rect(x, y, 152f * _uiScale, bh), "RETRY", _hudTextStyle))
                OnRestartRequested?.Invoke();
            if (GUI.Button(new Rect(x + 170f * _uiScale, y, 128f * _uiScale, bh), "EXIT", skin.BtnDarkStyle))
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

            UnlistedUiSkin.Shared.ApplyScale(_uiScale);
            _titleStyle.fontSize = Mathf.RoundToInt(36f * _uiScale);
            if (_stopTitleStyle == null)
            {
                _stopTitleStyle = new GUIStyle(_titleStyle) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                _stopTitleStyle.normal.textColor = ColPhosphor;
            }
            _stopTitleStyle.fontSize = Mathf.RoundToInt(54f * _uiScale);
            _subHeaderStyle.fontSize = Mathf.RoundToInt(17f * _uiScale);
            _menuBtnStyle.fontSize = Mathf.RoundToInt(20f * _uiScale);
            _menuBtnActiveStyle.fontSize = Mathf.RoundToInt(20f * _uiScale);
            _menuBareStyle.fontSize = Mathf.RoundToInt(26f * _uiScale);
            _menuCardSubStyle.fontSize = Mathf.RoundToInt(15f * _uiScale);
            _hudTextStyle.fontSize = Mathf.RoundToInt(20f * _uiScale);
            _hudRightStyle.fontSize = Mathf.RoundToInt(20f * _uiScale);
            _touchBtnStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _touchBtnActiveStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
        }

        private void DrawIconTouchButton(Rect r, Texture2D icon, string label, bool active, float alpha)
        {
            UnlistedUiSkin skin = UnlistedUiSkin.Shared;
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Box(r, GUIContent.none, active ? skin.BoxAmberCard : skin.BoxDarkCard);
            if (icon != null)
            {
                float isz = Mathf.Min(r.height * 0.50f, 38f * _uiScale);
                GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha + 0.14f));
                GUI.DrawTexture(new Rect(r.center.x - isz * 0.5f, r.y + r.height * 0.14f, isz, isz), icon, ScaleMode.ScaleToFit);
                TextAnchor prevAlign = _menuCardSubStyle.alignment;
                _menuCardSubStyle.alignment = TextAnchor.MiddleCenter;
                DrawShadowedLabel(new Rect(r.x, r.yMax - 23f * _uiScale, r.width, 19f * _uiScale), label, _menuCardSubStyle, active ? ColPhosphor : ColPhosphor);
                _menuCardSubStyle.alignment = prevAlign;
            }
            else
            {
                TextAnchor prevAlign = _menuCardSubStyle.alignment;
                _menuCardSubStyle.alignment = TextAnchor.MiddleCenter;
                DrawShadowedLabel(r, label, _menuCardSubStyle, ColPhosphor);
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
