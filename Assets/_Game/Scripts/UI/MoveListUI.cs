using SuperSmashLike.Core;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SuperSmashLike.UI
{
    public class MoveListUI : MonoBehaviour
    {
        [Header("UI")]
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI playerText;
        [SerializeField] private Transform contentRoot;
        [SerializeField] private GameObject itemPrefab;
        [SerializeField] private GameObject emptyHint;
        [SerializeField] private ScrollRect scrollRect;

        [Header("Tabs")]
        [SerializeField] private Button tabJab;
        [SerializeField] private Button tabTilt;
        [SerializeField] private Button tabSmash;
        [SerializeField] private Button tabAerial;
        [SerializeField] private Button tabSpecial;
        [SerializeField] private Button tabGrab;

        [Header("Tab Navigation")]
        [Tooltip("方向键切换 Tab 的手柄重复延迟（秒）")]
        [SerializeField] private float tabRepeatDelay = MenuInput.NavInitialDelay;
        // ============================================================
        // 【Q18 复修 2026-12-05】配色固定化（回答主人疑问："是实时计算的吗？"）
        // ------------------------------------------------------------
        // 结论：**不是随机/实时算出来的**，是这几个 SerializeField 的固定值。
        //   但旧默认值有个真问题：inactiveTabColor = 纯白(1,1,1)，
        //   而 Tab 按钮底图本身也接近白 → "选中(黄) / 未选中(白)" 在浅底上
        //   亮度几乎一致，只差一点点色相；再叠加 UGUI 的 ColorTint 相乘，
        //   肉眼就会觉得"颜色在飘、说不清哪个是选中的"。
        // 修法：把默认值改成**明暗差别明显**的一组（深底 + 亮黄），
        //   并让未选中用半亮灰而不是纯白 —— 高亮不再靠"细微色相差"表达。
        // ------------------------------------------------------------
        [Tooltip("当前选中 Tab 的底色（亮黄）")]
        [SerializeField] private Color activeTabColor = new Color(1f, 0.80f, 0.18f, 1f);
        [Tooltip("未选中 Tab 的底色（中灰，明显暗于选中）")]
        [SerializeField] private Color inactiveTabColor = new Color(0.22f, 0.21f, 0.20f, 1f);

        // Tab 文字色单独控制：选中态压亮黄底用深色，未选中压深底用浅色
        [Tooltip("当前选中 Tab 的文字颜色（压亮黄底 → 深色）")]
        [SerializeField] private Color activeTabTextColor = new Color(0.10f, 0.08f, 0.05f, 1f);
        [Tooltip("未选中 Tab 的文字颜色（压深底 → 浅色）")]
        [SerializeField] private Color inactiveTabTextColor = new Color(0.88f, 0.86f, 0.82f, 1f);

        [Header("Player Tabs (仅战斗暂停的出招表)")]
        [Tooltip("玩家切换 Tab 的容器（子物体在运行时按已参战玩家生成）")]
        [SerializeField] private RectTransform playerTabBar;
        [Tooltip("Q/E 按键提示的文字颜色")]
        [SerializeField] private Color playerHintColor = Color.white;
        [Tooltip("每个玩家 Tab 按钮的尺寸")]
        [SerializeField] private Vector2 playerTabSize = new Vector2(110f, 60f);
        [Tooltip("两侧按键提示的尺寸")]
        [SerializeField] private Vector2 playerHintSize = new Vector2(56f, 60f);
        [Tooltip("键盘：左 / 右 切换玩家的提示文字")]
        [SerializeField] private string hintKeyPrev = "Q";
        [SerializeField] private string hintKeyNext = "E";
        [Tooltip("手柄：左 / 右 肩键切换玩家的提示文字")]
        [SerializeField] private string hintPadPrev = "LB";
        [SerializeField] private string hintPadNext = "RB";

        // Tab 的排列顺序（方向键左右/上下循环的单位）
        private static readonly MoveCategory[] TabOrder =
        {
            MoveCategory.Jab, MoveCategory.Tilt, MoveCategory.Smash,
            MoveCategory.Aerial, MoveCategory.Special, MoveCategory.Grab
        };

        private List<FighterData.MoveListEntry> _allEntries;
        private MoveCategory _currentTab;

        private int _currentPlayerId = -1;   // 当前展示的玩家（-1=未指定）
        private bool _allowPlayerSwitch;      // 是否允许在出招表内切换玩家（战斗暂停=允许）

        // 玩家 Tab 栏的运行时内容（按钮 = 已参战玩家；两端 = Q/E 提示）
        private readonly List<Button> _playerTabs = new List<Button>();
        private readonly List<int> _playerTabIds = new List<int>();
        private bool _playerBarDirty = true;   // true = 下次显示时重建玩家 Tab

        private TextMeshProUGUI _hintPrev;     // 左侧切换提示（键盘 Q / 手柄 LB）
        private TextMeshProUGUI _hintNext;     // 右侧切换提示（键盘 E / 手柄 RB）
        private bool _useGamepadHints;         // 最近一次使用的设备是手柄 → 显示肩键提示

        private void Start()
        {
            if (tabJab) tabJab.onClick.AddListener(() => SwitchTab(MoveCategory.Jab));
            if (tabTilt) tabTilt.onClick.AddListener(() => SwitchTab(MoveCategory.Tilt));
            if (tabSmash) tabSmash.onClick.AddListener(() => SwitchTab(MoveCategory.Smash));
            if (tabAerial) tabAerial.onClick.AddListener(() => SwitchTab(MoveCategory.Aerial));
            if (tabSpecial) tabSpecial.onClick.AddListener(() => SwitchTab(MoveCategory.Special));
            if (tabGrab) tabGrab.onClick.AddListener(() => SwitchTab(MoveCategory.Grab));
            SwitchTab(MoveCategory.Jab);
        }

        // 方向键/摇杆切换 Tab —— 出招表在"战斗暂停"和"角色选择"两处共用（同一个共享组件），
        // 打开时由本组件接管方向键；角色选择界面里 P2 的方向键选人由 CharacterSelectPanel
        // 在出招表打开时主动让出（见其 HandlePlayerInput/HandleGamepadInput）。
        /// <summary>
        /// 【Q18】确保出招表有一层够不透明的深色底，避免战斗画面透过文字。
        /// 【重点】实测这套面板有**两层**大底图，必须都压住：
        ///   · 根节点 MoveListUI      color=(1,1,1,0.65)  sprite=UI_Bg_MenuSoft
        ///   · ScrollView（内层）     color=(1,1,1,0.392) sprite=Background
        ///   只改根节点的话，内层那 0.392 的浅色底仍会透出战斗画面 ——
        ///   文字压在"会动的背景"上，观感就是"字色在变"。
        /// 幂等：只在明显偏透时改一次。
        /// </summary>
        private void EnsureOpaqueBackdrop()
        {
            if (_backdropChecked) return;
            _backdropChecked = true;

            var want = new Color(0.06f, 0.055f, 0.05f, 1f);   // 【U27】alpha 提到 1.0

            // 【U27 2026-12-05 补充】实测除了根节点与 ScrollView，还**漏掉了两层**：
            //   · 出招表根下的子容器（旧场景里有一个近全屏的浅色底）
            //   · MoveDetail 右侧面板（新建的，自带不透明底，无需改）
            //   主菜单的"冒险模式/无尽模式/个人中心/设置/退出游戏"就是透进来的，
            //   明显能和左侧招式卡叠在一起（截图确认）。
            //   这里把**所有覆盖超过 60% 屏幕的 Image** 统一压成不透明深色。
            var rootRt = transform as RectTransform;
            float rootArea = rootRt != null ? rootRt.rect.width * rootRt.rect.height : 1920f * 1080f;

            foreach (var img in GetComponentsInChildren<Image>(true))
            {
                if (img == null) continue;

                var rt = img.rectTransform;
                if (rt == null) continue;

                // 只处理"大底图"：面积占根节点 60% 以上
                float area = rt.rect.width * rt.rect.height;
                if (area < rootArea * 0.6f) continue;

                // 图标/招式图不动（它们是有内容的 sprite）
                if (img.sprite != null && img.preserveAspect) continue;

                if (img.color.a < 0.99f) img.color = want;
            }
        }

        private bool _backdropChecked;

        private void Update()
        {
            if (!gameObject.activeInHierarchy) return;

            // 【Q18 复修 2026-12-05】出招表背景太透，战斗画面透上来
            // ------------------------------------------------------------
            // 现象：主人反馈"每次打开字体会变化颜色"。
            //   实测根因之一：面板底图 alpha 只有 0.392，战斗场景（尤其训练场的
            //   浅蓝天空）会从背后透上来；文字压在动来动去的画面上，
            //   观感就是"字的颜色一直在变"——而它本身并没有任何运行时代码在改色。
            // 修法：把底图压到接近不透明的深色，文字底色稳定后就不再"闪"。
            EnsureOpaqueBackdrop();

            // 出招表在"战斗暂停"和"角色选择"两处共用（同一个共享组件）：
            // 只要它打开，方向键就归它切换 Tab；唯独"战斗中(未暂停)"不接管。
            if (GameManager.Instance != null &&
                GameManager.Instance.CurrentGameState == GameState.Battle)
                return;

            // 根据"最近使用的设备"切换玩家切换按键的提示文案（Q/E ↔ LB/RB）
            UpdateHintDevice();

            // 切换玩家（仅战斗暂停的出招表允许）：键盘 Q/E、手柄 LB/RB
            if (_allowPlayerSwitch)
            {
                bool prevP = MenuInput.Down(KeyCode.Q, Key.Q) || MenuInput.GamepadLeftShoulderPressed();
                bool nextP = MenuInput.Down(KeyCode.E, Key.E) || MenuInput.GamepadRightShoulderPressed();
                if (prevP || nextP) SwitchPlayer(prevP ? -1 : 1);
            }

            int dir = 0;

            // 【Q15】统一用 MenuInput 的方向判定，与手柄十字键语义一一对应。
            // 【U27 2026-12-05 语义拆分（对齐街霸6）】
            //   · ↑↓ = 在**当前分类内**上下选招式（右侧详情随之刷新）
            //   · ←→ = 切换**分类**（轻击/强击/蓄力/空中/必杀/抓投）
            //   旧实现把四个方向都当"切分类"，导致"想看下一条招式"变成"跳到下一个分类"。
            bool up = MenuInput.UpPressed();
            bool down = MenuInput.DownPressed();
            bool left = MenuInput.LeftPressed();
            bool right = MenuInput.RightPressed();

            if (up || down)
            {
                int step = up ? -1 : 1;
                SelectEntry(_entryIndex + step);
                return;
            }

            if (left) dir = -1;
            else if (right) dir = 1;

            // 手柄：摇杆优先，其次十字键；边沿 + 每柄独立重复延迟（防一帧跳多格 / 互锁）
            // 【Q12 修复 2026-12-02】把"面键/肩键"与"方向输入"显式分开：
            //   个别手柄驱动在按面键时会把 leftStick 的合成值抬起来，
            //   导致按键被误判成方向输入、反复 CycleTab。
            //   这里只在"本帧有面键按下"时**忽略摇杆**，十字键仍然照常生效
            //   （十字键是明确的离散方向输入，不会被面键串扰）。
            if (dir == 0 && !MenuInput.GamepadAnyFaceOrShoulderPressed())
            {
                Vector2 nav = MenuInput.GamepadNavRepeat(tabRepeatDelay, "movelist");

                // 【U27】纵向 = 选招式，横向 = 切分类
                if (Mathf.Abs(nav.y) > 0.5f)
                {
                    SelectEntry(_entryIndex + (nav.y < 0f ? 1 : -1));
                    return;
                }
                if (nav.x > 0.5f) dir = 1;
                else if (nav.x < -0.5f) dir = -1;
            }

            if (dir != 0)
            {
                CycleTab(dir);
            }
        }

        public void Show(FighterData data)
        {
            gameObject.SetActive(true);
            _allowPlayerSwitch = false;
            Populate(data, -1);
        }

        public void ShowFor(FighterData fd)
        {
            gameObject.SetActive(true);
            _allowPlayerSwitch = false;
            Populate(fd, -1);
        }

        public void ShowFor(FighterData fd, int playerId)
        {
            gameObject.SetActive(true);
            _allowPlayerSwitch = false;
            Populate(fd, playerId);
        }

        // 战斗暂停用：允许在出招表内用 Q/E（手柄 LB/RB）切换查看 P1/P2 的出招表
        public void ShowFor(FighterData fd, int playerId, bool allowPlayerSwitch)
        {
            gameObject.SetActive(true);
            _allowPlayerSwitch = allowPlayerSwitch;
            _playerBarDirty = true;     // 每次打开重建，以反映当前参战玩家
            Populate(fd, playerId);
        }

        public void ShowCurrent()
        {
            if (GameManager.Instance == null) return;
            var gs = GameManager.Instance.gameSettings;
            if (gs == null) return;

            FighterData fd = gs.GetSelection(0);
            if (fd == null && GameManager.Instance.ActivePlayers.Count > 0)
                fd = GameManager.Instance.ActivePlayers[0].fighterData;

            Show(fd);
        }

        public void Populate(FighterData fd)
        {
            Populate(fd, -1);
        }

        public void Populate(FighterData fd, int playerId)
        {
            _currentPlayerId = playerId;
            UpdatePlayerBar();

            if (fd == null)
            {
                if (titleText) titleText.text = "";
                if (playerText) playerText.text = "";
                ShowEmpty();
                return;
            }

            if (titleText) titleText.text = fd.fighterName;
            if (playerText != null)
            {
                // 只显示 P1 / P2 这类简洁标识（"玩家 1（P1）"太冗余）
                if (playerId >= 0 && playerId <= 3)
                    playerText.text = "P" + (playerId + 1);
                else
                    playerText.text = "";
            }

            _allEntries = fd.GetMoveEntries();
            if (_allEntries == null || _allEntries.Count == 0)
            {
                ShowEmpty();
                return;
            }
            SwitchTab(_currentTab);
        }

        public void SwitchTab(MoveCategory cat)
        {
            _currentTab = cat;
            ClearContent();
            _entriesInTab.Clear();
            _entryIndex = 0;

            if (_allEntries == null)
            {
                ApplyTabTint(cat);
                return;
            }

            // ============================================================
            // 【U27 2026-12-05】出招表按街霸6 重做
            // ------------------------------------------------------------
            // 【旧实现】Instantiate(itemPrefab) → MoveListItem.Setup(e)
            //   问题：① 指令是一串中文（"←/→ + J（长按）"）直接写进 TMP →
            //            中文字形缺失 → 方框（主人说的"乱码"）；
            //         ② 每行只有"名称 + 指令 + 帧数"三行文字，没有任何图形，
            //            与专业格斗游戏出招表差距很大；
            //         ③ 没有"右侧招式效果预览"。
            // 【新实现】
            //   · 左侧列表：MoveListCard（指令用**图标序列**绘制 + 名称 + 帧数）
            //   · 右侧详情：MoveDetailPreview（大图 + 名称 + 帧数三角条 + 描述）
            //   · ↑↓ 改条目、←→ 切分类；选中项实时刷新右侧
            // 【兼容】itemPrefab 为空时不再报错，直接走新卡片（旧场景无需重配）
            // ============================================================
            foreach (var e in _allEntries)
            {
                if (e.category != cat) continue;
                _entriesInTab.Add(e);
            }

            if (_entriesInTab.Count == 0)
            {
                ShowEmpty();
                ApplyTabTint(cat);
                return;
            }

            EnsureContentScrollable();

            for (int i = 0; i < _entriesInTab.Count; i++)
            {
                int captured = i;
                var card = MoveListCard.Create(contentRoot, _entriesInTab[i], () => SelectEntry(captured));
                card.SetSelected(i == 0);
            }

            SelectEntry(0);

            if (scrollRect != null)
                scrollRect.verticalNormalizedPosition = 1f;

            ApplyTabTint(cat);
        }

        // 【U27】当前分类下的条目（顺序与左侧列表一致）
        private readonly List<FighterData.MoveListEntry> _entriesInTab = new();
        private int _entryIndex;
        private readonly List<MoveListCard> _cards = new();
        private MoveDetailPreview _detail;

        // 【做什么】选中第 index 条 → 左侧高亮 + 右侧详情刷新
        public void SelectEntry(int index)
        {
            if (_entriesInTab.Count == 0) return;

            _entryIndex = Mathf.Clamp(index, 0, _entriesInTab.Count - 1);

            // 左侧高亮
            var cards = contentRoot != null ? contentRoot.GetComponentsInChildren<MoveListCard>(true) : null;
            if (cards != null)
                for (int i = 0; i < cards.Length; i++)
                    if (cards[i] != null) cards[i].SetSelected(i == _entryIndex);

            // 右侧详情
            EnsureDetailPanel();
            if (_detail != null) _detail.Show(_entriesInTab[_entryIndex]);

            // 滚动跟随
            if (scrollRect != null && _entriesInTab.Count > 1)
                scrollRect.verticalNormalizedPosition =
                    1f - Mathf.Clamp01(_entryIndex / (float)(_entriesInTab.Count - 1));
        }

        // 【做什么】确保内容区是可滚动的 VerticalLayoutGroup（旧场景的 Prefab 可能不是）
        private void EnsureContentScrollable()
        {
            if (contentRoot == null) return;

            // 【U27 2026-12-05 布局关键】右侧要留出详情面板的空间：
            //   旧内容区是**全屏宽**（实测 1920），卡片会被拉得横跨整屏，
            //   右侧详情面板直接盖在卡片上（截图确认）。
            //   这里把内容区（含其 Viewport）收到左侧 58%，详情占右侧 38%。
            var vp = contentRoot.parent as RectTransform;   // Viewport
            if (vp != null)
            {
                vp.anchorMin = new Vector2(0f, 0f);
                vp.anchorMax = new Vector2(0.58f, 1f);
                vp.offsetMin = new Vector2(12f, 12f);
                vp.offsetMax = new Vector2(-8f, -8f);
            }

            // 【U27 追加】卡片宽度限制在 ~1080（约 0.56 屏宽）。
            //   实测卡片被拉到 1912 宽（几乎横跨整屏），一条招式占满一行，
            //   视觉上"太宽太空"。用 ContentSizeFitter 的 Unconstrained 宽度 + 
            //   LayoutGroup 的 childForceExpandWidth=false，再给卡片固定 preferredWidth。
            var vlg = contentRoot.GetComponent<VerticalLayoutGroup>();
            if (vlg == null)
            {
                vlg = contentRoot.gameObject.AddComponent<VerticalLayoutGroup>();
            }
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(4, 4, 4, 4);
            vlg.childControlHeight = false;
            vlg.childControlWidth = false;    // 不强制撑满 → 卡片用自己的宽度
            vlg.childForceExpandHeight = false;
            vlg.childForceExpandWidth = false;
            vlg.childAlignment = TextAnchor.UpperLeft;   // 【U27】卡片贴左上，不再居中偏右

            var fitter = contentRoot.GetComponent<ContentSizeFitter>();
            if (fitter == null)
            {
                fitter = contentRoot.gameObject.AddComponent<ContentSizeFitter>();
            }
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        }

        // 【做什么】右侧详情面板（懒创建一次）
        private void EnsureDetailPanel()
        {
            if (_detail != null) return;

            // 详情挂在根节点下，占右侧 38% 宽度（与左侧 58% 之间留 4% 间隙）
            var host = new GameObject("MoveDetail", typeof(RectTransform), typeof(Image));
            host.transform.SetParent(transform, false);

            var rt = host.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.60f, 0f);
            rt.anchorMax = new Vector2(0.99f, 1f);
            rt.offsetMin = new Vector2(0f, 14f);
            rt.offsetMax = new Vector2(0f, -14f);

            var bg = host.GetComponent<Image>();
            bg.color = new Color(0.05f, 0.048f, 0.045f, 0.98f);
            bg.raycastTarget = false;

            _detail = host.AddComponent<MoveDetailPreview>();
        }

        public void Close() => gameObject.SetActive(false);

        // 方向键循环切换：dir = -1 上一个 / +1 下一个
        private void CycleTab(int dir)
        {
            int i = System.Array.IndexOf(TabOrder, _currentTab);
            if (i < 0) i = 0;
            i = (i + dir + TabOrder.Length) % TabOrder.Length;
            SwitchTab(TabOrder[i]);
        }

        // 在出招表内切换玩家：dir = -1 上一个 / +1 下一个（只在已分配角色的玩家间循环）
        private void SwitchPlayer(int dir)
        {
            if (GameManager.Instance == null || GameManager.Instance.gameSettings == null) return;
            var gs = GameManager.Instance.gameSettings;

            var players = new List<int>();
            for (int p = 0; p < 4; p++)
            {
                if (gs.GetSelection(p) != null) players.Add(p);
            }
            if (players.Count == 0) return;

            int cur = players.IndexOf(_currentPlayerId);
            int next = cur < 0 ? 0 : (cur + dir + players.Count) % players.Count;
            int pid = players[next];

            Populate(gs.GetSelection(pid), pid);
        }

        // ===== 玩家 Tab 栏（战斗暂停时显示：Q [P1][P2] E） =====

        // 显示/隐藏玩家 Tab 栏；需要时重建（玩家集合变化）
        private void UpdatePlayerBar()
        {
            if (playerTabBar == null) return;

            if (!_allowPlayerSwitch)
            {
                playerTabBar.gameObject.SetActive(false);
                if (playerText != null) playerText.gameObject.SetActive(true);   // 非战斗：用文本标签
                return;
            }

            playerTabBar.gameObject.SetActive(true);
            // 有玩家 Tab 栏时，右上角的 "P1/P2" 文本就冗余了 → 隐藏
            if (playerText != null) playerText.gameObject.SetActive(false);

            if (_playerBarDirty)
            {
                BuildPlayerTabs();
                _playerBarDirty = false;
            }
            else
            {
                ApplyPlayerTabTint();
            }
        }

        // 运行时生成：左提示 Q + 各参战玩家的 Tab 按钮 + 右提示 E
        // 视觉上直接复用分类 Tab 按钮（Tab_Jab）作为模板，保证风格一致。
        private void BuildPlayerTabs()
        {
            if (playerTabBar == null || tabJab == null) return;

            // 清空旧内容（Destroy 为延迟销毁，列表先清干净即可）
            for (int i = playerTabBar.childCount - 1; i >= 0; i--)
                Destroy(playerTabBar.GetChild(i).gameObject);
            _playerTabs.Clear();
            _playerTabIds.Clear();
            _hintPrev = null;
            _hintNext = null;

            var labelTpl = tabJab.GetComponentInChildren<TextMeshProUGUI>(true);
            if (labelTpl == null) return;

            _hintPrev = CreateHint(labelTpl);

            if (GameManager.Instance != null && GameManager.Instance.gameSettings != null)
            {
                var gs = GameManager.Instance.gameSettings;
                for (int p = 0; p < 4; p++)
                {
                    if (gs.GetSelection(p) == null) continue;   // 只显示已参战的玩家

                    var go = Instantiate(tabJab.gameObject, playerTabBar);
                    go.name = "PlayerTab_P" + (p + 1);

                    var rt = go.GetComponent<RectTransform>();
                    if (rt != null) SetCenteredSize(rt, playerTabSize);

                    var label = go.GetComponentInChildren<TextMeshProUGUI>(true);
                    if (label != null) label.text = "P" + (p + 1);

                    var btn = go.GetComponent<Button>();
                    if (btn != null)
                    {
                        btn.onClick.RemoveAllListeners();     // 去掉克隆自模板的点击行为
                        int captured = p;
                        btn.onClick.AddListener(() => SelectPlayer(captured));

                        // 关掉 UGUI 自动导航，避免 EventSystem 自动选中造成"第二个高亮"
                        var nav = btn.navigation;
                        nav.mode = Navigation.Mode.None;
                        btn.navigation = nav;
                    }

                    _playerTabs.Add(btn);
                    _playerTabIds.Add(p);
                }
            }

            _hintNext = CreateHint(labelTpl);
            RefreshHintTexts();
            ApplyPlayerTabTint();
        }

        // 复制一个 Tab 文本作为按键提示（文案由 RefreshHintTexts 按设备填充）
        private TextMeshProUGUI CreateHint(TextMeshProUGUI labelTpl)
        {
            var go = Instantiate(labelTpl.gameObject, playerTabBar);
            go.name = "PlayerHint";

            var rt = go.GetComponent<RectTransform>();
            if (rt != null) SetCenteredSize(rt, playerHintSize);

            var t = go.GetComponent<TextMeshProUGUI>();
            if (t != null) t.color = playerHintColor;
            return t;
        }

        // 按"最近使用的设备"刷新两侧提示文案：键盘 Q/E ↔ 手柄 LB/RB
        private void RefreshHintTexts()
        {
            if (_hintPrev != null) _hintPrev.text = _useGamepadHints ? hintPadPrev : hintKeyPrev;
            if (_hintNext != null) _hintNext.text = _useGamepadHints ? hintPadNext : hintKeyNext;
        }

        // 检测最近一次输入来自键盘还是手柄，变化时切换提示文案
        // ============================================================
        // 【Q18 修复 2026-12-05】出招表文字颜色"白↔黑"来回闪
        // ------------------------------------------------------------
        // 根因：旧实现用 `Input.anyKeyDown` 判定"键盘有活动"。
        //   本工程已切到 **Input System Package (New)**，旧 Input Manager 被关闭，
        //   `Input.anyKeyDown` 在这种配置下**几乎每帧都返回 true**（它读不到真实按键，
        //   但仍会回 true/或常驻一次按下状态）。于是：
        //     gamepadActive=false → 判成键盘 → 切键盘文案
        //     下一帧 gamepadActive 仍 false，但 anyKeyDown 又 true → 再次刷新
        //   两条分支每帧互相打架，提示文本（以及被它带动的颜色刷新）就在两套值间闪。
        //
        // 修法：
        //   ① **不再用 Input.anyKeyDown**，改用新输入系统的 Keyboard.current.anyKey；
        //   ② 加"设备切换迟滞"：只有连续若干帧稳定才算换设备，避免一帧抖动就切换；
        //   ③ 文案/颜色只在**真的变化时**写，杜绝每帧重算（闪烁的视觉来源）。
        // ============================================================
        private int _kbStableFrames, _padStableFrames;
        private const int DeviceStableFrames = 3;

        private void UpdateHintDevice()
        {
            bool padThisFrame = MenuInput.GamepadAnyActivity();
            var kb = UnityEngine.InputSystem.Keyboard.current;
            bool kbThisFrame = kb != null && kb.anyKey.wasPressedThisFrame;

            // 迟滞计数：连续 N 帧同向才切换设备
            if (padThisFrame) { _padStableFrames++; _kbStableFrames = 0; }
            else if (kbThisFrame) { _kbStableFrames++; _padStableFrames = 0; }
            else return;   // 本帧无任何输入 → 不改变设备判定（关键：静止时不刷新）

            bool wantGamepad = _useGamepadHints;
            if (_padStableFrames >= DeviceStableFrames) wantGamepad = true;
            else if (_kbStableFrames >= DeviceStableFrames) wantGamepad = false;

            if (wantGamepad == _useGamepadHints) return;   // 设备没变，不刷新

            _useGamepadHints = wantGamepad;
            RefreshHintTexts();
        }

        // 让子物体以中心锚点固定尺寸，交由 LayoutGroup 排版
        private static void SetCenteredSize(RectTransform rt, Vector2 size)
        {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
        }

        // 点击某个玩家 Tab → 切到该玩家的出招表
        private void SelectPlayer(int playerId)
        {
            if (GameManager.Instance == null || GameManager.Instance.gameSettings == null) return;
            var fd = GameManager.Instance.gameSettings.GetSelection(playerId);
            if (fd == null) return;
            Populate(fd, playerId);
        }

        // 高亮当前玩家 Tab（与分类 Tab 用同一套颜色）
        private void ApplyPlayerTabTint()
        {
            for (int i = 0; i < _playerTabs.Count; i++)
            {
                var btn = _playerTabs[i];
                if (btn == null) continue;

                bool on = _playerTabIds[i] == _currentPlayerId;
                var cb = btn.colors;
                cb.normalColor      = on ? activeTabColor : inactiveTabColor;
                cb.selectedColor    = on ? activeTabColor : inactiveTabColor;
                cb.highlightedColor = on ? activeTabColor : inactiveTabColor;
                btn.colors = cb;
            }
        }

        private Button GetTabButton(MoveCategory c)
        {
            switch (c)
            {
                case MoveCategory.Jab:     return tabJab;
                case MoveCategory.Tilt:    return tabTilt;
                case MoveCategory.Smash:   return tabSmash;
                case MoveCategory.Aerial:  return tabAerial;
                case MoveCategory.Special: return tabSpecial;
                case MoveCategory.Grab:    return tabGrab;
            }
            return null;
        }

        // 高亮当前 Tab
        // ============================================================
        // 【Q18 修复 2026-12-05】当前 Tab 没有任何高亮
        // ------------------------------------------------------------
        // 根因：旧实现只改 `Button.colors.normalColor / selectedColor`（ColorTint）。
        //   但 ColorTint 是"乘到 targetGraphic 的 base color 上"的，
        //   而本工程的 Tab 按钮底图 base color 往往接近白色且带自己的 alpha，
        //   乘出来的差异肉眼几乎看不出；更关键的是——**文字色完全没被改**，
        //   玩家看到的是"六行一模一样的文字"，自然判断不出当前在哪一页。
        //
        // 修法：三处一起改，保证"一眼可辨"：
        //   ① 底图 Image 直接设色（不经 ColorTint 相乘）；
        //   ② 文字直接设色（选中=高亮色，未选=常规色）；
        //   ③ 选中项额外加粗，弱化色差的显示器也能分辨。
        // ============================================================
        private void ApplyTabTint(MoveCategory active)
        {
            foreach (var cat in TabOrder)
            {
                var btn = GetTabButton(cat);
                if (btn == null) continue;

                bool on = (cat == active);
                Color want = on ? activeTabColor : inactiveTabColor;

                // ① 底图：直接设色，绕开 ColorTint 的相乘语义
                var img = btn.targetGraphic as UnityEngine.UI.Image;
                if (img == null) img = btn.GetComponent<UnityEngine.UI.Image>();
                if (img != null && img.color != want) img.color = want;

                // ② ColorTint 同步（供 hover/pressed 状态使用）
                var cb = btn.colors;
                cb.normalColor = want;
                cb.selectedColor = want;
                cb.highlightedColor = on ? want : Color.Lerp(want, Color.white, 0.15f);
                cb.pressedColor = want;
                btn.colors = cb;

                // ③ 文字：选中 = 高亮文字色 + 加粗；未选 = 常规
                var label = btn.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null)
                {
                    var wantText = on ? activeTabTextColor : inactiveTabTextColor;
                    if (label.color != wantText) label.color = wantText;

                    var wantStyle = on ? FontStyles.Bold : FontStyles.Normal;
                    if (label.fontStyle != wantStyle) label.fontStyle = wantStyle;
                }

                // ④ 底部强调线：**一次性建好、之后只切显隐**
                //   【Q18 复修 2026-12-05】旧实现是"选中时才 new 一个、未选中时 SetActive(false)"。
                //   这造成两个问题：
                //     · 每次切 Tab 都可能新建对象（切换频繁时不断产生垃圾）；
                //     · 被 SetActive(false) 的旧线条仍挂在按钮下，下次选中时
                //       `Find("ActiveBar")` 找到它、但它是 inactive 且不会再被打开,
                //       于是"有时有下划线、有时没有"，看上去就是**颜色/高亮在闪**。
                //   现在：EnsureActiveBar 只建一次并保持 active，仅改 Image.enabled。
                EnsureActiveBar(btn);
                var bar = btn.transform.Find("ActiveBar");
                if (bar != null)
                {
                    var barImg = bar.GetComponent<UnityEngine.UI.Image>();
                    if (barImg != null)
                    {
                        if (barImg.color != activeTabColor) barImg.color = activeTabColor;
                        if (barImg.enabled != on) barImg.enabled = on;
                    }
                }
            }
        }

        /// <summary>【Q18】确保按钮下有一条强调线（幂等，只创建一次）。</summary>
        private static void EnsureActiveBar(Button btn)
        {
            if (btn == null) return;
            if (btn.transform.Find("ActiveBar") != null) return;

            var go = new GameObject("ActiveBar", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(btn.transform, false);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 2f);
            rt.sizeDelta = new Vector2(-12f, 4f);

            var bar = go.GetComponent<UnityEngine.UI.Image>();
            bar.raycastTarget = false;
            bar.enabled = false;   // 默认隐藏，由 ApplyTabTint 打开
        }

        private void ClearContent()
        {
            if (contentRoot == null) return;
            foreach (Transform child in contentRoot)
                Destroy(child.gameObject);
            if (emptyHint) emptyHint.SetActive(false);
        }

        private void ShowEmpty()
        {
            ClearContent();
            if (emptyHint) emptyHint.SetActive(true);
        }
    }
}
