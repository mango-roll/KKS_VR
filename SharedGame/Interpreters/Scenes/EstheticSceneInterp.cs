#if KKS
using Esthetic;
using KK_VR.Holders;
using Manager;
using UnityEngine;

namespace KK_VR.Interpreters
{
    /// <summary>
    /// Interpreter for the KKS salon/esthetic scene.
    /// The additive "EstheticScene" scene only carries the EstheticScene script.
    /// EstheticManager, EstheticProc, the camera and the UI live in the separate
    /// "EstheticProc" additive scene, which loads after EstheticScene.Awake and is
    /// unloaded again before the result ADV. References are resolved lazily and
    /// must tolerate being absent (not loaded yet or already destroyed).
    /// </summary>
    internal class EstheticSceneInterp : SceneInterpreter
    {
        private EstheticManager _manager;
        private bool _managerLoaded;
        private bool _procUnloaded;
        private readonly bool[] _oldHandKinematic = new bool[2];
        private readonly BoxCollider[] _salonClampColliders = new BoxCollider[2];
        private bool _setHandKinematic;
        private bool _hitBodyFrozen;
        private float _hitBodyUnfreezeAt = -1f;
        private EstheticManager.Pose _frozenPose = EstheticManager.Pose.none;
        private float _lastFeedbackGauge;
        private float _nextRubHapticAt;

        internal EstheticSceneInterp(MonoBehaviour behaviour)
        {
        }

        internal override void OnStart()
        {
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
            // Kinematic controller follow + geometric target clamp: the hand never
            // relies on the physics solver to stay out of the frozen hit body.
            HandHolder.SetKinematic(true);
            for (int i = 0; i < hands.Count && i < 2; i++)
            {
                var hand = hands[i];
                if (hand == null) continue;
                // The hand's physical capsule covers only the wrist (~2.5 cm radius);
                // the visible p_hand mesh extends ~16x6x12 cm from the hand root.
                // Clamp a trigger box matching the visible mesh (mirrored for the
                // right hand) so the rendered hand can't pass through the hit body.
                var probe = hand.gameObject.AddComponent<BoxCollider>();
                probe.isTrigger = true;
                var mirror = i == 0 ? -1f : 1f;
                probe.center = new Vector3(mirror * 0.05f, -0.008f, 0.015f);
                probe.size = new Vector3(0.18f, 0.07f, 0.14f);
                _salonClampColliders[i] = probe;
                hand.SetMoveTargetClamp(EstheticInputHooks.ClampHandTarget, probe);
                hand.EnsureVisualActive();
            }

            base.OnStart();
        }

        internal override void OnDisable()
        {
            RestoreHandPhysics();
            EstheticInputHooks.Reset();
            _manager = null;
            _hitBodyFrozen = false;
            _hitBodyUnfreezeAt = -1f;
        }

        internal override void OnUpdate()
        {
            if (_procUnloaded) return;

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
            }

            UpdateFeedback();
            UpdateHitBodyColliders();
        }

        private void UpdateFeedback()
        {
            var gauge = _manager.EstheticGauge;
            // Light periodic tick while the gauge is actually increasing during oiling.
            if (_manager.EstheticMode == EstheticManager.Mode.oiling
                && _manager.EstheticModeOil == EstheticManager.ModeOil.oiling
                && gauge > _lastFeedbackGauge + 0.01f
                && Time.unscaledTime >= _nextRubHapticAt)
            {
                _nextRubHapticAt = Time.unscaledTime + 0.12f;
                EstheticInputHooks.PulseRubTick();
            }
            _lastFeedbackGauge = gauge;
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
            }
            if (_hitBodyFrozen || pose == EstheticManager.Pose.none) return;
            if (_hitBodyUnfreezeAt >= 0f && Time.unscaledTime < _hitBodyUnfreezeAt) return;
            var female = _manager.Female;
            if (female == null || female.objHitBody == null) return;
            FreezeHitBodyColliders(female);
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

        private static void FreezeHitBodyColliders(ChaControl female)
        {
            var helpers = female.objHitBody.GetComponentsInChildren<SkinnedCollisionHelper>(true);
            foreach (var helper in helpers)
            {
                if (helper == null) continue;
                if (helper.gameObject.activeInHierarchy)
                {
                    helper.UpdateCollisionMesh(true);
                }
                helper.forceUpdate = false;
            }
        }

        /// <summary>
        /// Restores the hand kinematic state changed for the salon. Safe to call more than once.
        /// </summary>
        private void RestoreHandPhysics()
        {
            var hands = HandHolder.GetHands;
            for (int i = 0; i < hands.Count && i < 2; i++)
            {
                var hand = hands[i];
                if (hand == null) continue;
                hand.SetMoveTargetClamp(null);
                var probe = _salonClampColliders[i];
                _salonClampColliders[i] = null;
                if (probe != null)
                {
                    UnityEngine.Object.Destroy(probe);
                }
                var rb = hand.GetComponent<Rigidbody>();
                if (rb == null) continue;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                if (_setHandKinematic)
                {
                    rb.isKinematic = _oldHandKinematic[i];
                }
            }
            _setHandKinematic = false;
        }

        private void OnManagerUnloaded()
        {
            _managerLoaded = false;
            _procUnloaded = true;
            RestoreHandPhysics();
            EstheticInputHooks.Reset();
            _manager = null;
            _hitBodyFrozen = false;
            _hitBodyUnfreezeAt = -1f;
            _frozenPose = EstheticManager.Pose.none;
            _lastFeedbackGauge = 0f;
            _nextRubHapticAt = 0f;
        }
    }
}
#endif
