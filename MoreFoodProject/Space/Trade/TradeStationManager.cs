using System;
using System.Collections.Generic;
using UnityEngine;

namespace MoreFood_KFC
{
    internal sealed class PlannedStation
    {
        internal string id;
        internal string name;
        internal string kind;
        internal AxialI cell;
        internal bool sub;
    }

    internal static class TradeStationManager
    {
        internal const int SubMinSpacing = 3;

        internal static readonly List<PlannedStation> Plan = new List<PlannedStation>();

        private static readonly Dictionary<string, SpaceStation> Live = new Dictionary<string, SpaceStation>();

        // 读档清表：跨档静态表必须重建（Unity 会复用 InstanceID，见 星图.md P-16）
        internal static void ResetForLoad()
        {
            Plan.Clear();
            Live.Clear();
        }

        // 给别家系统（打捞点/任务点）的落点判据：本会话刚生成的站点这一帧还没进 cellContents
        internal static bool Occupies(AxialI cell)
        {
            if (cell.Q == int.MinValue)
            {
                return false;
            }
            for (int i = 0; i < Plan.Count; i++)
            {
                if (Plan[i].cell == cell)
                {
                    return true;
                }
            }
            foreach (KeyValuePair<string, SpaceStation> kv in Live)
            {
                SpaceStation st = kv.Value;
                if (st != null && st.Location == cell)
                {
                    return true;
                }
            }
            return false;
        }

        private static void PruneLive()
        {
            List<string> dead = null;
            foreach (KeyValuePair<string, SpaceStation> kv in Live)
            {
                if (kv.Value == null)
                {
                    if (dead == null)
                    {
                        dead = new List<string>();
                    }
                    dead.Add(kv.Key);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                {
                    Live.Remove(dead[i]);
                }
            }
        }

        internal static void BuildPlan(ClusterGrid grid, SpaceZones zones)
        {
            Plan.Clear();
            if (grid == null || zones == null || !zones.valid)
            {
                return;
            }
            TradeRegistry.Init();

            // 读档时先把已有站点摸一遍：能原地续用的一律不动（这是"每次读档站点搬家"的唯一解法）
            Dictionary<string, List<SpaceStation>> existing = Snapshot(grid);
            HashSet<AxialI> occupied = new HashSet<AxialI>();
            foreach (KeyValuePair<string, List<SpaceStation>> kv in existing)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    occupied.Add(kv.Value[i].Location);
                }
            }

            HashSet<AxialI> assigned = new HashSet<AxialI>();
            bool[] slotTaken = new bool[zones.stationSlots.Count];
            List<PlannedStation> subs = new List<PlannedStation>();
            int mainCount = 0;
            int subCount = 0;
            int dangerUsed = 0;
            int kept = 0;

            for (int i = 0; i < TradeDb.Stations.Count; i++)
            {
                StationDef def = TradeDb.Stations[i];
                PlannedStation p = new PlannedStation();
                p.id = def.id;
                p.name = string.IsNullOrEmpty(def.name) ? def.id : def.name;
                p.kind = string.IsNullOrEmpty(def.kind) ? "main" : def.kind;
                SpaceStation have = FirstOf(existing, p.id);

                if (p.kind == "blackmarket")
                {
                    if (dangerUsed > 0)
                    {
                        continue;
                    }
                    if (have != null && zones.IsDanger(have.Location) && !assigned.Contains(have.Location))
                    {
                        p.cell = have.Location;
                        assigned.Add(p.cell);
                        kept++;
                    }
                    else
                    {
                        AxialI cell = PickDangerCell(zones, occupied, assigned);
                        if (cell.Q == int.MinValue)
                        {
                            Debug.LogWarning("[Space] 危险区里找不到空位，黑市 " + def.id + " 暂缓");
                            continue;
                        }
                        p.cell = cell;
                        assigned.Add(cell);
                    }
                    dangerUsed++;
                    Plan.Add(p);
                    continue;
                }

                if (p.kind == "sub")
                {
                    if (subCount >= TradeDb.Config.max_stations_sub)
                    {
                        continue;
                    }
                    subs.Add(p);
                    Plan.Add(p);
                    subCount++;
                    continue;
                }

                if (mainCount >= TradeDb.Config.max_stations_main || zones.stationSlots.Count == 0)
                {
                    continue;
                }
                int slot = have != null ? SlotOf(zones, have.Location) : -1;
                bool adopt = slot >= 0 && !slotTaken[slot];
                if (!adopt)
                {
                    slot = NextFreeSlot(slotTaken);
                }
                if (slot < 0)
                {
                    continue;
                }
                slotTaken[slot] = true;
                if (adopt)
                {
                    kept++;
                }
                p.cell = zones.stationSlots[slot].orbit;
                assigned.Add(p.cell);
                Plan.Add(p);
                mainCount++;
            }

            kept += AssignSubCells(zones, subs, existing, occupied, assigned);

            int subPlaced = 0;
            for (int i = 0; i < subs.Count; i++)
            {
                if (subs[i].sub)
                {
                    subPlaced++;
                }
            }
            MFLog.Info(LogCat.Trade,"[Space] 站点规划：主图 " + mainCount + " 座（含危险区黑市 " + dangerUsed
                + "）+ 子图 " + subPlaced + " 座 = " + (mainCount + subPlaced) + " 座；沿用已有落点 "
                + kept + " 座");
        }

        // 同 id 只认一个：优先给"已经在规划格上"的那个，避免同 id 双实例来回跳
        private static SpaceStation FirstOf(Dictionary<string, List<SpaceStation>> groups, string id)
        {
            List<SpaceStation> list;
            if (groups.TryGetValue(id, out list) && list.Count > 0)
            {
                return list[0];
            }
            return null;
        }

        // 星图快照：只取一次（站点数量级个位数，且只在读档/开星图时跑）
        private static Dictionary<string, List<SpaceStation>> Snapshot(ClusterGrid grid)
        {
            Dictionary<string, List<SpaceStation>> groups = new Dictionary<string, List<SpaceStation>>();
            PruneLive();
            foreach (KeyValuePair<string, SpaceStation> kv in Live)
            {
                AddStation(groups, kv.Key, kv.Value);
            }
            foreach (KeyValuePair<AxialI, List<ClusterGridEntity>> kv in grid.cellContents)
            {
                List<ClusterGridEntity> list = kv.Value;
                if (list == null)
                {
                    continue;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    SpaceStation st = list[i] as SpaceStation;
                    if (st != null)
                    {
                        AddStation(groups, StationKey(st), st);
                    }
                }
            }
            return groups;
        }

        private static void AddStation(Dictionary<string, List<SpaceStation>> groups, string id, SpaceStation st)
        {
            List<SpaceStation> list;
            if (!groups.TryGetValue(id, out list))
            {
                list = new List<SpaceStation>();
                groups[id] = list;
            }
            if (!list.Contains(st))
            {
                list.Add(st);
            }
        }

        private static string StationKey(SpaceStation st)
        {
            return string.IsNullOrEmpty(st.stationId) ? "legacy@" + SpaceCfg.Pos(st.Location) : st.stationId;
        }

        private static int SlotOf(SpaceZones zones, AxialI cell)
        {
            for (int i = 0; i < zones.stationSlots.Count; i++)
            {
                if (zones.stationSlots[i].orbit == cell)
                {
                    return i;
                }
            }
            return -1;
        }

        private static int NextFreeSlot(bool[] taken)
        {
            for (int i = 0; i < taken.Length; i++)
            {
                if (!taken[i])
                {
                    return i;
                }
            }
            return -1;
        }

        private static AxialI PickDangerCell(SpaceZones zones, HashSet<AxialI> occupied, HashSet<AxialI> assigned)
        {
            if (zones.dangerCells.Count == 0)
            {
                return SpaceCfg.Mk(int.MinValue, int.MinValue);
            }
            int start = SpaceCfg.StableHash(zones.subRiftCell, 53) % zones.dangerCells.Count;
            for (int i = 0; i < zones.dangerCells.Count; i++)
            {
                AxialI c = zones.dangerCells[(start + i) % zones.dangerCells.Count];
                if (assigned.Contains(c) || occupied.Contains(c) || BlockedForSpawn(c))
                {
                    continue;
                }
                return c;
            }
            return SpaceCfg.Mk(int.MinValue, int.MinValue);
        }

        // 第一轮沿用旧落点（旧格还在子图里就绝不搬家），第二轮才给新站找空位
        private static int AssignSubCells(SpaceZones zones, List<PlannedStation> subs,
            Dictionary<string, List<SpaceStation>> existing, HashSet<AxialI> occupied, HashSet<AxialI> assigned)
        {
            if (subs.Count == 0)
            {
                return 0;
            }
            HashSet<AxialI> taken = new HashSet<AxialI>();
            int kept = 0;
            for (int i = 0; i < subs.Count; i++)
            {
                SpaceStation have = FirstOf(existing, subs[i].id);
                if (have == null)
                {
                    continue;
                }
                AxialI c = have.Location;
                if (!zones.IsSub(c) || c == zones.subRiftCell || assigned.Contains(c))
                {
                    continue;
                }
                subs[i].cell = c;
                subs[i].sub = true;
                taken.Add(c);
                assigned.Add(c);
                kept++;
            }
            for (int i = 0; i < subs.Count; i++)
            {
                PlannedStation p = subs[i];
                if (p.sub)
                {
                    continue;
                }
                AxialI cell = PickSubCell(zones, taken, occupied, SubMinSpacing, p.id);
                if (cell.Q == int.MinValue)
                {
                    cell = PickSubCell(zones, taken, occupied, 2, p.id);
                }
                if (cell.Q == int.MinValue)
                {
                    Debug.LogWarning("[Space] 子图里放不下更多站点，" + p.id + " 暂缓");
                    continue;
                }
                taken.Add(cell);
                assigned.Add(cell);
                p.cell = cell;
                p.sub = true;
            }
            return kept;
        }

        private static AxialI PickSubCell(SpaceZones zones, HashSet<AxialI> taken, HashSet<AxialI> occupied,
            int minSpacing, string seed)
        {
            List<AxialI> free = new List<AxialI>();
            for (int i = 0; i < zones.subCells.Count; i++)
            {
                AxialI c = zones.subCells[i];
                if (c == zones.subRiftCell || taken.Contains(c) || occupied.Contains(c) || BlockedForSpawn(c))
                {
                    continue;
                }
                bool tooClose = false;
                foreach (AxialI t in taken)
                {
                    if (SpaceCfg.Distance(c, t) < minSpacing)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (!tooClose)
                {
                    free.Add(c);
                }
            }
            if (free.Count == 0)
            {
                return SpaceCfg.Mk(int.MinValue, int.MinValue);
            }
            return free[StableStringHash(seed) % free.Count];
        }

        // 这一格还能不能放新站：只有站点/裂口/任务点可叠，星图格库存板是"格子标记"不算实体
        // （旧档站点被搬到别处后原格会留下库存板，把它当占用会让整格永久报废，选址跟着漂）
        private static bool BlockedForSpawn(AxialI cell)
        {
            ClusterGrid grid = ClusterGrid.Instance;
            if (grid == null || !grid.IsValidCell(cell))
            {
                return true;
            }
            List<ClusterGridEntity> list;
            if (!grid.cellContents.TryGetValue(cell, out list) || list == null)
            {
                return false;
            }
            for (int i = 0; i < list.Count; i++)
            {
                ClusterGridEntity e = list[i];
                if (e is SpaceRift || e is SpaceStation || e is SpaceQuestSite)
                {
                    continue;
                }
                if (e is StarmapHexCellInventoryVisuals)
                {
                    continue;
                }
                return true;
            }
            return false;
        }

        private static int StableStringHash(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return 0;
            }
            unchecked
            {
                int h = 23;
                for (int i = 0; i < s.Length; i++)
                {
                    h = h * 31 + s[i];
                }
                return h == int.MinValue ? 0 : Math.Abs(h);
            }
        }

        internal static void Reconcile(ClusterGrid grid, SpaceZones zones, GameObject prefab, List<SpaceStation> live)
        {
            BuildPlan(grid, zones);
            if (Plan.Count == 0)
            {
                return;
            }

            Dictionary<string, List<SpaceStation>> groups = Snapshot(grid);
            int dropped = DropDuplicates(groups, Plan);
            HashSet<AxialI> taken = new HashSet<AxialI>();
            foreach (KeyValuePair<string, List<SpaceStation>> kv in groups)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    taken.Add(kv.Value[i].Location);
                }
            }

            int moved = 0;
            int spawned = 0;
            int keptNow = 0;
            HashSet<string> wanted = new HashSet<string>();
            for (int i = 0; i < Plan.Count; i++)
            {
                PlannedStation p = Plan[i];
                if (p.cell.Q == int.MinValue)
                {
                    continue;
                }
                wanted.Add(p.id);
                SpaceStation have = FirstOf(groups, p.id);
                if (have != null)
                {
                    Live[p.id] = have;
                    if (have.Location == p.cell)
                    {
                        keptNow++;
                        continue;
                    }
                    if (taken.Contains(p.cell))
                    {
                        keptNow++;
                        MFLog.Warn(LogCat.Trade, "[Space] 站点 " + p.id + " 的规划格 " + SpaceCfg.Pos(p.cell)
                            + " 已被别的站点占用，保持原位 " + SpaceCfg.Pos(have.Location));
                        continue;
                    }
                    AxialI wrong = have.Location;
                    taken.Remove(wrong);
                    have.Location = p.cell;
                    taken.Add(p.cell);
                    moved++;
                    MFLog.Warn(LogCat.Trade, "[Space] 站点 " + p.id + " 换位 " + SpaceCfg.Pos(wrong)
                        + " → " + SpaceCfg.Pos(p.cell) + "（旧格=" + RegionOf(zones, wrong)
                        + "，该站应落" + KindLabel(p) + "）");
                    continue;
                }
                if (taken.Contains(p.cell))
                {
                    continue;
                }
                GameObject go = SpawnStation(prefab, p);
                if (go == null)
                {
                    continue;
                }
                SpaceStation spawnedStation = go.GetComponent<SpaceStation>();
                if (spawnedStation == null)
                {
                    continue;
                }
                if (!live.Contains(spawnedStation))
                {
                    live.Add(spawnedStation);
                }
                Live[p.id] = spawnedStation;
                taken.Add(p.cell);
                spawned++;
            }

            int legacy = 0;
            foreach (KeyValuePair<string, List<SpaceStation>> kv in groups)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    SpaceStation st = kv.Value[i];
                    if (st == null)
                    {
                        continue;
                    }
                    if (string.IsNullOrEmpty(st.stationId))
                    {
                        st.stationId = "legacy_" + (++legacy);
                        if (string.IsNullOrEmpty(st.displayName))
                        {
                            st.displayName = "贸易站·旧档";
                        }
                        st.ApplyIdentity();
                        Live[st.stationId] = st;
                        Debug.LogWarning("[Space] 旧档遗留站点已保留并编号 " + st.stationId
                            + " @" + SpaceCfg.Pos(st.Location));
                    }
                    else if (!wanted.Contains(st.stationId))
                    {
                        MFLog.Info(LogCat.Trade,"[Space] 站点 " + st.stationId + " 不在当前规划里，保留 @" + SpaceCfg.Pos(st.Location));
                    }
                }
            }

            LogCells();
            MFLog.Info(LogCat.Trade, "[Space] 站点核对：沿用 " + keptNow + " 座 / 换位 "
                + moved + " 座 / 新放 " + spawned + " 座 / 同 id 清重 " + dropped + " 座");
        }

        // 同 id 多实例只可能是旧档残留（会在两个落点之间反复"自愈"）：留规划格上的那个，其余销毁
        private static int DropDuplicates(Dictionary<string, List<SpaceStation>> groups, List<PlannedStation> plan)
        {
            int dropped = 0;
            foreach (KeyValuePair<string, List<SpaceStation>> kv in groups)
            {
                List<SpaceStation> list = kv.Value;
                if (list.Count <= 1)
                {
                    continue;
                }
                AxialI want = AxialI.ZERO;
                bool hasWant = false;
                for (int i = 0; i < plan.Count; i++)
                {
                    if (plan[i].id == kv.Key && plan[i].cell.Q != int.MinValue)
                    {
                        want = plan[i].cell;
                        hasWant = true;
                        break;
                    }
                }
                SpaceStation keep = null;
                bool hasShip = false;
                for (int i = 0; i < list.Count; i++)
                {
                    SpaceStation st = list[i];
                    if (st == null)
                    {
                        continue;
                    }
                    if (st.isShip)
                    {
                        hasShip = true;
                        continue;
                    }
                    if (keep == null || (hasWant && st.Location == want))
                    {
                        keep = st;
                    }
                }
                if (keep == null || hasShip)
                {
                    MFLog.Warn(LogCat.Trade, "[Space] 同 id 站点 " + kv.Key + " 有 " + list.Count
                        + " 个实例（含飞船/全部失效），不自动清理，请留意");
                    continue;
                }
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    SpaceStation st = list[i];
                    if (st == null || st == keep)
                    {
                        continue;
                    }
                    MFLog.Warn(LogCat.Trade, "[Space] 同 id 站点 " + kv.Key + " 多出一个 @" + SpaceCfg.Pos(st.Location)
                        + "，已销毁（保留 @" + SpaceCfg.Pos(keep.Location) + "）");
                    Util.KDestroyGameObject(st.gameObject);
                    list.RemoveAt(i);
                    dropped++;
                }
            }
            return dropped;
        }

        private static string RegionOf(SpaceZones zones, AxialI cell)
        {
            if (zones.IsDanger(cell))
            {
                return "危险区";
            }
            if (zones.IsSub(cell))
            {
                return "子图";
            }
            if (SpaceCfg.Ring(cell) <= zones.mainMaxRing)
            {
                return "主图";
            }
            return "星外空白";
        }

        private static string KindLabel(PlannedStation p)
        {
            if (p.sub)
            {
                return "子图";
            }
            return p.kind == "blackmarket" ? "危险区" : "行星轨道";
        }

        // 落点一览：只在读档/补内容时打一次，用来核对"这次读档有没有搬家"
        private static void LogCells()
        {
            string s = "";
            for (int i = 0; i < Plan.Count; i++)
            {
                if (Plan[i].cell.Q == int.MinValue)
                {
                    continue;
                }
                s += (s.Length > 0 ? " | " : "") + Plan[i].id + "@" + SpaceCfg.Pos(Plan[i].cell);
            }
            MFLog.Info(LogCat.Trade, "[Space] 站点落点：" + s);
        }

        private static GameObject SpawnStation(GameObject prefab, PlannedStation p)
        {
            if (prefab == null)
            {
                Debug.LogWarning("[Space] 站点 prefab 未注册");
                return null;
            }
            GameObject go = Util.KInstantiate(prefab, null, null);
            if (go == null)
            {
                return null;
            }
            SpaceStation st = go.GetComponent<SpaceStation>();
            if (st != null)
            {
                st.stationId = p.id;
                st.displayName = p.name;
                st.kind = p.kind;
                st.subMap = p.sub;
            }
            ClusterGridEntity entity = go.GetComponent<ClusterGridEntity>();
            if (entity == null)
            {
                Debug.LogWarning("[Space] 站点缺少 ClusterGridEntity");
                return null;
            }
            entity.Location = p.cell;
            go.SetActive(true);
            if (st != null)
            {
                st.ApplyIdentity();
            }
            MFLog.Info(LogCat.Trade,"[Space] 生成站点 " + p.id + "（" + p.name + "）@" + SpaceCfg.Pos(p.cell)
                + (p.sub ? " [子图·信号屏蔽区]" : (p.kind == "blackmarket" ? " [危险区]" : " [行星轨道]")));
            return go;
        }
    }

    internal static class SpaceReveal
    {
        internal static readonly HashSet<AxialI> Revealed = new HashSet<AxialI>();
        private static readonly List<AxialI> PendingReveal = new List<AxialI>();

        internal static bool IsRevealed(AxialI cell)
        {
            return Revealed.Contains(cell);
        }

        // 撤销主动揭示（小行星带采空销毁时调用，避免留下常亮的空格）。
        internal static void Forget(AxialI cell)
        {
            Revealed.Remove(cell);
            PendingReveal.Remove(cell);
        }

        internal static void Reveal(AxialI cell)
        {
            bool isNew = Revealed.Add(cell);
            if (TryRevealFow(cell))
            {
                if (isNew)
                {
                    MFLog.Info(LogCat.Trade,"[Space] 星图格已揭示：" + SpaceCfg.Pos(cell) + "（视野已点亮，常亮显示）");
                }
                return;
            }
            if (!PendingReveal.Contains(cell))
            {
                PendingReveal.Add(cell);
                Debug.LogWarning("[Space] 星图格揭示暂未生效（迷雾系统未就绪），已排队重试："
                    + SpaceCfg.Pos(cell));
            }
        }

        // 只点亮主图内的格：危险区/空白带/子图一律不点亮，避免实体生成顺手把外层刷亮（见 星图.md P-32）
        internal static void RevealIfMain(AxialI cell)
        {
            SpaceZones z = StarMapVisuals.Zones;
            if (z != null && z.valid && (z.IsSub(cell) || SpaceCfg.Ring(cell) > z.mainMaxRing))
            {
                Forget(cell);
                return;
            }
            Reveal(cell);
        }

        internal static void RetryPending()
        {
            if (PendingReveal.Count == 0)
            {
                return;
            }
            for (int i = PendingReveal.Count - 1; i >= 0; i--)
            {
                AxialI c = PendingReveal[i];
                if (TryRevealFow(c))
                {
                    PendingReveal.RemoveAt(i);
                    MFLog.Info(LogCat.Trade,"[Space] 星图格已揭示（补揭示）：" + SpaceCfg.Pos(c));
                }
            }
        }

        private static bool TryRevealFow(AxialI cell)
        {
            StarMapVisuals.RevealCell(cell, 0);
            return StarMapVisuals.IsCellRevealed(cell);
        }

        internal static bool RevealRandomSubCell()
        {
            SpaceZones z = StarMapVisuals.Zones;
            if (z == null || !z.valid || z.subCells.Count == 0)
            {
                Debug.LogWarning("[Space] 分区未就绪，星图数据暂时解不开（保留购买记录）");
                return false;
            }
            List<AxialI> pool = new List<AxialI>();
            for (int i = 0; i < z.subCells.Count; i++)
            {
                AxialI c = z.subCells[i];
                if (c == z.subRiftCell || Revealed.Contains(c))
                {
                    continue;
                }
                pool.Add(c);
            }
            if (pool.Count == 0)
            {
                Debug.LogWarning("[Space] 子图的格子都已解锁，不需要再买星图数据了");
                TradeUi.Notify("星图数据", "子图坐标已全部解锁");
                return false;
            }
            AxialI pick = pool[UnityEngine.Random.Range(0, pool.Count)];
            Reveal(pick);
            MFLog.Info(LogCat.Trade,"[Space] ★ 购买星图数据 → 随机解锁子图一格 " + SpaceCfg.Pos(pick)
                + "（已解锁 " + Revealed.Count + " 格，子图共 " + z.subCells.Count + " 格）");
            TradeUi.Notify("星图数据", "星图数据已解析，子图有一处星域被揭示（剩余未解锁 "
                + (pool.Count - 1) + " 格）。");
            StarMapVisuals.RefreshNow();
            return true;
        }

        internal static void Capture(List<int> qs, List<int> rs)
        {
            qs.Clear();
            rs.Clear();
            foreach (AxialI c in Revealed)
            {
                qs.Add(c.Q);
                rs.Add(c.R);
            }
        }

        internal static int Restore(List<int> qs, List<int> rs)
        {
            Revealed.Clear();
            if (qs == null || rs == null)
            {
                return 0;
            }
            int n = Mathf.Min(qs.Count, rs.Count);
            for (int i = 0; i < n; i++)
            {
                Revealed.Add(SpaceCfg.Mk(qs[i], rs[i]));
            }
            if (Revealed.Count > 0)
            {
                MFLog.Info(LogCat.Trade,"[Space] 恢复已解锁的子图坐标 " + Revealed.Count + " 格");
            }
            return Revealed.Count;
        }
    }
}
