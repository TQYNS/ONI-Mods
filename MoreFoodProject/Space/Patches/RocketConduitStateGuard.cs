using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MoreFood_KFC
{
    // 内舱端口状态机护栏：乘员舱没了以后，原版两处转换在 GetPassengerModule() 为空时直接 HasTag → 每帧空引用
    internal static class RocketConduitStateGuard
    {
        // 手动装配：目标在编译器生成的闭包类型里，找不到就只保留 OnSpawn 那层护栏，不拖垮 PatchAll
        internal static void Install(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            try
            {
                Type closure = AccessTools.TypeByName("RocketConduitSender+States+<>c");
                if (closure == null)
                {
                    MFLog.Warn(LogCat.Space, "[Space] 找不到 RocketConduitSender 状态机的转换闭包，内舱端口只挂了 OnSpawn 护栏");
                    return;
                }
                int n = 0;
                n += Patch(harmony, closure, "<InitializeStates>b__3_2", "ToGround");
                n += Patch(harmony, closure, "<InitializeStates>b__3_5", "NotOnGround");
                MFLog.Info(LogCat.Space, "[Space] 内舱端口状态机护栏：挂上 " + n + "/2 处转换");
            }
            catch (Exception e)
            {
                MFLog.Exc(LogCat.Space, e, "[Space] 内舱端口状态机护栏挂载失败");
            }
        }

        private static int Patch(Harmony harmony, Type closure, string name, string prefix)
        {
            MethodInfo target = AccessTools.Method(closure, name);
            MethodInfo fn = typeof(RocketConduitStateGuard).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic);
            if (target == null || fn == null)
            {
                return 0;
            }
            harmony.Patch(target, prefix: new HarmonyMethod(fn));
            return 1;
        }

        // 原版 b__3_2：return !乘员舱.HasTag(RocketNotOnGround)；坏端口按「已落地」算，让它落到 ground
        private static bool ToGround(RocketConduitSender.StatesInstance smi, ref bool __result)
        {
            if (!RocketInteriorPortGuard.BrokenSenders.Contains(smi.master))
            {
                return true;
            }
            __result = true;
            return false;
        }

        // 原版 b__3_5：return 乘员舱.HasTag(RocketNotOnGround)；坏端口不进 notOnGround
        private static bool NotOnGround(RocketConduitSender.StatesInstance smi, ref bool __result)
        {
            if (!RocketInteriorPortGuard.BrokenSenders.Contains(smi.master))
            {
                return true;
            }
            __result = false;
            return false;
        }
    }
}
