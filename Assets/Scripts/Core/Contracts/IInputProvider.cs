using UnityEngine;

namespace Backrooms.Core.Contracts
{
    public struct PlayerInputFrame
    {
        public Vector2 MoveAxes;
        public Vector2 LookDelta;
        public bool FlashlightToggled;
        public bool InteractPressed;
        public bool CrouchHeld;
        public bool SprintHeld;
        public bool RadioTransmitHeld;
        public bool DropMarkerPressed;
    }

    public interface IInputProvider
    {
        PlayerInputFrame SampleFrame(float deltaTime);
        void RenderOverlayGui();
    }
}
