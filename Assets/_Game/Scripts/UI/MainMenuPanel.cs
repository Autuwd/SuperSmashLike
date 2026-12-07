using System.Collections.Generic;
using SuperSmashLike.Core;
using SuperSmashLike.Managers;
using CompetitionMode = SuperSmashLike.Competition.CompetitionMode;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// MainMenuPanel — 主页（竖直按钮列表）
// 主页只放几个"进入模式"的按钮；确认进入对应模块子页；子页内取消返回主页。
// 导航：↑↓ / W S / 十字键·摇杆 = 移动
//       J / 小键盘1 / 回车 / 空格 / 手柄A = 确认（进子页 / 触发）
//       K / 小键盘2 / 手柄B         = 取消（返回主页）
//       子页内 ←→ / A D             = 调整数值/开关
// 注意：Q/E 切换与底部按键提示属于"菜单"，不在主页显示。
// ============================================================
namespace SuperSmashLike.UI
{
    public class MainMenuPanel : MonoBehaviour
    {
        [Header("主页按钮（竖直，按顺序）")]
        public Button[] rootButtons = new Button[7];

        [Header("各按钮对应的模块子页")]
        public GameObject[] pages = new GameObject[7];

        [Header("开始游戏页")]
        public TMP_Text playerCountLabel;
        public TMP_Text aiCountLabel;
        [Range(1, 4)] public int playerCount = 1;
        [Range(0, 3)] public int aiCount = 1;

        [Header("设备选择（每个玩家一行，超出玩家数的行自动隐藏）")]
        public GameObject[] deviceRowObjs = new GameObject[4];
        public TMP_Text[] devLabels = new TMP_Text[4];
        [Range(0, 2)] public int[] devChoice = { 0, 2, 0, 2 };   // 0=键盘P1区 1=键盘P2区 2=手柄

        // 【M18·缺口1】逐槽位配置：每个槽位独立选择「玩家(键盘P1区) / 玩家(键盘P2区) /
        //   玩家(手柄) / CPU / 空位」。
        //   0=玩家·键盘P1区  1=玩家·键盘P2区  2=玩家·手柄  3=CPU  4=空位
        //   这就是《功能模块概要设计》二、多人模式里的"空位填补 CPU，可手动切换玩家/CPU/空位"。
        //   槽位顺序（1..4）即 pid 0..3，与 GameManager.slotKinds 一一对应。
        //   【重点】这里是本页的唯一权威数据：playerCount / aiCount 由它推导。
        public int[] slotChoice = { 0, 3, 4, 4 };

        [Header("逐槽位行（Page0 运行时生成 / 槽位 1..4）")]
        public GameObject[] slotRowObjs = new GameObject[4];
        public TMP_Text[] slotLabels = new TMP_Text[4];


        [Header("样式")]
        public Color selectionColor = new Color(1f, 0.85f, 0.2f, 1f);

        private int _rootIndex;
        private int _page = -1;
        private readonly List<Selectable> _rows = new();

        // 【M11-3】行级左右调值表：把"整行"映射到改数值的动作
        //   这样上下键不会在一行内部的 -/+ 之间横跳，左右键才改数值。
        private readonly Dictionary<Selectable, System.Func<int, bool>> _rowAdjustMap = new();

        // 【M11-3】行 → 该行包含的全部控件（高亮时整行一起亮）
        private readonly Dictionary<Selectable, List<Selectable>> _rowGroupMap = new();
        private int _row;
        private float _nextAdj;   // 手柄水平调整冷却时间戳（问题③）

        // 【做什么】主页「设置」页（Page6）复用的 SettingsPanel
        // 【为什么】面板内部要判断"重绑定中/下拉展开中"，主菜单必须暂时让出输入
        private SettingsPanel _settingsPanel;

        // 个人中心页的统计文字（Page5 运行时布局）
        private TMP_Text _personalStats;

        // 子页当前选中行的文字高亮（Button 的 ColorTint 只染 targetGraphic，很多行是背景图，
        // 文字不会变色；这里单独记录并恢复，避免切行后留下多个黄色文字）。
        private TMP_Text _highlightedRowText;
        private Color _highlightedRowTextColor;

        private void OnEnable()
        {
            WireButtons();
            ResolveSettingsPanel();
            ApplyPageLayout();
            EnsurePersonalCenterPage();
            EnsureQuitButton();        // 【Q07】补"退出游戏"入口（打包版没有退出途径）
            MatchHistoryStore.OnHistoryChanged -= UpdatePersonalStats;
            MatchHistoryStore.OnHistoryChanged += UpdatePersonalStats;
            StyleRootButtons();
            ShowRoot();
            EnsureSlotRows();          // 【M18·缺口1】逐槽位行（运行时生成，替代旧的人数/AI/设备三组控件）
            RefreshCounts();
            UpdatePersonalStats();
        }

        private void OnDisable()
        {
            if (_settingsPanel != null)
                _settingsPanel.LayoutChanged -= OnSettingsLayoutChanged;
            MatchHistoryStore.OnHistoryChanged -= UpdatePersonalStats;
        }

        // ============================================================
        // 【Q07 修复 2026-12-02】补"退出游戏"入口
        // ------------------------------------------------------------
        // 现象（B7 实测）：打包版主界面没有退出入口，按 Esc 也退不出，
        //   演示结束只能 Alt+F4 / 任务管理器 —— 答辩现场不体面。
        // 做法：运行时在主页竖直按钮列表末尾追加一个"退出游戏"按钮，
        //   参与同一套方向键导航（rootButtons 数组扩容 + 重新排布整列）。
        //   同时让 Esc 在标题/主页直接退出（见 HandleQuitHotkey）。
        // 为什么用运行时追加：主页按钮是编辑器向导（TrainingSceneWizard）生成的，
        //   改向导要重跑向导才能生效；运行时追加对现有场景零改动、可重复执行。
        // ============================================================
        private const string QuitButtonName = "RootBtnQuit";

        private void EnsureQuitButton()
        {
            if (rootButtons == null || rootButtons.Length == 0) return;

            // 已经有了就只刷新排布（OnEnable 会多次调用）
            Button quit = null;
            for (int i = 0; i < rootButtons.Length; i++)
                if (rootButtons[i] != null && rootButtons[i].name == QuitButtonName) { quit = rootButtons[i]; break; }

            if (quit == null)
            {
                // 克隆最后一个按钮当模板（保留字体/配色/九宫格边框）
                var template = rootButtons[rootButtons.Length - 1];
                if (template == null) return;

                var go = Instantiate(template.gameObject, template.transform.parent);
                go.name = QuitButtonName;
                quit = go.GetComponent<Button>();

                var label = go.GetComponentInChildren<TMP_Text>(true);
                if (label != null) label.text = "退出游戏";

                // 追加到导航数组末尾
                var grown = new Button[rootButtons.Length + 1];
                System.Array.Copy(rootButtons, grown, rootButtons.Length);
                grown[rootButtons.Length] = quit;
                rootButtons = grown;

                // 页面数组必须同长，否则 ShowRoot 的索引越界
                if (pages != null && pages.Length < rootButtons.Length)
                {
                    var grownPages = new GameObject[rootButtons.Length];
                    System.Array.Copy(pages, grownPages, pages.Length);
                    pages = grownPages;
                }

                quit.onClick.RemoveAllListeners();
                quit.onClick.AddListener(ConfirmRootButtonQuit);
            }

            RelayoutRootButtons();
        }

        /// <summary>把主页按钮竖直重排（追加退出键后整列要重新居中）。</summary>
        private void RelayoutRootButtons()
        {
            if (rootButtons == null || rootButtons.Length == 0) return;

            const float btnH = 56f, btnGap = 14f;
            int n = rootButtons.Length;
            float totalH = n * btnH + (n - 1) * btnGap;

            for (int i = 0; i < n; i++)
            {
                var b = rootButtons[i];
                if (b == null) continue;
                var srt = b.transform as RectTransform;
                if (srt == null) continue;
                srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 0.5f);
                srt.pivot = new Vector2(0.5f, 0.5f);
                srt.sizeDelta = new Vector2(420f, btnH);
                srt.anchoredPosition = new Vector2(0f, totalH / 2f - btnH / 2f - i * (btnH + btnGap));
            }
        }

        /// <summary>退出游戏（编辑器里只停止播放，不关 Unity）。</summary>
        private void ConfirmRootButtonQuit()
        {
            QuitGame();
        }

        /// <summary>【Q07】统一的退出入口：先存盘，再退出。</summary>
        public static void QuitGame()
        {
            try { SettingsStore.Save(); } catch { /* 落盘失败不阻塞退出 */ }

#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>
        /// 【Q07】标题/主页 Esc = 退出游戏（与"游戏内 Esc = 暂停"互不冲突：
        /// 这里只在 Title 状态生效，且要求当前没有任何子页/面板在前台）。
        /// </summary>
        private void HandleQuitHotkey()
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.CurrentGameState != GameState.Title) return;
            if (_page >= 0) return;                       // 在子页里：Esc 是"返回主页"
            if (CompetitionPanelBase.BlocksInput) return;
            if (MatchHistoryPanel.BlocksInput) return;
            if (CareerPanel.IsOpen) return;               // 【U08/U09】生涯面板打开时由它自己处理退出

            bool esc = false;
            try { esc = Input.GetKeyDown(KeyCode.Escape); } catch { /* 纯 InputSystem 工程 */ }
            if (!esc)
            {
                var kb = Keyboard.current;
                esc = kb != null && kb.escapeKey.wasPressedThisFrame;
            }
            if (esc) QuitGame();
        }

        private void Update()
        {
            // 【Q07】标题/主页 Esc = 退出游戏（子页里由下面的 Cancel 分支负责"返回主页"）
            HandleQuitHotkey();

            // 对战记录面板打开时，主页菜单不消费任何输入（面板自己处理 Esc/K/B）
            if (MatchHistoryPanel.BlocksInput) return;

            // 【M11】任一赛事/模式面板打开时，主页菜单不消费输入，避免 K 一次退两级
            if (CompetitionPanelBase.BlocksInput) return;

            // 【U08/U09】角色生涯面板打开时，主页菜单同样不消费输入
            //   （否则同一帧 K/Esc 既关面板又退主页，玩家体感是"面板闪一下就没了"）
            if (CareerPanel.IsOpen) return;

            // 设置页的关闭按钮会直接隐藏 Page6；下一帧把主页状态同步回来，
            // 避免 _page 仍为 6、方向键却去操作一个已隐藏页面的行。
            if (_page >= 0 && (pages == null || _page >= pages.Length ||
                pages[_page] == null || !pages[_page].activeSelf))
            {
                ShowRoot();
                return;
            }

            // 设置页交互式重绑定 / 下拉展开时，输入归设置面板，主菜单不得抢键
            if (_settingsPanel != null && (_settingsPanel.IsRebinding || _settingsPanel.IsDropdownExpanded))
                return;

            // 【M11-3】统一走全局导航：方向按视觉位置（真上下/真左右），
            //   不再自己解析按键 —— 这是"人数行上下变成横着走"的根因修复点。
            var action = UINavigator.Poll();

            // 【Q10 修复】原来这里每次按键都调 SyncRowFromSelection()，
            //   把 `_row` 覆盖成"EventSystem 上一次的选中项"。而 EventSystem 的选中项
            //   在鼠标点选之外基本不更新（StandaloneInputModule 已被停用），
            //   于是每按一次键都会把焦点拽回旧位置 —— 表现为"隔格跳 / 只能调一次"。
            //   现在 `_row` 是唯一权威；鼠标点选的行变化改由 SelectRow 的单向写入覆盖，
            //   鼠标悬停场景另有 PointerEnter 直接改 `_row`（见 StyleRootButtons）。
            switch (action)
            {
                case NavAction.Cancel:
                    // 【Q13 调整态】先退出调整态，再按第二次才走"返回"
                    if (ExitAdjust()) return;
                    HandleCancel();
                    return;

                case NavAction.Submit:
                    if (_page < 0) ConfirmRootButton(_rootIndex);
                    else ConfirmRow();
                    return;

                case NavAction.TabPrev:
                case NavAction.TabNext:
                    // 主页/子页无页签概念，忽略（保住"Q/E 不误触"）
                    return;

                case NavAction.Up:
                case NavAction.Down:
                case NavAction.Left:
                case NavAction.Right:
                    // 【Q13 调整态】上下移动视同"离开当前行"，自动退出调整态
                    if (action == NavAction.Up || action == NavAction.Down) ExitAdjust();
                    MoveFocus(action);
                    return;
            }
        }

        // 【做什么】取消/返回：设置页内容 → 先回顶部 Tab；否则返回主页
        private void HandleCancel()
        {
            if (_page == 6 && _settingsPanel != null && _rows.Count > 0 &&
                _row >= 0 && _row < _rows.Count && !IsSettingsTopBar(_rows[_row]))
            {
                var tab = _settingsPanel.ActiveTabButton;
                if (tab != null)
                {
                    SelectSettingsRow(tab);
                    return;
                }
            }

            if (_page >= 0) ShowRoot();
        }

        // 【做什么】按视觉位置移动焦点（全局 2D 导航）
        // 【重点】主页面板是竖排按钮、子页是"标题 + 数值 + 加减号"的多列布局，
        //   这里统一用 RectTransform 坐标比较，保证上下键真的上下走。
        //
        // 【Q13 调整态 2026-12-03】主人反馈"手柄 A 键不是确定，而是顺序切换选项"。
        //   根因：可调行（人数 / 设备 / 逐槽位 / 滑块 / 下拉 / 开关）的左右键语义是"改值"，
        //   而旧实现把**确认键**也接成了"改值"（ConfirmRow 里 dropdown→+1、DevP→CycleDevice、
        //   Slot→CycleSlot）。键盘 J 走同一条路，所以键盘也有同样毛病，只是没人抱怨。
        //   现在引入和 NavList（赛事面板）一致的"调整态"：
        //     · 确认键 = 进入调整态（不改变数值）—— 与"J 确认"心智一致；
        //     · 调整态内左右 = 改值（连续可调），确认/返回 = 退出；
        //     · 调整态内上下 = 退出并移动焦点；
        //     · 按钮类行：确认 = 直接 onClick（和鼠标点击完全等价）。
        private void MoveFocus(NavAction action)
        {
            int hx = UINavigator.HorizontalDir(action);
            int vy = UINavigator.VerticalDir(action);

            // ---- 调整态：左右只改值，不移动焦点 ----
            if (_adjusting)
            {
                if (hx != 0)
                {
                    AdjustCurrent(hx);
                    return;
                }
                return;   // 调整态内上下已在 Update 里通过 ExitAdjust 退出，这里不再移动
            }

            // 【Q10 修复】设置页一律交给 MoveSettings（顺序导航），
            //   不再区分"可调/不可调"两套路径 —— 旧版在滑块上把左右走
            //   AdjustCurrent，紧接着又落到几何导航，于是"调一次就被弹到顶部"。
            if (_page == 6 && _settingsPanel != null)
            {
                // 可调项：左右先用于调值，调完就结束本帧（不移动焦点）
                if (hx != 0)
                {
                    Selectable cur0 = (_row >= 0 && _row < _rows.Count) ? _rows[_row] : null;
                    if (cur0 != null)
                    {
                        if (_rowAdjustMap.TryGetValue(cur0, out var adjust))
                        {
                            adjust(hx);
                            return;
                        }
                        if (IsAdjustableRow(cur0))
                        {
                            AdjustCurrent(hx);
                            return;
                        }
                    }
                }

                MoveSettings(hx, vy);
                return;
            }

            // 子页里当前行是"可调项"时，左右先用于调值
            if (_page >= 0 && hx != 0)
            {
                Selectable cur = (_row >= 0 && _row < _rows.Count) ? _rows[_row] : null;
                if (cur != null && _rowAdjustMap.TryGetValue(cur, out var adjust))
                {
                    adjust(hx);
                    return;
                }
                if (cur != null && IsAdjustableRow(cur))
                {
                    AdjustCurrent(hx);
                    return;
                }
            }

            var candidates = _page < 0
                ? new List<Selectable>(rootButtons ?? System.Array.Empty<Button>())
                : _rows;

            if (candidates.Count == 0) return;

            Selectable current = _page < 0
                ? (_rootIndex >= 0 && _rootIndex < rootButtons.Length ? rootButtons[_rootIndex] : null)
                : (_row >= 0 && _row < _rows.Count ? _rows[_row] : null);

            int vDir = UINavigator.VerticalDir(action);
            int hDir = UINavigator.HorizontalDir(action);

            int curIdx = current != null ? candidates.IndexOf(current) : -1;

            int nextIdx;
            if (vDir != 0)
            {
                // 【重点·上下用顺序移动】_rows 已按视觉 y 从大到小排好，
                //   上下移动 = 索引 ±1，绕回环绕。这比几何查找更可靠：
                //   几何查找在"跨越大间距"（如跳过设备行到开始游戏）时容易找不到候选而卡住。
                int n = candidates.Count;
                nextIdx = curIdx < 0 ? 0 : ((curIdx + vDir) % n + n) % n;
            }
            else if (hDir != 0)
            {
                // 【重点·左右按几何找】只有"同一视觉行内的横向移动"才需要几何判断；
                //   找不到就停在原地（不再回绕到首尾，避免一按右就跳走）。
                var next = MenuLayoutNavigation.FindNext(candidates, current, hDir, 0);
                if (next == null) return;
                nextIdx = candidates.IndexOf(next);
            }
            else
            {
                return;
            }

            if (nextIdx < 0 || nextIdx >= candidates.Count) return;

            if (_page < 0)
            {
                _rootIndex = nextIdx;
                HighlightRoot(nextIdx);
            }
            else
            {
                SelectRow(nextIdx);
            }
        }

        // 【做什么】判断某行是否是"可调整数值"的行
        // 【为什么】这些行的左右键语义是改数值，不是移动焦点
        // 【Q10 修复 2026-12-02】旧实现**只按名字**判断（Player / Ai / Dev / Slot），
        //   于是设置页里所有 Slider / Toggle / Dropdown 都被当成"普通行" →
        //   左右键走的是焦点移动而不是调值，手感就是"调一下焦点就跳走"。
        //   现在先按**控件类型**判断（这才是设置页的主力），再兜住旧的名字判据。
        private static bool IsAdjustableRow(Selectable row)
        {
            if (row == null) return false;

            // ① 控件类型：设置页的滑块 / 开关 / 下拉框天生就是"左右调值"
            if (row is Slider || row is Toggle || row is TMP_Dropdown) return true;

            // ② 名字判据：主页的人数 / AI / 设备 / 逐槽位行（兼容旧布局）
            string n = row.gameObject.name;
            return DevIndexFromName(n) >= 0 || SlotIndexFromName(n) >= 0
                || n.Contains("Player") || n.Contains("Ai");
        }

        #region 主页 / 子页

        private void ShowRoot()
        {
            _page = -1;
            _adjusting = false;                    // 【Q13】换页必须离开调整态
            ClearRowTextHighlight();
            if (pages != null)
                for (int i = 0; i < pages.Length; i++)
                    if (pages[i] != null) pages[i].SetActive(false);

            // 【Q07 修复】回到主页时恢复根按钮显示（进入子页时会被隐藏，见 OpenPage）
            SetRootButtonsVisible(true);

            if (rootButtons != null && rootButtons.Length > 0)
            {
                _rootIndex = Mathf.Clamp(_rootIndex, 0, rootButtons.Length - 1);
                HighlightRoot(_rootIndex);
            }
        }

        /// <summary>【Q07】显示/隐藏主页竖直按钮列（"退出游戏"也在其中）。</summary>
        private void SetRootButtonsVisible(bool visible)
        {
            if (rootButtons == null) return;
            for (int i = 0; i < rootButtons.Length; i++)
                if (rootButtons[i] != null) rootButtons[i].gameObject.SetActive(visible);
        }

        private void OpenPage(int i)
        {
            if (pages == null || i < 0 || i >= pages.Length || pages[i] == null) return;

            // 【M11 兜底】这三个索引原本是"比赛模式（占位）/ 冒险模式（占位）/ 无尽模式（占位）"页。
            //   它们的功能已由赛事中心承接；任何残留调用（旧场景连线、外部脚本、EventSystem
            //   直接点击等）都不应再把玩家带到占位页 —— 一律重定向到赛事中心。
            if (IsCompetitionEntry(i))
            {
                OpenCompetition(i);
                return;
            }

            _page = i;
            for (int k = 0; k < pages.Length; k++)
                if (pages[k] != null) pages[k].SetActive(k == i);

            // 【Q07 修复】进子页时把主页按钮列隐藏掉 ——
            //   旧版从不隐藏，于是设置页下半部分能透出"开始游戏…退出游戏"整列按钮，
            //   既挡内容又容易误点。
            SetRootButtonsVisible(false);

            BuildRows();
            if (_rows.Count > 0) SelectRow(_row = 0);
        }

        private void BuildRows()
        {
            _rows.Clear();
            _rowAdjustMap.Clear();
            _adjusting = false;                    // 【Q13】行列表重建后调整态失效
            ClearRowTextHighlight();
            if (pages == null || _page < 0 || pages[_page] == null) return;

            // 【重点·行合并】Page0 的「人数 / AI 数量」一行由 5 个控件组成
            //   （标题、减号、数值、加号…），若逐个当成焦点项，
            //   上下键就会在同一行内部横着跳（用户反馈的"不是真上下"）。
            //   这里按"视觉 y 坐标"把同一行的控件合并成一个焦点项：
            //   焦点落在该行的主控件上，左右键用于调值。
            var all = new List<Selectable>();
            foreach (var s in pages[_page].GetComponentsInChildren<Selectable>(true))
            {
                if (s == null || !s.gameObject.activeInHierarchy) continue;

                var nav = s.navigation;
                nav.mode = Navigation.Mode.None;
                s.navigation = nav;
                all.Add(s);
            }

            // 按 y 分组（容差 12px），每组取一个代表作为焦点
            var groups = GroupByVisualRow(all);

            foreach (var grp in groups)
            {
                var row = PickRowFocus(grp);

                // 可调行（人数 / AI / 设备 / 逐槽位）：左右箭头语义 = 改数值
                int devIdx = DevIndexFromName(row.gameObject.name);
                if (devIdx >= 0)
                {
                    EmitRow(devIdx, grp, row);
                }
                else if (SlotIndexFromName(row.gameObject.name) >= 0)
                {
                    EmitSlotRow(SlotIndexFromName(row.gameObject.name), grp, row);
                }
                else if (IsCountRow(row))
                {
                    EmitCountRow(grp, row);
                }
                else
                {
                    // ============================================================
                    // 【Q19 2026-12-03】一行只能占 **一个** 导航索引（核心修复）
                    // ------------------------------------------------------------
                    // 现象（主人实测）：设置页按上下会改变选项 / 隔一个跳一个。
                    // 根因：旧实现 `foreach (var s in grp) _rows.Add(s);` 把同一视觉行里的
                    //   所有控件（标签 + 数值 + ◄ + ►）都塞进 _rows。
                    //   而上下移动用的是 `StepWithin(_row, ±1, …)` —— 索引 ±1，
                    //   于是"按上/下"是在**同一行的控件之间横着走**，
                    //   走到数值上就触发了调值，看起来就是"上下却改了选项"；
                    //   又因为一行占多个索引，换行要按好几下 → "隔一个跳一个"。
                    // 修法：一行只登记**一个**焦点代表（PickRowFocus 已选出主控件），
                    //   其余成员记进 _rowGroupMap 仅用于高亮，不再单独占索引。
                    // ============================================================
                    // ============================================================
                    // 【Q21 2026-12-03】设置页顶栏例外：仍然**每个控件一个索引**
                    // ------------------------------------------------------------
                    // 回归原因：Q19 把"一行只占一个索引"用在所有行上，顶栏（音频/画面/按键/
                    //   游戏/返回 五个按钮 y 相同 → 同一视觉行）也被并成 1 个索引，于是
                    //   MoveSettings 里的 `StepWithin(_row, dx, IsSettingsTopBar)` 扫不到邻居
                    //   → **左右键切不了 Tab，返回按钮也永远选不到**（实测：row 停在 TabAudio，
                    //   按右毫无反应，SP tab 一直是 0）。
                    // 为什么顶栏可以例外而不会重犯 Q19 的毛病：
                    //   Q19 的根源是「上下移动在**同一行的多个控件之间**横着走」，从而误触调值。
                    //   而 MoveSettings 的上下移动全部带 `!IsSettingsTopBar` 过滤（内容区）
                    //   或显式取 FindFirstContentRowIndex / FindTopBarRowIndex（跨层一次），
                    //   顶栏多占几个索引不会被上下移动碰到；只有"顶栏内左右"会用到它们，
                    //   这恰好就是我们要的"左右换 Tab"。
                    // ============================================================
                    if (IsSettingsTopBar(row))
                    {
                        foreach (var s in grp) _rows.Add(s);
                        _rowGroupMap[row] = grp;
                    }
                    else
                    {
                        _rows.Add(row);
                        _rowGroupMap[row] = grp;
                    }
                }
            }
        }

        private void EmitRow(int devIdx, List<Selectable> grp, Selectable row)
        {
            _rows.Add(row);
            _rowGroupMap[row] = grp;
            _rowAdjustMap[row] = d => { CycleDevice(devIdx, d); return true; };
        }

        /// <summary>【M18】把"逐槽位行"登记为可调行：左右键循环切换该槽位类型</summary>
        private void EmitSlotRow(int slot, List<Selectable> grp, Selectable row)
        {
            _rows.Add(row);
            _rowGroupMap[row] = grp;
            int captured = slot;
            _rowAdjustMap[row] = d => { CycleSlot(captured, d); return true; };
        }

        /// <summary>【M18】从按钮名 `Slot1..Slot4` 解析槽位序号（0..3），非槽位行返回 -1</summary>
        private static int SlotIndexFromName(string n)
        {
            int i = n.IndexOf("Slot");
            if (i < 0) return -1;
            // 排除 SlotRow0 / SlotTitle0（它们不是焦点控件，但也别误判）
            int d = i + 4;
            if (d >= n.Length) return -1;
            if (n[d] < '1' || n[d] > '4') return -1;
            return n[d] - '1';
        }

        private void EmitCountRow(List<Selectable> grp, Selectable row)
        {
            // 【重点·必须按整行成员名判定】只取焦点控件名会判错：
            //   若焦点落在「−」上，名字是 PlayerDec / AiDec，靠它推不出是哪一行；
            //   而如果这里写死 "Player" 判断，两行都会命中 → 改的永远是玩家人数。
            bool isPlayer = GroupIsPlayerRow(grp);

            _rows.Add(row);
            _rowGroupMap[row] = grp;

            // 【重点】用局部变量捕获，避免闭包共享同一个判断结果
            bool capturedIsPlayer = isPlayer;
            _rowAdjustMap[row] = d =>
            {
                if (capturedIsPlayer) ChangePlayer(d);
                else ChangeAi(d);
                return true;
            };
        }

        // 【做什么】判定这一行是"玩家人数"还是"AI 数量"
        // 【判据】看整行所有成员名，出现 Ai 即为 AI 行（PlayerDec/PlayerInc 只含 Player）
        private static bool GroupIsPlayerRow(List<Selectable> grp)
        {
            foreach (var s in grp)
            {
                if (s == null) continue;
                string n = s.gameObject.name;
                if (n.Contains("Ai")) return false;      // 先判 AI：AiDec/AiInc 不含 Player
                if (n.Contains("Player")) return true;
            }
            return true;
        }

        // 【做什么】按 RectTransform 的世界 y 坐标把控件分行
        private List<List<Selectable>> GroupByVisualRow(List<Selectable> items)
        {
            var groups = new List<List<Selectable>>();

            var sorted = new List<Selectable>(items);
            sorted.Sort((a, b) => RowY(b).CompareTo(RowY(a)));   // y 从大到小（上→下）

            foreach (var s in sorted)
            {
                float y = RowY(s);
                List<Selectable> target = null;

                foreach (var g in groups)
                {
                    if (Mathf.Abs(RowY(g[0]) - y) <= 12f) { target = g; break; }
                }

                if (target == null) { target = new List<Selectable>(); groups.Add(target); }
                target.Add(s);
            }

            return groups;
        }

        private static float RowY(Selectable s)
        {
            var rt = s.transform as RectTransform;
            if (rt == null) return 0f;
            return rt.TransformPoint(rt.rect.center).y;
        }

        // 【做什么】一行里挑"主控件"作为焦点载体
        // 【优先级】**可调控件本身**（Slider/Dropdown/Toggle/Button）> 名字带 Count/Value/Label 的 > x 最靠行中心者
        // 【Q19 2026-12-03】必须把"可调控件本身"提到最前面。
        //   原因：改成"一行只占一个索引"后，这一行的左右调值完全依赖 `_rows[_row]`
        //   这个对象的**类型**（`AdjustCurrent` 里用 `is Slider` / `is TMP_Dropdown` 分支）。
        //   如果挑中的是一个纯文字 Label，左右键就永远调不到值。
        //   旧实现因为一行占多个索引，迟早会轮到真正的控件，所以问题不明显；
        //   现在一行只留一个，就必须**保证挑中的是控件本身**。
        private static Selectable PickRowFocus(List<Selectable> grp)
        {
            // ① 优先：本身可调的控件
            foreach (var s in grp)
            {
                if (s is Slider || s is TMP_Dropdown || s is Toggle) return s;
            }

            // ② 其次：可点的按钮（姓名行 / 恢复默认这类）
            foreach (var s in grp)
            {
                if (s is Button) return s;
            }

            // ③ 再次：数值显示控件（旧布局兜底）
            foreach (var s in grp)
            {
                string n = s.gameObject.name;
                if (n.Contains("Count") || n.Contains("Value") || n.Contains("Label"))
                    return s;
            }

            // ④ 兜底：取"一行里 x 最靠中间"的那个（数值通常居中）
            float sumX = 0f;
            int cnt = 0;
            foreach (var s in grp)
            {
                var rt = s.transform as RectTransform;
                if (rt == null) continue;
                sumX += rt.TransformPoint(rt.rect.center).x;
                cnt++;
            }
            if (cnt == 0) return grp[0];

            float avgX = sumX / cnt;
            Selectable best = grp[0];
            float bestDist = float.MaxValue;

            foreach (var s in grp)
            {
                var rt = s.transform as RectTransform;
                if (rt == null) continue;
                float d = Mathf.Abs(rt.TransformPoint(rt.rect.center).x - avgX);
                if (d < bestDist) { bestDist = d; best = s; }
            }

            return best;
        }

        // 【做什么】该行是否是"人数 / AI 数量"这类可加减的行
        private static bool IsCountRow(Selectable row)
        {
            string n = row.gameObject.name;
            return n.Contains("PlayerCount") || n.Contains("AiCount")
                || n.Contains("PlayerInc") || n.Contains("PlayerDec")
                || n.Contains("AiInc") || n.Contains("AiDec")
                || n.Contains("Player") || n.Contains("Ai");
        }

        // 【做什么】人数变化后重建行列表并保持当前选中（问题③修复）
        // 【为什么】设备行随 playerCount 显隐，但 _rows 此前仅在 OpenPage 时构建一次：
        //   上页后再调人数 → 新出现的设备行不在 _rows 里 → 方向键永远选不中。
        private void RebuildRowsKeepSelection()
        {
            if (_page < 0) return;
            string keepName = (_rows.Count > 0 && _row >= 0 && _row < _rows.Count)
                ? _rows[_row].gameObject.name
                : null;
            BuildRows();
            if (_rows.Count == 0) { _row = 0; return; }
            int idx = string.IsNullOrEmpty(keepName) ? -1 : _rows.FindIndex(s => s.gameObject.name == keepName);
            _row = idx >= 0 ? idx : Mathf.Clamp(_row, 0, _rows.Count - 1);
            SelectRow(_row);
        }

        #endregion

        #region 高亮

        private void StyleRootButtons()
        {
            if (rootButtons == null) return;
            for (int i = 0; i < rootButtons.Length; i++)
            {
                var b = rootButtons[i];
                if (b == null) continue;
                var nav = b.navigation;
                nav.mode = Navigation.Mode.None;
                b.navigation = nav;
                b.transition = Selectable.Transition.ColorTint;

                // 【M13·暖色】原来这里写死 selectionColor 并直接用 Color.white 作 normal，
                //   会把九宫格金框染成纯白 → 深底上几乎看不见框。
                //   改为走主题统一的三态色（normal 白、选中/高亮 = 古金）。
                UISkin.ApplyButtonColors(b);
                UISkin.ForceButtonTextBright(b);

                // 【M13·鼠标悬停同步】主人反馈"有时鼠标悬停不高亮"：
                //   主菜单按钮只靠 UINavigator 键盘导航，鼠标移入没有任何反馈。
                //   这里给每个主按钮挂 PointerEnter → 同步焦点（与键盘共用同一套高亮）。
                int idx = i;
                var trig = b.gameObject.GetComponent<UnityEngine.EventSystems.EventTrigger>();
                if (trig == null) trig = b.gameObject.AddComponent<UnityEngine.EventSystems.EventTrigger>();
                trig.triggers.Clear();
                var entry = new UnityEngine.EventSystems.EventTrigger.Entry
                {
                    eventID = UnityEngine.EventSystems.EventTriggerType.PointerEnter
                };
                entry.callback.AddListener(_ =>
                {
                    _rootIndex = idx;
                    HighlightRoot(idx);
                });
                trig.triggers.Add(entry);
            }
        }

        private void HighlightRoot(int i)
        {
            if (rootButtons == null || i < 0 || i >= rootButtons.Length) return;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(rootButtons[i].gameObject);
            else if (rootButtons[i] != null) rootButtons[i].Select();

            // 【M13·高亮必须可见】只靠 EventSystem 选中 + ColorTint 不够可靠：
            //   若 targetGraphic 被别的图层遮住、或 transition 不是 ColorTint，
            //   画面上根本看不出焦点（主人反馈"按键没有高亮"）。
            //   这里显式做"金框描边 + 放大 + 文字变金"，不依赖 EventSystem 语义。
            ApplyRootFocusVisual(i);
        }

        private Image _prevRootImg;
        private Vector3 _prevRootScale = Vector3.one;

        private void ApplyRootFocusVisual(int index)
        {
            // ---- 还原上一个 ----
            if (_prevRootImg != null)
            {
                var po = _prevRootImg.GetComponent<Outline>();
                if (po != null) po.enabled = false;
                _prevRootImg.rectTransform.localScale = _prevRootScale;
                var pt = _prevRootImg.GetComponentInChildren<TMP_Text>(true);
                if (pt != null)
                    pt.color = UISkin.Theme != null ? UISkin.Theme.textMain : Color.white;
            }

            if (rootButtons == null || index < 0 || index >= rootButtons.Length) return;
            var b = rootButtons[index];
            if (b == null) return;

            var img = b.targetGraphic as Image;
            if (img == null) img = b.GetComponent<Image>();
            if (img == null) return;

            var acc = UISkin.Theme != null ? UISkin.Theme.accent : selectionColor;

            var o = img.GetComponent<Outline>();
            if (o == null) o = img.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(acc.r, acc.g, acc.b, 0.95f);
            o.effectDistance = new Vector2(3f, -3f);
            o.useGraphicAlpha = false;
            o.enabled = true;

            if (_prevRootImg != img) _prevRootScale = img.rectTransform.localScale;
            img.rectTransform.localScale = new Vector3(1.06f, 1.06f, 1f);

            var t = img.GetComponentInChildren<TMP_Text>(true);
            if (t != null) t.color = acc;

            _prevRootImg = img;
        }

        private void SelectRow(int i)
        {
            if (_rows.Count == 0 || i < 0 || i >= _rows.Count) return;

            // 【重点·必须同步 _row】早期 SelectRow 只刷高亮不改 _row，
            //   导致"方向键算出的索引"与"记录的当前行"脱节：
            //   移动逻辑读 _row 永远是旧值 → 上下键看起来毫无反应。
            _row = i;

            var s = _rows[i];

            // 【M11-3】行合并后，一行可能有多个控件（−/+）。
            //   选中时整行一起高亮，玩家才能看出"这一整行是一个焦点"。
            if (_rowGroupMap.TryGetValue(s, out var grp) && grp != null && grp.Count > 1)
            {
                foreach (var member in grp) ApplyRowHighlight(member, true);
            }
            else
            {
                ApplyRowHighlight(s, true);
            }

            HighlightRowText(s);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(s.gameObject);
            else s.Select();
        }

        private void ApplyRowHighlight(Selectable s, bool on)
        {
            if (s == null) return;

            // 【M13·框不能被染色】Button 的 ColorTint 会乘到 targetGraphic 上，
            //   把切片金框染成纯金色会冲掉木纹（实测"选中按钮变白/纯黄"）。
            //   所以三态一律归白，高亮改用「金色描边 + 放大」表达（见 ApplyFocusVisual）。
            var cb = s.colors;
            cb.normalColor = Color.white;
            cb.selectedColor = Color.white;
            cb.highlightedColor = Color.white;
            s.colors = cb;
        }

        // 【做什么】把选中行的 TMP 文字染成黄色，并恢复上一行的原色
        // 【为什么】Button 的 ColorTint 只作用于 targetGraphic；设置页大部分行的 targetGraphic
        //   是背景 Image，只改 Button.colors 时文字不会高亮，玩家会误以为没有选中。
        private void HighlightRowText(Selectable selected)
        {
            ClearRowTextHighlight();

            if (selected == null) return;

            // 设置页顶栏 Tab / 关闭按钮的字体颜色由 SettingsPanel 的 Tab 高亮统一管理；
            // 这里再染一次会在切 Tab 时把旧 Tab 恢复成黄色，导致两个 Tab 同时高亮。
            if (_page == 6 && _settingsPanel != null && IsSettingsTopBar(selected)) return;

            var text = ResolveRowText(selected);
            if (text == null) return;

            _highlightedRowText = text;
            _highlightedRowTextColor = text.color;
            text.color = UISkin.Theme != null ? UISkin.Theme.accent : selectionColor;

            // 【M13·高亮强化】除了文字变金，再给焦点控件加金色描边 + 轻微放大，
            //   让它"一眼能被认出来"（主人反馈高亮不明显）。
            ApplyFocusVisual(selected);
        }

        // 【M13】焦点描边/放大（记录上一个焦点用于还原）
        private Selectable _prevFocusForVisual;
        private Vector3 _prevFocusScale = Vector3.one;

        private void ApplyFocusVisual(Selectable cur)
        {
            if (_prevFocusForVisual != null && _prevFocusForVisual != cur)
            {
                var pimg = _prevFocusForVisual.targetGraphic as UnityEngine.UI.Image;
                if (pimg != null)
                {
                    var po = pimg.GetComponent<Outline>();
                    if (po != null) po.enabled = false;
                    pimg.rectTransform.localScale = _prevFocusScale;
                }
            }

            if (cur == null) return;

            var img = cur.targetGraphic as UnityEngine.UI.Image;
            if (img == null) img = cur.GetComponent<UnityEngine.UI.Image>();
            if (img == null) return;

            var o = img.GetComponent<Outline>();
            if (o == null) o = img.gameObject.AddComponent<Outline>();
            var acc = UISkin.Theme != null ? UISkin.Theme.accent : selectionColor;
            o.effectColor = new Color(acc.r, acc.g, acc.b, 0.95f);
            o.effectDistance = new Vector2(3f, -3f);
            o.useGraphicAlpha = false;
            o.enabled = true;

            // 放大 6%：键盘/手柄切换时肉眼可见
            if (_prevFocusForVisual != cur) _prevFocusScale = img.rectTransform.localScale;
            img.rectTransform.localScale = new Vector3(1.06f, 1.06f, 1f);

            _prevFocusForVisual = cur;
        }

        private static TMP_Text ResolveRowText(Selectable selected)
        {
            if (selected == null) return null;

            // 滑条：高亮右侧的百分比值，而不是“主音量 / 音效”功能名。
            if (selected is Slider)
            {
                var parent = selected.transform.parent;
                if (parent != null)
                {
                    var value = parent.Find("Value");
                    if (value != null)
                    {
                        var valueText = value.GetComponent<TMP_Text>();
                        if (valueText != null) return valueText;
                    }
                }
                return null;
            }

            // 下拉：高亮当前值（caption），功能名保持白色。
            if (selected is TMP_Dropdown dropdown)
            {
                if (dropdown.captionText != null) return dropdown.captionText;
            }

            // 复选/开关的具体状态由控件本身高亮，不把功能名染黄。
            if (selected is Toggle) return null;

            // 按钮：高亮按钮自身文字（方案名 / 当前按键 / 恢复默认）。
            return selected.GetComponentInChildren<TMP_Text>(false);
        }

        private void ClearRowTextHighlight()
        {
            if (_highlightedRowText != null)
                _highlightedRowText.color = _highlightedRowTextColor;
            _highlightedRowText = null;
        }

        #endregion

        #region 子页动作

        private void ConfirmRow()
        {
            if (_rows.Count == 0) return;
            if (_row < 0 || _row >= _rows.Count) return;
            var s = _rows[_row];
            if (s == null) return;

            // 调整态里再按确认 = 确认当前值并退出（不改值，符合"确定"直觉）
            if (_adjusting)
            {
                ExitAdjust();
                return;
            }

            // 开关：确认键就是"切换"，不需要调整态（A = 确定，语义最直接）
            var tg = s.GetComponent<Toggle>();
            if (tg != null) { tg.isOn = !tg.isOn; return; }

            // 【Q13 核心】可调行按确认 = **进入调整态**，而不是"顺序切换选项"。
            //   旧实现在下面几条分支里直接改值（下拉 +1 / DevP 循环 / Slot 循环），
            //   于是手柄 A（以及键盘 J）按下去看起来像"顺序切换选项"。
            //   现在统一改语义，具体调值只发生在调整态内的左右键（AdjustCurrent）。
            if (IsRowAdjustable(s))
            {
                EnterAdjust();
                return;
            }

            var btn = s.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.Invoke();

                // 设置页点击 Tab 会切换整页控件显隐：重建行列表，键盘/手柄才能
                // 继续在当前可见页内移动，而不是停留在已隐藏的音频控件上。
                if (_page == 6 && _settingsPanel != null && pages != null &&
                    _page < pages.Length && pages[_page] != null && pages[_page].activeSelf)
                {
                    RebuildRowsKeepSelection();

                    // ============================================================
                    // 【Q22 2026-12-03】主人要求：在"音频/画面/按键/游戏"这些**父按键**
                    //   上按确认，就应该直接进入它底下的具体调整项。
                    //   旧行为只切了页签、焦点还留在顶栏，玩家还得再按一次下才进得去
                    //   （而上下移动现在被禁止跨层，不补这一步就再也进不去了）。
                    //   这里切完页签立刻把焦点落到该页第一条内容上。
                    // ============================================================
                    if (IsSettingsTabButton(s))
                    {
                        int firstContent = FindFirstContentRowIndex();
                        if (firstContent >= 0 && firstContent < _rows.Count) SelectRow(firstContent);
                    }
                }
            }
        }

        // ============================================================
        // 【Q13 2026-12-03】调整态（与 NavList 的 IsAdjusting 同语义）
        // ------------------------------------------------------------
        // 主人反馈："设置界面 / 设备选择界面点 A 键不是确定，而是顺序切换选项"。
        // 根因：可调行的"确认"被实现成了"改值"（下拉 +1、设备循环、槽位循环）。
        // 现在把两种语义拆开：
        //   · 确认键 = 进入调整态（不改值），与"确认"心智一致；
        //   · 调整态内 ←→ = 连续改值；确认 / 返回 = 退出；↑↓ = 退出并移动焦点。
        // 这样手柄 A 与键盘 J 的语义完全一致，且和赛事中心的 NavList 行为统一。
        // ============================================================
        private bool _adjusting;

        /// <summary>本行是否"可调"（进入调整态后左右改值）。</summary>
        private bool IsRowAdjustable(Selectable s)
            => s != null && (_rowAdjustMap.ContainsKey(s) || IsAdjustableRow(s));

        /// <summary>进入调整态：只切换状态与视觉，不改任何数值。</summary>
        private void EnterAdjust()
        {
            if (_adjusting) return;
            _adjusting = true;
            ApplyAdjustVisual(true);
        }

        /// <summary>退出调整态；返回 true 表示本次输入被"退出调整态"消费掉。</summary>
        private bool ExitAdjust()
        {
            if (!_adjusting) return false;
            _adjusting = false;
            ApplyAdjustVisual(false);
            return true;
        }

        /// <summary>
        /// 调整态的视觉提示：给焦点加一层更亮更粗的描边（与普通聚焦区分开），
        /// 让玩家知道"现在左右是调值，不是移动"。
        /// </summary>
        private void ApplyAdjustVisual(bool on)
        {
            var s = (_row >= 0 && _row < _rows.Count) ? _rows[_row] : null;
            var img = s != null ? (s.targetGraphic as UnityEngine.UI.Image ?? s.GetComponent<UnityEngine.UI.Image>()) : null;
            if (img == null) return;

            var o = img.GetComponent<Outline>();
            if (o == null) o = img.gameObject.AddComponent<Outline>();

            if (on)
            {
                var acc = UISkin.Theme != null ? UISkin.Theme.accent : selectionColor;
                o.effectColor = new Color(acc.r, acc.g, acc.b, 1f);
                o.effectDistance = new Vector2(5f, -5f);
                o.enabled = true;
            }
            else
            {
                // 退回普通聚焦的描边参数（由 ApplyFocusVisual 接管后续刷新）
                o.effectDistance = new Vector2(3f, -3f);
            }
        }

        /// <summary>调整态内左右改值（连续调；按钮类行不参与）。</summary>
        private void AdjustCurrent(int dir)
        {
            if (_rows.Count == 0) return;
            if (_row < 0 || _row >= _rows.Count) return;
            var s = _rows[_row];
            if (s == null) return;

            // 【Q13】行级回调优先：设备行 / 槽位行 / 人数行在登记时就绑好了"改值动作"，
            //   直接用它最可靠 —— 焦点控件可能是"数值 Label"而不是 DevP1 本身，
            //   按名字判据会漏（旧实现就踩过：焦点落到 Label 上后左右键没反应）。
            if (_rowAdjustMap.TryGetValue(s, out var rowAdjust) && rowAdjust != null)
            {
                rowAdjust(dir);
                return;
            }

            var tg = s.GetComponent<Toggle>();
            if (tg != null) { tg.isOn = dir > 0; return; }

            // 设置页：滑块 → 步进 5%；下拉 → 循环切换选项（onValueChanged 会写 Store）
            var slider = s.GetComponent<Slider>();
            if (slider != null)
            {
                float step = (slider.maxValue - slider.minValue) * 0.05f;
                slider.value = Mathf.Clamp(slider.value + dir * step, slider.minValue, slider.maxValue);
                return;
            }

            var dropdown = s.GetComponent<TMP_Dropdown>();
            if (dropdown != null && dropdown.options.Count > 0)
            {
                dropdown.value = (dropdown.value + dir + dropdown.options.Count) % dropdown.options.Count;
                RefreshCyclerCaption(dropdown);
                return;
            }

            // 兜底：按名字判断（旧布局 / 外部生成的控件）
            string nm = s.gameObject.name;
            int dp = DevIndexFromName(nm);
            if (dp >= 0) CycleDevice(dp, dir);
            else if (SlotIndexFromName(nm) >= 0) CycleSlot(SlotIndexFromName(nm), dir);
            else if (nm.Contains("Player")) ChangePlayer(dir);
            else if (nm.Contains("Ai")) ChangeAi(dir);
        }

        // 【做什么】鼠标点选设置页控件后，把 _row 同步到 EventSystem 当前选中项
        private void SyncRowFromSelection()
        {
            var es = EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return;

            var selected = es.currentSelectedGameObject.GetComponent<Selectable>();
            if (selected == null) return;

            int index = _rows.IndexOf(selected);
            if (index >= 0) _row = index;
        }

        private void SelectSettingsRow(Selectable item)
        {
            if (item == null) return;
            int index = _rows.IndexOf(item);
            if (index < 0) return;

            _row = index;
            SelectRow(index);
        }

        private bool IsSettingsTopBar(Selectable item)
        {
            if (_settingsPanel == null || item == null) return false;
            return item == _settingsPanel.tabAudio ||
                   item == _settingsPanel.tabGraphics ||
                   item == _settingsPanel.tabControls ||
                   item == _settingsPanel.tabGameplay ||
                   item == _settingsPanel.closeButton;
        }

        /// <summary>【Q22】顶栏里真正切换页签的 4 个按钮（不含"返回"）。</summary>
        private bool IsSettingsTabButton(Selectable item)
        {
            if (_settingsPanel == null || item == null) return false;
            return item == _settingsPanel.tabAudio ||
                   item == _settingsPanel.tabGraphics ||
                   item == _settingsPanel.tabControls ||
                   item == _settingsPanel.tabGameplay;
        }

        private bool IsSettingsAdjustableCurrent()
        {
            if (_rows.Count == 0 || _row < 0 || _row >= _rows.Count) return false;
            var s = _rows[_row];
            return s is Slider || s is TMP_Dropdown || s is Toggle;
        }

        // 【做什么】设置页移动焦点
        // 【Q10 修复 2026-12-02】旧实现全程用 MenuLayoutNavigation.FindNext 做**几何查找**，
        //   这在设置页会跳格：
        //     · 顶部 Tab 之间水平间距很大（约 300px），而 FindNext 的评分
        //       = 距离 + 垂直偏移×3，一次右移经常直接跳到"下下个"或跨到别的行；
        //     · 内容区的滑块更糟：从 Slider 右移可能算到关掉按钮上。
        //   实测：从 TabAudio 右移一次得到 Slider（索引 5），再右移得到 TabGameplay（索引 3）。
        // 【改法】设置页完全改成**顺序索引**移动（_rows 本身就是按视觉从上到下、从左到右排好的）：
        //     · 左右 = 在"顶栏行"和"当前页内容区"内部 ±1（各自独立，不跨区）；
        //     · 上下 = 顶栏 ↔ 内容区之间跳，内容区内 ±1。
        //   顺序移动不会有评分歧义，手柄推一下就走一格，手感稳定可预期。
        private void MoveSettings(int dx, int dy)
        {
            if (_rows.Count == 0) return;

            _row = Mathf.Clamp(_row, 0, _rows.Count - 1);
            var current = _rows[_row];
            if (current == null) return;

            bool onTopBar = IsSettingsTopBar(current);

            // ============================================================
            // 【Q18 2026-12-03】设置页「层级」修正
            // ------------------------------------------------------------
            // 现象（主人实测）：设置界面上下移动会在"子选项和父选项之间"来回跳。
            // 根因：本方法把顶栏（4 个 Tab + 返回按钮）与内容区当成**同一个一维列表**，
            //   内容区内 `StepWithin(_row, dy, …)` 会一路扫过顶栏；顶栏 `dy > 0` 又直接
            //   跳到"第一条内容" —— 两个方向都跨层，所以上下移动会在父子之间乱窜。
            // 修法：显式两层结构，方向语义固定为
            //     · 顶栏内：← → 换 Tab（不换页），↓ 进内容区，↑ 留在顶栏
            //     · 内容区内：↑ 内容是"第一行"则回顶栏，否则上一行；↓ 下一行
            //     · 任何跨层移动只发生一次，绝不连续跨两层
            // ============================================================

            // ---- 顶栏行（四个 Tab + 返回）----
            if (onTopBar)
            {
                if (dx != 0)
                {
                    int next = StepWithin(_row, dx, IsSettingsTopBar);
                    if (next >= 0) SelectRow(next);
                    return;
                }
                // ============================================================
                // 【Q22 2026-12-03】主人要求：**上下移动不得跨层**。
                // 旧行为：顶栏按 ↓ 直接跳进内容区 —— 这样"父按键"和"子按键"之间
                //   靠上下就能互相到达，体感就是"在父子之间来回移动"。
                // 现在：顶栏只吃 ← →（换 Tab / 选到"返回"），上下原地不动；
                //   进入内容区**只有一个入口**：在该 Tab 上按确认（A / J / 回车）。
                // ============================================================
                return;
            }

            // ---- 内容区 ----
            if (dy < 0)
            {
                // ============================================================
                // 【Q22 2026-12-03】内容区首行按上**不再回到顶栏**。
                // 主人要求：上下移动只能在当前层内走，父子层之间不能靠上下互通；
                //   想回顶栏请按返回（B / K / Esc），那是"取消/退一层"语义，不是上下移动。
                // ============================================================
                int prev = StepWithin(_row, -1, item => !IsSettingsTopBar(item));
                if (prev >= 0) SelectRow(prev);
                return;
            }

            if (dy > 0)
            {
                // 下：内容区最后一行 → 原地不动（不回绕到顶栏，避免"从底部又跳回父级"）
                int next = StepWithin(_row, 1, item => !IsSettingsTopBar(item));
                if (next >= 0) SelectRow(next);
                return;
            }

            if (dx != 0)
            {
                // 左右：内容区内 ±1（可调项的调值已在 MoveFocus 里先行处理）
                int next = StepWithin(_row, dx, item => !IsSettingsTopBar(item));
                if (next >= 0) SelectRow(next);
            }
        }

        /// <summary>在满足 predicate 的连续区段内按 dir(±1) 走一格；越界返回 -1（不环绕）。</summary>
        private int StepWithin(int from, int dir, System.Func<Selectable, bool> predicate)
        {
            int i = from + dir;
            while (i >= 0 && i < _rows.Count)
            {
                if (predicate(_rows[i])) return i;
                i += dir;
            }
            return -1;
        }

        /// <summary>当前页第一条内容行（跳过顶栏）的索引；没有返回 -1。</summary>
        private int FindFirstContentRowIndex()
        {
            for (int i = 0; i < _rows.Count; i++)
                if (!IsSettingsTopBar(_rows[i])) return i;
            return -1;
        }

        /// <summary>顶栏里当前 Tab 所在行的索引；没有返回 -1。</summary>
        private int FindTopBarRowIndex()
        {
            var tab = _settingsPanel != null ? _settingsPanel.ActiveTabButton : null;
            if (tab != null)
            {
                int idx = _rows.IndexOf(tab);
                if (idx >= 0) return idx;
            }
            for (int i = 0; i < _rows.Count; i++)
                if (IsSettingsTopBar(_rows[i])) return i;
            return -1;
        }

        private void WireButtons()
        {
            // 主页按钮 → 统一确认入口（鼠标点击走这里；键盘/手柄确认走 ConfirmRootButton，
            // 两者最终都收敛到同一套分支，避免"鼠标能用、键盘不能"的分叉）
            if (rootButtons != null)
            {
                for (int i = 0; i < rootButtons.Length; i++)
                {
                    if (rootButtons[i] == null) continue;
                    int idx = i;
                    rootButtons[i].onClick.RemoveAllListeners();
                    rootButtons[i].onClick.AddListener(() => ConfirmRootButton(idx));
                }
            }

            Wire("PlayerInc", () => ChangePlayer(+1));
            Wire("PlayerDec", () => ChangePlayer(-1));
            Wire("AiInc", () => ChangeAi(+1));
            Wire("AiDec", () => ChangeAi(-1));
            Wire("StartGameBtn", StartGame);
            Wire("EnterTrainingBtn", StartTraining);

            // 设备行按钮（问题③修复：此前未接 onClick → 鼠标点击 DevP 行无任何反应）
            Wire("DevP1", () => CycleDevice(0, +1));
            Wire("DevP2", () => CycleDevice(1, +1));
            Wire("DevP3", () => CycleDevice(2, +1));
            Wire("DevP4", () => CycleDevice(3, +1));
        }

        // 【做什么】各模式入口：每个模式打开**独立的**面板（不再挤在一个 Tab 面板里）
        // 【映射】1=比赛模式  3=冒险模式(闯关)  4=无尽模式
        private void OpenCompetition(int rootIndex)
        {
            _rootIndex = rootIndex;

            switch (rootIndex)
            {
                case 1:
                    MatchModePanel.Show(MatchModePanel.Mode.Tournament);
                    break;
                case 3:
                    // 【M22·角色专属剧情】冒险模式先选人：每个角色有自己的章节与关卡，
                    //   角色不定下来就没法生成剧情。选完由 CompetitionManager.OpenArcadeAfterSelect
                    //   打开冒险面板（那里会显示"你是谁的视角"）。
                    SuperSmashLike.Core.CompetitionManager.EnsureInstance()
                        .OpenCharacterSelectForArcade();
                    break;
                case 4:
                    // 【M11-5】无尽流程：先选人 → 再难度 → 再路线
                    SuperSmashLike.Core.CompetitionManager.EnsureInstance()
                        .OpenCharacterSelectForEndless();
                    break;
                default:
                    MatchModePanel.Show(MatchModePanel.Mode.Tournament);
                    break;
            }
        }

        // 【做什么】主页按钮的统一"确认"入口（鼠标 onClick 与键盘/手柄确认共用）
        // 【重点】此前键盘确认走的是 OpenPage(_rootIndex)，完全绕过 onClick ——
        //   导致鼠标点能开赛事中心、键盘按 J/回车却仍进旧的占位页。
        //   凡是"按钮语义"分支都必须收敛到这一个方法，避免两条路径行为分叉。
        // 【做什么】主页按钮的统一"确认"入口（鼠标 onClick 与键盘/手柄确认共用）
        // 【重点·同帧去重】键盘 J 会走两条路：
        //   ① 本面板 Update 里的 UINavigator.Poll() → Submit
        //   ② EventSystem 的 Submit 派发给当前选中按钮 → onClick
        //   不去重就会"开一次页面又立刻关掉"，表现为按 J 后跳回开头页。
        private int _lastConfirmFrame = -1;

        private void ConfirmRootButton(int rootIndex)
        {
            if (_lastConfirmFrame == Time.frameCount) return;
            _lastConfirmFrame = Time.frameCount;

            // 【Q07 2026-12-07】运行时追加的"退出游戏"按钮没有对应 Page，
            //   旧代码走到 OpenPage(7) 因 pages[7] 为空直接 return —— 表现为
            //   "手柄/键盘选得中、按 A 却毫无反应"（只有鼠标点能退）。
            //   这里显式拦下退出按钮，与 onClick 走同一个出口。
            if (rootButtons != null && rootIndex >= 0 && rootIndex < rootButtons.Length &&
                rootButtons[rootIndex] != null && rootButtons[rootIndex].name == QuitButtonName)
            {
                ConfirmRootButtonQuit();
                return;
            }

            if (IsCompetitionEntry(rootIndex))
            {
                OpenCompetition(rootIndex);
                return;
            }

            _rootIndex = rootIndex;
            OpenPage(rootIndex);
        }

        // 【做什么】该主页按钮是否已接入赛事中心
        // 【注意】新增赛事入口时只需改这里 + OpenCompetition 的映射
        private static bool IsCompetitionEntry(int rootIndex)
            => rootIndex == 1 || rootIndex == 3 || rootIndex == 4;

        private void Wire(string btnName, UnityEngine.Events.UnityAction action)
        {
            foreach (var b in GetComponentsInChildren<Button>(true))
            {
                if (b != null && b.name == btnName)
                {
                    b.onClick.RemoveAllListeners();
                    b.onClick.AddListener(action);
                }
            }
        }

        // 【做什么】解析 Page6 下的 SettingsPanel（编辑器向导生成；允许为空，方便旧场景）
        private void ResolveSettingsPanel()
        {
            var next = (pages != null && pages.Length > 6 && pages[6] != null)
                ? pages[6].GetComponentInChildren<SettingsPanel>(true)
                : null;

            if (next != _settingsPanel)
            {
                if (_settingsPanel != null)
                    _settingsPanel.LayoutChanged -= OnSettingsLayoutChanged;
                _settingsPanel = next;
            }

            // 重复订阅前先退订，保证 OnEnable 多次调用也只挂一次
            if (_settingsPanel != null)
            {
                _settingsPanel.LayoutChanged -= OnSettingsLayoutChanged;
                _settingsPanel.LayoutChanged += OnSettingsLayoutChanged;
            }
        }

        // 【做什么】设置页内切 Tab / 切方案 / 重建重绑定行后，刷新主菜单导航列表
        private void OnSettingsLayoutChanged()
        {
            if (_page != 6 || pages == null || pages.Length <= 6 ||
                pages[6] == null || !pages[6].activeSelf)
                return;

            RebuildRowsKeepSelection();

            // 【重点】确认 Tab 后直接把焦点送到新页第一行，不再要求玩家先按一次↓。
            if (_settingsPanel != null && _settingsPanel.ConsumeFocusContentRequest())
            {
                var tab = _settingsPanel.ActiveTabButton;
                var first = tab != null
                    ? MenuLayoutNavigation.FindNext(
                        _rows, tab, 0, 1, item => !IsSettingsTopBar(item))
                    : null;
                if (first != null) SelectSettingsRow(first);
            }
        }

        // 【做什么】把个人中心（Page5）与设置（Page6）拉成全屏，并放大设置内容
        // 【为什么】两页此前是中心 1000x640，在 1920x1080 下只占一半，主人反馈"显示太小"
        private void ApplyPageLayout()
        {
            if (pages == null) return;
            if (pages.Length > 5) SetFullScreenPage(pages[5]);
            if (pages.Length > 6) SetFullScreenPage(pages[6]);
            FitSettingsContent();
        }

        private static void SetFullScreenPage(GameObject page)
        {
            if (page == null) return;
            var rt = page.GetComponent<RectTransform>();
            if (rt == null) return;

            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;
            rt.localScale = Vector3.one;
        }

        // 【做什么】按满屏页尺寸缩放 SettingsPanel 的内容根节点
        // 【注意】Page6 在 OnEnable 时尚未激活，rect 可能仍是旧的 1000x640；
        //         因此用父级 MainMenuRoot 的尺寸算，而不是用 Page6.rect。
        private void FitSettingsContent()
        {
            if (_settingsPanel == null || _settingsPanel.contentRoot == null) return;
            if (pages == null || pages.Length <= 6 || pages[6] == null) return;

            var pageRt = pages[6].GetComponent<RectTransform>();
            var contentRt = _settingsPanel.contentRoot.GetComponent<RectTransform>();
            if (pageRt == null || contentRt == null) return;

            var parentRt = pageRt.parent as RectTransform;
            float w = parentRt != null && parentRt.rect.width > 1f ? parentRt.rect.width : Screen.width;
            float h = parentRt != null && parentRt.rect.height > 1f ? parentRt.rect.height : Screen.height;

            float sx = (w - 80f) / Mathf.Max(1f, contentRt.rect.width);
            float sy = (h - 80f) / Mathf.Max(1f, contentRt.rect.height);
            float scale = Mathf.Clamp(Mathf.Min(sx, sy), 0.75f, 1.6f);

            contentRt.localScale = new Vector3(scale, scale, 1f);
            contentRt.anchoredPosition = Vector2.zero;
        }

        // 【做什么】运行时构建个人中心（Page5）的大尺寸布局
        // 【为什么】原页面只有一行"个人中心（占位）"，需要标题、统计、对战记录、返回与按键提示
        private void EnsurePersonalCenterPage()
        {
            if (pages == null || pages.Length <= 5 || pages[5] == null) return;

            var page = pages[5];
            var existing = page.transform.Find("PersonalCenterContent");
            if (existing != null)
            {
                _personalStats = existing.Find("StatsCard/StatsText")?.GetComponent<TMP_Text>();
                return;
            }

            var placeholder = page.transform.Find("P5Info");
            TMP_FontAsset font = null;
            if (placeholder != null)
            {
                var placeholderText = placeholder.GetComponent<TMP_Text>();
                if (placeholderText != null) font = placeholderText.font;
                placeholder.gameObject.SetActive(false);
            }
            if (font == null) font = TMP_Settings.defaultFontAsset;

            // 兼容旧运行时入口（若热重载前已生成）：隐藏后由新布局接管
            var legacyBtn = page.transform.Find("OpenRecordsBtn");
            if (legacyBtn != null) legacyBtn.gameObject.SetActive(false);

            var contentGo = new GameObject("PersonalCenterContent", typeof(RectTransform));
            contentGo.transform.SetParent(page.transform, false);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = contentRt.anchorMax = new Vector2(0.5f, 0.5f);
            contentRt.pivot = new Vector2(0.5f, 0.5f);
            contentRt.sizeDelta = new Vector2(1600f, 900f);
            contentRt.anchoredPosition = Vector2.zero;

            var pageRt = page.GetComponent<RectTransform>();
            var parentRt = pageRt != null ? pageRt.parent as RectTransform : null;
            float pw = parentRt != null && parentRt.rect.width > 1f ? parentRt.rect.width : Screen.width;
            float ph = parentRt != null && parentRt.rect.height > 1f ? parentRt.rect.height : Screen.height;
            float scale = Mathf.Clamp(Mathf.Min(pw / 1600f, ph / 900f) * 0.96f, 0.55f, 1.15f);
            contentRt.localScale = new Vector3(scale, scale, 1f);

            CreateMenuText(contentGo.transform, "Title", "个人中心", font, 64f, Color.black,
                new Vector2(0f, 330f), new Vector2(1200f, 90f), TextAlignmentOptions.Center, FontStyles.Bold);
            CreateMenuText(contentGo.transform, "Subtitle", "查看生涯数据与最近对战", font, 30f,
                new Color(0.18f, 0.18f, 0.18f), new Vector2(0f, 250f), new Vector2(1200f, 48f),
                TextAlignmentOptions.Center);

            var cardGo = new GameObject("StatsCard", typeof(RectTransform), typeof(Image));
            cardGo.transform.SetParent(contentGo.transform, false);
            var cardRt = cardGo.GetComponent<RectTransform>();
            cardRt.anchorMin = cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = new Vector2(0f, 100f);
            cardRt.sizeDelta = new Vector2(1200f, 160f);
            var cardImg = cardGo.GetComponent<Image>();
            cardImg.color = new Color(1f, 1f, 1f, 0.58f);
            cardImg.raycastTarget = false;

            _personalStats = CreateMenuText(cardGo.transform, "StatsText", "", font, 32f, Color.black,
                Vector2.zero, new Vector2(1120f, 120f), TextAlignmentOptions.Center);

            // 【Q29 修复 2026-12-05】三个按钮必须按"高度 + 间距"排，不能凭感觉给 y：
            //   旧值 -70 / -170 / -190 → 后两个只差 20px，而按钮高 88 与 68，
            //   于是「返回主菜单」直接压在「角色生涯 / 奖杯」上，文字被裁成半截（看着像乱码）。
            //   新排布：-70（高88）/ -175（高88）/ -280（高68），
            //   间隙 = 175-70-88 = 17px、280-175-88 = 17px，互不重叠。
            const float btnH = 88f;
            const float gap = 16f;

            float y0 = -70f;
            float y1 = y0 - btnH - gap;                       // -174
            float y2 = y1 - btnH - gap;                       // -278

            CreateMenuButton(contentGo.transform, "PersonalRecordsBtn", "对战记录", font,
                new Vector2(0f, y0), new Vector2(520f, btnH), MatchHistoryPanel.Show);

            CreateMenuButton(contentGo.transform, "PersonalCareerBtn", "角色生涯 / 奖杯", font,
                new Vector2(0f, y1), new Vector2(520f, btnH), CareerPanel.Show);

            CreateMenuButton(contentGo.transform, "PersonalBackBtn", "返回主菜单", font,
                new Vector2(0f, y2), new Vector2(340f, 68f), ShowRoot);

            CreateMenuText(contentGo.transform, "Hint", "J / 回车 确定    K / Esc 返回", font, 24f,
                new Color(0.25f, 0.25f, 0.25f), new Vector2(0f, y2 - 68f), new Vector2(1000f, 40f),
                TextAlignmentOptions.Center);

            UpdatePersonalStats();
        }

        private void UpdatePersonalStats()
        {
            if (_personalStats == null) return;

            var summary = MatchHistoryStore.BuildSummary();
            string topCharacter = summary.characterUsage.Count > 0
                ? $"最常用：{summary.characterUsage[0].fighterName}（{summary.characterUsage[0].uses} 场）"
                : "最常用：暂无记录";
            _personalStats.text =
                $"总场次 {summary.totalMatches}     人类胜率 {summary.humanWinRate * 100f:0.0}%\n{topCharacter}";
        }

        private static TMP_Text CreateMenuText(Transform parent, string name, string text,
            TMP_FontAsset font, float fontSize, Color color, Vector2 pos, Vector2 size,
            TextAlignmentOptions align, FontStyles style = FontStyles.Normal)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.fontStyle = style;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Button CreateMenuButton(Transform parent, string name, string label,
            TMP_FontAsset font, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction action)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            // 【注意】Button 的 ColorTint 会与 targetGraphic.color 相乘：
            // 这里必须留白色底，normal/selected 才能得到深蓝/亮黄，而不是被压暗。
            img.color = Color.white;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = new Color(0.18f, 0.22f, 0.30f, 1f);
            colors.selectedColor = new Color(1f, 0.85f, 0.2f, 1f);
            colors.highlightedColor = new Color(1f, 0.85f, 0.2f, 1f);
            colors.pressedColor = new Color(0.8f, 0.68f, 0.16f, 1f);
            btn.colors = colors;
            btn.onClick.AddListener(action);

            var labelText = CreateMenuText(go.transform, "Text", label, font, 32f, Color.white,
                Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
            var labelRt = labelText.rectTransform;
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = Vector2.zero;
            labelRt.offsetMax = Vector2.zero;

            return btn;
        }

        // ============================================================
        // 【M18·缺口1】逐槽位配置
        //   设计文档要求："空位填补 CPU，可手动切换玩家 / CPU / 空位"，
        //   以及"多人独立选人锁定"、"4 人位置随机生成"。
        //   旧实现只有"玩家人数 / AI 数量"两个全局滑条 —— 它假设人类永远占前 N 槽，
        //   无法表达"槽位 1 = CPU、槽位 2 = 玩家、槽位 3 = 空位"这种真实配置。
        //   现在改为 4 行，每行独立循环 5 种取值。
        // ============================================================

        /// <summary>槽位取值 → 显示名</summary>
        public static string SlotChoiceName(int c)
        {
            switch (c)
            {
                case 0: return "玩家·键盘P1区";
                case 1: return "玩家·键盘P2区";
                case 2: return "玩家·手柄";
                case 3: return "CPU";
                default: return "空位";
            }
        }

        /// <summary>槽位取值是否是玩家（0/1/2）</summary>
        private static bool IsHumanChoice(int c) => c >= 0 && c <= 2;

        /// <summary>当前配置里的人类数量</summary>
        public int SlotHumanCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < 4; i++) if (IsHumanChoice(slotChoice[i])) n++;
                return n;
            }
        }

        /// <summary>当前配置里的 CPU 数量</summary>
        public int SlotCpuCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < 4; i++) if (slotChoice[i] == 3) n++;
                return n;
            }
        }

        /// <summary>
        /// 【做什么】把槽位配置规整到"可开战"状态。
        /// 【规则】① 至少 1 个玩家（全是 CPU 就没人玩了）；
        ///        ② 至少 1 个对手（只有 1 个玩家时必须有至少 1 个 CPU，否则开不了局）；
        ///        ③ 空位不占位，不受 4 人上限影响。
        /// 【注意】规整会直接改 slotChoice，调用方随后必须 RefreshCounts 刷新显示。
        /// </summary>
        private void NormalizeSlotChoices()
        {
            if (slotChoice == null || slotChoice.Length < 4)
            {
                var grown = new int[4];
                for (int i = 0; i < grown.Length; i++) grown[i] = 4;
                if (slotChoice != null)
                    for (int i = 0; i < slotChoice.Length && i < grown.Length; i++) grown[i] = slotChoice[i];
                slotChoice = grown;
            }

            for (int i = 0; i < 4; i++)
                if (slotChoice[i] < 0 || slotChoice[i] > 4) slotChoice[i] = 4;

            // ① 没有玩家 → 槽位 1 变成玩家（键盘P1区）
            if (SlotHumanCount == 0) slotChoice[0] = 0;

            // ② 只有 1 个玩家且没有 CPU → 找第一个空位补一个 CPU
            if (SlotHumanCount == 1 && SlotCpuCount == 0)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (slotChoice[i] == 4) { slotChoice[i] = 3; break; }
                }
                // 全被占满（4 个玩家）时无需补：4 人本地对战本身就是合法局
            }
        }

        /// <summary>循环改某个槽位的类型（dir=+1/-1）</summary>
        public void CycleSlot(int slot, int dir)
        {
            if (slot < 0 || slot >= 4) return;
            if (slotChoice == null || slotChoice.Length < 4) NormalizeSlotChoices();

            slotChoice[slot] = (slotChoice[slot] + dir + 5) % 5;
            NormalizeSlotChoices();
            RefreshCounts();
            RebuildRowsKeepSelection();
        }

        /// <summary>
        /// 【做什么】运行时在 Page0 生成 4 个槽位行，并隐藏旧的"玩家人数 / AI 数量 / 设备行"。
        /// 【为什么】Page0 纵向已排满（StartGameBtn 在 anchorY=-0.1），旧两组滑条 + 4 行设备
        ///   与新槽位行语义重叠；保留旧控件会让人误以为两处都能配。这里统一收敛到槽位行。
        /// </summary>
        private void EnsureSlotRows()
        {
            if (pages == null || pages.Length == 0 || pages[0] == null) return;

            var page = pages[0].transform;

            // 旧控件：隐藏（不销毁 —— 编辑器向导再生成时还要用这些名字接线）
            string[] legacy =
            {
                "PlayerTitle", "PlayerDec", "PlayerCount", "PlayerInc",
                "AiTitle", "AiDec", "AiCount", "AiInc",
                "DevRow0", "DevRow1", "DevRow2", "DevRow3"
            };
            foreach (var nm in legacy)
            {
                var t = page.Find(nm);
                if (t != null) t.gameObject.SetActive(false);
            }
            if (deviceRowObjs != null)
                for (int i = 0; i < deviceRowObjs.Length; i++)
                    if (deviceRowObjs[i] != null) deviceRowObjs[i].SetActive(false);

            // 已生成则只刷新文字
            var existing = page.Find("SlotRow0");
            if (existing != null)
            {
                RefreshCounts();
                return;
            }

            TMP_FontAsset font = null;
            if (playerCountLabel != null) font = playerCountLabel.font;
            if (font == null && aiCountLabel != null) font = aiCountLabel.font;
            if (font == null) font = TMP_Settings.defaultFontAsset;

            if (slotRowObjs == null || slotRowObjs.Length < 4) slotRowObjs = new GameObject[4];
            if (slotLabels == null || slotLabels.Length < 4) slotLabels = new TMP_Text[4];

            for (int i = 0; i < 4; i++)
            {
                float ay = 0.60f - i * 0.145f;   // 0.60 / 0.455 / 0.31 / 0.165

                var row = new GameObject($"SlotRow{i}", typeof(RectTransform));
                row.transform.SetParent(page, false);
                var rrt = row.GetComponent<RectTransform>();
                rrt.anchorMin = rrt.anchorMax = new Vector2(0.5f, ay);
                rrt.pivot = new Vector2(0.5f, 0.5f);
                rrt.sizeDelta = new Vector2(900f, 50f);
                rrt.anchoredPosition = Vector2.zero;
                slotRowObjs[i] = row;

                var title = CreateMenuText(row.transform, $"SlotTitle{i}", $"槽位 {i + 1}",
                    font, 30f, Color.black, new Vector2(-260f, 0f), new Vector2(200f, 44f),
                    TextAlignmentOptions.Right);

                int captured = i;
                var btn = CreateMenuButton(row.transform, $"Slot{i + 1}",
                    SlotChoiceName(slotChoice[i]), font, new Vector2(70f, 0f),
                    new Vector2(340f, 48f), () => CycleSlot(captured, +1));
                slotLabels[i] = btn.GetComponentInChildren<TMP_Text>(true);
                if (slotLabels[i] != null) slotLabels[i].color = Color.white;

                // 让标题文字与按钮文字同色（CreateMenuButton 的 label 是白色，行标题默认黑）
                if (title != null) title.color = Color.black;
            }

            // 开始游戏按钮挪到更下方，避免与新行重叠
            var start = page.Find("StartGameBtn");
            if (start != null)
            {
                var srt = start as RectTransform;
                if (srt != null)
                {
                    srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 0.02f);
                    srt.anchoredPosition = Vector2.zero;
                }
            }

            RefreshCounts();
        }

        /// <summary>
        /// 【做什么】循环改"玩家人数"（旧接口，保留给编辑器连线 / 外部脚本）。
        /// 【M18 之后】语义 = 把第一个空位变玩家 / 把最后一个玩家变空位。
        /// </summary>
        public void ChangePlayer(int d)
        {
            if (d == 0) return;
            if (d > 0)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (slotChoice[i] == 4) { slotChoice[i] = 0; break; }
                    if (slotChoice[i] == 3) { slotChoice[i] = 0; break; }
                }
            }
            else
            {
                for (int i = 3; i >= 0; i--)
                {
                    if (IsHumanChoice(slotChoice[i]))
                    {
                        // 至少保留 1 个玩家
                        if (SlotHumanCount <= 1) break;
                        slotChoice[i] = 4;
                        break;
                    }
                }
            }
            NormalizeSlotChoices();
            RefreshCounts();
            RebuildRowsKeepSelection();
        }

        /// <summary>
        /// 【做什么】循环改"AI 数量"（旧接口，保留给编辑器连线 / 外部脚本）。
        /// 【M18 之后】语义 = 把第一个空位变 CPU / 把最后一个 CPU 变空位。
        /// </summary>
        public void ChangeAi(int d)
        {
            if (d == 0) return;
            if (d > 0)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (slotChoice[i] == 4) { slotChoice[i] = 3; break; }
                }
            }
            else
            {
                for (int i = 3; i >= 0; i--)
                {
                    if (slotChoice[i] == 3)
                    {
                        slotChoice[i] = 4;
                        break;
                    }
                }
                // 单人不能没有对手：由 NormalizeSlotChoices 兜底补回
            }
            NormalizeSlotChoices();
            RefreshCounts();
            RebuildRowsKeepSelection();
        }

        // 【做什么】设置页下拉框的 caption 刷新（不依赖 TMP 模板）
        // 【Q09】这些下拉框的 template 已被摘除（改成左右切换的值行），
        //   调 RefreshShownValue() 会打 "template is not assigned" 的红色报错，
        //   所以这里自己写 caption 文本并补上 ◄ ► 标记。
        private static void RefreshCyclerCaption(TMP_Dropdown dd)
        {
            if (dd == null || dd.captionText == null) return;
            if (dd.options == null || dd.options.Count == 0) return;

            int idx = Mathf.Clamp(dd.value, 0, dd.options.Count - 1);
            string label = dd.options[idx] != null ? dd.options[idx].text : string.Empty;
            // 用 \u 转义而不是字面量，避免源码编码/编辑器差异带来的字面量问题
            dd.captionText.text = "\u25C4  " + label + "  \u25BA";   // ◄ 值 ►
            dd.captionText.alignment = TextAlignmentOptions.Center;
        }

        // 【做什么】当前 AI 的合法下限（供 UI 提示与调试）
        public int AiMin => playerCount <= 1 ? 1 : 0;
        public int AiMax => Mathf.Max(AiMin, 4 - playerCount);

        private static string DeviceName(int d) => d == 2 ? "手柄" : (d == 1 ? "键盘P2区" : "键盘P1区");

        /// <summary>
        /// 【做什么】从 slotChoice 推导 playerCount / aiCount，并刷新所有显示。
        /// 【重点】M18 起 slotChoice 是唯一权威数据源：playerCount / aiCount 只是它的投影，
        ///   供旧代码（InputManager、MatchManager、FighterSpawnService 的兜底路径）读取。
        /// </summary>
        private void RefreshCounts()
        {
            NormalizeSlotChoices();

            playerCount = Mathf.Max(1, SlotHumanCount);
            aiCount = SlotCpuCount;

            if (playerCountLabel != null) playerCountLabel.text = playerCount.ToString();
            if (aiCountLabel != null) aiCountLabel.text = aiCount.ToString();

            for (int i = 0; i < 4; i++)
            {
                if (slotLabels != null && i < slotLabels.Length && slotLabels[i] != null)
                    slotLabels[i].text = SlotChoiceName(slotChoice[i]);
            }

            // 旧设备行：M18 起已并入槽位行，全部保持隐藏
            if (deviceRowObjs != null)
                for (int i = 0; i < deviceRowObjs.Length; i++)
                    if (deviceRowObjs[i] != null) deviceRowObjs[i].SetActive(false);
            if (devLabels != null)
                for (int i = 0; i < devLabels.Length; i++)
                    if (devLabels[i] != null) devLabels[i].text = DeviceName(devChoice[i]);
        }

        private static int DevIndexFromName(string n)
        {
            int i = n.IndexOf("DevP");
            if (i < 0) return -1;
            int d = i + 4;
            if (d < n.Length && n[d] >= '1' && n[d] <= '4') return n[d] - '1';
            return -1;
        }

        private void CycleDevice(int player, int dir)
        {
            if (player < 0 || player >= devChoice.Length) return;
            devChoice[player] = (devChoice[player] + dir + 3) % 3;
            RefreshCounts();
        }

        /// <summary>
        /// 【做什么】把主菜单的槽位配置写进 GameManager，然后进入选人。
        /// 【写入内容】slotKinds（权威）+ playerDevice（每个 pid 的设备）+ playerCount/aiCount（投影）。
        /// 【顺序】先写 slotKinds 再 SyncCountsFromSlots，保证三个字段一致。
        /// </summary>
        public void StartGame()
        {
            var gm = GameManager.Instance;
            if (gm != null)
            {
                NormalizeSlotChoices();

                if (gm.slotKinds == null || gm.slotKinds.Length < 4)
                    gm.slotKinds = new GameManager.SlotKind[4];

                for (int i = 0; i < 4; i++)
                {
                    int c = slotChoice[i];
                    if (IsHumanChoice(c))
                    {
                        gm.slotKinds[i] = GameManager.SlotKind.Human;
                        gm.playerDevice[i] = c;     // 0=键盘P1区 1=键盘P2区 2=手柄
                    }
                    else if (c == 3)
                    {
                        gm.slotKinds[i] = GameManager.SlotKind.Cpu;
                        gm.playerDevice[i] = 2;     // CPU 不需要输入设备，占位写手柄
                    }
                    else
                    {
                        gm.slotKinds[i] = GameManager.SlotKind.Empty;
                        gm.playerDevice[i] = 2;
                    }
                }

                // 单人：唯一的人类同时接受键鼠与手柄（掩码在 InputManager.Start 里判定）
                if (SlotHumanCount <= 1)
                {
                    int solo = -1;
                    for (int i = 0; i < 4; i++)
                        if (IsHumanChoice(slotChoice[i])) { solo = i; break; }
                    if (solo >= 0) gm.playerDevice[solo] = 0;
                }

                gm.SyncCountsFromSlots();
                // 开局前重新洗出生点，保证 4 人生成位置随机（缺口2）
                var mm = MatchManager.Instance;
                gm.RandomizeSpawnAssignment(mm != null && mm.spawnPoints != null ? mm.spawnPoints.Length : 0);
            }

            gm?.CancelTrainingRequest();
            gm?.SwitchState(GameState.CharacterSelect);
        }

        public void StartTraining()
        {
            GameManager.Instance?.RequestTraining();
        }

        #endregion
    }
}
