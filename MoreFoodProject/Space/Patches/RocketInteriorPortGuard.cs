using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MoreFood_KFC
{
    // 内舱导管端口找配对前的前置检查：原版假定火箭一定有乘员舱，老档里乘员舱没了就在读档 Spawn 时空引用
    internal static class RocketInteriorPortGuard
    {
        // Spawn 时判定为「配不上对」的发送端：状态机里那两处转换每帧都会再空引用一次，靠这份名单直接兜住
        internal static readonly HashSet<RocketConduitSender> BrokenSenders = new HashSet<RocketConduitSender>();

        // true = 前置条件齐全，交回原版 FindPartner；false = 直接跳过，别让 OnSpawn 抛异常把端口留在半初始化状态
        internal static bool CanFindPartner(GameObject go, string who)
        {
            try
            {
                ClusterManager cm = ClusterManager.Instance;
                if (cm == null)
                {
                    return true;   // 管理器还没起来，原版自己会判空
                }
                WorldContainer w = cm.GetWorld(ClusterUtil.GetMyWorldId(go));
                if (w == null || !w.IsModuleInterior)
                {
                    return true;   // 外部门那条款式原版逐层判空，不拦
                }
                Clustercraft craft = w.GetComponent<Clustercraft>();
                if (craft == null || craft.ModuleInterface == null)
                {
                    MFLog.Warn("rocketport:craft:" + w.id, LogCat.Space,
                        "[Space] 内舱 World#" + w.id + " 上没有 Clustercraft/ModuleInterface → 跳过 " + who + " 找配对（原版会空引用）");
                    return false;
                }
                if (craft.ModuleInterface.GetPassengerModule() == null)
                {
                    MFLog.Warn("rocketport:pax:" + w.id, LogCat.Space,
                        "[Space] 火箭「" + craft.name + "」没有乘员舱 → 内舱 World#" + w.id + " 的 " + who
                        + " 不找配对（原版会空引用，该端口本轮不接管道）");
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                MFLog.Exc("rocketport:guard", LogCat.Space, e, "[Space] 内舱端口前置检查异常 → 交回原版");
                return true;
            }
        }
    }

    // 接收端：FindPartner 在 GetPassengerModule() 为空时必抛（IL +0x48）
    [HarmonyPatch(typeof(RocketConduitReceiver), "FindPartner")]
    internal static class RocketConduitReceiverFindPartnerGuard
    {
        private static bool Prefix(RocketConduitReceiver __instance)
        {
            return __instance != null && RocketInteriorPortGuard.CanFindPartner(__instance.gameObject, "RocketConduitReceiver");
        }
    }

    // 发送端：同一处空引用（IL +0x37）
    [HarmonyPatch(typeof(RocketConduitSender), "FindPartner")]
    internal static class RocketConduitSenderFindPartnerGuard
    {
        private static bool Prefix(RocketConduitSender __instance)
        {
            if (__instance == null)
            {
                return false;
            }
            bool ok = RocketInteriorPortGuard.CanFindPartner(__instance.gameObject, "RocketConduitSender");
            // 记进名单：OnSpawn 之后紧接着 StartSM，状态机那两处转换要按这份名单兜
            if (!ok)
            {
                RocketInteriorPortGuard.BrokenSenders.Add(__instance);
            }
            return ok;
        }
    }
}
