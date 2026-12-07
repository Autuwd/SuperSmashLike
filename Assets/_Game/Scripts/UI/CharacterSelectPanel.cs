using SuperSmashLike.Core;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SuperSmashLike.UI
{
    public class CharacterSelectPanel : MonoBehaviour
    {
        [Header("Grid")]
        [SerializeField] private Transform rosterRoot;
        [SerializeField] private GameObject cardPrefab;
        [SerializeField] private Button startButton;
        [SerializeField] private int gridCols = 3;

        [Header("Player Previews")]
        [SerializeField] private GameObject previewP1;
        [SerializeField] private GameObject previewP2;
        [SerializeField] private GameObject previewP3;
        [SerializeField] private GameObject previewP4;

        [SerializeField] private TextMeshProUGUI nameP1;
        [SerializeField] private TextMeshProUGUI nameP2;
        [SerializeField] private TextMeshProUGUI nameP3;
        [SerializeField] private TextMeshProUGUI nameP4;

        [SerializeField] private TextMeshProUGUI statusP1;
        [SerializeField] private TextMeshProUGUI statusP2;
        [SerializeField] private TextMeshProUGUI statusP3;
        [SerializeField] private TextMeshProUGUI statusP4;

        [SerializeField] private TextMeshProUGUI featureP1;
        [SerializeField] private TextMeshProUGUI featureP2;
        [SerializeField] private TextMeshProUGUI featureP3;
        [SerializeField] private TextMeshProUGUI featureP4;

        [Header("Move List")]
        [SerializeField] private MoveListUI moveListUI;

        private readonly int[] _highlightIndex = new int[4] { 0, 0, 0, 0 };
        private readonly bool[] _confirmed = new bool[4] { false, false, false, false };
        private readonly bool[] _active = new bool[4] { false, false, false, false };
        private readonly bool[] _isCpu = new bool[4] { false, false, false, false };

        // 【问题②修复 2026-10-17】本局 CPU 总数（CPU 标签编号用：1 个="CPU"，多个="CPU1/CPU2"）
        private int _cpuTotal;

        // 手柄归属槽位：单人=0(P1)，多人=1(P2)
        private int _gamepadPid = 1;

        // 【Q01/Q05 修复 2026-12-02】每个手柄 → 一个玩家槽位。
        //   旧实现只认 Gamepad.current 一个手柄，且固定归第 2 个人类，
        //   于是 4 人局里第 3/4 个人类被当成"自动槽"直接随机确认（P3/P4 动不了），
        //   两个手柄又都指向同一个玩家（一柄控两人）。
        //   现在按"选手柄的玩家顺序"逐个配对 Gamepad.all[i]。
        private readonly List<Gamepad> _pads = new List<Gamepad>();
        private readonly Dictionary<int, int> _padPidOfSlot = new Dictionary<int, int>(); // pid → 手柄序号
        private readonly Dictionary<int, int> _slotOfPad = new Dictionary<int, int>();    // 手柄序号 → pid（反向直查）
        private readonly Dictionary<int, float> _padNextMove = new Dictionary<int, float>();

        // 本局人类玩家数：单人时方向键+J/K 也要能操作 P1（与手柄一致）
        private int _humanCount = 1;

        private readonly List<GameObject> _cards = new List<GameObject>();
        private readonly List<FighterData> _fighterList = new List<FighterData>();

        // 【Q05 修复】旧版全局一个 _gpNextMoveTime，多个手柄共用会互相锁住；
        //   现改为按手柄序号分别计时（见 _padNextMove）。
        private const float GPRepeatDelay = MenuInput.NavInitialDelay;

        private int _moveListOwnerPid = -1; // 当前打开出招表的玩家，-1=未打开（用于再按一次关闭）

        private Graphic _startBlinkGraphic;   // "开始游戏"按钮闪烁提示用的图形（懒加载）

        // ============================================================
        // 【M17】皮肤 / 配色 / 3D 模型展示
        // ------------------------------------------------------------
        // 交互约定（主人指定）：
        //   · 未确认时：Q / E 切皮肤（P2 用 小键盘7 / 小键盘8，避免与 P1 抢主键盘）
        //              手柄：LB / RB（与全局"页签切换"同一套语义）
        //   · 已确认后：← / → 切配色（手柄：左摇杆/十字键左右）
        //              再按确认 = 锁定；按取消 = 退回选人（保留已选配色）
        //   · 模型底部显示「皮肤名    配色N」
        // ============================================================
        private readonly int[] _skinIndex    = new int[4];
        private readonly int[] _paletteIndex = new int[4];

        [Header("3D Preview（M17）")]
        [Tooltip("四个模型展示区的父节点（留空则运行时自动在对应预览框右侧创建）")]
        [SerializeField] private Transform preview3DRootP1;
        [SerializeField] private Transform preview3DRootP2;
        [SerializeField] private Transform preview3DRootP3;
        [SerializeField] private Transform preview3DRootP4;

        [Tooltip("模型展示区相对信息框的偏移（自动创建模式用）")]
        // 【M17·v6】preview3DOffset 已停用（旧版给挂在信息框旁边的方案做手工微调，
        //   在固定机位下只会把模型推偏）。preview3DSize 与预览 RT(256x384) 同宽高比，
        //   避免 RawImage 横向拉伸。
        [SerializeField] private Vector2 preview3DOffset = Vector2.zero;
        [SerializeField] private Vector2 preview3DSize   = new Vector2(200f, 300f);

        private FighterPreviewStage _previewStage;
        private const float GPAppearanceDelay = 0.22f;

        // 【Q14 2026-12-03】皮肤/配色切换的冷却必须**按手柄**分开。
        //   旧实现是单个全局 _gpAppearanceNext：一柄手柄按住 LB 会把另一柄的切皮肤也锁住
        //   （与 _padNextMove 早期踩过的"全局冷却互锁"是同一类问题）。
        private readonly Dictionary<int, float> _padAppearanceNext = new Dictionary<int, float>();

        [Header("Start Button Blink")]
        [Tooltip("全部确认后'开始游戏'按钮的闪烁颜色（与菜单高亮同款黄色）")]
        [SerializeField] private Color startBlinkColor = new Color(1f, 0.85f, 0.2f, 1f);

        #region Lifecycle

        private void OnEnable()
        {
            BuildRoster();
            ResetAllPlayers();
            EnsurePreviewStage();       // 【M17】建 3D 展示台（选人页一离开就随本物体销毁）
            RefreshAllVisuals();
            UpdatePlayerPreviews();
            UpdateStartButton();

            if (startButton != null)
                startButton.onClick.AddListener(StartMatch);
        }

        private void OnDisable()
        {
            if (startButton != null)
                startButton.onClick.RemoveListener(StartMatch);

            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i])
                    Destroy(_cards[i]);
            }
            _cards.Clear();
            _fighterList.Clear();

            // 【M17】预览台也一并销毁：它内部持有 4 台相机 + RenderTexture + 模型实例，
            //   留在场景里既泄漏显存，又会在战斗/结算画面上留下"幽灵模型"
            //   （实测漏出过「魔神 配色1」「赤魔 配色1」两个标签 + 模型）。
            if (_previewStage != null)
            {
                Destroy(_previewStage.gameObject);
                _previewStage = null;
            }
            // 兜底：清掉可能残留的展示根（自动创建的那几个）
            foreach (var name in new[] { "Preview3DRoot_P1", "Preview3DRoot_P2", "Preview3DRoot_P3", "Preview3DRoot_P4" })
            {
                var t = transform.Find(name);
                if (t != null) Destroy(t.gameObject);
            }
        }

        private void Update()
        {
            // 【同帧输入隔离】状态切换（如选图 K 返回选人）后，本面板可能在同一帧被启用；
            // 若继续读取同一个 KeyDown，会立刻再退一级（选人 → 标题）。这里统一跳过该帧。
            if (GameManager.Instance != null && GameManager.Instance.StateChangedThisFrame)
                return;

            // ============================================================
            // 【Q12 根治 2026-12-05】出招表打开时的"最高优先级关闭闸门"
            // ------------------------------------------------------------
            // 【上一版为什么没修好】
            //   旧闸门把 `MenuInput.Down(KeyCode.Space)` 也列为"关闭"，而空格同时是
            //   **P1 的开表键**（moves = KeyCode.Space）。于是同一次物理按键会：
            //     闸门判 Space → CloseMoveList()（关）
            //     ↓ 同一帧/下一帧继续走 → HandlePlayerInput 判 moves(Space) → ShowMoveListFor（又开）
            //   体感就是"闪着开、关不掉"。Steam 把 ABXY 全部映射成空格时，
            //   这个循环会被**任何面键**反复触发 —— 正是清单 Q23 记录的真机现象。
            //
            // 【本版做法】把「关闭」与「开关」彻底拆成两件事：
            //   · 关闭：只认明确的退出键（B / Y / LB / K / 小键盘2 / Esc）；
            //   · 开关：只认**开表键本身**（键盘 Space / 小键盘0 / 手柄 X）；
            //     并且开关走同一个入口 ShowMoveListFor 的 toggle，不再分两条路径。
            //   这样空格只有"一次按键 = 一次 toggle"，不会再出现关掉又立刻重开。
            // ============================================================
            if (IsMoveListOpen)
            {
                // ---- ① 明确的退出键（不含开表键，避免与 toggle 争抢）----
                bool anyCancel =
                    MenuInput.Down(KeyCode.K, Key.K) ||                // P1 取消
                    MenuInput.Down(KeyCode.Keypad2, Key.Numpad2) ||    // P2 取消
                    MenuInput.Down(KeyCode.Escape, Key.Escape) ||      // 统一返回
                    MenuInput.GamepadButtonEastPressed() ||            // 手柄 B
                    MenuInput.GamepadButtonNorthPressed() ||           // 手柄 Y
                    MenuInput.GamepadLeftShoulderPressed();            // 手柄 LB

                if (anyCancel)
                {
                    CloseMoveList();
                    return;   // 吞掉本帧，绝不让它再落到下面的开关分支
                }

                // ---- ② 开表键再按一次 = toggle 关闭 ----
                //   【为什么放在闸门里】否则同一帧会先关再被 HandlePlayerInput 重开。
                //   【谁的键】只有"当前开表的人"的开表键才生效，避免 P2 的空格误关 P1 的表。
                bool anyToggle = MenuInput.GamepadButtonWestPressed();  // 手柄 X（任何一柄都能关，符合直觉）
                if (_moveListOwnerPid >= 0 && _moveListOwnerPid < 4)
                {
                    bool ownerIsFirst = HumanRank(_moveListOwnerPid) == 0;
                    anyToggle |= ownerIsFirst
                        ? MenuInput.Down(KeyCode.Space, Key.Space)
                        : MenuInput.Down(KeyCode.Keypad0, Key.Numpad0);
                }

                if (anyToggle)
                {
                    CloseMoveList();
                    return;
                }

                return;   // 出招表开着时，本面板不做任何其它事（方向交给 MoveListUI 切 Tab）
            }

            // 【统一返回】Esc 始终回标题；K/小键盘2/B 由各输入分支处理，
            // 避免"已确认的 P1 想按 K 取消自己"却被全局返回先吞掉。
            if (MenuInput.Down(KeyCode.Escape))
            {
                if (GameManager.Instance != null)
                    GameManager.Instance.SwitchState(GameState.Title);
                return;
            }

            // 按键与战斗键一一对应（见 Controls.inputactions）
            // 【M18·缺口1】按"人类序号"派发输入，而不是固定 pid 0/1 ——
            //   空位夹在中间时（如 [空位, 玩家, 空位, 玩家]），第 1 个人类可能在 pid 1。
            // 【Q01 修复 2026-12-02】不再限制"只有前 2 个人类可操作"：
            //   键盘区只有两套、但**手柄可以一人一个**，所以第 3/4 个人类（选手柄时）
            //   也必须能操作。谁能操作改由 IsOperableSlot 统一判定。
            for (int r = 0; r < _humanCount; r++)
                HandlePlayerInput(r);
            HandleGamepadInput();  // 每个手柄驱动它认领的那个槽位（见 RebuildGamepadAssignments）

            UpdateStartButton();
        }

        #endregion

        #region Roster

        private void BuildRoster()
        {
            if (GameManager.Instance == null || GameManager.Instance.gameSettings == null)
                return;

            GameSettings g = GameManager.Instance.gameSettings;
            var fighters = g.GetSelectableFighters();

            _fighterList.Clear();
            if (fighters != null)
            {
                foreach (var f in fighters)
                    _fighterList.Add(f);
            }

            // 清理旧卡牌
            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i]) Destroy(_cards[i]);
            }
            _cards.Clear();

            for (int i = 0; i < _fighterList.Count; i++)
            {
                FighterData fd = _fighterList[i];
                GameObject card = Instantiate(cardPrefab, rosterRoot);
                _cards.Add(card);

                int idx = i;
                CardView view = card.GetComponent<CardView>();
                if (view != null)
                {
                    view.SetData(fd, () =>
                    {
                        // 点击卡牌：优先分配给第一个未确认的活跃玩家
                        for (int p = 0; p < 4; p++)
                        {
                            if (_active[p] && !_confirmed[p])
                            {
                                _highlightIndex[p] = idx;
                                RefreshAllVisuals();
                                UpdatePlayerPreviews();
                                return;
                            }
                        }
                        // 如果所有活跃玩家都已确认，不处理点击
                    });
                }
            }
        }

        private void ResetAllPlayers()
        {
            for (int i = 0; i < 4; i++)
            {
                _highlightIndex[i] = 0;
                _confirmed[i] = false;
                _active[i] = false;
                _isCpu[i] = false;
            }

            // 【M18·缺口1】槽位类型改由 GameManager.slotKinds 权威给出（玩家 / CPU / 空位可任意组合，
            //   不再假设"人类占前 N 槽、CPU 紧随其后"）。空位可以夹在中间：
            //   例如 [玩家, 空位, CPU, 玩家] 是合法的 4 槽配置。
            var gm = GameManager.Instance;
            if (gm != null)
            {
                if (gm.trainingRequested)
                {
                    // 【训练流程】固定 1v1：槽0 人类 + 槽1 CPU（不沿用普通模式槽位配置）
                    for (int i = 0; i < 4; i++)
                    {
                        _active[i] = i < 2;
                        _isCpu[i] = i == 1;
                    }
                    _humanCount = 1;
                    _cpuTotal = 1;
                }
                else
                {
                    gm.SyncCountsFromSlots();
                    for (int i = 0; i < 4; i++)
                    {
                        _active[i] = gm.IsSlotOccupied(i);
                        _isCpu[i] = _active[i] && !gm.IsHumanSlot(i);
                    }
                    _humanCount = gm.playerCount;
                    _cpuTotal = gm.aiCount;
                }
            }

            // 手柄归属：按键/手柄的分配按"人类槽出现顺序"来算（不是按 pid 大小），
            //   第 1 个人类 = 键盘P1区，第 2 个人类 = 键盘P2区 + 手柄。
            RebuildGamepadAssignments();

            // 自动槽（CPU + 无输入设备的 P3/P4 人类）：随机选角 + 自动确认（结果写入 GameSettings）
            if (_fighterList.Count > 0)
            {
                GameSettings gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
                for (int i = 0; i < 4; i++)
                {
                    if (!_active[i] || !IsAutoSlot(i)) continue;

                    _highlightIndex[i] = Random.Range(0, _fighterList.Count);
                    _confirmed[i] = true;
                    if (gs != null)
                        gs.SetSelection(i, _fighterList[_highlightIndex[i]]);
                }
            }

            if (startButton != null)
                startButton.gameObject.SetActive(false);

            _moveListOwnerPid = -1;

            // 【M17】皮肤/配色：从 GameSettings 读回（同一次开局的跨页面往返不丢选择）
            var gsApp = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            for (int i = 0; i < 4; i++)
            {
                _skinIndex[i] = gsApp != null ? gsApp.GetSkin(i) : 0;
                _paletteIndex[i] = gsApp != null ? gsApp.GetPalette(i) : 0;
                ClampAppearance(i);
            }
        }

        /// <summary>把某槽的皮肤/配色索引夹到该角色的合法范围（换角色后必须调）。</summary>
        private void ClampAppearance(int pid)
        {
            var fd = CurrentFighterOf(pid);
            if (fd == null) return;
            _skinIndex[pid] = Mathf.Clamp(_skinIndex[pid], 0, fd.SkinCount - 1);
            int palCount = Mathf.Max(1, fd.PaletteCount);
            _paletteIndex[pid] = Mathf.Clamp(_paletteIndex[pid], 0, palCount - 1);
        }

        /// <summary>某槽当前指向的角色数据（未激活/越界返回 null）。</summary>
        private FighterData CurrentFighterOf(int pid)
        {
            if (pid < 0 || pid > 3) return null;
            int count = _fighterList.Count;
            if (count == 0) return null;
            return _fighterList[_highlightIndex[pid] % count];
        }

        #endregion

        #region Input

        // P1: WASD + J/K/L/Space(攻击/必杀/防御/跳跃)   P2: ↑←↓→ + 小键盘1/2/3/0
        // 【M18·缺口1】入参是"人类序号"（0 = 第 1 个玩家，1 = 第 2 个玩家），
        //   函数内部翻译成真实槽位 pid，后续所有 _active/pid 逻辑仍用 pid。
        private void HandlePlayerInput(int humanRank)
        {
            // 【Q14 2026-12-03】旧实现 `humanRank > 1` 直接 return，而 Update 是按
            //   `for (r = 0; r < _humanCount; r++)` 遍历 —— 于是第 3/4 个人类**任何输入都进不来**
            //   （他们只能靠手柄，而手柄分支当时又因为设备判定全空而失效 → 完全卡死）。
            //   键盘只有两套（P1 区 / P2 区），所以第 3 名及以后的人类这里直接跳过，
            //   交给 HandleGamepadInput 驱动，不再被这句早退挡掉。
            if (humanRank < 0 || humanRank > 1) return;

            int pid = HumanPidAt(humanRank);
            if (pid < 0) return;
            if (!IsOperableSlot(pid)) return;   // 【问题②】CPU/自动槽不接受输入

            // 单键盘判定：只有 1 个人类时，第 1 个人也吃方向键 / 小键盘
            bool isFirstHuman = humanRank == 0;

            KeyCode up, down, left, right, confirm, cancel, reroll, moves;
            if (isFirstHuman)
            {
                // P1：与战斗键对应 —— J=攻击 K=必杀 L=防御 Space=跳跃
                up = KeyCode.W;      down = KeyCode.S;
                left = KeyCode.A;    right = KeyCode.D;
                confirm = KeyCode.J; cancel = KeyCode.K;
                // 允许 1/2 也可操作
                reroll = KeyCode.L;  moves = KeyCode.Space;
            }
            else
            {
                // P2：与战斗键对应 —— 小键盘1=攻击 2=必杀 3=防御 0=跳跃
                up = KeyCode.UpArrow;    down = KeyCode.DownArrow;
                left = KeyCode.LeftArrow; right = KeyCode.RightArrow;
                confirm = KeyCode.Keypad1; cancel = KeyCode.Keypad2;
                reroll = KeyCode.Keypad3;  moves = KeyCode.Keypad0;
            }

            // 【Q12 根治 2026-12-05】出招表打开时，关表/开关都由 Update 顶部闸门唯一负责。
            //   这里必须**直接返回、不做任何动作**：上一版这里还会 `CloseMoveList()`，
            //   与闸门形成"同帧关两次"，之后又被 moves 键重开 —— 表现为面键一闪一弹。
            if (IsMoveListOpen) return;

            // 已确认：允许取消 / 出招表 / 全部确认时用确认键开始
            // 【M17】已确认后 ← / → = 切换配色（主人指定：选颜色是在确定角色后左右键切换）
            if (_confirmed[pid])
            {
                bool kbCancel2 = MenuInput.Down(cancel);
                bool kbConfirm2 = MenuInput.Down(confirm);
                // 小键盘只对第 2 个人类生效
                if (!isFirstHuman)
                {
                    kbCancel2 |= MenuInput.Down(KeyCode.Keypad2);
                    kbConfirm2 |= MenuInput.Down(KeyCode.Keypad1);
                }

                // ---- 配色切换（已确认态，左右键）----
                // 【注意】单人时第 1 个人类同时接受方向键与 A/D；多人时第 1 个走 A/D、第 2 个走方向键
                bool singleKb = isFirstHuman && _humanCount <= 1;
                bool palLeft  = MenuInput.Down(left)  || (singleKb && MenuInput.Down(KeyCode.LeftArrow));
                bool palRight = MenuInput.Down(right) || (singleKb && MenuInput.Down(KeyCode.RightArrow));
                if (palLeft || palRight)
                {
                    CyclePalette(pid, palRight ? 1 : -1);
                    return;   // 本帧只处理配色，避免同帧又被判成"取消/开始"
                }

                if (kbCancel2)
                    CancelPlayer(pid);
                else if (MenuInput.Down(moves))
                    ShowMoveListFor(pid);
                else if (kbConfirm2 && AllConfirmed())
                    StartMatch();
                return;
            }

            int count = _cards.Count;
            if (count == 0) return;

            // ============================================================
            // 【Q18 2026-12-03】选人页「一次操作走两格」的最终根因
            // ------------------------------------------------------------
            // 现象：十字键/方向键推一下，光标跳 2 格（不是逐个走）。
            // 根因：**同一个玩家的方向输入被两条互相独立的路径各消费一次**：
            //   ① 本方法（HandlePlayerInput）用 MenuInput.Down(A/D/W/S…) 直接改 _highlightIndex；
            //   ② HandleGamepadInput → HandleOneGamepad 又用 ResolveAxis 改同一个 _highlightIndex。
            //   两条路径各有各的冷却/去重，互不知情 → 一次推方向 = 两次移动。
            // 【修法】把"方向"从本方法里**彻底剥离**，只保留按键动作（确认/取消/随机/出招表/皮肤）。
            //   方向统一由 HandleOneGamepad 里那一次 ResolveAxis 负责（键盘与手柄一起传进去），
            //   这样任何设备、任何人类序号，一帧都只会移动一格。
            // ============================================================

            // ---- 【M17】皮肤切换（未确认态，Q/E）----
            // 【为什么第 2 个人类用小键盘 7/8】Q/E 在主键盘左侧，两人同按会抢同一物理键；
            //   小键盘 7/8 位于第 2 个人的操作区（他本来就用小键盘 1/2/3/0），语义与 Q/E 一致。
            {
                bool skinPrev = isFirstHuman
                    ? MenuInput.Down(KeyCode.Q)
                    : MenuInput.Down(KeyCode.Keypad7);
                bool skinNext = isFirstHuman
                    ? MenuInput.Down(KeyCode.E)
                    : MenuInput.Down(KeyCode.Keypad8);

                if (skinPrev || skinNext)
                {
                    CycleSkin(pid, skinNext ? 1 : -1);
                    return;   // 本帧只处理皮肤
                }
            }

            // 【Q18】方向已从本方法剥离（见上方注释），这里只处理"按键动作"。
            //   单人时把小键盘也并入第 1 人类的动作键（与旧手感一致）。
            bool singleKeyboard = isFirstHuman && _humanCount <= 1;

            bool kbConfirmUnconfirmed = MenuInput.Down(confirm);
            if (!isFirstHuman) kbConfirmUnconfirmed |= MenuInput.Down(KeyCode.Keypad1);
            if (singleKeyboard) kbConfirmUnconfirmed |= MenuInput.Down(KeyCode.Keypad1);

            if (kbConfirmUnconfirmed)
                ConfirmPlayer(pid);
            else if (MenuInput.Down(reroll) || (singleKeyboard && MenuInput.Down(KeyCode.Keypad3)))
                RandomizeFor(pid);
            else if (MenuInput.Down(moves) || (singleKeyboard && MenuInput.Down(KeyCode.Keypad0)))
                ShowMoveListFor(pid);
            else if (MenuInput.Down(cancel) || (!isFirstHuman && MenuInput.Down(KeyCode.Keypad2)))
                CancelOrBack(pid);   // 已确认→取消自己；未确认→返回标题
        }

        // 【做什么】逐个手柄驱动它认领的槽位（Q01/Q05 修复 2026-12-02）
        // 【旧行为】只看 Gamepad.current，且固定归第 2 个人类 → 一柄控两人、P3/P4 无法选
        // 【新行为】Gamepad.all[i] 按"选手柄的玩家顺序"一一配对，每个手柄独立处理自己的槽位
        private void HandleGamepadInput()
        {
            // 【Q14】进面板后才插上手柄 / 手柄被系统重新枚举时，OnEnable 里那份映射是空的，
            //   会导致"手柄按键无效"看起来像完全没接。这里做一次轻量自愈：
            //   已连接手柄数变了就重建映射（RebuildGamepadAssignments 本身很轻，且幂等）。
            int livePads = 0;
            foreach (var p in Gamepad.all) if (p != null && p.added) livePads++;
            if (livePads != _pads.Count) RebuildGamepadAssignments();

            if (_pads.Count == 0) goto KeyboardOnly;

            for (int i = 0; i < _pads.Count; i++)
            {
                var gp = _pads[i];
                if (gp == null || !gp.added) continue;

                int pid = PidForGamepadIndex(i);
                if (pid < 0 || !IsOperableSlot(pid)) continue;

                HandleOneGamepad(gp, i, pid);
            }
            return;

        // ============================================================
        // 【Q18 2026-12-03】纯键盘玩家的方向处理
        // ------------------------------------------------------------
        // 上一版把方向从 HandlePlayerInput 里剥离后，没有手柄的玩家会彻底走不动。
        // 这里补一条"只吃键盘"的方向通道：仍然走 ResolveAxis（一帧一个方向），
        // 只是不传手柄、用独立 channel，绝不会和手柄那条路重复移动。
        // ============================================================
        KeyboardOnly:
            HandleKeyboardOnlyDirections();
        }

        /// <summary>没有手柄认领该槽位时，键盘方向单独驱动它（一帧一格）。</summary>
        private void HandleKeyboardOnlyDirections()
        {
            for (int rank = 0; rank < _humanCount; rank++)
            {
                int pid = HumanPidAt(rank);
                if (pid < 0 || !IsOperableSlot(pid)) continue;
                if (_padPidOfSlot.ContainsKey(pid)) continue;   // 该槽位已由手柄接管
                if (_confirmed[pid]) continue;                  // 已确认态的方向 = 切配色，另行处理

                bool first = rank == 0;
                bool singleKb = first && _humanCount <= 1;

                bool kUp, kDown, kLeft, kRight;
                if (first)
                {
                    kUp    = MenuInput.Down(KeyCode.W, Key.W);
                    kDown  = MenuInput.Down(KeyCode.S, Key.S);
                    kLeft  = MenuInput.Down(KeyCode.A, Key.A);
                    kRight = MenuInput.Down(KeyCode.D, Key.D);
                }
                else
                {
                    kUp    = MenuInput.Down(KeyCode.UpArrow, Key.UpArrow);
                    kDown  = MenuInput.Down(KeyCode.DownArrow, Key.DownArrow);
                    kLeft  = MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow);
                    kRight = MenuInput.Down(KeyCode.RightArrow, Key.RightArrow);
                }
                if (singleKb)
                {
                    kUp    |= MenuInput.Down(KeyCode.UpArrow, Key.UpArrow);
                    kDown  |= MenuInput.Down(KeyCode.DownArrow, Key.DownArrow);
                    kLeft  |= MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow);
                    kRight |= MenuInput.Down(KeyCode.RightArrow, Key.RightArrow);
                }

                Vector2 axis = MenuInput.ResolveAxis(kUp, kDown, kLeft, kRight, 0f, "charselect_kb" + pid);
                if (axis == Vector2.zero) continue;

                MoveHighlight(pid, axis);
            }
        }

        /// <summary>
        /// 选人网格的**唯一**移动实现：手柄与键盘都走这里，保证一帧一格。
        ///
        /// 【2026-12-06 重写：改为二维网格循环导航】
        /// ------------------------------------------------------------
        /// 【主人反馈】"上下不能换行，左右会穿到下一行，我希望是左右在当前行循环移动，
        ///   到边界后再移动跳到另一个边界，上下也是在当前列进行循环移动选择。"
        ///
        /// 【旧实现为什么错】旧代码是**一维取模**：
        ///     ↑：idx = (idx - gridCols + count) % count
        ///     ↓：idx = (idx + gridCols) % count
        ///     ←：idx = (idx - 1 + count) % count      ← 跨行！
        ///     →：idx = (idx + 1) % count              ← 跨行！
        ///   ① 左右是"整条链 ±1"，第 4 张按右键会走到第 5 张（下一行行首）→ 就是"穿到下一行"；
        ///   ② 上下加减固定列数，第 2 行只有 2 张时（索引 4、5），
        ///      (4 + 4) % 6 = 2 → 从第 2 行第 1 列跳到第 1 行第 3 列，列号对不上 → 就是"不能换行/乱跳"；
        ///   ③ 而且 `gridCols` 序列化值是 **3**，实际布局是**每行 4 张**（实测：cards=6，
        ///      第一行 4 张，第二行 2 张）→ 连"加减几格"这个前提都是错的。
        ///
        /// 【新规则（严格按主人要求）】
        ///   · 左右：**只在当前行内循环**。行尾再按 → 回到该行行首；行首再按 ← 回到该行行尾。
        ///   · 上下：**只在当前列内循环**。列底再按 ↓ 回到该列列首；列顶再按 ↑ 回到该列列尾。
        ///   · 列数从**实际布局**推导（同一 y 上有几张牌），不再信任写死的 gridCols。
        ///
        /// 【上下跨越时的列对齐】列可能有"缺位"（第 2 行只有 2 张，第 3、4 列空）。
        ///   此时上下会落到"该列最近的一张"，保证不会跳到不存在的格子。
        /// </summary>
        private void MoveHighlight(int pid, Vector2 axis)
        {
            int count = _cards.Count;
            if (count <= 0) return;
            if (pid < 0 || pid > 3) return;

            int cur = Mathf.Clamp(_highlightIndex[pid], 0, count - 1);
            int next = cur;

            // 先按"行"分组（同一 y = 同一行），并求出真实列数
            var rows = BuildRowBuckets(out int cols);
            if (rows == null || rows.Count == 0 || cols <= 0) return;

            // 当前所在行
            int rowIdx = -1;
            for (int r = 0; r < rows.Count; r++)
            {
                if (rows[r].Contains(cur)) { rowIdx = r; break; }
            }
            if (rowIdx < 0) return;   // 不在任何行里（理论上不会发生）

            if (axis.x < 0f || axis.x > 0f)
            {
                // 左右：只在当前行内循环（取这一行的真实数量）
                var row = rows[rowIdx];
                int at = row.IndexOf(cur);
                if (at < 0) return;
                int c2 = axis.x < 0f ? (at - 1 + row.Count) % row.Count
                                     : (at + 1) % row.Count;
                next = row[c2];
            }
            else
            {
                // 上下：只在当前列内循环
                // 【关键·2026-12-06 修正】列号必须用**全局列位**（按 x 坐标算），
                //   不能用"行内下标"。反例（重写前的 bug）：
                //     第 1 行 [4,5]，索引 5 的行内下标是 1，被当成"第 2 列"，
                //     而第 0 行第 2 列是索引 2 → 上移跳到 1 或 2，完全错位。
                //   用全局列位后：索引 5 的 x 与索引 1 相同 → 同属第 1 列 → 上移正确落到 1 或 4。
                int curCol = ColumnOf(cur, rows);
                if (curCol < 0) return;

                var column = new List<int>();
                for (int r = 0; r < rows.Count; r++)
                {
                    foreach (int idx in rows[r])
                    {
                        if (ColumnOf(idx, rows) == curCol) column.Add(idx);
                    }
                }
                if (column.Count <= 1) return;   // 该列只有自己，不动

                int at = column.IndexOf(cur);
                if (at < 0) at = 0;
                int n = axis.y < 0f ? (at - 1 + column.Count) % column.Count
                                    : (at + 1) % column.Count;
                next = column[n];
            }

            if (next == cur) return;

            _highlightIndex[pid] = next;
            RefreshAllVisuals();
            UpdatePlayerPreviews();
        }

        // ============================================================
        // 【做什么】求某个卡牌的**全局列位**（按 x 坐标落在哪一列）
        // 【为什么不能用行内下标】各行长度可以不同（实测第 1 行 4 张、第 2 行 2 张）。
        //   第 2 行只有 2 张时，"行内下标 1" 与"全局第 2 列"是两回事：
        //     · 用行内下标 → 索引 5 被当成第 2 列 → 上移跑到索引 1/2，错位；
        //     · 用 x 坐标   → 索引 5 的 x 与索引 1 相同 → 同属第 1 列 → 上移正确。
        // 【实现】把全表所有 x 去重排序，找出与目标 x 最接近的那一列的序号。
        // ============================================================
        private int ColumnOf(int cardIndex, List<List<int>> rows)
        {
            if (rows == null) return -1;

            // 收集所有列的 x（去重，容差 20px）
            var xs = new List<float>();
            foreach (var row in rows)
            {
                foreach (int idx in row)
                {
                    float x = XOf(idx);
                    bool found = false;
                    foreach (float v in xs)
                        if (Mathf.Abs(v - x) < 20f) { found = true; break; }
                    if (!found) xs.Add(x);
                }
            }
            if (xs.Count == 0) return -1;
            xs.Sort();

            float target = XOf(cardIndex);
            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < xs.Count; i++)
            {
                float d = Mathf.Abs(xs[i] - target);
                if (d < bestD) { bestD = d; best = i; }
            }
            return bestD < 20f ? best : -1;
        }

        private float XOf(int cardIndex)
        {
            if (cardIndex < 0 || cardIndex >= _cards.Count) return 0f;
            var c = _cards[cardIndex];
            if (c == null) return 0f;
            var t = c.GetComponent<RectTransform>();
            return t != null ? t.anchoredPosition.x : 0f;
        }

        // ============================================================
        // 【做什么】把卡牌按 y 坐标分行，返回 rows[行号][列号] = 卡牌索引
        // 【为什么按 y 分而不按 gridCols 均分】实测布局是"第一行 4 张、第二行 2 张"，
        //   行长度不相等；按固定列数均分会把第 2 行的牌算到第 1 行去。
        //   按 y 分组能自动适应任何行长度（以后加角色、改布局都不用动这里）。
        // 【排序】同一行内按 x 升序，保证"左→右"与视觉一致。
        // ============================================================
        private List<List<int>> BuildRowBuckets(out int cols)
        {
            cols = 0;
            int count = _cards.Count;
            if (count <= 0) return null;

            // 1. 收集 (y, x, index)
            var items = new List<(float y, float x, int idx)>(count);
            for (int i = 0; i < count; i++)
            {
                var card = _cards[i];
                if (card == null) continue;
                var rt = card.GetComponent<RectTransform>();
                if (rt == null) continue;
                Vector2 p = rt.anchoredPosition;
                items.Add((p.y, p.x, i));
            }
            if (items.Count == 0) return null;

            // 2. 按 y 从高到低分组（y 大 = 视觉上更靠上 = 第 0 行）
            items.Sort((a, b) =>
            {
                // y 降序；同 y 时 x 升序
                int cmp = b.y.CompareTo(a.y);
                if (Mathf.Abs(a.y - b.y) < 1f) cmp = a.x.CompareTo(b.x);
                return cmp;
            });

            // 3. 相邻 y 差值 < 行高一半 → 视为同一行
            const float RowTolerance = 40f;

            var rows = new List<List<int>>();
            var current = new List<int>();
            float curY = items[0].y;

            foreach (var it in items)
            {
                if (Mathf.Abs(it.y - curY) > RowTolerance && current.Count > 0)
                {
                    current.Sort((a, b) => GetX(a).CompareTo(GetX(b)));
                    rows.Add(current);
                    current = new List<int>();
                    curY = it.y;
                }
                current.Add(it.idx);
            }
            if (current.Count > 0)
            {
                current.Sort((a, b) => GetX(a).CompareTo(GetX(b)));
                rows.Add(current);
            }

            foreach (var r in rows) cols = Mathf.Max(cols, r.Count);
            return rows;

            float GetX(int idx)
            {
                var c = _cards[idx];
                if (c == null) return 0f;
                var t = c.GetComponent<RectTransform>();
                return t != null ? t.anchoredPosition.x : 0f;
            }
        }

        // 【做什么】单个手柄 → 单个槽位的输入处理
        private void HandleOneGamepad(Gamepad gp, int padIndex, int pid)
        {
            // ============================================================
            // 【Q12 修复 2026-12-02】出招表打开时的输入隔离
            // ------------------------------------------------------------
            // 现象：出招表打开后，按 A / B / X / Y 任意键都只会"重新打开出招表"，
            //       既切不了 Tab，也关不掉。
            // 根因（本函数侧）：
            //   旧实现只在 `IsMoveListOpen` 里处理了 `buttonEast`（B=关闭），
            //   然后 `return`。问题是——**这个 return 只挡住了手柄这一条路**，
            //   而选人面板的键盘分支（HandlePlayerInput）在同一帧也会往下跑，
            //   一旦它判定到 `moves` 键（Space/小键盘0）就会再调一次 ShowMoveListFor。
            //   而 ShowMoveListFor 的 toggle 依赖 `_moveListOwnerPid == pid`：
            //   只要中间有任何一次 "CloseMoveList + 重新打开"（例如 B 键走
            //   CancelPlayer 后又立刻被重新打开），owner 就被重置，
            //   于是后续每次按键都变成"首次打开"而不是"再按关闭"。
            //
            // 本版做法（Q17 逐步收敛后的最终版）：
            //   ① 出招表打开时，本手柄的**所有按键**在这里被吃掉（不再下传）；
            //   ② 只有 B（East）/ Y（North）/ LB 关闭 —— 这三个是"退出"语义；
            //   ③ **X（West）也是关闭**：它就是开表键，再按一次 = toggle 回去。
            //   ④ A（South）**不关闭**：A 是"确认"键，玩家按 A 不该关表，
            //      更不该把已确认的角色取消掉。
            //   ⑤ 方向键/摇杆/肩键仍然交给 MoveListUI 自己处理（切 Tab / 切玩家）。
            // ============================================================
            // 【Q12 根治 2026-12-05】出招表打开时，本函数的按键处理全部让位给 Update 里的闸门。
            //   【为什么不能再在这里关表】上一版这里也判 buttonWest/buttonEast 并 CloseMoveList，
            //   而 Update 的闸门同时也判 —— 同一个按键被**两条路径各关一次**，
            //   第二条必然落在"已关闭"状态上，随后又被 HandlePlayerInput 的 moves 键重开，
            //   表现出来就是"面键一按就闪一下出招表"。
            //   现在唯一关表入口 = Update 顶部闸门；这里只负责把方向让给 MoveListUI。
            if (IsMoveListOpen) return;

            // 已确认：B/Y=取消(先解除确认) / X=出招表 / 全部确认时 A=确定(开始)
            // 【M17】已确认后 ← / → = 切配色（手柄：左摇杆/十字键左右，带重复延迟）
            if (_confirmed[pid])
            {
                // 【Q18】配色切换同样必须主轴化：旧实现直接读原始向量，
                //   斜向时 `Mathf.Abs(navC.x) > 0.5f` 会在"推上/推下"时也成立 →
                //   表现为"上下移动却换了配色"。这里改用 ResolveAxis，只认真实左右。
                if (Time.unscaledTime >= GetAppearanceNext(padIndex))
                {
                    // 【Q11 2026-12-07】同上：只看本槽位自己的手柄，别扫全表。
                    Vector2 axisC = MenuInput.ResolveAxis(false, false, false, false, 0f, "charselect_palette", gp);
                    if (axisC.x != 0f)
                    {
                        CyclePalette(pid, axisC.x > 0f ? 1 : -1);
                        SetAppearanceNext(padIndex, Time.unscaledTime + GPAppearanceDelay);
                        return;
                    }
                }

                if (gp.buttonNorth.wasPressedThisFrame || gp.buttonEast.wasPressedThisFrame)
                    CancelPlayer(pid);
                else if (gp.buttonWest.wasPressedThisFrame)
                    ShowMoveListFor(pid);
                else if (gp.buttonSouth.wasPressedThisFrame)
                {
                    // 【Q14 2026-12-03】与键盘对齐：键盘 confirm 在"已确认且全部确认"时开赛，
                    //   否则什么都不做（不会把自己取消掉）。旧实现只在 AllConfirmed() 时开赛，
                    //   其余情况静默 —— 保持这个语义，但补上"未全部确认时给点反馈"的容错：
                    //   这里仍然不动作，避免 A 键被误当成取消。
                    if (AllConfirmed()) StartMatch();
                }
                return;
            }

            int count = _cards.Count;
            if (count == 0) return;

            // ============================================================
            // 【Q18 2026-12-03】选人页方向错乱的根因
            // ------------------------------------------------------------
            // 现象（主人实测）：① 上下移动不会切换行，反而左右移动；
            //                  ② 左右移动不是逐个走，而是隔格跳。
            // 根因（本函数）：
            //   ① 这里直接读 gp.leftStick/dpad 的**原始向量**，完全绕过了
            //      MenuInput 里的「死区 + 主轴化」。摇杆只要带一点斜分量
            //      （实测 (-0.53, 0.53)），就同时满足 x 与 y 的阈值。
            //   ② 下面的判断顺序是 **x 优先**（`if (nav.x > 0.5f) … else if (nav.y …)`），
            //      于是"推上"被斜向分量判成了"右" —— 上下变成了左右。
            //   ③ 一个斜向输入每帧只消费一个轴、下一帧再消费另一个轴，
            //      体感就是"隔一个跳一个"，而不是逐个走。
            // 修法：改用 MenuInput.ResolveAxis（死区 + 主轴化 + 一帧一个方向），
            //   并把 Keyboard 的 WASD/方向键也一起传进去，键盘与手柄完全对称。
            // ============================================================
            bool kbUp    = false, kbDown = false, kbLeft = false, kbRight = false;
            bool firstHuman = HumanRank(pid) == 0;
            bool singleKb   = firstHuman && _humanCount <= 1;
            if (firstHuman)
            {
                kbUp    = MenuInput.Down(KeyCode.W, Key.W);
                kbDown  = MenuInput.Down(KeyCode.S, Key.S);
                kbLeft  = MenuInput.Down(KeyCode.A, Key.A);
                kbRight = MenuInput.Down(KeyCode.D, Key.D);
                if (singleKb)
                {
                    kbUp    |= MenuInput.Down(KeyCode.UpArrow, Key.UpArrow);
                    kbDown  |= MenuInput.Down(KeyCode.DownArrow, Key.DownArrow);
                    kbLeft  |= MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow);
                    kbRight |= MenuInput.Down(KeyCode.RightArrow, Key.RightArrow);
                }
            }

            // 【Q20 2026-12-03】原来这里还有一层面板级冷却 _padNextMove，
            //   和 MenuInput 的时间闸门叠在一起，等于"两套节流"：
            //   一次点按若跨过两道闸门就会走两格（"隔一个跳一个"的另一半原因）。
            //   现在 GamepadNavRepeat 已是「边沿触发 + 长按连发」，节流归它统一负责，
            //   这里不再自己拦时间，只做"一帧一次"的自然语义。
            // 【Q11 2026-12-07】必须把「本槽位自己的手柄」传进去：
            //   旧实现每柄各调一次 ResolveAxis，而它内部扫的是 Gamepad.all 全表最强者，
            //   于是任意一柄推方向 → 四个槽位一起动（Q05/Q11 的根因之一）。
            Vector2 axis = MenuInput.ResolveAxis(kbUp, kbDown, kbLeft, kbRight,
                                                 MenuInput.NavInitialDelay, "charselect_pad" + padIndex, gp);

            if (axis != Vector2.zero)
            {
                // 【Q18】移动逻辑收敛到 MoveHighlight —— 与纯键盘那条路共用同一实现，
                //   保证"一次推方向 = 一格"，不会因为两条路各算一次而跳格。
                MoveHighlight(pid, axis);
            }

            // 【M17】未确认时 LB / RB = 切皮肤（与全局"页签切换"同一套肩键语义，主人要求保持一致）
            if (Time.unscaledTime >= GetAppearanceNext(padIndex))
            {
                if (gp.leftShoulder.wasPressedThisFrame)
                { CycleSkin(pid, -1); SetAppearanceNext(padIndex, Time.unscaledTime + GPAppearanceDelay); return; }
                if (gp.rightShoulder.wasPressedThisFrame)
                { CycleSkin(pid, 1); SetAppearanceNext(padIndex, Time.unscaledTime + GPAppearanceDelay); return; }
            }

            // 与战斗键对应：A=攻击(确认) / LT=防御(随机) / X=必杀(出招表) / B=取消或返回
            if (gp.buttonSouth.wasPressedThisFrame)        ConfirmPlayer(pid);   // A 确认
            else if (gp.leftTrigger.wasPressedThisFrame)   RandomizeFor(pid);    // LT 随机
            else if (gp.buttonWest.wasPressedThisFrame)    ShowMoveListFor(pid); // X 出招表
            else if (gp.buttonEast.wasPressedThisFrame)    CancelOrBack(pid);    // B 取消自己/返回标题
        }

        // 每柄手柄独立的皮肤/配色切换冷却（见 _padAppearanceNext）
        private float GetAppearanceNext(int padIndex)
        {
            _padAppearanceNext.TryGetValue(padIndex, out float next);
            return next;
        }

        private void SetAppearanceNext(int padIndex, float value)
            => _padAppearanceNext[padIndex] = value;

        #endregion

        #region Selection

        // ============================================================
        // 【M17】皮肤 / 配色切换
        // ------------------------------------------------------------
        // 【为什么分成两个方法而不是一个"切换外观"】
        //   皮肤换的是**整套模型预制体**（要重建 3D 预览实例、可能要重算取景），
        //   配色只换材质（预览实例复用，只换 sharedMaterial）。
        //   混在一起会让"只按一下左右键换颜色"变成昂贵操作。
        // ============================================================

        /// <summary>未确认态：循环切换皮肤（dir = ±1）。</summary>
        private void CycleSkin(int pid, int dir)
        {
            if (pid < 0 || pid > 3) return;
            if (!_active[pid] || _confirmed[pid]) return;

            var fd = CurrentFighterOf(pid);
            if (fd == null) return;

            int n = Mathf.Max(1, fd.SkinCount);
            if (n <= 1) return;                       // 只有一套皮肤 → 不做无用刷新

            _skinIndex[pid] = ((_skinIndex[pid] + dir) % n + n) % n;
            _paletteIndex[pid] = Mathf.Clamp(_paletteIndex[pid], 0, Mathf.Max(0, fd.PaletteCount - 1));

            PersistAppearance(pid);
            RefreshAllVisuals();
            UpdatePlayerPreviews();
        }

        /// <summary>已确认态：循环切换配色（dir = ±1）。</summary>
        private void CyclePalette(int pid, int dir)
        {
            if (pid < 0 || pid > 3) return;
            if (!_active[pid]) return;

            var fd = CurrentFighterOf(pid);
            if (fd == null) return;

            int n = Mathf.Max(1, fd.PaletteCount);
            if (n <= 1) return;

            _paletteIndex[pid] = ((_paletteIndex[pid] + dir) % n + n) % n;

            PersistAppearance(pid);
            UpdatePlayerPreviews();   // 只刷预览（配色不改卡片外观，无需 RefreshAllVisuals）
        }

        /// <summary>把某槽的皮肤/配色写回 GameSettings（战斗开始时由 SpawnService 读取）。</summary>
        private void PersistAppearance(int pid)
        {
            var gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            if (gs == null) return;
            gs.SetSkin(pid, _skinIndex[pid]);
            gs.SetPalette(pid, _paletteIndex[pid]);
        }

        // 随机指定玩家的高亮（不改变其他玩家）
        private void RandomizeFor(int pid)
        {
            if (pid < 0 || pid > 3) return;
            if (!_active[pid] || _confirmed[pid]) return;
            if (_cards.Count == 0) return;

            _highlightIndex[pid] = Random.Range(0, _cards.Count);
            RefreshAllVisuals();
            UpdatePlayerPreviews();
        }

        // 显示当前玩家的高亮角色出招表；同一玩家再按一次对应键 → 关闭（toggle）
        // 【Q12 修复 2026-12-02】toggle 判据从"owner 匹配"放宽为"面板已打开"。
        // 【为什么】旧判据 `_moveListOwnerPid == pid && activeSelf` 太脆弱：
        //   owner 只要被任何一次 CloseMoveList 清成 -1，或者调用方传进来的 pid
        //   与当初打开时的 pid 不同（多手柄/多人类槽场景很容易发生），
        //   就会走"重新打开"分支而不是"关闭"，玩家体感就是"按什么都没反应，
        //   只能反复弹出同一个面板"。
        //   现在：面板只要是开着的，任何再次触发都视为"关闭"——
        //   这与玩家的直觉（再按一次就收起）一致，也不会出现关不掉的情况。
        private void ShowMoveListFor(int pid)
        {
            if (pid < 0 || pid > 3) return;
            if (!_active[pid]) return;
            if (_fighterList.Count == 0 || moveListUI == null) return;

            // 【Q22 2026-12-03】开关防抖：一次物理按键在个别手柄/驱动上可能连续
            //   产生两次"刚按下"（或同一帧被两条路径各读一次），体感就是"按 A 也弹、
            //   按 B 也弹、关掉又立刻弹回来"。这里加 0.25s 门限：
            //   刚打开或刚关闭后的 0.25s 内，任何"打开"请求直接忽略。
            if (Time.unscaledTime < _moveListInputLockUntil) return;

            // 只要已经打开，任何再次触发都关闭（不再强依赖 owner 是否相等）
            if (moveListUI.gameObject.activeSelf)
            {
                CloseMoveList();
                return;
            }

            int idx = _highlightIndex[pid] % _fighterList.Count;
            moveListUI.ShowFor(_fighterList[idx], pid);
            _moveListOwnerPid = pid;
            _moveListInputLockUntil = Time.unscaledTime + 0.25f;
        }

        // 【Q22】出招表开关的输入锁（见 ShowMoveListFor / CloseMoveList）
        private float _moveListInputLockUntil;

        // 出招表是否处于打开状态
        private bool IsMoveListOpen => moveListUI != null && moveListUI.gameObject.activeSelf;

        // 关闭出招表（返回键 / 再按一次出招表键 / 手柄 B）
        private void CloseMoveList()
        {
            if (moveListUI != null) moveListUI.Close();
            _moveListOwnerPid = -1;
            _moveListInputLockUntil = Time.unscaledTime + 0.25f;   // 【Q22】关掉后短暂上锁，防止立刻被重新弹开
        }

        private void ConfirmPlayer(int pid)
        {
            if (pid < 0 || pid > 3) return;
            if (!_active[pid]) _active[pid] = true;
            if (_confirmed[pid]) return;

            int count = _fighterList.Count;
            if (count == 0) return;
            int idx = _highlightIndex[pid] % count;

            if (GameManager.Instance != null && GameManager.Instance.gameSettings != null)
            {
                GameSettings s = GameManager.Instance.gameSettings;
                s.SetSelection(pid, _fighterList[idx]);
                // 【问题④修复 2026-10-17】不再立即换将：角色实例统一由 FighterSpawnService 在战斗开始时生成
            }

            _confirmed[pid] = true;

            // 【M17】换角色后皮肤的合法范围可能变小，确认时必须夹一次，
            //   否则会出现"皮肤索引越界 → GetSkinPrefab 回退默认"的静默降级。
            ClampAppearance(pid);
            PersistAppearance(pid);

            RefreshAllVisuals();
            UpdatePlayerPreviews();
            UpdateStartButton();
        }

        private void CancelPlayer(int pid)
        {
            if (pid < 0 || pid > 3) return;
            if (!_confirmed[pid]) return;

            _confirmed[pid] = false;

            // 取消确认后允许重新选择该玩家
            RefreshAllVisuals();
            UpdatePlayerPreviews();
            UpdateStartButton();
        }

        // 取消/返回：自己已确认 → 先取消自己；自己未确认 → 直接回标题。
        // 【为什么】不能复用 BackToTitle 的“找第一个已确认玩家”逻辑 ——
        //   P2 按取消会把 P1 的确认误取消。
        private void CancelOrBack(int pid)
        {
            if (pid >= 0 && pid < 4 && _confirmed[pid])
            {
                CancelPlayer(pid);
                return;
            }

            CloseMoveList();
            if (GameManager.Instance != null)
                GameManager.Instance.SwitchState(GameState.Title);
        }

        // 取消键：未确认 → 返回标题；已确认 → 取消当前玩家确认（不返回标题）
        private void BackToTitle()
        {
            // 如果当前有玩家处于已确认状态 → 优先取消确认，而不是直接返回标题（符合直觉）
            for (int p = 0; p < 4; p++)
            {
                if (_active[p] && _confirmed[p] && IsOperableSlot(p))   // 【问题②】只取消人类槽确认，跳过自动槽
                {
                    CancelPlayer(p);
                    return;
                }
            }

            CloseMoveList();
            if (GameManager.Instance != null)
                GameManager.Instance.SwitchState(GameState.Title);
        }

        private bool AllConfirmed()
        {
            bool hasActive = false;
            for (int i = 0; i < 4; i++)
            {
                if (_active[i])
                {
                    hasActive = true;
                    if (!_confirmed[i]) return false;
                }
            }
            return hasActive;
        }

        #endregion

        #region Participants / Labels（问题②：人数框数 + P1/P2/CPU 标识）

        // ============================================================
        // 【M18·缺口1】人类"第几个" ≠ pid
        // ------------------------------------------------------------
        // 【为什么】旧实现用 pid（槽位下标）当玩家编号：pid 0 = P1、pid 1 = P2。
        //   但槽位类型可以自由组合后，pid 0..3 里哪些是人类是任意的 ——
        //   例如 [空位, 玩家, 空位, 玩家]，两个人类分别在 pid 1 和 3。
        //   此时"第 1 个玩家"仍是 pid 1（用键盘 P1 区），"第 2 个玩家"是 pid 3
        //   （用键盘 P2 区 + 手柄），而不是按 pid 大小机械对应。
        // 【做法】所有"第几个玩家"的判断统一走 HumanRank(pid)：
        //   按 HumanPids 的先后顺序给出 0/1/2/3，非人类返回 -1。
        // ============================================================

        /// <summary>该槽是人类里的第几个（0 基）；不是人类或未激活返回 -1。</summary>
        private int HumanRank(int pid)
        {
            if (pid < 0 || pid > 3) return -1;
            if (!_active[pid] || _isCpu[pid]) return -1;

            int rank = 0;
            for (int i = 0; i < 4; i++)
            {
                if (!_active[i] || _isCpu[i]) continue;
                if (i == pid) return rank;
                rank++;
            }
            return -1;
        }

        /// <summary>按人类序号取槽位 pid（越界返回 -1）。</summary>
        private int HumanPidAt(int rank)
        {
            int seen = 0;
            for (int i = 0; i < 4; i++)
            {
                if (!_active[i] || _isCpu[i]) continue;
                if (seen == rank) return i;
                seen++;
            }
            return -1;
        }

        // ============================================================
        // 【Q01/Q05 修复 2026-12-02】每个手柄认领一个玩家槽位
        // ------------------------------------------------------------
        // 【旧行为】ResolveGamepadPid() 只返回"第 2 个人类"一个 pid，
        //   所有手柄输入都被灌到那一个人身上 → 一柄控两人；同时
        //   IsOperableSlot 把第 3/4 个人类判为"不可操作"→ 他们被自动随机确认。
        // 【新行为】按"选手柄的玩家顺序"逐个配对 Gamepad.all[0..]。
        //   手柄数量不足时，多出来的手柄玩家退化为共享最后一个手柄（并告警），
        //   但仍然保持"可操作"，不再被静默自动确认。
        // ============================================================

        /// <summary>重建「手柄序号 ↔ 玩家槽位」映射（ResetAllPlayers 时调用）。</summary>
        // ============================================================
        // 【Q14 修复 2026-12-03】选人界面手柄"完全无效"的根因
        // ------------------------------------------------------------
        // 现象：主人反馈"在选人界面手柄按键无效，不能进行操作，但键盘可以选人"。
        // 根因（实测场景数据 GameManager.slotKinds / playerDevice）：
        //   默认配置是 slotKinds = [Human, Cpu, Empty, Empty]，playerDevice = [0, 2, 0, 2]。
        //   唯一的人类（pid 0）用的是**键盘P1区**（device = 0），
        //   而旧实现只给 `SlotUsesGamepad(pid)` 为真的槽位配手柄 →
        //   **没有任何槽位认领手柄** → _padPidOfSlot 为空 → HandleGamepadInput 里
        //   `pid < 0` 全部 continue → 手柄一个键都进不来。
        // 修法：两轮分配
        //   ① 先满足"配置成手柄"的槽位（一人一柄，保持原有语义）；
        //   ② 剩下没认领的手柄，再分给其余人类槽位（键盘玩家也能用手柄操作）。
        //      这与 InputManager 单人时 SetOwnAllSchemes(true)（键鼠 + 手柄都能玩）一致，
        //      也让"手柄键位和键盘键位一一对应"真正成立 —— 两种设备都能操作同一个玩家。
        // ============================================================
        private void RebuildGamepadAssignments()
        {
            _padPidOfSlot.Clear();
            _slotOfPad.Clear();
            _pads.Clear();
            _padNextMove.Clear();
            _padAppearanceNext.Clear();

            foreach (var gp in Gamepad.all)
                if (gp != null && gp.added) _pads.Add(gp);

            // 本局所有可操作的人类槽位（pid 升序）
            var humans = new List<int>(4);
            for (int i = 0; i < 4; i++)
                if (_active[i] && !_isCpu[i]) humans.Add(i);

            if (_pads.Count == 0 || humans.Count == 0)
            {
                _gamepadPid = HumanPidAt(0);
                return;
            }

            // ---- 第 1 轮：配置成"手柄"的槽位优先认领 ----
            int padCursor = 0;
            for (int h = 0; h < humans.Count; h++)
            {
                int pid = humans[h];
                if (!SlotUsesGamepad(pid)) continue;
                int idx = Mathf.Min(padCursor, _pads.Count - 1);   // 手柄不够时复用最后一柄
                _padPidOfSlot[pid] = idx;
                padCursor++;
            }

            // ---- 第 2 轮：剩下的手柄给还没认领的人类槽位（键盘玩家也能用手柄）----
            for (int h = 0; h < humans.Count; h++)
            {
                int pid = humans[h];
                if (_padPidOfSlot.ContainsKey(pid)) continue;
                if (padCursor >= _pads.Count) break;               // 手柄已分完
                _padPidOfSlot[pid] = padCursor;
                padCursor++;
            }

            // ---- 兜底：一柄手柄都没分出去（例如所有槽位都被判成"键盘"）----
            //   把第 1 柄给第 1 个人类，保证手柄至少能操作一个槽位。
            if (_padPidOfSlot.Count == 0 && humans.Count > 0)
                _padPidOfSlot[humans[0]] = 0;

            // ---- 两轮分配完成后一次性生成反向表 ----
            //   【为什么用反向表】PidForGamepadIndex 旧实现每次调用都遍历整个字典，
            //   而且在"多柄复用同一序号"（手柄不够）时会返回第一个匹配，
            //   结果只有一柄能操作、其余全落空。反向表按序号直查，语义明确。
            foreach (var kv in _padPidOfSlot)
                if (!_slotOfPad.ContainsKey(kv.Value)) _slotOfPad[kv.Value] = kv.Key;

            _gamepadPid = HumanPidAt(0);
        }

        /// <summary>该槽位配置的操作方式是手柄吗？（读 GameManager.playerDevice）</summary>
        private bool SlotUsesGamepad(int pid)
        {
            var gm = GameManager.Instance;
            return gm != null && gm.GetDeviceForPlayer(pid) == 2;
        }

        /// <summary>按手柄序号反查它认领的槽位 pid；没认领返回 -1。</summary>
        private int PidForGamepadIndex(int padIndex)
        {
            return _slotOfPad.TryGetValue(padIndex, out int pid) ? pid : -1;
        }

        // 可操作槽位：所有人类槽都能操作（键盘两套 + 手柄可一人一个）
        // 【Q01】旧实现限制 rank<=1，导致第 3/4 个人类被当成自动槽。
        private bool IsOperableSlot(int i)
        {
            return HumanRank(i) >= 0;
        }

        // 自动槽：只剩 CPU（人类一律可操作；没有对应设备时由输入层退化处理并告警）
        private bool IsAutoSlot(int i)
        {
            if (!_active[i]) return false;
            return _isCpu[i];
        }

        // 槽位标签颜色：P1 红 / P2 蓝 / P3 黄 / P4 绿 / CPU 灰白
        private static readonly Color[] SlotLabelColors =
        {
            new Color(1f, 0.35f, 0.35f),
            new Color(0.4f, 0.62f, 1f),
            new Color(1f, 0.82f, 0.3f),
            new Color(0.45f, 0.88f, 0.45f),
        };
        private static readonly Color CpuLabelColor = new Color(0.78f, 0.78f, 0.82f);

        // 运行时在预览框顶部生成玩家标识标签（克隆 nameText，按名查找防重复创建）
        private void RefreshPlayerLabel(GameObject panel, TMP_Text nameText, int pid)
        {
            if (panel == null) return;

            TMP_Text label = null;
            Transform found = panel.transform.Find("PlayerLabel");
            if (found != null) label = found.GetComponent<TMP_Text>();

            if (label == null)
            {
                if (nameText == null) return;
                label = Instantiate(nameText, panel.transform);
                label.gameObject.name = "PlayerLabel";
                label.raycastTarget = false;
            }

            // ============================================================
            // 【标签定位·v6】玩家 m04404 的截图暴露两个问题，都由这段负责修：
            //   ① P1 / P2 的标签跑出了画布 —— 原实现一律把标签挂在上排面板的
            //      "上方"（pivot(0.5,0) + anchoredPosition(0,8)），而上面板本身顶边
            //      已经是画布顶（世界 y=1080），标签于是落在 y=1088~1138，
            //      肉眼完全看不见（实测坐标）。
            //   ② P4 的 CPU2 标签曾被右侧模型盖住（旧布局模型 x 1725~1875
            //      正好压在标签 x 1640~1840 上）。
            //   本版规则：
            //     上排（pid 0/1）→ 标签放到面板**下方**外侧：y 约 830~880，
            //        x 居中 80~280；该区左侧无其他 UI（中央卡片网格从 x≈598 起）。
            //     下排（pid 2/3）→ 保持面板**上方**外侧：y 约 266~316；
            //        新布局的模型已移到 x 1345 起，不再压这个标签。
            // ============================================================
            RectTransform lrt = label.rectTransform;
            if (pid <= 1)
            {
                // 面板下方外侧
                lrt.anchorMin = new Vector2(0.5f, 0f);
                lrt.anchorMax = new Vector2(0.5f, 0f);
                lrt.pivot     = new Vector2(0.5f, 1f);
                lrt.anchoredPosition = new Vector2(0f, -6f);
            }
            else
            {
                // 面板上方外侧
                lrt.anchorMin = new Vector2(0.5f, 1f);
                lrt.anchorMax = new Vector2(0.5f, 1f);
                lrt.pivot     = new Vector2(0.5f, 0f);
                lrt.anchoredPosition = new Vector2(0f, 8f);
            }

            label.text = GetSlotLabel(pid);
            // 颜色按"第几个玩家"取（P1 红 / P2 蓝 / …），这样空位夹在中间时颜色也不会错位
            int colorIdx = _isCpu[pid] ? 0 : Mathf.Clamp(HumanRank(pid), 0, SlotLabelColors.Length - 1);
            label.color = _isCpu[pid] ? CpuLabelColor : SlotLabelColors[colorIdx];
        }

        // 槽位标签：人类按"第几个玩家"显示 P1/P2/P3/P4（不是 pid+1）；CPU 显示 CPU / CPU1 / CPU2
        // 【M18·缺口1】旧实现用 pid+1，槽位可空后 pid=2 的人类会被标成 P3，
        //   但他其实是本局第 1 个玩家（用键盘P1区），标签与操作方式会对不上。
        private string GetSlotLabel(int pid)
        {
            if (!_active[pid]) return string.Empty;

            if (!_isCpu[pid])
            {
                int rank = HumanRank(pid);
                return $"P{(rank >= 0 ? rank : 0) + 1}";
            }

            if (_cpuTotal <= 1) return "CPU";

            int n = 0;
            for (int i = 0; i <= pid && i < 4; i++)
            {
                if (_active[i] && _isCpu[i]) n++;
            }
            return $"CPU{Mathf.Max(1, n)}";
        }

        #endregion

        #region UI

        // ============================================================
        // 【M17】3D 模型展示台
        // ------------------------------------------------------------
        // 【做什么】确保 4 个玩家信息框旁各有一块模型展示区，并挂上 FighterPreviewStage。
        // 【两种模式】
        //   ① Inspector 里显式指定了 preview3DRootP1..P4 → 就用那几个节点（美术已排版）
        //   ② 没指定 → 运行时在对应预览框右侧自动生成一个 150x210 的占位区
        //      （这样不用改场景也能立刻看到效果；之后想精调位置，把生成出来的节点
        //       拖进 Inspector 即可，两种模式无缝衔接）
        // ============================================================
        private void EnsurePreviewStage()
        {
            if (_previewStage != null) return;

            var stageGo = new GameObject("FighterPreviewStage");
            stageGo.transform.SetParent(transform, false);
            _previewStage = stageGo.AddComponent<FighterPreviewStage>();

            // 逐槽准备 UI 父节点
            SetupPreviewRoot(preview3DRootP1, previewP1, 0);
            SetupPreviewRoot(preview3DRootP2, previewP2, 1);
            SetupPreviewRoot(preview3DRootP3, previewP3, 2);
            SetupPreviewRoot(preview3DRootP4, previewP4, 3);
        }

        /// <summary>给某个玩家槽准备模型展示区（已有显式引用则直接用，否则自动创建）。</summary>
        private void SetupPreviewRoot(Transform explicitRoot, GameObject infoPanel, int pid)
        {
            if (infoPanel == null) return;   // 该槽未激活（人少时不显示）

            Transform root = explicitRoot;

            if (root == null)
            {
                // ============================================================
                // 【修复·M17·布局 v4】四个模型竖直排列，不重叠
                // ------------------------------------------------------------
                // 【上一版问题】用"左/右两侧"定位，P1 与 P3 都落在左侧同一位置、
                //   P2 与 P4 都落在右侧同一位置 → 4 个模型两两重叠（玩家截图确认）。
                // 【本版】按玩家分四行竖直排：
                //   P1 上排左、P2 上排右、P3 下排左、P4 下排右 —— 但**行间距拉开**，
                //   且整体避开创部信息面板与底部 Hint 横条。
                //   实际坐标系：画布 1920x1080，中心 (0,0)。
                //     上排信息面板占 y ≈ +540 ~ +340（左上/右上角）
                //     底部 Hint 横条约 y = -500
                //     中间角色卡片网格 x ≈ -340 ~ +340
                //   于是安全的展示位：
                //     P1: (-620, +150)   P2: (+620, +150)     ← 上排信息面板下方
                //     P3: (-620, -180)   P4: (+620, -180)     ← 下排信息面板上方
                //   X 取 ±620（画布半宽 960 的 65%），明显在卡片网格之外。
                // ============================================================
                var go = new GameObject($"Preview3DRoot_P{pid + 1}", typeof(RectTransform));
                go.transform.SetParent(transform, false);
                var rt = go.GetComponent<RectTransform>();

                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);

                // ============================================================
                // 【布局 v6·紧贴各自信息面板】玩家 m04404 反馈：左侧模型位置不对 + 模型重叠。
                // ------------------------------------------------------------
                // 【v5 及之前的问题（实测定量）】
                //   ① rt.anchoredPosition = pos + preview3DOffset，而 preview3DOffset 的
                //      序列化值是 (200,0) —— 每个模型都被额外右推 200px，于是 P1 从
                //      左上面板右边漂到了画面中间偏左的空白处，看起来和 P1 面板毫无关系。
                //   ② preview3DSize 的序列化值是 (150,210)，宽高比 0.714，而预览 RT 是
                //      256x384 = 0.667 —— RawImage 被横向拉伸，模型显小且变形。
                //   ③ P4 模型纵向起点 y=270，而 CPU2 标签占 y=268~318，模型盖住标签
                //      （玩家截图里 CPU2 被秘术师挡住）。
                // 【本版原则】模型必须紧挨自己那名玩家的信息面板，一眼能对上号：
                //   四个信息面板实测世界坐标（画布 1920x1080，原点左下）：
                //     P1 左上面板 x    0~360   y 880~1080
                //     P2 右上面板 x 1560~1920  y 880~1080
                //     P3 左下面板 x    0~360   y  60~260
                //     P4 右下面板 x 1560~1920  y  60~260
                //   模型放在面板的靠画面中心那一侧，尺寸 200x300（与 RT 同宽高比）：
                //     P1 / P3 世界 x  375~575；P2 / P4 世界 x 1345~1545
                //     P1 / P2 世界 y  760~1060；P3 / P4 世界 y   60~360
                //   这样：同侧上下两个模型间距 400px（不重叠）；左右模型间距 770px；
                //   与中央角色卡片网格（x 598~1324）无交叠；与底部 Hint 横条（y 6~50）无交叠。
                // ============================================================
                const float modelW = 200f;
                const float modelH = 300f;
                rt.sizeDelta = new Vector2(modelW, modelH);

                // 画布中心为原点：世界坐标 = (960 + ax, 540 + ay)
                //   模型中心 P1 x=475 -> ax = -485；P2 x=1445 -> ax = +485
                //   上排中心 y=910 -> ay = +370；下排中心 y=210 -> ay = -330
                Vector2 pos;
                switch (pid)
                {
                    case 0: pos = new Vector2(-485f,  370f); break;   // P1 左上面板内侧
                    case 1: pos = new Vector2( 485f,  370f); break;   // P2 右上面板内侧
                    case 2: pos = new Vector2(-485f, -330f); break;   // P3 左下面板内侧
                    default:pos = new Vector2( 485f, -330f); break;   // P4 右下面板内侧
                }
                // 【注意】不再叠加 preview3DOffset。该偏移是给旧方案（挂在信息框旁边）
                //   做手工微调用的，在固定机位下只会把模型推偏。
                rt.anchoredPosition = pos;

                root = rt;
            }

            _previewStage.SetupSlot(root, pid);
        }

        private void RefreshAllVisuals()
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                var cv = _cards[i].GetComponent<CardView>();
                if (cv == null) continue;

                // 收集标记该卡牌的所有玩家（位掩码）→ 支持多人同选时叠加色
                int highlightMask = 0;   // 未确认的高亮
                int confirmMask = 0;     // 已确认
                for (int p = 0; p < 4; p++)
                {
                    if (!_active[p]) continue;
                    if (_highlightIndex[p] % _cards.Count != i) continue;

                    if (_confirmed[p]) confirmMask |= (1 << p);
                    else               highlightMask |= (1 << p);
                }

                cv.SetState(highlightMask, confirmMask);
            }

            // 【M18-A3】皮肤立绘刷新：卡片状态设完后再换图，
            //   顺序无所谓（两件事互不影响），但放在同一处便于维护。
            RefreshCardPortraits();
        }

        /// <summary>
        /// 【M18-A3】按玩家当前选中的角色 + 皮肤，刷新对应卡片的立绘。
        ///
        /// 【规则】一张卡片可能被多个玩家选中（同一角色），但卡片只有一张 →
        ///   以**第一个**选中该角色的玩家为准（按 pid 从小到大），规则明确、不会来回闪。
        ///   没有任何玩家选中的卡片，回退角色默认头像（CardView.SetPortraitSprite(null) 会兜底）。
        ///
        /// 【调用点】CycleSkin / ConfirmPlayer / RefreshAllVisuals 末尾（后者覆盖前两者，
        ///   但前两者里也有只刷自身的路径，所以都保留调用，方法本身是幂等的）。
        /// </summary>
        private void RefreshCardPortraits()
        {
            if (_cards.Count == 0 || _fighterList.Count == 0) return;

            // 每个卡片下标 → 第一个选中它的玩家的 pid（-1 = 无人选中）
            int[] ownerOf = new int[_cards.Count];
            for (int i = 0; i < ownerOf.Length; i++) ownerOf[i] = -1;

            for (int p = 0; p < 4; p++)
            {
                if (!_active[p]) continue;
                int cardIdx = _highlightIndex[p] % _cards.Count;
                if (ownerOf[cardIdx] >= 0) continue;   // 已被更小的 pid 占住（每卡以第一个玩家为准）
                ownerOf[cardIdx] = p;
            }

            for (int i = 0; i < _cards.Count; i++)
            {
                var cv = _cards[i].GetComponent<CardView>();
                if (cv == null) continue;

                int pid = ownerOf[i];
                if (pid < 0)
                {
                    cv.SetPortraitSprite(null);        // 无人选中 → 角色默认头像
                    continue;
                }

                var fd = cv.Data;
                if (fd == null && i < _fighterList.Count) fd = _fighterList[i];
                if (fd == null) continue;

                int sk = Mathf.Clamp(_skinIndex[pid], 0, Mathf.Max(0, fd.SkinCount - 1));
                cv.SetPortraitSprite(fd.GetSkinPortrait(sk));
            }
        }

        private void UpdatePlayerPreviews()
        {
            SetPreview(previewP1, nameP1, statusP1, featureP1, 0);
            SetPreview(previewP2, nameP2, statusP2, featureP2, 1);
            SetPreview(previewP3, nameP3, statusP3, featureP3, 2);
            SetPreview(previewP4, nameP4, statusP4, featureP4, 3);
        }

        private void SetPreview(GameObject panel, TMP_Text nameText, TMP_Text statusText, TMP_Text featureText, int pid)
        {
            if (panel == null) return;

            if (!_active[pid])
            {
                panel.SetActive(false);
                return;
            }

            panel.SetActive(true);
            RefreshPlayerLabel(panel, nameText, pid);   // 【问题②】玩家标识（P1/P2/CPU）

            int count = _fighterList.Count;
            if (count == 0) return;
            int idx = _highlightIndex[pid] % count;
            FighterData fd = _fighterList[idx];

            if (nameText != null)
            {
                // 【修复·M17】原来把皮肤名塞进角色名（"剑士（阿努比斯）"），
                //   信息框只有 200 宽 → 强制换行成"（阿努比 / 斯）"，看起来很脏。
                //   皮肤名 + 配色名统一由 3D 模型下方的 Caption 显示（主人要求的位置），
                //   这里只写角色名。
                nameText.text = fd.fighterName;
            }

            // 【M17】3D 模型展示：换角色/换皮肤/换配色都由它统一刷新
            if (_previewStage != null)
            {
                int sk = Mathf.Clamp(_skinIndex[pid], 0, Mathf.Max(0, fd.SkinCount - 1));
                int pal = Mathf.Clamp(_paletteIndex[pid], 0, Mathf.Max(0, fd.PaletteCount - 1));
                _previewStage.Refresh(pid, fd, sk, pal);
            }

            if (statusText != null)
            {
                if (_confirmed[pid])
                    statusText.text = "<color=#00FF66>【已确认】</color>";
                else
                    statusText.text = "<color=#FFCC00>【未确认】</color>";
            }

            if (featureText != null && fd != null)
            {
                // 【M13·信息补全】原实现在三个独立文本框里只写了一个字段的内容：
                //   WeightText / SpeedText 从未赋值 → 画面上"体重：""速度："后面是空的。
                //   本版按面板里实际存在的三个子文本分发（用 featureText.transform.parent 定位）。
                string weight = fd.weightClass.ToString();
                float jump = fd.jumpForce;
                float speed = fd.airSpeed;

                var parent = featureText.transform.parent;
                sb_AssignStat(parent, "WeightText", $"体重：{weight}");
                sb_AssignStat(parent, "SpeedText", $"跳跃 {jump:F1}　移速 {speed:F1}");
                featureText.text = $"特性：{DescribeWeightStyle(fd.weightClass)}";
            }
        }

        /// <summary>按名字给面板下的某个 TMP 文本赋值（找不到就跳过，不报错）</summary>
        private static void sb_AssignStat(Transform parent, string name, string value)
        {
            if (parent == null) return;
            var t = parent.Find(name);
            if (t == null) return;
            var txt = t.GetComponent<TMP_Text>();
            if (txt != null) txt.text = value;
        }

        /// <summary>把体重档位翻成一句"特性"描述（原实现直接拼了"Medium流"，读起来很怪）</summary>
        private static string DescribeWeightStyle(WeightClass w)
        {
            switch (w)
            {
                case WeightClass.Light: return "轻量·灵活";
                case WeightClass.Medium: return "均衡";
                case WeightClass.Heavy: return "重量·抗击飞";
                case WeightClass.SuperHeavy: return "超重·极耐打";
            }
            return "均衡";
        }

        private void UpdateStartButton()
        {
            if (startButton == null) return;

            bool allOk = AllConfirmed();
            startButton.gameObject.SetActive(allOk);
            startButton.interactable = allOk;

            // 全部确认后 → "开始游戏"按钮用菜单同款黄色呼吸闪烁，提醒玩家按键开赛
            if (allOk)
            {
                if (_startBlinkGraphic == null)
                {
                    // 关掉 ColorTint，避免 Selectable 的状态色与闪烁色互相打架
                    startButton.transition = Selectable.Transition.None;
                    _startBlinkGraphic = startButton.targetGraphic != null
                        ? startButton.targetGraphic
                        : startButton.GetComponent<Graphic>();
                }
                if (_startBlinkGraphic != null)
                {
                    // 深黄 ↔ 亮黄循环（用非缩放时间，不受 timeScale 影响）
                    float t = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
                    Color c = Color.Lerp(startBlinkColor * 0.4f, startBlinkColor, t);
                    c.a = 1f;
                    _startBlinkGraphic.color = c;
                }
            }
            else if (_startBlinkGraphic != null)
            {
                _startBlinkGraphic.color = Color.white;
            }
        }

        private void StartMatch()
        {
            if (!AllConfirmed()) return;
            if (GameManager.Instance == null) return;

            // 【M11-5】赛事/闯关/无尽单场：确认选人后交给 CompetitionManager 决定下一步
            //   —— 对决式赛事起手本场；无尽先建难度/路线；都不再走 StageSelect/RuleSelect。
            if (GameManager.Instance.competitionMatchRequested)
            {
                var cm = SuperSmashLike.Core.CompetitionManager.Instance;
                if (cm != null) cm.ResolveSelectionFollowUp();
                else GameManager.Instance.CancelCompetitionMatchRequest();
                return;
            }

            // M4-D2：全部角色确认后先进入「地图选择」，不再直接开赛
            GameManager.Instance.SwitchState(GameState.StageSelect);
        }

        #endregion
    }
}
