#if KKS
using KK_VR.Settings;
using UnityEngine;
using VRGIN.Core;
using static VRGIN.Controls.Controller;

namespace KK_VR.Interpreters
{
    /// <summary>
    /// Controller input for the KKS salon/esthetic scene.
    /// Trigger state is forwarded to EstheticInputHooks (consumed so it doesn't
    /// fall through to GripMove); touchpad Left/Right rotates the VR rig around
    /// the head.
    /// </summary>
    internal class EstheticSceneInput : SceneInput
    {
        private float _continuousRotation;

        internal override void OnDisable()
        {
            _pressedButtons[0, 0] = false;
            _pressedButtons[1, 0] = false;
            _pressedButtons[0, 2] = false;
            _pressedButtons[1, 2] = false;
            _continuousRotation = 0f;
            EstheticInputHooks.Reset();
            base.OnDisable();
        }

        internal override void HandleInput()
        {
            base.HandleInput();
            EstheticInputHooks.Tick();
            SyncTriggerState();
            if (_continuousRotation != 0f)
            {
                RotateOrigin(_continuousRotation * (Time.deltaTime * 2f));
            }
        }

        private void SyncTriggerState()
        {
            for (int i = 0; i < 2; i++)
            {
                if (_pressedButtons[i, 0] && !EstheticInputHooks.IsTriggerHeld(i))
                {
                    // Release was consumed by the menu laser path, or the hand vanished.
                    _pressedButtons[i, 0] = false;
                }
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
            EstheticInputHooks.OnTrigger(index, press);
            return true;
        }

        protected override bool OnTouchpad(int index, bool press)
        {
            if (press && IsTriggerPress(index))
            {
                // Trigger is pouring/rubbing; don't swap the hand model item.
                _pressedButtons[index, 2] = true;
                return true;
            }
            return base.OnTouchpad(index, press);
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
