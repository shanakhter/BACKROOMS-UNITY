using UnityEngine;
using Backrooms.Core.Contracts;

namespace Backrooms.Runtime.Input
{
    public sealed class MobileTouchInputProvider : IInputProvider
    {
        private const float JoystickMaxRadius = 110f;
        private const float LookSensitivity = 0.22f;

        private int _moveFingerId = -1;
        private Vector2 _moveOrigin;
        private Vector2 _moveCurrent;

        private int _lookFingerId = -1;
        private Vector2 _lastLookPos;

        private bool _pendingFlashlightToggle;
        private bool _flashlightState = true;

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

        public PlayerInputFrame SampleFrame(float deltaTime)
        {
            _flashlightBtnRect = new Rect(Screen.width - 240f, 24f, 210f, 76f);

            Vector2 moveAxes = Vector2.zero;
            Vector2 lookDelta = Vector2.zero;

            for (int i = 0; i < UnityEngine.Input.touchCount; i++)
            {
                Touch t = UnityEngine.Input.GetTouch(i);
                Vector2 guiPos = new Vector2(t.position.x, Screen.height - t.position.y);

                if (t.phase == TouchPhase.Began)
                {
                    if (_flashlightBtnRect.Contains(guiPos))
                    {
                        continue;
                    }

                    if (t.position.x < Screen.width * 0.45f && _moveFingerId == -1)
                    {
                        _moveFingerId = t.fingerId;
                        _moveOrigin = t.position;
                        _moveCurrent = t.position;
                    }
                    else if (t.position.x >= Screen.width * 0.45f && _lookFingerId == -1)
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
                Vector2 clamped = Vector2.ClampMagnitude(_moveCurrent - _moveOrigin, JoystickMaxRadius);
                moveAxes = clamped / JoystickMaxRadius;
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
                _btnStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 22,
                    fontStyle = FontStyle.Bold
                };
            }

            if (GUI.Button(_flashlightBtnRect, _flashlightState ? "LIGHT: ON" : "LIGHT: OFF", _btnStyle))
            {
                _pendingFlashlightToggle = true;
            }

            if (_moveFingerId != -1 && _whiteTex != null)
            {
                Vector2 originGui = new Vector2(_moveOrigin.x, Screen.height - _moveOrigin.y);
                Vector2 clamped = Vector2.ClampMagnitude(_moveCurrent - _moveOrigin, JoystickMaxRadius);
                Vector2 thumbGui = new Vector2(_moveOrigin.x + clamped.x, Screen.height - (_moveOrigin.y + clamped.y));

                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.18f);
                GUI.DrawTexture(new Rect(originGui.x - 65f, originGui.y - 65f, 130f, 130f), _whiteTex);
                GUI.color = new Color(1f, 1f, 1f, 0.45f);
                GUI.DrawTexture(new Rect(thumbGui.x - 28f, thumbGui.y - 28f, 56f, 56f), _whiteTex);
                GUI.color = prev;
            }
        }
    }
}
