#if KKS
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Esthetic;
using HarmonyLib;
using KK_VR.Interpreters;
using UnityEngine;

namespace KK_VR.Patches
{
    /// <summary>
    /// Replaces the esthetic scene's screen-space mouse picking with physical VR
    /// hand contact, and redirects the Input reads in EstheticProc's gameplay
    /// methods to EstheticInputHooks.
    /// </summary>
    [HarmonyPatch]
    internal class EstheticInputPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(EstheticHandCtrl), nameof(EstheticHandCtrl.GetOnMouseCollider))]
        private static bool GetOnMouseColliderPrefix(ref EstheticHandCtrl.HitColliderInfo __result)
        {
            if (KoikGameInterp.CurrentScene != KoikGameInterp.SceneType.EstheticScene)
            {
                return true;
            }
            __result = EstheticInputHooks.GetHitColliderInfo();
            return false;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Manager.EstheticManager), nameof(Manager.EstheticManager.JudgeBodyBingo))]
        private static void JudgeBodyBingoPostfix(int __result)
        {
            if (KoikGameInterp.CurrentScene != KoikGameInterp.SceneType.EstheticScene)
            {
                return;
            }
            EstheticInputHooks.OnPointResult(__result);
        }
    }

    [HarmonyPatch]
    internal class EstheticProcPatches
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(EstheticProc), "DrippingProc");
            yield return AccessTools.Method(typeof(EstheticProc), "OilingCamera");
            yield return AccessTools.Method(typeof(EstheticProc), "Oiling");
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var getDown = AccessTools.Method(typeof(EstheticInputHooks), nameof(EstheticInputHooks.GetMouseButtonDown));
            var getHeld = AccessTools.Method(typeof(EstheticInputHooks), nameof(EstheticInputHooks.GetMouseButton));
            var getAxis = AccessTools.Method(typeof(EstheticInputHooks), nameof(EstheticInputHooks.GetAxis));
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Call
                    && instruction.operand is MethodInfo method
                    && method.ReflectedType == typeof(Input))
                {
                    if (method.Name == "GetMouseButtonDown")
                    {
                        yield return new CodeInstruction(OpCodes.Call, getDown);
                        continue;
                    }
                    if (method.Name == "GetMouseButton")
                    {
                        yield return new CodeInstruction(OpCodes.Call, getHeld);
                        continue;
                    }
                    if (method.Name == "GetAxis")
                    {
                        yield return new CodeInstruction(OpCodes.Call, getAxis);
                        continue;
                    }
                }
                yield return instruction;
            }
        }
    }
}
#endif
