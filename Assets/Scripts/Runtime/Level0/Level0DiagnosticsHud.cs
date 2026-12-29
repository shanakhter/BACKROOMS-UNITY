using System;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace Backrooms.Runtime.Level0
{
    public struct TouchCommandState
    {
        public Vector2 MoveAxes;
        public Vector2 LookDelta;
        public bool HasMoveTouch;
        public bool TorchToggled;
        public bool CrouchHeld;
        public bool SprintHeld;
    }

    /// <summary>
    /// T-104 cleaned multi-touch HUD & Diagnostics overlay:
    /// - Removed dead Beam, SSAO, Decals, Hazmat, and Shd controls/readouts.
    /// - Keeps Balanced / High / Ultra, Torch: ON/OFF, Flicker: ON/OFF, FOV (64-75 deg) slider.
    /// - Adds VHS: ON/OFF, Glitch test burst, FFWD toggle, and live LM:count readout.
    /// - Implements verified Liminality global FirstPersonController touch deadzone (minDim / 100f)
    ///   and look sensitivity scaling (cameraSensitivity / 1200f).
    /// </summary>
    public sealed class Level0DiagnosticsHud
    {
        public event Action<int> OnQualityPresetSelected;
        public event Action<bool> OnFlickerToggled;
        public event Action<bool> OnVhsToggled;
        public event Action OnGlitchBurstPressed;
        public event Action<bool> OnFfwdToggled;
        public event Action<float> OnFovChanged;

        public const float MinFov = 64f;
        public const float MaxFov = 75f;

        // Verified global FirstPersonController constants
        public float CameraSensitivity = 400f;
        public float MoveInputDeadZoneDivisor = 100f;

        public bool ShowDiagnostics = false;
        public bool ShowChrome = true;
        public int CurrentPresetIndex;
        public bool TorchIsOn = true;
        public bool FlickerEnabled = false;
        public bool VhsEnabled = true;
        public bool FfwdEnabled = false;
        public float CurrentFov = 70f;
        public float CurrentRenderScale = 0.80f;
        public int LightmapCount;

        private int _moveFingerId = -1;
        private Vector2 _moveOrigin;
        private Vector2 _moveCurrent;
        private int _lookFingerId = -1;
        private int _fovFingerId = -1;

        private bool _crouchActive;
        private bool _sprintActive;
        private bool _pendingTorchToggle;

        private float _uiScale = 1f;
        private float _joyRadius = 86f;

        private Rect _torchBtn;
        private Rect _crouchBtn;
        private Rect _sprintBtn;
        private Rect _statsBtn;
        private Rect _hudToggleBtn;
        private Rect _panelRect;
        private Rect[] _presetRects = new Rect[3];
        private Rect[] _toggleRects = new Rect[5];
        private Rect _fovLabelRect;
        private Rect _fovMinusRect;
        private Rect _fovTrackRect;
        private Rect _fovPlusRect;

        private GUIStyle _btnStyle;
        private GUIStyle _btnActiveStyle;
        private GUIStyle _recStyle;
        private GUIStyle _statStyle;
        private GUIStyle _panelBgStyle;
        private Texture2D _whiteTex;
        private Texture2D _panelTex;

        private ProfilerRecorder _drawCallsRec;
        private ProfilerRecorder _setPassRec;
        private ProfilerRecorder _trisRec;
        private float _smoothedFps = 60f;
        private float _frameMs = 16.6f;

        public Level0DiagnosticsHud()
        {
            _whiteTex = new Texture2D(1, 1);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();

            _panelTex = new Texture2D(1, 1);
            _panelTex.SetPixel(0, 0, new Color(0.05f, 0.05f, 0.04f, 0.78f));
            _panelTex.Apply();

            try
            {
                _drawCallsRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
                _setPassRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
                _trisRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            }
            catch
            {
                // Graceful no-op on stripped release builds
            }
        }

        public void Dispose()
        {
            if (_drawCallsRec.Valid) _drawCallsRec.Dispose();
            if (_setPassRec.Valid) _setPassRec.Dispose();
            if (_trisRec.Valid) _trisRec.Dispose();
        }

        private void RefreshLayout()
        {
            _uiScale = Mathf.Clamp(Screen.height / 720f, 1.0f, 2.4f);
            _joyRadius = 86f * _uiScale;

            Rect safe = Screen.safeArea;
            float leftX = safe.xMin + 18f * _uiScale;
            float rightX = safe.xMax - 18f * _uiScale;
            float topY = (Screen.height - safe.yMax) + 14f * _uiScale;
            float bottomY = (Screen.height - safe.yMin) - 18f * _uiScale;

            _statsBtn = new Rect(leftX, topY, 114f * _uiScale, 38f * _uiScale);
            _hudToggleBtn = new Rect(rightX - 96f * _uiScale, topY, 96f * _uiScale, 38f * _uiScale);

            float bw = 114f * _uiScale;
            float bh = 54f * _uiScale;
            float gap = 10f * _uiScale;
            _torchBtn = new Rect(rightX - bw, bottomY - bh * 2 - gap, bw, bh);
            _crouchBtn = new Rect(rightX - bw * 2 - gap, bottomY - bh, bw, bh);
            _sprintBtn = new Rect(rightX - bw, bottomY - bh, bw, bh);

            float pw = 420f * _uiScale;
            float ph = 356f * _uiScale;
            _panelRect = new Rect(leftX, topY + 52f * _uiScale, pw, ph);

            float px = _panelRect.x + 12f * _uiScale;
            float py = _panelRect.y + 112f * _uiScale;
            float pbw = (pw - 40f * _uiScale) / 3f;
            float pbh = 38f * _uiScale;
            for (int i = 0; i < 3; i++)
            {
                _presetRects[i] = new Rect(px + i * (pbw + 8f * _uiScale), py, pbw, pbh);
            }

            float ty = py + 48f * _uiScale;
            float tbw = (pw - 32f * _uiScale) / 2f;
            for (int i = 0; i < 5; i++)
            {
                int col = i % 2;
                int row = i / 2;
                _toggleRects[i] = new Rect(px + col * (tbw + 8f * _uiScale), ty + row * (pbh + 6f * _uiScale), tbw, pbh);
            }

            float fy = ty + 3 * (pbh + 6f * _uiScale) + 6f * _uiScale;
            float lblW = 92f * _uiScale;
            float stepW = 40f * _uiScale;
            float gapF = 6f * _uiScale;
            _fovLabelRect = new Rect(px, fy, lblW, 38f * _uiScale);
            _fovMinusRect = new Rect(_fovLabelRect.xMax + gapF, fy, stepW, 38f * _uiScale);
            _fovPlusRect = new Rect(_panelRect.xMax - 12f * _uiScale - stepW, fy, stepW, 38f * _uiScale);
            _fovTrackRect = new Rect(_fovMinusRect.xMax + gapF, fy, _fovPlusRect.xMin - _fovMinusRect.xMax - gapF * 2f, 38f * _uiScale);
        }

        public bool IsPointOverHud(Vector2 guiPos)
        {
            if (_statsBtn.Contains(guiPos) || _hudToggleBtn.Contains(guiPos)) return true;
            if (ShowChrome && (_torchBtn.Contains(guiPos) || _crouchBtn.Contains(guiPos) || _sprintBtn.Contains(guiPos))) return true;
            if (ShowDiagnostics && _panelRect.Contains(guiPos)) return true;
            return false;
        }

        public TouchCommandState Sample(float rawDt)
        {
            RefreshLayout();
            if (rawDt > 0.0001f)
            {
                _smoothedFps = Mathf.Lerp(_smoothedFps, 1f / rawDt, 0.08f);
                _frameMs = Mathf.Lerp(_frameMs, rawDt * 1000f, 0.08f);
            }

            Vector2 rawMoveDelta = Vector2.zero;
            Vector2 lookDelta = Vector2.zero;
            float halfW = Mathf.Max(1f, Screen.width) * 0.5f;
            float minDim = Mathf.Min(Mathf.Max(1f, Screen.width), Mathf.Max(1f, Screen.height));
            float deadZonePx = minDim / Mathf.Max(1f, MoveInputDeadZoneDivisor);
            float deadZoneSqr = deadZonePx * deadZonePx;
            float lookScale = CameraSensitivity / 1200f; // Verified global FirstPersonController divisor (0x44960000)

            if (UnityEngine.Input.touchCount == 0)
            {
                _moveFingerId = -1;
                _lookFingerId = -1;
                _fovFingerId = -1;
            }

            for (int i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                Touch t = UnityEngine.Input.GetTouch(i);
                Vector2 guiPos = new Vector2(t.position.x, Screen.height - t.position.y);

                if (t.phase == TouchPhase.Began)
                {
                    if (ShowDiagnostics && _fovTrackRect.Contains(guiPos))
                    {
                        _fovFingerId = t.fingerId;
                        ApplyFovFromGuiX(guiPos.x);
                        continue;
                    }

                    if (HandleButtonTap(guiPos))
                    {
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
                    if (t.fingerId == _fovFingerId)
                    {
                        ApplyFovFromGuiX(guiPos.x);
                    }
                    else if (t.fingerId == _moveFingerId)
                    {
                        _moveCurrent = t.position;
                    }
                    else if (t.fingerId == _lookFingerId && t.phase == TouchPhase.Moved)
                    {
                        lookDelta += t.deltaPosition * lookScale;
                    }
                }
                else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                {
                    if (t.fingerId == _fovFingerId) _fovFingerId = -1;
                    else if (t.fingerId == _moveFingerId) _moveFingerId = -1;
                    else if (t.fingerId == _lookFingerId) _lookFingerId = -1;
                }
            }

            Vector2 moveAxes = Vector2.zero;
            bool hasMoveTouch = _moveFingerId != -1;
            if (hasMoveTouch)
            {
                rawMoveDelta = _moveCurrent - _moveOrigin;
                float sqr = rawMoveDelta.sqrMagnitude;
                if (sqr > deadZoneSqr)
                {
                    float mag = Mathf.Sqrt(sqr);
                    // Verified global FirstPersonController: constant normalized direction once past deadzone
                    moveAxes = rawMoveDelta / mag;
                }
            }

#if UNITY_EDITOR || UNITY_STANDALONE
            Vector2 kb = new Vector2(UnityEngine.Input.GetAxisRaw("Horizontal"), UnityEngine.Input.GetAxisRaw("Vertical"));
            if (kb.sqrMagnitude > 0.01f)
            {
                moveAxes = kb.normalized;
                hasMoveTouch = true;
            }
            if (UnityEngine.Input.GetKeyDown(KeyCode.F)) _pendingTorchToggle = true;
            _crouchActive = UnityEngine.Input.GetKey(KeyCode.C) || UnityEngine.Input.GetKey(KeyCode.LeftControl);
            _sprintActive = UnityEngine.Input.GetKey(KeyCode.LeftShift);
#endif

            bool torchToggled = _pendingTorchToggle;
            _pendingTorchToggle = false;

            return new TouchCommandState
            {
                MoveAxes = moveAxes,
                LookDelta = lookDelta,
                HasMoveTouch = hasMoveTouch,
                TorchToggled = torchToggled,
                CrouchHeld = _crouchActive,
                SprintHeld = _sprintActive
            };
        }

        private bool HandleButtonTap(Vector2 guiPos)
        {
            if (_statsBtn.Contains(guiPos))
            {
                ShowDiagnostics = !ShowDiagnostics;
                return true;
            }
            if (_hudToggleBtn.Contains(guiPos))
            {
                ShowChrome = !ShowChrome;
                return true;
            }
            if (_torchBtn.Contains(guiPos))
            {
                _pendingTorchToggle = true;
                return true;
            }
            if (_crouchBtn.Contains(guiPos))
            {
                _crouchActive = !_crouchActive;
                if (_crouchActive) _sprintActive = false;
                return true;
            }
            if (_sprintBtn.Contains(guiPos))
            {
                _sprintActive = !_sprintActive;
                if (_sprintActive) _crouchActive = false;
                return true;
            }

            if (!ShowDiagnostics) return false;

            if (_panelRect.Contains(guiPos))
            {
                for (int i = 0; i < 3; i++)
                {
                    if (_presetRects[i].Contains(guiPos))
                    {
                        CurrentPresetIndex = i;
                        OnQualityPresetSelected?.Invoke(i);
                        return true;
                    }
                }
                if (_toggleRects[0].Contains(guiPos))
                {
                    _pendingTorchToggle = true;
                    return true;
                }
                if (_toggleRects[1].Contains(guiPos))
                {
                    FlickerEnabled = !FlickerEnabled;
                    OnFlickerToggled?.Invoke(FlickerEnabled);
                    return true;
                }
                if (_toggleRects[2].Contains(guiPos))
                {
                    VhsEnabled = !VhsEnabled;
                    OnVhsToggled?.Invoke(VhsEnabled);
                    return true;
                }
                if (_toggleRects[3].Contains(guiPos))
                {
                    OnGlitchBurstPressed?.Invoke();
                    return true;
                }
                if (_toggleRects[4].Contains(guiPos))
                {
                    FfwdEnabled = !FfwdEnabled;
                    OnFfwdToggled?.Invoke(FfwdEnabled);
                    return true;
                }
                if (_fovMinusRect.Contains(guiPos))
                {
                    SetFovInternal(CurrentFov - 1f);
                    return true;
                }
                if (_fovPlusRect.Contains(guiPos))
                {
                    SetFovInternal(CurrentFov + 1f);
                    return true;
                }
                if (_fovTrackRect.Contains(guiPos))
                {
                    ApplyFovFromGuiX(guiPos.x);
                    return true;
                }
                return true;
            }

            return false;
        }

        private void ApplyFovFromGuiX(float guiX)
        {
            float t = Mathf.Clamp01((guiX - _fovTrackRect.xMin) / Mathf.Max(1f, _fovTrackRect.width));
            SetFovInternal(Mathf.Lerp(MinFov, MaxFov, t));
        }

        private void SetFovInternal(float value)
        {
            float clamped = Mathf.Round(Mathf.Clamp(value, MinFov, MaxFov));
            if (Mathf.Abs(clamped - CurrentFov) > 0.01f)
            {
                CurrentFov = clamped;
                OnFovChanged?.Invoke(CurrentFov);
            }
        }

        public void Render(Vector3 playerPos, bool grounded)
        {
            EnsureStyles();

            DrawBtn(_statsBtn, ShowDiagnostics ? "GFX [CLOSE]" : $"GFX | {Mathf.RoundToInt(_smoothedFps)}", ShowDiagnostics);
            DrawBtn(_hudToggleBtn, ShowChrome ? "HUD: ON" : "HUD: OFF", false);

            if (ShowChrome)
            {
                int secs = Mathf.FloorToInt(Time.time);
                string dot = (secs % 2 == 0) ? "● " : "  ";
                Rect safe = Screen.safeArea;
                float rx = _statsBtn.xMax + 16f * _uiScale;
                float ry = (Screen.height - safe.yMax) + 18f * _uiScale;
                GUI.Label(new Rect(rx, ry, 420f * _uiScale, 36f * _uiScale),
                    $"{dot}REC {secs / 3600:00}:{(secs % 3600) / 60:00}:{secs % 60:00}  LVL-0 [T-105c]", _recStyle);

                DrawBtn(_torchBtn, TorchIsOn ? "TORCH ON" : "TORCH OFF", TorchIsOn);
                DrawBtn(_crouchBtn, _crouchActive ? "CROUCH *" : "CROUCH", _crouchActive);
                DrawBtn(_sprintBtn, _sprintActive ? "SPRINT *" : "SPRINT", _sprintActive);
            }

            if (_moveFingerId != -1)
            {
                float ring = 104f * _uiScale;
                float dot = 44f * _uiScale;
                Vector2 og = new Vector2(_moveOrigin.x, Screen.height - _moveOrigin.y);
                Vector2 cl = Vector2.ClampMagnitude(_moveCurrent - _moveOrigin, _joyRadius);
                Vector2 tg = new Vector2(_moveOrigin.x + cl.x, Screen.height - (_moveOrigin.y + cl.y));
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.16f);
                GUI.DrawTexture(new Rect(og.x - ring * 0.5f, og.y - ring * 0.5f, ring, ring), _whiteTex);
                GUI.color = new Color(1f, 1f, 1f, 0.42f);
                GUI.DrawTexture(new Rect(tg.x - dot * 0.5f, tg.y - dot * 0.5f, dot, dot), _whiteTex);
                GUI.color = prev;
            }

            if (ShowDiagnostics)
            {
                GUI.Box(_panelRect, GUIContent.none, _panelBgStyle);
                long ramMb = Profiler.GetTotalAllocatedMemoryLong() / (1024 * 1024);
                long draws = _drawCallsRec.Valid ? _drawCallsRec.LastValue : -1;
                long setPass = _setPassRec.Valid ? _setPassRec.LastValue : -1;
                long tris = _trisRec.Valid ? _trisRec.LastValue : -1;

                string text =
                    $"FPS: {_smoothedFps:F1} ({_frameMs:F1} ms)  Scale: {CurrentRenderScale:F2}x  VHS:{(VhsEnabled ? "ON" : "OFF")}  LM:{LightmapCount}\n" +
                    $"Draws: {(draws >= 0 ? draws.ToString() : "n/a")}  |  SetPass: {(setPass >= 0 ? setPass.ToString() : "n/a")}  |  RAM: {ramMb} MB\n" +
                    $"Tris: {(tris >= 0 ? tris.ToString("N0") : "n/a")}   Pos: ({playerPos.x:F1}, {playerPos.y:F2}, {playerPos.z:F1})  Gnd: {(grounded ? "Y" : "N")}";

                GUI.Label(new Rect(_panelRect.x + 14f * _uiScale, _panelRect.y + 10f * _uiScale, _panelRect.width - 28f * _uiScale, 92f * _uiScale), text, _statStyle);

                DrawBtn(_presetRects[0], "Balanced", CurrentPresetIndex == 0);
                DrawBtn(_presetRects[1], "High", CurrentPresetIndex == 1);
                DrawBtn(_presetRects[2], "Ultra", CurrentPresetIndex == 2);

                DrawBtn(_toggleRects[0], TorchIsOn ? "Torch: ON" : "Torch: OFF", TorchIsOn);
                DrawBtn(_toggleRects[1], FlickerEnabled ? "Flicker: ON" : "Flicker: OFF", FlickerEnabled);
                DrawBtn(_toggleRects[2], VhsEnabled ? "VHS: ON" : "VHS: OFF", VhsEnabled);
                DrawBtn(_toggleRects[3], "Glitch Burst", false);
                DrawBtn(_toggleRects[4], FfwdEnabled ? "FFWD: ON" : "FFWD: OFF", FfwdEnabled);

                DrawFovControl();
            }
        }

        private void DrawFovControl()
        {
            GUI.Label(_fovLabelRect, $"FOV: {Mathf.RoundToInt(CurrentFov)}°", _statStyle);
            DrawBtn(_fovMinusRect, "-", false);
            DrawBtn(_fovPlusRect, "+", false);

            Color prev = GUI.color;
            GUI.color = new Color(0.16f, 0.16f, 0.14f, 0.90f);
            float barH = 12f * _uiScale;
            Rect barRect = new Rect(_fovTrackRect.x, _fovTrackRect.center.y - barH * 0.5f, _fovTrackRect.width, barH);
            GUI.DrawTexture(barRect, _whiteTex);

            float t = Mathf.InverseLerp(MinFov, MaxFov, CurrentFov);
            GUI.color = new Color(0.82f, 0.72f, 0.34f, 0.95f);
            GUI.DrawTexture(new Rect(barRect.x, barRect.y, barRect.width * t, barRect.height), _whiteTex);

            float thumbW = 16f * _uiScale;
            float thumbH = 28f * _uiScale;
            float thumbX = Mathf.Lerp(barRect.x, barRect.xMax, t) - thumbW * 0.5f;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(thumbX, _fovTrackRect.center.y - thumbH * 0.5f, thumbW, thumbH), _whiteTex);
            GUI.color = prev;

#if !UNITY_ANDROID || UNITY_EDITOR
            Event e = Event.current;
            if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && _fovTrackRect.Contains(e.mousePosition))
            {
                ApplyFovFromGuiX(e.mousePosition.x);
                e.Use();
            }
#endif
        }

        private void DrawBtn(Rect r, string label, bool active)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            GUI.Box(r, label, active ? _btnActiveStyle : _btnStyle);
#else
            if (GUI.Button(r, label, active ? _btnActiveStyle : _btnStyle))
            {
                HandleButtonTap(r.center);
            }
#endif
        }

        private void EnsureStyles()
        {
            if (_btnStyle == null)
            {
                Texture2D dark = new Texture2D(1, 1);
                dark.SetPixel(0, 0, new Color(0.08f, 0.08f, 0.07f, 0.50f));
                dark.Apply();
                Texture2D hi = new Texture2D(1, 1);
                hi.SetPixel(0, 0, new Color(0.55f, 0.48f, 0.22f, 0.72f));
                hi.Apply();

                _btnStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold
                };
                _btnStyle.normal.background = dark;
                _btnStyle.normal.textColor = new Color(0.95f, 0.94f, 0.88f, 0.92f);

                _btnActiveStyle = new GUIStyle(_btnStyle);
                _btnActiveStyle.normal.background = hi;
                _btnActiveStyle.normal.textColor = Color.white;

                _recStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
                _recStyle.normal.textColor = new Color(0.95f, 0.93f, 0.86f, 0.78f);

                _statStyle = new GUIStyle(GUI.skin.label);
                _statStyle.normal.textColor = new Color(0.84f, 0.95f, 0.82f, 0.96f);

                _panelBgStyle = new GUIStyle(GUI.skin.box);
                _panelBgStyle.normal.background = _panelTex;
            }

            _btnStyle.fontSize = Mathf.RoundToInt(14f * _uiScale);
            _btnActiveStyle.fontSize = Mathf.RoundToInt(14f * _uiScale);
            _recStyle.fontSize = Mathf.RoundToInt(18f * _uiScale);
            _statStyle.fontSize = Mathf.RoundToInt(14f * _uiScale);
        }
    }
}
