#if KKS
using Esthetic;
using KK_VR.Holders;
using Manager;
using System.Collections.Generic;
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
        // Hand colliders sit on layer 10 (Chara); the low hit body colliders use layer 25.
        private const int HandLayer = 10;
        private const int HitBodyLayer = 25;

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
        private EstheticManager.End _lastEndKind = EstheticManager.End.none;
        private bool _warnedManagerStart;
        private bool _warnedProc;
        private bool _warnedCamera;
        private bool _warnedSpriteCtrl;
        private bool _warnedCameraHitBody;
        private bool _resultAdvActive;
        private GameObject _cameraHitBody;
        private bool _restoreLayerIgnore;
        private readonly CollisionDetectionMode[] _oldHandCollisionModes = new CollisionDetectionMode[2];
        private readonly bool[] _oldHandKinematic = new bool[2];
        private bool _setHandContinuous;
        private bool _setHandKinematic;
        private readonly List<Collider> _ignoredHandColliders = new();
        private readonly List<Collider> _ignoredCameraColliders = new();
        private readonly CapsuleCollider[] _handFrictionColliders = new CapsuleCollider[2];
        private readonly PhysicMaterial[] _oldHandMaterials = new PhysicMaterial[2];
        private PhysicMaterial _salonHandMaterial;
        private bool _hitBodyFrozen;
        private bool _warnedHitBody;
        private float _hitBodyUnfreezeAt = -1f;
        private EstheticManager.Pose _frozenPose = EstheticManager.Pose.none;
        private float _lastFeedbackGauge;
        private float _nextRubHapticAt;

        private bool _stateLogged;
        private EstheticManager.ModeOil _lastModeOil;
        private EstheticHandCtrl.ColliderKind _lastTouchKind;
        private EstheticManager.Pose _lastPose;
        private EstheticManager.Pose _lastPoseChange;
        private bool _lastIsTouch;
        private bool _lastIsAddPoint;
        private int _lastGaugeBucket = -1;
        private bool _wasOiling;
        private float _oilingStartedAt;
        private bool _loggedHandStateAfterStart;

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

            var hands = HandHolder.GetHands;
            for (int i = 0; i < hands.Count && i < 2; i++)
            {
                var hand = hands[i];
                if (hand == null) continue;
                var rb = hand.GetComponent<Rigidbody>();
                if (rb == null) continue;
                _oldHandKinematic[i] = rb.isKinematic;
                _setHandKinematic = true;
            }
            // Physical touch: hands must be dynamic bodies so they collide with the salon body.
            HandHolder.SetKinematic(false);
            HandHolder.VelocityMove = true;
            HandHolder.ClampVelocityTarget = EstheticInputHooks.ClampHandVelocityTarget;
            _salonHandMaterial = new PhysicMaterial("SalonHand")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                bounciness = 0f,
                frictionCombine = PhysicMaterialCombine.Minimum,
                bounceCombine = PhysicMaterialCombine.Minimum
            };
            var layerIgnored = Physics.GetIgnoreLayerCollision(HandLayer, HitBodyLayer);
            if (layerIgnored)
            {
                Physics.IgnoreLayerCollision(HandLayer, HitBodyLayer, false);
                _restoreLayerIgnore = true;
            }
            VRLog.Info("EstheticScene: hands dynamic velocity-move, hand/hitbody layer collision ignored was {0}, now {1}",
                layerIgnored, Physics.GetIgnoreLayerCollision(HandLayer, HitBodyLayer));

            for (int i = 0; i < hands.Count && i < 2; i++)
            {
                var hand = hands[i];
                if (hand == null) continue;
                var rb = hand.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    _oldHandCollisionModes[i] = rb.collisionDetectionMode;
                    rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    _setHandContinuous = true;
                    var colliders = hand.GetComponentsInChildren<Collider>(true);
                    int enabled = 0, triggers = 0;
                    foreach (var c in colliders)
                    {
                        if (c.enabled) enabled++;
                        if (c.isTrigger) triggers++;
                    }
                    VRLog.Info("EstheticScene: hand {0} rb.isKinematic = {1}, detection = {2} (was {3}), layer = {4}, colliders = {5} (enabled = {6}, triggers = {7})",
                        i, rb.isKinematic, rb.collisionDetectionMode, _oldHandCollisionModes[i], hand.gameObject.layer,
                        colliders.Length, enabled, triggers);
                    foreach (var capsule in hand.GetComponents<CapsuleCollider>())
                    {
                        if (capsule.isTrigger) continue;
                        _handFrictionColliders[i] = capsule;
                        _oldHandMaterials[i] = capsule.material;
                        capsule.material = _salonHandMaterial;
                        break;
                    }
                }
                else
                {
                    VRLog.Warn("EstheticScene: hand {0} has no Rigidbody", i);
                }
            }
            for (int i = 0; i < hands.Count && i < 2; i++)
            {
                var hand = hands[i];
                if (hand != null && hand.EnsureVisualActive())
                {
                    VRLog.Warn("EstheticScene: hand {0} visual root was inactive, reactivated", i);
                }
            }
            LogHandState("start");

            base.OnStart();
        }

        internal override void OnDisable()
        {
            VRLog.Info("EstheticScene: end (current = {0}, procUnloaded = {1}, resultAdvActive = {2}, scenes = {3})",
                KoikGameInterp.CurrentScene, _procUnloaded, _resultAdvActive,
                string.Join(",", Manager.Scene.NowSceneNames));
            LogHandState("end");
            RestoreHandPhysics();
            EstheticInputHooks.Reset();
            _manager = null;
            _proc = null;
            _camera = null;
            _spriteCtrl = null;
            _cameraHitBody = null;
            _hitBodyFrozen = false;
            _hitBodyUnfreezeAt = -1f;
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
                if (EstheticManager.isStart)
                {
                    _managerStarted = true;
                    VRLog.Info(_sawManagerNotStarted
                        ? "EstheticScene: EstheticManager.Start completed"
                        : "EstheticScene: EstheticManager.Start completed (already started)");
                }
                else
                {
                    _sawManagerNotStarted = true;
                    if (Time.unscaledTime - _managerReadyAt > ExpectedWait)
                    {
                        WarnOnce(ref _warnedManagerStart,
                            "EstheticScene: EstheticManager.Start not observed, isStart = {0} ({1:F1}s after manager ready, scenes = {2})",
                            EstheticManager.isStart, Time.unscaledTime - _managerReadyAt,
                            string.Join(",", Manager.Scene.NowSceneNames));
                    }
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

            var camHitBody = _manager.ObjCameraHitBody;
            if (camHitBody != _cameraHitBody)
            {
                if (_cameraHitBody != null && camHitBody == null)
                {
                    VRLog.Warn("EstheticScene: ObjCameraHitBody disappeared while manager alive (was {0})", _cameraHitBody.name);
                }
                _cameraHitBody = camHitBody;
                if (camHitBody != null)
                {
                    IgnoreHandCollisions(camHitBody);
                }
            }
            else if (_cameraHitBody == null && _manager.EndKind == EstheticManager.End.none
                && Time.unscaledTime - _managerReadyAt > ExpectedWait)
            {
                WarnOnce(ref _warnedCameraHitBody,
                    "EstheticScene: EstheticManager.ObjCameraHitBody still null ({0:F1}s after manager ready, isStart = {1})",
                    Time.unscaledTime - _managerReadyAt, EstheticManager.isStart);
            }

            LogGameplayState();
            UpdateHitBodyColliders();
            if (!_loggedHandStateAfterStart && _hitBodyFrozen && Time.unscaledTime - _managerReadyAt > 2f)
            {
                _loggedHandStateAfterStart = true;
                LogHandState("running");
            }
        }

        private void LogHandState(string phase)
        {
            var hands = HandHolder.GetHands;
            for (int i = 0; i < hands.Count && i < 2; i++)
            {
                var hand = hands[i];
                if (hand == null)
                {
                    VRLog.Warn("EstheticScene: hand {0} {1}: null", i, phase);
                    continue;
                }
                var rb = hand.GetComponent<Rigidbody>();
                var visualRoot = hand.ActiveVisualRoot;
                var renderers = visualRoot != null ? visualRoot.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                int enabled = 0, active = 0;
                Renderer sample = null;
                foreach (var r in renderers)
                {
                    if (r == null) continue;
                    if (r.enabled) enabled++;
                    if (r.gameObject.activeInHierarchy)
                    {
                        active++;
                        if (sample == null && r.enabled) sample = r;
                    }
                }
                VRLog.Info("EstheticScene: hand {0} {1}: pos = {2}, rot = {3}, rbPos = {4}, velocity = {5}, visual = {6} (active = {7}), renderers = {8} (enabled = {9}, active = {10}), renderPos = {11}",
                    i, phase, hand.transform.position, hand.transform.eulerAngles,
                    rb != null ? rb.position.ToString() : "null",
                    rb != null ? rb.velocity.ToString() : "null",
                    visualRoot != null ? visualRoot.name : "null",
                    visualRoot != null && visualRoot.gameObject.activeInHierarchy,
                    renderers.Length, enabled, active,
                    sample != null ? sample.bounds.center.ToString() : "none");
            }
        }

        private void UpdateHitBodyColliders()
        {
            var pose = _manager.NowPose;
            if (pose != _frozenPose)
            {
                _frozenPose = pose;
                _hitBodyFrozen = false;
                _hitBodyUnfreezeAt = Time.unscaledTime + 0.8f;
                SetHitBodyForceUpdate(true);
                if (pose != EstheticManager.Pose.none)
                {
                    VRLog.Info("EstheticScene: pose changed to {0}, refreshing hit body colliders before freezing", pose);
                }
            }
            if (_hitBodyFrozen || pose == EstheticManager.Pose.none) return;
            if (_hitBodyUnfreezeAt >= 0f && Time.unscaledTime < _hitBodyUnfreezeAt) return;
            var female = _manager.Female;
            if (female == null || female.objHitBody == null) return;
            FreezeHitBodyColliders();
            _hitBodyFrozen = true;
            _hitBodyUnfreezeAt = -1f;
        }

        private void SetHitBodyForceUpdate(bool state)
        {
            var female = _manager.Female;
            if (female == null || female.objHitBody == null) return;
            var helpers = female.objHitBody.GetComponentsInChildren<SkinnedCollisionHelper>(true);
            foreach (var helper in helpers)
            {
                if (helper != null) helper.forceUpdate = state;
            }
        }

        private void FreezeHitBodyColliders()
        {
            var female = _manager.Female;
            if (female == null || female.objHitBody == null)
            {
                WarnOnce(ref _warnedHitBody, "EstheticScene: Female/objHitBody unavailable, cannot freeze hit colliders (female = {0})", female != null);
                return;
            }
            var helpers = female.objHitBody.GetComponentsInChildren<SkinnedCollisionHelper>(true);
            var activeHelpers = 0;
            foreach (var helper in helpers)
            {
                if (helper == null) continue;
                if (helper.gameObject.activeInHierarchy)
                {
                    helper.UpdateCollisionMesh(true);
                    activeHelpers++;
                }
                helper.forceUpdate = false;
            }
            var colliders = female.objHitBody.GetComponentsInChildren<MeshCollider>(true);
            int enabled = 0, triggers = 0, convex = 0;
            var layer = colliders.Length > 0 ? colliders[0].gameObject.layer : -1;
            var layerMixed = false;
            foreach (var c in colliders)
            {
                if (c == null) continue;
                if (c.gameObject.layer != layer) layerMixed = true;
                if (!c.gameObject.activeInHierarchy || !c.enabled) continue;
                enabled++;
                if (c.isTrigger) triggers++;
                if (c.convex) convex++;
            }
            VRLog.Info("EstheticScene: froze hit body colliders (helpers = {0}, active updated = {1}, colliders = {2}, enabled active = {3}, convex = {4}, triggers = {5}, layer = {6}{7}, layerIgnoreNow = {8})",
                helpers.Length, activeHelpers, colliders.Length, enabled, convex, triggers, layer, layerMixed ? " mixed" : "",
                Physics.GetIgnoreLayerCollision(HandLayer, HitBodyLayer));
        }

        private void IgnoreHandCollisions(GameObject camHitBody)
        {
            RevertIgnoredCollisions();
            var camColliders = camHitBody.GetComponentsInChildren<Collider>(true);
            var hands = HandHolder.GetHands;
            var pairs = 0;
            foreach (var hand in hands)
            {
                if (hand == null) continue;
                var handColliders = hand.GetComponentsInChildren<Collider>(true);
                foreach (var handCollider in handColliders)
                {
                    foreach (var camCollider in camColliders)
                    {
                        Physics.IgnoreCollision(handCollider, camCollider, true);
                        _ignoredHandColliders.Add(handCollider);
                        _ignoredCameraColliders.Add(camCollider);
                        pairs++;
                    }
                }
            }
            VRLog.Info("EstheticScene: hands ignore camera hit body {0} ({1} pairs, hands = {2}, camColliders = {3})",
                camHitBody.name, pairs, hands.Count, camColliders.Length);
            if (camColliders.Length == 0)
            {
                VRLog.Warn("EstheticScene: camera hit body {0} has no colliders", camHitBody.name);
            }
        }

        private void RevertIgnoredCollisions()
        {
            for (int i = 0; i < _ignoredHandColliders.Count; i++)
            {
                var handCollider = _ignoredHandColliders[i];
                var camCollider = _ignoredCameraColliders[i];
                if (handCollider != null && camCollider != null)
                {
                    Physics.IgnoreCollision(handCollider, camCollider, false);
                }
            }
            _ignoredHandColliders.Clear();
            _ignoredCameraColliders.Clear();
        }

        /// <summary>
        /// Restores the hand physics state changed for the salon. Safe to call more than once.
        /// </summary>
        private void RestoreHandPhysics()
        {
            RevertIgnoredCollisions();
            if (_restoreLayerIgnore)
            {
                Physics.IgnoreLayerCollision(HandLayer, HitBodyLayer, true);
                _restoreLayerIgnore = false;
            }
            var hands = HandHolder.GetHands;
            for (int i = 0; i < hands.Count && i < 2; i++)
            {
                var hand = hands[i];
                if (hand == null) continue;
                var rb = hand.GetComponent<Rigidbody>();
                if (rb == null) continue;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                if (_setHandContinuous)
                {
                    rb.collisionDetectionMode = _oldHandCollisionModes[i];
                }
                if (_setHandKinematic)
                {
                    rb.isKinematic = _oldHandKinematic[i];
                }
            }
            _setHandContinuous = false;
            _setHandKinematic = false;
            HandHolder.VelocityMove = false;
            HandHolder.ClampVelocityTarget = null;
            for (int i = 0; i < 2; i++)
            {
                if (_handFrictionColliders[i] != null)
                {
                    _handFrictionColliders[i].material = _oldHandMaterials[i];
                    _handFrictionColliders[i] = null;
                    _oldHandMaterials[i] = null;
                }
            }
            if (_salonHandMaterial != null)
            {
                UnityEngine.Object.Destroy(_salonHandMaterial);
                _salonHandMaterial = null;
            }
        }

        private void LogGameplayState()
        {
            var mode = _manager.EstheticMode;
            var modeOil = _manager.EstheticModeOil;
            var touchKind = _manager.TouchKind;
            var pose = _manager.NowPose;
            var poseChange = _manager.PoseChange;
            var isTouch = _manager.IsTouch;
            var isAddPoint = _manager.IsAddPoint;
            var endKind = _manager.EndKind;
            var gauge = _manager.EstheticGauge;
            var oiling = mode == EstheticManager.Mode.oiling && modeOil == EstheticManager.ModeOil.oiling;

            if (!_stateLogged || mode != _lastMode || modeOil != _lastModeOil || touchKind != _lastTouchKind
                || pose != _lastPose || poseChange != _lastPoseChange || isTouch != _lastIsTouch
                || isAddPoint != _lastIsAddPoint || endKind != _lastEndKind)
            {
                if (oiling && !_wasOiling)
                {
                    _oilingStartedAt = Time.unscaledTime;
                }
                var remainings = _manager.OilRemainings;
                string front = "?";
                string back = "?";
                if (remainings != null && remainings.Length > 0)
                {
                    front = $"{remainings[0].RemainingCount()}/{remainings[0].max}";
                }
                if (remainings != null && remainings.Length > 1)
                {
                    back = $"{remainings[1].RemainingCount()}/{remainings[1].max}";
                }
                VRLog.Info("EstheticScene: state ({0}): mode = {1}, modeOil = {2}, touch = {3}, pose = {4}, gauge = {5:F1}, isTouch = {6}, isAddPoint = {7}, poseChange = {8}, end = {9}, oil front/back = {10}/{11}",
                    _stateLogged ? "change" : "initial", mode, modeOil, touchKind, pose, gauge,
                    isTouch, isAddPoint, poseChange, endKind, front, back);
                _stateLogged = true;
                _lastMode = mode;
                _lastModeOil = modeOil;
                _lastTouchKind = touchKind;
                _lastPose = pose;
                _lastPoseChange = poseChange;
                _lastIsTouch = isTouch;
                _lastIsAddPoint = isAddPoint;
                _lastEndKind = endKind;
                _lastGaugeBucket = Mathf.Clamp((int)(gauge / 25f), 0, 4);
            }
            _wasOiling = oiling;
            _lastMode = mode;
            _lastEndKind = endKind;

            var gaugeBucket = Mathf.Clamp((int)(gauge / 25f), 0, 4);
            if (gaugeBucket != _lastGaugeBucket)
            {
                _lastGaugeBucket = gaugeBucket;
                VRLog.Info("EstheticScene: gauge bucket {0} at {1:F1} ({2:F1}s after oiling start, touch = {3}, isHalfPointOver = {4})",
                    gaugeBucket * 25, gauge, Time.unscaledTime - _oilingStartedAt, touchKind, _manager.IsHalfPointOver);
            }

            // Light periodic tick while the gauge is actually increasing during oiling.
            if (mode == EstheticManager.Mode.oiling && modeOil == EstheticManager.ModeOil.oiling && gauge > _lastFeedbackGauge + 0.01f)
            {
                if (Time.unscaledTime >= _nextRubHapticAt)
                {
                    _nextRubHapticAt = Time.unscaledTime + 0.12f;
                    EstheticInputHooks.PulseRubTick();
                }
            }
            _lastFeedbackGauge = gauge;
        }

        private void OnManagerUnloaded()
        {
            _managerLoaded = false;
            _procUnloaded = true;
            _unloadedAt = Time.unscaledTime;
            RestoreHandPhysics();
            EstheticInputHooks.Reset();
            _manager = null;
            _proc = null;
            _camera = null;
            _spriteCtrl = null;
            _cameraHitBody = null;
            _hitBodyFrozen = false;
            _hitBodyUnfreezeAt = -1f;
            _warnedHitBody = false;
            _lastFeedbackGauge = 0f;
            _nextRubHapticAt = 0f;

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
