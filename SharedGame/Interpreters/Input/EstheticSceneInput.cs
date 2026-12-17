#if KKS
namespace KK_VR.Interpreters
{
    /// <summary>
    /// Controller input for the KKS salon/esthetic scene.
    /// Gameplay input is polled by the game itself and gets bridged from controller
    /// state in a later step; for now this only tracks trigger presses and consumes
    /// them so they don't fall through to GripMove.
    /// </summary>
    internal class EstheticSceneInput : SceneInput
    {
        internal override void OnDisable()
        {
            _pressedButtons[0, 0] = false;
            _pressedButtons[1, 0] = false;
            base.OnDisable();
        }

        protected override bool OnTrigger(int index, bool press)
        {
            _pressedButtons[index, 0] = press;
            return true;
        }
    }
}
#endif
