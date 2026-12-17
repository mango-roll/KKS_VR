#if KKS
using Esthetic;
using HarmonyLib;
using UnityEngine;
using VRGIN.Core;

namespace KK_VR.Camera
{
    /// <summary>
    /// Takes over the KKS salon/esthetic camera (the "Camera" object with an
    /// EstheticCamera component, tagged MainCamera).
    ///
    /// EstheticCamera runs its own mouse/touch/keyboard controller in LateUpdate
    /// and gets its pose from EstheticCamera.CameraDataLoad relative to transBase.
    /// In VR we disable it so it stops writing the transform, reading mouse input
    /// and locking the cursor (isControlNow stays false, which DrippingProc checks),
    /// and instead mirror the VR head onto the camera transform and keep the sound
    /// listener on it. Characters looking at the camera, eye-neck targets and the
    /// directional light follow the headset this way.
    ///
    /// Initial placement uses the pose applied by EstheticCamera.CameraDataLoad
    /// (called from EstheticProc.Init), not the scene-load prefab pose.
    ///
    /// Research build: unexpected states are logged and execution continues.
    /// </summary>
    internal class EstheticCameraControl : ProtectedBehaviour
    {
        private EstheticCamera _camera;

        protected override void OnAwake()
        {
            _camera = GetComponent<EstheticCamera>();
            if (_camera == null)
            {
                VRLog.Warn("EstheticCameraControl: EstheticCamera component missing on {0}", name);
            }
        }

        protected override void OnStart()
        {
            DisableEstheticCamera();
            Manager.Sound.Listener = transform;
            VRLog.Info("EstheticCameraControl: start on {0} (thisCamera = {1})",
                name, _camera != null && _camera.thisCmaera != null);
        }

        protected override void OnUpdate()
        {
            DisableEstheticCamera();
            var head = VR.Camera.Head;
            transform.SetPositionAndRotation(head.position, head.rotation);
            Manager.Sound.Listener = transform;
        }

        protected override void OnLateUpdate()
        {
            if (Singleton<GameCursor>.IsInstance())
            {
                Singleton<GameCursor>.Instance.SetCursorLock(false);
            }
        }

        private void DisableEstheticCamera()
        {
            if (_camera != null && _camera.enabled)
            {
                _camera.enabled = false;
                VRLog.Info("EstheticCameraControl: disabled EstheticCamera");
            }
        }

        internal static void PlaceOnCameraDataLoad(EstheticCamera camera)
        {
            var target = camera.transform;
            var position = target.position;
            var rotation = target.rotation;
            VRLog.Info("EstheticCamera: CameraDataLoad pose = {0} / {1}, transBase = {2} / {3}",
                position, rotation.eulerAngles,
                camera.transBase != null ? camera.transBase.position.ToString() : "null",
                camera.transBase != null ? camera.transBase.eulerAngles.ToString() : "null");

            if (position == Vector3.zero)
            {
                VRLog.Warn("EstheticCamera: CameraDataLoad produced zero pose, VR rig not moved");
                return;
            }

            if (camera.GetComponent<EstheticCameraControl>() == null)
            {
                VRLog.Warn("EstheticCamera: CameraDataLoad before EstheticCameraControl was attached");
            }

            VRLog.Info("EstheticCamera: moving VR rig (head before = {0} / {1}, origin = {2} / {3})",
                VR.Camera.Head.position, VR.Camera.Head.eulerAngles,
                VR.Camera.Origin.position, VR.Camera.Origin.eulerAngles);
            CameraMover.Instance.MoveTo(position, rotation);
            VRLog.Info("EstheticCamera: VR rig placed (head after = {0} / {1}, origin = {2} / {3})",
                VR.Camera.Head.position, VR.Camera.Head.eulerAngles,
                VR.Camera.Origin.position, VR.Camera.Origin.eulerAngles);
        }
    }

    [HarmonyPatch]
    internal class EstheticCameraPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(EstheticCamera), nameof(EstheticCamera.CameraDataLoad))]
        private static void CameraDataLoadPostfix(EstheticCamera __instance, bool __result)
        {
            if (!__result)
            {
                VRLog.Warn("EstheticCamera: CameraDataLoad failed (camera {0})",
                    __instance != null ? __instance.name : "null");
                return;
            }
            if (__instance == null) return;
            EstheticCameraControl.PlaceOnCameraDataLoad(__instance);
        }

        /// <summary>
        /// EstheticCamera keeps a list of colliders touching its view trigger and still
        /// receives trigger callbacks while disabled. When a collider in that list gets
        /// destroyed, its Find(x => x.name == ...) throws every physics frame. The list is
        /// only used by LateUpdate/VanishProc, which don't run while the component is
        /// disabled by EstheticCameraControl, so skip the bookkeeping then.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(EstheticCamera), "OnTriggerEnter")]
        private static bool OnTriggerEnterPrefix(EstheticCamera __instance)
        {
            return __instance != null && __instance.enabled;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(EstheticCamera), "OnTriggerStay")]
        private static bool OnTriggerStayPrefix(EstheticCamera __instance)
        {
            return __instance != null && __instance.enabled;
        }
    }
}
#endif
