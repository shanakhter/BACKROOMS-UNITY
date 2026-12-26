using UnityEngine;
using Backrooms.Core.Contracts;

namespace Backrooms.Runtime.Input
{
    public sealed class MobileTouchInputProvider : IInputProvider
    {
        private const float LookSensitivity = 0.20f;

        private int _moveFingerId = -1;
        private Vector2 _moveOrigin;
        private Vector2 _moveCurrent;

        private int _lookFingerId = -1;
        private Vector2 _lastLookPos;

        private bool _pendingFlashlightToggle;
        private bool _flashlightState = true;

        private float _uiScale = 1f;
        private float _joystickMaxRadius = 90f;
        private Rect _flashlightBtnRect;
        private GUIStyle _btnStyle;
        private Texture2D _whiteTex;

        public MobileTouchInputProvider()
        {
            _whiteTex = new Texture2D(1, 1);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();
        }

        public void SetFlashlightLabelState(bool isOn)
        {
            _flashlightState = isOn;
        }

        private void RefreshLayout()
        {
            _uiScale = Mathf.Clamp(Screen.height / 720f, 1.0f, 2.5f);
            _joystickMaxRadius = 90f * _uiScale;

            Rect safe = Screen.safeArea;
            float btnW = 190f * _uiScale;
            float btnH = 64f * _uiScale;
            float rightX = safe.xMax - btnW - 22f * _uiScale;
            float topY = (Screen.height - safe.yMax) + 18f * _uiScale;
            _flashlightBtnRect = new Rect(rightX, topY, btnW, btnH);
        }

        public PlayerInputFrame SampleFrame(float deltaTime)
        {
            RefreshLayout();

            Vector2 moveAxes = Vector2.zero;
            Vector2 lookDelta = Vector2.zero;
            float splitX = Screen.width * 0.45f;

            if (UnityEngine.Input.touchCount == 0)
            {
                _moveFingerId = -1;
                _lookFingerId = -1;
            }

            for (int i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                Touch t = UnityEngine.Input.GetTouch(i);
                Vector2 guiPos = new Vector2(t.position.x, Screen.height - t.position.y);

                if (t.phase == TouchPhase.Began)
                {
                    if (_flashlightBtnRect.Contains(guiPos))
                    {
                        _pendingFlashlightToggle = true;
                        continue;
                    }

                    if (t.position.x < splitX && _moveFingerId == -1)
                    {
                        _moveFingerId = t.fingerId;
                        _moveOrigin = t.position;
                        _moveCurrent = t.position;
                    }
                    else if (t.position.x >= splitX && _lookFingerId == -1)
                    {
                        _lookFingerId = t.fingerId;
                        _lastLookPos = t.position;
                    }
                }
                else if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary)
                {
                    if (t.fingerId == _moveFingerId)
                    {
                        _moveCurrent = t.position;
                    }
                    else if (t.fingerId == _lookFingerId)
                    {
                        lookDelta += (t.position - _lastLookPos) * LookSensitivity;
                        _lastLookPos = t.position;
                    }
                }
                else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                {
                    if (t.fingerId == _moveFingerId) _moveFingerId = -1;
                    else if (t.fingerId == _lookFingerId) _lookFingerId = -1;
                }
            }

            if (_moveFingerId != -1)
            {
                Vector2 clamped = Vector2.ClampMagnitude(_moveCurrent - _moveOrigin, _joystickMaxRadius);
                moveAxes = clamped / _joystickMaxRadius;
            }

            bool toggled = _pendingFlashlightToggle;
            _pendingFlashlightToggle = false;

            return new PlayerInputFrame
            {
                MoveAxes = moveAxes,
                LookDelta = lookDelta,
                FlashlightToggled = toggled
            };
        }

        public void RenderOverlayGui()
        {
            if (_btnStyle == null)
            {
                _btnStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold
                };
                _btnStyle.normal.textColor = Color.white;
            }
            _btnStyle.fontSize = Mathf.RoundToInt(19f * _uiScale);

            string label = _flashlightState ? "LIGHT: ON" : "LIGHT: OFF";
#if UNITY_ANDROID && !UNITY_EDITOR
            GUI.Box(_flashlightBtnRect, label, _btnStyle);
#else
            if (GUI.Button(_flashlightBtnRect, label, _btnStyle))
            {
                _pendingFlashlightToggle = true;
            }
#endif

            if (_moveFingerId != -1 && _whiteTex != null)
            {
                float ringSize = 112f * _uiScale;
                float thumbSize = 48f * _uiScale;
                Vector2 originGui = new Vector2(_moveOrigin.x, Screen.height - _moveOrigin.y);
                Vector2 clamped = Vector2.ClampMagnitude(_moveCurrent - _moveOrigin, _joystickMaxRadius);
                Vector2 thumbGui = new Vector2(_moveOrigin.x + clamped.x, Screen.height - (_moveOrigin.y + clamped.y));

                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.20f);
                GUI.DrawTexture(new Rect(originGui.x - ringSize * 0.5f, originGui.y - ringSize * 0.5f, ringSize, ringSize), _whiteTex);
                GUI.color = new Color(1f, 1f, 1f, 0.50f);
                GUI.DrawTexture(new Rect(thumbGui.x - thumbSize * 0.5f, thumbGui.y - thumbSize * 0.5f, thumbSize, thumbSize), _whiteTex);
                GUI.color = prev;
            }
        }
    }
}
