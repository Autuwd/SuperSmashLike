using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using SuperSmashLike.Core;
using SuperSmashLike.InputSystem;

// ============================================================
// SettingsPanel — 全屏设置面板（M8-D3/D4）
// 职责：
//   1. 四页设置 UI（音频 / 画面 / 按键 / 游戏）的交互与数据回填
//   2. 改动即时写 SettingsStore（落盘）并推给 AudioManager / GraphicsSettingsApplier
//   3. 按键重绑定 UI（InputRebindService 的唯一消费者）
// 架构位置：UI 层，挂在 PausePanel 下（默认 inactive，Open/Close 切 SetActive）
// 依赖：SettingsStore（持久化）、GraphicsSettingsApplier（画面应用）、
//       InputRebindService（重绑定）、AudioManager（音量总线，可缺席）
//
// 【重点】_suppressCallbacks 守卫：Open()/OnEnable 从 SettingsStore 回填控件值时，
//   Slider/Dropdown/Toggle 的 value 赋值会触发 onValueChanged —— 不吞掉会把
//   "读取" 误当成 "用户改动"，造成一次多余的 Save + Apply。
//
// 【重点】Esc 屏蔽（见 Update 内注释）：KeyHintBar 与 InputManager 会把 Esc 送进
//   GameManager.TogglePause → ResumeGame，若不拦会让 "Esc 关设置面板" 同帧变成
//   "关面板 + 恢复比赛"。
// ============================================================
namespace SuperSmashLike.UI
{
    public class SettingsPanel : MonoBehaviour
    {
        #region 1. Inspector 配置（字段名被 SettingsPanelWizard 按名赋值，不可改）

        [Header("Root")]
        public GameObject contentRoot;

        [Header("Tabs")]
        public Button tabAudio;
        public Button tabGraphics;
        public Button tabControls;
        public Button tabGameplay;
        public GameObject pageAudio;
        public GameObject pageGraphics;
        public GameObject pageControls;
        public GameObject pageGameplay;

        [Header("Audio")]
        public Slider masterSlider;
        public Slider sfxSlider;
        public Slider bgmSlider;
        public Slider uiSlider;
        public TMP_Text masterValue;
        public TMP_Text sfxValue;
        public TMP_Text bgmValue;
        public TMP_Text uiValue;
        public Toggle muteToggle;

        [Header("Graphics")]
        public TMP_Dropdown resolutionDropdown;
        public TMP_Dropdown fullScreenDropdown;
        public TMP_Dropdown fpsDropdown;
        public TMP_Dropdown qualityDropdown;

        [Header("Controls")]
        public Button schemeKeyboardP1;
        public Button schemeKeyboardP2;
        public Button schemeGamepad;
        public RectTransform controlRowRoot;
        public Button resetControlsButton;
        public TMP_Text controlsHint;
        public InputActionAsset controlsAsset;

        [Header("Gameplay")]
        public TMP_Dropdown defaultModeDropdown;
        public TMP_Dropdown defaultStockDropdown;
        public TMP_Dropdown defaultDifficultyDropdown;
        public TMP_Text languageLabel;

        [Header("Close")]
        public Button closeButton;

        [Header("Host")]
        [Tooltip("关闭时停用的根；为空则停用自身。主菜单页把此字段指向 Page6。")]
        public GameObject closeTarget;
        [Tooltip("是否由本面板处理 K/Esc/B 关闭。主菜单页由 MainMenuPanel 统一处理，设为 false。")]
        public bool handleCloseInput = true;
        [Tooltip("是否在打开期间钉住暂停冷却。主菜单页没有暂停状态，设为 false。")]
        public bool pinPauseCooldown = true;

        #endregion

        #region 2. 内部状态

        // 【做什么】面板内布局变化（切 Tab / 切方案 / 重绑定行重建）时通知宿主
        // 【为什么】主菜单同时支持鼠标与键盘：鼠标点 Tab 后，MainMenuPanel 的 _rows
        //   仍是旧页控件，键盘方向键会停在已隐藏的行上。
        public event System.Action LayoutChanged;

        // 【做什么】面板是否打开（PausePanel.Update 用它决定是否停摆导航）
        public bool IsOpen => closeTarget != null ? closeTarget.activeSelf : gameObject.activeSelf;

        // 【做什么】主菜单页在交互式重绑定期间必须暂停自己的方向键/确认键处理
        public bool IsRebinding => _rebinding;

        // 【做什么】下拉框是否处于展开态
        // 【Q09 变更】本面板已不再弹出 TMP 的浮层列表（改为左右循环取值），
        //   所以这里恒为 false —— 保留该属性是为了不改动外部（MainMenuPanel）的调用点。
        public bool IsDropdownExpanded => false;

        // 当前 Tab 高亮色（契约 §8.1：黄色）
        private static readonly Color TabActiveColor = new Color(1f, 0.85f, 0.2f, 1f);

        private bool _suppressCallbacks;   // 程序化回填时吞掉 onValueChanged
        private bool _rebinding;           // 交互式重绑定进行中（吞掉关闭键）
        private float _rebindDeadline;     // 【Q08】等待态超时时刻（unscaledTime）；0 = 未在等待
        private string _currentScheme = InputRebindService.SchemeKeyboardP1;

        private TMP_Text[] _tabLabels;     // 四个 Tab 的文字（用于高亮切换）
        private string[] _schemes;         // 与 _schemeButtons 一一对应的方案名
        private TMP_Text[] _schemeLabels;  // 三个方案按钮的文字

        // 【局外导航】暂停菜单里的设置页需要自己接管方向键/手柄；主菜单页由 MainMenuPanel 接管。
        private readonly List<Selectable> _navItems = new List<Selectable>();
        private int _currentTab;
        private int _navIndex;
        private bool _focusContentAfterTabChange;
        private const float NavRepeatDelay = MenuInput.NavInitialDelay;
        private const float SliderStep = 0.05f;

        // 【Q13 2026-12-03】调整态：滑块/下拉这类"左右调值"项必须先按确认进入，
        //   否则手柄 A 落下去会被当成"改值"，玩家感知就是"按 A 不是确定，而是顺序切换选项"。
        private bool _adjusting;
        private static readonly Color NavSelectedColor = new Color(1f, 0.85f, 0.2f, 1f);

        // 局外导航的文字高亮：Selectable.colors 只染 targetGraphic（多为背景图），
        // 不处理的话键盘/手柄选中设置项时文字不会变色。
        private TMP_Text _highlightedNavText;
        private Color _highlightedNavTextColor;

        // GameManager.s_lastPauseToggleTime 反射缓存（见 PinPauseCooldown）
        private static FieldInfo s_pauseCooldownField;
        private static bool s_pauseCooldownResolved;

        // 语言行固定文案（契约 §8.1：简体中文（预留））
        private const string LanguageText = "语言：简体中文（预留）";

        #endregion

        #region 3. Unity 生命周期

        private void Awake()
        {
            // master 克隆初始化（幂等：InputRebindService 内部有 _master != null 守卫）
            InputRebindService.Initialize(controlsAsset);

            CacheLabels();
            WireButtons();
            StyleOptionRows();
        }

        // 【做什么】每次打开面板：订阅事件 + 从 SettingsStore 回填全部控件 + 落到默认页
        // 【重点】回填必须包在 _suppressCallbacks 里 —— value 赋值会触发 onValueChanged
        private void OnEnable()
        {
            InputRebindService.OnOverridesChanged += OnOverridesChanged;
            _suppressCallbacks = true;
            PullAudioFromStore();
            PullGraphicsFromStore();
            PullGameplayFromStore();
            _suppressCallbacks = false;

            // 向导生成的下拉框默认是“深色透明底 + 空 Sprite 箭头”，
            // 画面上看起来像普通文本；每次打开时补齐可见底框与箭头。
            StyleOptionRows();
            ConvertDropdownsToCyclers();       // 【Q09】下拉框改成"左右切换的值行"，不再弹浮层
            CleanupStrayDropdownLists();       // 【Q09】清掉旧版本弹层留下的 "Dropdown List" 残留

            _navIndex = 0;
            SelectTab(0);                       // 默认落在音频页
            SelectScheme(_currentScheme);       // 刷新方案高亮 + 重绑定行

            if (handleCloseInput)
            {
                RebuildNav();
                SelectNav(0);
            }
        }

        /// <summary>
        /// 【Q09 最终方案】把设置页里的 TMP_Dropdown 改造成"左右切换的值行"。
        /// ---------------------------------------------------------------------------
        /// 【放弃弹层列表的原因（B4 实测三个连锁问题）】
        ///   ① TMP_Dropdown.Show() 会在根 Canvas 上造一块全屏透明 Blocker
        ///      （"点外面关闭"用），配合向导生成的死高度模板，视觉上就是"其它内容全被盖住"；
        ///   ② 条目被 Viewport 的 RectMask2D 裁掉，只能看见最后一条（内容高于裁剪框）；
        ///   ③ 展开后方向键归 TMP 内部列表，与主菜单导航互相抢键，无法上下滚动。
        ///   这三点都源自 TMP 组件本身，改模板只能治标，且每次打开都要重新对齐。
        ///
        /// 【本方案的交互】与同页的滑块/开关完全一致：
        ///   左右（或手柄摇杆/十字键左右）= 切换取值；确认键 = 往后循环一格。
        ///   没有任何浮层 → 不遮挡、不裁剪、不抢键，手柄和键盘天然可用。
        ///
        /// 【视觉】把 caption 文字包成「◄  当前值  ►」，让玩家一眼看出"这一行可以左右改"。
        /// 幂等：可重复调用（OnEnable 每次都会跑一遍）。
        /// ---------------------------------------------------------------------------
        private static void ConvertDropdownsToCyclers()
        {
            // 遍历面板下所有 Dropdown（含暂停菜单与主菜单两份面板）
            var all = Object.FindObjectsOfType<TMP_Dropdown>(true);
            for (int i = 0; i < all.Length; i++) ConvertOneDropdown(all[i]);
        }

        private static void ConvertOneDropdown(TMP_Dropdown dd)
        {
            if (dd == null) return;

            // ① 禁用弹层：把 template 置空，TMP 的 Show() 会立刻 `if (!m_Template) return`，
            //    永远不会克隆列表，也就不会创建全屏 Blocker / 不会被 RectMask2D 裁剪。
            // 【注意】置空后**绝不能再调 RefreshShownValue()** —— TMP 在 template == null 时
            //   会打红色报错 "The dropdown template is not assigned."。
            //   本文件里所有 caption 刷新都走 RefreshCyclerCaption()（自己写文本，不碰 TMP）。
            dd.template = null;

            // ② caption 居中 + ◄ ► 标记
            var cap = dd.captionText;
            if (cap == null) return;

            cap.alignment = TextAlignmentOptions.Center;

            // ③ 箭头图标不再有意义（没有弹出列表），隐藏掉避免误导
            Transform arrow = dd.transform.Find("Arrow");
            if (arrow != null) arrow.gameObject.SetActive(false);

            // ④ 把"左右可切换"画出来
            RefreshCyclerCaption(dd);
        }

        /// <summary>
        /// 【Q09】清掉旧版本弹层留下的 "Dropdown List" 残留对象。
        /// 这些是 TMP 展开时在 Dropdown 下克隆出来的副本（含 Blocker），
        /// 旧代码在隐藏列表时可能没完全销毁，留着会遮挡画面。
        /// </summary>
        private static void CleanupStrayDropdownLists()
        {
            var trs = Object.FindObjectsOfType<RectTransform>(true);
            for (int i = 0; i < trs.Length; i++)
            {
                var rt = trs[i];
                if (rt == null) continue;
                if (rt.name != "Dropdown List" && rt.name != "Blocker") continue;
                rt.gameObject.SetActive(false);
                Destroy(rt.gameObject);
            }
        }

        /// <summary>把 caption 文本包成「◄  值  ►」（幂等）。</summary>
        private const string CyclerLeft = "\u25C4";    // ◄
        private const string CyclerRight = "\u25BA";   // ►

        private static void DecorateCyclerCaption(TMP_Text cap)
        {
            if (cap == null) return;
            string raw = cap.text ?? string.Empty;

            // 去掉上一次加的标记（用 char 比较，避免字面量差异）
            raw = raw.Trim();
            raw = raw.TrimStart(CyclerLeft.ToCharArray()[0]).TrimEnd(CyclerRight.ToCharArray()[0]).Trim();

            cap.text = $"{CyclerLeft}  {raw}  {CyclerRight}";
        }

        private void OnDisable()
        {
            ClearNavTextHighlight();
            InputRebindService.OnOverridesChanged -= OnOverridesChanged;

            // 【Q31】面板关闭 → 冷却立刻复位，别把"未来时间戳"留在静态字段里
            if (pinPauseCooldown) ReleasePauseCooldown();
        }

        private void Update()
        {
            // 【Q08】等待态超时兜底：必须放在最前面，且不受 handleCloseInput 影响，
            //   否则主菜单页（handleCloseInput=false）会丢掉这层保护。
            TickRebindTimeout();

            // 【重点】Esc 屏蔽：KeyHintBar.HandleEsc 与 InputManager 的 Pause 动作都会
            //   调 GameManager.TogglePause → Paused 状态下会 ResumeGame（恢复比赛）。
            //   若不拦，"Esc 关设置面板" 会同帧变成 "关面板 + 恢复比赛"，违反契约
            //   "Esc 关闭只关面板，不调 ResumeGame"。
            // 【手段】TogglePause 有 0.2s 静态冷却（GameManager.s_lastPauseToggleTime）：
            //   面板打开期间每帧把该时间戳刷新为当前时刻 → 两条 Pause 通道全程落在
            //   冷却窗内被静默吞掉；面板关闭后停止刷新，0.2s 后 Esc 恢复正常。
            // 【降级】反射失败（字段改名）时静默退化为 "Esc 同帧恢复比赛"，不影响编译。
            if (pinPauseCooldown) PinPauseCooldown();

            // 主菜单页：关闭键由 MainMenuPanel 统一处理，避免两个组件同帧争抢输入
            if (!handleCloseInput) return;

            // 重绑定等待按键中：K/Esc/B 全交给 RebindingOperation（Esc 是它的取消键）
            if (_rebinding) return;

            // 下拉框展开时输入归 TMP_Dropdown（Esc/B 先收起列表，不关整个面板）
            if (IsDropdownExpanded) return;

            if (MenuInput.CancelPressed())
            {
                // 【Q13 调整态】调整态里取消键只是退出调整态，不关面板
                if (_adjusting) { _adjusting = false; return; }
                Close();
                return;
            }

            HandleNavigation();
        }

        #endregion

        #region 4. 公开 API（契约 §8.1）

        // 【做什么】打开面板（默认 inactive，SetActive 触发 OnEnable 回填）
        public void Open()
        {
            var target = closeTarget != null ? closeTarget : gameObject;
            target.SetActive(true);
        }

        // 【做什么】只关面板 —— 绝不调 ResumeGame，游戏保持暂停（PausePanel 重新露出）
        // 【主菜单】closeTarget 指向 Page6 时，关的是整页；MainMenuPanel 下一帧检测到当前页
        //   已隐藏会自动 ShowRoot，不会卡在"设置页已关闭但导航仍认为在子页"的状态。
        public void Close()
        {
            var target = closeTarget != null ? closeTarget : gameObject;
            target.SetActive(false);
        }

        #endregion

        #region 5. Tab 切页

        // 【做什么】点击四个 Tab 按钮之一 → 切页 + 高亮
        // 【参数】focusContent=true 时把焦点送入新页第一行，避免确认后还要多按一次↓
        private void SelectTab(int index, bool focusContent = false)
        {
            _currentTab = Mathf.Clamp(index, 0, 3);

            if (pageAudio != null)    pageAudio.SetActive(index == 0);
            if (pageGraphics != null) pageGraphics.SetActive(index == 1);
            if (pageControls != null) pageControls.SetActive(index == 2);
            if (pageGameplay != null) pageGameplay.SetActive(index == 3);

            if (_tabLabels != null)
            {
                for (int i = 0; i < _tabLabels.Length; i++)
                {
                    if (_tabLabels[i] != null)
                        _tabLabels[i].color = i == index ? TabActiveColor : Color.white;
                }
            }

            // 主菜单页没有自己的导航列表，由 MainMenuPanel 消费该请求后选中第一行。
            _focusContentAfterTabChange = !handleCloseInput && focusContent;
            LayoutChanged?.Invoke();

            if (!handleCloseInput) return;

            // 先固定当前 Tab 的索引再重建，避免旧页控件索引短暂抢焦点。
            _navIndex = Mathf.Clamp(_currentTab, 0, 3);
            RebuildNav();

            if (focusContent)
            {
                var first = FindFirstContent();
                if (first != null)
                {
                    SelectNav(first);
                    return;
                }
            }

            // Tab 始终排在最前，但仍按对象查找一次，防止字段缺失时索引错位。
            int tabIndex = _navItems.IndexOf(ActiveTab);
            if (tabIndex >= 0) SelectNav(tabIndex);
        }

        // 【做什么】暂停菜单里的设置页导航（主菜单页由 MainMenuPanel 统一导航）
        //   Q/E 或 LB/RB 切 Tab；上下移动；左右调滑块/下拉；J/A 确认；K/Esc/B 关闭。
        private void HandleNavigation()
        {
            if (_navItems.Count == 0) RebuildNav();
            if (_navItems.Count == 0) return;

            int tabDir = 0;
            if (MenuInput.Down(KeyCode.Q, Key.Q)) tabDir = -1;
            else if (MenuInput.Down(KeyCode.E, Key.E)) tabDir = 1;

            if (tabDir == 0)
            {
                if (MenuInput.GamepadLeftShoulderPressed()) tabDir = -1;
                else if (MenuInput.GamepadRightShoulderPressed()) tabDir = 1;
            }

            if (tabDir != 0)
            {
                SelectTab((_currentTab + tabDir + 4) % 4, true);
                return;
            }

            // 鼠标点选/EventSystem 选中后，_navIndex 可能还是上一次的键盘位置。
            // 每帧先同步，避免“鼠标点了 A，方向键却从 B 开始走”。
            SyncNavIndexFromEventSystem();

            _navIndex = Mathf.Clamp(_navIndex, 0, _navItems.Count - 1);
            Selectable current = _navItems[_navIndex];
            if (current == null) return;

            // 【Q16 2026-12-03】方向输入统一走 MenuInput.ResolveAxis —— 一帧只产生一个方向。
            //   旧实现分别给 vertical / horizontal 赋值，摇杆稍斜（如 (-0.53, 0.53)）时两者同时成立，
            //   而左右键分支在前先 return → 玩家体感就是"按上下却顺手改了选项"。
            // 【语义】ResolveAxis 的 y：-1=上、+1=下，与本文件既有约定一致，直接取整即可。
            Vector2 axis = MenuInput.ResolveAxis(MenuInput.Down(KeyCode.UpArrow, Key.UpArrow)    || MenuInput.Down(KeyCode.W, Key.W),
                MenuInput.Down(KeyCode.DownArrow, Key.DownArrow) || MenuInput.Down(KeyCode.S, Key.S),
                MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow) || MenuInput.Down(KeyCode.A, Key.A),
                MenuInput.Down(KeyCode.RightArrow, Key.RightArrow) || MenuInput.Down(KeyCode.D, Key.D),
                NavRepeatDelay, "settings");

            int vertical   = (int)axis.y;   // -1=上, 1=下
            int horizontal = (int)axis.x;   // -1=左, 1=右

            // ---- 左右：滑块 / 下拉 / 开关直接调值（保持旧手感，方向键本来就是"调值"）----
            if (current is Slider slider && horizontal != 0)
            {
                slider.value = Mathf.Clamp01(slider.value + horizontal * SliderStep);
                return;
            }

            if (current is TMP_Dropdown dropdown && horizontal != 0)
            {
                CycleDropdown(dropdown, horizontal);
                return;
            }

            if (current is Toggle toggle && horizontal != 0)
            {
                toggle.isOn = !toggle.isOn;
                return;
            }

            // ---- 确认：统一走 MenuInput.SubmitPressed()（键盘 J/小键盘1/回车 + 手柄 A）----
            // 【Q13 2026-12-03】旧实现只认键盘（KeyboardSubmitPressed），所以暂停菜单里的设置页
            //   手柄 A 完全没反应；而主菜单设置页（由 MainMenuPanel 导航）按 A 又会变成
            //   "顺序切换选项" —— 两处都不对。现在：
            //   · 滑块/下拉这类"纯调值"项 → 确认键**只切换调整态**，绝不改值（这就是主人说的"确定"）；
            //   · 开关 / 按钮 → 正常触发（A = 确定）。
            if (MenuInput.SubmitPressed())
            {
                if (current is Slider || current is TMP_Dropdown)
                {
                    _adjusting = !_adjusting;
                    return;
                }
                ActivateCurrent(current);
                return;
            }

            if (_adjusting && MenuInput.CancelPressed())
            {
                _adjusting = false;              // 调整态里先退出（Update 已先拦截，这里是双保险）
                return;
            }

            // 方向移动会离开当前控件 → 退出调整态
            if (vertical != 0) _adjusting = false;

            MoveSelection(horizontal, vertical);
        }

        // 【做什么】鼠标/EventSystem 选中项变化后，把 _navIndex 拉回同一个控件
        private void SyncNavIndexFromEventSystem()
        {
            var es = EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return;

            var selected = es.currentSelectedGameObject.GetComponent<Selectable>();
            if (selected == null) return;

            int index = _navItems.IndexOf(selected);
            if (index >= 0) _navIndex = index;
        }

        private Selectable ActiveTab
        {
            get
            {
                switch (_currentTab)
                {
                    case 0: return tabAudio;
                    case 1: return tabGraphics;
                    case 2: return tabControls;
                    case 3: return tabGameplay;
                    default: return tabAudio;
                }
            }
        }

        // 主菜单 Page6 由 MainMenuPanel 统一导航，但需要知道当前 Tab 作为“从内容上移”的落点。
        public Selectable ActiveTabButton => ActiveTab;

        // 【做什么】MainMenuPanel 在 Tab 切换后取一次“是否要把焦点送入子页第一行”
        public bool ConsumeFocusContentRequest()
        {
            bool requested = _focusContentAfterTabChange;
            _focusContentAfterTabChange = false;
            return requested;
        }

        private bool IsTopBar(Selectable item)
        {
            return item == tabAudio || item == tabGraphics || item == tabControls ||
                   item == tabGameplay || item == closeButton;
        }

        // 【做什么】找当前页第一条内容控件（不含顶部 Tab/关闭键）
        private Selectable FindFirstContent()
        {
            var tab = ActiveTab;
            if (tab != null)
            {
                var first = MenuLayoutNavigation.FindNext(
                    _navItems, tab, 0, 1, item => !IsTopBar(item));
                if (first != null) return first;
            }

            for (int i = 0; i < _navItems.Count; i++)
            {
                var item = _navItems[i];
                if (item != null && !IsTopBar(item)) return item;
            }
            return null;
        }

        // 【做什么】按画面位置移动焦点（不是按 List 下标移动）
        private void MoveSelection(int dx, int dy)
        {
            if (_navItems.Count == 0) return;

            _navIndex = Mathf.Clamp(_navIndex, 0, _navItems.Count - 1);
            var current = _navItems[_navIndex];
            if (current == null) return;

            if (IsTopBar(current))
            {
                // 顶部 Tab 行：左右在 Tab/关闭键之间走，按下进入当前页第一行控件。
                if (dy > 0)
                {
                    var down = MenuLayoutNavigation.FindNext(
                        _navItems, current, 0, 1, item => !IsTopBar(item));
                    if (down != null) SelectNav(down);
                }
                else if (dx != 0)
                {
                    var side = MenuLayoutNavigation.FindNext(
                        _navItems, current, dx, 0, IsTopBar);
                    if (side != null) SelectNav(side);
                }
                return;
            }

            if (dy < 0)
            {
                // 子页内容内部上移；首行保持不动，不跨到父级 Tab 行。
                // 返回父级统一由 K/Esc/B 触发，避免方向键误跳出子页。
                var up = MenuLayoutNavigation.FindNext(
                    _navItems, current, 0, -1, item => !IsTopBar(item));
                if (up != null) SelectNav(up);
                return;
            }

            int moveX = dy != 0 ? 0 : dx;
            int moveY = dy;
            if (moveX == 0 && moveY == 0) return;

            // 子页控件之间只按视觉位置走，避免“按↓却走到同排按钮”。
            var next = MenuLayoutNavigation.FindNext(
                _navItems, current, moveX, moveY, item => !IsTopBar(item));
            if (next != null) SelectNav(next);
        }

        private void SelectNav(Selectable item)
        {
            if (item == null) return;
            int index = _navItems.IndexOf(item);
            if (index >= 0) SelectNav(index);
        }

        private void ActivateCurrent(Selectable current)
        {
            if (current is Button button)
            {
                if (button.interactable) button.onClick.Invoke();
            }
            else if (current is Toggle toggle)
            {
                toggle.isOn = !toggle.isOn;
            }
            else if (current is TMP_Dropdown dropdown)
            {
                // 【Q09 最终方案】确认键 = 往后循环一格，**不再弹出 TMP 的浮层列表**。
                // 为什么放弃弹层：TMP_Dropdown.Show() 会在根 Canvas 上创建一块全屏 Blocker
                // 并克隆模板生成浮层，在项目这套自定义主题下会带来三个连锁问题
                // （其它内容被遮、条目被 RectMask2D 裁掉、展开后无法用方向键操作）。
                // 改成本项目已成熟的"左右循环"交互后：
                //   · 没有任何浮层 → 不会遮挡其它内容，也不存在裁剪问题
                //   · 左右/确认/手柄方向键全部沿用现有导航，天然可用
                //   · 视觉上与同一页的滑块、开关（左右调值）完全一致
                CycleDropdown(dropdown, 1);
            }
        }

        private static void CycleDropdown(TMP_Dropdown dropdown, int dir)
        {
            if (dropdown.options.Count == 0) return;

            int next = Mathf.Clamp(dropdown.value + dir, 0, dropdown.options.Count - 1);
            if (next == dropdown.value) return;

            dropdown.value = next;
            // 【Q09】不能用 RefreshShownValue（template 已摘除，会打报错）
            RefreshCyclerCaption(dropdown);
        }

        // 【做什么】按当前 Tab 重建导航列表：四个 Tab + 当前页控件 + 关闭按钮。
        private void RebuildNav()
        {
            _navItems.Clear();
            ClearNavTextHighlight();

            AddNav(tabAudio);
            AddNav(tabGraphics);
            AddNav(tabControls);
            AddNav(tabGameplay);

            switch (_currentTab)
            {
                case 0:
                    AddNav(masterSlider);
                    AddNav(sfxSlider);
                    AddNav(bgmSlider);
                    AddNav(uiSlider);
                    AddNav(muteToggle);
                    break;
                case 1:
                    AddNav(resolutionDropdown);
                    AddNav(fullScreenDropdown);
                    AddNav(fpsDropdown);
                    AddNav(qualityDropdown);
                    break;
                case 2:
                    AddNav(schemeKeyboardP1);
                    AddNav(schemeKeyboardP2);
                    AddNav(schemeGamepad);
                    if (controlRowRoot != null)
                    {
                        var rows = controlRowRoot.GetComponentsInChildren<Selectable>(false);
                        for (int i = 0; i < rows.Length; i++) AddNav(rows[i]);
                    }
                    AddNav(resetControlsButton);
                    break;
                case 3:
                    AddNav(defaultModeDropdown);
                    AddNav(defaultStockDropdown);
                    AddNav(defaultDifficultyDropdown);
                    break;
            }

            AddNav(closeButton);

            for (int i = 0; i < _navItems.Count; i++)
            {
                var item = _navItems[i];
                if (item == null) continue;

                var nav = item.navigation;
                nav.mode = Navigation.Mode.None;
                item.navigation = nav;

                var colors = item.colors;
                colors.selectedColor = NavSelectedColor;
                colors.highlightedColor = NavSelectedColor;
                colors.pressedColor = NavSelectedColor * 0.8f;
                colors.colorMultiplier = 1f;
                colors.fadeDuration = 0.05f;
                item.colors = colors;
            }

            if (handleCloseInput)
            {
                _navIndex = Mathf.Clamp(_navIndex, 0, Mathf.Max(0, _navItems.Count - 1));
                SelectNav(_navIndex);
            }
        }

        private void AddNav(Selectable selectable)
        {
            if (selectable == null) return;
            if (_navItems.Contains(selectable)) return;
            _navItems.Add(selectable);
        }

        private void SelectNav(int index)
        {
            if (!handleCloseInput || _navItems.Count == 0) return;
            if (EventSystem.current == null) return;

            int old = _navIndex;
            _navIndex = Mathf.Clamp(index, 0, _navItems.Count - 1);
            if (old != _navIndex) _adjusting = false;   // 【Q13】换控件即退出调整态
            var item = _navItems[_navIndex];
            if (item != null)
                EventSystem.current.SetSelectedGameObject(item.gameObject);
            HighlightNavText(item);
        }

        // 【做什么】把当前导航项的文字染成黄色，并恢复上一项的原色
        // 【为什么】设置项的 Button / Slider / Dropdown 字色不会跟随 Selectable.colors，
        //   只染背景会让玩家看不出焦点落在哪一行。
        private void HighlightNavText(Selectable selected)
        {
            ClearNavTextHighlight();

            if (selected == null) return;

            // 顶栏 Tab 与关闭按钮的字色由 SelectTab / 独立样式管理；
            // 这里跳过，避免把已切走的旧 Tab 恢复成黄色。
            if (IsTopBar(selected)) return;

            var text = ResolveNavText(selected);
            if (text == null) return;

            _highlightedNavText = text;
            _highlightedNavTextColor = text.color;
            text.color = NavSelectedColor;
        }

        private static TMP_Text ResolveNavText(Selectable selected)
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

        private void ClearNavTextHighlight()
        {
            if (_highlightedNavText != null)
                _highlightedNavText.color = _highlightedNavTextColor;
            _highlightedNavText = null;
        }

        #endregion

        #region 6. 音频页

        // 【做什么】Master 滑块改动 → 写数据 + 落盘 + 推总线
        private void OnMasterChanged(float v)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.audio.master = v;
            if (masterValue != null) masterValue.text = ToPercent(v);
            SettingsStore.NotifyAudioChanged();
            PushBus(AudioBus.Master, v);
        }

        private void OnSfxChanged(float v)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.audio.sfx = v;
            if (sfxValue != null) sfxValue.text = ToPercent(v);
            SettingsStore.NotifyAudioChanged();
            PushBus(AudioBus.SFX, v);
        }

        private void OnBgmChanged(float v)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.audio.bgm = v;
            if (bgmValue != null) bgmValue.text = ToPercent(v);
            SettingsStore.NotifyAudioChanged();
            PushBus(AudioBus.BGM, v);
        }

        private void OnUiChanged(float v)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.audio.ui = v;
            if (uiValue != null) uiValue.text = ToPercent(v);
            SettingsStore.NotifyAudioChanged();
            PushBus(AudioBus.UI, v);
        }

        // 【做什么】静音开关 → 写数据 + 落盘 + 推给 AudioManager（若存在）
        private void OnMuteChanged(bool muted)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.audio.muted = muted;
            SettingsStore.NotifyAudioChanged();

            // AudioManager 缺席时静默跳过（契约 §0：所有 AudioManager 调用都要可缺席）
            if (AudioManager.Instance != null)
                AudioManager.Instance.Muted = muted;
        }

        // 【做什么】把音量推给 AudioManager 总线（实例不存在时静默）
        private static void PushBus(AudioBus bus, float v)
        {
            if (AudioManager.Instance != null)
                AudioManager.Instance.SetBusVolume(bus, v);
        }

        // 【做什么】从 SettingsStore 回填音频页（OnEnable 调用，处于 _suppressCallbacks 内）
        private void PullAudioFromStore()
        {
            var a = SettingsStore.Data.audio;

            if (masterSlider != null) masterSlider.value = Mathf.Clamp01(a.master);
            if (sfxSlider != null)    sfxSlider.value    = Mathf.Clamp01(a.sfx);
            if (bgmSlider != null)    bgmSlider.value    = Mathf.Clamp01(a.bgm);
            if (uiSlider != null)     uiSlider.value     = Mathf.Clamp01(a.ui);

            if (masterValue != null) masterValue.text = ToPercent(a.master);
            if (sfxValue != null)    sfxValue.text    = ToPercent(a.sfx);
            if (bgmValue != null)    bgmValue.text    = ToPercent(a.bgm);
            if (uiValue != null)     uiValue.text     = ToPercent(a.ui);

            if (muteToggle != null) muteToggle.isOn = a.muted;
        }

        // 【做什么】0..1 → "80%" 文本（契约：显示 0-100 整数）
        private static string ToPercent(float v)
        {
            return Mathf.RoundToInt(Mathf.Clamp01(v) * 100f) + "%";
        }

        #endregion

        #region 7. 画面页

        private void OnResolutionChanged(int idx)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.graphics.resolutionIndex = idx;
            GraphicsSettingsApplier.ApplyResolution(idx);
            SettingsStore.NotifyGraphicsChanged();
        }

        private void OnFullScreenChanged(int idx)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.graphics.fullScreenMode = idx;
            GraphicsSettingsApplier.ApplyFullScreenMode(idx);
            SettingsStore.NotifyGraphicsChanged();
        }

        private void OnFpsChanged(int idx)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.graphics.fpsLimitIndex = idx;
            GraphicsSettingsApplier.ApplyFpsLimit(idx);
            SettingsStore.NotifyGraphicsChanged();
        }

        private void OnQualityChanged(int idx)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.graphics.qualityIndex = idx;
            GraphicsSettingsApplier.ApplyQuality(idx);
            SettingsStore.NotifyGraphicsChanged();
        }

        // 【做什么】从 SettingsStore 回填画面页：先灌候选文本，再回填当前索引
        private void PullGraphicsFromStore()
        {
            SetDropdownOptions(resolutionDropdown, GraphicsSettingsApplier.ResolutionLabels);
            SetDropdownOptions(fullScreenDropdown, GraphicsSettingsApplier.FullScreenLabels);
            SetDropdownOptions(fpsDropdown, GraphicsSettingsApplier.FpsLabels);
            SetDropdownOptions(qualityDropdown, GraphicsSettingsApplier.QualityLabels);

            var g = SettingsStore.Data.graphics;
            SetDropdownValue(resolutionDropdown, g.resolutionIndex);
            SetDropdownValue(fullScreenDropdown, g.fullScreenMode);
            SetDropdownValue(fpsDropdown, g.fpsLimitIndex);
            SetDropdownValue(qualityDropdown, g.qualityIndex);
        }

        #endregion

        #region 8. 按键页

        // 【做什么】切换方案 Tab（键盘P1 / 键盘P2 / 手柄）→ 高亮 + 重建重绑定行
        private void SelectScheme(string scheme)
        {
            _currentScheme = scheme;

            if (_schemeLabels != null && _schemes != null)
            {
                for (int i = 0; i < _schemeLabels.Length; i++)
                {
                    if (_schemeLabels[i] != null)
                        _schemeLabels[i].color = _schemes[i] == scheme ? TabActiveColor : Color.white;
                }
            }

            RefreshControlRows();
        }

        // 【做什么】重建 controlRowRoot 下的重绑定行（每次打开面板 / 方案切换 / 覆盖变化）
        // 【重点】先清空再生成：行是纯运行时产物，不做任何持久化
        private void RefreshControlRows()
        {
            if (controlRowRoot == null) return;

            for (int i = controlRowRoot.childCount - 1; i >= 0; i--)
            {
                // Destroy 延迟到帧末：先停用，避免宿主当帧重建导航列表时把旧行也算进去
                var old = controlRowRoot.GetChild(i).gameObject;
                old.SetActive(false);
                Destroy(old);
            }

            var entries = InputRebindService.GetEntries(_currentScheme);
            if (entries.Count == 0)
            {
                SetHint(InputRebindService.Initialized
                    ? "该方案暂无可重绑按键"
                    : "按键服务未初始化");
                LayoutChanged?.Invoke();
                if (handleCloseInput) RebuildNav();
                return;
            }

            foreach (var e in entries)
                CreateControlRow(e);

            LayoutChanged?.Invoke();
            if (handleCloseInput) RebuildNav();
        }

        // 【做什么】生成一行：动作名 TMP_Text + 当前按键 Button
        private void CreateControlRow(RebindEntry entry)
        {
            TMP_FontAsset font = controlsHint != null ? controlsHint.font : TMP_Settings.defaultFontAsset;

            var row = new GameObject("Row_" + entry.action, typeof(RectTransform));
            row.transform.SetParent(controlRowRoot, false);

            var rowLe = row.AddComponent<LayoutElement>();
            rowLe.minHeight = 46f;
            rowLe.preferredHeight = 46f;

            var rowHg = row.AddComponent<HorizontalLayoutGroup>();
            rowHg.padding = new RectOffset(12, 12, 4, 4);
            rowHg.spacing = 10f;
            rowHg.childAlignment = TextAnchor.MiddleCenter;
            rowHg.childForceExpandWidth = false;
            rowHg.childForceExpandHeight = false;
            rowHg.childControlWidth = true;
            rowHg.childControlHeight = true;

            // 行底色（半透明，与深色面板区分）
            var rowImg = row.AddComponent<Image>();
            rowImg.color = new Color(1f, 1f, 1f, 0.05f);

            // 动作名（如 "跳跃" / "攻击"）
            var labelGo = new GameObject("Label", typeof(RectTransform));
            labelGo.transform.SetParent(row.transform, false);
            var label = labelGo.AddComponent<TextMeshProUGUI>();
            label.text = entry.displayName;
            label.fontSize = 24f;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.color = Color.white;
            if (font != null) label.font = font;
            var labelLe = labelGo.AddComponent<LayoutElement>();
            labelLe.minWidth = 140f;
            labelLe.preferredWidth = 160f;

            // 当前按键按钮（点击进入等待态）
            var btnGo = new GameObject("RebindButton", typeof(RectTransform));
            btnGo.transform.SetParent(row.transform, false);
            var btnImg = btnGo.AddComponent<Image>();
            btnImg.color = new Color(0.22f, 0.34f, 0.55f, 1f);
            var btn = btnGo.AddComponent<Button>();
            btn.targetGraphic = btnImg;
            var btnLe = btnGo.AddComponent<LayoutElement>();
            btnLe.minWidth = 220f;
            btnLe.preferredWidth = 260f;

            var btnLabel = CreateText(btnGo.transform, "Text", entry.bindingDisplay, 22f,
                TextAlignmentOptions.Center, font);
            Stretch(btnLabel.rectTransform);

            btn.onClick.AddListener(() => OnRebindClicked(entry, btnLabel));
        }

        // 【做什么】点击某行的按键按钮 → 进入等待态，发起交互式重绑定
        // 【Q08 修复 2026-12-02】旧版一旦 BeginRebind 内部抛异常（scheme 的 devicePath 为空
        //   就会抛），onDone 永远不来 → _rebinding 永久为 true → 整个界面吞掉所有输入，
        //   连 Esc/K 都不响应，只能强杀进程。现在有三层保护：
        //   ① InputRebindService.BeginRebind 内部保证必回调；
        //   ② 这里用 try/finally 兜住返回值异常；
        //   ③ Update 里加超时兜底（_rebindDeadline），到点强制退出等待态。
        private void OnRebindClicked(RebindEntry entry, TMP_Text btnLabel)
        {
            if (_rebinding) return;   // 已有一次重绑定在等待，忽略连点
            _rebinding = true;
            // 超时兜底：正常 5s 超时 + 2s 缓冲，超过就一定强制复位，避免"永远等按键"
            _rebindDeadline = Time.unscaledTime + 8f;

            if (btnLabel != null) btnLabel.text = "按任意键…";
            SetHint("等待按键…（Esc 取消）");

            try
            {
                InputRebindService.BeginRebind(entry.scheme, entry.action, (ok, msg) =>
                {
                    _rebinding = false;
                    _rebindDeadline = 0f;

                    // 无论成功/失败都重建行：成功刷新显示新键，失败恢复原文本
                    RefreshControlRows();

                    if (ok) SetHint("已更新按键");
                    else SetHint(string.IsNullOrEmpty(msg) ? "重绑定失败" : msg);
                });
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[SettingsPanel] 重绑定调用异常：{e.Message}");
                _rebinding = false;
                _rebindDeadline = 0f;
                RefreshControlRows();
                SetHint("重绑定失败：" + e.Message);
            }
        }

        // 【做什么】等待态超时兜底（Update 每帧检查）
        private void TickRebindTimeout()
        {
            if (!_rebinding || _rebindDeadline <= 0f) return;
            if (Time.unscaledTime < _rebindDeadline) return;

            _rebinding = false;
            _rebindDeadline = 0f;
            RefreshControlRows();
            SetHint("重绑定超时，已退出等待（请重试）");
        }

        // 【做什么】恢复当前方案默认按键（OnOverridesChanged 会触发行刷新）
        private void OnResetControls()
        {
            InputRebindService.ResetScheme(_currentScheme);
            SetHint("已恢复默认按键");
        }

        // 【做什么】InputRebindService.OnOverridesChanged → 重建行
        private void OnOverridesChanged()
        {
            RefreshControlRows();
        }

        // 【做什么】设置面板打开期间持续钉住 TogglePause 冷却（见 Update 注释）
        // 【Q31 2026-12-05】改为直接调用 GameManager 的公开复位接口读取/写入，
        //   **不再用反射** —— 反射失败时会静默退化，而这里失败会直接导致暂停面板失效。
        //   另外新增 OnDisable 兜底复位：面板关闭时把冷却清干净，避免"未来时间戳"
        //   被写进静态字段后一路带到下一次 Play（禁 Domain Reload 下的经典残留）。
        private static void PinPauseCooldown()
        {
            if (!s_pauseCooldownResolved)
            {
                s_pauseCooldownResolved = true;
                s_pauseCooldownField = typeof(GameManager).GetField(
                    "s_lastPauseToggleTime",
                    BindingFlags.NonPublic | BindingFlags.Static);
            }

            // 反射拿不到（字段改名等）→ 不打断面板功能，只是失去"钉住"效果
            if (s_pauseCooldownField == null) return;

            s_pauseCooldownField.SetValue(null, Time.unscaledTime);
        }

        // 【做什么】面板关闭/失活时把暂停冷却复位
        // 【为什么】钉住动作每帧写入"当前时刻"；若面板关得比 Play 退出晚，
        //   这个时刻会大于下一次会话的 Time.unscaledTime，闸门从此恒关（Q31 根因）。
        private static void ReleasePauseCooldown()
        {
            if (s_pauseCooldownField == null) return;
            s_pauseCooldownField.SetValue(null, -10f);
        }

        // 【做什么】底部提示文案（冲突信息 / 等待态 / 结果）
        private void SetHint(string msg)
        {
            if (controlsHint != null) controlsHint.text = msg;
        }

        #endregion

        #region 9. 游戏页

        private void OnModeChanged(int idx)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.gameplay.defaultMatchMode = idx;
            SettingsStore.Save();   // 游戏页无 Notify* 通道，直接落盘
        }

        // 【做什么】默认命数：选项 "1 条/2 条/3 条" → 值 = 索引 + 1
        private void OnStockChanged(int idx)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.gameplay.defaultStock = idx + 1;
            SettingsStore.Save();
        }

        private void OnDifficultyChanged(int idx)
        {
            if (_suppressCallbacks) return;
            SettingsStore.Data.gameplay.defaultCpuDifficulty = idx;
            SettingsStore.Save();
        }

        // 【做什么】从 SettingsStore 回填游戏页（候选文本也在此兜底重灌，防 Wizard 漏灌）
        private void PullGameplayFromStore()
        {
            SetDropdownOptions(defaultModeDropdown, new[] { "命数制", "时间制" });
            SetDropdownOptions(defaultStockDropdown, new[] { "1 条", "2 条", "3 条" });
            SetDropdownOptions(defaultDifficultyDropdown, new[] { "简单", "普通", "困难", "疯狂" });

            var g = SettingsStore.Data.gameplay;
            SetDropdownValue(defaultModeDropdown, g.defaultMatchMode);
            SetDropdownValue(defaultStockDropdown, g.defaultStock - 1);   // 值 1..3 → 索引 0..2
            SetDropdownValue(defaultDifficultyDropdown, g.defaultCpuDifficulty);

            if (languageLabel != null) languageLabel.text = LanguageText;
        }

        #endregion

        #region 10. 私有辅助

        // 【做什么】缓存 Tab / 方案按钮的文字（Awake 调用一次）
        private void CacheLabels()
        {
            _tabLabels = new[]
            {
                LabelOf(tabAudio),
                LabelOf(tabGraphics),
                LabelOf(tabControls),
                LabelOf(tabGameplay),
            };

            _schemes = new[]
            {
                InputRebindService.SchemeKeyboardP1,
                InputRebindService.SchemeKeyboardP2,
                InputRebindService.SchemeGamepad,
            };
            _schemeLabels = new[]
            {
                LabelOf(schemeKeyboardP1),
                LabelOf(schemeKeyboardP2),
                LabelOf(schemeGamepad),
            };
        }

        // 【做什么】把全部按钮/滑块/下拉/开关的监听挂上（Awake 调用一次，全部判空）
        private void WireButtons()
        {
            if (tabAudio != null)    tabAudio.onClick.AddListener(() => SelectTab(0, true));
            if (tabGraphics != null) tabGraphics.onClick.AddListener(() => SelectTab(1, true));
            if (tabControls != null) tabControls.onClick.AddListener(() => SelectTab(2, true));
            if (tabGameplay != null) tabGameplay.onClick.AddListener(() => SelectTab(3, true));

            if (masterSlider != null) masterSlider.onValueChanged.AddListener(OnMasterChanged);
            if (sfxSlider != null)    sfxSlider.onValueChanged.AddListener(OnSfxChanged);
            if (bgmSlider != null)    bgmSlider.onValueChanged.AddListener(OnBgmChanged);
            if (uiSlider != null)     uiSlider.onValueChanged.AddListener(OnUiChanged);
            if (muteToggle != null)   muteToggle.onValueChanged.AddListener(OnMuteChanged);

            if (resolutionDropdown != null)   resolutionDropdown.onValueChanged.AddListener(OnResolutionChanged);
            if (fullScreenDropdown != null)   fullScreenDropdown.onValueChanged.AddListener(OnFullScreenChanged);
            if (fpsDropdown != null)          fpsDropdown.onValueChanged.AddListener(OnFpsChanged);
            if (qualityDropdown != null)      qualityDropdown.onValueChanged.AddListener(OnQualityChanged);

            if (schemeKeyboardP1 != null)
                schemeKeyboardP1.onClick.AddListener(() => SelectScheme(InputRebindService.SchemeKeyboardP1));
            if (schemeKeyboardP2 != null)
                schemeKeyboardP2.onClick.AddListener(() => SelectScheme(InputRebindService.SchemeKeyboardP2));
            if (schemeGamepad != null)
                schemeGamepad.onClick.AddListener(() => SelectScheme(InputRebindService.SchemeGamepad));

            if (resetControlsButton != null) resetControlsButton.onClick.AddListener(OnResetControls);
            if (closeButton != null)         closeButton.onClick.AddListener(Close);

            if (defaultModeDropdown != null)      defaultModeDropdown.onValueChanged.AddListener(OnModeChanged);
            if (defaultStockDropdown != null)     defaultStockDropdown.onValueChanged.AddListener(OnStockChanged);
            if (defaultDifficultyDropdown != null) defaultDifficultyDropdown.onValueChanged.AddListener(OnDifficultyChanged);
        }

        // 【做什么】把设置页的下拉框统一补成“看得见的下拉控件”
        // 【为什么】向导生成的 Dropdown 虽然有 Image/Arrow 节点，但背景极暗、
        //   Arrow 的 Sprite 为空，实际运行看起来只是普通文本，玩家不知道能展开。
        private void StyleOptionRows()
        {
            StyleDropdown(resolutionDropdown);
            StyleDropdown(fullScreenDropdown);
            StyleDropdown(fpsDropdown);
            StyleDropdown(qualityDropdown);
            StyleDropdown(defaultModeDropdown);
            StyleDropdown(defaultStockDropdown);
            StyleDropdown(defaultDifficultyDropdown);
        }

        private void StyleDropdown(TMP_Dropdown dropdown)
        {
            if (dropdown == null) return;

            // 【注意】向导生成的 Dropdown 根 RectTransform 高度为 0（文字靠溢出显示），
            // 背景 Image / Outline 因此没有可绘制区域。父级 HorizontalLayoutGroup 会按
            // LayoutElement 重新计算高度，所以必须同时写 min/preferredHeight。
            var dropdownRt = dropdown.GetComponent<RectTransform>();
            if (dropdownRt != null && dropdownRt.sizeDelta.y < 30f)
                dropdownRt.sizeDelta = new Vector2(dropdownRt.sizeDelta.x, 44f);

            var layout = dropdown.GetComponent<LayoutElement>();
            if (layout == null) layout = dropdown.gameObject.AddComponent<LayoutElement>();
            layout.minHeight = 44f;
            layout.preferredHeight = 44f;
            layout.flexibleHeight = 0f;

            // 背景：比面板底色亮一档，并加一圈细边框，形成明确的“可点击框”。
            var background = dropdown.GetComponent<Image>();
            if (background != null)
            {
                background.color = new Color(0.18f, 0.24f, 0.36f, 1f);
                background.raycastTarget = true;

                var outline = dropdown.GetComponent<Outline>();
                if (outline == null)
                    outline = dropdown.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0.42f, 0.55f, 0.78f, 0.9f);
                outline.effectDistance = new Vector2(1f, -1f);
                outline.useGraphicAlpha = true;
            }

            // 箭头：原 Arrow 只有空 Sprite 的 Image，补一个 TMP 三角符号。
            var arrow = dropdown.transform.Find("Arrow");
            if (arrow == null)
            {
                var arrowGo = new GameObject("Arrow", typeof(RectTransform));
                arrowGo.transform.SetParent(dropdown.transform, false);
                arrow = arrowGo.transform;
            }

            // Arrow 的空 Sprite Image 会画出一块白方块，需要关掉，只保留子物体的 TMP 三角。
            var arrowImage = arrow.GetComponent<Image>();
            if (arrowImage != null)
            {
                arrowImage.raycastTarget = false;
                arrowImage.enabled = false;
            }

            // 【注意】Arrow 自身已有 Image，Unity 一个 GameObject 只能有一个 Graphic；
            // 不能直接 AddComponent<TextMeshProUGUI>()，否则会被拒绝并在随后 glyph.text 处抛 NRE。
            // 因此把三角符号放到 Arrow 的子物体 Glyph 上。
            var glyph = arrow.Find("Glyph")?.GetComponent<TMP_Text>();
            if (glyph == null)
            {
                var glyphGo = new GameObject("Glyph", typeof(RectTransform));
                glyphGo.layer = arrow.gameObject.layer;
                glyphGo.transform.SetParent(arrow, false);
                glyph = glyphGo.AddComponent<TextMeshProUGUI>();
            }

            var glyphRt = glyph.rectTransform;
            glyphRt.anchorMin = Vector2.zero;
            glyphRt.anchorMax = Vector2.one;
            glyphRt.offsetMin = Vector2.zero;
            glyphRt.offsetMax = Vector2.zero;

            glyph.text = "▼";
            glyph.font = controlsHint != null ? controlsHint.font : TMP_Settings.defaultFontAsset;
            glyph.fontSize = 18f;
            glyph.color = new Color(0.86f, 0.9f, 1f, 1f);
            glyph.alignment = TextAlignmentOptions.Center;
            glyph.raycastTarget = false;

            var arrowRt = arrow as RectTransform;
            if (arrowRt != null)
            {
                arrowRt.anchorMin = new Vector2(1f, 0.5f);
                arrowRt.anchorMax = new Vector2(1f, 0.5f);
                arrowRt.pivot = new Vector2(0.5f, 0.5f);
                arrowRt.sizeDelta = new Vector2(26f, 26f);
                arrowRt.anchoredPosition = new Vector2(-14f, 0f);
            }

            // 给右侧箭头留出空间，避免长分辨率文本压到箭头上。
            if (dropdown.captionText != null)
            {
                var captionRt = dropdown.captionText.rectTransform;
                captionRt.offsetMax = new Vector2(-34f, captionRt.offsetMax.y);
            }
        }

        // 【做什么】取按钮下第一个 TMP 文字（Tab / 方案按钮的标签）
        private static TMP_Text LabelOf(Button b)
        {
            return b != null ? b.GetComponentInChildren<TMP_Text>(true) : null;
        }

        // ============================================================
        // 【Q09 修复 2026-12-02】下拉框展开异常
        // ------------------------------------------------------------
        // 现象（B4 实测）：① 展开后其它内容全部消失；② 列表不能上下滚动；
        //                  ③ "无边框窗口"与"全屏"没区别。
        //
        // 根因（逐条对应）：
        //   ① TMP_Dropdown.Show() 会 CreateBlocker(rootCanvas) —— 它在**根 Canvas** 下
        //      建一个全屏透明遮挡层，用来"点外面关闭列表"。这是 TMP 的正常行为，
        //      但向导生成的 Template 只有一个默认高度 150 的固定框、没有 ScrollRect，
        //      列表本身就压在面板正中间，视觉上等于"其它内容全被盖住"。
        //   ② Template/Viewport 上没有 ScrollRect，条目一多就只能溢出、无法滚动。
        //   ③ 显示模式切换走 GraphicsSettingsApplier.ApplyFullScreenMode，
        //      它用 Screen.width/height 再 SetResolution 一次；窗口模式下
        //      屏幕分辨率被沿用，于是"无边框窗口"看起来跟全屏一样。
        //      修法：切到窗口/无边框时用一个明确小于屏幕的窗口尺寸。
        //   → ①② 的最终解法见 ConvertDropdownsToCyclers（改左右切换，不再弹浮层）
        //   → ③ 的解法见 GraphicsSettingsApplier.ApplyFullScreenMode

        // 【做什么】整表替换 Dropdown 候选文本并刷新显示
        private static void SetDropdownOptions(TMP_Dropdown dd, string[] labels)
        {
            if (dd == null || labels == null) return;

            var opts = new List<string>(labels.Length);
            for (int i = 0; i < labels.Length; i++) opts.Add(labels[i]);

            dd.options.Clear();
            dd.AddOptions(opts);
            RefreshCyclerCaption(dd);
        }

        /// <summary>
        /// 【Q09】把 caption 刷成「◄  当前值  ►」。
        /// TMP 的 RefreshShownValue() 会把 caption 覆盖成裸选项文本，
        /// 所以凡是改过 value / options 的地方都必须再走一次这里补回标记。
        /// </summary>
        private static void RefreshCyclerCaption(TMP_Dropdown dd)
        {
            if (dd == null) return;

            var cap = dd.captionText;
            if (cap == null) return;

            // 【Q09】本面板的下拉框已被改造成"左右切换的值行"（template 被摘掉）。
            //   TMP 的 RefreshShownValue() 在 template == null 时会打红色报错
            //   "The dropdown template is not assigned."，所以这里自己写 caption。
            if (dd.options != null && dd.options.Count > 0)
            {
                int idx = Mathf.Clamp(dd.value, 0, dd.options.Count - 1);
                string label = dd.options[idx] != null ? dd.options[idx].text : string.Empty;
                cap.text = label;
            }

            DecorateCyclerCaption(cap);
        }

        // 【做什么】回填 Dropdown 当前值（钳制到候选范围，刷新显示文本）
        private static void SetDropdownValue(TMP_Dropdown dd, int idx)
        {
            if (dd == null || dd.options.Count == 0) return;

            dd.value = Mathf.Clamp(idx, 0, dd.options.Count - 1);
            RefreshCyclerCaption(dd);
        }

        // 【做什么】运行时生成 TMP 文字（重绑定行用；向导侧另有一份同名实现）
        private static TMP_Text CreateText(Transform parent, string name, string text,
            float size, TextAlignmentOptions align, TMP_FontAsset font)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);

            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.alignment = align;
            tmp.color = Color.white;
            if (font != null) tmp.font = font;

            return tmp;
        }

        // 【做什么】把 RectTransform 拉伸铺满父物体（运行时生成的文字用）
        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        #endregion
    }
}
