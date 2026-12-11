// RecipeTuning.cs — 配方面板配置持久化与运行时覆盖（原始量算 ID，注册后改 kg / 耗时）

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace MoreFood_KFC
{
    [Serializable]
    public class RecipeTuningEntry
    {
        public string id;
        public int time;
        public float[][] inputs;
        public float[][] outputs;
    }

    [Serializable]
    public class RecipeTuningData
    {
        public int bulk = 1;
        public int bonusKcal;
        public List<RecipeTuningEntry> recipes = new List<RecipeTuningEntry>();
        // 食物品质：键是食物 ID，值 -1~6；只登记改过的食物，没改的沿用原版
        public Dictionary<string, int> foodQuality = new Dictionary<string, int>();
    }

    [Serializable]
    public class RecipeItemInfo
    {
        public string name;
        public float kcal;
    }

    [Serializable]
    public class RecipeItemsFile
    {
        public Dictionary<string, RecipeItemInfo> items;
    }

    internal class RecipeSnapshot
    {
        public string id;
        public string fab;
        public float time;
        public string[][] inputs;
        public float[][] inputsKg;
        public string[][] outputs;
        public float[][] outputsKg;
    }

    internal static class RecipeTuning
    {
        private const BindingFlags BF = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Dictionary<string, RecipeSnapshot> _originals = new Dictionary<string, RecipeSnapshot>();
        private static readonly Dictionary<string, RecipeSnapshot> _resolved = new Dictionary<string, RecipeSnapshot>();
        private static string _dir;
        private static RecipeTuningData _data;
        private static Dictionary<string, float> _kcal;
        private static Dictionary<string, string> _names;
        private static Dictionary<string, float> _kcalLive;
        private static readonly Dictionary<string, int> _qualityOrigin = new Dictionary<string, int>();
        private static long _stamp;

        internal static IEnumerable<RecipeSnapshot> Snapshots { get { return _originals.Values; } }

        // 全局批量倍数：所有配方统一按此倍数放大原版用量，不按配方单独保存
        internal static int Bulk { get { return Mathf.Clamp(Data.bulk, 1, 10); } }

        // 全局每份千卡偏移：所有食物产出统一加算
        internal static int BonusKcal { get { return Mathf.Clamp(Data.bonusKcal, 0, 2000); } }

        // 改全局值后立刻落盘并重算所有配方；值没变则什么都不做
        internal static void SetGlobals(int k, int bonus)
        {
            k = Mathf.Clamp(k, 1, 10);
            bonus = Mathf.Clamp(bonus, 0, 2000);
            if (Data.bulk == k && Data.bonusKcal == bonus) return;
            Data.bulk = k;
            Data.bonusKcal = bonus;
            Save();
            ApplyAll();
        }

        // 配置跟 DLL 同目录：<mod>/data/recipe_tuning.json
        private static string Dir
        {
            get
            {
                if (_dir == null)
                {
                    string loc = typeof(RecipeTuning).Assembly.Location;
                    _dir = string.IsNullOrEmpty(loc) ? null : Path.GetDirectoryName(loc);
                    if (string.IsNullOrEmpty(_dir)) _dir = Environment.CurrentDirectory;
                }
                return _dir;
            }
        }

        internal static string ConfigPath { get { return Path.Combine(Dir, "data", "recipe_tuning.json"); } }

        internal static RecipeTuningData Data
        {
            get
            {
                if (_data == null) Load();
                return _data;
            }
        }

        // 文件指纹：写入时间 + 长度，用来判断磁盘上的配置是否被外部改过
        private static long Stamp(string p)
        {
            try
            {
                if (!File.Exists(p)) return 0L;
                var fi = new FileInfo(p);
                return fi.LastWriteTimeUtc.Ticks ^ (fi.Length << 20);
            }
            catch { return 0L; }
        }

        internal static void Load()
        {
            _data = new RecipeTuningData();
            string p = ConfigPath;
            try
            {
                var d = ReadFile(p);
                if (d == null) d = ReadFile(p + ".bak");
                if (d != null && d.recipes != null) _data = d;
            }
            catch (Exception e) { MFLog.Exc(LogCat.Food, e, "[RecipeTuning] 读取配置失败，用默认"); }
            _stamp = Stamp(p);
        }

        private static RecipeTuningData ReadFile(string p)
        {
            if (!File.Exists(p)) return null;
            var d = JsonConvert.DeserializeObject<RecipeTuningData>(File.ReadAllText(p));
            return d != null && d.recipes != null ? d : null;
        }

        // 先写临时文件再替换，中途崩溃不会留下半截 json，上一版留 .bak
        internal static void Save()
        {
            string p = ConfigPath;
            try
            {
                string dir = Path.Combine(Dir, "data");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string tmp = p + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(Data, Formatting.Indented));
                if (File.Exists(p))
                {
                    try { File.Replace(tmp, p, p + ".bak"); }
                    catch
                    {
                        File.Copy(p, p + ".bak", true);
                        File.Delete(p);
                        File.Move(tmp, p);
                    }
                }
                else File.Move(tmp, p);
                _stamp = Stamp(p);
                MFLog.Info(LogCat.Food, "[RecipeTuning] 配置已保存: " + p);
            }
            catch (Exception e) { MFLog.Exc(LogCat.Food, e, "[RecipeTuning] 保存配置失败: " + p); }
        }

        // 打开面板前调用：磁盘配置比内存新就重新读，并立刻按新值覆盖配方
        internal static void ReloadIfChanged()
        {
            try
            {
                string p = ConfigPath;
                long s = Stamp(p);
                if (s == 0L || s == _stamp) return;
                Load();
                ApplyAll();
                MFLog.Info(LogCat.Food, "[RecipeTuning] 配置已更新，重新读取: " + p);
            }
            catch (Exception e) { MFLog.Exc(LogCat.Food, e, "[RecipeTuning] 重新读取配置失败"); }
        }

        internal static RecipeTuningEntry Get(string id, bool create)
        {
            var list = Data.recipes;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].id == id) return list[i];
            if (!create) return null;
            var e = new RecipeTuningEntry { id = id };
            list.Add(e);
            return e;
        }

        internal static bool IsModified(string id)
        {
            var e = Get(id, false);
            return e != null;
        }

        internal static void Reset(string id)
        {
            var list = Data.recipes;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].id == id) { list.RemoveAt(i); break; }
            ApplyTo(id);
            // 品质挂在食物上：重置这条配方时把它产出食物的品质也退回原版
            RecipeSnapshot snap;
            if (_originals.TryGetValue(id, out snap) && snap.outputs != null)
                for (int i = 0; i < snap.outputs.Length; i++)
                {
                    string[] row = snap.outputs[i];
                    if (row == null || row.Length == 0) continue;
                    EdiblesManager.FoodInfo fi;
                    if (!IsFood(row[0], out fi)) continue;
                    ResetQuality(row[0]);
                    break;
                }
        }

        private static void LoadItems()
        {
            _kcal = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            _names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string p = Path.Combine(Dir, "data", "recipe_items.json");
                if (!File.Exists(p))
                {
                    MFLog.Info(LogCat.Food, "[RecipeTuning] 没有物品缓存，纯靠运行时解析: " + p);
                    return;
                }
                MFLog.Info(LogCat.Food, "[RecipeTuning] 物品缓存: " + p);
                var f = JsonConvert.DeserializeObject<RecipeItemsFile>(File.ReadAllText(p));
                if (f == null || f.items == null) return;
                foreach (var kv in f.items)
                {
                    if (kv.Value == null) continue;
                    _kcal[kv.Key] = kv.Value.kcal;
                    _names[kv.Key] = kv.Value.name;
                }
            }
            catch (Exception e) { MFLog.Exc(LogCat.Food, e, "[RecipeTuning] 读取物品缓存失败"); }
        }

        internal static float KcalPerKg(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0f;
            if (_kcalLive == null) _kcalLive = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            float v;
            if (_kcalLive.TryGetValue(id, out v)) return v;
            v = ResolveKcal(id);
            _kcalLive[id] = v;
            return v;
        }

        // 热量以运行时食物表为准（食物定义可能已随 mod 更新变化），缓存文件只在运行时查不到时兜底
        // 原版 CaloriesPerUnit 是「卡/单位」，本项目一律用「千卡/千克」，差 1000 倍
        private static float ResolveKcal(string id)
        {
            float v;
            if (RuntimeKcal(id, out v)) return v;
            if (_kcal == null) LoadItems();
            return _kcal.TryGetValue(id, out v) ? v : 0f;
        }

        private static bool RuntimeKcal(string id, out float kcalPerKg)
        {
            kcalPerKg = 0f;
            try
            {
                var fi = EdiblesManager.GetFoodInfo(id);
                if (fi == null || !(fi.CaloriesPerUnit > 0f)) return false;
                kcalPerKg = fi.CaloriesPerUnit * 0.001f;
                return true;
            }
            catch { return false; }
        }

        // 只有食物（EdiblesManager 里有定义，含饮品）才有品质与热量偏移，元素、材料一律不动
        internal static bool IsFood(string id, out EdiblesManager.FoodInfo fi)
        {
            fi = null;
            if (string.IsNullOrEmpty(id)) return false;
            try { fi = EdiblesManager.GetFoodInfo(id); }
            catch { fi = null; }
            return fi != null;
        }

        // 面板显示用：改过的取配置值，没改的取运行时原值
        internal static int QualityOf(string foodId)
        {
            int q;
            if (Data.foodQuality != null && Data.foodQuality.TryGetValue(foodId, out q))
                return Mathf.Clamp(q, -1, 6);
            EdiblesManager.FoodInfo fi;
            return IsFood(foodId, out fi) ? fi.Quality : 0;
        }

        // 改一个食物的品质：先记下原值以便重置，再写运行时食物表；只改内存，落盘仍由面板保存
        internal static void SetQuality(string foodId, int q)
        {
            EdiblesManager.FoodInfo fi;
            if (!IsFood(foodId, out fi)) return;
            q = Mathf.Clamp(q, -1, 6);
            if (Data.foodQuality == null) Data.foodQuality = new Dictionary<string, int>();
            if (!_qualityOrigin.ContainsKey(foodId)) _qualityOrigin[foodId] = fi.Quality;
            Data.foodQuality[foodId] = q;
            fi.Quality = q;
        }

        // 恢复某食物的原版品质并从配置里删掉
        internal static void ResetQuality(string foodId)
        {
            if (Data.foodQuality != null) Data.foodQuality.Remove(foodId);
            EdiblesManager.FoodInfo fi;
            int q;
            if (IsFood(foodId, out fi) && _qualityOrigin.TryGetValue(foodId, out q)) fi.Quality = q;
        }

        // 配置里的品质每次重算都按运行时食物表重写一遍，读档/派生后不会丢
        private static void ApplyQualities()
        {
            var map = Data.foodQuality;
            if (map == null || map.Count == 0) return;
            foreach (var kv in map)
            {
                EdiblesManager.FoodInfo fi;
                if (!IsFood(kv.Key, out fi)) continue;
                if (!_qualityOrigin.ContainsKey(kv.Key)) _qualityOrigin[kv.Key] = fi.Quality;
                fi.Quality = Mathf.Clamp(kv.Value, -1, 6);
            }
        }

        internal static string NameOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return id;
            try
            {
                var fi = EdiblesManager.GetFoodInfo(id);
                if (fi != null && !string.IsNullOrEmpty(fi.Name)) return fi.Name;
            }
            catch { }
            if (_names == null) LoadItems();
            string v;
            return _names.TryGetValue(id, out v) ? v : id;
        }

        // 界面打开时打一行：热量有多少条来自运行时、多少条只能靠缓存，便于确认没在读过期数据
        internal static void LogKcalSources()
        {
            try
            {
                if (_kcal == null) LoadItems();
                int live = 0, cached = 0, none = 0;
                float tmp;
                foreach (var kv in _kcal)
                {
                    if (RuntimeKcal(kv.Key, out tmp)) live++;
                    else if (kv.Value > 0f) cached++;
                    else none++;
                }
                MFLog.Info(LogCat.Food, "[RecipeTuning] 热量来源 运行时=" + live
                    + " 缓存兜底=" + cached + " 无热量=" + none + " 配置=" + ConfigPath);
            }
            catch { }
        }

        internal static void OnBuilt(RecipeBuilder builder)
        {
            if (builder == null) return;
            var fabF = typeof(RecipeBuilder).GetField("_fab", BF);
            var inF = typeof(RecipeBuilder).GetField("_in", BF);
            var outF = typeof(RecipeBuilder).GetField("_out", BF);
            var timeF = typeof(RecipeBuilder).GetField("_time", BF);
            string fab = fabF != null ? fabF.GetValue(builder) as string : null;
            var inList = inF != null ? inF.GetValue(builder) as List<ComplexRecipe.RecipeElement> : null;
            var outList = outF != null ? outF.GetValue(builder) as List<ComplexRecipe.RecipeElement> : null;
            if (string.IsNullOrEmpty(fab) || inList == null || outList == null) return;
            var inArr = inList.ToArray();
            var outArr = outList.ToArray();
            string id = ComplexRecipeManager.MakeRecipeID(fab, inArr, outArr);
            var recipe = ComplexRecipeManager.Get().GetRecipe(id);
            if (recipe == null || recipe.ingredients == null || recipe.ingredients.Length == 0) return;
            // id 由机器 + 原料 + 产出算出来，能查到就是这条配方；派生过的实例元素不是同一份，不能靠引用相等跳过
            Record(id, fab, inArr, outArr, timeF != null ? (float)timeF.GetValue(builder) : 0f);
            ApplyTo(id);
        }

        private static void Record(string id, string fab, ComplexRecipe.RecipeElement[] inArr,
            ComplexRecipe.RecipeElement[] outArr, float time)
        {
            if (_originals.ContainsKey(id)) return;
            var s = new RecipeSnapshot
            {
                id = id,
                fab = fab,
                time = time,
                inputs = new string[inArr.Length][],
                inputsKg = new float[inArr.Length][],
                outputs = new string[outArr.Length][],
                outputsKg = new float[outArr.Length][]
            };
            for (int i = 0; i < inArr.Length; i++)
            {
                s.inputs[i] = IdsOf(inArr[i]);
                s.inputsKg[i] = KgOf(inArr[i]);
            }
            for (int i = 0; i < outArr.Length; i++)
            {
                s.outputs[i] = IdsOf(outArr[i]);
                s.outputsKg[i] = KgOf(outArr[i]);
            }
            _originals[id] = s;
            _resolved.Clear();
        }

        private static string[] IdsOf(ComplexRecipe.RecipeElement el)
        {
            if (el.possibleMaterials != null && el.possibleMaterials.Length > 0)
            {
                var r = new string[el.possibleMaterials.Length];
                for (int i = 0; i < r.Length; i++) r[i] = el.possibleMaterials[i].Name;
                return r;
            }
            return new string[] { el.material.Name };
        }

        private static float[] KgOf(ComplexRecipe.RecipeElement el)
        {
            if (el.possibleMaterialAmounts != null && el.possibleMaterialAmounts.Length > 0)
                return (float[])el.possibleMaterialAmounts.Clone();
            return new float[] { el.amount };
        }

        internal static void ApplyTo(string id)
        {
            RecipeSnapshot snap;
            if (!_originals.TryGetValue(id, out snap)) return;
            var targets = TargetsFor(snap);
            if (targets.Count == 0) return;
            var e = Get(id, false);
            int k = Bulk;
            int bonus = BonusKcal;
            for (int i = 0; i < targets.Count; i++) ApplyOne(targets[i], snap, e, k, bonus);
        }

        // 要写的所有实例：同 id 的普通配方 + 结构一致的任选配方派生实例
        // 派生会为每条配方另 new 一套 RecipeElement，且任选派生后 material 换成具体物质、id 随之改变
        // 只按 id 找会漏掉任选配方，只改原始实例则等于没改真正被烹饪读取的那份
        private static List<ComplexRecipe> TargetsFor(RecipeSnapshot snap)
        {
            var list = new List<ComplexRecipe>(4);
            try
            {
                var all = ComplexRecipeManager.Get().recipes;
                if (all != null)
                    for (int i = 0; i < all.Count; i++)
                    {
                        var r = all[i];
                        if (r == null) continue;
                        if (r.id == snap.id || Matches(r, snap)) AddOnce(list, r);
                    }
            }
            catch { }
            try
            {
                var f = typeof(ComplexRecipeManager).GetField("preProcessRecipes", BF);
                var set = f != null ? f.GetValue(ComplexRecipeManager.Get()) as System.Collections.IEnumerable : null;
                if (set != null)
                    foreach (object o in set)
                    {
                        var r = o as ComplexRecipe;
                        if (r != null && r.id == snap.id) AddOnce(list, r);
                    }
            }
            catch { }
            return list;
        }

        private static void AddOnce(List<ComplexRecipe> list, ComplexRecipe r)
        {
            for (int i = 0; i < list.Count; i++)
                if (object.ReferenceEquals(list[i], r)) return;
            list.Add(r);
        }

        // 结构匹配：同一台机器 + 原料/产出的候选集合完全一致
        private static bool Matches(ComplexRecipe r, RecipeSnapshot s)
        {
            if (r.ingredients == null || r.results == null
                || r.ingredients.Length != s.inputs.Length || r.results.Length != s.outputs.Length) return false;
            if (!string.IsNullOrEmpty(s.fab))
            {
                if (r.fabricators == null) return false;
                bool fab = false;
                for (int i = 0; i < r.fabricators.Count; i++)
                    if (r.fabricators[i].Name == s.fab) { fab = true; break; }
                if (!fab) return false;
            }
            for (int i = 0; i < s.inputs.Length; i++)
                if (!SameCandidates(r.ingredients[i], s.inputs[i])) return false;
            for (int i = 0; i < s.outputs.Length; i++)
                if (!SameCandidates(r.results[i], s.outputs[i])) return false;
            return true;
        }

        // 候选集合比对：原始实例带整组候选，派生实例只剩具体物质，两种都要认
        private static bool SameCandidates(ComplexRecipe.RecipeElement el, string[] ids)
        {
            if (el == null || ids == null || ids.Length == 0) return false;
            if (el.possibleMaterials == null || el.possibleMaterials.Length == 0)
                return Has(ids, el.material.Name);
            for (int i = 0; i < el.possibleMaterials.Length; i++)
                if (!Has(ids, el.possibleMaterials[i].Name)) return false;
            return true;
        }

        private static bool Has(string[] ids, string name)
        {
            if (ids == null || ids.Length == 0) return false;
            for (int i = 0; i < ids.Length; i++)
                if (ids[i] == name) return true;
            return false;
        }

        // 该元素实际对应哪个候选、多少千克：保存值优先，0 或非法回落到原始量
        private static float KgFor(ComplexRecipe.RecipeElement el, string[] ids, float[] saved, float[] origin)
        {
            int idx = IndexIn(ids, el.material.Name);
            if (idx < 0) idx = 0;
            float v = saved != null && idx < saved.Length ? saved[idx] : 0f;
            if (v <= RecipeTuningMath.Eps && origin != null && idx < origin.Length) v = origin[idx];
            return v < 0f ? 0f : v;
        }

        private static int IndexIn(string[] ids, string name)
        {
            if (ids == null) return -1;
            for (int i = 0; i < ids.Length; i++)
                if (ids[i] == name) return i;
            return -1;
        }

        // 产物 id：任选产物拿到的是 Tag.None，热量要按第一个候选算
        private static string ResultId(ComplexRecipe.RecipeElement el)
        {
            if (el.possibleMaterials != null && el.possibleMaterials.Length > 0)
                return el.possibleMaterials[0].Name;
            return el.material.Name;
        }

        // 任选元素整组同步：按候选名逐个对保存值，派生实例只剩单个候选时也能同步
        // 原版把替换列表和 amount 当同一份数据用，两边不一致就会一边翻倍一边不翻
        private static void SyncPossible(ComplexRecipe.RecipeElement el, string[] ids,
            float[] saved, float[] origin, int k)
        {
            if (el.possibleMaterials == null || el.possibleMaterialAmounts == null) return;
            int n = Math.Min(el.possibleMaterials.Length, el.possibleMaterialAmounts.Length);
            for (int j = 0; j < n; j++)
            {
                int idx = IndexIn(ids, el.possibleMaterials[j].Name);
                if (idx < 0) continue;
                float v = saved != null && idx < saved.Length ? saved[idx] : 0f;
                if (v <= RecipeTuningMath.Eps && origin != null && idx < origin.Length) v = origin[idx];
                if (v > RecipeTuningMath.Eps) el.possibleMaterialAmounts[j] = v * k;
            }
        }

        private static void ApplyOne(ComplexRecipe recipe, RecipeSnapshot snap, RecipeTuningEntry e, int k, int bonus)
        {
            if (recipe == null || recipe.ingredients == null || recipe.results == null) return;

            for (int i = 0; i < recipe.ingredients.Length && i < snap.inputs.Length; i++)
            {
                var el = recipe.ingredients[i];
                float[] saved = Pick(e != null ? e.inputs : null, i, snap.inputsKg[i]);
                float[] origin = snap.inputsKg[i];
                SyncPossible(el, snap.inputs[i], saved, origin, k);
                el.amount = Mathf.Max(0f, KgFor(el, snap.inputs[i], saved, origin)) * k;
            }

            for (int i = 0; i < recipe.results.Length && i < snap.outputs.Length; i++)
            {
                var el = recipe.results[i];
                float[] saved = Pick(e != null ? e.outputs : null, i, snap.outputsKg[i]);
                float[] origin = snap.outputsKg[i];
                // 热量偏移只对食物生效：元素、材料没有可换算的千卡密度，一律不偏移
                float extra = 0f;
                EdiblesManager.FoodInfo fi;
                if (IsFood(ResultId(el), out fi) && fi.CaloriesPerUnit > 0f)
                    extra = bonus / (fi.CaloriesPerUnit * 0.001f);
                SyncPossible(el, snap.outputs[i], saved, origin, k);
                el.amount = Mathf.Max(0f, KgFor(el, snap.outputs[i], saved, origin)) * k + extra * k;
            }

            recipe.time = e != null && e.time > 0 ? e.time : snap.time;
        }

        // 写入后回读：把改过配置的配方在实机里的用量打进日志，k 没落到原料上能直接看出来
        internal static void VerifyConfigured()
        {
            try
            {
                var list = Data.recipes;
                int shown = 0;
                for (int n = 0; n < list.Count && shown < 8; n++)
                {
                    var e = list[n];
                    if (e == null || string.IsNullOrEmpty(e.id)) continue;
                    RecipeSnapshot snap;
                    if (!_originals.TryGetValue(e.id, out snap)) continue;
                    shown++;
                    var targets = TargetsFor(snap);
                    if (targets.Count == 0)
                    {
                        MFLog.Info(LogCat.Food, "[RecipeTuning] 核对 " + e.id + " 未命中实机配方");
                        continue;
                    }
                    for (int t = 0; t < targets.Count; t++)
                        MFLog.Info(LogCat.Food, "[RecipeTuning] 核对 " + e.id + " 实例" + t
                            + " k=" + Bulk
                            + " 配置原料=" + Fmt(e.inputs)
                            + " 实机原料=" + Amounts(targets[t].ingredients)
                            + " 实机产出=" + Amounts(targets[t].results));
                }
            }
            catch (Exception ex) { MFLog.Exc(LogCat.Food, ex, "[RecipeTuning] 回读校验失败"); }
        }

        private static string Fmt(float[][] src)
        {
            if (src == null) return "-";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < src.Length; i++)
            {
                if (i > 0) sb.Append(" + ");
                if (src[i] == null) { sb.Append("-"); continue; }
                for (int j = 0; j < src[i].Length; j++)
                {
                    if (j > 0) sb.Append("/");
                    sb.Append(RecipeTuningMath.Fmt(src[i][j]));
                }
            }
            return sb.ToString();
        }

        internal static string Amounts(ComplexRecipe.RecipeElement[] arr)
        {
            if (arr == null) return "-";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < arr.Length; i++)
            {
                if (i > 0) sb.Append(" + ");
                sb.Append(arr[i].material.Name).Append(' ').Append(RecipeTuningMath.Fmt(arr[i].amount));
            }
            return sb.ToString();
        }

        // 按实例找快照：id 直接命中，派生后 id 变了则按结构匹配；结果按 id 缓存，避免每次开工都扫全表
        private static RecipeSnapshot Resolve(ComplexRecipe r)
        {
            if (r == null) return null;
            RecipeSnapshot snap;
            string key = r.id ?? "";
            if (_resolved.TryGetValue(key, out snap)) return snap;
            if (!string.IsNullOrEmpty(r.id)) _originals.TryGetValue(r.id, out snap);
            if (snap == null)
                foreach (var kv in _originals)
                {
                    if (!Matches(r, kv.Value)) continue;
                    snap = kv.Value;
                    break;
                }
            _resolved[key] = snap;
            return snap;
        }

        // 单条实例按快照重写：幂等（每次都按原始量 × k 重算），可以反复调用
        internal static bool ApplyRecipe(ComplexRecipe r)
        {
            var snap = Resolve(r);
            if (snap == null) return false;
            ApplyOne(r, snap, Get(snap.id, false), Bulk, BonusKcal);
            return true;
        }

        // 工作台自己持有的那份配方列表：机器读的是它，不是配方管理器里的副本，逐条写一遍
        internal static int ApplyFabricator(ComplexFabricator fab)
        {
            if (fab == null) return 0;
            var listF = typeof(ComplexFabricator).GetField("recipe_list", BF);
            var arr = listF != null ? listF.GetValue(fab) as ComplexRecipe[] : null;
            if (arr == null) return 0;
            int n = 0;
            for (int i = 0; i < arr.Length; i++)
                if (ApplyRecipe(arr[i])) n++;
            return n;
        }

        // 开工前核对：机器即将消耗的那条实例到底是多少，和配方管理器里的实例是不是同一个对象
        internal static void LogOrder(ComplexFabricator fab)
        {
            try
            {
                var listF = typeof(ComplexFabricator).GetField("recipe_list", BF);
                var idxF = typeof(ComplexFabricator).GetField("workingOrderIdx", BF);
                if (listF == null || idxF == null) return;
                var arr = listF.GetValue(fab) as ComplexRecipe[];
                int idx = (int)idxF.GetValue(fab);
                if (arr == null || idx < 0 || idx >= arr.Length) return;
                var r = arr[idx];
                if (r == null || Resolve(r) == null) return;
                var mgr = ComplexRecipeManager.Get().GetRecipe(r.id);
                MFLog.Info(LogCat.Food, "[RecipeTuning] 开工 " + r.id + " k=" + Bulk
                    + " 实际消耗=" + Amounts(r.ingredients) + " 实际产出=" + Amounts(r.results)
                    + " 机器实例=" + r.GetHashCode()
                    + " 管理器实例=" + (mgr != null ? mgr.GetHashCode() : 0)
                    + " 同一对象=" + object.ReferenceEquals(r, mgr));
            }
            catch (Exception e) { MFLog.Exc(LogCat.Food, e, "[RecipeTuning] 开工核对失败"); }
        }

        // 全局值对所有已登记的配方生效（不只是改过份数的那几条）
        internal static void ApplyAll()
        {
            ApplyQualities();
            var ids = new List<string>(_originals.Keys);
            if (ids.Count == 0) return;
            for (int i = 0; i < ids.Count; i++) ApplyTo(ids[i]);
            // 打一条可对照的实证：面板上 k 是多少，配方里的实际用量就必须是多少
            var sample = TargetsFor(_originals[ids[0]]);
            float kg = sample.Count > 0 && sample[0].ingredients != null && sample[0].ingredients.Length > 0
                ? sample[0].ingredients[0].amount : -1f;
            MFLog.Info(LogCat.Food, "[RecipeTuning] 重算 " + ids.Count + " 条配方 k=" + Bulk
                + " 偏移=" + BonusKcal + " 品质=" + (Data.foodQuality != null ? Data.foodQuality.Count : 0)
                + " 示例 id=" + ids[0] + " 原料0=" + kg
                + " 命中实例=" + sample.Count);
        }

        // 配方表 PostProcess 会按替换组合重新派生一遍元素，派生完必须再写一次，否则又是原始量
        internal static void ApplyAfterPostProcess()
        {
            int n = _originals.Count;
            if (n == 0) return;
            ApplyAll();
            VerifyConfigured();
            MFLog.Info(LogCat.Food, "[RecipeTuning] 配方派生完成，已重新应用 " + n + " 条");
        }

        private static float[] Pick(float[][] src, int i, float[] fallback)
        {
            if (src != null && i < src.Length && src[i] != null && src[i].Length > 0) return src[i];
            return fallback;
        }
    }

    [HarmonyPatch(typeof(RecipeBuilder), "Build")]
    internal static class RecipeBuilderBuildPatch
    {
        private static void Postfix(RecipeBuilder __instance)
        {
            try { RecipeTuning.OnBuilt(__instance); }
            catch (Exception e) { MFLog.HotFail("recipeTuning.build", e); }
        }
    }

    [HarmonyPatch(typeof(ComplexRecipeManager), "PostProcess")]
    internal static class ComplexRecipePostProcessPatch
    {
        private static void Postfix()
        {
            try { RecipeTuning.ApplyAfterPostProcess(); }
            catch (Exception e) { MFLog.HotFail("recipeTuning.postProcess", e); }
        }
    }

    // 开工前把这条实例按配置重写一次：工作台持有的是它自己那份引用，写在这里才等于实机生效
    [HarmonyPatch(typeof(ComplexFabricator), "StartWorkingOrder")]
    internal static class ComplexFabricatorStartOrderPatch
    {
        private static void Prefix(ComplexFabricator __instance)
        {
            try
            {
                var listF = typeof(ComplexFabricator).GetField("recipe_list",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var idxF = typeof(ComplexFabricator).GetField("workingOrderIdx",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (listF == null || idxF == null) return;
                var arr = listF.GetValue(__instance) as ComplexRecipe[];
                int idx = (int)idxF.GetValue(__instance);
                if (arr == null || idx < 0 || idx >= arr.Length) return;
                RecipeTuning.ApplyRecipe(arr[idx]);
                RecipeTuning.LogOrder(__instance);
            }
            catch (Exception e) { MFLog.HotFail("recipeTuning.startOrder", e); }
        }
    }

    // 机器建好时把它的配方表整体按配置重写，防止建筑用的是建好那一刻的旧值
    [HarmonyPatch(typeof(ComplexFabricator), "OnPrefabInit")]
    internal static class ComplexFabricatorPrefabPatch
    {
        private static void Postfix(ComplexFabricator __instance)
        {
            try { RecipeTuning.ApplyFabricator(__instance); }
            catch (Exception e) { MFLog.HotFail("recipeTuning.prefabInit", e); }
        }
    }

    // 排队/换单时按配方重新核算要预留的原料
    [HarmonyPatch(typeof(ComplexFabricator), "UpdateOpenOrders")]
    internal static class ComplexFabricatorOrdersPatch
    {
        private static void Prefix(ComplexFabricator __instance)
        {
            try { RecipeTuning.ApplyFabricator(__instance); }
            catch (Exception e) { MFLog.HotFail("recipeTuning.orders", e); }
        }
    }

    // 真正把原料搬进机器的那一步：先写一遍再让它搬，吃进去的一定是 k 后的量
    [HarmonyPatch(typeof(ComplexFabricator), "TransferCurrentRecipeIngredientsForBuild")]
    internal static class ComplexFabricatorTransferPatch
    {
        private static void Prefix(ComplexFabricator __instance)
        {
            try
            {
                var listF = typeof(ComplexFabricator).GetField("recipe_list",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var idxF = typeof(ComplexFabricator).GetField("workingOrderIdx",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (listF == null || idxF == null) return;
                var arr = listF.GetValue(__instance) as ComplexRecipe[];
                int idx = (int)idxF.GetValue(__instance);
                if (arr == null || idx < 0 || idx >= arr.Length) return;
                var r = arr[idx];
                if (r == null) return;
                if (!RecipeTuning.ApplyRecipe(r)) return;
                MFLog.Info(LogCat.Food, "[RecipeTuning] 搬运前 " + r.id
                    + " 消耗=" + RecipeTuning.Amounts(r.ingredients));
            }
            catch (Exception e) { MFLog.HotFail("recipeTuning.transfer", e); }
        }
    }
}
