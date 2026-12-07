using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// TrainingMenuPanel — 训练菜单（Esc 开关）
// 视觉/交互沿用暂停菜单：垂直按钮列 + 黄色选中高亮；行文字显示当前开关状态
//   0 继续（关闭菜单）
//   1 CPU（木桩）   开/关
//   2 无敌          开/关
//   3 慢动作        开/关
//   4 判定框        开/关
//   5 帧数据面板    开/关
//   6 HUD           开/关
//   7 位置 / 状态   > 【M18-B1】打开摆位子页（原"重置位置"）
//   8 退出训练
// 【M18-B1/B2】标签页扩到 4 个：训练 / 摆位·状态 / 预设 / 主菜单
//   摆位页：P1/P2 各 13 行（重置 / 左中右上平台 / XY 微调 / 伤害 0·50·100·150）
//   预设页：保存槽 1-3 / 加载槽 1-3 / 清空全部 / 返回训练页
// 导航：↑↓ / W S / 手柄左摇杆·十字键 移动
//   J / 小键盘1 / 回车 / 空格 / 手柄A 确认
//   K / 小键盘2 / 手柄B 关闭（Esc 由 TrainingModeController 统一 toggle）
// ============================================================
namespace SuperSmashLike.Training
{
    public class TrainingMenuPanel : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Header("每行右侧的 开/关 状态字（留空则自动按名字 Status/State 或文本 开/关 查找）")]
        public TMP_Text[] rowStatusTexts = new TMP_Text[9];

        [Header("Refs")]
        public TrainingModeController controller;
        public TrainingBoxOverlay boxOverlay;
        public TrainingFrameDataPanel framePanel;

        [Header("标签页（横向）")]
        public GameObject trainPage;      // 训练页（现有 9 行）
        public GameObject mainPage;       // 主菜单页
        public Button[] tabButtons;       // 顶部标签按钮
        public TMP_Text tabTitle;         // 当前页名
        public Button[] mainButtons;      // 主菜单页按钮（继续 / 退出训练）

        // 【M18-B1/B2】子页：摆位 / 预设。
        // 【为什么运行时自建而不是让向导摆】这两个页的行数是"每玩家 13 行 × 2"，
        //   写进 TrainingSceneWizard 会让那个 664 行的向导再膨胀一大截，
        //   而且以后调行数还要重跑向导。运行时按同一套按钮模板克隆即可，
        //   外观与现有行完全一致（模板就是 rowButtons[0]）。
        [Header("子页（留空 = 运行时自建）")]
        public GameObject placePage;      // 摆位页（B1）
        public GameObject presetPage;     // 预设页（B2）

        [Header("Rows（按顺序）0继续 1CPU 2无敌 3慢动作 4判定框 5帧数据 6HUD 7重置 8退出")]
        public Button[] rowButtons = new Button[9];
        public TextMeshProUGUI[] rowLabels = new TextMeshProUGUI[9];

        [Header("Nav")]
        [Tooltip("选中高亮色（黄色，与暂停菜单一致）")]
        public Color selectionColor = new Color(1f, 0.85f, 0.2f, 1f);
        public float navRepeatDelay = SuperSmashLike.UI.MenuInputBridge.NavInitialDelay;

        #endregion

        #region 2. 运行时状态

        private int _index;
        private int _tab;
        private TMP_Text[] _rowStatus;   // 每行右侧的"开/关"状态字
        private SuperSmashLike.UI.MoveListUI _moveList;

        // 【M18-B1/B2】子页导航：每页一组按钮，与 _index 配合做上下选择
        private Button[] _placeButtons;
        private TMP_Text[] _placeLabels;
        private Button[] _presetButtons;
        private TMP_Text[] _presetLabels;
        private bool _subPagesBuilt;

        /// <summary>【M18-B1】按平铺下标触发摆位行（下标 = pid * 13 + row）。</summary>
        private void ActivatePlaceByIndex(int index)
        {
            if (index < 0) return;
            int pid = index / PlaceRowsPerPlayer;
            int row = index % PlaceRowsPerPlayer;
            if (pid > 1) return;
            ActivatePlaceRow(pid, row);
        }

        /// <summary>【M18-B2】按平铺下标触发预设行。</summary>
        private void ActivatePresetByIndex(int index) => ActivatePresetRow(index);

        private Button[] ActiveButtons
        {
            get
            {
                if (_tab == 1) return mainButtons;
                if (_tab == 2) return _placeButtons;
                if (_tab == 3) return _presetButtons;
                return rowButtons;
            }
        }

        #endregion

        #region 3. 生命周期

        private void OnEnable()
        {
            _index = 0;
            // 引用兜底（重排布局后组件引用可能丢失 → 开关点了没反应）
            if (controller == null) controller = Object.FindObjectOfType<TrainingModeController>(true);
            if (boxOverlay == null) boxOverlay = Object.FindObjectOfType<TrainingBoxOverlay>(true);
            if (framePanel == null) framePanel = Object.FindObjectOfType<TrainingFrameDataPanel>(true);

            OrderMainButtons();   // 主菜单按钮按视觉位置(上→下)排序，保证循环顺序与所见一致
            NormalizeHeader();    // 【U11】标题/标签栏重排（旧场景里 Title 与 TabBtn0 压在一起）

            ApplyRowColors();
            ApplyRowClicks();
            StretchStatusTexts();
            Refresh();

            // 【U22】打开菜单时焦点落在**父级标签栏**（而不是直接进子页），
            //   与设置页一致：先选页签，按确认才进子页。
            _focusLevel = FocusTabs;
            _tabIndex = _tab;
            SelectTab(_tab);
            UpdateTabHighlightForFocus();
        }

        // 【做什么】取某行的"开/关"状态字：优先用接线，其次自动按名字/内容查找（不再运行时新建）
        private TMP_Text StatusText(int i)
        {
            if (rowStatusTexts != null && i < rowStatusTexts.Length && rowStatusTexts[i] != null)
                return rowStatusTexts[i];

            if (rowButtons != null && i < rowButtons.Length && rowButtons[i] != null)
            {
                foreach (var t in rowButtons[i].GetComponentsInChildren<TMP_Text>(true))
                {
                    if (t == null) continue;
                    var n = t.gameObject.name;
                    if (n.Contains("Status") || n.Contains("State") || t.text == "开" || t.text == "关")
                        return t;
                }
            }
            return null;
        }

        // 【做什么】把每行的状态字拉伸到与按钮一样大
        private void StretchStatusTexts()
        {
            if (rowButtons == null) return;
            for (int i = 0; i < rowButtons.Length; i++)
            {
                var st = StatusText(i);
                if (st == null) continue;
                var rt = st.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
        }

        // 【做什么】把训练菜单的"标题 + 标签栏"按像素级重排，消除重叠（U11）
        // ------------------------------------------------------------
        // 【实测证据（2026-12-05，csharp-exec 读真实坐标）】
        //   世界坐标：Title y=972 / TabBtn y=1015 / TabTitle y=929 —— 三者互相压住
        // 【坐标换算】菜单根是满屏矩形，中心在世界 (960,540)：
        //   世界 y=1015 → 相对中心 +475；世界 y=972 → +432；世界 y=929 → +389
        // 【新布局（相对中心）】
        //   标签栏 +492（高 48 → +468..+516）
        //   页标题 +436（高 40 → +416..+456）
        //   第一行 +390 起往下（见 NormalizeRows）
        // 三块区间互不重叠，且都在屏幕内（+540 是顶边）。
        private void NormalizeHeader()
        {
            // 【顺序】先补足 4 个标签按钮，再统一摆位 —— EnsureFourTabs 会按旧坐标克隆，
            //   若在它之前摆位，新克隆出来的按钮会用错误的 anchoredPosition。
            EnsureFourTabs();

            NormalizeRows();

            // 标签栏：以中心为轴排成一行（4 个标签，宽 160 / 间距 12）
            if (tabButtons != null && tabButtons.Length > 0)
            {
                const float tabW = 160f;
                const float tabGap = 12f;
                float totalW = tabButtons.Length * tabW + (tabButtons.Length - 1) * tabGap;
                float startX = -totalW * 0.5f + tabW * 0.5f;

                for (int i = 0; i < tabButtons.Length; i++)
                {
                    var b = tabButtons[i];
                    if (b == null) continue;
                    var rt = b.transform as RectTransform;
                    if (rt == null) continue;
                    rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(tabW, 48f);
                    rt.anchoredPosition = new Vector2(startX + i * (tabW + tabGap), TabBarY);
                }
            }

            // 页标题：放在标签栏下面一行
            if (tabTitle != null)
            {
                var trt = tabTitle.rectTransform;
                trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 0.5f);
                trt.pivot = new Vector2(0.5f, 0.5f);
                trt.sizeDelta = new Vector2(420f, 40f);
                trt.anchoredPosition = new Vector2(0f, TabTitleY);
            }

            // 「菜单」大标题：原来是 anchorY=0.90（y≈972）压住标签栏 —— 直接隐藏，
            // 因为页标题（TabTitle）已经承担了"当前在哪一页"的信息，两者语义重复。
            var titleTf = transform.Find("Title");
            if (titleTf != null) titleTf.gameObject.SetActive(false);

            // 【U11 追加】中间那个 "01:00" 计时器（CenterTimer）在训练菜单打开时会
            //   正好压在标签栏右侧（实测截图：标签栏 y≈+492，计时器也在 y≈+475 附近）。
            //   训练模式本身没有"限时"，所以直接**隐藏**它 —— 既解决遮挡，
            //   也不影响任何功能（训练不计时）。
            //   【为什么不是挪位】右上角已被 P2 的伤害百分比菱形占用（实测 y≈+492 / x≈+810），
            //   挪过去只会从"压标签"变成"压百分比"，所以隐藏才是干净解法。
            foreach (var t in GetComponentsInChildren<TMP_Text>(true))
            {
                if (t == null || t.name != "CenterTimer") continue;
                t.gameObject.SetActive(false);
            }
            var mhud = GameObject.Find("UI_HUD (Runtime)");
            if (mhud != null)
            {
                var ct = mhud.transform.Find("CenterTimer");
                if (ct != null) ct.gameObject.SetActive(false);
            }
        }

        // 【做什么】训练页各行按钮按"像素级固定行高 + 间距"重排到标题栏下方
        // 【为什么在运行时做】场景里的行位置由向导生成，旧场景仍是旧值；
        //   运行时统一重排可以"旧场景也立刻正确"，不强制重跑向导。
        // 【坐标系·必读】菜单根是**满屏 RectTransform**（1920×1080，中心锚点），
        //   所以 anchoredPosition 的 y 是**相对屏幕中心**的值：y=0 就是屏幕正中，
        //   屏幕顶端 ≈ +540、底端 ≈ -540。
        //   （踩坑记录：第一版直接写了 y=900/1012，那是"世界坐标"的量级 →
        //    整排按钮被顶到屏幕外，只剩最后四行露在下半屏。）
        // 【U23 2026-12-05 造型调整】主人反馈"按钮还是太细长"：
        //   旧尺寸 560×72 → 宽高比 7.8:1，确实像细长条。
        //   改为 **520×96 → 5.4:1**，并配合字号 28；
        //   行距同时从 10 → 8（加高后总高 ≈ 9*96 + 8*8 = 928，仍在屏内）。
        // 【U23 顶栏更贴近】标签栏 +492 → +470，页标题 +436 → +424，第一行 +390 → +360，
        //   三段间距从 56/46 收到 46/64 → 视觉上"父按钮紧贴子内容"。
        private void NormalizeRows()
        {
            var rows = rowButtons;              // 由向导接线的 9 个行按钮，顺序即视觉顺序
            if (rows == null || rows.Length == 0) return;

            for (int i = 0; i < rows.Length; i++)
            {
                var b = rows[i];
                if (b == null) continue;
                var rt = b.transform as RectTransform;
                if (rt == null) continue;

                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(RowWidth, RowHeight);
                rt.anchoredPosition = new Vector2(0f, RowFirstY - i * (RowHeight + RowGap));
            }
        }

        // ============================================================
        // 【U23】训练菜单统一尺寸常量（改这一处即可整体调整造型）
        // ------------------------------------------------------------
        // 【为什么单独提出来】旧代码把 560×72 写死在 NormalizeRows / BuildPresetPage /
        //   BuildPlacePage 三处，改一处忘另两处就会出现"训练页是方的、预设页还是细长条"。
        // ============================================================
        private const float RowWidth   = 520f;
        private const float RowHeight  = 96f;   // 旧 72 → 96（宽高比 7.8:1 → 5.4:1）
        private const float RowGap     = 8f;    // 旧 10 → 8（加高后紧凑一点）
        private const float RowFirstY  = 360f;  // 旧 390 → 360（更贴近顶部标签栏）
        private const float TabBarY    = 470f;  // 旧 492 → 470
        private const float TabTitleY  = 424f;  // 旧 436 → 424
        private const float SubRowHeight = 88f; // 预设/摆位子页行高（与主行同比例）
        private const float SubRowGap    = 8f;
        private const float SubRowFirstY = 400f; // 子页首行（比主行再高一点，给 8 行留空间）

        // 【做什么】切换标签页（横向：训练 / 摆位 / 预设 / 主菜单）
        public void SelectTab(int t)
        {
            _tab = Mathf.Clamp(t, 0, 3);
            _tabIndex = _tab;
            BuildSubPagesIfNeeded();
            if (trainPage != null) trainPage.SetActive(_tab == 0);
            if (placePage != null) placePage.SetActive(_tab == 2);
            if (presetPage != null) presetPage.SetActive(_tab == 3);
            if (mainPage != null) mainPage.SetActive(_tab == 1);
            if (tabTitle != null) tabTitle.text = TabName(_tab);

            // 标签按钮：字体黑色 + 选中用"底色高亮"（不再把字变黄）
            if (tabButtons != null)
                for (int i = 0; i < tabButtons.Length; i++)
                {
                    if (tabButtons[i] == null) continue;
                    var tcb = tabButtons[i].colors;
                    bool on = (i == _tab);
                    tcb.normalColor = on ? selectionColor : Color.white;
                    tcb.selectedColor = selectionColor;
                    tcb.highlightedColor = selectionColor;
                    tabButtons[i].colors = tcb;

                    var t2 = tabButtons[i].GetComponentInChildren<TMP_Text>(true);
                    if (t2 != null) t2.color = Color.black;
                }

            // 【U22】父级高亮由 UpdateTabHighlightForFocus 统一管（页面色 vs 焦点色）
            UpdateTabHighlightForFocus();

            _index = 0;
            Refresh();
            // 【U22】切页后**不**自动选行 —— 焦点留在父级，等确认再进子页
            //   （旧实现在这里调 SelectRow(0)，等于切页就自动进子页，与"确定后进入"矛盾）
        }

        private static string TabName(int tab)
        {
            switch (tab)
            {
                case 1: return "主菜单";
                case 2: return "摆位 / 状态";
                case 3: return "预设";
                default: return "训练";
            }
        }

        // 【做什么】主菜单按钮按 RectTransform 的 y 从大到小排序（上→下），
        //   使方向键循环顺序与界面所见一致（不受重排布局影响）
        private void OrderMainButtons()
        {
            if (mainButtons == null || mainButtons.Length < 2) return;
            System.Array.Sort(mainButtons, (a, b) =>
            {
                if (a == null || b == null) return 0;
                var ra = a.GetComponent<RectTransform>();
                var rb = b.GetComponent<RectTransform>();
                float ya = ra != null ? ra.anchoredPosition.y : 0f;
                float yb = rb != null ? rb.anchoredPosition.y : 0f;
                return yb.CompareTo(ya);
            });
        }

        // 【做什么】主菜单动作：按"按钮上显示的文字"分发（与玩家所见一致，不受物体名/顺序影响）
        private void ActivateMain(int i)
        {
            var act = mainButtons;
            if (act == null || i < 0 || i >= act.Length || act[i] == null) return;

            var t = act[i].GetComponentInChildren<TMP_Text>(true);
            string label = t != null ? t.text : "";

            if (label.Contains("出招表")) ShowMoveList();
            else if (label.Contains("重新开始")) RestartGame();
            else if (label.Contains("标题") || label.Contains("退出")) { if (controller != null) controller.ExitTraining(); }
            else { if (controller != null) controller.SetMenu(false); }   // 继续
        }

        private void RestartGame()
        {
            if (controller != null) controller.ExitTraining();
            // 重新开始 → 走"训练流程"（选人→选图→训练），而不是回普通流程
            if (GameManager.Instance != null) GameManager.Instance.RequestTraining();
        }

        private void ShowMoveList()
        {
            // 【注意】出招表面板平时是关闭(未激活)的，必须 includeInactive=true 才找得到
            var ml = Object.FindObjectOfType<SuperSmashLike.UI.MoveListUI>(true);
            if (ml == null) return;

            ml.transform.SetAsLastSibling();   // 置顶：避免被全屏的训练菜单挡住
            var gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            var fd = gs != null ? gs.GetSelection(0) : null;
            ml.ShowFor(fd, 0, true);
        }

        // 【做什么】给每行按钮绑定 onClick（鼠标点击也能用，不只是键盘索引）
        private void ApplyRowClicks()
        {
            if (rowButtons != null)
                for (int i = 0; i < rowButtons.Length; i++)
                {
                    var b = rowButtons[i]; if (b == null) continue;
                    int idx = i;
                    b.onClick.RemoveAllListeners();
                    b.onClick.AddListener(() => Activate(idx));
                }
            if (tabButtons != null)
                for (int i = 0; i < tabButtons.Length; i++)
                {
                    var b = tabButtons[i]; if (b == null) continue;
                    int idx = i;
                    b.onClick.RemoveAllListeners();
                    b.onClick.AddListener(() => SelectTab(idx));
                }
            // 【注意】不再动 mainButtons 的 onClick —— 留给在 Inspector 手动连线（更可靠）
        }

        // ===== 供 Inspector 里给主菜单按钮连线（public）=====
        public void MenuContinue() { if (controller != null) controller.SetMenu(false); }
        public void MenuRestart() => RestartGame();
        public void MenuShowMoveList() => ShowMoveList();
        public void MenuExitTraining() { if (controller != null) controller.ExitTraining(); }

        // ============================================================
        // 【U22 2026-12-05】训练菜单改为"设置页同款"的父子两级焦点
        // ------------------------------------------------------------
        // 【主人要求】"做出和设置界面一样的父子界面的设计，左右移动切换界面，
        //   确定后进入子界面，然后父界面和子界面不能上下移动切换"。
        //
        // 【模型（与 SettingsPanel 一致）】
        //   父级 = 顶部标签栏（训练 / 主菜单 / 摆位 / 预设）
        //     · **只有 ←→** 能切换页签（上下键在父级无效，原地不动）
        //     · **确认键**才把焦点送进子级（子页第一行）
        //     · 回父级只有一条路：子级第一行按 ↑（或返回键关菜单）
        //   子级 = 当前页的按钮列表
        //     · ↑↓ 只在子级内部移动，**到顶再按 ↑ 才回到父级**，绝不外溢到别的页
        //     · ←→ 在子级**不做任何事**（不切页、不改值），避免"上下顺手切了页"
        //
        // 【为什么旧实现不行】旧代码把 ←→/LB/RB 直接当"切页"，又把 ↑↓ 直接当"选行"，
        //   两层完全平铺在同一维，于是"想选下一行"经常变成"切到下一页"。
        // ============================================================
        private const int FocusTabs = 0;      // 父级：标签栏
        private const int FocusContent = 1;   // 子级：当前页按钮列表

        private int _focusLevel = FocusTabs;
        private int _tabIndex;

        private void Update()
        {
            // 出招表打开时：由本面板负责响应"关闭"键（出招表自身不处理关闭）
            if (_moveList == null) _moveList = Object.FindObjectOfType<SuperSmashLike.UI.MoveListUI>(true);
            if (_moveList != null && _moveList.gameObject.activeSelf)
            {
                if (SuperSmashLike.UI.MenuInputBridge.CancelPressed())
                    _moveList.Close();
                return;
            }

            // ---- 关闭（K / 小键盘2 / 手柄B）----
            // 【注意】Esc 由 TrainingModeController 统一处理（它会 toggle），这里不重复。
            if (SuperSmashLike.UI.MenuInputBridge.CancelPressed())
            {
                if (controller != null) controller.SetMenu(false);
                return;
            }

            // ---- 方向轴：一帧只产生一个方向 ----
            Vector2 axis = SuperSmashLike.UI.MenuInput.ResolveAxis(
                SuperSmashLike.UI.MenuInput.Down(KeyCode.UpArrow, Key.UpArrow) || SuperSmashLike.UI.MenuInput.Down(KeyCode.W, Key.W),
                SuperSmashLike.UI.MenuInput.Down(KeyCode.DownArrow, Key.DownArrow) || SuperSmashLike.UI.MenuInput.Down(KeyCode.S, Key.S),
                SuperSmashLike.UI.MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow) || SuperSmashLike.UI.MenuInput.Down(KeyCode.A, Key.A),
                SuperSmashLike.UI.MenuInput.Down(KeyCode.RightArrow, Key.RightArrow) || SuperSmashLike.UI.MenuInput.Down(KeyCode.D, Key.D),
                SuperSmashLike.UI.MenuInput.NavInitialDelay, "training-menu");

            int vertical   = (int)axis.y;    // -1=上, +1=下
            int horizontal = (int)axis.x;    // -1=左, +1=右

            // ============================================================
            // 【U36 2026-12-05】导航彻底分离（对齐街霸6）
            // ------------------------------------------------------------
            // 【主人要求】"UI设计按照街霸6的UI界面进行布局的设计，qe负责顶部父按键的
            //   切换然后方向键负责子界面的上下左右移动，这样就不会冲突"。
            //
            // 【旧实现的问题】父级用 ←→ 切页、子级也用 ←→ → 冲突：
            //   Q42/U42 要求"多选项按钮用 ←→ 改值"，但 ←→ 已经被父级切页占用了。
            //   只要这两件事共用一个键，就必然互相打架。
            //
            // 【新模型】
            //   父级切页 = **Q / E**（手柄 LB / RB），与方向键完全无关；
            //   方向键 = **永远只作用于子界面**：
            //     ↑↓ 在行之间移动，←→ 改当前行的值（U42）。
            //   进/出子界面：打开菜单即**直接在子级**（不再需要"按确认进子页"这一层），
            //   只有"当前行是否可选行"决定 ↑↓ 有无反应。
            // ============================================================
            int tabDir = 0;
            if (SuperSmashLike.UI.MenuInput.Down(KeyCode.Q, Key.Q)) tabDir = -1;
            else if (SuperSmashLike.UI.MenuInput.Down(KeyCode.E, Key.E)) tabDir = 1;
            if (tabDir == 0)
            {
                if (SuperSmashLike.UI.MenuInputBridge.GamepadLeftShoulderPressed()) tabDir = -1;
                else if (SuperSmashLike.UI.MenuInputBridge.GamepadRightShoulderPressed()) tabDir = 1;
            }
            if (tabDir != 0 && tabButtons != null && tabButtons.Length > 0)
            {
                _tabIndex = (_tabIndex + tabDir + tabButtons.Length) % tabButtons.Length;
                SelectTab(_tabIndex);
                return;
            }

            // ---------------- 子级：当前页按钮（方向键只走这里）----------------
            var act = ActiveButtons;

            // ←→ = 改当前行的值（U42/U43/U44 的入口）
            if (horizontal != 0)
            {
                if (AdjustCurrentRow(horizontal)) return;
            }

            if (vertical != 0 && act != null && act.Length > 0)
            {
                int next = _index + vertical;

                // 到顶再按 ↑ → 原地不动（不再跳父级，父级只能用 Q/E）
                if (next < 0)
                {
                    _index = 0;
                    SelectRow(_index);
                    return;
                }

                // 到底再按 ↓ → 原地不动（不绕回第一行，避免"按一下跳回顶部"的错觉）
                if (next >= act.Length)
                {
                    _index = act.Length - 1;
                    SelectRow(_index);
                    return;
                }

                _index = next;
                SelectRow(_index);
                return;
            }

            // 确认 = 执行当前行
            if (SuperSmashLike.UI.MenuInputBridge.SubmitPressed())
            {
                if (_tab == 0) Activate(_index);
                else if (_tab == 1) ActivateMain(_index);
                else if (_tab == 2) ActivatePlaceByIndex(_index);
                else if (_tab == 3) ActivatePresetByIndex(_index);
                return;
            }

            // 子级里 ←→ 不做任何事（不切页、不改值）——符合"确定后进入子界面"的语义
        }

        // 【做什么】父级按确认 → 焦点送进子页第一行
        private void EnterContent()
        {
            _focusLevel = FocusContent;
            _index = 0;

            var act = ActiveButtons;
            if (act != null && act.Length > 0) SelectRow(0);
            UpdateTabHighlightForFocus();
        }

        // 【做什么】父级聚焦时高亮"当前页签"，并给出可视反馈
        private void HighlightTab(int tabIndex)
        {
            _tabIndex = Mathf.Clamp(tabIndex, 0, Mathf.Max(0, (tabButtons != null ? tabButtons.Length : 1) - 1));
            UpdateTabHighlightForFocus();
        }

        // 【做什么】标签按钮的两种视觉：当前页（金）/ 父级焦点（亮黄描边）
        private void UpdateTabHighlightForFocus()
        {
            if (tabButtons == null) return;
            for (int i = 0; i < tabButtons.Length; i++)
            {
                var b = tabButtons[i];
                if (b == null) continue;
                var img = b.targetGraphic as UnityEngine.UI.Image;
                if (img == null) continue;

                bool currentPage = i == _tab;
                bool focused = _focusLevel == FocusTabs && i == _tabIndex;

                img.color = focused ? new Color(1f, 0.85f, 0.20f, 1f)     // 父级焦点：亮黄
                          : currentPage ? selectionColor                  // 当前页：金色
                          : new Color(0.34f, 0.32f, 0.30f, 1f);           // 普通
            }
        }

        #endregion

        #region 4. 行操作

        private void Activate(int i)
        {
            switch (i)
            {
                case 0: if (controller != null) controller.SetMenu(false); break;
                // 【U29-A2 2026-12-05】第 1 行从"CPU 木桩开关"升级为**行为模式循环**：
                //   旧版只有"冻结/正常"两态；现在按大乱斗的做法给出 6 档固定行为，
                //   连按确认即可循环：正常 → 站立不动 → 只防御 → 只攻击 → 只回避 → 只跳跃。
                //   【为什么保留"木桩"语义】"站立不动"就是原来的木桩，只是不再需要另设开关。
                case 1: CycleCpuBehavior(); break;
                case 2: if (controller != null) controller.Invincible = !controller.Invincible; break;
                case 3: if (controller != null) controller.SetSlowMo(!controller.SlowMoActive); break;
                // 【U29-C2 2026-12-05】判定框改为**循环切换 5 档**，而不是单纯开关：
                //   旧实现只能开/关，分色虽然做了但玩家没法选择只看某一类。
                //   档位顺序刻意设计成"信息量从多到少"，玩家连按确认即可快速收敛到想看的那一类：
                //     全部 → 仅攻击 → 仅受击 → 仅推挤 → 关闭 → 全部…
                case 4: CycleBoxDisplay(); break;
                case 5: ToggleFrameData(); break;
                // 【U29-G2/G3 2026-12-05】第 6 行从"HUD 开关"升级为**输入显示档位循环**。
                //   【为什么不加新行】训练页固定 9 行（rowButtons 长度 9、向导按 9 行生成），
                //   再加行要同步改向导与场景，风险大于收益。
                //   改为把"显示哪些输入元素"收敛成一个 6 档循环，连按确认即可切换：
                //     全部 → 仅方向 → 仅动作 → 仅P1 → 仅P2 → 全部关闭
                case 6: CycleInputDisplayMode(); break;
                // 【M18-B1】第 7 行由"重置位置"改为"位置 / 状态"→ 打开摆位子页。
                //   重置功能没有丢，它变成了子页第 0 行（P1/P2 各一个"重置到出生点"）。
                case 7: SelectTab(2); break;
                // 【U29-G2/G3 2026-12-05】新增第 9 行"显示开关"→ 打开显示子页。
                //   独立开关（方向条/动作条/罗盘/P1/P2）放子页里，避免训练页行数继续膨胀。
                case 9: SelectTab(4); break;
                case 8: if (controller != null) controller.ExitTraining(); break;
            }
            Refresh();
        }

        // ============================================================
        // 【U29-C2】判定框显示档位
        // ------------------------------------------------------------
        // 分色在 TrainingBoxOverlay 里实现，这里负责**选择显示哪几类**。
        // 档位与文案一一对应，Refresh 里用同一个函数取文字，避免"开关与显示不一致"。
        // ============================================================
        private static readonly string[] BoxModeNames =
        {
            "全部", "仅攻击", "仅受击", "仅推挤", "关闭",
        };

        private int BoxModeIndex()
        {
            if (boxOverlay == null || !boxOverlay.showBoxes) return 4;   // 关闭
            bool h = boxOverlay.showHitboxes, u = boxOverlay.showHurtboxes, p = boxOverlay.showPushboxes;
            if (h && u && p) return 0;      // 全部
            if (h && !u && !p) return 1;    // 仅攻击
            if (!h && u && !p) return 2;    // 仅受击
            if (!h && !u && p) return 3;    // 仅推挤
            return 0;                        // 其它组合按"全部"显示（避免出现无对应档位的状态）
        }

        private void ApplyBoxMode(int mode)
        {
            if (boxOverlay == null) return;
            switch (mode)
            {
                case 0: boxOverlay.showBoxes = true;  boxOverlay.showHitboxes = true;  boxOverlay.showHurtboxes = true;  boxOverlay.showPushboxes = true;  break;
                case 1: boxOverlay.showBoxes = true;  boxOverlay.showHitboxes = true;  boxOverlay.showHurtboxes = false; boxOverlay.showPushboxes = false; break;
                case 2: boxOverlay.showBoxes = true;  boxOverlay.showHitboxes = false; boxOverlay.showHurtboxes = true;  boxOverlay.showPushboxes = false; break;
                case 3: boxOverlay.showBoxes = true;  boxOverlay.showHitboxes = false; boxOverlay.showHurtboxes = false; boxOverlay.showPushboxes = true;  break;
                default: boxOverlay.showBoxes = false; break;   // 关闭
            }
        }

        private void CycleBoxDisplay()
        {
            int next = (BoxModeIndex() + 1) % BoxModeNames.Length;
            ApplyBoxMode(next);
        }

        // ============================================================
        // 【U42/U43/U44 2026-12-05】←→ 改当前行的值
        // ------------------------------------------------------------
        // 【主人要求】"有多个选项的按钮应该左右进行选项的切换，而不是 j 键确定点击然后循环"。
        // 【为什么之前是"确认后循环"】因为 ←→ 被父级"切页"占用了（U36 的旧模型）。
        //   U36 把父级切页改成 Q/E 之后，←→ 才被腾出来做"改值"，这才是格斗游戏的标准操作：
        //     ↑↓ 选行 → ←→ 改值 → 确认键只在"执行动作"（如"继续""退出"）时才用。
        // 【返回】true = 本帧已消费该方向输入
        // ============================================================
        private bool AdjustCurrentRow(int dir)
        {
            if (dir == 0) return false;
            if (_index < 0) return false;

            switch (_tab)
            {
                case 0: return AdjustTrainRow(_index, dir);
                case 1: return AdjustMainRow(_index, dir);
                case 2: return AdjustPlaceRow(_index, dir);
                case 3: return AdjustPresetRow(_index, dir);
                default: return false;
            }
        }

        // ---------- 训练页：第 1 行行为模式、第 4 行判定框、第 6 行输入显示 ----------
        private bool AdjustTrainRow(int row, int dir)
        {
            switch (row)
            {
                case 1:     // 对手行为：←→ 前后切档
                    StepCpuBehavior(dir);
                    return true;

                case 4:     // 判定框：←→ 前后切档
                    StepBoxMode(dir);
                    return true;

                case 6:     // 输入显示：←→ 前后切档
                    StepInputDisplayMode(dir);
                    return true;

                default:
                    return false;   // 无敌/慢动作/帧数据/侧栏等是纯开关，只认确认键
            }
        }

        // ---------- 主菜单页：无多选值 ----------
        private bool AdjustMainRow(int row, int dir) => false;

        // ---------- 摆位页：位置 1..4 可 ←→ 切；伤害 13/14 是增减按钮 ----------
        private bool AdjustPlaceRow(int row, int dir)
        {
            int pid = _index / PlaceRowsPerPlayer;
            int r = _index % PlaceRowsPerPlayer;
            if (pid < 0 || pid > 1) return false;
            if (controller == null) return false;

            // 位置行（左侧/中央/右侧/上平台 = 子行 1..4）：←→ 在四种落点间切换
            if (r >= 1 && r <= 4)
            {
                int kind = Mathf.Clamp(r + dir, 1, 4);
                controller.PlacePlayer(pid, (TrainingModeController.PlaceKind)kind);
                _lastPlace[pid] = (TrainingModeController.PlaceKind)kind;
                Refresh();
                return true;
            }

            // 【U43】伤害行重排后：
            //   9  = 当前伤害（只读）→ ←→ 在常用值 0/50/100/150 之间跳（满足"一键到常用值"）
            //   10 = -10  11 = +10
            if (r == 9)
            {
                var f = controller.GetPlayer(pid);
                float cur = f != null ? f.CurrentDamage : 0f;
                float[] presets = { 0f, 50f, 100f, 150f };

                // 找当前值最接近的档，再往 dir 方向挪一格
                int idx = 0;
                float best = float.MaxValue;
                for (int i = 0; i < presets.Length; i++)
                {
                    float d = Mathf.Abs(presets[i] - cur);
                    if (d < best) { best = d; idx = i; }
                }
                int next = Mathf.Clamp(idx + dir, 0, presets.Length - 1);
                controller.SetPlayerDamage(pid, presets[next]);
                Refresh();
                return true;
            }

            if (r == 10) { NudgeDamage(pid, -10f); return true; }
            if (r == 11) { NudgeDamage(pid, +10f); return true; }

            return false;
        }

        // ---------- 预设页：槽位类行 ←→ 切换目标槽 ----------
        private bool AdjustPresetRow(int row, int dir)
        {
            // 6 = 清空全部 / 7 = 返回训练页：不是多选值
            if (row >= 6) return false;

            // 0..2 保存到槽 1..3 / 3..5 加载槽 1..3
            // 【U44】目标槽改成可 ←→ 切换，选中项存在 _presetTargetSlot
            if (row <= 2) { _presetTargetSlot = Mathf.Clamp(_presetTargetSlot + dir, 0, 2); }
            else { _presetLoadSlot = Mathf.Clamp(_presetLoadSlot + dir, 0, 2); }
            Refresh();
            return true;
        }

        // U44：保存/加载的目标槽（←→ 切换用）
        private int _presetTargetSlot;
        private int _presetLoadSlot;

        // ---------- 行为模式 ←→ 步进 ----------
        private void StepCpuBehavior(int dir)
        {
            if (controller == null) return;
            int cur = (int)controller.CpuBehavior;
            int next = (cur + dir + 6) % 6;
            controller.SetCpuBehavior((SuperSmashLike.Core.BehaviorMode)next);

            if (controller.CpuBehavior == SuperSmashLike.Core.BehaviorMode.Stand)
                controller.SetCpuEnabled(false);
            else if (!controller.CpuEnabled)
                controller.SetCpuEnabled(true);
        }

        // ---------- 判定框 ←→ 步进 ----------
        private void StepBoxMode(int dir)
        {
            int next = (BoxModeIndex() + dir + BoxModeNames.Length) % BoxModeNames.Length;
            ApplyBoxMode(next);
        }

        // ---------- 输入显示 ←→ 步进 ----------
        private void StepInputDisplayMode(int dir)
        {
            _inputDisplayMode = (_inputDisplayMode + dir + InputDisplayModeNames.Length)
                                % InputDisplayModeNames.Length;
            ApplyInputDisplayMode(_inputDisplayMode);
        }

        // 【U29-A2】行为模式循环：正常 → 站立 → 防御 → 攻击 → 回避 → 跳跃 → 正常…
        private void CycleCpuBehavior()
        {
            if (controller == null) return;
            int cur = (int)controller.CpuBehavior;
            int next = (cur + 1) % 6;
            controller.SetCpuBehavior((SuperSmashLike.Core.BehaviorMode)next);

            // 【联动】选"站立不动"时同时冻结决策（木桩语义），离开该档位就解冻，
            //   否则 Stand 分支虽然会清 MoveInput，但决策仍在跑，CPU 仍会因边缘求生而走动。
            if (controller.CpuBehavior == SuperSmashLike.Core.BehaviorMode.Stand)
                controller.SetCpuEnabled(false);
            else if (!controller.CpuEnabled)
                controller.SetCpuEnabled(true);
        }

        // ============================================================
        // 【U29-G2/G3】输入显示档位（元素级 + 玩家级独立开关的收敛入口）
        // ------------------------------------------------------------
        // 6 档循环，覆盖"去重 / 只看某玩家 / 全关"三类真实需求：
        //   0 全部      方向条 + 动作条 + 罗盘，P1/P2 都显示
        //   1 仅方向    只留方向（去掉动作条，解决"重复显示"的观感）
        //   2 仅动作    只留动作键（去掉方向条与罗盘）
        //   3 仅P1      只显示 P1 的全部元素
        //   4 仅P2      只显示 P2 的全部元素
        //   5 全部关闭  训练画面最干净
        // ============================================================
        private static readonly string[] InputDisplayModeNames =
        {
            "全部", "仅方向", "仅动作", "仅P1", "仅P2", "全部关闭",
        };

        private int _inputDisplayMode;

        private string InputDisplayModeName()
            => InputDisplayModeNames[Mathf.Clamp(_inputDisplayMode, 0, InputDisplayModeNames.Length - 1)];

        private void CycleInputDisplayMode()
        {
            _inputDisplayMode = (_inputDisplayMode + 1) % InputDisplayModeNames.Length;
            ApplyInputDisplayMode(_inputDisplayMode);
        }

        private void ApplyInputDisplayMode(int mode)
        {
            var dis = Object.FindObjectOfType<SuperSmashLike.Training.TrainingInputDisplay>(true);
            if (dis == null) return;

            // 先复位到"全开"，再按档位关掉不该显示的（避免上一档残留）
            dis.showDirectionCompass = true;
            dis.showSideHistory = true;
            dis.showActionBar = true;
            dis.showPlayer = new[] { true, true };
            dis.showPlayerCompass = new[] { true, true };
            dis.showPlayerActions = new[] { true, true };

            switch (mode)
            {
                case 1:   // 仅方向：关动作条
                    dis.showActionBar = false;
                    break;
                case 2:   // 仅动作：关方向条 + 罗盘
                    dis.showDirectionCompass = false;
                    dis.showSideHistory = false;
                    break;
                case 3:   // 仅 P1
                    dis.showPlayer = new[] { true, false };
                    break;
                case 4:   // 仅 P2
                    dis.showPlayer = new[] { false, true };
                    break;
                case 5:   // 全部关闭
                    dis.showDirectionCompass = false;
                    dis.showSideHistory = false;
                    dis.showActionBar = false;
                    dis.showPlayer = new[] { false, false };
                    break;
            }

            // 【关键】改完字段必须刷新，否则只是数据变了、画面不动
            dis.RefreshVisibility();
        }

        // 【做什么】切换"帧数据"：同时控制 帧数据面板 + 帧数表（统一开关）
        private void ToggleFrameData()
        {
            bool now = !FrameDataVisible();
            if (controller != null) controller.FrameDataOn = now;
            var go = FrameDataTarget();
            if (go != null) go.SetActive(now);
        }

        private bool FrameDataVisible()
        {
            if (controller != null) return controller.FrameDataOn;
            var go = FrameDataTarget();
            return go == null || go.activeSelf;
        }

        private GameObject FrameDataTarget()
        {
            if (framePanel == null) return null;
            return framePanel.frameText != null ? framePanel.frameText.gameObject : framePanel.gameObject;
        }

        // 【做什么】按当前各模块真实状态刷新每行文字
        public void Refresh()
        {
            if (rowLabels == null) return;
            SetLabel(0, "继续");
            SetLabel(1, $"对手行为   {(controller != null ? TrainingModeController.CpuBehaviorName(controller.CpuBehavior) : "-")}");
            SetLabel(2, $"无敌   {(controller != null && controller.Invincible ? "开" : "关")}");
            SetLabel(3, $"慢动作   {(controller != null && controller.SlowMoActive ? "开" : "关")}");
            // 【U29-C2】显示当前档位名（全部 / 仅攻击 / 仅受击 / 仅推挤 / 关闭），
            //   与 CycleBoxDisplay 的档位表严格对应，避免"文字说开、实际没画"。
            SetLabel(4, $"判定框   {BoxModeNames[BoxModeIndex()]}");
            SetLabel(5, $"帧数据面板   {(FrameDataVisible() ? "开" : "关")}");
            SetLabel(6, $"输入显示   {InputDisplayModeName()}");
            SetLabel(7, "位置 / 状态   >");
            SetLabel(8, "退出训练");

            // 开关行：开=按钮底色高亮（绿），关=白
            SetRowState(1, controller != null && !controller.CpuEnabled);   // 木桩开 = CPU 冻结
            SetRowState(2, controller != null && controller.Invincible);
            SetRowState(3, controller != null && controller.SlowMoActive);
            SetRowState(4, boxOverlay != null && boxOverlay.showBoxes);
            SetRowState(5, FrameDataVisible());
            // 【M18-B1/B2】标签页扩到 4 个：训练 / 摆位 / 预设 / 主菜单。
            //   原 tabButtons 只有 2 个（训练 / 主菜单），运行时补两个按钮，
            //   外观克隆 tabButtons[0]，位置向右顺延（每个 150 宽 + 20 间距）。
            EnsureFourTabs();
            RefreshSubPageLabels();
        }

        /// <summary>把顶部标签扩到 4 个（幂等）。</summary>
        private void EnsureFourTabs()
        {
            if (tabButtons != null && tabButtons.Length >= 4) return;
            if (tabButtons == null || tabButtons.Length == 0 || tabButtons[0] == null) return;

            var list = new System.Collections.Generic.List<Button>(tabButtons);
            while (list.Count < 4)
            {
                var src = list[0];
                var clone = Instantiate(src.gameObject, src.transform.parent);
                clone.name = $"TabBtn{list.Count}";
                var rt = clone.GetComponent<RectTransform>();
                if (rt != null) rt.anchoredPosition = new Vector2(-85f + 170f * list.Count, 0f);
                var btn = clone.GetComponent<Button>();
                int idx = list.Count;
                if (btn != null)
                {
                    btn.onClick.RemoveAllListeners();
                    btn.onClick.AddListener(() => SelectTab(idx));
                }
                list.Add(btn);
            }

            string[] names = { "训练", "主菜单", "摆位", "预设" };
            for (int i = 0; i < list.Count && i < names.Length; i++)
            {
                var t = list[i].GetComponentInChildren<TMP_Text>(true);
                if (t != null) t.text = names[i];
            }
            tabButtons = list.ToArray();
        }

        /// <summary>【M18-B1/B2】刷新子页标签（摆位页显示坐标/伤害，预设页显示槽摘要）。</summary>
        private void RefreshSubPageLabels()
        {
            // ---- 摆位页 ----
            if (_placeLabels != null && _placeLabels.Length >= PlaceRowsPerPlayer * 2)
            {
                for (int pid = 0; pid < 2; pid++)
                {
                    var f = controller != null ? controller.GetPlayer(pid) : null;
                    string pos = f != null
                        ? $"({f.transform.position.x:0.0}, {f.transform.position.y:0.0})"
                        : "(未就绪)";
                    string dmg = f != null ? $"{f.CurrentDamage:0}%" : "-";
                    string face = f == null ? "-" : (f.isFacingRight ? "右" : "左");
                    string head = $"P{pid + 1}  {pos}  伤害 {dmg}  朝{face}";

                    int b = pid * PlaceRowsPerPlayer;
                    SetSubLabel(_placeLabels, b + 0, $"{head}    重置到出生点");
                    SetSubLabel(_placeLabels, b + 1, "位置：左侧");
                    SetSubLabel(_placeLabels, b + 2, "位置：中央");
                    SetSubLabel(_placeLabels, b + 3, "位置：右侧");
                    SetSubLabel(_placeLabels, b + 4, "位置：上平台");
                    SetSubLabel(_placeLabels, b + 5, "X 微调  -0.5");
                    SetSubLabel(_placeLabels, b + 6, "X 微调  +0.5");
                    SetSubLabel(_placeLabels, b + 7, "Y 微调  -0.5");
                    SetSubLabel(_placeLabels, b + 8, "Y 微调  +0.5");

                    // 【U43 2026-12-05】伤害改成"显示当前值 + 一减一增"：
                    //   旧实现是 0/50/100/150 四个绝对值按钮 + 两个 ±10，
                    //   共 6 行且读不出"我现在是多少"。现在：
                    //     第 9 行 = 当前伤害（只读显示，确认/←→ 都无动作）
                    //     第 10 行 = 伤害 -10
                    //     第 11 行 = 伤害 +10
                    //   原来的 0/50/100/150 挪到"预设档位"的 ←→ 里（见 AdjustPlaceRow），
                    //   仍可一键跳到常用值。
                    SetSubLabel(_placeLabels, b + 9,  $"当前伤害   {dmg}   （←→ 切换常用值）");
                    SetSubLabel(_placeLabels, b + 10, $"伤害  -10%   （当前 {dmg}）");
                    SetSubLabel(_placeLabels, b + 11, $"伤害  +10%   （当前 {dmg}）");
                    SetSubLabel(_placeLabels, b + 12, "");
                    SetSubLabel(_placeLabels, b + 13, "");
                    SetSubLabel(_placeLabels, b + 14, "");

                    // 只有"表头行"（第 0 行）加粗，其余保持常规，方便一眼找到分组
                    var lab = _placeLabels[b];
                    if (lab != null) lab.fontStyle = FontStyles.Bold;
                }
            }

            // ---- 预设页 ----
            if (_presetLabels != null && _presetLabels.Length >= PresetRowCount)
            {
                // 【U44 2026-12-05】预设改成"←→ 切换目标槽"的形态（对齐街霸6 的下拉感）：
                //   第 0 行 = 保存目标槽（←→ 选 1/2/3），第 1/2 行 = 具体操作
                //   第 3 行 = 加载目标槽（←→ 选 1/2/3），第 4/5 行 = 具体操作
                //   这样槽位是"一个值"而不是"三个固定按钮"，更符合"多选项应 ←→ 切换"。
                SetSubLabel(_presetLabels, 0, $"保存到槽   ◄ {_presetTargetSlot + 1} ►   （←→ 切换）");
                SetSubLabel(_presetLabels, 1, $"  确认保存当前状态到槽 {_presetTargetSlot + 1}");
                SetSubLabel(_presetLabels, 2, $"  槽位内容：[{TrainingPresetStore.SummaryOf(_presetTargetSlot)}]");

                SetSubLabel(_presetLabels, 3, $"从槽加载   ◄ {_presetLoadSlot + 1} ►   （←→ 切换）");
                SetSubLabel(_presetLabels, 4, $"  确认加载槽 {_presetLoadSlot + 1}");
                SetSubLabel(_presetLabels, 5, $"  槽位内容：[{TrainingPresetStore.SummaryOf(_presetLoadSlot)}]");

                SetSubLabel(_presetLabels, 6, "清空全部预设");
                SetSubLabel(_presetLabels, 7, "返回训练页");
            }
        }

        private static void SetSubLabel(TMP_Text[] arr, int i, string s)
        {
            if (arr == null || i < 0 || i >= arr.Length) return;
            var t = arr[i];
            if (t == null) return;

            // 【U43】空文本 = 该行不使用 → **连整行按钮一起隐藏**。
            //   旧实现只写 text=""，按钮底图仍留着，屏幕上出现三条空色块（截图确认）。
            if (string.IsNullOrEmpty(s))
            {
                var btn = t.GetComponentInParent<Button>(true);
                if (btn != null && btn.gameObject.activeSelf) btn.gameObject.SetActive(false);
                return;
            }

            var b2 = t.GetComponentInParent<Button>(true);
            if (b2 != null && !b2.gameObject.activeSelf) b2.gameObject.SetActive(true);
            t.text = s;
        }

        // 【做什么】按开关状态给按钮上底色高亮（开=绿 / 关=白），并在右侧写"开/关"
        // 【注意】"开"高亮与"选中"高亮叠加：选中时用两者混合色
        private void SetRowState(int i, bool on)
        {
            if (rowButtons == null || i >= rowButtons.Length || rowButtons[i] == null) return;
            var b = rowButtons[i];

            var onColor = new Color(0.45f, 0.9f, 0.45f, 1f);
            var cb = b.colors;
            cb.normalColor = on ? onColor : Color.white;
            cb.selectedColor = on ? Color.Lerp(onColor, selectionColor, 0.5f) : selectionColor;
            cb.highlightedColor = cb.selectedColor;
            b.colors = cb;
        }

        private void SetLabel(int i, string s)
        {
            if (rowLabels.Length > i && rowLabels[i] != null) rowLabels[i].text = s;
        }

        // 【做什么】给所有按钮（训练行 / 主菜单行 / 标签）设黄色选中高亮 + 关闭自动导航
        private void ApplyRowColors()
        {
            StyleButtons(rowButtons);
            StyleButtons(mainButtons);
            StyleButtons(tabButtons);
        }

        private void StyleButtons(Button[] arr)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                var b = arr[i];
                if (b == null) continue;
                var nav = b.navigation;
                nav.mode = Navigation.Mode.None;
                b.navigation = nav;

                var cb = b.colors;
                cb.normalColor = Color.white;
                cb.selectedColor = selectionColor;
                cb.highlightedColor = selectionColor;
                cb.pressedColor = selectionColor * 0.8f;
                cb.colorMultiplier = 1f;
                cb.fadeDuration = 0.05f;
                b.colors = cb;
            }
        }

        private void SelectRow(int i)
        {
            var act = ActiveButtons;
            if (act == null || act.Length == 0) return;
            if (i < 0 || i >= act.Length) return;
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(act[i].gameObject);
        }

        #endregion

        #region 5. 【M18-B1/B2】摆位页 / 预设页

        /// <summary>
        /// 运行时构建两个子页。窗口尺寸与现有 trainPage 一致（全屏铺满），
        /// 行模板直接克隆 rowButtons[0]，所以字体、底图、高亮规则跟现有 9 行完全一致。
        /// </summary>
        private void BuildSubPagesIfNeeded()
        {
            if (_subPagesBuilt) return;
            _subPagesBuilt = true;

            if (rowButtons == null || rowButtons.Length == 0 || rowButtons[0] == null) return;

            var parent = rowButtons[0].transform.parent;   // trainPage
            if (parent == null) return;
            var container = parent.parent;                 // menuRoot
            if (container == null) return;

            BuildPlacePage(container);
            BuildPresetPage(container);
        }

        private GameObject CreatePage(Transform menuRoot, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(menuRoot, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            go.SetActive(false);
            return go;
        }

        /// <summary>克隆一行（与 trainPage 的行同款），返回按钮与标签。</summary>
        private Button CloneRow(Transform page, int rowIndex, float y, string text, out TextMeshProUGUI label)
        {
            GameObject go = Instantiate(rowButtons[0].gameObject, page);
            go.name = $"SubRow{rowIndex}";
            var rt = go.GetComponent<RectTransform>();
            // 【U18 2026-12-05】改为**像素锚点**（中心锚点 + anchoredPosition=相对屏幕中心的 y）。
            //   旧实现是 `anchor = (0.5, y)` 归一化锚点 + sizeDelta 40：
            //     · 传入 0.66..0.086 时，跨度只有 574px，8 行挤在上半屏；
            //     · 行高 40 与字体 22 匹配不上，文字溢出色块；
            //     · 最后两行掉进底部 100px，压住训练输入条与按键提示。
            //   现在与训练页共用一套"中心锚点 + 像素 y"，任何分辨率都稳定。
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(540f, 64f);

            var btn = go.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                var cb = btn.colors;
                cb.normalColor = Color.white;
                btn.colors = cb;
            }

            label = go.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
            {
                label.text = text;
                label.fontSize = 22;
                label.color = Color.black;
                label.raycastTarget = false;
            }
            return btn;
        }

        // —— 摆位页行定义：每玩家 15 行，P1 在左列、P2 在右列 ——
        //   【为什么做成两列而不是 30 行竖排】30 行竖排在 1080p 下每行只有 ~30px，
        //   再小就读不清；两列各 15 行，行高能保住 42px。
        //   【U29-A4 2026-12-05】从 13 行扩到 15 行：新增"伤害 -10 / +10"微调。
        //   主人要求"要更精细"，原来只有 0/50/100/150 四档，练特定百分比（如 37%）时对不上。
        private const int PlaceRowsPerPlayer = 15;

        private void BuildPlacePage(Transform menuRoot)
        {
            placePage = CreatePage(menuRoot, "PlacePage");
            var list = new System.Collections.Generic.List<Button>();
            var labels = new System.Collections.Generic.List<TMP_Text>();

            for (int pid = 0; pid < 2; pid++)
            {
                float x = pid == 0 ? -290f : 290f;
                for (int r = 0; r < PlaceRowsPerPlayer; r++)
                {
                    // 【U18】同步改成像素级：13 行从 +400 起，每行 40 + 间距 4 → 落到 -172，
                    //   底部输入区从 -300 起，不再重叠。
                    float y = 400f - r * 46f;
                    TextMeshProUGUI lab;
                    var b = CloneRow(placePage.transform, list.Count, y, "", out lab);
                    if (b == null) continue;
                    var rt = b.GetComponent<RectTransform>();
                    rt.anchoredPosition = new Vector2(x, y);
                    rt.sizeDelta = new Vector2(510f, 42f);
                    if (lab != null) lab.fontSize = 20;

                    int player = pid;
                    int row = r;
                    b.onClick.AddListener(() => ActivatePlaceRow(player, row));

                    list.Add(b);
                    labels.Add(lab);
                }
            }
            _placeButtons = list.ToArray();
            _placeLabels = labels.ToArray();
        }

        private void ActivatePlaceRow(int pid, int row)
        {
            if (controller == null) return;
            switch (row)
            {
                // 0 = 重置到出生点
                case 0: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Spawn); break;
                // 1..4 = 左 / 中 / 右 / 上平台
                case 1: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Left); break;
                case 2: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Center); break;
                case 3: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Right); break;
                case 4: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Top); break;
                // 5/6 = X 微调 -/+（每步 0.5）
                case 5: controller.NudgePlayer(pid, -0.5f, 0f); break;
                case 6: controller.NudgePlayer(pid, 0.5f, 0f); break;
                // 7/8 = Y 微调 -/+
                case 7: controller.NudgePlayer(pid, 0f, -0.5f); break;
                case 8: controller.NudgePlayer(pid, 0f, 0.5f); break;
                // 9..12 = 伤害：9=当前值（←→ 跳常用档）/ 10=-10 / 11=+10 / 12 预留
                case 9: break;                                  // 只读行，靠 ←→ 改
                case 10: NudgeDamage(pid, -10f); break;
                case 11: NudgeDamage(pid, +10f); break;
                case 12: break;
                // 13/14 预留（保持数组尺寸不变，避免 PlaceRowsPerPlayer 再改）
                case 13: break;
                case 14: break;
            }

            // B1/B2 衔接：记住玩家用了哪个预设落点，预设保存时才有值可存
            if (row >= 0 && row <= 4)
                _lastPlace[pid] = (TrainingModeController.PlaceKind)row;

            Refresh();
        }

        // 【U29-A4】在当前伤害基础上加减（钳到 0..999），供 ±10 微调使用
        // 【为什么不用 SetPlayerDamage(固定值)】微调语义是"相对当前值"，不是绝对值；
        //   用绝对值会把玩家刚调好的数值覆盖掉。
        private void NudgeDamage(int pid, float delta)
        {
            var f = controller != null ? controller.GetPlayer(pid) : null;
            if (f == null) return;
            float next = Mathf.Clamp(f.CurrentDamage + delta, 0f, 999f);
            controller.SetPlayerDamage(pid, next);
        }

        // —— 预设页行定义 ——
        //   0..2 保存槽 1..3 / 3..5 加载槽 1..3 / 6 清空全部 / 7 返回训练页
        private const int PresetRowCount = 8;

        private void BuildPresetPage(Transform menuRoot)
        {
            presetPage = CreatePage(menuRoot, "PresetPage");
            var list = new System.Collections.Generic.List<Button>();
            var labels = new System.Collections.Generic.List<TMP_Text>();

            // 【U18 修复 2026-12-05】预设页原来用归一化锚点 `y = 0.66 - r*0.082`：
            //   8 行一路排到 0.086，最后两行落进屏幕底部 100px 内，
            //   正好压住训练输入条 / 快捷键行 / 底部按键提示（实测截图确认）。
            // 【U23 2026-12-05】尺寸统一到类常量（与训练页主行同比例），
            //   8 行 × (88+8) = 768 → 从 +360 落到 -352，输入条从 -300 起 → 需下压首行。
            //   这里用 78 的行高 + 8 间距 → 总高 688，末行落到 -328，仍与输入条重叠，
            //   所以再整体上移：首行 +400，末行 -288（输入条 -300 起，留 12px 余量）。
            for (int r = 0; r < PresetRowCount; r++)
            {
                float y = SubRowFirstY - r * (SubRowHeight + SubRowGap);
                TextMeshProUGUI lab;
                var b = CloneRow(presetPage.transform, r, y, "", out lab);
                if (b == null) continue;

                var rt = b.transform as RectTransform;
                if (rt != null)
                {
                    rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(RowWidth, SubRowHeight);
                    rt.anchoredPosition = new Vector2(0f, y);
                }

                int row = r;
                b.onClick.AddListener(() => ActivatePresetRow(row));
                list.Add(b);
                labels.Add(lab);
            }
            _presetButtons = list.ToArray();
            _presetLabels = labels.ToArray();
        }

        private void ActivatePresetRow(int row)
        {
            if (controller == null) return;

            // 【U44】重排后的行语义：
            //   0 = 保存目标槽（只读行，←→ 切换）
            //   1 = 确认保存到 _presetTargetSlot
            //   2 = 槽位内容（只读）
            //   3 = 加载目标槽（只读行，←→ 切换）
            //   4 = 确认加载 _presetLoadSlot
            //   5 = 槽位内容（只读）
            //   6 = 清空全部
            //   7 = 返回训练页
            switch (row)
            {
                case 1: SavePresetToSlot(_presetTargetSlot); break;
                case 4: LoadPresetFromSlot(_presetLoadSlot); break;
                case 6: TrainingPresetStore.ClearAll(); break;
                case 7: SelectTab(0); break;
            }

            Refresh();
        }

        /// <summary>把当前训练状态存进槽（不含暂停状态与菜单开关，见 TrainingPresetStore 注释）。</summary>
        private void SavePresetToSlot(int slot)
        {
            if (controller == null) return;
            var p = new TrainingPreset
            {
                name = $"槽 {slot + 1}",
                cpuEnabled = controller.CpuEnabled,
                invincible = controller.Invincible,
                slowMo = controller.SlowMoActive,
                slowMoScale = controller.slowMoScale,
                showBoxes = boxOverlay != null && boxOverlay.showBoxes,
                frameData = controller.FrameDataOn,
                hud = controller.HudVisible,
                p1Place = (int)_lastPlace[0],
                p2Place = (int)_lastPlace[1],
                p1Damage = DamageOf(controller.player1),
                p2Damage = DamageOf(controller.player2),
                p1FaceRight = controller.player1 != null && controller.player1.isFacingRight,
                p2FaceRight = controller.player2 != null && controller.player2.isFacingRight,
            };
            TrainingPresetStore.SetSlot(slot, p);
            Debug.Log($"[TrainingPreset] 已保存槽 {slot + 1}：{TrainingPresetStore.SummaryOf(slot)}");
        }

        private static float DamageOf(FighterController f) => f != null ? f.CurrentDamage : 0f;

        /// <summary>加载槽：逐项还原。顺序有讲究 —— 先恢复开关，再摆位/伤害。</summary>
        private void LoadPresetFromSlot(int slot)
        {
            var p = TrainingPresetStore.GetSlot(slot);
            if (p == null)
            {
                Debug.Log($"[TrainingPreset] 槽 {slot + 1} 无预设");
                ShowToast($"槽 {slot + 1} 没有预设");
                return;
            }

            controller.SetCpuEnabled(p.cpuEnabled);
            controller.Invincible = p.invincible;
            controller.slowMoScale = Mathf.Clamp(p.slowMoScale, 0.05f, 1f);
            controller.SetSlowMo(p.slowMo);
            controller.FrameDataOn = p.frameData;
            controller.SetHudVisible(p.hud);
            if (boxOverlay != null) boxOverlay.showBoxes = p.showBoxes;

            // 【顺序】摆位会调 ResetToSpawn（清伤害），所以伤害必须在摆位之后设
            controller.PlacePlayer(0, (TrainingModeController.PlaceKind)Mathf.Clamp(p.p1Place, 0, TrainingModeController.PlaceKindCount - 1));
            controller.PlacePlayer(1, (TrainingModeController.PlaceKind)Mathf.Clamp(p.p2Place, 0, TrainingModeController.PlaceKindCount - 1));
            controller.SetPlayerDamage(0, p.p1Damage);
            controller.SetPlayerDamage(1, p.p2Damage);
            controller.SetPlayerFacing(0, p.p1FaceRight);
            controller.SetPlayerFacing(1, p.p2FaceRight);

            _lastPlace[0] = (TrainingModeController.PlaceKind)Mathf.Clamp(p.p1Place, 0, TrainingModeController.PlaceKindCount - 1);
            _lastPlace[1] = (TrainingModeController.PlaceKind)Mathf.Clamp(p.p2Place, 0, TrainingModeController.PlaceKindCount - 1);

            Debug.Log($"[TrainingPreset] 已加载槽 {slot + 1}");
            Refresh();
        }

        // 记录上次用的落点，保存时需要知道"玩家选了哪个预设"
        private readonly TrainingModeController.PlaceKind[] _lastPlace =
            { TrainingModeController.PlaceKind.Spawn, TrainingModeController.PlaceKind.Spawn };

        /// <summary>轻量提示（没有 Toast 系统时退化为 Debug.Log，避免为空提示去新建 UI）。</summary>
        private void ShowToast(string msg)
        {
            if (tabTitle != null)
            {
                tabTitle.text = msg;
                CancelInvoke(nameof(RestoreTabTitle));
                Invoke(nameof(RestoreTabTitle), 1.5f);
            }
            else Debug.Log($"[TrainingMenu] {msg}");
        }

        private void RestoreTabTitle()
        {
            if (tabTitle != null) tabTitle.text = TabName(_tab);
        }

        #endregion
    }
}
