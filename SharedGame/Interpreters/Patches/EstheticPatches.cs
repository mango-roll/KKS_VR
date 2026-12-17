#if KKS
using HarmonyLib;
using KK_VR.Interpreters;
using VRGIN.Core;

namespace KK_VR.Patches
{
    /// <summary>
    /// KKS has no KKAPI hook for the salon/esthetic scene, so hook the EstheticScene
    /// script itself. Awake runs once the additive "EstheticScene" scene is loaded
    /// (EstheticScene.Start loads "EstheticProc" afterwards); OnDestroy fires when
    /// the whole salon plus result ADV finishes and "EstheticScene" is unloaded.
    ///
    /// Research build: log unexpected hook states and keep going.
    /// </summary>
    [HarmonyPatch]
    internal class EstheticPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(EstheticScene), "Awake")]
        public static void EstheticSceneAwakePostfix(EstheticScene __instance)
        {
            if (!KoikGameInterp.StartScene(KoikGameInterp.SceneType.EstheticScene, __instance))
            {
                VRLog.Warn("EstheticPatches: Awake but StartScene returned false (current = {0}, scenes = {1})",
                    KoikGameInterp.CurrentScene, string.Join(",", Manager.Scene.NowSceneNames));
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EstheticScene), "OnDestroy")]
        public static void EstheticSceneOnDestroyPostfix()
        {
            if (KoikGameInterp.CurrentScene != KoikGameInterp.SceneType.EstheticScene)
            {
                VRLog.Warn("EstheticPatches: OnDestroy with current = {0}, scenes = {1}",
                    KoikGameInterp.CurrentScene, string.Join(",", Manager.Scene.NowSceneNames));
            }
            KoikGameInterp.EndScene(KoikGameInterp.SceneType.EstheticScene);
        }
    }
}
#endif
