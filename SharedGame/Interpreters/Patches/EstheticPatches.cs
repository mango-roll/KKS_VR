#if KKS
using HarmonyLib;
using KK_VR.Interpreters;

namespace KK_VR.Patches
{
    /// <summary>
    /// KKS has no KKAPI hook for the salon/esthetic scene, so hook the EstheticScene
    /// script itself. Awake runs once the additive "EstheticScene" scene is loaded
    /// (EstheticScene.Start loads "EstheticProc" afterwards); OnDestroy fires when
    /// the whole salon plus result ADV finishes and "EstheticScene" is unloaded.
    /// </summary>
    [HarmonyPatch]
    internal class EstheticPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(EstheticScene), "Awake")]
        public static void EstheticSceneAwakePostfix(EstheticScene __instance)
        {
            KoikGameInterp.StartScene(KoikGameInterp.SceneType.EstheticScene, __instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EstheticScene), "OnDestroy")]
        public static void EstheticSceneOnDestroyPostfix()
        {
            KoikGameInterp.EndScene(KoikGameInterp.SceneType.EstheticScene);
        }
    }
}
#endif
