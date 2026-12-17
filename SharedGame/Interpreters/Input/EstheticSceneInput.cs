#if KKS
using KK_VR.Settings;
using UnityEngine;
using VRGIN.Core;
using static VRGIN.Controls.Controller;

namespace KK_VR.Interpreters
{
    /// <summary>
    /// Controller input for the KKS salon/esthetic scene.
    /// Gameplay input is polled by the game itself and gets bridged from controller
    /// state in a later step. For now this owns the trigger flag (consumed so it
    /// doesn't fall through to GripMove) and touchpad Left/Right yaw rotation of
    /// the VR rig around the head.
    /// </summary>
    internal class EstheticSceneInput : SceneInput
    {
        private float _continuousRotation;

        internal override void OnDisable()
        {
            _pressedButtons[0, 0] = false;
            _pressedButtons[1, 0] = false;
            _continuousRotation = 0f;
            base.OnDisable();
        }

        internal override void HandleInput()
        {
            base.HandleInput();
            if (_continuousRotation != 0f)
            {
                RotateOrigin(_continuousRotation * (Time.deltaTime * 2f));
            }
        }

        internal override bool OnDirectionDown(int index, TrackpadDirection direction)
        {
            switch (direction)
            {
                case TrackpadDirection.Left:
                    Rotation(-GameSettings.RotationAngle.Value);
                    break;
                case TrackpadDirection.Right:
                    Rotation(GameSettings.RotationAngle.Value);
                    break;
                default:
                    return base.OnDirectionDown(index, direction);
            }
            return false;
        }

        internal override void OnDirectionUp(int index, TrackpadDirection direction)
        {
            if (direction == TrackpadDirection.Left || direction == TrackpadDirection.Right)
            {
                _continuousRotation = 0f;
                return;
            }
            base.OnDirectionUp(index, direction);
        }

        protected override bool OnTrigger(int index, bool press)
        {
            _pressedButtons[index, 0] = press;
            return true;
        }

        private void Rotation(float degrees)
        {
            if (GameSettings.ContinuousRotation.Value)
            {
                _continuousRotation = degrees;
            }
            else
            {
                RotateOrigin(degrees);
            }
        }

        private static void RotateOrigin(float degrees)
        {
            var origin = VR.Camera.Origin;
            var head = VR.Camera.Head;
            var headPosition = head.position;
            origin.rotation = Quaternion.Euler(0f, degrees, 0f) * origin.rotation;
            origin.position += headPosition - head.position;
        }
    }
}
#endif
