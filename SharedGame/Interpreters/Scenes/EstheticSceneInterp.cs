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
    ///
    /// Research build: unexpected states are logged once and execution continues,
    /// so a single headset run tells us where reality differs from the recon model.
    /// </summary>
    internal class EstheticSceneInterp : SceneInterpreter
    {
        private const float ExpectedWait = 5f;

        private readonly EstheticScene _scene;
        private EstheticManager _manager;
        private EstheticProc _proc;
        private EstheticCamera _camera;
        private EstheticSpriteCtrl _spriteCtrl;
        private bool _managerLoaded;
        private bool _sawManagerNotStarted;
        private bool _managerStarted;
        private bool _procUnloaded;
        private float _managerReadyAt;
        private float _unloadedAt;
        private EstheticManager.Mode _lastMode;
        private EstheticManager.End _lastEndKind;
        private bool _warnedManagerStart;
        private bool _warnedProc;
        private bool _warnedCamera;
        private bool _warnedSpriteCtrl;
        private bool _resultAdvActive;

        internal EstheticSceneInterp(MonoBehaviour behaviour)
        {
            _scene = behaviour as EstheticScene;
            if (_scene == null)
            {
                VRLog.Warn("EstheticScene: created with behaviour {0} (expected EstheticScene)",
                    behaviour != null ? behaviour.GetType().FullName : "null");
            }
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
            VRLog.Info("EstheticScene: end (current = {0}, procUnloaded = {1}, resultAdvActive = {2}, scenes = {3})",
                KoikGameInterp.CurrentScene, _procUnloaded, _resultAdvActive,
                string.Join(",", Manager.Scene.NowSceneNames));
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
            if (_procUnloaded)
            {
                TrackResultAdv();
                return;
            }

            if (!EstheticManager.IsInstance())
            {
                if (_managerLoaded)
                {
                    OnManagerUnloaded();
                }
                return;
            }

            if (_manager == null)
            {
                _manager = EstheticManager.Instance;
                _managerLoaded = true;
                _managerReadyAt = Time.unscaledTime;
                VRLog.Info("EstheticScene: EstheticManager ready (isStart = {0})", EstheticManager.isStart);
            }

            if (!_managerStarted)
            {
                if (!EstheticManager.isStart)
                {
                    _sawManagerNotStarted = true;
                }
                else if (_sawManagerNotStarted)
                {
                    _managerStarted = true;
                    VRLog.Info("EstheticScene: EstheticManager.Start completed");
                }
                else if (Time.unscaledTime - _managerReadyAt > ExpectedWait)
                {
                    WarnOnce(ref _warnedManagerStart,
                        "EstheticScene: EstheticManager.Start not observed, isStart = {0} ({1:F1}s after manager ready, scenes = {2})",
                        EstheticManager.isStart, Time.unscaledTime - _managerReadyAt,
                        string.Join(",", Manager.Scene.NowSceneNames));
                }
            }

            if (_proc == null)
            {
                _proc = Manager.Scene.GetRootComponent<EstheticProc>("EstheticProc");
                if (_proc != null)
                {
                    VRLog.Info("EstheticScene: EstheticProc ready");
                }
                else if (Time.unscaledTime - _managerReadyAt > ExpectedWait)
                {
                    WarnOnce(ref _warnedProc,
                        "EstheticScene: EstheticProc component not resolved ({0:F1}s after manager ready, sceneLoaded = {1}, scenes = {2})",
                        Time.unscaledTime - _managerReadyAt, Manager.Scene.GetScene("EstheticProc").isLoaded,
                        string.Join(",", Manager.Scene.NowSceneNames));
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
                else if (Time.unscaledTime - _managerReadyAt > ExpectedWait)
                {
                    WarnOnce(ref _warnedCamera,
                        "EstheticScene: EstheticManager.CamCtrl still null ({0:F1}s after manager ready, isStart = {1})",
                        Time.unscaledTime - _managerReadyAt, EstheticManager.isStart);
                }
            }

            if (_spriteCtrl == null)
            {
                _spriteCtrl = _manager.SpriteCtrl;
                if (_spriteCtrl != null)
                {
                    VRLog.Info("EstheticScene: sprite ctrl ready");
                }
                else if (Time.unscaledTime - _managerReadyAt > ExpectedWait)
                {
                    WarnOnce(ref _warnedSpriteCtrl,
                        "EstheticScene: EstheticManager.SpriteCtrl still null ({0:F1}s after manager ready, isStart = {1})",
                        Time.unscaledTime - _managerReadyAt, EstheticManager.isStart);
                }
            }

            _lastMode = _manager.EstheticMode;
            _lastEndKind = _manager.EndKind;
        }

        private void OnManagerUnloaded()
        {
            _managerLoaded = false;
            _procUnloaded = true;
            _unloadedAt = Time.unscaledTime;
            _manager = null;
            _proc = null;
            _camera = null;
            _spriteCtrl = null;

            var procSceneLoaded = Manager.Scene.GetScene("EstheticProc").isLoaded;
            var current = KoikGameInterp.CurrentScene;
            var scenes = string.Join(",", Manager.Scene.NowSceneNames);
            if (procSceneLoaded || current != KoikGameInterp.SceneType.EstheticScene || _lastEndKind != EstheticManager.End.end)
            {
                VRLog.Warn("EstheticScene: EstheticManager vanished unexpectedly (procSceneLoaded = {0}, current = {1}, scenes = {2}, lastMode = {3}, lastEndKind = {4})",
                    procSceneLoaded, current, scenes, _lastMode, _lastEndKind);
            }
            else
            {
                VRLog.Info("EstheticScene: EstheticProc unloaded (result ADV)");
            }
        }

        private void TrackResultAdv()
        {
            var advActive = ActionScene.instance != null
                && ActionScene.instance.AdvScene != null
                && ActionScene.instance.AdvScene.isActiveAndEnabled;
            if (advActive == _resultAdvActive) return;
            _resultAdvActive = advActive;
            VRLog.Info("EstheticScene: result ADV {0} ({1:F1}s after EstheticProc unload, current = {2}, scenes = {3})",
                advActive ? "active" : "inactive",
                Time.unscaledTime - _unloadedAt,
                KoikGameInterp.CurrentScene,
                string.Join(",", Manager.Scene.NowSceneNames));
        }

        private static void WarnOnce(ref bool warned, string message, params object[] args)
        {
            if (warned) return;
            warned = true;
            VRLog.Warn(message, args);
        }
    }
}
#endif
