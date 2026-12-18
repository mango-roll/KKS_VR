#if KKS
using System;
using Esthetic;
using KK_VR.Holders;
using KK_VR.Settings;
using UnityEngine;
using Valve.VR;
using VRGIN.Controls;
using VRGIN.Core;
using VRGIN.Helpers;

namespace KK_VR.Interpreters
{
    /// <summary>
    /// Bridges VR controller/hand state into the KKS esthetic scene's mouse-based
    /// gameplay.
    ///
    /// The game queries a screen-space mouse cursor (GetOnMouseCollider) and reads
    /// Input.GetMouseButton*/GetAxis("Mouse X"/"Mouse Y") from EstheticProc.
    /// In VR the hand is physical: its capsule overlaps the female's hit body
    /// colliders and the contact itself selects the body sextant (ColliderKind)
    /// and provides the hit point. Trigger clicks/holds are latched from
    /// EstheticSceneInput and hand movement while rubbing supplies synthetic
    /// Mouse X/Y magnitude.
    /// </summary>
    internal static class EstheticInputHooks
    {
        private const float ContactMargin = 0.02f;
        private const int DownEdgeGraceFrames = 1;
        // Reward sound (se_ks_est_02 via selist id 2) is 2.43s. Delay the pulse
        // pattern 1.0s after completion, then count out 3/2/1 pulses at 80 bpm
        // (0.75s spacing: +3 fires at 1.0/1.75/2.50s, just past the clip end).
        private const float RewardStartDelay = 1.0f;
        private const float RewardPulseSpacing = 0.75f;
        private const ushort RewardMicroDuration = 3999;
        private const int HitBodyLayer = 25;
        private const float HandSkin = 0.002f;

        private static readonly bool[] _pressed = new bool[2];
        private static readonly bool[] _hasLastHandPos = new bool[2];
        private static readonly Vector3[] _lastHandPos = new Vector3[2];
        private static readonly CapsuleCollider[] _contactCapsules = new CapsuleCollider[2];
        private static readonly Collider[] _overlapBuffer = new Collider[32];

        private static bool _downPending;
        private static int _downFrame;
        private static float _mouseX;
        private static float _mouseY;
        private static int _lastActiveHand = -1;
        private static readonly IRumbleSession[] _pendingRubTicks = new IRumbleSession[2];
        private static readonly Collider[] _bodyClampBuffer = new Collider[16];
        private static int _rewardPulsesLeft;
        private static float _nextRewardPulseAt;
        private static Controller _rewardController;

        internal static void Reset()
        {
            _rewardPulsesLeft = 0;
            _rewardController = null;
            _nextRewardPulseAt = 0f;
            var hands = HandHolder.GetHands;
            for (int i = 0; i < 2; i++)
            {
                var pending = _pendingRubTicks[i];
                if (pending == null) continue;
                _pendingRubTicks[i] = null;
                if (hands.Count > i && hands[i] != null)
                {
                    var controller = hands[i].Controller;
                    if (controller != null)
                    {
                        controller.StopRumble(pending);
                    }
                }
            }
            _pressed[0] = false;
            _pressed[1] = false;
            _hasLastHandPos[0] = false;
            _hasLastHandPos[1] = false;
            _contactCapsules[0] = null;
            _contactCapsules[1] = null;
            _downPending = false;
            _downFrame = 0;
            _mouseX = 0f;
            _mouseY = 0f;
            _lastActiveHand = -1;
        }

        internal static void OnTrigger(int index, bool press)
        {
            if (index < 0 || index > 1) return;
            _pressed[index] = press;
            if (press)
            {
                _lastActiveHand = index;
                _downPending = true;
                _downFrame = Time.frameCount;
            }
        }

        /// <summary>
        /// Called when the game resolves the rub quality (0 = bingo/+3, 1 = almost/+2, 2 = none/+1).
        /// Schedules 3/2/1 haptic pulses after a short delay so the result is readable
        /// without the UI.
        /// </summary>
        internal static void OnPointResult(int bingo, bool isAddPoint)
        {
            var points = bingo <= 0 ? 3 : bingo == 1 ? 2 : 1;
            var pulses = points;
            var handIndex = _pressed[0] ? 0 : _pressed[1] ? 1 : _lastActiveHand;
            HandHolder hand = null;
            var hasHand = handIndex >= 0 && handIndex < 2 && TryGetHand(handIndex, out hand);
            var controller = hasHand ? hand.Controller : null;
            if (controller != null)
            {
                // Drop any rub tick still queued so it doesn't blur the reward pattern.
                CancelPendingRubTick(handIndex, controller);
            }
            if (!isAddPoint || !GameSettings.EstheticRewardHaptics.Value || !hasHand || controller == null)
            {
                return;
            }
            _rewardController = controller;
            _rewardPulsesLeft = pulses;
            _nextRewardPulseAt = Time.unscaledTime + RewardStartDelay;
        }

        private static void TickRewardPulses()
        {
            if (_rewardPulsesLeft <= 0) return;
            if (_rewardController == null)
            {
                _rewardPulsesLeft = 0;
                return;
            }
            if (Time.unscaledTime < _nextRewardPulseAt) return;
            _rewardPulsesLeft--;
            _nextRewardPulseAt = Time.unscaledTime + RewardPulseSpacing;
            if (VR.Settings.Rumble)
            {
                // Bypass RumbleManager for reward pulses so queued tick sessions
                // can't delay or merge them into one sustained pulse.
                _rewardController.Input.TriggerHapticPulse(RewardMicroDuration);
            }
        }

        /// <summary>
        /// Light periodic tick while rubbing is actually registering (gauge increasing),
        /// so contact/movement feedback exists before the gauge fills.
        /// </summary>
        internal static void PulseRubTick()
        {
            if (!GameSettings.EstheticRubTickHaptics.Value) return;
            var handIndex = _pressed[0] ? 0 : _pressed[1] ? 1 : _lastActiveHand;
            if (handIndex < 0 || handIndex >= 2 || !TryGetHand(handIndex, out var hand)) return;
            var controller = hand.Controller;
            if (controller == null) return;
            CancelPendingRubTick(handIndex, controller);
            var impulse = new RumbleImpulse(1000);
            _pendingRubTicks[handIndex] = impulse;
            controller.StartRumble(impulse);
        }

        private static void CancelPendingRubTick(int handIndex, Controller controller)
        {
            var pending = _pendingRubTicks[handIndex];
            if (pending == null) return;
            _pendingRubTicks[handIndex] = null;
            if (controller != null)
            {
                controller.StopRumble(pending);
            }
        }

        /// <summary>
        /// Clamps the kinematic hand target out of the curved salon hit-body colliders
        /// so the hand slides over the frozen hit body without penetrating it.
        /// </summary>
        internal static Vector3 ClampHandTarget(Collider clampShape, Vector3 targetPos, Quaternion targetRot)
        {
            var clamped = ClampShapeOutOfHitBody(clampShape, targetPos, targetRot);
            return IsFinite(clamped) ? clamped : targetPos;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z)
                && !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
        }

        private static Vector3 ClampShapeOutOfHitBody(Collider clampShape, Vector3 position, Quaternion rotation)
        {
            var scale = clampShape.transform.lossyScale;
            var absScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            Vector3 localCenter;
            float queryRadius;
            if (clampShape is BoxCollider box)
            {
                localCenter = Vector3.Scale(box.center, scale);
                var half = Vector3.Scale(box.size * 0.5f, absScale);
                queryRadius = Mathf.Max(half.magnitude, 0.05f);
            }
            else if (clampShape is CapsuleCollider capsule)
            {
                var maxScale = Mathf.Max(absScale.x, Mathf.Max(absScale.y, absScale.z));
                var radius = capsule.radius * maxScale;
                var height = Mathf.Max(capsule.height * maxScale, radius * 2f);
                var halfHeight = Mathf.Max(0f, height * 0.5f - radius);
                localCenter = Vector3.Scale(capsule.center, scale);
                queryRadius = halfHeight + radius;
            }
            else if (clampShape is SphereCollider sphere)
            {
                var maxScale = Mathf.Max(absScale.x, Mathf.Max(absScale.y, absScale.z));
                localCenter = Vector3.Scale(sphere.center, scale);
                queryRadius = sphere.radius * maxScale;
            }
            else
            {
                localCenter = Vector3.zero;
                queryRadius = 0.1f;
            }
            var hitBodyMask = 1 << HitBodyLayer;
            for (int pass = 0; pass < 4; pass++)
            {
                var center = position + rotation * localCenter;
                var count = Physics.OverlapSphereNonAlloc(center, queryRadius + 0.02f, _bodyClampBuffer, hitBodyMask, QueryTriggerInteraction.Ignore);
                var any = false;
                for (int i = 0; i < count; i++)
                {
                    var other = _bodyClampBuffer[i];
                    if (other == null) continue;
                    var tag = other.tag;
                    if (tag == null || tag.IndexOf("esthetic/", StringComparison.Ordinal) < 0) continue;
                    if (!Physics.ComputePenetration(clampShape, position, rotation, other, other.transform.position, other.transform.rotation, out var direction, out var distance)
                        || distance <= 0f)
                    {
                        continue;
                    }
                    position += direction * (distance + HandSkin);
                    any = true;
                }
                if (!any) break;
            }
            return position;
        }

        /// <summary>
        /// Called every frame from EstheticSceneInput.HandleInput.
        /// </summary>
        internal static void Tick()
        {
            SyncHeldState();
            TickRewardPulses();

            var moved = 0f;
            for (int i = 0; i < 2; i++)
            {
                if (!TryGetHand(i, out var hand))
                {
                    _hasLastHandPos[i] = false;
                    continue;
                }
                var pos = hand.transform.position;
                if (_pressed[i] && _hasLastHandPos[i])
                {
                    moved += (pos - _lastHandPos[i]).magnitude;
                }
                _lastHandPos[i] = pos;
                _hasLastHandPos[i] = true;
            }
            _mouseX = moved * GameSettings.EstheticRubbingScale.Value;
            _mouseY = 0f;
        }

        internal static bool GetMouseButtonDown(int button)
        {
            if (button != 0 || !_downPending) return false;
            var frame = Time.frameCount;
            if (frame > _downFrame + DownEdgeGraceFrames)
            {
                _downPending = false;
                return false;
            }
            _downPending = false;
            return true;
        }

        internal static bool GetMouseButton(int button)
        {
            if (button != 0) return false;
            return _pressed[0] || _pressed[1];
        }

        internal static bool IsTriggerHeld(int index)
        {
            return index >= 0 && index < _pressed.Length && _pressed[index];
        }

        internal static float GetAxis(string axisName)
        {
            if (axisName == "Mouse X") return _mouseX;
            if (axisName == "Mouse Y") return _mouseY;
            return 0f;
        }

        internal static EstheticHandCtrl.HitColliderInfo GetHitColliderInfo()
        {
            bool anyPressed = _pressed[0] || _pressed[1];
            EstheticHandCtrl.HitColliderInfo bestInfo = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < 2; i++)
            {
                if (anyPressed && !_pressed[i]) continue;
                if (!TryGetHand(i, out var hand)) continue;
                if (!TryGetContactHit(i, hand, out var info, out var distance)) continue;
                if (info != null && distance < bestDistance)
                {
                    bestDistance = distance;
                    bestInfo = info;
                }
            }
            return bestInfo ?? new EstheticHandCtrl.HitColliderInfo();
        }

        private static void SyncHeldState()
        {
            for (int i = 0; i < 2; i++)
            {
                if (!_pressed[i]) continue;
                if (!TryGetHand(i, out var hand))
                {
                    _pressed[i] = false;
                    continue;
                }
                var controller = hand.Controller;
                if (controller == null || controller.Input == null) continue;
                if (!controller.Input.GetPress(EVRButtonId.k_EButton_SteamVR_Trigger))
                {
                    _pressed[i] = false;
                }
            }
        }

        private static bool TryGetHand(int index, out HandHolder hand)
        {
            var hands = HandHolder.GetHands;
            if (hands.Count > index && hands[index] != null)
            {
                hand = hands[index];
                return true;
            }
            hand = null;
            return false;
        }

        private static bool TryGetContactHit(int index, HandHolder hand, out EstheticHandCtrl.HitColliderInfo info, out float distance)
        {
            info = null;
            distance = float.MaxValue;

            var transform = hand.transform;
            var capsule = _contactCapsules[index];
            if (capsule == null)
            {
                capsule = hand.GetComponent<CapsuleCollider>();
                _contactCapsules[index] = capsule;
            }

            Vector3 center;
            Vector3 axis;
            float radius;
            float halfHeight;
            if (capsule != null)
            {
                var scale = transform.lossyScale;
                var maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                radius = capsule.radius * maxScale;
                var height = Mathf.Max(capsule.height * maxScale, radius * 2f);
                halfHeight = Mathf.Max(0f, height * 0.5f - radius);
                center = transform.TransformPoint(capsule.center);
                axis = transform.TransformDirection(capsule.direction == 0 ? Vector3.right : capsule.direction == 1 ? Vector3.up : Vector3.forward);
            }
            else
            {
                radius = 0.035f;
                halfHeight = 0f;
                center = transform.position;
                axis = transform.forward;
            }

            var p0 = center - axis * halfHeight;
            var p1 = center + axis * halfHeight;
            var count = Physics.OverlapCapsuleNonAlloc(p0, p1, radius + ContactMargin, _overlapBuffer, ~0, QueryTriggerInteraction.Ignore);

            Collider bestCollider = null;
            float bestLocalDistance = float.MaxValue;
            Vector3 bestSample = default;
            Vector3 bestPoint = default;
            RaycastHit bestHit = default;
            var hasBestHit = false;
            const float InsideEpsilon = 0.001f;

            for (int k = 0; k < count; k++)
            {
                var collider = _overlapBuffer[k];
                if (collider == null) continue;
                var tag = collider.tag;
                if (tag == null || tag.IndexOf("esthetic/", StringComparison.Ordinal) < 0) continue;

                CheckSample(center);
                if (halfHeight > 0f)
                {
                    CheckSample(p0);
                    CheckSample(p1);
                }
                var controller = hand.Controller;
                if (controller != null)
                {
                    CheckSample(controller.transform.position);
                }

                void CheckSample(Vector3 sample)
                {
                    var point = collider.ClosestPoint(sample);
                    var d = Vector3.Distance(point, sample);
                    // Inside/on-surface samples return the sample itself, so ClosestPoint
                    // can't give a surface Hit. Fall back to a ray from outside the bounds.
                    if (d <= InsideEpsilon)
                    {
                        if (TryGetSurfaceHitFromInside(collider, sample, out var insideHit, out var insideDistance)
                            && insideDistance < bestLocalDistance)
                        {
                            bestLocalDistance = insideDistance;
                            bestCollider = collider;
                            bestSample = sample;
                            bestPoint = insideHit.point;
                            bestHit = insideHit;
                            hasBestHit = true;
                        }
                        return;
                    }
                    if (d < bestLocalDistance)
                    {
                        bestLocalDistance = d;
                        bestCollider = collider;
                        bestSample = sample;
                        bestPoint = point;
                        hasBestHit = false;
                    }
                }
            }

            if (bestCollider == null) return false;

            var delta = bestPoint - bestSample;
            var dist = delta.magnitude;
            RaycastHit hit = default;
            var foundHit = false;
            if (hasBestHit)
            {
                hit = bestHit;
                foundHit = true;
            }
            else if (dist > 0.0001f)
            {
                var hits = Physics.RaycastAll(bestSample, delta / dist, dist + 0.05f, ~0, QueryTriggerInteraction.Ignore);
                var nearest = float.MaxValue;
                for (int i = 0; i < hits.Length; i++)
                {
                    if (hits[i].collider == bestCollider && hits[i].distance < nearest)
                    {
                        nearest = hits[i].distance;
                        hit = hits[i];
                        foundHit = true;
                    }
                }
            }
            if (!foundHit)
            {
                var boundsCenter = bestCollider.bounds.center;
                var toBounds = boundsCenter - center;
                if (toBounds.sqrMagnitude > 1e-6f)
                {
                    var hits = Physics.RaycastAll(center, toBounds.normalized, toBounds.magnitude + bestCollider.bounds.extents.magnitude + 0.1f, ~0, QueryTriggerInteraction.Ignore);
                    var nearest = float.MaxValue;
                    for (int i = 0; i < hits.Length; i++)
                    {
                        if (hits[i].collider == bestCollider && hits[i].distance < nearest)
                        {
                            nearest = hits[i].distance;
                            hit = hits[i];
                            foundHit = true;
                        }
                    }
                }
            }
            if (!foundHit && TryGetSurfaceHitFromInside(bestCollider, bestSample, out var retryHit, out _))
            {
                hit = retryHit;
                foundHit = true;
            }
            if (!foundHit) return false;

            info = new EstheticHandCtrl.HitColliderInfo
            {
                kind = KindFromTag(bestCollider.tag),
                hit = hit
            };
            if (info.kind == EstheticHandCtrl.ColliderKind.none) return false;
            distance = bestLocalDistance;
            return true;
        }

        /// <summary>
        /// Builds a surface hit for a sample that is inside or on the collider by casting
        /// toward it from outside the collider's bounds.
        /// </summary>
        private static bool TryGetSurfaceHitFromInside(Collider collider, Vector3 sample, out RaycastHit hit, out float distance)
        {
            hit = default;
            distance = float.MaxValue;
            var bounds = collider.bounds;
            var radius = bounds.extents.magnitude;
            if (radius <= 0.00001f) return false;
            var toSample = sample - bounds.center;
            var direction = toSample.sqrMagnitude > 1e-8f ? toSample.normalized : Vector3.up;
            var origin = bounds.center + direction * (radius + 0.05f);
            var toTarget = sample - origin;
            var length = toTarget.magnitude;
            if (length <= 0.00001f) return false;
            var hits = Physics.RaycastAll(origin, toTarget / length, length + 0.05f, ~0, QueryTriggerInteraction.Ignore);
            var nearest = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider == collider && hits[i].distance < nearest)
                {
                    nearest = hits[i].distance;
                    hit = hits[i];
                }
            }
            if (nearest == float.MaxValue) return false;
            distance = Vector3.Distance(sample, hit.point);
            return true;
        }

        private static EstheticHandCtrl.ColliderKind KindFromTag(string tag)
        {
            switch (tag)
            {
                case "esthetic/mune/F/L": return EstheticHandCtrl.ColliderKind.mune_F_L;
                case "esthetic/mune/F/R": return EstheticHandCtrl.ColliderKind.mune_F_R;
                case "esthetic/hara/F/L": return EstheticHandCtrl.ColliderKind.hara_F_L;
                case "esthetic/hara/F/R": return EstheticHandCtrl.ColliderKind.hara_F_R;
                case "esthetic/haraUnder/F/L": return EstheticHandCtrl.ColliderKind.haraU_F_L;
                case "esthetic/haraUnder/F/R": return EstheticHandCtrl.ColliderKind.haraU_F_R;
                case "esthetic/mune/B/L": return EstheticHandCtrl.ColliderKind.mune_B_L;
                case "esthetic/mune/B/R": return EstheticHandCtrl.ColliderKind.mune_B_R;
                case "esthetic/hara/B/L": return EstheticHandCtrl.ColliderKind.hara_B_L;
                case "esthetic/hara/B/R": return EstheticHandCtrl.ColliderKind.hara_B_R;
                case "esthetic/haraUnder/B/L": return EstheticHandCtrl.ColliderKind.haraU_B_L;
                case "esthetic/haraUnder/B/R": return EstheticHandCtrl.ColliderKind.haraU_B_R;
                default: return EstheticHandCtrl.ColliderKind.none;
            }
        }
    }
}
#endif
