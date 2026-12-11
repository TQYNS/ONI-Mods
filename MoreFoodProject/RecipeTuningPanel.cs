// RecipeTuningPanel.cs — 配方面板：全局批量/偏移条 + 左侧分类列表 + 右侧每条配方详情

using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MoreFood_KFC
{
    internal static class RecipeTuningPanel
    {
        private const float WinW = 869f;
        private const float WinH = 777f;

        // 面板配色：底色 / 分区 / 按钮 / 标题，分区之间用亮边区分
        private static readonly Color ColPanel = new Color(0.196f, 0.212f, 0.259f, 1f);
        private static readonly Color ColZone = new Color(0.260f, 0.279f, 0.396f, 1f);
        private static readonly Color ColBtn = new Color(0.345f, 0.373f, 0.478f, 1f);
        private static readonly Color ColTitle = new Color(0.498f, 0.239f, 0.369f, 1f);
        private static readonly Color ColCell = new Color(0.148f, 0.163f, 0.208f, 1f);
        private static readonly Color ColGlobal = new Color(0.176f, 0.192f, 0.243f, 1f);
        private static readonly Color ColEdge = new Color(0.560f, 0.600f, 0.720f, 0.62f);
        private static readonly Color ColEdgeStrong = new Color(0.640f, 0.680f, 0.800f, 0.90f);
        private static readonly Color ColText = new Color(0.937f, 0.945f, 0.960f, 1f);
        private static readonly Color ColDim = new Color(0.760f, 0.780f, 0.830f, 1f);
        private static readonly Color ColKey = new Color(0.500f, 0.850f, 0.930f, 1f);

        private const float TitleH = 30f;
        private const float GlobalH = 38f;
        private const float Margin = 10f;
        private const float Gap = 9f;
        private const float BodyY = 76f;
        private const float BodyH = WinH - BodyY - Margin;
        private const float ListW = 400f;
        private const float DetX = Margin + ListW + Gap;
        private const float DetW = WinW - DetX - Margin;

        // 左侧列表：每页 18 条，行高压缩到 30 保证整页放得下
        private const float ListRowH = 30f;
        private const float ListRowGap = 2f;
        private const int PerPage = 18;

        // 右侧详情列：所有行共用同一套横坐标，保证对齐
        private const float DetPad = 12f;
        private const float IconS = 26f;
        private const float NameX = DetPad + IconS + 6f;
        private const float NameW = 152f;
        private const float KgX = NameX + NameW + 8f;
        private const float KgW = 86f;
        private const float KcalX = KgX + KgW + 8f;
        private const float KcalW = DetW - KcalX - DetPad;

        // 产物分类：0 食物、1 饮品、2 其他
        private static readonly string[] DrinkKeys =
        {
            "soda", "coffee", "espresso", "mocha", "wine", "beer", "ale",
            "brandy", "rum", "vodka", "moutai", "gruit", "brew", "tea", "juice", "drink"
        };

        private static readonly string[] ClockSprites =
        {
            "icon_clock", "clock"
        };

        private static GameObject _root;
        private static GameObject _menuCanvas;
        private static RectTransform _win;
        private static RectTransform _list;
        private static RectTransform _det;
        private static TMP_FontAsset _font;
        private static bool _fontScanned;
        private static Sprite _clockSprite;
        private static bool _clockScanned;

        private static readonly List<RecipeSnapshot> _listData = new List<RecipeSnapshot>();
        private static string _query = "";
        private static int _page;
        private static RecipeSnapshot _cur;
        private static bool _searchDirty;
        private static readonly List<TuneInput> _inputs = new List<TuneInput>();
        private static readonly List<GroupRow> _groups = new List<GroupRow>();
        private static readonly Dictionary<string, TextMeshProUGUI> _heads = new Dictionary<string, TextMeshProUGUI>();
        private static float[][] _editIn;
        private static float[][] _editOut;
        private static int _tmpBulk = 1;
        private static int _tmpBonus;
        private static int _tmpTime = 1;
        private static int _tmpQuality;

        internal static void Open(Transform host)
        {
            if (host == null || _root != null) return;
            try { Build(host); }
            catch (Exception e)
            {
                MFLog.Exc(LogCat.UI, e, "[RecipeTuning] 打开面板失败");
                Close();
            }
        }

        // 选项页入口：始终自建全屏 Canvas，避免借用别的界面时锚点偏移
        internal static void OpenFromMenu()
        {
            if (_root != null) return;
            try
            {
                _menuCanvas = new GameObject("MoreFood_RecipeTuning_Canvas",
                    typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                var cv = _menuCanvas.GetComponent<Canvas>();
                cv.renderMode = RenderMode.ScreenSpaceOverlay;
                cv.sortingOrder = 30000;
                var scaler = _menuCanvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }
            catch (Exception e)
            {
                MFLog.Exc(LogCat.UI, e, "[RecipeTuning] 建独立 Canvas 失败");
                return;
            }
            Open(_menuCanvas.transform);
        }

        internal static void Close()
        {
            TuneInput.Active = null;
            ClearInputs();
            _cur = null;
            if (_root != null)
            {
                try { UnityEngine.Object.Destroy(_root); }
                catch (Exception e) { MFLog.Exc(LogCat.UI, e, "[RecipeTuning] 关闭面板失败"); }
                _root = null;
            }
            if (_menuCanvas != null)
            {
                try { UnityEngine.Object.Destroy(_menuCanvas); }
                catch (Exception e) { MFLog.Exc(LogCat.UI, e, "[RecipeTuning] 关闭独立 Canvas 失败"); }
                _menuCanvas = null;
            }
        }

        internal static bool HandleEscape()
        {
            if (_root == null) return false;
            var active = TuneInput.Active;
            TuneInput.Active = null;
            if (active != null)
            {
                try { active.DeactivateInputField(); }
                catch { }
                return true;
            }
            if (_cur != null) { _cur = null; RenderDetail(); RebuildList(); return true; }
            Close();
            return true;
        }

        // 窗口中心对齐父区域中心：锚点、轴心、尺寸、缩放一次写死，之后不再干预
        internal static void SnapCenter()
        {
            if (_win == null) return;
            try
            {
                _win.anchorMin = new Vector2(0.5f, 0.5f);
                _win.anchorMax = new Vector2(0.5f, 0.5f);
                _win.pivot = new Vector2(0.5f, 0.5f);
                _win.sizeDelta = new Vector2(WinW, WinH);
                _win.localRotation = Quaternion.identity;
                FitToScreen(_win.gameObject);
                _win.anchoredPosition = Vector2.zero;
            }
            catch (Exception e) { MFLog.Exc(LogCat.UI, e, "[RecipeTuning] 居中吸附失败"); }
        }

        // 点输入框外失焦；搜索延迟到无焦点时刷新，避免点击行被重建打断
        internal static void Tick()
        {
            if (_root == null) return;
            if (TuneInput.Active != null && Input.GetMouseButtonDown(0))
            {
                var rt = TuneInput.Active.GetComponent<RectTransform>();
                bool inside = rt != null && RectTransformUtility.RectangleContainsScreenPoint(
                    rt, Input.mousePosition, null);
                if (!inside)
                {
                    var f = TuneInput.Active;
                    TuneInput.Active = null;
                    try { f.DeactivateInputField(); } catch { }
                }
            }
            if (_searchDirty && TuneInput.Active == null && !Input.GetMouseButton(0))
            {
                _searchDirty = false;
                _page = 0;
                RebuildList();
            }
        }

        private static void Build(Transform host)
        {
            // 开面板前先对齐磁盘配置与热量来源，避免界面显示的是过期数据
            RecipeTuning.ReloadIfChanged();
            // 再把当前配置整体写回一次配方：面板永远是实机状态的对齐点，避免中途被派生覆盖
            RecipeTuning.ApplyAll();
            RecipeTuning.VerifyConfigured();
            RecipeTuning.LogKcalSources();
            _root = EventUiKit.MakeNode("MoreFood_RecipeTuning", host);
            EventUiKit.Stretch(_root);
            var dim = _root.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.65f);
            dim.raycastTarget = true;
            _root.AddComponent<RecipeTuningBackdropClose>();

            GameObject win = EventUiKit.MakeNode("Window", _root.transform);
            EventUiKit.CenterOnScreen(win, WinW, WinH);
            _win = win.transform as RectTransform;
            _root.GetComponent<RecipeTuningBackdropClose>().window = _win;

            Image bg = Solid("Panel", _win, 0f, 0f, WinW, WinH, ColPanel);
            bg.raycastTarget = true;
            Edge(bg.gameObject, ColEdgeStrong, 1);

            _tmpBulk = RecipeTuning.Bulk;
            _tmpBonus = RecipeTuning.BonusKcal;

            Image bar = Solid("Title", _win, 0f, 0f, WinW, TitleH, ColTitle);
            bar.raycastTarget = true;
            PutText("TitleText", _win, "配方设置", ColText, 17f,
                TextAlignmentOptions.MidlineLeft, Margin + 4f, 0f, 300f, TitleH);
            MakeXButton("Close", _win, WinW - Margin - 26f, 2f, 26f, 26f);
            Solid("TitleSep", _win, 0f, TitleH, WinW, 1f, ColEdgeStrong);

            BuildGlobalBar();
            Solid("GlobalSep", _win, 0f, TitleH + GlobalH, WinW, 1f, ColEdgeStrong);
            GameObject listGo = EventUiKit.MakeNode("ObjectList", _win);
            _list = EventUiKit.Place(listGo, Margin, BodyY, ListW, BodyH);
            Image listBg = Solid("ListBg", _list, 0f, 0f, ListW, BodyH, ColZone);
            listBg.raycastTarget = true;
            Edge(listBg.gameObject, ColEdgeStrong, 1);

            GameObject detGo = EventUiKit.MakeNode("ItemInfo", _win);
            _det = EventUiKit.Place(detGo, DetX, BodyY, DetW, BodyH);
            Image detBg = Solid("DetBg", _det, 0f, 0f, DetW, BodyH, ColZone);
            detBg.raycastTarget = true;
            Edge(detBg.gameObject, ColEdgeStrong, 1);

            _root.AddComponent<RecipeTuningEsc>();
            _root.AddComponent<RecipeTuningShell>();
            TuneInput.ResetDiag();
            _query = "";
            _page = 0;
            _cur = null;
            RebuildList();
            RenderDetail();
            SnapCenter();
        }

        // 全局条：批量倍数与每份偏移对全部配方生效，只在这里出现一次
        private static void BuildGlobalBar()
        {
            Image strip = Solid("GlobalBar", _win, 0f, TitleH, WinW, GlobalH, ColGlobal);
            strip.raycastTarget = true;

            PutText("GlobalBulkLabel", _win, "全局批量", ColDim, 14f,
                TextAlignmentOptions.MidlineLeft, Margin + 4f, TitleH, 64f, GlobalH);
            System.Action<string> setBulk = delegate (string v)
            {
                _tmpBulk = RecipeTuningMath.K(v, _tmpBulk);
                RecipeTuning.SetGlobals(_tmpBulk, _tmpBonus);
                RefreshAllHeadings();
            };
            var gk = TuneInput.Make(_win, "GlobalBulk", _tmpBulk.ToString(), 80f, TitleH + 6f, 52f, 26f,
                Font(), setBulk, setBulk, null);
            gk.normalize = delegate { return _tmpBulk.ToString(); };

            PutText("GlobalBonusLabel", _win, "每份偏移", ColDim, 14f,
                TextAlignmentOptions.MidlineLeft, 142f, TitleH, 64f, GlobalH);
            System.Action<string> setBonus = delegate (string v)
            {
                _tmpBonus = RecipeTuningMath.Bonus(v, _tmpBonus);
                RecipeTuning.SetGlobals(_tmpBulk, _tmpBonus);
                RefreshAllHeadings();
            };
            var gb = TuneInput.Make(_win, "GlobalBonus", _tmpBonus.ToString(), 208f, TitleH + 6f, 72f, 26f,
                Font(), setBonus, setBonus, null);
            gb.normalize = delegate { return _tmpBonus.ToString(); };

            PutText("GlobalHint", _win, "千卡 · 应用于全部配方", ColDim, 12f,
                TextAlignmentOptions.MidlineLeft, 288f, TitleH, 200f, GlobalH);
        }

        private static void ClearInputs()
        {
            _inputs.Clear();
            _groups.Clear();
            _heads.Clear();
        }

        private static void ClearChildren(Transform t)
        {
            if (t == null) return;
            for (int i = t.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        private static void RebuildList()
        {
            if (_list == null) return;
            ClearChildren(_list);
            _inputs.Clear();
            _listData.Clear();
            foreach (var s in RecipeTuning.Snapshots) _listData.Add(s);
            string q = _query != null ? _query.Trim().ToLowerInvariant() : "";
            if (q.Length > 0)
            {
                var filtered = new List<RecipeSnapshot>();
                for (int i = 0; i < _listData.Count; i++)
                    if (Match(_listData[i], q)) filtered.Add(_listData[i]);
                _listData.Clear();
                _listData.AddRange(filtered);
            }
            _listData.Sort(CompareRecipe);
            int maxPage = Mathf.Max(1, Mathf.CeilToInt(_listData.Count / (float)PerPage));
            _page = Mathf.Clamp(_page, 0, maxPage - 1);

            PutText("SearchLabel", _list, "搜索", ColDim, 14f,
                TextAlignmentOptions.MidlineLeft, DetPad, 4f, 40f, 30f);
            System.Action<string> setQuery = delegate (string v) { _query = v; _searchDirty = true; };
            TuneInput.Make(_list, "Search", _query, DetPad + 44f, 4f, ListW - DetPad * 2 - 44f, 30f,
                Font(), setQuery, setQuery, _inputs);

            int start = _page * PerPage;
            float y = 42f;
            for (int i = 0; i < PerPage; i++)
            {
                int idx = start + i;
                if (idx >= _listData.Count) break;
                var s = _listData[idx];
                bool selected = _cur != null && s.id == _cur.id;
                ListRow(_list, "Row" + i, s, y, selected, delegate { Select(s); });
                y += ListRowH + ListRowGap;
            }
            if (_listData.Count == 0)
                PutText("Empty", _list, "无匹配配方", ColDim, 16f,
                    TextAlignmentOptions.MidlineLeft, DetPad, 60f, ListW - DetPad * 2f, 34f);

            float by = BodyH - 40f;
            MakeButton("Prev", _list, "上一页", DetPad, by, 88f, 30f,
                delegate { if (_page > 0) { _page--; RebuildList(); } });
            PutText("Page", _list, (_page + 1) + " / " + maxPage + "  ·  共 " + _listData.Count + " 条",
                ColDim, 13f, TextAlignmentOptions.Center, DetPad + 92f, by, ListW - DetPad * 2 - 184f, 30f);
            MakeButton("Next", _list, "下一页", ListW - DetPad - 88f, by, 88f, 30f,
                delegate { if (_page < maxPage - 1) { _page++; RebuildList(); } });
        }

        // 食物在前、饮品居中、其余物品最后；同类按产物中文名排序
        private static int CompareRecipe(RecipeSnapshot a, RecipeSnapshot b)
        {
            int ca = CatRank(a), cb = CatRank(b);
            if (ca != cb) return ca.CompareTo(cb);
            return string.Compare(OutName(a), OutName(b), StringComparison.CurrentCulture);
        }

        private static int CatRank(RecipeSnapshot s)
        {
            string id = OutId(s);
            if (id == null) return 2;
            if (IsDrink(id)) return 1;
            return RecipeTuning.KcalPerKg(id) > 0f ? 0 : 2;
        }

        private static bool IsDrink(string id)
        {
            try
            {
                if (Drinks.ItemTable.ContainsKey(new Tag(id))) return true;
            }
            catch { }
            string low = id.ToLowerInvariant();
            for (int i = 0; i < DrinkKeys.Length; i++)
                if (low.Contains(DrinkKeys[i])) return true;
            return false;
        }

        private static string OutId(RecipeSnapshot s)
        {
            if (s.outputs == null || s.outputs.Length == 0 || s.outputs[0].Length == 0) return null;
            return s.outputs[0][0];
        }

        private static bool Match(RecipeSnapshot s, string q)
        {
            if (OutName(s).ToLowerInvariant().Contains(q)) return true;
            for (int i = 0; i < s.outputs.Length; i++)
                for (int j = 0; j < s.outputs[i].Length; j++)
                    if (s.outputs[i][j] != null && s.outputs[i][j].ToLowerInvariant().Contains(q)) return true;
            for (int i = 0; i < s.inputs.Length; i++)
                for (int j = 0; j < s.inputs[i].Length; j++)
                    if (s.inputs[i][j] != null && s.inputs[i][j].ToLowerInvariant().Contains(q)) return true;
            return false;
        }

        private static string OutName(RecipeSnapshot s)
        {
            string id = OutId(s);
            return id != null ? RecipeTuning.NameOf(id) : "";
        }

        // 品质挂在食物上：取第一个能查到食物定义的主产出，非食物配方返回 null
        private static string FoodOutId(RecipeSnapshot s)
        {
            if (s == null || s.outputs == null) return null;
            for (int i = 0; i < s.outputs.Length; i++)
            {
                string[] row = s.outputs[i];
                if (row == null || row.Length == 0) continue;
                EdiblesManager.FoodInfo fi;
                if (RecipeTuning.IsFood(row[0], out fi)) return row[0];
            }
            return null;
        }

        private static void Select(RecipeSnapshot s)
        {
            _cur = s;
            RenderDetail();
            RebuildList();
        }

        private static void RenderDetail()
        {
            if (_det == null) return;
            ClearChildren(_det);
            ClearInputs();
            if (_cur == null)
            {
                PutText("Hint", _det, "从左侧选择一条配方进行设置", ColDim, 16f,
                    TextAlignmentOptions.Center, DetPad, BodyH * 0.5f, DetW - DetPad * 2f, 40f);
                return;
            }

            var s = _cur;
            var e = RecipeTuning.Get(s.id, false);
            _tmpTime = e != null && e.time > 0 ? e.time : Mathf.RoundToInt(s.time);
            string foodId = FoodOutId(s);
            _tmpQuality = foodId != null ? RecipeTuning.QualityOf(foodId) : 0;
            _editIn = LoadKg(e != null ? e.inputs : null, s.inputsKg);
            _editOut = LoadKg(e != null ? e.outputs : null, s.outputsKg);

            PutText("RecipeName", _det, OutName(s), ColText, 17f,
                TextAlignmentOptions.MidlineLeft, DetPad, 6f, DetW - DetPad * 2f, 28f);
            Solid("Sep0", _det, DetPad, 38f, DetW - DetPad * 2f, 1f, ColCell);

            // 耗时行：原版闹钟图标 + 输入框 + 单位
            AddClock(_det, "TimeIcon", DetPad, 48f, 18f);
            PutText("TimeLabel", _det, "耗时", ColDim, 14f,
                TextAlignmentOptions.MidlineLeft, DetPad + 24f, 42f, 40f, 30f);
            System.Action<string> setTime = delegate (string v) { _tmpTime = RecipeTuningMath.Time(v, _tmpTime); };
            var tf = TuneInput.Make(_det, "Time", _tmpTime.ToString(), KgX, 44f, 70f, 26f, Font(),
                setTime, setTime, _inputs);
            tf.normalize = delegate { return _tmpTime.ToString(); };
            PutText("TimeUnit", _det, "秒", ColDim, 13f,
                TextAlignmentOptions.MidlineLeft, KgX + 76f, 42f, 40f, 30f);

            // 品质行：只对食物开放，元素/材料产出不给改
            PutText("QualityLabel", _det, "品质", ColDim, 14f,
                TextAlignmentOptions.MidlineLeft, DetPad, 70f, KgX - DetPad - 8f, 30f);
            if (foodId != null)
            {
                System.Action<string> setQual = delegate (string v)
                {
                    _tmpQuality = RecipeTuningMath.Quality(v, _tmpQuality);
                };
                var qf = TuneInput.Make(_det, "Quality", _tmpQuality.ToString(), KgX, 72f, 70f, 26f, Font(),
                    setQual, setQual, _inputs);
                qf.normalize = delegate { return _tmpQuality.ToString(); };
                PutText("QualityUnit", _det, "级（-1 ~ 6）", ColDim, 13f,
                    TextAlignmentOptions.MidlineLeft, KgX + 76f, 70f, DetW - KgX - 76f - DetPad, 30f);
            }
            else
            {
                PutText("QualityHint", _det, "该配方不产出食物，无品质", ColDim, 13f,
                    TextAlignmentOptions.MidlineLeft, KgX, 70f, DetW - KgX - DetPad, 30f);
            }
            Solid("Sep1", _det, DetPad, 104f, DetW - DetPad * 2f, 1f, ColCell);

            int rows = 0;
            for (int i = 0; i < s.inputs.Length; i++) if (s.inputs[i] != null) rows += s.inputs[i].Length;
            for (int i = 0; i < s.outputs.Length; i++) if (s.outputs[i] != null) rows += s.outputs[i].Length;
            float budget = BodyH - 218f;
            float rowH = rows > 0 ? Mathf.Clamp(budget / rows, 18f, 28f) : 28f;

            float y = 112f;
            BuildSection("原料", s.inputs, _editIn, rowH, false, ref y);
            y += 6f;
            BuildSection("产出", s.outputs, _editOut, rowH, true, ref y);

            MakeButton("Reset", _det, "重置", DetPad, BodyH - 40f, 88f, 30f,
                delegate { RecipeTuning.Reset(s.id); RenderDetail(); RebuildList(); });
            MakeButton("Save", _det, "保存全部", DetW - DetPad - 88f, BodyH - 40f, 88f, 30f,
                delegate { Apply(); });
        }

        private static void BuildSection(string title, string[][] ids, float[][] editKg,
            float rowH, bool isOutput, ref float y)
        {
            _heads[title] = PutText(title + "Head", _det, "", ColKey, 13f,
                TextAlignmentOptions.MidlineLeft, DetPad, y, DetW - DetPad * 2f, 24f);
            y += 26f;

            int iconSize = Mathf.RoundToInt(Mathf.Min(rowH - 2f, IconS));

            for (int i = 0; i < ids.Length; i++)
            {
                string[] row = ids[i];
                if (row == null || row.Length == 0) continue;
                bool isGroup = row.Length > 1;
                float[] kgs = editKg[i];
                var kcals = new float[row.Length];
                for (int j = 0; j < row.Length; j++) kcals[j] = RecipeTuning.KcalPerKg(row[j]);

                GroupRow grp = null;
                if (isGroup)
                {
                    Solid(title + "Group" + i, _det, DetPad - 4f, y - 2f,
                        DetW - DetPad * 2f + 8f, row.Length * rowH + 4f, ColCell);
                    grp = new GroupRow();
                }

                for (int j = 0; j < row.Length; j++)
                {
                    int gj = j;
                    string nm = RecipeTuning.NameOf(row[j]);
                    if (isGroup) nm = "任选：" + nm;
                    AddIcon(_det, title + "Icon" + i + "_" + j, row[j], DetPad,
                        y + (rowH - iconSize) * 0.5f, iconSize);
                    PutText(title + "Name" + i + "_" + j, _det, nm, ColText, 13f,
                        TextAlignmentOptions.MidlineLeft, NameX, y, NameW, rowH);

                    var kcalText = PutText(title + "Kcal" + i + "_" + j, _det, "", ColDim, 12f,
                        TextAlignmentOptions.MidlineRight, KcalX, y, KcalW, rowH);
                    kcalText.text = KcalLabel(kgs[j], kcals[j]);
                    if (grp != null) grp.kcalTexts.Add(kcalText);

                    // 框里一律是单份用量，倍数只由配方运行时乘，面板不改写显示值
                    var field = TuneInput.Make(_det, title + "Kg" + i + "_" + j,
                        RecipeTuningMath.Fmt(kgs[j]), KgX, y, KgW, rowH, Font(),
                        delegate (string v)
                        {
                            float nv = RecipeTuningMath.Kg(v, kgs[gj]);
                            if (grp != null)
                            {
                                RecipeTuningMath.SyncGroup(kgs, kcals, gj, nv);
                                grp.RefreshFields();
                                grp.RefreshKcal();
                            }
                            else
                            {
                                kgs[gj] = nv;
                                if (kcalText != null) kcalText.text = KcalLabel(kgs[gj], kcals[gj]);
                            }
                            RefreshHeading(title, ids, editKg, isOutput);
                        },
                        delegate (string v)
                        {
                            kgs[gj] = RecipeTuningMath.Kg(v, kgs[gj]);
                            if (kcalText != null) kcalText.text = KcalLabel(kgs[gj], kcals[gj]);
                            RefreshHeading(title, ids, editKg, isOutput);
                        },
                        _inputs);
                    field.normalize = delegate (string raw)
                    {
                        return RecipeTuningMath.IsKg(raw) ? null : RecipeTuningMath.Fmt(kgs[gj]);
                    };
                    if (grp != null) grp.fields.Add(field);
                    y += rowH;
                }

                if (grp != null)
                {
                    grp.kgs = kgs;
                    grp.kcals = kcals;
                    _groups.Add(grp);
                    grp.Refresh();
                }
            }

            RefreshHeading(title, ids, editKg, isOutput);
            y += 4f;
        }

        // 标题只报千卡，框里也一律是单份值
        private static void RefreshHeading(string title, string[][] ids, float[][] editKg, bool isOutput)
        {
            TextMeshProUGUI head;
            if (!_heads.TryGetValue(title, out head) || head == null) return;
            int k = Mathf.Max(1, _tmpBulk);
            float kcal = 0f;
            for (int i = 0; i < ids.Length; i++)
            {
                string[] row = ids[i];
                if (row == null || row.Length == 0) continue;
                float[] kgs = editKg[i];
                // 多候选只用其中一种，合计按第一个候选算，和原版 amount 指向的候选一致
                kcal += row.Length > 1
                    ? RecipeTuningMath.GroupKcal(kgs, Kcals(row))
                    : RecipeTuningMath.Kcal(kgs[0], RecipeTuning.KcalPerKg(row[0]));
            }
            head.text = isOutput
                ? AnyFood(ids)
                    ? string.Format("产出（单份 {0} 千卡，倍数 {1}，偏移 +{2} 千卡，总计 {3} 千卡）",
                        RecipeTuningMath.FmtKcal(kcal), k, RecipeTuningMath.FmtKcal(_tmpBonus),
                        RecipeTuningMath.FmtKcal((kcal + _tmpBonus) * k))
                    : string.Format("产出（单份 {0} 千卡，倍数 {1}，总计 {2} 千卡）",
                        RecipeTuningMath.FmtKcal(kcal), k, RecipeTuningMath.FmtKcal(kcal * k))
                : string.Format("原料（单份 {0} 千卡，倍数 {1}，总计 {2} 千卡）",
                    RecipeTuningMath.FmtKcal(kcal), k, RecipeTuningMath.FmtKcal(kcal * k));
        }

        private static bool AnyFood(string[][] ids)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                string[] row = ids[i];
                if (row == null || row.Length == 0) continue;
                EdiblesManager.FoodInfo fi;
                if (RecipeTuning.IsFood(row[0], out fi)) return true;
            }
            return false;
        }

        private static float[] Kcals(string[] row)
        {
            var r = new float[row.Length];
            for (int i = 0; i < row.Length; i++) r[i] = RecipeTuning.KcalPerKg(row[i]);
            return r;
        }

        // 无热量的原料（水、盐等）不显示 0，标成无热量
        private static string KcalLabel(float kg, float perKg)
        {
            if (perKg <= RecipeTuningMath.Eps) return "无热量";
            return RecipeTuningMath.FmtKcal(RecipeTuningMath.Kcal(kg, perKg)) + " 千卡";
        }

        private static void RefreshAllHeadings()
        {
            if (_cur == null) return;
            RefreshHeading("原料", _cur.inputs, _editIn, false);
            RefreshHeading("产出", _cur.outputs, _editOut, true);
            // 倍数变了只重算标题里的总计，框里的单份值不动
        }

        // 保存写整份配置：当前这条先落进内存，整份 json 落盘，再按新配置重算全部配方
        private static void Apply()
        {
            if (_cur == null) return;
            var e = RecipeTuning.Get(_cur.id, true);
            e.time = _tmpTime;
            e.inputs = CloneKg(_editIn);
            e.outputs = CloneKg(_editOut);
            string foodId = FoodOutId(_cur);
            if (foodId != null) RecipeTuning.SetQuality(foodId, _tmpQuality);
            int n = RecipeTuning.Data.recipes != null ? RecipeTuning.Data.recipes.Count : 0;
            RecipeTuning.Save();
            RecipeTuning.ApplyAll();
            MFLog.Info(LogCat.Food, "[RecipeTuning] 已保存整份配方设置: 改动 " + n
                + " 条（本次提交 " + _cur.id + "），已重算全部配方"
                + (foodId != null ? "，品质 " + foodId + "=" + _tmpQuality : ""));
            RenderDetail();
            RebuildList();
        }

        private static float[][] CloneKg(float[][] src)
        {
            var r = new float[src.Length][];
            for (int i = 0; i < src.Length; i++) r[i] = (float[])src[i].Clone();
            return r;
        }

        // 面板优先还原已保存的用量；旧配置里被算成 0 的量回落到原始量
        private static float[][] LoadKg(float[][] saved, float[][] origin)
        {
            float[][] r = CloneKg(origin);
            if (saved == null) return r;
            for (int i = 0; i < r.Length && i < saved.Length; i++)
            {
                if (saved[i] == null || saved[i].Length != r[i].Length) continue;
                for (int j = 0; j < r[i].Length; j++)
                    if (saved[i][j] > 0f || r[i][j] <= 0f) r[i][j] = saved[i][j];
            }
            return r;
        }

        private static Image Solid(string name, Transform parent, float x, float y, float w, float h, Color c)
        {
            GameObject go = EventUiKit.MakeNode(name, parent);
            EventUiKit.Place(go, x, y, w, h);
            Image img = go.AddComponent<Image>();
            img.color = c;
            img.raycastTarget = false;
            return img;
        }

        // 给 Graphic 加亮色描边，让控件之间边界清晰
        private static void Edge(GameObject go, Color color, int distance = 1)
        {
            if (go == null) return;
            try
            {
                var o = go.GetComponent<Outline>();
                if (o == null) o = go.AddComponent<Outline>();
                o.effectColor = color;
                o.effectDistance = new Vector2(distance, -distance);
                o.useGraphicAlpha = true;
            }
            catch { }
        }

        private static TextMeshProUGUI PutText(string name, Transform parent, string text, Color color,
            float size, TextAlignmentOptions align, float x, float y, float w, float h)
        {
            return AdvancedSettingsPanel.PutText(name, parent, text, size, color, align, x, y, w, h);
        }

        private static void AddIcon(Transform parent, string name, string id, float x, float y, float size)
        {
            GameObject go = EventUiKit.MakeNode(name, parent);
            EventUiKit.Place(go, x, y, size, size);
            Image img = go.AddComponent<Image>();
            img.raycastTarget = false;

            Sprite sp = null;
            Color col = Color.white;
            try
            {
                var ui = Def.GetUISprite(new Tag(id), "ui", false);
                if (ui != null && ui.first != null) { sp = ui.first; col = ui.second; }
            }
            catch { }
            if (sp == null) { sp = ElementSprite(id); col = Color.white; }
            if (sp == null) { try { sp = Assets.GetSprite(id); } catch { } }
            if (sp == null) { try { sp = Assets.GetSprite("ui_" + id); } catch { } }
            if (sp == null && id != null)
            {
                string low = id.ToLowerInvariant();
                try { sp = Assets.GetSprite(low); } catch { }
                if (sp == null) { try { sp = Assets.GetSprite("ui_" + low); } catch { } }
            }
            if (sp == null) { sp = ElementSprite(id == null ? null : id.ToLowerInvariant()); }

            if (sp != null)
            {
                img.sprite = sp;
                img.color = col;
                img.preserveAspect = true;
                return;
            }
            img.color = new Color(1f, 1f, 1f, 0.06f);
        }

        // 元素图标走 ElementLoader.substance.uiSprite（沙盒工具同一来源），反射取值避免版本差异
        private static Sprite ElementSprite(string id)
        {
            try
            {
                var tLoader = Type.GetType("ElementLoader, Assembly-CSharp");
                if (tLoader == null) return null;
                const BindingFlags SF = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                const BindingFlags BF = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

                object el = null;
                var mName = tLoader.GetMethod("FindElementByName", SF);
                if (mName != null) el = mName.Invoke(null, new object[] { id });
                if (el == null)
                {
                    var mTag = tLoader.GetMethod("FindElementByTag", SF);
                    if (mTag != null) el = mTag.Invoke(null, new object[] { new Tag(id) });
                }
                if (el == null) return null;

                object sub = null;
                var subProp = el.GetType().GetProperty("substance", BF);
                if (subProp != null) sub = subProp.GetValue(el, null);
                if (sub == null)
                {
                    var subField = el.GetType().GetField("substance", BF);
                    if (subField != null) sub = subField.GetValue(el);
                }
                if (sub == null) return null;

                var f = sub.GetType().GetField("uiSprite", BF);
                if (f != null) { var s = f.GetValue(sub) as Sprite; if (s != null) return s; }
                var p = sub.GetType().GetProperty("uiSprite", BF);
                if (p != null) { var s = p.GetValue(sub, null) as Sprite; if (s != null) return s; }
            }
            catch { }
            return null;
        }

        // 耗时用原版闹钟图标；取不到就画一个，保证这一列有图可看
        private static void AddClock(Transform parent, string name, float x, float y, float size)
        {
            GameObject go = EventUiKit.MakeNode(name, parent);
            EventUiKit.Place(go, x, y, size, size);
            Image img = go.AddComponent<Image>();
            img.raycastTarget = false;
            img.preserveAspect = true;

            Sprite sp = null;
            if (!_clockScanned)
            {
                _clockScanned = true;
                for (int i = 0; i < ClockSprites.Length && sp == null; i++)
                {
                    try { sp = Assets.GetSprite(ClockSprites[i]); }
                    catch { }
                }
                _clockSprite = sp;
            }
            sp = _clockSprite ?? ClockSprite();
            img.sprite = sp;
            img.color = Color.white;
        }

        // 32×32 闹钟：圆环 + 时针 + 分针
        private static Sprite ClockSprite()
        {
            if (_clockSprite != null) return _clockSprite;
            try
            {
                const int S = 32;
                var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                tex.hideFlags = HideFlags.HideAndDontSave;

                var px = new Color[S * S];
                for (int i = 0; i < px.Length; i++) px[i] = new Color(0f, 0f, 0f, 0f);
                Color ink = new Color(0.82f, 0.87f, 0.95f, 1f);
                const float cx = 15.5f, cy = 15.5f, r = 11.5f;

                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        float dx = x - cx, dy = y - cy;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        if (Mathf.Abs(d - r) < 1.5f) px[y * S + x] = ink;
                    }
                for (int y = 10; y <= 15; y++) { px[y * S + 15] = ink; px[y * S + 16] = ink; }
                for (int x = 16; x <= 22; x++) { px[15 * S + x] = ink; px[16 * S + x] = ink; }
                for (int y = 14; y <= 17; y++)
                    for (int x = 14; x <= 17; x++) px[y * S + x] = ink;

                tex.SetPixels(px);
                tex.Apply(false, false);
                _clockSprite = Sprite.Create(tex, new Rect(0f, 0f, S, S), new Vector2(0.5f, 0.5f), 100f);
                _clockSprite.hideFlags = HideFlags.HideAndDontSave;
            }
            catch (Exception e) { MFLog.Exc(LogCat.UI, e, "[RecipeTuning] 生成时钟图标失败"); }
            return _clockSprite;
        }

        private static void MakeButton(string name, Transform parent, string text,
            float x, float y, float w, float h, System.Action onClick)
        {
            GameObject go = EventUiKit.MakeNode(name, parent);
            EventUiKit.Place(go, x, y, w, h);
            Image bg = go.AddComponent<Image>();
            bg.color = ColBtn;
            bg.raycastTarget = true;
            Edge(go, ColEdgeStrong, 1);
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.ColorTint;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.80f, 0.85f, 0.96f, 1f);
            colors.pressedColor = new Color(0.65f, 0.72f, 0.86f, 1f);
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            btn.onClick.AddListener(delegate { onClick(); });
            PutText("Label", go.transform, text, ColText, 14f,
                TextAlignmentOptions.Center, 0f, 0f, w, h);
        }

        // 关闭：原版只有一个 X，没有底框
        private static void MakeXButton(string name, Transform parent, float x, float y, float w, float h)
        {
            GameObject go = EventUiKit.MakeNode(name, parent);
            EventUiKit.Place(go, x, y, w, h);
            Image hit = go.AddComponent<Image>();
            hit.color = new Color(1f, 1f, 1f, 0f);
            hit.raycastTarget = true;
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = hit;
            btn.transition = Selectable.Transition.ColorTint;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 0.72f, 0.72f, 1f);
            colors.pressedColor = new Color(0.85f, 0.55f, 0.55f, 1f);
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            btn.onClick.AddListener(delegate { Close(); });
            PutText("Label", go.transform, "×", ColText, 24f,
                TextAlignmentOptions.Center, 0f, 0f, w, h);
        }

        private static void ListRow(Transform parent, string name, RecipeSnapshot s, float y,
            bool selected, System.Action onClick)
        {
            GameObject go = EventUiKit.MakeNode(name, parent);
            EventUiKit.Place(go, DetPad, y, ListW - DetPad * 2f, ListRowH);
            Image bg = go.AddComponent<Image>();
            bg.color = selected ? ColBtn : ColCell;
            bg.raycastTarget = true;
            Edge(go, selected ? ColEdgeStrong : ColEdge, 1);
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.ColorTint;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.78f, 0.84f, 0.95f, 1f);
            colors.pressedColor = new Color(0.62f, 0.70f, 0.84f, 1f);
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            btn.onClick.AddListener(delegate { onClick(); });

            string outId = OutId(s);
            if (outId != null) AddIcon(go.transform, "Icon", outId, 3f, 3f, ListRowH - 6f);
            Color nameColor = RecipeTuning.IsModified(s.id) ? ColKey : ColText;
            PutText("Label", go.transform, OutName(s), nameColor, 14f,
                TextAlignmentOptions.MidlineLeft, ListRowH + 4f, 0f,
                ListW - DetPad * 2f - ListRowH - 8f, ListRowH);
        }

        // 反射查 EventSystem.current，编译用的裁剪版 UnityEngine.UI 没有这个成员
        internal static bool HasEventSystem()
        {
            try
            {
                var t = Type.GetType("UnityEngine.EventSystems.EventSystem, UnityEngine.UI");
                if (t == null) return false;
                var p = t.GetProperty("current", BindingFlags.Static | BindingFlags.Public);
                return p != null && p.GetValue(null, null) != null;
            }
            catch { return false; }
        }

        private static TMP_FontAsset Font()
        {
            if (_font != null || _fontScanned) return _font;
            _fontScanned = true;
            try
            {
                var all = UnityEngine.Object.FindObjectsByType<LocText>(FindObjectsSortMode.None);
                for (int i = 0; i < all.Length; i++)
                    if (all[i] != null && all[i].font != null) { _font = all[i].font; break; }
            }
            catch (Exception e) { MFLog.Exc(LogCat.UI, e, "[RecipeTuning] 查找字体失败"); }
            return _font;
        }

        // 只在首帧用父区域实际尺寸定缩放，避免窗口超出屏幕
        private static void FitToScreen(GameObject win)
        {
            try
            {
                var rt = _root.GetComponent<RectTransform>();
                if (rt == null) return;
                float availW = rt.rect.width, availH = rt.rect.height;
                if (availW < 120f || availH < 120f) return;
                float kk = Mathf.Min(1f, Mathf.Min(availW / (WinW + 30f), availH / (WinH + 30f)));
                if (kk < 0.999f) win.transform.localScale = new Vector3(kk, kk, 1f);
            }
            catch (Exception e) { MFLog.Exc(LogCat.UI, e, "[RecipeTuning] 自适应缩放失败"); }
        }

        private class GroupRow
        {
            internal float[] kgs;
            internal float[] kcals;
            internal List<TextMeshProUGUI> kcalTexts = new List<TextMeshProUGUI>();
            internal List<TuneInput> fields = new List<TuneInput>();
            internal void Refresh()
            {
                RefreshKcal();
                RefreshFields();
            }
            // 每个候选显示自己的千卡，无热量的平替标成无热量，不套用整组平均值
            internal void RefreshKcal()
            {
                for (int i = 0; i < kcalTexts.Count && i < kgs.Length && i < kcals.Length; i++)
                    if (kcalTexts[i] != null)
                        kcalTexts[i].text = KcalLabel(kgs[i], kcals[i]);
            }
            internal void RefreshFields()
            {
                // 正在编辑的框不回写，否则会打断输入、把光标顶走
                for (int i = 0; i < fields.Count; i++)
                    if (fields[i] != null && fields[i].field != null
                        && fields[i].field != TuneInput.Active)
                        fields[i].field.text = RecipeTuningMath.Fmt(kgs[i]);
            }
        }
    }

    internal sealed class TuneInput : MonoBehaviour, IPointerClickHandler
    {
        private static GameObject _fieldTemplate;
        private static bool _fieldTemplateScanned;
        private static bool _diagLogged;

        // 面板重建时重新允许打印一次输入框诊断
        internal static void ResetDiag()
        {
            _diagLogged = false;
        }

        internal static TMP_InputField Active;

        private static System.Reflection.PropertyInfo _esCurrent;
        private static System.Reflection.PropertyInfo _esSelected;
        private static System.Reflection.MethodInfo _esSelect;
        private static bool _esProbed;

        internal TMP_InputField field;
        internal string label;
        internal System.Action<string> onCommit;
        internal System.Action<string> onLive;
        internal System.Func<string, string> normalize;
        internal RectTransform rect;

        private bool _focusLogged;
        private int _settle;
        private static bool _manualLogged;

        internal static TuneInput Make(Transform parent, string name, string value,
            float x, float y, float w, float h, TMP_FontAsset font,
            System.Action<string> onCommit, System.Action<string> onLive, List<TuneInput> registry)
        {
            GameObject go;
            TMP_InputField field;

            GameObject tpl = FindTemplate();
            if (tpl != null)
            {
                go = Util.KInstantiateUI(tpl, parent.gameObject, true);
                go.name = name;
                EventUiKit.StripLayout(go, true);
                EventUiKit.Place(go, x, y, w, h);
                field = go.GetComponent<TMP_InputField>();
            }
            else
            {
                go = EventUiKit.MakeNode(name, parent);
                EventUiKit.Place(go, x, y, w, h);
                Image bg = go.AddComponent<Image>();
                bg.color = new Color(0.110f, 0.122f, 0.158f, 1f);
                bg.raycastTarget = true;
                GameObject vp = EventUiKit.MakeNode("Text Area", go.transform);
                EventUiKit.Stretch(vp, 6f, 2f, 6f, 2f);
                vp.AddComponent<RectMask2D>();
                GameObject textGo = EventUiKit.MakeNode("Text", vp.transform);
                EventUiKit.Stretch(textGo);
                var t = textGo.AddComponent<TextMeshProUGUI>();
                t.font = font;
                t.fontSize = 14f;
                t.color = new Color(0.937f, 0.945f, 0.960f, 1f);
                t.alignment = TextAlignmentOptions.MidlineLeft;
                t.raycastTarget = false;
                field = go.AddComponent<TMP_InputField>();
                field.textComponent = t;
                field.textViewport = vp.transform as RectTransform;
            }

            ForceSkin(go, font);

            field.text = value ?? "";
            // 只收数字与小数点，字母和符号直接挡在输入法层面
            field.contentType = TMP_InputField.ContentType.DecimalNumber;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.characterLimit = 32;
            field.caretWidth = 2;
            field.customCaretColor = true;
            field.caretBlinkRate = 0.85f;
            field.caretColor = new Color(0.500f, 0.850f, 0.930f, 1f);
            field.selectionColor = new Color(0.500f, 0.850f, 0.930f, 0.45f);
            if (field.textComponent != null)
            {
                field.textComponent.font = font != null ? font : field.textComponent.font;
                field.textComponent.fontSize = 14f;
                field.textComponent.color = new Color(0.937f, 0.945f, 0.960f, 1f);
                field.textComponent.alignment = TextAlignmentOptions.MidlineLeft;
            }

            // 克隆可能带着不可交互/只读状态，统一拉回可输入
            field.interactable = true;
            field.readOnly = false;
            field.enabled = true;
            // 聚焦自动全选会让光标被整段高亮盖住，关掉
            field.onFocusSelectAll = false;
            // 克隆自场景输入框会捎带原界面的回调，清掉避免它把输入改回去
            field.onValueChanged.RemoveAllListeners();
            field.onSubmit.RemoveAllListeners();
            field.onSelect.RemoveAllListeners();
            field.onDeselect.RemoveAllListeners();
            if (go != null && !go.activeSelf) go.SetActive(true);
            // 手建字段是先挂组件再补文本组件，OnEnable 已跑过，重挂一次才会生成光标层
            if (tpl == null)
            {
                field.enabled = false;
                field.enabled = true;
            }

            var comp = go.GetComponent<TuneInput>() ?? go.AddComponent<TuneInput>();
            comp.label = name;
            comp.field = field;
            comp.onCommit = onCommit;
            comp.onLive = onLive;
            comp.rect = go.transform as RectTransform;
            if (registry != null) registry.Add(comp);

            field.onValueChanged.RemoveAllListeners();
            field.onValueChanged.AddListener(delegate (string v)
            {
                if (comp.onLive != null) comp.onLive(v);
            });

            field.onEndEdit.RemoveAllListeners();
            field.onEndEdit.AddListener(delegate (string v)
            {
                if (Active == field) Active = null;
                if (comp.onCommit != null) comp.onCommit(v);
                if (comp.normalize != null)
                {
                    string nv = comp.normalize(v);
                    if (nv != null) field.text = nv;
                }
            });

            // 每个面板只打一行：确认字段是克隆还是手建、能否交互、焦点系统在不在
            if (!_diagLogged)
            {
                _diagLogged = true;
                MFLog.Info(LogCat.UI, "[RecipeTuning] 输入框来源=" + (tpl != null ? tpl.name : "手建")
                    + " 可交互=" + field.interactable + " 只读=" + field.readOnly
                    + " 焦点系统=" + (RecipeTuningPanel.HasEventSystem() ? "有" : "无"));
            }
            return comp;
        }

        // 克隆来的输入框可能带浅色（白底），一律压成深底浅字并补亮边，避免白底白字看不清
        private static void ForceSkin(GameObject go, TMP_FontAsset font)
        {
            if (go == null) return;
            try
            {
                var imgs = go.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < imgs.Length; i++)
                {
                    var im = imgs[i];
                    if (im == null) continue;
                    // 光标是白图，压成深底会看不见，交给 customCaretColor 自己上色
                    if (im.gameObject != null
                        && im.gameObject.name.IndexOf("Caret", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    Color c = im.color;
                    if (c.r > 0.45f && c.g > 0.45f && c.b > 0.45f)
                        im.color = new Color(0.110f, 0.122f, 0.158f, 1f);
                    if (im.gameObject == go) im.raycastTarget = true;
                }
                var rootImg = go.GetComponent<Image>();
                if (rootImg == null) rootImg = go.AddComponent<Image>();
                rootImg.color = new Color(0.110f, 0.122f, 0.158f, 1f);
                rootImg.raycastTarget = true;

                var o = go.GetComponent<Outline>();
                if (o == null) o = go.AddComponent<Outline>();
                o.effectColor = new Color(0.640f, 0.680f, 0.800f, 0.90f);
                o.effectDistance = new Vector2(1f, -1f);
                o.useGraphicAlpha = true;

                var texts = go.GetComponentsInChildren<TMP_Text>(true);
                for (int i = 0; i < texts.Length; i++)
                {
                    var t = texts[i];
                    if (t == null) continue;
                    if (t.gameObject != null && t.gameObject.name.Contains("Placeholder")) continue;
                    t.color = new Color(0.937f, 0.945f, 0.960f, 1f);
                    if (font != null) t.font = font;
                }
            }
            catch { }
        }

        private static GameObject FindTemplate()
        {
            if (_fieldTemplateScanned) return _fieldTemplate;
            _fieldTemplateScanned = true;
            try
            {
                var all = UnityEngine.Object.FindObjectsByType<TMP_InputField>(FindObjectsSortMode.None);
                for (int i = 0; i < all.Length; i++)
                    if (all[i] != null && all[i].textComponent != null && all[i].textViewport != null
                        && all[i].gameObject.scene.IsValid())
                    {
                        _fieldTemplate = all[i].gameObject;
                        break;
                    }
            }
            catch { }
            return _fieldTemplate;
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (field == null) return;
            // 换框时先按掉上一个，避免两个输入框同时停在聚焦态
            if (Active != null && Active != field)
            {
                try { Active.DeactivateInputField(); } catch { }
            }
            Active = field;
            _focusLogged = false;
            _settle = 2;
            _manualLogged = false;
            field.ActivateInputField();
            try
            {
                int len = field.text != null ? field.text.Length : 0;
                // 光标落在末尾，不做整段选中，整段高亮会把光标盖住
                field.selectionAnchorPosition = len;
                field.selectionFocusPosition = len;
                field.caretPosition = len;
            }
            catch { }
            MFLog.Info(LogCat.UI, "[RecipeTuning] 点击输入框 " + label + " 焦点=" + field.isFocused
                + " 可交互=" + field.interactable);
        }

        private static System.Type _esType;

        private static bool ProbeEs()
        {
            if (_esProbed) return _esCurrent != null && _esSelected != null && _esSelect != null;
            _esProbed = true;
            try
            {
                _esType = System.Type.GetType("UnityEngine.EventSystems.EventSystem, UnityEngine.UI");
                if (_esType != null)
                {
                    _esCurrent = _esType.GetProperty("current",
                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                    _esSelected = _esType.GetProperty("currentSelectedGameObject",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                    _esSelect = _esType.GetMethod("SetSelectedGameObject", new System.Type[] { typeof(GameObject) });
                }
            }
            catch { }
            return _esCurrent != null && _esSelected != null && _esSelect != null;
        }

        private static string SelectedName()
        {
            try
            {
                if (!ProbeEs()) return "无事件系统";
                object es = _esCurrent.GetValue(null, null);
                if (es == null) return "无事件系统";
                var go = _esSelected.GetValue(es, null) as GameObject;
                return go != null ? go.name : "空";
            }
            catch { return "未知"; }
        }

        private void Update()
        {
            if (field == null || Active != field) return;
            // 激活帧里 TMP 还会自己摆弄光标，多收两帧把它压住
            if (_settle > 0)
            {
                _settle--;
                SetCaret(field.text != null ? field.text.Length : 0);
            }
            if (string.IsNullOrEmpty(Input.inputString) && !AnyEditKey()) return;
            // 事件系统把按键派给它自己处理时交给 TMP，避免同一次按键被两条路各插一遍
            if (OwnsSelection()) return;
            if (!_manualLogged)
            {
                _manualLogged = true;
                MFLog.Info(LogCat.UI, "[RecipeTuning] 输入框由自捕获处理，选中=" + SelectedName());
            }
            EditKeys();
        }

        // 事件系统的当前选中对象是否是本输入框：是则按键由 TMP 原生路径处理
        private bool OwnsSelection()
        {
            try
            {
                if (!ProbeEs()) return false;
                object es = _esCurrent.GetValue(null, null);
                if (es == null) return false;
                return _esSelected.GetValue(es, null) as GameObject == gameObject;
            }
            catch { return false; }
        }

        private static bool AnyEditKey()
        {
            return Input.GetKeyDown(KeyCode.Backspace) || Input.GetKeyDown(KeyCode.Delete)
                || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)
                || Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.RightArrow)
                || Input.GetKeyDown(KeyCode.Home) || Input.GetKeyDown(KeyCode.End);
        }

        private void LateUpdate()
        {
            if (field == null || Active != field || _focusLogged) return;
            _focusLogged = true;
            SetCaret(field.text != null ? field.text.Length : 0);
            MFLog.Info(LogCat.UI, "[RecipeTuning] 聚焦后 选中=" + SelectedName()
                + " 焦点=" + field.isFocused + " 光标频率=" + field.caretBlinkRate
                + " 文本组件=" + (field.textComponent != null ? "有" : "无")
                + " 视口=" + (field.textViewport != null ? "有" : "无"));
        }

        // 光标钉到指定字符位并立刻重排，避免停在旧位置
        private void SetCaret(int pos)
        {
            try
            {
                field.caretPosition = pos;
                field.selectionAnchorPosition = pos;
                field.selectionFocusPosition = pos;
                field.ForceLabelUpdate();
            }
            catch { }
        }

        // 面板的输入框收不到事件系统的按键派发，这里直接从键盘缓冲自己编辑
        private void EditKeys()
        {
            string s = Input.inputString;
            bool back = s.IndexOf('\b') < 0 && Input.GetKeyDown(KeyCode.Backspace);
            bool del = Input.GetKeyDown(KeyCode.Delete);
            bool enter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            bool left = Input.GetKeyDown(KeyCode.LeftArrow);
            bool right = Input.GetKeyDown(KeyCode.RightArrow);
            bool home = Input.GetKeyDown(KeyCode.Home);
            bool end = Input.GetKeyDown(KeyCode.End);
            if (string.IsNullOrEmpty(s) && !back && !del && !enter
                && !left && !right && !home && !end) return;

            string text = field.text ?? "";
            int pos = Mathf.Clamp(field.caretPosition, 0, text.Length);
            var sb = new System.Text.StringBuilder(text);

            if (!string.IsNullOrEmpty(s))
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c == '\b') { if (pos > 0) { sb.Remove(pos - 1, 1); pos--; } continue; }
                    if (c == '\n' || c == '\r') { enter = true; continue; }
                    if (c == '.' || c == '-' || char.IsDigit(c)) { sb.Insert(pos, c); pos++; }
                }
            }
            if (back && pos > 0) { sb.Remove(pos - 1, 1); pos--; }
            if (del && pos < sb.Length) sb.Remove(pos, 1);
            if (left) pos = Mathf.Max(0, pos - 1);
            if (right) pos = Mathf.Min(sb.Length, pos + 1);
            if (home) pos = 0;
            if (end) pos = sb.Length;

            string nt = sb.ToString();
            if (nt != text) field.text = nt;
            if (enter)
            {
                try { field.DeactivateInputField(); } catch { }
                return;
            }
            SetCaret(pos);
        }
    }

    internal sealed class RecipeTuningEsc : MonoBehaviour
    {
        private void Update()
        {
            try
            {
                if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.Escape))
                    RecipeTuningPanel.HandleEscape();
            }
            catch { }
        }
    }

    // 首帧吸到屏幕中心一次，之后交给 Tick 处理失焦与搜索刷新
    internal sealed class RecipeTuningShell : MonoBehaviour
    {
        private bool _snapped;

        private void LateUpdate()
        {
            if (_snapped) return;
            _snapped = true;
            RecipeTuningPanel.SnapCenter();
        }

        private void Update()
        {
            RecipeTuningPanel.Tick();
        }
    }

    internal sealed class RecipeTuningBackdropClose : MonoBehaviour, IPointerClickHandler
    {
        internal RectTransform window;
        public void OnPointerClick(PointerEventData e)
        {
            if (window != null &&
                RectTransformUtility.RectangleContainsScreenPoint(window, e.position, e.pressEventCamera))
                return;
            RecipeTuningPanel.Close();
        }
    }
}
