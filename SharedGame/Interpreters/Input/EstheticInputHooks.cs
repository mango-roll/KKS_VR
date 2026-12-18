#if KKS
using System;
using Esthetic;
using KK_VR.Holders;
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
    /// In VR the hand is physical: it collides with the female's hit body colliders
    /// and the contact itself selects the body sextant (ColliderKind) and provides
    /// the hit point. Trigger clicks/holds are latched from EstheticSceneInput and
    /// hand movement while rubbing supplies synthetic Mouse X/Y magnitude.
    ///
    /// Research build: unexpected states are logged once and execution continues.
    /// </summary>
    internal static class EstheticInputHooks
    {
        // Gauge needs 100 points at 0.1 per movement-magnitude unit => 1000 units.
        // 100 units per metre of hand travel ~= 4s of normal rubbing (tuned from
        // the first step 4 headset run where 400 filled in ~1s).
        private const float RubbingScale = 100f;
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
        private static readonly bool[] _warnedHand = new bool[2];
        private static readonly bool[] _hasLastHandPos = new bool[2];
        private static readonly Vector3[] _lastHandPos = new Vector3[2];
        private static readonly CapsuleCollider[] _contactCapsules = new CapsuleCollider[2];
        private static readonly Collider[] _overlapBuffer = new Collider[32];

        private static bool _downPending;
        private static int _downFrame;
        private static float _mouseX;
        private static float _mouseY;
        private static int _lastActiveHand = -1;
        private static bool _warnedHitBuild;
        private static bool _warnedOverflow;
        private static bool _warnedPointRumble;
        private static readonly IRumbleSession[] _pendingRubTicks = new IRumbleSession[2];
        private static readonly Collider[] _bodyClampBuffer = new Collider[16];
        private static int _rewardPulsesLeft;
        private static float _nextRewardPulseAt;
        private static Controller _rewardController;
        private static int _rewardHandIndex = -1;
        private static readonly bool[] _loggedTargetClamp = new bool[2];
        private static readonly float[] _nextTargetClampLog = new float[2];
        private static readonly bool[] _loggedNonSalonOverlap = new bool[2];
        private static bool _warnedClampNonFinite;

        internal static void Reset()
        {
            _rewardPulsesLeft = 0;
            _rewardController = null;
            _rewardHandIndex = -1;
            _nextRewardPulseAt = 0f;
            _loggedTargetClamp[0] = false;
            _loggedTargetClamp[1] = false;
            _nextTargetClampLog[0] = 0f;
            _nextTargetClampLog[1] = 0f;
            _loggedNonSalonOverlap[0] = false;
            _loggedNonSalonOverlap[1] = false;
            _warnedClampNonFinite = false;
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
            _warnedHand[0] = false;
            _warnedHand[1] = false;
            _hasLastHandPos[0] = false;
            _hasLastHandPos[1] = false;
            _contactCapsules[0] = null;
            _contactCapsules[1] = null;
            _downPending = false;
            _downFrame = 0;
            _mouseX = 0f;
            _mouseY = 0f;
            _lastActiveHand = -1;
            _warnedHitBuild = false;
            _warnedOverflow = false;
            _warnedPointRumble = false;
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
            if (!isAddPoint)
            {
                VRLog.Info("EstheticInputHooks: point result bingo = {0} ignored (no points awarded, 0 haptic pulses)", bingo);
                return;
            }
            if (!hasHand)
            {
                VRLog.Warn("EstheticInputHooks: point result bingo = {0} (+{1}) but no hand for rumble", bingo, points);
                return;
            }
            if (controller == null)
            {
                if (!_warnedPointRumble)
                {
                    _warnedPointRumble = true;
                    VRLog.Warn("EstheticInputHooks: no controller on hand {0} for point rumble", handIndex);
                }
                return;
            }
            _rewardController = controller;
            _rewardPulsesLeft = pulses;
            _rewardHandIndex = handIndex;
            _nextRewardPulseAt = Time.unscaledTime + RewardStartDelay;
            VRLog.Info("EstheticInputHooks: point result bingo = {0} -> +{1} points ({2} haptic pulses on hand {3} after {4:F2}s delay)",
                bingo, points, pulses, handIndex, RewardStartDelay);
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
                VRLog.Info("EstheticInputHooks: reward pulse fired on hand {0} ({1} remaining)", _rewardHandIndex, _rewardPulsesLeft);
            }
        }

        /// <summary>
        /// Light periodic tick while rubbing is actually registering (gauge increasing),
        /// so contact/movement feedback exists before the gauge fills.
        /// </summary>
        internal static void PulseRubTick()
        {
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
        /// Keeps the velocity-driven hand out of the curved hit-body colliders.
        /// First rescues a hand that is already deeply embedded (pose change/reaction)
        /// and then projects the controller target out of the hit body so the
        /// velocity command stops pinning the capsule inside a collider.
        /// </summary>
        internal static Vector3 ClampHandVelocityTarget(Rigidbody body, CapsuleCollider handCapsule, Vector3 targetPos, Quaternion targetRot)
        {
            var handIndex = body.name == "handL" ? 0 : 1;
            if (!_loggedNonSalonOverlap[handIndex])
            {
                _loggedNonSalonOverlap[handIndex] = true;
                LogNonSalonHitBodyOverlaps(body.name, "body", handCapsule, body.position, body.rotation);
                LogNonSalonHitBodyOverlaps(body.name, "target", handCapsule, targetPos, targetRot);
            }
            var bodyPos = body.position;
            var bodyRot = body.rotation;
            if (DepenetrateHand(handCapsule, ref bodyPos, bodyRot, 0.004f, out var rescueCollider, out var rescueShift))
            {
                if (!IsFinite(bodyPos))
                {
                    WarnClampNonFinite(body.name, "rescue", bodyPos);
                    return targetPos;
                }
                VRLog.Warn("EstheticInputHooks: hand {0} rescued from {1} (tag = {2}) by {3:F3}m: body {4} -> {5}",
                    body.name, rescueCollider != null ? rescueCollider.name : "null",
                    rescueCollider != null ? rescueCollider.tag : "null", rescueShift, body.position, bodyPos);
                body.position = bodyPos;
            }
            var clamped = targetPos;
            if (DepenetrateHand(handCapsule, ref clamped, targetRot, 0f, out var clampCollider, out var clampShift))
            {
                if (!IsFinite(clamped))
                {
                    WarnClampNonFinite(body.name, "target", clamped);
                    return targetPos;
                }
                LogTargetClamp(body, targetPos, clamped, clampCollider, clampShift);
            }
            return clamped;
        }

        private static void LogTargetClamp(Rigidbody body, Vector3 from, Vector3 to, Collider collider, float shift)
        {
            var handIndex = body.name == "handL" ? 0 : 1;
            var now = Time.unscaledTime;
            if (_loggedTargetClamp[handIndex] && now < _nextTargetClampLog[handIndex])
            {
                return;
            }
            _loggedTargetClamp[handIndex] = true;
            var total = (to - from).magnitude;
            _nextTargetClampLog[handIndex] = now + (total > 0.25f ? 0.5f : 5f);
            var message = "EstheticInputHooks: hand {0} target clamped by {1:F3}m against {2} (tag = {3}, penetration = {4:F3}m): {5} -> {6}";
            var args = new object[]
            {
                body.name, total, collider != null ? collider.name : "null",
                collider != null ? collider.tag : "null", shift, from, to
            };
            if (total > 0.25f)
            {
                VRLog.Warn(message, args);
            }
            else
            {
                VRLog.Info(message, args);
            }
        }

        private static void WarnClampNonFinite(string handName, string phase, Vector3 value)
        {
            if (_warnedClampNonFinite) return;
            _warnedClampNonFinite = true;
            VRLog.Warn("EstheticInputHooks: hand {0} {1} clamp produced non-finite vector {2}, ignoring clamp", handName, phase, value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z)
                && !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
        }

        /// <summary>
        /// One-shot diagnostic: reports layer-25 colliders overlapping the hand that
        /// don't carry the salon esthetic/ tag, with their penetration depth. Confirms
        /// whether the pre-filter clamp would have pushed the hand here.
        /// </summary>
        private static void LogNonSalonHitBodyOverlaps(string handName, string phase, CapsuleCollider handCapsule, Vector3 position, Quaternion rotation)
        {
            var scale = handCapsule.transform.lossyScale;
            var maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            var radius = handCapsule.radius * maxScale;
            var height = Mathf.Max(handCapsule.height * maxScale, radius * 2f);
            var halfHeight = Mathf.Max(0f, height * 0.5f - radius);
            var center = position + rotation * Vector3.Scale(handCapsule.center, scale);
            var count = Physics.OverlapSphereNonAlloc(center, halfHeight + radius + 0.02f, _bodyClampBuffer, 1 << HitBodyLayer, QueryTriggerInteraction.Ignore);
            var nonSalon = 0;
            var details = "";
            for (int i = 0; i < count; i++)
            {
                var other = _bodyClampBuffer[i];
                if (other == null) continue;
                var tag = other.tag;
                if (tag != null && tag.IndexOf("esthetic/", StringComparison.Ordinal) >= 0) continue;
                nonSalon++;
                var penetration = 0f;
                if (Physics.ComputePenetration(handCapsule, position, rotation, other, other.transform.position, other.transform.rotation, out _, out var distance))
                {
                    penetration = distance;
                }
                details += string.Format(" [{0} tag={1} penetration={2:F3}m]", other.name, tag, penetration);
            }
            VRLog.Info("EstheticInputHooks: hand {0} {1}: layer-25 overlaps = {2}, non-esthetic = {3}{4}",
                handName, phase, count, nonSalon, details);
        }

        private static bool DepenetrateHand(CapsuleCollider handCapsule, ref Vector3 position, Quaternion rotation, float minPenetration, out Collider hitCollider, out float maxShift)
        {
            hitCollider = null;
            maxShift = 0f;
            var moved = false;
            var scale = handCapsule.transform.lossyScale;
            var maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            var radius = handCapsule.radius * maxScale;
            var height = Mathf.Max(handCapsule.height * maxScale, radius * 2f);
            var halfHeight = Mathf.Max(0f, height * 0.5f - radius);
            var localCenter = Vector3.Scale(handCapsule.center, scale);
            var hitBodyMask = 1 << HitBodyLayer;
            for (int pass = 0; pass < 3; pass++)
            {
                var center = position + rotation * localCenter;
                var count = Physics.OverlapSphereNonAlloc(center, halfHeight + radius + 0.02f, _bodyClampBuffer, hitBodyMask, QueryTriggerInteraction.Ignore);
                var any = false;
                for (int i = 0; i < count; i++)
                {
                    var other = _bodyClampBuffer[i];
                    if (other == null) continue;
                    var tag = other.tag;
                    if (tag == null || tag.IndexOf("esthetic/", StringComparison.Ordinal) < 0) continue;
                    if (!Physics.ComputePenetration(handCapsule, position, rotation, other, other.transform.position, other.transform.rotation, out var direction, out var distance)
                        || distance <= minPenetration)
                    {
                        continue;
                    }
                    position += direction * (distance + HandSkin);
                    if (distance > maxShift)
                    {
                        maxShift = distance;
                        hitCollider = other;
                    }
                    any = true;
                    moved = true;
                }
                if (!any) break;
            }
            return moved;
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
            _mouseX = moved * RubbingScale;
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
            if (!_warnedHand[index])
            {
                _warnedHand[index] = true;
                VRLog.Warn("EstheticInputHooks: hand {0} unavailable (count = {1})", index, hands.Count);
            }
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
            if (count == _overlapBuffer.Length && !_warnedOverflow)
            {
                _warnedOverflow = true;
                VRLog.Warn("EstheticInputHooks: overlap buffer full for hand {0}", index);
            }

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
            if (!foundHit)
            {
                if (!_warnedHitBuild)
                {
                    _warnedHitBuild = true;
                    var rb = hand.GetComponent<Rigidbody>();
                    VRLog.Warn("EstheticInputHooks: contact collider {0} but no raycast hit (point={1}, dist={2:F3}, sample={3}; kinematic={4}, velocity={5}, layerIgnore={6})",
                        bestCollider.name, bestPoint, bestLocalDistance, bestSample,
                        rb != null ? rb.isKinematic.ToString() : "null",
                        rb != null ? rb.velocity.ToString() : "null",
                        Physics.GetIgnoreLayerCollision(10, 25));
                }
                return false;
            }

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
