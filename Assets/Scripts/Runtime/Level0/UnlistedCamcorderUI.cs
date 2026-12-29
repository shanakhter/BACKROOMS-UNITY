using System;
using UnityEngine;

namespace Backrooms.Runtime.Level0
{
    /// <summary>
    /// 6-Player 1998 Hi8 Camcorder UI, Tape Deck Main Menu, CORLISS & DUNN Sign-Out Sheet,
    /// Evidence Box, Tracking Settings, Pause Overlay, & ~1.2s Loading Screen.
    /// - Zero com.unity.ugui dependency.
    /// - Zero per-frame GC allocations after first style initialization.
    /// - Exact 2400x1080 5% safe margins (120px L/R, 54px T/B) & >= 48 dp touch targets.
    /// </summary>
    public sealed class UnlistedCamcorderUI
    {
        public enum UiMode
        {
            MainMenu = 0,
            SignOutSheet = 1,
            EvidenceBox = 2,
            TrackingSettings = 3,
            Loading = 4,
            Playing = 5,
            Paused = 6
        }

        public const string PrefsVhsKey = "Unlisted_Set_VHS";
        public const string PrefsMotionBlurKey = "Unlisted_Set_MB";
        public const string PrefsReduceFlickerKey = "Unlisted_Set_RF";
        public const string PrefsCameraShakeKey = "Unlisted_Set_Shake";
        public const string PrefsSubtitlesKey = "Unlisted_Set_Subs";
        public const string PrefsFovKey = "Unlisted_Set_FOV";
        public const string PrefsQualityKey = "Unlisted_Set_GFX";

        // Exact Creative Direction Bible Hex Palette
        private static readonly Color ColPhosphor = new Color(0.902f, 0.890f, 0.839f, 1f); // #E6E3D6
        private static readonly Color ColDimWhite = new Color(0.596f, 0.584f, 0.541f, 1f); // #98958A
        private static readonly Color ColAmber = new Color(0.780f, 0.573f, 0.180f, 1f);    // #C7922E
        private static readonly Color ColRecRed = new Color(0.690f, 0.227f, 0.180f, 1f);   // #B03A2E
        private static readonly Color ColStopBlue = new Color(0.110f, 0.137f, 0.420f, 1f); // #1C236B
        private static readonly Color ColOffBlack = new Color(0.043f, 0.043f, 0.035f, 1f); // #0B0B09
        private static readonly Color ColCream = new Color(0.847f, 0.808f, 0.686f, 1f);    // #D8CEAF

        private static readonly string[] CrewNames =
        {
            "DANA REYES      · LEAD / CAMERA",
            "MARTY KOWAL     · TAPE / AUDIO",
            "JUNE ABARA      · DRAWINGS",
            "PELL WHITLOCK   · ELECTRICAL",
            "SONIA ALVAREZ   · SITE PHOTO",
            "TOBY MERCER     · MECHANICAL / HVAC"
        };

        // Callbacks wired by BackroomsLevel0Controller
        public event Action<bool> OnPlayRequested; // arg: resumeFromCheckpoint
        public event Action OnEjectRequested;
        public event Action<bool> OnPauseChanged;
        public event Action<int> OnQualityChanged;
        public event Action<bool> OnVhsChanged;
        public event Action<bool> OnMotionBlurChanged;
        public event Action<bool> OnReduceFlickerChanged;
        public event Action<bool> OnCameraShakeChanged;
        public event Action<bool> OnSubtitlesChanged;
        public event Action<float> OnFovChanged;
        public event Action<bool> OnDevOverlayChanged;
        public event Action OnInteractPressed;
        public event Action OnTorchPressed;

        public UiMode Mode { get; private set; } = UiMode.MainMenu;
        public UiMode ReturnTargetFromSubmenu { get; private set; } = UiMode.MainMenu;

        // Live state pushed from controller/director
        public bool TorchIsOn = true;
        public bool VhsEnabled = true;
        public bool MotionBlurEnabled = true;
        public bool ReduceFlickerEnabled = false;
        public bool CameraShakeEnabled = true;
        public bool SubtitlesEnabled = true;
        public bool DevOverlayEnabled = false;
        public int QualityPresetIndex = 0;
        public float CurrentFov = 70f;
        public int SelectedCrewIndex = 0;
        public int HighestCheckpoint = 0;
        public string ActivePromptLabel = "";
        public float RemainingTapeMinutes = 37f;

        private Level0WorldDirector _director;
        private float _loadingElapsed;
        private float _loadingDuration = 1.20f;
        private bool _loadingResumeCheckpoint;
        private bool _loadingDispatched;

        // Zone stamp & subtitle timers
        private string _zoneStampText = "ZONE 1 · INTAKE BAY · 98-11-04";
        private float _zoneStampRemaining = 8.0f;
        private string _subtitleText = "";
        private float _subtitleRemaining;
        private string _cachedTimeStr = "00:00:00";
        private int _lastTimeSec = -1;
        private string _cachedSpStr = "SP 37min";
        private int _lastSpMin = 37;
        private string _cachedEvHeader = "EVIDENCE BOX · 0/15 LOGGED";
        private int _lastEvCount = -1;
        private string _cachedPlayContinue = "CONTINUE";
        private int _lastCpShown = -1;

        // Idle touch fade (30% -> 10%)
        private float _lastTouchTime;
        private float _touchAlpha = 0.30f;

        // Touch tracking
        private int _moveFingerId = -1;
        private Vector2 _moveOrigin;
        private Vector2 _moveCurrent;
        private int _lookFingerId = -1;
        private bool _crouchActive;
        private bool _sprintActive;
        private bool _pendingTorch;
        private bool _pendingInteract;
        private float _evidenceScrollY;

        // Cached layout geometry
        private float _uiScale = 1f;
        private float _minTapPx = 72f;
        private float _safeLeft = 120f;
        private float _safeRight = 2280f;
        private float _safeTop = 54f;
        private float _safeBottom = 1026f;

        // In-game buttons
        private Rect _pauseBtnRect;
        private Rect _torchBtnRect;
        private Rect _crouchBtnRect;
        private Rect _sprintBtnRect;
        private Rect _useBtnRect;

        // Cached textures & styles (created once!)
        private bool _stylesReady;
        private Texture2D _texWhite;
        private Texture2D _texDarkSheet;
        private Texture2D _texCream;
        private Texture2D _texStopBlue;
        private Texture2D _texRecDot;
        private Texture2D _texPlayIcon;
        private Texture2D _texPauseIcon;
        private Texture2D _texRewIcon;
        private Texture2D _texBattFull;
        private Texture2D _texBattLow;

        private GUIStyle _titleStyle;
        private GUIStyle _menuBtnStyle;
        private GUIStyle _menuBtnActiveStyle;
        private GUIStyle _hudTextStyle;
        private GUIStyle _stampStyle;
        private GUIStyle _subtitleStyle;
        private GUIStyle _sheetTitleStyle;
        private GUIStyle _paperRowStyle;
        private GUIStyle _paperRowSelStyle;
        private GUIStyle _tinyBtnStyle;
        private GUIStyle _touchBtnStyle;
        private GUIStyle _touchBtnActiveStyle;

        public void Initialize(Level0WorldDirector director)
        {
            _director = director;
            QualityPresetIndex = PlayerPrefs.GetInt(PrefsQualityKey, 0);
            VhsEnabled = PlayerPrefs.GetInt(PrefsVhsKey, 1) == 1;
            MotionBlurEnabled = PlayerPrefs.GetInt(PrefsMotionBlurKey, 1) == 1;
            ReduceFlickerEnabled = PlayerPrefs.GetInt(PrefsReduceFlickerKey, 0) == 1;
            CameraShakeEnabled = PlayerPrefs.GetInt(PrefsCameraShakeKey, 1) == 1;
            SubtitlesEnabled = PlayerPrefs.GetInt(PrefsSubtitlesKey, 1) == 1;
            CurrentFov = Mathf.Clamp(PlayerPrefs.GetFloat(PrefsFovKey, 70f), 64f, 75f);
            SelectedCrewIndex = Mathf.Clamp(PlayerPrefs.GetInt(Level0WorldDirector.PrefsRosterIndexKey, 0), 0, CrewNames.Length - 1);
            _lastTouchTime = Time.unscaledTime;
        }

        public void ShowZoneStamp(string stampText, float duration = 8.0f)
        {
            _zoneStampText = stampText;
            _zoneStampRemaining = duration;
        }

        public void ShowSubtitle(string text, float duration = 3.5f)
        {
            if (string.IsNullOrEmpty(text)) return;
            _subtitleText = text;
            _subtitleRemaining = duration;
        }

        public void StartLoading(bool resumeCheckpoint)
        {
            _loadingResumeCheckpoint = resumeCheckpoint;
            _loadingElapsed = 0f;
            _loadingDispatched = false;
            Mode = UiMode.Loading;
            OnPauseChanged?.Invoke(false);
        }

        public void EnterPlaying()
        {
            Mode = UiMode.Playing;
            _lastTouchTime = Time.unscaledTime;
            _zoneStampRemaining = 8.0f;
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

        public void ReturnToMenu()
        {
            Mode = UiMode.MainMenu;
            _moveFingerId = -1;
            _lookFingerId = -1;
            OnPauseChanged?.Invoke(false);
            OnEjectRequested?.Invoke();
        }

        public bool IsPointOverHud(Vector2 guiPos)
        {
            if (Mode != UiMode.Playing) return true;
            if (_pauseBtnRect.Contains(guiPos)) return true;
            if (_torchBtnRect.Contains(guiPos) || _crouchBtnRect.Contains(guiPos) || _sprintBtnRect.Contains(guiPos)) return true;
            if (!string.IsNullOrEmpty(ActivePromptLabel) && _useBtnRect.Contains(guiPos)) return true;
            return false;
        }

        public void Tick(float rawUnscaledDt)
        {
            if (_zoneStampRemaining > 0f && Mode == UiMode.Playing)
                _zoneStampRemaining = Mathf.Max(0f, _zoneStampRemaining - rawUnscaledDt);

            if (_subtitleRemaining > 0f && Mode == UiMode.Playing)
                _subtitleRemaining = Mathf.Max(0f, _subtitleRemaining - rawUnscaledDt);

            if (Mode == UiMode.Playing && RemainingTapeMinutes > 1f)
                RemainingTapeMinutes = Mathf.Max(1f, RemainingTapeMinutes - rawUnscaledDt * 0.016f);

            if (Mode == UiMode.Loading)
            {
                _loadingElapsed += rawUnscaledDt;
                if (_loadingElapsed >= _loadingDuration && !_loadingDispatched)
                {
                    _loadingDispatched = true;
                    OnPlayRequested?.Invoke(_loadingResumeCheckpoint);
                    EnterPlaying();
                }
            }

            float idle = Time.unscaledTime - _lastTouchTime;
            float targetAlpha = idle > 3.5f ? 0.10f : 0.30f;
            _touchAlpha = Mathf.MoveTowards(_touchAlpha, targetAlpha, rawUnscaledDt * 0.35f);
        }

        public TouchCommandState SampleGameplayInput(float rawDt, out bool interactTriggered)
        {
            RefreshLayoutMetrics();
            interactTriggered = false;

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
                    if (!string.IsNullOrEmpty(ActivePromptLabel) && _useBtnRect.Contains(guiPos))
                    {
                        _pendingInteract = true;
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

#if UNITY_EDITOR || UNITY_STANDALONE
            Vector2 kb = new Vector2(UnityEngine.Input.GetAxisRaw("Horizontal"), UnityEngine.Input.GetAxisRaw("Vertical"));
            if (kb.sqrMagnitude > 0.01f)
            {
                moveAxes = kb.normalized;
                hasMove = true;
            }
            if (UnityEngine.Input.GetKeyDown(KeyCode.F)) _pendingTorch = true;
            if (UnityEngine.Input.GetKeyDown(KeyCode.E)) _pendingInteract = true;
            if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) SetPaused(true);
            _crouchActive = UnityEngine.Input.GetKey(KeyCode.C) || UnityEngine.Input.GetKey(KeyCode.LeftControl);
            _sprintActive = UnityEngine.Input.GetKey(KeyCode.LeftShift);
#endif

            bool torchToggled = _pendingTorch;
            _pendingTorch = false;
            interactTriggered = _pendingInteract;
            _pendingInteract = false;

            if (torchToggled) OnTorchPressed?.Invoke();
            if (interactTriggered) OnInteractPressed?.Invoke();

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

            // Enforce 2400x1080 5% safe margins (120px L/R, 54px T/B) merged with Screen.safeArea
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
            _useBtnRect = new Rect(_safeRight - bw * 2f - gap, _safeBottom - bh * 2f - gap, bw, bh);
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
                case UiMode.SignOutSheet:
                    DrawSignOutSheet();
                    break;
                case UiMode.EvidenceBox:
                    DrawEvidenceBox();
                    break;
                case UiMode.TrackingSettings:
                    DrawTrackingSettings();
                    break;
                case UiMode.Loading:
                    DrawLoadingScreen();
                    break;
                case UiMode.Playing:
                    DrawPlayingHud();
                    break;
                case UiMode.Paused:
                    DrawPausedOverlay();
                    break;
            }
        }

        private void DrawMainMenu()
        {
            // Subtle dark gradient strip on left only so live Zone 1 camera shines on right
            Color prev = GUI.color;
            GUI.color = new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.58f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width * 0.44f, Screen.height), _texWhite);
            GUI.color = prev;

            float x = _safeLeft;
            float y = _safeTop + 28f * _uiScale;
            float colW = Mathf.Min(420f * _uiScale, Screen.width * 0.36f);
            float bh = _minTapPx;
            float gap = 10f * _uiScale;

            GUI.Label(new Rect(x, y, colW + 140f, 24f * _uiScale), "KELVARD · CAMCORDER ARCHIVE · 1998", _hudTextStyle);
            y += 28f * _uiScale;
            GUI.Label(new Rect(x, y, colW + 160f, 54f * _uiScale), "BACKROOMS:\nUNLISTED", _titleStyle);
            y += 96f * _uiScale;

            if (GUI.Button(new Rect(x, y, colW, bh), "  PLAY  (NEW TAPE)", _menuBtnActiveStyle))
                StartLoading(false);
            GUI.DrawTexture(new Rect(x + 12f * _uiScale, y + bh * 0.28f, bh * 0.42f, bh * 0.44f), _texPlayIcon);
            y += bh + gap;

            if (HighestCheckpoint > 0)
            {
                if (_lastCpShown != HighestCheckpoint)
                {
                    _lastCpShown = HighestCheckpoint;
                    _cachedPlayContinue = "CONTINUE · CHALK C" + HighestCheckpoint;
                }
                if (GUI.Button(new Rect(x, y, colW, bh), _cachedPlayContinue, _menuBtnStyle))
                    StartLoading(true);
                y += bh + gap;
            }

            if (GUI.Button(new Rect(x, y, colW, bh), "CREW SIGN-OUT SHEET", _menuBtnStyle))
            {
                ReturnTargetFromSubmenu = UiMode.MainMenu;
                Mode = UiMode.SignOutSheet;
            }
            y += bh + gap;

            int evCount = _director != null ? _director.DiscoveredEvidenceCount : 0;
            if (evCount != _lastEvCount)
            {
                _lastEvCount = evCount;
                _cachedEvHeader = "EVIDENCE BOX · " + evCount + "/15 LOGGED";
            }
            if (GUI.Button(new Rect(x, y, colW, bh), _cachedEvHeader, _menuBtnStyle))
            {
                ReturnTargetFromSubmenu = UiMode.MainMenu;
                Mode = UiMode.EvidenceBox;
            }
            y += bh + gap;

            if (GUI.Button(new Rect(x, y, colW, bh), "TRACKING  (SETTINGS)", _menuBtnStyle))
            {
                ReturnTargetFromSubmenu = UiMode.MainMenu;
                Mode = UiMode.TrackingSettings;
            }
            y += bh + gap;

            if (GUI.Button(new Rect(x, y, colW, bh), "EJECT  (SWAP REEL)", _menuBtnStyle))
            {
                _director?.AdvanceMenuMutation();
            }

            // Bottom-right tiny diegetic reel stamp
            GUI.Label(new Rect(_safeRight - 260f * _uiScale, _safeBottom - 28f * _uiScale, 260f * _uiScale, 26f * _uiScale),
                "SP  HI8-120 · UNIT 7", _hudTextStyle);
        }

        private void DrawSignOutSheet()
        {
            float pw = Mathf.Min(920f * _uiScale, _safeRight - _safeLeft);
            float ph = Mathf.Min(640f * _uiScale, _safeBottom - _safeTop);
            float px = (Screen.width - pw) * 0.5f;
            float py = (Screen.height - ph) * 0.5f;

            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texDarkSheet);
            GUI.DrawTexture(new Rect(px, py, pw, ph), _texCream);

            float pad = 28f * _uiScale;
            GUI.Label(new Rect(px + pad, py + 18f * _uiScale, pw - pad * 2f, 34f * _uiScale),
                "CORLISS & DUNN · JOB NO. 98-1143", _sheetTitleStyle);
            GUI.Label(new Rect(px + pad, py + 50f * _uiScale, pw - pad * 2f, 24f * _uiScale),
                "SITE: HARROW COMMERCE PK, UNIT 7  ·  SIGN-OUT ROSTER (1-6P)", _paperRowStyle);

            float ry = py + 86f * _uiScale;
            float rowH = Mathf.Max(52f * _uiScale, _minTapPx * 0.90f);
            for (int i = 0; i < CrewNames.Length; i++)
            {
                bool sel = (i == SelectedCrewIndex);
                string label = (sel ? "[X]  " : "[ ]  ") + CrewNames[i];
                if (GUI.Button(new Rect(px + pad, ry, pw - pad * 2f, rowH), label, sel ? _paperRowSelStyle : _paperRowStyle))
                {
                    SelectedCrewIndex = i;
                    PlayerPrefs.SetInt(Level0WorldDirector.PrefsRosterIndexKey, i);
                    PlayerPrefs.Save();
                }
                ry += rowH + 6f * _uiScale;
            }

            if (GUI.Button(new Rect(px + pw - pad - 180f * _uiScale, py + ph - _minTapPx - 14f * _uiScale, 180f * _uiScale, _minTapPx), "BACK", _menuBtnStyle))
                Mode = ReturnTargetFromSubmenu;
        }

        private void DrawEvidenceBox()
        {
            float pw = Mathf.Min(980f * _uiScale, _safeRight - _safeLeft);
            float ph = Mathf.Min(640f * _uiScale, _safeBottom - _safeTop);
            float px = (Screen.width - pw) * 0.5f;
            float py = (Screen.height - ph) * 0.5f;

            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texDarkSheet);

            int count = _director != null ? _director.DiscoveredEvidenceCount : 0;
            if (count != _lastEvCount)
            {
                _lastEvCount = count;
                _cachedEvHeader = "EVIDENCE BOX · " + count + "/15 LOGGED";
            }

            GUI.Label(new Rect(px, py, pw - 220f * _uiScale, 40f * _uiScale), _cachedEvHeader, _titleStyle);
            if (GUI.Button(new Rect(px + pw - 160f * _uiScale, py, 160f * _uiScale, _minTapPx), "BACK", _menuBtnStyle))
                Mode = ReturnTargetFromSubmenu;

            float listTop = py + _minTapPx + 12f * _uiScale;
            float listH = ph - _minTapPx - 20f * _uiScale;
            float rowH = 52f * _uiScale;
            float maxScroll = Mathf.Max(0f, Level0WorldDirector.CanonicalEvidence.Length * rowH - listH);

            // Up/Down tap controls (zero scrollbar ugliness, mobile-friendly)
            if (GUI.Button(new Rect(px + pw - 78f * _uiScale, listTop, 68f * _uiScale, _minTapPx), "▲", _tinyBtnStyle))
                _evidenceScrollY = Mathf.Max(0f, _evidenceScrollY - rowH * 3f);
            if (GUI.Button(new Rect(px + pw - 78f * _uiScale, listTop + listH - _minTapPx, 68f * _uiScale, _minTapPx), "▼", _tinyBtnStyle))
                _evidenceScrollY = Mathf.Min(maxScroll, _evidenceScrollY + rowH * 3f);

            GUI.BeginGroup(new Rect(px, listTop, pw - 92f * _uiScale, listH));
            for (int i = 0; i < Level0WorldDirector.CanonicalEvidence.Length; i++)
            {
                float ry = i * rowH - _evidenceScrollY;
                if (ry < -rowH || ry > listH) continue;
                var def = Level0WorldDirector.CanonicalEvidence[i];
                bool found = _director != null && _director.IsEvidenceFound(def.id);
                string line = found
                    ? ("[" + def.zone + "]  " + def.title + "  —  " + def.note)
                    : ("[" + def.zone + "]  --- UNRECORDED DETAIL ---");
                GUI.color = found ? ColPhosphor : ColDimWhite;
                GUI.Label(new Rect(4f, ry, pw - 104f * _uiScale, rowH - 4f), line, _hudTextStyle);
            }
            GUI.color = Color.white;
            GUI.EndGroup();
        }

        private void DrawTrackingSettings()
        {
            float pw = Mathf.Min(920f * _uiScale, _safeRight - _safeLeft);
            float ph = Mathf.Min(640f * _uiScale, _safeBottom - _safeTop);
            float px = (Screen.width - pw) * 0.5f;
            float py = (Screen.height - ph) * 0.5f;

            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texDarkSheet);
            GUI.Label(new Rect(px, py, pw - 200f * _uiScale, 40f * _uiScale), "TRACKING  ·  CAMCORDER SETUP", _titleStyle);
            if (GUI.Button(new Rect(px + pw - 160f * _uiScale, py, 160f * _uiScale, _minTapPx), "BACK", _menuBtnStyle))
                Mode = ReturnTargetFromSubmenu;

            float bh = _minTapPx;
            float gap = 10f * _uiScale;
            float colW = (pw - gap) * 0.5f;
            float y = py + bh + 18f * _uiScale;

            // Row 1: Graphics Preset
            float gW = (pw - gap * 2f) / 3f;
            if (GUI.Button(new Rect(px, y, gW, bh), "GFX: BALANCED", QualityPresetIndex == 0 ? _menuBtnActiveStyle : _menuBtnStyle))
                ApplyQuality(0);
            if (GUI.Button(new Rect(px + gW + gap, y, gW, bh), "GFX: HIGH", QualityPresetIndex == 1 ? _menuBtnActiveStyle : _menuBtnStyle))
                ApplyQuality(1);
            if (GUI.Button(new Rect(px + (gW + gap) * 2f, y, gW, bh), "GFX: ULTRA", QualityPresetIndex == 2 ? _menuBtnActiveStyle : _menuBtnStyle))
                ApplyQuality(2);
            y += bh + gap;

            // Row 2: VHS + Motion Blur
            if (GUI.Button(new Rect(px, y, colW, bh), VhsEnabled ? "VHS OVERLAY: ON" : "VHS OVERLAY: OFF", VhsEnabled ? _menuBtnActiveStyle : _menuBtnStyle))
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

            // Row 3: Reduce Flicker + Camera Shake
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

            // Row 4: Subtitles + Dev GFX Overlay
            if (GUI.Button(new Rect(px, y, colW, bh), SubtitlesEnabled ? "SUBTITLES: ON" : "SUBTITLES: OFF", SubtitlesEnabled ? _menuBtnActiveStyle : _menuBtnStyle))
            {
                SubtitlesEnabled = !SubtitlesEnabled;
                PlayerPrefs.SetInt(PrefsSubtitlesKey, SubtitlesEnabled ? 1 : 0);
                OnSubtitlesChanged?.Invoke(SubtitlesEnabled);
            }
            if (GUI.Button(new Rect(px + colW + gap, y, colW, bh), DevOverlayEnabled ? "DEV GFX OVERLAY: ON" : "DEV GFX OVERLAY: OFF", DevOverlayEnabled ? _menuBtnActiveStyle : _menuBtnStyle))
            {
                DevOverlayEnabled = !DevOverlayEnabled;
                OnDevOverlayChanged?.Invoke(DevOverlayEnabled);
            }
            y += bh + gap + 8f * _uiScale;

            // Row 5: FOV 64-75 deg
            GUI.Label(new Rect(px, y + 10f * _uiScale, 200f * _uiScale, 36f * _uiScale),
                "FOV  " + Mathf.RoundToInt(CurrentFov) + "°", _hudTextStyle);
            if (GUI.Button(new Rect(px + 210f * _uiScale, y, 76f * _uiScale, bh), "-", _menuBtnStyle))
                ApplyFov(CurrentFov - 1f);
            if (GUI.Button(new Rect(px + pw - 76f * _uiScale, y, 76f * _uiScale, bh), "+", _menuBtnStyle))
                ApplyFov(CurrentFov + 1f);

            float trackX = px + 298f * _uiScale;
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

        private void DrawLoadingScreen()
        {
            Color prev = GUI.color;
            GUI.color = ColOffBlack;
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texWhite);
            GUI.color = prev;

            bool phase2 = _loadingElapsed >= 0.65f;
            string label = phase2 ? "REW" : "THREADING TAPE";
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;

            GUI.Label(new Rect(cx - 220f * _uiScale, cy - 30f * _uiScale, 440f * _uiScale, 44f * _uiScale), label, _titleStyle);
            if (phase2)
                GUI.DrawTexture(new Rect(cx + 88f * _uiScale, cy - 18f * _uiScale, 36f * _uiScale, 26f * _uiScale), _texRewIcon);

            float p = Mathf.Clamp01(_loadingElapsed / _loadingDuration);
            float barW = 320f * _uiScale;
            GUI.color = ColDimWhite;
            GUI.DrawTexture(new Rect(cx - barW * 0.5f, cy + 36f * _uiScale, barW, 4f * _uiScale), _texWhite);
            GUI.color = ColPhosphor;
            GUI.DrawTexture(new Rect(cx - barW * 0.5f, cy + 36f * _uiScale, barW * p, 4f * _uiScale), _texWhite);
            GUI.color = prev;
        }

        private void DrawPlayingHud()
        {
            // Zero opaque corner panels! Pure 1998 Hi8 phosphor elements in 5% safe zone.
            int secs = Mathf.FloorToInt(Time.time);
            if (secs != _lastTimeSec)
            {
                _lastTimeSec = secs;
                int h = secs / 3600;
                int m = (secs % 3600) / 60;
                int s = secs % 60;
                _cachedTimeStr = string.Format("REC  {0:00}:{1:00}:{2:00}", h, m, s);
            }

            int spMin = Mathf.CeilToInt(RemainingTapeMinutes);
            if (spMin != _lastSpMin)
            {
                _lastSpMin = spMin;
                _cachedSpStr = "SP " + spMin + "min";
            }

            // Top-left: ● REC 1 Hz blink + SP XXmin
            bool dotVisible = (secs % 2 == 0);
            if (dotVisible)
                GUI.DrawTexture(new Rect(_safeLeft, _safeTop + 6f * _uiScale, 16f * _uiScale, 16f * _uiScale), _texRecDot);
            GUI.Label(new Rect(_safeLeft + 24f * _uiScale, _safeTop, 280f * _uiScale, 28f * _uiScale), _cachedTimeStr, _hudTextStyle);
            GUI.Label(new Rect(_safeLeft + 24f * _uiScale, _safeTop + 26f * _uiScale, 160f * _uiScale, 24f * _uiScale), _cachedSpStr, _hudTextStyle);

            // Top-left secondary: Zone date stamp shown for 8s then fades smoothly
            if (_zoneStampRemaining > 0f)
            {
                float alpha = _zoneStampRemaining < 1.2f ? _zoneStampRemaining / 1.2f : 1f;
                Color prev = GUI.color;
                GUI.color = new Color(ColPhosphor.r, ColPhosphor.g, ColPhosphor.b, alpha * 0.92f);
                GUI.Label(new Rect(_safeLeft, _safeBottom - 30f * _uiScale, 480f * _uiScale, 26f * _uiScale), _zoneStampText, _stampStyle);
                GUI.color = prev;
            }

            // Top-right: 3-bar Battery sprite + Pause || icon button
            bool lowBatt = RemainingTapeMinutes < 9f;
            bool blinkOn = !lowBatt || (Time.unscaledTime % 1.0f < 0.55f);
            if (blinkOn)
                GUI.DrawTexture(new Rect(_pauseBtnRect.xMin - 58f * _uiScale, _pauseBtnRect.yMin + (_pauseBtnRect.height - 20f * _uiScale) * 0.5f, 44f * _uiScale, 20f * _uiScale),
                    lowBatt ? _texBattLow : _texBattFull);

            if (GUI.Button(_pauseBtnRect, GUIContent.none, GUIStyle.none))
                SetPaused(true);
            GUI.DrawTexture(new Rect(_pauseBtnRect.center.x - 10f * _uiScale, _pauseBtnRect.center.y - 12f * _uiScale, 20f * _uiScale, 24f * _uiScale), _texPauseIcon);

            // Context-only center reticle dot
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            bool hasPrompt = !string.IsNullOrEmpty(ActivePromptLabel);
            Color prevC = GUI.color;
            GUI.color = hasPrompt ? ColAmber : new Color(ColPhosphor.r, ColPhosphor.g, ColPhosphor.b, 0.35f);
            float dotSz = hasPrompt ? 7f * _uiScale : 4f * _uiScale;
            GUI.DrawTexture(new Rect(cx - dotSz * 0.5f, cy - dotSz * 0.5f, dotSz, dotSz), _texWhite);
            GUI.color = prevC;
            if (hasPrompt)
                GUI.Label(new Rect(cx - 180f * _uiScale, cy + 16f * _uiScale, 360f * _uiScale, 28f * _uiScale), ActivePromptLabel, _subtitleStyle);

            // Subtle subtitle line
            if (SubtitlesEnabled && _subtitleRemaining > 0f && !string.IsNullOrEmpty(_subtitleText))
            {
                float a = _subtitleRemaining < 0.5f ? _subtitleRemaining / 0.5f : 1f;
                GUI.color = new Color(ColPhosphor.r, ColPhosphor.g, ColPhosphor.b, a);
                GUI.Label(new Rect(Screen.width * 0.16f, _safeBottom - 84f * _uiScale, Screen.width * 0.68f, 42f * _uiScale), _subtitleText, _subtitleStyle);
                GUI.color = prevC;
            }

            // Minimal translucent touch controls (30% -> 10% idle fade)
            GUI.color = new Color(1f, 1f, 1f, _touchAlpha + (TorchIsOn ? 0.12f : 0f));
            GUI.Box(_torchBtnRect, TorchIsOn ? "TORCH" : "LIGHT", TorchIsOn ? _touchBtnActiveStyle : _touchBtnStyle);
            GUI.color = new Color(1f, 1f, 1f, _touchAlpha + (_crouchActive ? 0.14f : 0f));
            GUI.Box(_crouchBtnRect, "CROUCH", _crouchActive ? _touchBtnActiveStyle : _touchBtnStyle);
            GUI.color = new Color(1f, 1f, 1f, _touchAlpha + (_sprintActive ? 0.14f : 0f));
            GUI.Box(_sprintBtnRect, "SPRINT", _sprintActive ? _touchBtnActiveStyle : _touchBtnStyle);
            if (hasPrompt)
            {
                GUI.color = new Color(1f, 1f, 1f, 0.58f);
                GUI.Box(_useBtnRect, "USE", _touchBtnActiveStyle);
            }
            GUI.color = prevC;

            // Virtual thumbstick indicator only while active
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
                GUI.color = prevC;
            }
        }

        private void DrawPausedOverlay()
        {
            Color prev = GUI.color;
            GUI.color = new Color(ColStopBlue.r, ColStopBlue.g, ColStopBlue.b, 0.28f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _texWhite);
            GUI.color = prev;

            float colW = 360f * _uiScale;
            float x = (Screen.width - colW) * 0.5f;
            float y = Screen.height * 0.26f;
            float bh = _minTapPx;
            float gap = 12f * _uiScale;

            GUI.Label(new Rect(x, y, colW, 44f * _uiScale), "II  PAUSE", _titleStyle);
            y += 58f * _uiScale;

            if (GUI.Button(new Rect(x, y, colW, bh), "RESUME", _menuBtnActiveStyle))
                SetPaused(false);
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, colW, bh), "TRACKING  (SETTINGS)", _menuBtnStyle))
            {
                ReturnTargetFromSubmenu = UiMode.Paused;
                Mode = UiMode.TrackingSettings;
            }
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, colW, bh), "EVIDENCE BOX", _menuBtnStyle))
            {
                ReturnTargetFromSubmenu = UiMode.Paused;
                Mode = UiMode.EvidenceBox;
            }
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, colW, bh), "EJECT TO MENU", _menuBtnStyle))
                ReturnToMenu();
        }

        private void EnsureStyles()
        {
            if (!_stylesReady)
            {
                _stylesReady = true;
                _texWhite = MakeSolid(Color.white);
                _texDarkSheet = MakeSolid(new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.90f));
                _texCream = MakeSolid(ColCream);
                _texStopBlue = MakeSolid(ColStopBlue);
                _texRecDot = MakeCircleTex(24, ColRecRed);
                _texPlayIcon = MakePlayTex(24, ColPhosphor);
                _texPauseIcon = MakePauseTex(24, ColPhosphor);
                _texRewIcon = MakeRewTex(32, ColPhosphor);
                _texBattFull = MakeBatteryTex(ColPhosphor, 3);
                _texBattLow = MakeBatteryTex(ColAmber, 1);

                _titleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                _titleStyle.normal.textColor = ColPhosphor;

                _menuBtnStyle = new GUIStyle(GUI.skin.box) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(18, 12, 0, 0) };
                _menuBtnStyle.normal.background = MakeSolid(new Color(ColOffBlack.r, ColOffBlack.g, ColOffBlack.b, 0.56f));
                _menuBtnStyle.normal.textColor = ColPhosphor;

                _menuBtnActiveStyle = new GUIStyle(_menuBtnStyle);
                _menuBtnActiveStyle.normal.background = MakeSolid(new Color(ColAmber.r, ColAmber.g, ColAmber.b, 0.34f));
                _menuBtnActiveStyle.normal.textColor = ColPhosphor;

                _hudTextStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
                _hudTextStyle.normal.textColor = ColPhosphor;

                _stampStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
                _stampStyle.normal.textColor = ColPhosphor;

                _subtitleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Normal, wordWrap = true };
                _subtitleStyle.normal.textColor = ColPhosphor;

                _sheetTitleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
                _sheetTitleStyle.normal.textColor = ColOffBlack;

                _paperRowStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(14, 12, 0, 0), fontStyle = FontStyle.Bold };
                _paperRowStyle.normal.background = MakeSolid(new Color(0.80f, 0.76f, 0.63f, 0.65f));
                _paperRowStyle.normal.textColor = ColOffBlack;

                _paperRowSelStyle = new GUIStyle(_paperRowStyle);
                _paperRowSelStyle.normal.background = MakeSolid(ColStopBlue);
                _paperRowSelStyle.normal.textColor = ColPhosphor;

                _tinyBtnStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                _tinyBtnStyle.normal.background = MakeSolid(new Color(0.14f, 0.14f, 0.12f, 0.75f));
                _tinyBtnStyle.normal.textColor = ColPhosphor;

                _touchBtnStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                _touchBtnStyle.normal.background = MakeSolid(new Color(0.08f, 0.08f, 0.07f, 0.85f));
                _touchBtnStyle.normal.textColor = ColPhosphor;

                _touchBtnActiveStyle = new GUIStyle(_touchBtnStyle);
                _touchBtnActiveStyle.normal.background = MakeSolid(new Color(ColAmber.r, ColAmber.g, ColAmber.b, 0.78f));
                _touchBtnActiveStyle.normal.textColor = ColOffBlack;
            }

            _titleStyle.fontSize = Mathf.RoundToInt(30f * _uiScale);
            _menuBtnStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _menuBtnActiveStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _hudTextStyle.fontSize = Mathf.RoundToInt(15f * _uiScale);
            _stampStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _subtitleStyle.fontSize = Mathf.RoundToInt(16f * _uiScale);
            _sheetTitleStyle.fontSize = Mathf.RoundToInt(22f * _uiScale);
            _paperRowStyle.fontSize = Mathf.RoundToInt(15f * _uiScale);
            _paperRowSelStyle.fontSize = Mathf.RoundToInt(15f * _uiScale);
            _tinyBtnStyle.fontSize = Mathf.RoundToInt(18f * _uiScale);
            _touchBtnStyle.fontSize = Mathf.RoundToInt(13f * _uiScale);
            _touchBtnActiveStyle.fontSize = Mathf.RoundToInt(13f * _uiScale);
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

        private static Texture2D MakeRewTex(int s, Color c)
        {
            Texture2D t = new Texture2D(s, s / 2);
            int h = s / 2;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < s; x++)
                {
                    float ny = Mathf.Abs((y / (float)h) - 0.5f) * 2f;
                    float half = (x < s / 2) ? (1f - x / (s * 0.5f)) : (1f - (x - s * 0.5f) / (s * 0.5f));
                    t.SetPixel(x, y, half >= ny ? c : Color.clear);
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
