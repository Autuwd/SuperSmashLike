using UnityEngine;
using System.Collections.Generic;
using SuperSmashLike.Managers;
using SuperSmashLike.Stage;

// ============================================================
// GameManager — 全局游戏状态管理器（单例）
// 职责：
//   1. 管理整个游戏的生命周期状态（标题→选人→战斗→结算）
//   2. 持有所有活跃的 FighterController 引用列表
//   3. 持有全局游戏规则配置（GameSettings）
// 架构位置：Core 层的最顶层，所有模块通过 GameManager.Instance 访问
// ============================================================
namespace SuperSmashLike.Core
{
    // 游戏流程状态枚举
    // 场景流转: Boot → Title → CharacterSelect → StageSelect → RuleSelect → Battle → Result
    public enum GameState
    {
        Boot,              // 启动/加载界面
        Title,             // 标题画面
        CharacterSelect,   // 选人界面（多人依次选择）
        StageSelect,       // 地图选择界面（单人流程 · M4-D2）
        RuleSelect,        // 规则选择界面（单人流程 · M4-D3）
        Battle,            // 战斗中（核心玩法进行中）
        Paused,            // 暂停（Time.timeScale = 0）
        Result,            // 结算画面（显示排名/统计数据）
        Training,          // 训练模式
    }

    public class GameManager : MonoBehaviour
    {
        // 单例模式：整个游戏生命周期只有一个 GameManager
        // 通过 GameManager.Instance 全局访问
        public static GameManager Instance { get; private set; }

        [Header("References")]
        public GameSettings gameSettings;   // 从 Unity Inspector 拖入的全局规则配置资产
        public GameObject fighterPrefab;    // 斗士角色的预制体模板

        [Header("Debug")]
        public DebugSettings debugSettings;   // 调试开关配置资产（拖入 DS_Debug.asset）
        public bool skipToBattle;           // 调试用：勾选后跳过菜单直接进入战斗

        [Header("Players / Devices")]
        [Tooltip("人类玩家数量（由 slotKinds 推导，供旧代码读取）")]
        public int playerCount = 1;
        [Tooltip("AI 数量（由 slotKinds 推导，供旧代码读取）")]
        public int aiCount = 1;
        [Tooltip("每个玩家的操作方式：0=键盘P1区  1=键盘P2区  2=手柄")]
        public int[] playerDevice = { 0, 2, 0, 2 };

        // ============================================================
        // 【M18·缺口1】逐槽位类型：玩家 / CPU / 空位
        // ------------------------------------------------------------
        // 【做什么】把"人数 + AI 数量"两个总数，升级成"每个槽位分别是什么"。
        //   槽位下标 == playerID，顺序即 HUD / 出生点 / 统计的下标，不允许重排。
        // 【为什么这样存】原有代码（HUD、伤害显示、受伤统计）全部按 pid 做数组下标，
        //   若把空位从中间挪走重排，等于全工程改口径。保留"槽位固定、类型可空"最安全。
        // 【兼容】playerCount / aiCount 仍保留，但改为本数组的派生值：
        //   任何改动 slotKinds 的地方都要调用 SyncCountsFromSlots()。
        // ============================================================
        public enum SlotKind
        {
            Empty = 0,   // 空位：不生成斗士、不占 HUD
            Human = 1,   // 玩家：接人类输入
            Cpu = 2,     // CPU：接 AI
        }

        [Tooltip("4 个槽位分别是什么（下标 = playerID）。默认 P1 玩家 + CPU1，其余空位")]
        public SlotKind[] slotKinds = { SlotKind.Human, SlotKind.Cpu, SlotKind.Empty, SlotKind.Empty };

        // 【做什么】当前槽位里人类玩家的 playerID 列表（顺序即 P1/P2… 的显示顺序）
        public readonly List<int> HumanPids = new List<int>(4);

        // 【做什么】当前槽位里 CPU 的 playerID 列表
        public readonly List<int> CpuPids = new List<int>(4);

        // 【做什么】当前槽位里"有单位"的 playerID 列表（人类 + CPU，跳过空位）
        public readonly List<int> ActivePids = new List<int>(4);

        // 【做什么】把 playerCount / aiCount 从 slotKinds 重新推导，并刷新三个 pid 列表
        // 【调用时机】主菜单改槽位类型、赛事模式写人数、载入默认配置之后都必须调一次
        public void SyncCountsFromSlots()
        {
            if (slotKinds == null || slotKinds.Length < 4)
            {
                var fixedArr = new SlotKind[4];
                if (slotKinds != null)
                    System.Array.Copy(slotKinds, fixedArr, Mathf.Min(slotKinds.Length, 4));
                slotKinds = fixedArr;
            }

            HumanPids.Clear();
            CpuPids.Clear();
            ActivePids.Clear();

            int humans = 0;
            int cpus = 0;
            for (int i = 0; i < 4; i++)
            {
                if (slotKinds[i] == SlotKind.Human) { humans++; HumanPids.Add(i); ActivePids.Add(i); }
                else if (slotKinds[i] == SlotKind.Cpu) { cpus++; CpuPids.Add(i); ActivePids.Add(i); }
                else slotKinds[i] = SlotKind.Empty;
            }

            playerCount = humans;
            aiCount = cpus;
        }

        // 【做什么】把旧的"人数 + AI 数量"写法翻译成槽位类型（人类占前 N 槽，CPU 紧随其后）
        // 【为什么保留】赛事模式 / 旧存档 / 训练流程仍在写 playerCount / aiCount，
        //   统一走这里翻译，避免两套口径各写一半。
        public void ApplyCountsToSlots(int humans, int cpus)
        {
            humans = Mathf.Clamp(humans, 0, 4);
            cpus = Mathf.Clamp(cpus, 0, 4 - humans);

            if (slotKinds == null || slotKinds.Length < 4) slotKinds = new SlotKind[4];
            for (int i = 0; i < 4; i++)
                slotKinds[i] = i < humans ? SlotKind.Human
                              : (i < humans + cpus ? SlotKind.Cpu : SlotKind.Empty);

            SyncCountsFromSlots();
        }

        // 【做什么】pid 是否是人类槽（空位 / CPU 返回 false）
        public bool IsHumanSlot(int pid)
            => slotKinds != null && pid >= 0 && pid < 4 && slotKinds[pid] == SlotKind.Human;

        // 【做什么】pid 是否是有单位的槽（人类或 CPU）
        public bool IsSlotOccupied(int pid)
            => slotKinds != null && pid >= 0 && pid < 4 && slotKinds[pid] != SlotKind.Empty;

        // ============================================================
        // 【M18·缺口1】人类"第几个" ≠ pid
        // ------------------------------------------------------------
        // 【为什么】槽位可空后，pid 0..3 里哪些是人类是任意的。输入分配 / 标签 / 统计
        //   都按"人类序号"来算：第 1 个人类用键盘P1区，第 2 个人类用键盘P2区 + 手柄，
        //   而不是机械地绑定 pid 0/1。
        // ============================================================

        /// <summary>该槽是人类里的第几个（0 基）；不是人类返回 -1。</summary>
        public int HumanRankOf(int pid)
        {
            if (!IsHumanSlot(pid)) return -1;

            int rank = 0;
            for (int i = 0; i < HumanPids.Count; i++)
            {
                if (HumanPids[i] == pid) return rank;
                rank++;
            }
            return -1;
        }

        /// <summary>按人类序号取槽位 pid（越界返回 -1）。</summary>
        public int HumanPidAt(int rank)
            => (rank >= 0 && rank < HumanPids.Count) ? HumanPids[rank] : -1;

        // 【做什么】取某玩家选定的操作方式（越界回退：P1=键盘P1区 / P2=手柄）
        public int GetDeviceForPlayer(int pid)
            => (pid >= 0 && pid < playerDevice.Length) ? playerDevice[pid] : (pid == 1 ? 2 : 0);

        // ============================================================
        // 【M18·缺口2】出生点随机分配
        // ------------------------------------------------------------
        // 【做什么】每局开始时把"槽位 → 出生点下标"打乱一次，让 4 人位置随机生成。
        // 【为什么放这里】生成时机在 FighterSpawnService 清场之后、逐槽生成之前；
        //   复活路径（MatchManager）也必须读同一份映射，否则复活会跳回旧点。
        // ============================================================
        [System.NonSerialized] public int[] spawnSlotAssignment = { 0, 1, 2, 3 };

        // 【做什么】按给定出生点数量，为当前所有有单位的槽位随机分配互不重复的出生点下标
        // 【注意】空位不参与分配；斗士数量大于出生点数量时按取模回绕（保证每人都有点）
        public void RandomizeSpawnAssignment(int spawnPointCount)
        {
            if (spawnPointCount <= 0) return;

            // 候选下标池 → Fisher-Yates 洗牌
            var pool = new List<int>(spawnPointCount);
            for (int i = 0; i < spawnPointCount; i++) pool.Add(i);
            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }

            if (spawnSlotAssignment == null || spawnSlotAssignment.Length < 4)
                spawnSlotAssignment = new int[4];

            int cursor = 0;
            for (int pid = 0; pid < 4; pid++)
            {
                if (!IsSlotOccupied(pid)) { spawnSlotAssignment[pid] = pid % spawnPointCount; continue; }
                spawnSlotAssignment[pid] = pool[cursor % pool.Count];
                cursor++;
            }
        }

        // 【做什么】取某槽位本局的出生点下标（未随机化时回退到 pid 取模，保持旧行为）
        public int GetSpawnIndexFor(int pid)
        {
            if (spawnSlotAssignment != null && pid >= 0 && pid < spawnSlotAssignment.Length)
                return spawnSlotAssignment[pid];
            return Mathf.Abs(pid);
        }

        [Header("Time Scale")]
        [Tooltip("基础时间缩放（非暂停时生效，用于训练慢动作）")]
        public float baseTimeScale = 1f;

        public float BaseTimeScale
        {
            get => baseTimeScale;
            set => baseTimeScale = Mathf.Clamp(value, 0f, 10f);
        }

        // 【做什么】外部冻结标记：训练菜单打开等非 Paused 状态的冻结置位，ApplyTimeScale 一律尊重
        // 【为什么】时标单一所有权：慢动作 / Hitstop 结束等路径都必须走 ApplyTimeScale，
        //   否则会把菜单要求的 0 覆盖回 BaseTimeScale，出现菜单开着游戏却恢复流动的问题
        public bool externalFreeze;

        // 当前游戏阶段，其他模块通过这个属性来判断能做什么
        public GameState CurrentGameState { get; private set; }

        // 最近一次状态切换所在的帧号。
        // 供各菜单面板在 Update 开头做"同帧输入隔离"：一次按键触发状态切换后，
        // 新启用的面板不会在同一帧再次消费同一个按键，避免 K 一次退两级。
        public int LastStateChangeFrame { get; private set; } = -1;
        public bool StateChangedThisFrame => LastStateChangeFrame == Time.frameCount;

        // 玩家人数（由 activePlayers 列表长度推导）
        public int PlayerCount => activePlayers.Count;

        // 当前场景中所有活跃斗士的只读列表
        // CameraManager 用它来跟踪所有玩家位置
        // MatchManager 用它来判断存活人数
        public List<FighterController> ActivePlayers => activePlayers;

        // 【M11】赛事强制阵容：非空时 FighterSpawnService 优先按它生成，忽略 playerCount/aiCount 与选人结果
        // 【为什么】锦标赛 / 联赛 / 闯关 / 无尽 / 挑战都是"指定对手"的对局，
        //   不能走选人界面；空列表 = 普通对战流程（完全保持既有行为）
        [System.Serializable]
        public class ForcedSlot
        {
            public FighterData fighterData;
            public bool isCpu;
            public int cpuDifficulty = 1;
            public string displayName = "";
        }

        [System.NonSerialized] public List<ForcedSlot> forcedSlots = new();

        // 内部持有的活跃斗士列表（在 Inspector 中只读显示）
        [SerializeField] private List<FighterController> activePlayers = new();

        // 状态变更事件：其他模块监听此事件来做响应
        // 例如：UI 模块监听 → 切换显示对应界面
        public System.Action<GameState> OnGameStateChanged;

        private void Awake()
        {
            // 【必须先做】注入调试配置 —— 其他模块在 Start/Update 里会用到
            // 若未拖入资产，SmashDebug 会视为"全部通道关闭"，只保留 LogError
            SmashDebug.Settings = debugSettings;

            // 单例初始化：如果已有实例则销毁自己
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);  // 场景切换时不销毁

            // 【M18·缺口1】槽位类型是本局一切"人数/分区"的权威来源：
            //   先把 slotKinds 整理成 4 长度并派生 playerCount/aiCount + pid 列表，
            //   后面的 InputManager.Start / 选人界面 / FighterSpawnService 都读派生值。
            SyncCountsFromSlots();

            // 【M8-D5】把「游戏设置页」保存的默认偏好种入本局 GameSettings
            ApplyGameplayDefaultsFromStore();
        }

        // 【做什么】用 SettingsStore 里保存的默认偏好（规则模式 / 命数 / CPU 难度）初始化 GameSettings
        // 【为什么】设置页改的三个默认值原本是"死数据"——只落盘没有任何消费方，
        //   导致"改完默认命数进战斗还是 3 条"。这里在启动时把它种入 GameSettings，
        //   规则选择界面 LoadFromSettings() 随后读到的就是玩家保存的偏好（玩家仍可在该界面临时改）。
        // 【注意】只播种这三个"默认偏好"字段；damageRatio / shieldMaxHP / enableItems 等
        //   每局细项仍由规则界面自行维护，避免覆盖设计上的默认手感。
        private void ApplyGameplayDefaultsFromStore()
        {
            if (gameSettings == null) return;        // 未拖入资产：保持 ScriptableObject 自身值
            if (!SettingsStore.Loaded) return;       // 尚未读盘：不猜值

            var gp = SettingsStore.Data != null ? SettingsStore.Data.gameplay : null;
            if (gp == null) return;

            gameSettings.matchMode = (GameSettings.MatchMode)Mathf.Clamp(gp.defaultMatchMode, 0, 1);
            gameSettings.stockCount = Mathf.Clamp(gp.defaultStock, 1, 3);
            gameSettings.cpuDifficulty = Mathf.Clamp(gp.defaultCpuDifficulty, 0, 3);
        }

        private void Start()
        {
            // 调试模式直接进入战斗，否则从标题画面开始
            if (skipToBattle)
                StartMatch();
            else
                SwitchState(GameState.Title);
        }

        // 切换游戏状态的核心方法，会触发 OnGameStateChanged 事件
        public void SwitchState(GameState newState)
        {
            CurrentGameState = newState;
            LastStateChangeFrame = Time.frameCount;

            // 【Q32】进战斗前清一次僵尸引用：上一局重建斗士留下的已销毁组件若不清，
            //   CameraManager / MatchManager 遍历 ActivePlayers 时会抛 MissingReferenceException。
            if (newState == GameState.Battle) PurgeDestroyedFighters();

            OnGameStateChanged?.Invoke(newState);

            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match, $"GameManager 状态 → {newState}");
        }

        public bool IsCombatState(bool includeTraining = true)
        {
            var s = CurrentGameState;
            return s == GameState.Battle || (includeTraining && s == GameState.Training);
        }

        public void ApplyTimeScale()
        {
            if (CurrentGameState == GameState.Paused || externalFreeze)
            {
                Time.timeScale = 0f;
                return;
            }
            Time.timeScale = BaseTimeScale;
        }

        public void StartMatch()
        {
            // 【Q31】每一局开赛前清一次暂停冷却：静态字段会跨 Play/跨局残留（见 ResetPauseCooldown）
            ResetPauseCooldown();
            PurgeDestroyedFighters();   // 【Q32】开赛前先清掉已销毁的斗士引用
            SwitchState(GameState.Battle);
        }

        // 【做什么】是否请求走"训练流程"（标题→选人→选图→训练，跳过规则选择）
        public bool trainingRequested { get; private set; }

        // 【做什么】从标题进入训练流程：置标记 → 去选人（再选图 → 训练）
        public void RequestTraining()
        {
            trainingRequested = true;
            SwitchState(GameState.CharacterSelect);
        }

        public void CancelTrainingRequest() => trainingRequested = false;

        // 【做什么】是否在"赛事/闯关/无尽"单个场次中。
        // 【为什么】赛事每场都要先复用普通选人界面选本场角色；选完确认后，
        //   不走 StageSelect/RuleSelect，改由 CompetitionManager 直接开本场。
        //   复用 trainingRequested 的成熟模式（置标志 → 去选人 → 按标志分流）。
        public bool competitionMatchRequested { get; private set; }

        // 【做什么】从主菜单 / 赛事推进发起一场赛事对局：置标志 → 去选人界面
        public void RequestCompetitionMatch()
        {
            competitionMatchRequested = true;
            CancelTrainingRequest();   // 互斥：训练与赛事单场不并存
            SwitchState(GameState.CharacterSelect);
        }

        public void CancelCompetitionMatchRequest() => competitionMatchRequested = false;

        public void StartTraining()
        {
            trainingRequested = false;
            SwitchState(GameState.Training);
            if (StageManager.Instance != null)
                StageManager.Instance.LoadSelectedStage();

            // 【M18·缺口2】训练同样随机一次出生点（必须在舞台加载后、生成斗士前）
            RandomizeSpawnAssignment(MatchManager.Instance != null && MatchManager.Instance.spawnPoints != null
                ? MatchManager.Instance.spawnPoints.Length : 0);

            // M6-D1：训练开局同样按选人结果重建斗士（训练不走 MatchManager 的 Battle 状态分支）
            FighterSpawnService.SpawnForCurrentMatch();

            if (MatchManager.Instance != null)
            {
                MatchManager.Instance.ResetMatchData();
                MatchManager.Instance.RebindAllFighterEvents();   // 新实例补订阅（Battle 路径由状态分支尾部覆盖）
                MatchManager.Instance.StartMatch();
            }
        }

        public void EndMatch()
        {
            SwitchState(GameState.Result);
        }

        // 【做什么】M9-D1 再来一局：解冻 → 回到 Battle（MatchManager 会按当前配置重载舞台/重建斗士）
        public void Rematch()
        {
            externalFreeze = false;
            SwitchState(GameState.Battle);
            ApplyTimeScale();
        }

        // 【做什么】M9-D1 返回主菜单：解冻 → 回标题（MatchManager 会 ResetMatchData）
        public void ReturnToTitle()
        {
            externalFreeze = false;
            SwitchState(GameState.Title);
            ApplyTimeScale();
        }

        // 暂停：只有战斗状态才能暂停，通过将 Time.timeScale 设为 0 冻结物理和Update
        // 【Q31 2026-12-05 修复】外部冻结（externalFreeze：GAME! 过渡 / 训练菜单）期间不允许暂停，
        //   否则会在"已经冻住"的画面上叠一层暂停面板，恢复时两者互相覆盖时标。
        public void PauseGame()
        {
            if (externalFreeze) return;

            if (CurrentGameState == GameState.Battle)
            {
                SwitchState(GameState.Paused);
                ApplyTimeScale();
            }
        }

        // 恢复：Time.timeScale 回到 1
        public void ResumeGame()
        {
            if (CurrentGameState == GameState.Paused)
            {
                SwitchState(GameState.Battle);
                ApplyTimeScale();
            }
        }

        // 【做什么】输入层统一的"暂停/恢复切换"入口（问题①修复 2026-10-17）
        // 【为什么必须集中】Esc 会经由多条通道同帧抵达：
        //   ① InputManager.OnPauseCtx（Pause 动作，KeyboardP1/P2 两个实例各收一次）
        //   ② KeyHintBar.HandleEsc（旧版 Input.GetKeyDown 兜底）
        //   此前各通道各自维护静态冷却、互不知情 → 同一帧"先暂停、再恢复"，净零。
        //   现在收敛为本类唯一的静态冷却：一次按键周期只允许切换一次。
        private static float s_lastPauseToggleTime = -10f;
        private static int s_lastPauseToggleFrame = -1;

        // 【做什么】清掉静态暂停冷却（供"进入战斗"与"退出 Play"复位用）
        // 【Q31 2026-12-05 根因】工程开启了 EnterPlayModeOptions（禁 Domain Reload）：
        //   静态字段**跨 Play 会话保留**。SettingsPanel 打开期间每帧把
        //   s_lastPauseToggleTime 钉成 Time.unscaledTime；关掉 Play 时若设置页正开着，
        //   这个"未来时间戳"就留了下来 —— 下一次 Play 里 Time.unscaledTime 从 0 开始，
        //   于是 `Time.unscaledTime - s_lastPauseToggleTime < 0.2f` 恒成立，
        //   TogglePause 变成永久空操作 = 暂停面板怎么按都打不开（Q31 的实测现象）。
        //   实测：cooldownTime=234.1253 而 now=47.55489 → 差值 -186.6，闸门永远关闭。
        public static void ResetPauseCooldown()
        {
            s_lastPauseToggleTime = -10f;
            s_lastPauseToggleFrame = -1;
        }

        public void TogglePause()
        {
            // 【Q31 2026-12-05 自愈闸门】静态字段会跨 Play 会话残留（工程开了禁 Domain Reload），
            //   SettingsPanel 钉住的"当前时刻"可能远大于本次会话的 Time.unscaledTime，
            //   若不修正，差值恒为负 → 冷却永远成立 → 暂停彻底失效。
            //   合法时间戳最多只比 now 大一点点（同帧写入），超过 1s 一律视为跨会话残留。
            if (s_lastPauseToggleTime - Time.unscaledTime > 1f)
                ResetPauseCooldown();

            // 【Q34 2026-12-05 第三次复现】帧号冷却也会跨 Play 残留：
            //   禁 Domain Reload 下 `s_lastPauseToggleFrame` 可能是一个**远大于本会话**的值，
            //   而帧号判据是"相等就吞"，理论上不会误吞；但配合不当的时间戳会让两条闸门互相卡死。
            //   这里统一以"时间窗"为唯一判据（帧号仅用于同帧去重，超过 1 帧自动失效）。
            if (Time.frameCount == s_lastPauseToggleFrame) return;
            if (Time.unscaledTime - s_lastPauseToggleTime < 0.2f) return;
            s_lastPauseToggleFrame = Time.frameCount;
            s_lastPauseToggleTime = Time.unscaledTime;

            if (CurrentGameState == GameState.Battle) PauseGame();
            else if (CurrentGameState == GameState.Paused) ResumeGame();
        }

        // ============================================================
        // 【Q34 2026-12-05】暂停键的唯一权威通道：**轮询**而非事件回调
        // ------------------------------------------------------------
        // 【为什么又改一次】Play 实测：`TogglePause()` 直接调用完全正常，
        //   但真实按 Esc 打不开菜单。排查结果：
        //     · InputManager.OnPauseCtx 订阅的 Pause 动作确实绑定了 <Keyboard>/escape；
        //     · KeyHintBar.HandleEsc 也在每帧读 escapeKey.isPressed；
        //   两条通道都"看起来对"，但都不稳定：
        //     - 动作回调依赖 InputSystem 的 update 时机，暂停恢复切换的那一帧容易漏；
        //     - KeyHintBar 的 `_escWasDown` 是实例字段，中途被重建/禁用一次就会永久卡在 true
        //       （实测：`_escWasDown=True` 而 `isPressed=False` → 边沿永远不再产生）。
        // 【结论】与其修补两条各自有状态的通道，不如**只留一条无状态轮询**：
        //   每帧直接读 `escapeKey.isPressed`，用本类持有的 `_prevEscDown` 做边沿检测。
        //   字段只有一个 bool，且每帧都会被真实状态覆盖，不存在"卡死"。
        // ============================================================
        private bool _prevEscDown;
        private bool _prevPadStartDown;

        private void Update()
        {
            TickPauseHotkey();
        }

        // 【做什么】每帧轮询 Esc / 手柄 Start → 触发暂停切换
        private void TickPauseHotkey()
        {
            // 设置面板打开期间它会把冷却钉住，这里照常调用即可（会被冷却吞掉）
            bool escDown = false;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null) escDown = kb.escapeKey.isPressed;

            bool padStartDown = false;
            var pads = UnityEngine.InputSystem.Gamepad.all;
            for (int i = 0; i < pads.Count; i++)
            {
                if (pads[i] == null || !pads[i].added) continue;
                if (pads[i].startButton.isPressed) { padStartDown = true; break; }
            }

            bool escEdge = escDown && !_prevEscDown;
            bool padEdge = padStartDown && !_prevPadStartDown;

            _prevEscDown = escDown;
            _prevPadStartDown = padStartDown;

            if (!escEdge && !padEdge) return;

            // 【注意】训练模式的菜单由 TrainingModeController 自己管（Start/Esc 都在它那里），
            //   这里不再插手，避免一次按键被两边各处理一次。
            if (CurrentGameState == GameState.Training) return;

            TogglePause();
        }

        // FighterController 在 Start() 中调用此方法注册自己
        public void RegisterFighter(FighterController fighter)
        {
            if (fighter == null) return;

            PurgeDestroyedFighters();          // 【Q32】先清掉列表里的僵尸引用
            if (!activePlayers.Contains(fighter))
                activePlayers.Add(fighter);
        }

        // FighterController 在死亡或销毁时调用此方法注销
        public void UnregisterFighter(FighterController fighter)
        {
            if (fighter != null) activePlayers.Remove(fighter);
            PurgeDestroyedFighters();          // 顺带清掉其它已销毁的残留
        }

        // 【做什么】把已被销毁（Unity 假 null）的斗士引用从 activePlayers 里移除
        // 【为什么必须单独做】FindObjectsOfType / Destroy 之后，列表里可能留下"已销毁的组件"：
        //   `p == null` 为真，但任何成员访问（p.transform / p.StateMachine）都会抛
        //   MissingReferenceException。CameraManager.LateUpdate 曾因此每帧抛错（实测 1535 条），
        //   把同帧的协程推进一起打断 → MatchFlow 卡死 → 对局永远不结束（Q32）。
        // 【调用点】RegisterFighter / UnregisterFighter / StartMatch / SwitchState
        public void PurgeDestroyedFighters()
        {
            for (int i = activePlayers.Count - 1; i >= 0; i--)
                if (activePlayers[i] == null) activePlayers.RemoveAt(i);
        }
    }
}
