using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// RowListPanel — 全项目统一的行式两列面板骨架（W04 2026-12-06）
// ------------------------------------------------------------
// 【为什么需要】
//   主人 12-06 的原话："整体的菜单UI设计参考这两个街霸6的UI设计，左侧是功能信息，
//   然后右侧是当前参数，上下移动切换功能，左右调整参数，QE按键切换界面
//   上下不能移动到QE的切换选项中，在顶部菜单功能项左右添加切换按键
//   键盘是QE手柄是肩键"，并且要求"做成一个风格，后续添加功能就按这个风格来进行添加"。
//   旧工程里每个面板（训练 / 设置 / 对战记录 / 模式选择）都自己拼一套按钮 + 自己判键，
//   风格与交互各不相同，加一个功能就要重抄一遍 → 这就是本组件要消灭的重复。
//
// 【本组件固定的交互契约（后续所有面板都继承这个，不许各自发明）】
//   ┌──────────────────────────────────────────────────────────┐
//   │  ◀ Q        标签1   标签2   标签3         E ▶            │  ← Tab 栏
//   ├──────────────────────────────────────────────────────────┤
//   │   功能名A                              ◀  当前值  ▶      │  ← 行（可改值）
//   │   功能名B                                 开 / 关         │  ← 行（开关）
//   │   功能名C                                 执行            │  ← 行（动作）
//   └──────────────────────────────────────────────────────────┘
//   · ↑↓        在**行**之间移动（只在内容区，永不进入 Tab 栏）
//   · ←→        改当前行的值
//   · Q / E     切 Tab（手柄 LB / RB）
//   · J/小键盘1/回车/A   确认（执行当前行）
//   · K/小键盘2/Esc/B    返回
//
// 【为什么 ↑↓ 不许进 Tab 栏】这是主人明确点名的 bug 来源：
//   旧实现里 "父级切页" 和 "子级选项" 共用一个方向键，上下会把焦点跑到页签上，
//   于是"想改参数却切了页"。本组件里 Tab 栏**根本不在焦点链里**，
//   它只能被 Q/E/肩键访问 —— 结构上就不可能串味。
//
// 【用法】
//   var panel = RowListPanel.Create(canvasRect, "训练菜单");
//   panel.SetTabs(new[]{"训练","摆位","预设"}, 0);
//   panel.SetRows(0, new[]{
//       RowListPanel.Row.Toggle("无敌模式", () => invincible, v => invincible = v),
//       RowListPanel.Row.Step("游戏速度", () => speedIdx, v => speedIdx = v, new[]{"标准","慢","很慢"}),
//       RowListPanel.Row.Action("重置位置", ResetPositions),
//   });
// ============================================================
namespace SuperSmashLike.UI
{
    public class RowListPanel : MonoBehaviour
    {
        #region 行定义（外部用这个描述"要显示什么"）

        /// <summary>一行的种类：开关 / 多档 / 纯动作 / 只读信息。</summary>
        public enum RowKind { Toggle, Step, Action, Info }

        /// <summary>
        /// 一行 = 左侧功能名 + 右侧当前值（可改）。
        /// 【注意】取值用 Func、改值用 Action，因为面板只管"显示 + 把改动告诉外面"，
        ///   真正的数据仍归各控制器所有 —— 组件不持有游戏状态，避免出现第二个真相源。
        /// </summary>
        public class Row
        {
            public RowKind kind;
            public string label;
            public Func<string> getText;      // 右侧当前值怎么显示
            public Action<int> adjust;        // ←→ 时怎么改（-1/+1）
            public Action activate;           // 确认键怎么执行
            public Action onFocus;            // 焦点进入这一行时的回调（可选，用于预览）

            public static Row Toggle(string label, Func<bool> get, Action<bool> set)
            {
                return new Row
                {
                    kind = RowKind.Toggle,
                    label = label,
                    getText = () => (get != null && get()) ? "开启" : "关闭",
                    adjust = dir => { if (set != null && get != null) set(dir > 0 ? !get() : !get()); },
                    activate = () => { if (set != null && get != null) set(!get()); },
                };
            }

            public static Row Step(string label, Func<int> get, Action<int> set, string[] options)
            {
                return new Row
                {
                    kind = RowKind.Step,
                    label = label,
                    getText = () =>
                    {
                        if (options == null || options.Length == 0) return "-";
                        int i = get != null ? get() : 0;
                        return options[Mathf.Clamp(i, 0, options.Length - 1)];
                    },
                    adjust = dir =>
                    {
                        if (set == null || get == null || options == null || options.Length == 0) return;
                        int i = Mathf.Clamp(get() + dir, 0, options.Length - 1);
                        set(i);
                    },
                };
            }

            public static Row Action(string label, Action run)
            {
                return new Row
                {
                    kind = RowKind.Action,
                    label = label,
                    getText = () => "执行",
                    activate = run,
                };
            }

            public static Row Info(string label, Func<string> text)
            {
                return new Row
                {
                    kind = RowKind.Info,
                    label = label,
                    getText = text,
                };
            }
        }

        #endregion

        #region 1. Inspector / 常量

        [Header("样式（一般不用改，随 UISkin 主题）")]
        public float rowHeight = 64f;
        public float rowGap = 6f;
        public float rowWidth = 1180f;
        public float fontSize = 26f;

        // 布局常量（与街霸6 观感对齐：左名右值，中间大量留白）
        private const float TabBarHeight = 56f;
        private const float ContentTopGap = 24f;
        private const float LabelLeftPad = 40f;
        private const float ValueRightPad = 40f;

        #endregion

        #region 2. 运行时状态

        private readonly List<string> _tabNames = new List<string>();
        private int _tab;
        private int _tabCount;

        // 每个 Tab 各自的行表（切页时焦点位置也要跟着还原，符合"每个界面记住自己的位置"）
        private readonly Dictionary<int, List<Row>> _rowsByTab = new Dictionary<int, List<Row>>();
        private readonly Dictionary<int, int> _indexByTab = new Dictionary<int, int>();

        private RectTransform _root;
        private RectTransform _content;
        private readonly List<GameObject> _tabObjects = new List<GameObject>();
        private readonly List<GameObject> _rowObjects = new List<GameObject>();
        private readonly List<Image> _rowImages = new List<Image>();
        private readonly List<TMP_Text> _rowLabels = new List<TMP_Text>();
        private readonly List<TMP_Text> _rowValues = new List<TMP_Text>();
        private readonly List<TMP_Text> _tabLabels = new List<TMP_Text>();

        private bool _built;
        private int _index;

        // 方向通道名：各面板用不同 channel，避免长按状态互相污染（见 MenuInput.GamepadNavRepeat）
        private string _navChannel = "rowlist";

        #endregion

        #region 3. 创建与构建

        /// <summary>【入口】在指定父节点下创建一个行式面板。</summary>
        public static RowListPanel Create(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var panel = go.AddComponent<RowListPanel>();
            panel.Build();
            return panel;
        }

        private void Build()
        {
            if (_built) return;
            _built = true;

            _root = GetComponent<RectTransform>();

            // ---- 不透明背景板 ----
            // 【为什么必须 alpha=1】排期表 §7.4 第 8 条：大底图 alpha 0.72/0.92 时
            //   下层游戏画面会透上来，玩家看到的是"糊成一团"（历史上一度被当成乱码）。
            //   行式面板是**整屏层级**的菜单，必须完全挡住战斗画面。
            var bg = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
            var bgrt = bg.GetComponent<RectTransform>();
            bgrt.SetParent(_root, false);
            bgrt.anchorMin = Vector2.zero;
            bgrt.anchorMax = Vector2.one;
            bgrt.offsetMin = Vector2.zero;
            bgrt.offsetMax = Vector2.zero;
            var bgimg = bg.GetComponent<Image>();
            bgimg.color = BackdropColor;
            bgimg.raycastTarget = true;   // 挡住下层点击

            // ---- 顶部 Tab 栏 ----
            var tabBar = MakeRect("TabBar", _root);
            tabBar.anchorMin = new Vector2(0f, 1f);
            tabBar.anchorMax = new Vector2(1f, 1f);
            tabBar.pivot = new Vector2(0.5f, 1f);
            tabBar.anchoredPosition = Vector2.zero;
            tabBar.sizeDelta = new Vector2(0f, TabBarHeight);

            // ---- 内容区 ----
            _content = MakeRect("Content", _root);
            _content.anchorMin = new Vector2(0f, 0f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.offsetMin = new Vector2(0f, 0f);
            _content.offsetMax = new Vector2(0f, -(TabBarHeight + ContentTopGap));
        }

        private RectTransform MakeRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>设置 Tab 标签（W04：顶部菜单功能项，左右各有一个切换键提示）</summary>
        public void SetTabs(string[] names, int current = 0)
        {
            Build();
            _tabNames.Clear();
            if (names != null) _tabNames.AddRange(names);
            _tabCount = _tabNames.Count;
            _tab = Mathf.Clamp(current, 0, Mathf.Max(0, _tabCount - 1));

            // 清掉旧的可视对象，重建（Tab 数量变化时才会走到这里）
            foreach (var go in _tabObjects) if (go != null) Destroy(go);
            _tabObjects.Clear();
            _tabLabels.Clear();

            var tabBar = _root.Find("TabBar") as RectTransform;
            if (tabBar == null || _tabCount == 0) return;

            // 【重点】左侧固定一个 "◀ Q"、右侧固定一个 "E ▶"，
            //   让玩家一眼看到"这里可以用 Q/E 切"，而不是猜。
            var leftHint = MakeText("TabHintLeft", tabBar, "<  Q", fontSize * 0.9f, TextAlignmentOptions.Left);
            var lrt = leftHint.rectTransform;
            lrt.anchorMin = new Vector2(0f, 0f);
            lrt.anchorMax = new Vector2(0f, 1f);
            lrt.pivot = new Vector2(0f, 0.5f);
            lrt.anchoredPosition = new Vector2(24f, 0f);
            lrt.sizeDelta = new Vector2(120f, 0f);
            _tabObjects.Add(leftHint.gameObject);

            var rightHint = MakeText("TabHintRight", tabBar, "E  >", fontSize * 0.9f, TextAlignmentOptions.Right);
            var rrt = rightHint.rectTransform;
            rrt.anchorMin = new Vector2(1f, 0f);
            rrt.anchorMax = new Vector2(1f, 1f);
            rrt.pivot = new Vector2(1f, 0.5f);
            rrt.anchoredPosition = new Vector2(-24f, 0f);
            rrt.sizeDelta = new Vector2(120f, 0f);
            _tabObjects.Add(rightHint.gameObject);

            // 中间：等宽铺开各标签
            float usable = rowWidth;
            for (int i = 0; i < _tabCount; i++)
            {
                var t = MakeText($"Tab{i}", tabBar, _tabNames[i], fontSize, TextAlignmentOptions.Center);
                var rt = t.rectTransform;
                rt.anchorMin = new Vector2(0.5f, 0f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                float w = usable / Mathf.Max(1, _tabCount);
                rt.sizeDelta = new Vector2(w, 0f);
                rt.anchoredPosition = new Vector2(-usable * 0.5f + w * (i + 0.5f), 0f);

                _tabObjects.Add(t.gameObject);
                _tabLabels.Add(t);
            }

            RefreshTabColors();
        }

        /// <summary>给某个 Tab 设置行表。切到该 Tab 时自动渲染。</summary>
        public void SetRows(int tabIndex, IEnumerable<Row> rows)
        {
            Build();
            var list = new List<Row>();
            if (rows != null) list.AddRange(rows);
            _rowsByTab[tabIndex] = list;

            if (tabIndex == _tab) { RebuildRows(); }
        }

        #endregion

        #region 4. 行渲染

        private void RebuildRows()
        {
            foreach (var go in _rowObjects) if (go != null) Destroy(go);
            _rowObjects.Clear();
            _rowImages.Clear();
            _rowLabels.Clear();
            _rowValues.Clear();

            if (!_rowsByTab.TryGetValue(_tab, out var rows) || rows == null || rows.Count == 0) return;
            if (_content == null) return;

            // 焦点位置按 Tab 各自记忆
            if (!_indexByTab.TryGetValue(_tab, out int keep)) keep = 0;
            _index = Mathf.Clamp(keep, 0, rows.Count - 1);

            // 行从内容区顶部往下排
            float y = 0f;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var go = new GameObject($"Row{i}", typeof(RectTransform), typeof(Image));
                var rt = go.GetComponent<RectTransform>();
                rt.SetParent(_content, false);
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.sizeDelta = new Vector2(rowWidth, rowHeight);
                rt.anchoredPosition = new Vector2(0f, -y);
                y += rowHeight + rowGap;

                var img = go.GetComponent<Image>();
                img.color = RowIdleColor;
                img.raycastTarget = false;

                // 左侧功能名
                var label = MakeText("Label", rt, row.label, fontSize, TextAlignmentOptions.Left);
                var lrt = label.rectTransform;
                lrt.anchorMin = new Vector2(0f, 0f);
                lrt.anchorMax = new Vector2(0.55f, 1f);
                lrt.offsetMin = new Vector2(LabelLeftPad, 0f);
                lrt.offsetMax = new Vector2(0f, 0f);

                // 右侧当前值（Step/Toggle 前面带 ◀ ▶，提示"可左右改"）
                var value = MakeText("Value", rt, row.getText != null ? row.getText() : "", fontSize, TextAlignmentOptions.Right);
                var vrt = value.rectTransform;
                vrt.anchorMin = new Vector2(0.55f, 0f);
                vrt.anchorMax = new Vector2(1f, 1f);
                vrt.offsetMin = new Vector2(0f, 0f);
                vrt.offsetMax = new Vector2(-ValueRightPad, 0f);

                _rowObjects.Add(go);
                _rowImages.Add(img);
                _rowLabels.Add(label);
                _rowValues.Add(value);
            }

            RefreshRowColors();
            RefreshRowTexts();
            FireFocusCallback();
        }

        private static readonly Color RowIdleColor = new Color(0.16f, 0.14f, 0.12f, 0.92f);
        private static readonly Color RowFocusColor = new Color(0.42f, 0.30f, 0.10f, 0.98f);

        // 全屏底板：不透明深色（alpha=1，见 Build 里的注释）
        private static readonly Color BackdropColor = new Color(0.07f, 0.06f, 0.05f, 1f);

        private void RefreshRowColors()
        {
            for (int i = 0; i < _rowImages.Count; i++)
            {
                var img = _rowImages[i];
                if (img == null) continue;
                bool focus = i == _index;
                img.color = focus ? RowFocusColor : RowIdleColor;

                var label = i < _rowLabels.Count ? _rowLabels[i] : null;
                if (label != null) label.color = focus ? UISkin.Accent : UISkin.TextMain;

                var v = i < _rowValues.Count ? _rowValues[i] : null;
                if (v != null) v.color = focus ? Color.white : UISkin.TextDim;
            }
        }

        /// <summary>只刷新数值文字（每帧调用也不产生 GC，因为只有文本真的变了才写）</summary>
        public void Refresh()
        {
            RefreshRowTexts();
        }

        private void RefreshRowTexts()
        {
            if (!_rowsByTab.TryGetValue(_tab, out var rows) || rows == null) return;

            for (int i = 0; i < rows.Count && i < _rowValues.Count; i++)
            {
                var row = rows[i];
                var t = _rowValues[i];
                if (row == null || t == null) continue;

                string raw = row.getText != null ? row.getText() : "";
                // 【可改提示】只有能左右改的行才加左右箭头，纯动作/只读行不加，避免误导
                // 【为什么用 < > 而不是 ◀ ▶】实测 MSYH_Dynamic SDF 里 U+25C0/U+25B6
                //   （◀▶）、U+25C4/U+25BA（◄►）、U+2039/U+203A（‹›）**全部没有字形**，
                //   写进去就是方框 □（截图 W04_skeleton.png 已复现）。
                //   只有 ASCII 的 < > 有字形，所以统一用它，且与顶部 "Q / E" 提示同款。
                string want;
                if (row.kind == RowKind.Step || row.kind == RowKind.Toggle)
                    want = $"<  {raw}  >";
                else
                    want = raw;

                if (t.text != want) t.text = want;
            }
        }

        private TMP_Text MakeText(string name, Transform parent, string content, float size, TextAlignmentOptions align)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var t = go.GetComponent<TextMeshProUGUI>();
            // 【字体必须走 ProjectFont】排期表 §7.3：按名字取 MSYH 会拿到残缺版 → 中文全方框
            t.font = ProjectFont.Get();
            t.text = content;
            t.fontSize = size;
            t.alignment = align;
            t.color = UISkin.TextMain;
            t.raycastTarget = false;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        private void RefreshTabColors()
        {
            for (int i = 0; i < _tabLabels.Count; i++)
            {
                var t = _tabLabels[i];
                if (t == null) continue;
                // 当前页高亮金色；Tab 栏【永不进入焦点链】，所以没有"焦点态"这一说
                t.color = (i == _tab) ? UISkin.Accent : UISkin.TextDim;
                t.fontStyle = (i == _tab) ? FontStyles.Bold : FontStyles.Normal;
            }
        }

        #endregion

        #region 5. 输入（唯一入口，契约见文件头）

        private void Update()
        {
            if (!_built) return;

            // ---- 1. Tab 切换：Q/E + 手柄肩键（与方向键完全无关）----
            int tabDir = 0;
            if (MenuInput.Down(KeyCode.Q, Key.Q)) tabDir = -1;
            else if (MenuInput.Down(KeyCode.E, Key.E)) tabDir = 1;
            if (tabDir == 0)
            {
                if (MenuInput.GamepadLeftShoulderPressed()) tabDir = -1;
                else if (MenuInput.GamepadRightShoulderPressed()) tabDir = 1;
            }
            if (tabDir != 0 && _tabCount > 1)
            {
                _indexByTab[_tab] = _index;                 // 记住本页焦点
                _tab = (_tab + tabDir + _tabCount) % _tabCount;
                RebuildRows();
                RefreshTabColors();
                return;                                     // 本帧只切页，不吃方向
            }

            // ---- 2. 方向：一帧只产生一个方向 ----
            Vector2 axis = MenuInput.ResolveAxis(
                MenuInput.Down(KeyCode.UpArrow, Key.UpArrow) || MenuInput.Down(KeyCode.W, Key.W),
                MenuInput.Down(KeyCode.DownArrow, Key.DownArrow) || MenuInput.Down(KeyCode.S, Key.S),
                MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow) || MenuInput.Down(KeyCode.A, Key.A),
                MenuInput.Down(KeyCode.RightArrow, Key.RightArrow) || MenuInput.Down(KeyCode.D, Key.D),
                MenuInput.NavInitialDelay, _navChannel);

            if (!_rowsByTab.TryGetValue(_tab, out var rows) || rows == null || rows.Count == 0) return;

            // ↑↓ = 换行（【注意】只在行之间，永远不会跑到 Tab 栏）
            if (axis.y < -0.5f) { MoveIndex(-1, rows.Count); return; }
            if (axis.y > 0.5f) { MoveIndex(+1, rows.Count); return; }

            // ←→ = 改当前行的值
            if (Mathf.Abs(axis.x) > 0.5f)
            {
                var row = rows[Mathf.Clamp(_index, 0, rows.Count - 1)];
                row?.adjust?.Invoke(axis.x < 0 ? -1 : 1);
                RefreshRowTexts();
                RefreshRowColors();
                return;
            }

            // 确认 = 执行当前行
            if (MenuInput.SubmitPressed())
            {
                var row = rows[Mathf.Clamp(_index, 0, rows.Count - 1)];
                row?.activate?.Invoke();
                RefreshRowTexts();
                return;
            }
        }

        private void MoveIndex(int dir, int count)
        {
            int next = Mathf.Clamp(_index + dir, 0, count - 1);
            if (next == _index) return;

            _index = next;
            _indexByTab[_tab] = _index;
            RefreshRowColors();
            RefreshRowTexts();
            FireFocusCallback();
        }

        private void FireFocusCallback()
        {
            if (!_rowsByTab.TryGetValue(_tab, out var rows) || rows == null) return;
            if (_index < 0 || _index >= rows.Count) return;
            rows[_index]?.onFocus?.Invoke();
        }

        #endregion

        #region 6. 对外查询（给主流程用）

        public int CurrentTab => _tab;
        public int CurrentIndex => _index;
        public int TabCount => _tabCount;

        /// <summary>给外部（如训练菜单的"关闭"逻辑）判断用。</summary>
        public bool HasTab(int i) => i >= 0 && i < _tabCount;

        public string CurrentTabName => (_tab >= 0 && _tab < _tabNames.Count) ? _tabNames[_tab] : "";

        #endregion
    }
}
