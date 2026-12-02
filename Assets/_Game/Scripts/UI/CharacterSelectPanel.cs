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
        private readonly Dictionary<int, float> _padNextMove = new Dictionary<int, float>();

        // 本局人类玩家数：单人时方向键+J/K 也要能操作 P1（与手柄一致）
        private int _humanCount = 1;

        private readonly List<GameObject> _cards = new List<GameObject>();
        private readonly List<FighterData> _fighterList = new List<FighterData>();

        // 【Q05 修复】旧版全局一个 _gpNextMoveTime，多个手柄共用会互相锁住；
        //   现改为按手柄序号分别计时（见 _padNextMove）。
        private const float GPRepeatDelay = 0.18f;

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
        private float _gpAppearanceNext;
        private const float GPAppearanceDelay = 0.22f;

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

            // 【统一返回】Esc 始终回标题；K/小键盘2/B 由各输入分支处理，
            // 避免"已确认的 P1 想按 K 取消自己"却被全局返回先吞掉。
            if (!IsMoveListOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                CloseMoveList();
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

            // 出招表打开时：方向键归出招表切换 Tab（交由 MoveListUI 处理），
            // 本面板不再移动卡牌；取消键(K/小键盘2/Esc)=返回，关闭出招表。
            // 【Q12 修复 2026-12-02】这层保护必须对**每一个**人类玩家都生效：
            //   旧实现在 P1 打开出招表后，P2 的 HandlePlayerInput(1) 仍会跑完整分支，
            //   一旦 P2 那侧判定到 moves 键就会再调 ShowMoveListFor（把它重开）。
            //   现在：只要出招表开着，任何玩家的键盘分支都只允许"关闭"这一种动作。
            if (IsMoveListOpen)
            {
                bool kbCancel = Input.GetKeyDown(cancel) || Input.GetKeyDown(KeyCode.Escape);
                if (!isFirstHuman) kbCancel |= Input.GetKeyDown(KeyCode.Keypad2);
                if (kbCancel || (Input.GetKeyDown(moves) && _moveListOwnerPid == pid))
                    CloseMoveList();
                return;
            }

            // 已确认：允许取消 / 出招表 / 全部确认时用确认键开始
            // 【M17】已确认后 ← / → = 切换配色（主人指定：选颜色是在确定角色后左右键切换）
            if (_confirmed[pid])
            {
                bool kbCancel2 = Input.GetKeyDown(cancel);
                bool kbConfirm2 = Input.GetKeyDown(confirm);
                // 小键盘只对第 2 个人类生效
                if (!isFirstHuman)
                {
                    kbCancel2 |= Input.GetKeyDown(KeyCode.Keypad2);
                    kbConfirm2 |= Input.GetKeyDown(KeyCode.Keypad1);
                }

                // ---- 配色切换（已确认态，左右键）----
                // 【注意】单人时第 1 个人类同时接受方向键与 A/D；多人时第 1 个走 A/D、第 2 个走方向键
                bool singleKb = isFirstHuman && _humanCount <= 1;
                bool palLeft  = Input.GetKeyDown(left)  || (singleKb && Input.GetKeyDown(KeyCode.LeftArrow));
                bool palRight = Input.GetKeyDown(right) || (singleKb && Input.GetKeyDown(KeyCode.RightArrow));
                if (palLeft || palRight)
                {
                    CyclePalette(pid, palRight ? 1 : -1);
                    return;   // 本帧只处理配色，避免同帧又被判成"取消/开始"
                }

                if (kbCancel2)
                    CancelPlayer(pid);
                else if (Input.GetKeyDown(moves))
                    ShowMoveListFor(pid);
                else if (kbConfirm2 && AllConfirmed())
                    StartMatch();
                return;
            }

            int count = _cards.Count;
            if (count == 0) return;

            // 单人：方向键 + J/K 也归第 1 个人类（与手柄同一种操作方式）；
            // 多人：方向键归第 2 个人类，不抢第 1 个的 WASD。
            bool singleKeyboard = isFirstHuman && _humanCount <= 1;
            bool leftDown = Input.GetKeyDown(left) || (singleKeyboard && Input.GetKeyDown(KeyCode.LeftArrow));
            bool rightDown = Input.GetKeyDown(right) || (singleKeyboard && Input.GetKeyDown(KeyCode.RightArrow));
            bool upDown = Input.GetKeyDown(up) || (singleKeyboard && Input.GetKeyDown(KeyCode.UpArrow));
            bool downDown = Input.GetKeyDown(down) || (singleKeyboard && Input.GetKeyDown(KeyCode.DownArrow));

            bool moved = false;
            if (leftDown)
            {
                _highlightIndex[pid] = (_highlightIndex[pid] - 1 + count) % count;
                moved = true;
            }
            else if (rightDown)
            {
                _highlightIndex[pid] = (_highlightIndex[pid] + 1) % count;
                moved = true;
            }
            else if (upDown)
            {
                _highlightIndex[pid] = (_highlightIndex[pid] - gridCols + count) % count;
                moved = true;
            }
            else if (downDown)
            {
                _highlightIndex[pid] = (_highlightIndex[pid] + gridCols) % count;
                moved = true;
            }

            // ---- 【M17】皮肤切换（未确认态，Q/E）----
            // 【为什么第 2 个人类用小键盘 7/8】Q/E 在主键盘左侧，两人同按会抢同一物理键；
            //   小键盘 7/8 位于第 2 个人的操作区（他本来就用小键盘 1/2/3/0），语义与 Q/E 一致。
            {
                bool skinPrev = isFirstHuman
                    ? Input.GetKeyDown(KeyCode.Q)
                    : Input.GetKeyDown(KeyCode.Keypad7);
                bool skinNext = isFirstHuman
                    ? Input.GetKeyDown(KeyCode.E)
                    : Input.GetKeyDown(KeyCode.Keypad8);

                if (skinPrev || skinNext)
                {
                    CycleSkin(pid, skinNext ? 1 : -1);
                    return;   // 本帧只处理皮肤
                }
            }

            bool kbConfirmUnconfirmed = Input.GetKeyDown(confirm);
            if (!isFirstHuman) kbConfirmUnconfirmed |= Input.GetKeyDown(KeyCode.Keypad1);
            if (singleKeyboard) kbConfirmUnconfirmed |= Input.GetKeyDown(KeyCode.Keypad1);

            if (kbConfirmUnconfirmed)
                ConfirmPlayer(pid);
            else if (Input.GetKeyDown(reroll) || (singleKeyboard && Input.GetKeyDown(KeyCode.Keypad3)))
                RandomizeFor(pid);
            else if (Input.GetKeyDown(moves) || (singleKeyboard && Input.GetKeyDown(KeyCode.Keypad0)))
                ShowMoveListFor(pid);
            else if (Input.GetKeyDown(cancel) || (!isFirstHuman && Input.GetKeyDown(KeyCode.Keypad2)))
                CancelOrBack(pid);   // 已确认→取消自己；未确认→返回标题

            if (moved)
            {
                RefreshAllVisuals();
                UpdatePlayerPreviews();
            }
        }

        // 【做什么】逐个手柄驱动它认领的槽位（Q01/Q05 修复 2026-12-02）
        // 【旧行为】只看 Gamepad.current，且固定归第 2 个人类 → 一柄控两人、P3/P4 无法选
        // 【新行为】Gamepad.all[i] 按"选手柄的玩家顺序"一一配对，每个手柄独立处理自己的槽位
        private void HandleGamepadInput()
        {
            if (_pads.Count == 0) return;

            for (int i = 0; i < _pads.Count; i++)
            {
                var gp = _pads[i];
                if (gp == null || !gp.added) continue;

                int pid = PidForGamepadIndex(i);
                if (pid < 0 || !IsOperableSlot(pid)) continue;

                HandleOneGamepad(gp, i, pid);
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
            // 本版做法：
            //   ① 出招表打开时，本手柄的**所有按键**在这里被完全吃掉（不再下传）；
            //   ② 只有 B（East）关闭，Y（North）也允许关闭（给玩家多一个直觉按键）；
            //   ③ 方向键/摇杆/肩键仍然交给 MoveListUI 自己处理（切 Tab / 切玩家）。
            // ============================================================
            if (IsMoveListOpen)
            {
                if (gp.buttonEast.wasPressedThisFrame || gp.buttonNorth.wasPressedThisFrame)
                    CloseMoveList();

                // 【关键】无论按了什么，都不要再往下走 ——
                //   否则 A 会落到 ConfirmPlayer、X 会落到 ShowMoveListFor（重开）。
                return;
            }

            // 已确认：B/Y=取消(先解除确认) / X=出招表 / 全部确认时 A=确定(开始)
            // 【M17】已确认后 ← / → = 切配色（手柄：左摇杆/十字键左右，带重复延迟）
            if (_confirmed[pid])
            {
                Vector2 navC = gp.leftStick.ReadValue();
                Vector2 dpadC = gp.dpad.ReadValue();
                if (dpadC.sqrMagnitude > navC.sqrMagnitude) navC = dpadC;

                if (Time.unscaledTime >= _gpAppearanceNext && Mathf.Abs(navC.x) > 0.5f)
                {
                    CyclePalette(pid, navC.x > 0f ? 1 : -1);
                    _gpAppearanceNext = Time.unscaledTime + GPAppearanceDelay;
                    return;
                }

                if (gp.buttonNorth.wasPressedThisFrame || gp.buttonEast.wasPressedThisFrame)
                    CancelPlayer(pid);
                else if (gp.buttonWest.wasPressedThisFrame)
                    ShowMoveListFor(pid);
                else if (gp.buttonSouth.wasPressedThisFrame && AllConfirmed())
                    StartMatch();
                return;
            }

            int count = _cards.Count;
            if (count == 0) return;

            // 方向：摇杆优先，其次十字键；边沿触发 + 重复延迟（防一帧跳多格）
            // 【Q04 注意】这里只改 _highlightIndex（玩家选择），绝不碰"设备选择"，
            //   上下/左右职责分离由本函数保证。
            Vector2 nav = gp.leftStick.ReadValue();
            Vector2 dpad = gp.dpad.ReadValue();
            if (dpad.sqrMagnitude > nav.sqrMagnitude) nav = dpad;

            _padNextMove.TryGetValue(padIndex, out float nextMove);
            if (Time.unscaledTime >= nextMove)
            {
                bool moved = false;
                if      (nav.x >  0.5f) { _highlightIndex[pid] = (_highlightIndex[pid] + 1) % count; moved = true; }
                else if (nav.x < -0.5f) { _highlightIndex[pid] = (_highlightIndex[pid] - 1 + count) % count; moved = true; }
                else if (nav.y >  0.5f) { _highlightIndex[pid] = (_highlightIndex[pid] - gridCols + count) % count; moved = true; }
                else if (nav.y < -0.5f) { _highlightIndex[pid] = (_highlightIndex[pid] + gridCols) % count; moved = true; }

                if (moved)
                {
                    RefreshAllVisuals();
                    UpdatePlayerPreviews();
                    _padNextMove[padIndex] = Time.unscaledTime + GPRepeatDelay;
                }
            }

            // 【M17】未确认时 LB / RB = 切皮肤（与全局"页签切换"同一套肩键语义，主人要求保持一致）
            if (Time.unscaledTime >= _gpAppearanceNext)
            {
                if (gp.leftShoulder.wasPressedThisFrame)
                { CycleSkin(pid, -1); _gpAppearanceNext = Time.unscaledTime + GPAppearanceDelay; return; }
                if (gp.rightShoulder.wasPressedThisFrame)
                { CycleSkin(pid, 1); _gpAppearanceNext = Time.unscaledTime + GPAppearanceDelay; return; }
            }

            // 与战斗键对应：A=攻击(确认) / LT=防御(随机) / X=必杀(出招表) / B=取消或返回
            if (gp.buttonSouth.wasPressedThisFrame)        ConfirmPlayer(pid);   // A 确认
            else if (gp.leftTrigger.wasPressedThisFrame)   RandomizeFor(pid);    // LT 随机
            else if (gp.buttonWest.wasPressedThisFrame)    ShowMoveListFor(pid); // X 出招表
            else if (gp.buttonEast.wasPressedThisFrame)    CancelOrBack(pid);    // B 取消自己/返回标题
        }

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

            // 只要已经打开，任何再次触发都关闭（不再强依赖 owner 是否相等）
            if (moveListUI.gameObject.activeSelf)
            {
                CloseMoveList();
                return;
            }

            int idx = _highlightIndex[pid] % _fighterList.Count;
            moveListUI.ShowFor(_fighterList[idx], pid);
            _moveListOwnerPid = pid;
        }

        // 出招表是否处于打开状态
        private bool IsMoveListOpen => moveListUI != null && moveListUI.gameObject.activeSelf;

        // 关闭出招表（返回键 / 再按一次出招表键 / 手柄 B）
        private void CloseMoveList()
        {
            if (moveListUI != null) moveListUI.Close();
            _moveListOwnerPid = -1;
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
        private void RebuildGamepadAssignments()
        {
            _padPidOfSlot.Clear();
            _pads.Clear();
            _padNextMove.Clear();

            foreach (var gp in Gamepad.all)
                if (gp != null && gp.added) _pads.Add(gp);

            int padCursor = 0;
            for (int i = 0; i < 4; i++)
            {
                if (!_active[i] || _isCpu[i]) continue;
                if (!SlotUsesGamepad(i)) continue;

                // 手柄不够 → 复用最后一个（保持可操作，只是共享）
                int idx = _pads.Count > 0 ? Mathf.Min(padCursor, _pads.Count - 1) : -1;
                if (idx >= 0)
                {
                    _padPidOfSlot[i] = idx;
                    padCursor++;
                }
            }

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
            foreach (var kv in _padPidOfSlot)
                if (kv.Value == padIndex) return kv.Key;
            return -1;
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
