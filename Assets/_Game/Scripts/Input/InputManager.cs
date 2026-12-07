using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using SuperSmashLike.Core;
using SuperSmashLike.Managers;

// ============================================================
// InputManager — 输入管理器
// 职责：
//   1. 通过 Unity Input System 接收玩家输入（手动订阅，不用 PlayerInput 的 Send Messages）
//   2. 把输入转换成游戏操作，调用 FighterController 的对应方法
//   3. 根据上下文（地面/空中、是否推摇杆、短按/长按）决定使用哪个招式
// 架构位置：Input 层
// 依赖：FighterController（被控对象）、GameManager（暂停）
//
// 工作原理（重要变更记录 2026-08-11）：
//   原方案依赖 PlayerInput 组件的 "Send Messages" 模式。
//   实测发现：PlayerInput 通过 InputUser 关联 actions 资产时，
//   会对整个资产施加 scheme 过滤(asset.bindingMask) + 设备需求过滤，
//   在 pairedDevices=0（scheme 设备需求未满足）时，绑定解析全部失败
//   （解析控件数=0，任何按键无信号）。
//   修复：InputManager 运行时克隆一份独立的 actions 资产（JSON 克隆），
//   完全绕开 InputUser 的污染，手动订阅全部 Action 回调。
//
// 【重点】攻击按键的 4 分支判定顺序敏感，不能随意调换（见 Update 内注释）
// ============================================================
namespace SuperSmashLike.InputSystem
{
    public class InputManager : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Header("References")]
        public FighterController fighterController;  // 要控制的斗士（留空则自动取同物体上的）

        [Header("长按判定")]
        public float longPressThreshold = 0.15f;     // 短按/长按的判定阈值（秒）

        #endregion

        #region 2. 运行时状态

        private PlayerInput playerInput;          // 仅用于获取 actions 资产引用（组件已被禁用）
        private InputActionAsset runtimeActions;  // 运行时克隆的独立资产（InputUser 无法污染）
        private InputBinding _defaultMask;        // 默认绑定掩码（按 playerID 分组）；训练"接管全部设备"后用于还原
        private InputActionMap gameplayMap;       // Gameplay 地图（启用中）

        // 【Q05 修复 2026-12-02】本玩家独占的手柄设备（null = 不独占任何设备）。
        //   两个人都选手柄时，只有靠 asset.devices 独占才能做到"一柄一人"——
        //   仅靠 bindingMask 分组无法区分同一手柄的不同实例。
        private InputDevice _exclusiveDevice;
        private int _gamepadIndex = -1;

        // ---- Action 回调写入的输入状态（在 Update 中消费）----
        public Vector2 MoveInput { get; private set; }    // 移动方向（左摇杆/WASD）
        public bool JumpPressed { get; private set; }     // 跳跃（按下的瞬间）
        public bool AttackPressed { get; private set; }   // 攻击（按下的瞬间）
        public bool SpecialPressed { get; private set; }  // 必杀技（按下的瞬间）
        public bool ShieldHeld { get; private set; }      // 防御（按住/松开）
        public bool GrabPressed { get; private set; }     // 抓取（按下的瞬间）
        // 【死字段·嘲讽未实现】只在 Consume/Reset 里被置 false，无任何消费方。
        //   要做嘲讽：在 FighterController 加 Taunt 状态 + Animator 触发 + 一个嘲讽动画剪辑
        public bool TauntPressed { get; private set; }
        public bool PausePressed { get; private set; }    // 暂停
        public bool AttackHeld { get; private set; }      // 攻击键是否按住（长按判定用）
        public float AttackPressTime { get; private set; }// 攻击按下的时刻

        private Vector2 pendingAttackDir;   // 按下瞬间的方向快照（判定窗期间使用）
        private bool chargePending;         // 是否在等"短按/长按"判定窗

        //特殊攻击蓄力
        private bool specialChargePending;
        private float specialPressTime;
        private Vector2 pendingSpecialDir;

        private float lastDownTapTime = -1f;          // 上次按"下"的时间
        private const float DownDoubleTapWindow = 0.25f;  // 双击判定窗口（可调）
        private bool previousMoveInputY;

        #endregion

        #region 3. Unity 生命周期

        // 【做什么】克隆一份独立的 actions 资产，按 playerID 做输入分组隔离
        // 【注意】必须禁用 PlayerInput 组件 —— 它的 InputUser 关联会污染整个资产
        private void Awake()
        {
            playerInput = GetComponent<PlayerInput>();
            if (fighterController == null)
                fighterController = GetComponent<FighterController>();

            if (playerInput != null)
            {
                // 禁用 PlayerInput：其 InputUser 关联会污染整个资产导致绑定解析失败（根因）
                playerInput.enabled = false;

                // JSON 克隆独立资产：与 InputUser 完全隔离
                if (playerInput.actions != null)
                {
                    runtimeActions = ScriptableObject.CreateInstance<InputActionAsset>();
                    runtimeActions.LoadFromJson(playerInput.actions.ToJson());

                    // 双人输入隔离（2026-08-17）：
                    // 克隆资产默认包含全部绑定（P1键盘区 + P2键盘区 + 手柄），
                    // 不加 bindingMask 时两套 InputManager 都响应所有按键 → 双人同输入 Bug。
                    // 按 playerID 只保留本玩家的 control scheme 组。
                    int pid = fighterController != null ? fighterController.playerID : 0;

                    // 【M18·缺口1】分区按"人类序号"给：第 1 个人类 = 键盘P1区，
                    //   第 2 个人类 = 键盘P2区 + 手柄。槽位可空后 pid 与人类序号不再一致
                    //   （例如 [空位, 玩家, 空位, 玩家]），按 pid 硬编码会分错键位。
                    //   Awake 阶段 GameManager 可能还没就绪，取不到时退回旧行为。
                    var gmAwake = GameManager.Instance;
                    int humanRank = gmAwake != null ? gmAwake.HumanRankOf(pid) : pid;
                    if (gmAwake == null) humanRank = pid;

                    string kbGroup = humanRank == 0 ? "KeyboardP1"
                                   : humanRank == 1 ? "KeyboardP2"
                                   : "Gamepad";
                    bool mobile = SuperSmashLike.UI.MobileTouchControls.Active;
                    _defaultMask = InputBinding.MaskByGroups(RankMaskGroups(humanRank, mobile));
                    runtimeActions.bindingMask = _defaultMask;
                    // M8-D3：初始化重绑定服务（master 克隆 + 应用已存覆盖），
                    // 再把已存的按键覆盖应用到本运行时资产（空 JSON 时为 no-op）
                    SuperSmashLike.InputSystem.InputRebindService.Initialize(playerInput.actions);
                    SuperSmashLike.InputSystem.InputRebindService.ApplyTo(runtimeActions);

                    if (SmashDebug.IsOn(DebugChannel.Input))
                        SmashDebug.Log(DebugChannel.Input, $"输入分组隔离: playerID={pid} → {kbGroup}");
                }
            }

            if (SmashDebug.IsOn(DebugChannel.Input))
                SmashDebug.Log(DebugChannel.Input,
                    $"初始化 | PlayerInput: {(playerInput != null ? "已找到(已禁用)" : "缺失")} | " +
                    $"克隆资产: {(runtimeActions != null ? "OK" : "失败!")} | " +
                    $"FighterController: {(fighterController != null ? "已找到" : "缺失!")}");
        }

        // 【做什么】按 GameManager 里的"每玩家操作方式"设置本 InputManager 的绑定掩码
        //   GameManager.Awake 保证在所有 Start 之前 → 这里读 Instance 一定就绪
        //   单人（playerCount<=1）：P1 同时接受 键盘P1 + 键盘P2 + 手柄
        // 【Q05 修复 2026-12-02】多人时不再按"人类序号"硬编码设备，
        //   改为走 PlayerInputBinding.Resolve：选手柄的玩家按顺序各自独占一个物理手柄。
        private void Start()
        {
            var gm = GameManager.Instance;
            if (gm == null) return;

            int pid = fighterController != null ? fighterController.playerID : 0;

            // 【M18·缺口1】单人判定改用"人类序号"：只有 1 个人类时，他同时接受
            //   键盘P1区 / 键盘P2区 / 手柄（与旧行为一致，但不再假设那个人一定是 pid 0）。
            int rank = gm.HumanRankOf(pid);
            if (gm.playerCount <= 1 && rank == 0)
            {
                SetOwnAllSchemes(true);   // 单人：两种操作方式都可以
                return;
            }

            ApplyPlayerBinding();

            // 【Q11】首次应用后再兜底重算一次：
            //   Start 可能早于 Input System 完成全部设备的登记（尤其真机双柄同插），
            //   下一帧再解析一次能覆盖这个窗口；ApplyPlayerBinding 幂等，多跑无害。
            if (_deferredRebind == null) _deferredRebind = StartCoroutine(RebindNextFrame());
        }

        private Coroutine _deferredRebind;

        // ============================================================
        // 【Q11 修复 2026-12-05】双手柄串位 / 只对 P2 生效的根因与修法
        // ------------------------------------------------------------
        // 现象：两把实体手柄都只控制 P2，P1 一个键都收不到。
        // 根因（三条叠加，缺一不可）：
        //   ① **设备枚举时序**：InputManager.Start 里读 Gamepad.all 时，
        //      Input System 可能还没把第 2 台手柄注册进来（真机热插拔尤其明显），
        //      Resolve 于是只看到 1 台 → 两个手柄玩家都退化到 Gamepad.all[0]
        //      → 同一柄同时驱动两人（degraded=true 的警告被淹没在日志里）。
        //   ② **没有设备变动重解析**：即使之后第 2 台手柄上线，本组件的
        //      runtimeActions.devices 仍是旧值，永远停在"共享第 1 柄"。
        //   ③ **设备池过滤不一致**：选人页用 `gp != null && gp.added` 过滤，
        //      这里直接 `new List<Gamepad>(Gamepad.all)` —— 手机/编辑器残留的
        //      未 added 虚拟手柄会被算进池子，把真实手柄的序号整体推后。
        // 修法：
        //   · 统一设备池收集（CollectGamepads，与选人页同判据）；
        //   · 订阅 UnityEngine.InputSystem.InputSystem.onDeviceChange，手柄增减后延时一帧重解析
        //     （等 Input System 完成内部登记）；
        //   · Start 里首次应用后，下一帧再兜底重算一次（覆盖"Start 太早"的情况）。
        // ============================================================

        /// <summary>按与选人页相同的判据收集可用手柄（Q11 统一设备池）。</summary>
        public static List<Gamepad> CollectGamepads()
        {
            var list = new List<Gamepad>(4);
            foreach (var gp in Gamepad.all)
                if (gp != null && gp.added) list.Add(gp);
            return list;
        }

        /// <summary>本组件当前独占的物理手柄（null = 未独占）；供验证工具读取。</summary>
        public InputDevice ExclusiveDevice => _exclusiveDevice;
        /// <summary>本组件认领的手柄序号（-1 = 未认领）。</summary>
        public int GamepadIndex => _gamepadIndex;


        // 【做什么】按「本局玩家配置」解析并应用本玩家的绑定（Q05 修复的唯一入口）
        // 【重点】必须在 GameManager 的 slotKinds / playerDevice 都写完之后调用；
        //   任何"改了设备配置"的路径（主菜单开局、重启一局）都应重新触发一次。
        public void ApplyPlayerBinding()
        {
            if (runtimeActions == null) return;

            var gm = GameManager.Instance;
            if (gm == null) return;

            int pid = fighterController != null ? fighterController.playerID : 0;
            bool mobile = SuperSmashLike.UI.MobileTouchControls.Active;

            _exclusiveDevice = null;
            _gamepadIndex = -1;

            bool soloAll = gm.playerCount <= 1 && gm.HumanRankOf(pid) == 0;
            if (soloAll)
            {
                SetOwnAllSchemes(true);
                return;
            }

            int device = gm.GetDeviceForPlayer(pid);

            // 【Q05 核心】统一走 PlayerInputBinding.Resolve（纯函数，可单测），
            //   由它决定「要匹配的分组」与「要独占的物理手柄」：
            //   · 第 N 个选手柄的玩家 → 独占 Gamepad.all[N]（一柄一人）
            //   · 手柄不够 / 一台都没有 → 退化，不与他人抢同一套键
            var humans = gm.HumanPids;
            var resolveIds = new List<int>(humans.Count);
            for (int i = 0; i < humans.Count; i++)
            {
                if (gm.IsHumanSlot(humans[i])) resolveIds.Add(humans[i]);
            }

            var pads = CollectGamepads();   // 【Q11】统一判据，排除未登记的虚拟手柄
            var bindings = PlayerInputBinding.Resolve(
                resolveIds,
                p => gm.GetDeviceForPlayer(p),
                pads,
                mobile);

            string[] groups;
            if (bindings.TryGetValue(pid, out var pb))
            {
                groups = pb.groups;
                _exclusiveDevice = pb.exclusiveDevice;
                _gamepadIndex = pb.gamepadIndex;

                if (pb.degraded && device == 2)
                {
                    Debug.LogWarning(
                        $"[InputManager] P{pid + 1} 选了手柄，但手柄数量不足" +
                        $"（本局共 {pads.Count} 台）→ 已退化分配，避免与其他玩家抢键。");
                }
            }
            else
            {
                groups = PlayerInputBinding.GroupsForDevice(device, mobile);
            }

            _defaultMask = InputBinding.MaskByGroups(groups);
            runtimeActions.bindingMask = _defaultMask;

            // 【Q05 核心】把资产限制到独占设备：
            //   InputActionAsset.devices 非空时，所有绑定只在这一台设备上解析。
            //   这正是"一柄一人"唯一可行的官方手段（bindingMask 只能按分组过滤，分不出实例）。
            //
            // 【Q36 修复 2026-12-07】**必须写成 if/else，不能用三元表达式**
            //   根因：`devices` 的类型是 `ReadOnlyArray<InputDevice>?`（可空）。
            //   三元表达式的两个分支类型会被统一成 `InputDevice[]`，
            //   于是 `: null` 被隐式转换成了"包装一个 null 数组的 ReadOnlyArray"——
            //   `HasValue == true`、`Count == 0`，**不是** null。
            //   后果：asset 认为"设备列表已限定，且里面一台都没有"→ 所有绑定解析出 0 个控件
            //   → 键盘和手柄**同时**全灭（表现为"战斗里角色完全不动，但 UI 还能操作"）。
            //   触发条件：多人局里只要有任何一个玩家没有独占手柄（键盘玩家、手柄不够退化、
            //   真机手柄未被 Input System 枚举），该玩家就会踩到；单人局走 SetOwnAllSchemes
            //   不经过这里，所以单人一直是好的。
            if (_exclusiveDevice != null)
                runtimeActions.devices = new InputDevice[] { _exclusiveDevice };
            else
                runtimeActions.devices = null;   // 朴素 null 才是"不限制设备"

            if (gameplayMap != null) { gameplayMap.Disable(); gameplayMap.Enable(); }

            if (SmashDebug.IsOn(DebugChannel.Input))
                SmashDebug.Log(DebugChannel.Input,
                    $"[InputManager] 绑定应用 pid={pid} device={device} pad={_gamepadIndex} " +
                    $"独占={(_exclusiveDevice != null ? _exclusiveDevice.name : "无")}");
        }

        // ============================================================
        // 【Q11】设备变动后重解析绑定
        // ------------------------------------------------------------
        // 为什么必须做：真机双手柄常常是"开局时第 2 台还没枚举完"，
        //   此时 Resolve 只能看到 1 台 → 两人抢同一柄。
        //   InputSystem 把设备真正登记进来是在随后的帧里，所以这里
        //   收到 onDeviceChange 后**延后一帧**再 ApplyPlayerBinding（等登记完成）。
        // 注意：必须用 unscaled 协程；暂停菜单里也要能自愈。
        // ============================================================
        private bool _deviceRebindPending;

        private void HandleDeviceChange(InputDevice device, InputDeviceChange change)
        {
            // 只关心手柄的增删/重新启用；键盘变化不影响"一柄一人"的分配
            if (!(device is Gamepad)) return;

            if (change != InputDeviceChange.Added &&
                change != InputDeviceChange.Removed &&
                change != InputDeviceChange.Enabled &&
                change != InputDeviceChange.Disabled) return;

            if (_deviceRebindPending) return;
            _deviceRebindPending = true;

            if (isActiveAndEnabled) StartCoroutine(RebindNextFrame());
        }

        private System.Collections.IEnumerator RebindNextFrame()
        {
            // 等一帧：让 Input System 完成新设备的内部登记，再读 Gamepad.all
            yield return null;
            _deviceRebindPending = false;

            if (!isActiveAndEnabled) yield break;
            ApplyPlayerBinding();
        }

        // 【做什么】按操作方式（0=键盘P1区 1=键盘P2区 2=手柄）设掩码
        // 【保留】旧接口，内部转到 ApplyPlayerBinding（设备独占逻辑在新方法里）
        public void SetMaskByDevice(int device)
        {
            ApplyPlayerBinding();
        }

        // ============================================================
        // 【M26】掩码决策收敛为纯函数，便于不依赖场景/设备做单测
        // ============================================================

        /// <summary>
        /// 按"操作方式"算掩码分组。
        /// device：0=键盘P1区 1=键盘P2区 2=手柄。
        /// 【手机】虚拟按键在数据上就是一个 Gamepad 设备，全屏只有一套键，
        ///        所以任何键盘区都要并上 Gamepad 组，否则手机上分到键盘区的人没有输入。
        /// </summary>
        public static string[] DeviceMaskGroups(int device, bool mobile)
        {
            string kb = device == 1 ? "KeyboardP2" : "KeyboardP1";
            if (device == 2) return new[] { "Gamepad" };
            return mobile ? new[] { kb, "Gamepad" } : new[] { kb };
        }

        /// <summary>
        /// 按"人类序号"算掩码分组（Awake 阶段用；此时 GameManager 可能还没就绪）。
        /// 【手柄归属】桌面端给第 2 个人类（P2 用键盘P2区 + 手柄）；
        ///   【手机】只有一个虚拟手柄，且 2P 没有独立虚拟键 → 只给第 1 个人类，
        ///   避免两个 InputManager 抢同一个 Gamepad 设备。
        /// 第 3 个及以后的人类没有独占设备，退回 Gamepad 组（历史上就是这么快）。
        /// </summary>
        public static string[] RankMaskGroups(int humanRank, bool mobile)
        {
            string kbGroup = humanRank == 0 ? "KeyboardP1"
                           : humanRank == 1 ? "KeyboardP2"
                           : "Gamepad";
            bool ownsGamepad = mobile ? (humanRank == 0) : (humanRank == 1);
            return ownsGamepad ? new[] { kbGroup, "Gamepad" } : new[] { kbGroup };
        }

        // 【做什么】训练/单人模式：让本 InputManager 接管全部设备方案
        //   （键盘 P1 + 键盘 P2 方向键/小键盘 + 手柄），保证训练时玩家用任何设备都能操作 P1
        // 【注意】P2 在训练里是 CPU（其 InputManager 被禁用），故不会与 P1 抢输入
        public void SetOwnAllSchemes(bool own)
        {
            if (runtimeActions == null) return;
            // 【M26】补上 KeyboardP2：单人时方向键 + 小键盘也能操作（主人 11-29 需求）。
            // 【为什么不用再担心 Escape 重复解析】InputBinding.Matches 的组匹配是
            //   "两个分组串有任一交集即通过"（CharacterSeparatedListsHaveAtLeastOneCommonElement），
            //   一条绑定同时标 ;KeyboardP1;KeyboardP2 只会解析成一个控件，不会报两次。
            runtimeActions.bindingMask = own
                ? InputBinding.MaskByGroups("KeyboardP1", "KeyboardP2", "Gamepad")
                : _defaultMask;

            // 单人接管全部设备时清掉独占限制（否则会把自己锁在某一台手柄上）
            if (own) runtimeActions.devices = null;

            // 强制重新解析绑定：asset 级 mask 变更后需重开地图才会生效
            if (gameplayMap != null)
            {
                gameplayMap.Disable();
                gameplayMap.Enable();
            }

            if (SmashDebug.IsOn(DebugChannel.Input))
                SmashDebug.Log(DebugChannel.Input,
                    $"[InputManager] ownAll={own} playerID={(fighterController != null ? fighterController.playerID : -1)}");
        }

        // 【做什么】订阅全部 Action 回调并启用 Gameplay 地图
        // 【注意】Button 类型用 started 捕获"按下瞬间"，canceled 捕获"松开"
        private void OnEnable()
        {
            if (runtimeActions == null) return;

            gameplayMap = runtimeActions.FindActionMap("Gameplay");
            if (gameplayMap == null)
            {
                Debug.LogError("[InputManager] 找不到 Gameplay ActionMap！", this);
                return;
            }

            gameplayMap.FindAction("Move").performed += OnMoveCtx;
            gameplayMap.FindAction("Move").canceled += OnMoveCtx;
            gameplayMap.FindAction("Jump").started += OnJumpCtx;
            gameplayMap.FindAction("Attack").started += OnAttackCtx;
            gameplayMap.FindAction("Attack").canceled += OnAttackCancelCtx;
            gameplayMap.FindAction("Special").started += OnSpecialCtx;
            gameplayMap.FindAction("Special").canceled += OnSpecialCtx;
            gameplayMap.FindAction("Shield").started += OnShieldStartCtx;
            gameplayMap.FindAction("Shield").canceled += OnShieldCancelCtx;
            gameplayMap.FindAction("Grab").started += OnGrabCtx;
            gameplayMap.FindAction("Taunt").started += OnTauntCtx;
            // 暂停键对双方开放（2026-10-12）：P1 用键盘 Escape，P2 用手柄 Start（或键盘 Escape）。
            // Escape 同属 KeyboardP1/KeyboardP2 两组 → 两个 InputManager 都会收到，
            // 交给 OnPauseCtx 里的极短冷却去重，避免"暂停→立即恢复"。
            gameplayMap.FindAction("Pause").started += OnPauseCtx;

            // M8-D3：重绑定/恢复默认后重新应用覆盖并重启地图（与 OnDisable 对称退订）
            InputRebindService.OnOverridesChanged += HandleOverridesChanged;

            // 【Q11】手柄增减后重解析绑定（真机热插拔 / 开局枚举未完成的自愈）
            UnityEngine.InputSystem.InputSystem.onDeviceChange += HandleDeviceChange;

            gameplayMap.Enable();

            if (SmashDebug.IsOn(DebugChannel.Input))
            {
                var move = gameplayMap.FindAction("Move");
                SmashDebug.Log(DebugChannel.Input, $"输入就绪 | 移动控件数: {move.controls.Count}");
            }
        }

        // 【做什么】退订全部回调并禁用地图（订阅/退订必须严格对称）
        private void OnDisable()
        {
            if (gameplayMap == null) return;

            gameplayMap.FindAction("Move").performed -= OnMoveCtx;
            gameplayMap.FindAction("Move").canceled -= OnMoveCtx;
            gameplayMap.FindAction("Jump").started -= OnJumpCtx;
            gameplayMap.FindAction("Attack").started -= OnAttackCtx;
            gameplayMap.FindAction("Attack").canceled -= OnAttackCancelCtx;
            gameplayMap.FindAction("Special").started -= OnSpecialCtx;
            gameplayMap.FindAction("Special").canceled -= OnSpecialCtx;
            gameplayMap.FindAction("Shield").started -= OnShieldStartCtx;
            gameplayMap.FindAction("Shield").canceled -= OnShieldCancelCtx;
            gameplayMap.FindAction("Grab").started -= OnGrabCtx;
            gameplayMap.FindAction("Taunt").started -= OnTauntCtx;
            gameplayMap.FindAction("Pause").started -= OnPauseCtx;
            InputRebindService.OnOverridesChanged -= HandleOverridesChanged;
            UnityEngine.InputSystem.InputSystem.onDeviceChange -= HandleDeviceChange;

            gameplayMap.Disable();
        }

        // 【做什么】重绑定覆盖变化后：把新覆盖应用到本运行时资产并重启地图强制重新解析
        // 【注意】Disable/Enable 不影响已订阅的 Action 回调，只刷新绑定解析结果
        private void HandleOverridesChanged()
        {
            if (runtimeActions == null) return;
            InputRebindService.ApplyTo(runtimeActions);
            if (gameplayMap != null) { gameplayMap.Disable(); gameplayMap.Enable(); }
        }

        #endregion

        #region 4. Action 回调（只写字段，不做决策）

        private void OnMoveCtx(InputAction.CallbackContext ctx)
        {
            MoveInput = ctx.ReadValue<Vector2>();
        }

        private void OnJumpCtx(InputAction.CallbackContext ctx)
        {
            JumpPressed = true;
        }

        private void OnAttackCtx(InputAction.CallbackContext ctx)
        {
            AttackPressed = true;
            AttackHeld = true;
            AttackPressTime = Time.time;
        }

        private void OnAttackCancelCtx(InputAction.CallbackContext ctx)
        {
            AttackHeld = false;   // 松手瞬间
        }

        private void OnSpecialCtx(InputAction.CallbackContext ctx)
        {
            if (ctx.started)
            {
                specialPressTime = Time.time;
                pendingSpecialDir = MoveInput;  // 快照方向
                specialChargePending = true;
            }
            else if (ctx.canceled && specialChargePending)
            {
                float held = Time.time - specialPressTime;
                bool isLongPress = held >= longPressThreshold;
                // 注入到 FighterController（或直接写招式数据的 spawnOffset 缩放因子）
                fighterController.TrySpecial(GetContextualSpecial(pendingSpecialDir), isLongPress);
                specialChargePending = false;
            }
        }

        private void OnShieldStartCtx(InputAction.CallbackContext ctx)
        {
            ShieldHeld = true;
        }

        private void OnShieldCancelCtx(InputAction.CallbackContext ctx)
        {
            ShieldHeld = false;
        }

        private void OnGrabCtx(InputAction.CallbackContext ctx)
        {
            GrabPressed = true;
        }

        private void OnTauntCtx(InputAction.CallbackContext ctx)
        {
            TauntPressed = true;   // 当前无消费方（嘲讽功能未实现）
        }

        // 【做什么】暂停/恢复切换
        // 【Q34 2026-12-05】本回调**已停用**：暂停热键统一由 `GameManager.TickPauseHotkey` 轮询。
        //   【为什么撤掉这条通道】动作回调依赖 InputSystem 的 update 时机，且在
        //   "Paused → Battle" 切换那一帧容易被吞；更关键的是**双人键盘时 Esc 同属
        //   KeyboardP1/KeyboardP2 两组**，两个 InputManager 各收一次，只能靠 GameManager 的
        //   静态冷却去重 —— 一旦冷却被跨会话静态污染，这条通道就整体失效。
        //   轮询方案只有一个 bool 边沿，不依赖任何订阅生命周期。
        // 【保留方法】避免改动 OnEnable/OnDisable 的订阅结构（后续要恢复只需改方法体）。
        private void OnPauseCtx(InputAction.CallbackContext ctx)
        {
            // 停用：见上方注释。
        }

        #endregion

        #region 5. 每帧消费输入 → 调用 FighterController

        // 【做什么】把本帧暂存的输入意图转成具体动作
        // 【注意】攻击分支的顺序敏感，见下方注释
        private void Update()
        {
            if (fighterController == null) return;

            // 【修复】只在 Battle 且非"重生锁定"时才消费游戏输入；
            // 暂停/标题/选人/结算一律清 latch 并早退（Update 不受 timeScale 影响）
            bool playable = GameManager.Instance != null
                          && GameManager.Instance.IsCombatState(true)
                          && MatchManager.Instance != null
                          && MatchManager.Instance.IsMatchActive;   // 倒计时期间 false → 不能动

            if (!playable || fighterController.IsRespawnLocked)   // ← IsRespawnLocked 见问题2
            {
                ClearLatchedInput();
                return;
            }

            // ===== 1. 移动方向（无条件写入，Grab/Grabbed 状态下也要有值）=====
            fighterController.MoveInput = MoveInput;

            // ===== 落穿：双击下（两次按下的 rising edge 间隔 < 窗口）=====
            bool downNow = MoveInput.y < -0.5f;
            bool downJustPressed = downNow && !previousMoveInputY;
            previousMoveInputY = downNow;

            if (downJustPressed)
            {
                if (Time.time - lastDownTapTime <= DownDoubleTapWindow)
                {
                    if (fighterController.IsGrounded)
                        fighterController.DropThroughPlatform();
                    lastDownTapTime = -1f;   // 消费掉，防三连下误触发
                }
                else
                {
                    lastDownTapTime = Time.time;
                }
            }

            // ===== 2. 跳跃（按下的瞬间处理一次）=====
            if (JumpPressed)
            {
                fighterController.TryJump();
                JumpPressed = false;
            }

            // ===== 3. 攻击（4 分支，顺序敏感）=====
            if (AttackPressed)
            {
                FighterState st = fighterController.StateMachine.CurrentState;

                // ① 被抓中：攻击键 = 挣扎
                if (st == FighterState.Grabbed)
                {
                    fighterController.OnMashGrabEscape();
                    chargePending = false;      // 顺手取消可能残留的判定窗
                }
                // ② 抓取中：攻击键 = 投掷
                //    必须走这里，绝不能掉进下面的判定窗 —— 否则长按会触发 StartCharge，
                //    把 Grab 状态顶成 Attack，导致投掷失效 + 双方死锁。
                //    传什么 AttackData 无所谓：TryAttack 开头会拦截 grabTarget 并执行 PerformThrow。
                else if (st == FighterState.Grab)
                {
                    AttackPressed = false;
                }
                // ③ 空中 / 地面无方向 → 立即出招，零延迟
                else if (fighterController.StateMachine.IsInAir()
                         || (Mathf.Abs(MoveInput.x) <= 0.5f && Mathf.Abs(MoveInput.y) <= 0.5f))
                {
                    AttackData attack = GetImmediateAttack();
                    if (attack != null) fighterController.TryAttack(attack);
                }
                // ④ 地面 + 有方向 → 进入判定窗（等 0.15s 区分短按/长按）
                else
                {
                    pendingAttackDir = MoveInput;   // 方向快照！以按下瞬间为准
                    chargePending = true;
                }

                AttackPressed = false;   // 消费
            }

            // ===== 4. 短按/长按判定窗 =====
            if (chargePending)
            {
                float held = Time.time - AttackPressTime;
                if (held >= longPressThreshold)
                {
                    chargePending = false;
                    fighterController.StartCharge(GetSmashAttack(pendingAttackDir));   // 长按 → 蓄力
                }
                else if (!AttackHeld)
                {
                    chargePending = false;
                    fighterController.TryAttack(GetTiltAttack(pendingAttackDir));      // 短按 → 强攻击
                }
                // 都不到 → 继续等
            }

            // ===== 5. 蓄力中松手 → 释放 =====
            if (fighterController.isCharging && !AttackHeld)
                fighterController.ReleaseCharge();

            //// ===== 6. 特殊攻击 =====
            //if (SpecialPressed)
            //{
            //    fighterController.TrySpecial(GetContextualSpecial(pendingSpecialDir));
            //    SpecialPressed = false;
            //}

            // ===== 7. 抓取（按下的瞬间处理一次）=====
            if (GrabPressed)
            {
                FighterState st = fighterController.StateMachine.CurrentState;
                if (st == FighterState.Grab && fighterController.grabTarget != null)
                {
                    // 已抓住人 → 按抓取键 = 投掷（方向由当前摇杆决定）
                    fighterController.TryAttack(fighterController.fighterData.jab1);
                }
                else
                {
                    fighterController.TryGrab();
                }
                GrabPressed = false;
            }

            // ===== 8. 防御与受身（按住/松开，每帧同步）=====
            fighterController.SetShielding(ShieldHeld);
            fighterController.TechInputHeld = ShieldHeld;   // 受身输入复用护盾键
        }

        #endregion

        #region 6. 招式选择工具

        // 【做什么】立即攻击：空中（四向 + 空 N）/ 地面无方向（jab）—— 零延迟路径
        // 【注意】空中方向判定必须用"当前 MoveInput"（空中没有判定窗，按下即出）
        private AttackData GetImmediateAttack()
        {
            if (fighterController.fighterData == null) return null;

            // 空中攻击（方向决定招式）
            if (fighterController.StateMachine.IsInAir())
            {
                if (MoveInput.y > 0.5f) return fighterController.fighterData.aerialUp;
                if (MoveInput.y < -0.5f) return fighterController.fighterData.aerialDown;
                if (Mathf.Abs(MoveInput.x) > 0.5f)
                    return MoveInput.x > 0
                        ? fighterController.fighterData.aerialForward
                        : fighterController.fighterData.aerialBack;
                return fighterController.fighterData.aerialNeutral;
            }

            // 地面无方向 → 轻击
            return fighterController.fighterData.jab1;
        }

        // 【做什么】短按 → tilt（强攻击）
        // 【参数】dir = 按下瞬间的方向快照
        private AttackData GetTiltAttack(Vector2 dir)
        {
            if (Mathf.Abs(dir.y) > 0.5f)
                return dir.y > 0 ? fighterController.fighterData.tiltUp
                                 : fighterController.fighterData.tiltDown;
            return fighterController.fighterData.tiltSide;   // 横向（前/后同招）
        }

        // 【做什么】长按 → smash（蓄力基值）
        // 【参数】dir = 按下瞬间的方向快照
        private AttackData GetSmashAttack(Vector2 dir)
        {
            if (Mathf.Abs(dir.y) > 0.5f)
                return dir.y > 0 ? fighterController.fighterData.smashUp
                                 : fighterController.fighterData.smashDown;
            return fighterController.fighterData.smashSide;
        }

        // 【做什么】必杀技按方向选招（前/后共用同一招）
        private AttackData GetContextualSpecial(Vector2 dir)
        {
            if (Mathf.Abs(dir.y) > 0.5f)
                return dir.y > 0 ? fighterController.fighterData.specialUp
                                 : fighterController.fighterData.specialDown;
            if (Mathf.Abs(dir.x) > 0.5f)
                return fighterController.fighterData.specialSide;
            return fighterController.fighterData.specialNeutral;
        }

        #endregion

        // 【做什么】清掉所有一次性 latch + 方向，防"非战斗期按的键"在进战斗/解锁瞬间爆发
        private void ClearLatchedInput()
        {
            JumpPressed = false;
            AttackPressed = false;
            SpecialPressed = false;
            GrabPressed = false;
            TauntPressed = false;
            chargePending = false;
            specialChargePending = false;
            pendingAttackDir = Vector2.zero;
            pendingSpecialDir = Vector2.zero;
            previousMoveInputY = false;
            fighterController.MoveInput = Vector2.zero;   // 不给方向 → 不转身
        }
    }
}
