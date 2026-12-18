#if KKS
using HarmonyLib;
using KK_VR.Interpreters;

namespace KK_VR.Patches
{
    /// <summary>
    /// KKS has no KKAPI hook for the salon scene, so hook the game's EstheticScene
    /// script itself. Awake runs once the additive "EstheticScene" scene is loaded
    /// (EstheticScene.Start loads "EstheticProc" afterwards); OnDestroy fires when
    /// the whole salon plus result ADV finishes and "EstheticScene" is unloaded.
    /// </summary>
    [HarmonyPatch]
    internal class SalonPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(EstheticScene), "Awake")]
        public static void SalonAwakePostfix(EstheticScene __instance)
        {
            KoikGameInterp.StartScene(KoikGameInterp.SceneType.SalonScene, __instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(EstheticScene), "OnDestroy")]
        public static void SalonOnDestroyPostfix()
        {
            KoikGameInterp.EndScene(KoikGameInterp.SceneType.SalonScene);
        }
    }
}
#endif
