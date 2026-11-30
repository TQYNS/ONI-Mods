// 用途：双灾星旧档防崩：状态监视器空引用守卫与视差倒计时回落

using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MoreFood_KFC
{
    internal static class ImpactorCrashGuard
    {
        private static bool installed;

        internal static void Install(Harmony h)
        {
            if (installed || h == null)
            {
                return;
            }
            installed = true;
            InstallMonitorGuard(h);
            InstallEtaGuard(h);
        }

        private static void InstallMonitorGuard(Harmony h)
        {
            try
            {
                MethodInfo target = typeof(LargeImpactorVanillaConfig).GetMethod("GetStatusMonitor",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                MethodInfo prefix = typeof(ImpactorCrashGuard).GetMethod("StatusMonitorPrefix",
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (target == null || prefix == null)
                {
                    MFLog.Warn(LogCat.Event,"[Space] 灾星状态监视器守卫跳过（目标缺失）");
                    return;
                }
                h.Patch(target, prefix: new HarmonyMethod(prefix));
                MFLog.Info(LogCat.Event,"[Space] 灾星状态监视器守卫已挂");
            }
            catch (Exception e)
            {
                MFLog.Exc(LogCat.Event, e, "[Space] 灾星状态监视器守卫挂载失败");
            }
        }

        private static void InstallEtaGuard(Harmony h)
        {
            try
            {
                Type motion = AccessTools.TypeByName("LargeImpactorVanillaConfig+BackgroundMotion");
                MethodInfo target = motion != null ? AccessTools.Method(motion, "GetETA") : null;
                MethodInfo prefix = typeof(ImpactorCrashGuard).GetMethod("EtaPrefix",
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (target == null || prefix == null)
                {
                    MFLog.Warn(LogCat.Event,"[Space] 灾星视差倒计时守卫跳过（目标缺失）");
                    return;
                }
                h.Patch(target, prefix: new HarmonyMethod(prefix));
                MFLog.Info(LogCat.Event,"[Space] 灾星视差倒计时守卫已挂");
            }
            catch (Exception e)
            {
                MFLog.Exc(LogCat.Event, e, "[Space] 灾星视差倒计时守卫挂载失败");
            }
        }

        private static bool StatusMonitorPrefix(ref LargeImpactorStatus.Instance __result)
        {
            __result = null;
            try
            {
                if (GameplayEventManager.Instance == null || Db.Get() == null
                    || Db.Get().GameplayEvents.LargeImpactor == null)
                {
                    return false;
                }
                GameplayEventInstance gei = GameplayEventManager.Instance.GetGameplayEventInstance(
                    Db.Get().GameplayEvents.LargeImpactor.Id, -1);
                LargeImpactorEvent.StatesInstance smi = gei != null
                    ? gei.smi as LargeImpactorEvent.StatesInstance : null;
                GameObject impactor = smi != null ? smi.impactorInstance : null;
                if (impactor != null)
                {
                    __result = impactor.GetSMI<LargeImpactorStatus.Instance>();
                }
                if (__result == null)
                {
                    MFLog.Warn(LogCat.Event,"[Space] 灾星状态监视器不可用，按空值恢复（旧档双灾星）");
                }
            }
            catch (Exception e)
            {
                MFLog.HotFail("patch:ImpactorStatusMonitorGuard", e);
            }
            return false;
        }

        private static FieldInfo etaStatusField;
        private static MethodInfo etaGetDuration;
        private static bool etaReady;

        private static bool EtaPrefix(object __instance, ref float __result)
        {
            try
            {
                if (!etaReady)
                {
                    Type t = __instance.GetType();
                    etaStatusField = AccessTools.Field(t, "statusMonitor");
                    etaGetDuration = AccessTools.Method(t, "GetDuration");
                    etaReady = true;
                }
                object monitor = etaStatusField != null ? etaStatusField.GetValue(__instance) : null;
                if (monitor == null)
                {
                    __result = etaGetDuration != null
                        ? (float)etaGetDuration.Invoke(__instance, null)
                        : LargeImpactorEvent.GetImpactTime();
                    return false;
                }
            }
            catch (Exception e)
            {
                MFLog.HotFail("patch:ImpactorEtaGuard", e);
            }
            return true;
        }
    }
}
