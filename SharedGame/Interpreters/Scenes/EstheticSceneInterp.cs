#if KKS
using Esthetic;
using Manager;
using UnityEngine;
using VRGIN.Core;

namespace KK_VR.Interpreters
{
    /// <summary>
    /// Interpreter for the KKS salon/esthetic scene.
    /// The additive "EstheticScene" scene only carries the EstheticScene script.
    /// EstheticManager, EstheticProc, the camera and the UI live in the separate
    /// "EstheticProc" additive scene, which loads after EstheticScene.Awake and is
    /// unloaded again before the result ADV. All of those are resolved lazily and
    /// must tolerate being absent (not loaded yet or already destroyed).
    /// </summary>
    internal class EstheticSceneInterp : SceneInterpreter
    {
        private readonly EstheticScene _scene;
        private EstheticManager _manager;
        private EstheticProc _proc;
        private EstheticCamera _camera;
        private EstheticSpriteCtrl _spriteCtrl;
        private bool _managerLoaded;
        private bool _managerStarted;
        private bool _procUnloaded;

        internal EstheticSceneInterp(MonoBehaviour behaviour)
        {
            _scene = behaviour as EstheticScene;
        }

        internal override void OnStart()
        {
            VRLog.Info("EstheticScene: start (current = {0}, go = {1}, scenes = {2})",
                KoikGameInterp.CurrentScene,
                _scene != null ? _scene.name : "null",
                string.Join(",", Manager.Scene.NowSceneNames));
            base.OnStart();
        }

        internal override void OnDisable()
        {
            VRLog.Info("EstheticScene: end (current = {0})", KoikGameInterp.CurrentScene);
            _manager = null;
            _proc = null;
            _camera = null;
            _spriteCtrl = null;
        }

        internal override void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            VRLog.Info("EstheticScene: scene loaded {0} ({1})", scene.name, mode);
        }

        internal override void OnUpdate()
        {
            if (_procUnloaded) return;

            if (!EstheticManager.IsInstance())
            {
                if (_managerLoaded)
                {
                    _managerLoaded = false;
                    _managerStarted = false;
                    _procUnloaded = true;
                    _manager = null;
                    _proc = null;
                    _camera = null;
                    _spriteCtrl = null;
                    VRLog.Info("EstheticScene: EstheticProc unloaded (result ADV)");
                }
                return;
            }

            if (_manager == null)
            {
                _manager = EstheticManager.Instance;
                _managerLoaded = true;
                VRLog.Info("EstheticScene: EstheticManager ready");
            }

            if (!_managerStarted && EstheticManager.isStart)
            {
                _managerStarted = true;
                VRLog.Info("EstheticScene: EstheticManager.Start completed");
            }

            if (_proc == null)
            {
                _proc = Manager.Scene.GetRootComponent<EstheticProc>("EstheticProc");
                if (_proc != null)
                {
                    VRLog.Info("EstheticScene: EstheticProc ready");
                }
            }

            if (_camera == null)
            {
                _camera = _manager.CamCtrl;
                if (_camera != null)
                {
                    var transform = _camera.transform;
                    VRLog.Info("EstheticScene: camera ready at {0} / {1}", transform.position, transform.eulerAngles);
                }
            }

            if (_spriteCtrl == null)
            {
                _spriteCtrl = _manager.SpriteCtrl;
                if (_spriteCtrl != null)
                {
                    VRLog.Info("EstheticScene: sprite ctrl ready");
                }
            }
        }
    }
}
#endif
