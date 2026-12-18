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
    /// </summary>
    internal class EstheticCameraControl : ProtectedBehaviour
    {
        private EstheticCamera _camera;

        protected override void OnAwake()
        {
            _camera = GetComponent<EstheticCamera>();
        }

        protected override void OnStart()
        {
            DisableEstheticCamera();
            Manager.Sound.Listener = transform;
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
            }
        }

        internal static void PlaceOnCameraDataLoad(EstheticCamera camera)
        {
            var position = camera.transform.position;
            if (position == Vector3.zero) return;
            CameraMover.Instance.MoveTo(position, camera.transform.rotation);
        }
    }

    [HarmonyPatch]
    internal class EstheticCameraPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(EstheticCamera), nameof(EstheticCamera.CameraDataLoad))]
        private static void CameraDataLoadPostfix(EstheticCamera __instance, bool __result)
        {
            if (!__result || __instance == null) return;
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
