using SuperSmashLike.Core;
using SuperSmashLike.Stage;
using SuperSmashLike.UI;   // Q25：CountdownCameraDirector
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

// ============================================================
// MatchManager — 比赛管理器
// 职责：
//   1. 控制一场比赛的完整流程（倒计时 → 进行中 → 结束）
//   2. 执行比赛规则（时间制 vs 命数制）
//   3. 管理玩家出生/重生
//   4. 生成 HUD 并把斗士事件转发到 UI
// 架构位置：Managers 层，每个战斗场景一个实例
// 依赖：
//   - GameManager.Instance.gameSettings  → 读规则配置
//   - GameManager.Instance.ActivePlayers → 获取所有玩家
//   - CameraManager                      → 场景引用
//   - BlastZone.OnPlayerOutOfBounds      → 出界 → 击杀 → 重生
//
// 【重点】事件订阅/退订必须严格对称：
//   用 Dictionary<FighterController, Action> 缓存委托，退订时精确移除 ——
//   闭包每次 += 都是新实例，不缓存就退不掉（内存泄漏 + 重复触发）。
// 【重点】HUD 靠 playerID 当数组下标，Prefab 层级命名必须是
//   P1_HUD/DamageDisplay、P2_HUD/StockDisplay 这种约定式路径。
// ============================================================
namespace SuperSmashLike.Managers
{
    public class MatchManager : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Header("References")]
        public CameraManager cameraManager;      // 场景中的摄像机管理器
        public Transform[] spawnPoints;          // 玩家出生点（从 Scene 拖入）

        [Header("Settings")]
        public float countdownTime = 3f;         // 开局倒计时秒数
        public float gameOverDelay = 3f;         // 结束后延迟（用于播放胜利动画 / 重生等待）
        public float gameBannerTime = 1.5f;      // 【M9-D1】GAME! 横幅时长（结束后进结算前）

        [Header("HUD")]
        [SerializeField] private GameObject hudPrefab;   // 拖 UI_HUD.prefab（含 DamageDisplay/StockDisplay）

        [Header("Countdown")]
        private CountdownUI countdownUI;
        public float fightHoldTime = 0.8f;                          // FIGHT! 显示时长

        #endregion

        #region 2. 运行时状态

        public float MatchTimeRemaining { get; private set; }  // 比赛剩余时间
        public bool IsMatchActive { get; private set; }        // 比赛是否进行中

        public static MatchManager Instance { get; private set; }

        private DamageDisplay[] _damageDisplays = new DamageDisplay[4];
        private StockDisplay[] _stockDisplays = new StockDisplay[4];
        private GameObject _hudInstance;
        private TextMeshProUGUI centerTimerText;               // 运行时按名字查找

        private GameSettings settings;
        private Coroutine matchCoroutine;
        private bool _isMatchEnding;      // 防止 EndMatch 重入
        private bool _matchStarted;       // 防止重复开赛

        private GameState _prevState = GameState.Title;   // 记录上一个状态，判断是否离开了 Battle
        private bool _trainingMode;
        private bool _matchHadKo;   // 【M8-D2】本局是否出现过 Kill（KO 音已由 Kill 播过 → EndMatch 据此选收场音）

        // ===== M9-D1 结算统计 =====
        private float _matchStartTime;              // 比赛真正开始的时刻（用于时长）
        private bool _endSequenceRunning;           // GAME! 过渡协程防重入
        private Coroutine _endSequenceCoroutine;
        private MatchStatsSnapshot _lastMatchStats; // 最近一场快照（结算面板消费）
        public MatchStatsSnapshot LastMatchStats => _lastMatchStats;

        // 委托缓存（订阅/退订对称的关键）
        private readonly Dictionary<FighterController, System.Action<float, FighterController>> _damagedHandlers = new();
        private readonly Dictionary<FighterController, System.Action<FighterController, int>> _killedHandlers = new();
        private readonly HashSet<FighterController> _registeredFighters = new();   // 防重复注册
        private int[] _koCounts = new int[4];

        // 【M10-D2】每帧存活检查复用容器：FindAll 会每帧 new List + 委托闭包，4 人局长期跑会持续产生 GC
        private readonly List<FighterController> _aliveScratch = new();

        #endregion

        #region 3. 事件

        public System.Action<float> OnTimerUpdated;   // 计时更新（UI 监听刷新显示）
        // 【死事件·计分制未实现】无任何 Invoke 方。比赛用命数制/时间制，不用计分制
        public System.Action<int> OnPlayerScored;
        public System.Action<int> OnGameOver;         // 比赛结束（参数 = 胜者 ID，-1 表示平局/无胜者）
        public System.Action OnMatchStart;            // 比赛正式开始（倒计时结束、可以动的那一刻）

        #endregion

        #region 4. Unity 生命周期

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            settings = GameManager.Instance.gameSettings;
            MatchTimeRemaining = settings.matchTimeSeconds;
            if (_hudInstance == null) SpawnAndBindHUD();
        }

        private void OnDestroy()
        {
            if (matchCoroutine != null) StopCoroutine(matchCoroutine);

            OnTimerUpdated -= OnTimerUpdatedHandler;
            OnGameOver -= OnGameOverHandler;
            // 【空守卫】退出 Play / 拆解时序中 GameManager.Instance 可能已先一步被销毁，
            //   此时无法反注册（GameManager 也已不存在，不会残留悬挂订阅），静默跳过即可。
            if (GameManager.Instance != null)
                GameManager.Instance.OnGameStateChanged -= OnGameStateChangedHandler;

            UnsubscribeFighterEvents(_registeredFighters.ToList());
            _registeredFighters.Clear();
        }

        #endregion

        #region 5. 公开 API

        // 【做什么】开始比赛（启动流程协程）
        public void StartMatch()
        {
            _trainingMode = GameManager.Instance != null && GameManager.Instance.CurrentGameState == GameState.Training;
            IsMatchActive = false;
            if (matchCoroutine != null) StopCoroutine(matchCoroutine);   // 防并行协程
            MatchTimeRemaining = settings.matchTimeSeconds;              // 双保险
            matchCoroutine = StartCoroutine(MatchFlow());
        }

        // 【做什么】强制重新开一场（用于"已经在 Battle 里再次开打"的场景）
        // 【为什么需要】SwitchState(Battle) 在"本来就是 Battle"时不会触发 OnGameStateChanged，
        //   于是下面那套开赛准备永远跑不到 —— 实测表现为 state=Battle 但 matchCoroutine=无、
        //   倒计时不出现、画面停在上一局。赛事重开 / 连续选关都会踩到。
        // 【与 StartMatch 的区别】StartMatch 只起协程；这里把"开赛前准备"完整走一遍
        //   （舞台 / 出生点 / 重建斗士 / HUD 复位 / 赛事修饰），与首次进战斗等价。
        public void ForceRestartMatch()
        {
            if (GameManager.Instance == null) return;

            if (StageManager.Instance != null) StageManager.Instance.LoadSelectedStage();
            settings = GameManager.Instance.gameSettings;

            GameManager.Instance.RandomizeSpawnAssignment(
                spawnPoints != null ? spawnPoints.Length : 0);

            FighterSpawnService.SpawnForCurrentMatch();

            ResetMatchData();
            BindPortraits();

            if (CompetitionManager.Instance != null)
                CompetitionManager.Instance.ApplyPendingModifiersToFighters();

            StartMatch();
            _matchStarted = true;

            var players = GameManager.Instance.ActivePlayers;
            foreach (var f in players) RebindFighterEvents(f);
        }

        // 【做什么】结束比赛：先做统计快照 → 播 GAME! 过渡 → 广播结果 → 切结算
        // 【注意】**不要在这里注销斗士** —— 斗士是场景常驻对象，
        //   ActivePlayers 必须始终保留他们（相机跟随 / 帧数表 / 下一局都依赖）。
        //   历史 Bug：注销后无人重新注册 → "结算 → 再战" 时 ActivePlayers 空 →
        //   MatchFlow 存活检测(0≤1) 直接判结束 = 秒结束。
        public void EndMatch(int winnerID = -1)
        {
            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match,
                    $"[EndMatch] winner={winnerID} 来自：" + new System.Diagnostics.StackTrace(1, false).GetFrame(1));

            if (_isMatchEnding) return;
            _isMatchEnding = true;

            _matchStarted = false;   // 重置，允许重赛再次开赛

            IsMatchActive = false;

            // 1) 先快照：此时斗士的伤害/命数/统计还没被 ResetMatchData 清掉
            _lastMatchStats = BuildMatchStats(winnerID);

            // 【Q30】结束录制：片段挂到本场记录上（供回放页读取）
            if (ReplayRecorder.IsRecording)
            {
                var clip = ReplayRecorder.Stop();
                if (clip != null && _lastMatchStats != null)
                {
                    clip.stageName = _lastMatchStats.stageName;
                    clip.mode = _lastMatchStats.mode;
                    ReplayStore.Add(clip);
                }
            }

            // M9-D2：正式对局写入本地历史（训练模式不记录）
            if (!_trainingMode)
                MatchHistoryStore.Add(_lastMatchStats);

            // 2) 停表
            foreach (var s in _stockDisplays) if (s != null) s.SetTimerRunning(false);
            if (centerTimerText != null) centerTimerText.text = "00:00";

            // ===== 【M8-D2】结束收场音效 =====
            // 【重点】"是否有 KO"只用本类的 _matchHadKo 判定（在 OnFighterKilledHandler 置位），
            //   不反向依赖 FighterController —— KO 音已由 Kill() 播过，这里绝不重播 KO：
            //   有 KO → UiStart；无 KO（时间到等无击杀收场）→ UiConfirm(0.6)
            if (_matchHadKo)
                AudioManager.Ui(SfxId.UiStart);
            else
                AudioManager.Ui(SfxId.UiConfirm, 0.6f);

            // 3) GAME! 过渡（1.5s）后再切结算；协程本身不依赖 Time.timeScale
            if (!_endSequenceRunning)
                _endSequenceCoroutine = StartCoroutine(EndMatchSequence());
        }

        // 【做什么】GAME! 过渡：冻结战斗 → 横幅 → 广播 OnGameOver → 进结算
        private IEnumerator EndMatchSequence()
        {
            _endSequenceRunning = true;

            if (GameManager.Instance != null)
            {
                GameManager.Instance.externalFreeze = true;   // 冻结斗士输入/物理
                GameManager.Instance.ApplyTimeScale();
            }

            if (countdownUI != null)
                yield return countdownUI.PlayGameBanner(gameBannerTime);
            else
                yield return new WaitForSecondsRealtime(gameBannerTime);

            int winnerID = _lastMatchStats != null ? _lastMatchStats.winnerId : -1;
            OnGameOver?.Invoke(winnerID);

            if (GameManager.Instance != null)
                GameManager.Instance.EndMatch();   // 切到 Result（UI 显示结算面板）

            _endSequenceRunning = false;
            _endSequenceCoroutine = null;
        }

        // 【做什么】重生指定玩家（对外入口，当前由 OnPlayerOutOfBounds 走协程路径）
        public void RespawnPlayer(FighterController fighter)
        {
            Transform spawn = GetRandomSpawnPoint();
            fighter.Respawn(spawn.position);
        }

        // 【做什么】出界处理入口（由 BlastZone 触发）
        // 【流程】击杀扣命 → 若命数制且还有命则延迟重生
        public void OnPlayerOutOfBounds(FighterController fighter, BlastZone.Side side)
        {
            if (_trainingMode)
            {
                if (SmashDebug.IsOn(DebugChannel.Match))
                    SmashDebug.Log(DebugChannel.Match, $"[Training] 出界重置 {fighter.name} side={side}");

                Transform spawn = GetRandomSpawnPoint();
                fighter.ResetToSpawn(spawn.position, zeroDamage: true);
                return;
            }

            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match,
                    $"{fighter.name} 掉界 side={side} 状态={fighter.StateMachine.CurrentState} 命数={fighter.remainingStocks}");

            if (fighter.StateMachine.CurrentState == FighterState.Dead) return;

            fighter.Kill();   // 触发 OnKilled 事件 → 扣命 UI

            // 【Q33 2026-12-05 根因修复】
            // 【旧行为】只有 `matchMode == Stock` 才进重生分支 → 时间制里出界后player 永远停在
            //   Dead（实测：mode=Time stocks=2 state=Dead pos.y=-484 一直往下掉），
            //   玩家体感就是"死了不复活"。
            // 【正确语义】时间制同样是**多命制**：命数 > 0 就复活继续打，命数耗尽才退场；
            //   对局仍由计时器决定何时结束（结算按 命数 → 击飞值 判定）。
            //   所以重生条件只看"还有没有命"，与模式无关。
            if (fighter.remainingStocks > 0)
            {
                StartCoroutine(RespawnAfterDelay(fighter));
            }
            else if (SmashDebug.IsOn(DebugChannel.Match))
            {
                SmashDebug.Log(DebugChannel.Match,
                    $"命数耗尽，不再重生: mode={settings.matchMode} 命数={fighter.remainingStocks}");
            }
        }

        #endregion

        #region 6. 比赛流程协程

        // 【做什么】比赛主流程：倒计时 → 循环检测结束条件 → 结束
        // 【阶段1】倒计时 countdownTime 秒
        // 【阶段2】每帧扣时间；时间制到点结束；命数制存活 ≤1 结束
        private IEnumerator MatchFlow()
        {
            // 【M24·诊断】协程进出都留痕
            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match,
                    $"[MatchFlow] 启动 _trainingMode={_trainingMode} _matchStarted={_matchStarted} " +
                    $"hud={(_hudInstance != null)} cd={(countdownUI != null)} state={(GameManager.Instance != null ? GameManager.Instance.CurrentGameState.ToString() : "-")}");

            // HUD 可能因 Start 顺序还没生成 → 惰性补生成，保证 countdownUI 就绪
            if (_hudInstance == null) SpawnAndBindHUD();
            if (countdownUI == null)
                Debug.LogWarning("[MatchManager] countdownUI 为空，倒计时不会显示");

            // 【M24·诊断】确认倒计时组件内部状态（label 为 null 会让 Play 抛 NRE）
            if (SmashDebug.IsOn(DebugChannel.Match))
            {
                var cdType = countdownUI != null ? countdownUI.GetType() : null;
                var labelF = cdType?.GetField("label",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                bool labelNull = labelF == null || labelF.GetValue(countdownUI) == null;
                SmashDebug.Log(DebugChannel.Match,
                    $"[MatchFlow] countdownUI={(countdownUI != null)} label为null={labelNull} countdownTime={countdownTime} training={_trainingMode}");
            }

            // ===== 阶段1：开局倒计时 =====
            // 【Q25 2026-12-05】倒计时期间同时播"逐个玩家聚焦"运镜，到 FIGHT 时交还战斗镜头。
            //   做法：先进入演出模式（让 CameraManager 让位），再把运镜协程与倒计时并行跑，
            //   两者都结束后统一 RefreshInstant() 回到常态机位。
            if (!_trainingMode)
            {
                CountdownCameraDirector director = null;
                var camMgr = FindObjectOfType<CameraManager>();
                var mainCam = Camera.main;

                if (mainCam != null && !_trainingMode)
                {
                    if (camMgr != null) camMgr.CinematicMode = true;   // 让出机位
                    director = CountdownCameraDirector.Begin(mainCam);
                }

                Coroutine camCo = null;
                if (director != null)
                {
                    var active = GameManager.Instance != null ? GameManager.Instance.ActivePlayers : null;
                    if (active != null && active.Count > 0)
                        camCo = StartCoroutine(director.Play(active));
                    else
                        director.Abort();   // 没人可拍 → 直接收尾，别把相机留在演出模式
                }

                if (countdownUI != null)
                    yield return countdownUI.Play((int)countdownTime, 1f, fightHoldTime);
                else
                    yield return new WaitForSeconds(countdownTime);   // 兜底

                // 倒计时先结束也要等运镜收尾，再交还相机（避免半途被抢回来）
                // 【Q32 2026-12-05】加超时等待：运镜协程若被异常打断，`yield return camCo`
                //   会永久挂起 → IsMatchActive 永远为 false → 对局不结束。
                //   这里改为"最多等 N 秒"，超时就直接强制收尾继续开赛。
                if (camCo != null && director != null)
                {
                    float deadline = Time.unscaledTime + 12f;
                    while (director != null && Time.unscaledTime < deadline)
                        yield return null;

                    if (director != null) director.Abort();   // 超时兜底：交还相机
                }

                if (camMgr != null) camMgr.RefreshInstant();   // FIGHT 时回战斗镜头
            }

            // ===== 阶段2：比赛进行 =====
            IsMatchActive = true;
            _matchStartTime = Time.time;   // M9-D1：记录时长起点

            // 【Q30 2026-12-05】开始录制输入（回放系统数据层）
            //   · 训练模式不录（训练是无限时长，没有"复盘一整局"的语义）
            //   · 录制内容只有输入边沿，体积小；结束/中断时 Stop 并可写入记录
            if (!_trainingMode)
            {
                var playersForRec = GameManager.Instance != null ? GameManager.Instance.ActivePlayers : null;
                if (playersForRec != null && playersForRec.Count > 0)
                {
                    var ids = new int[playersForRec.Count];
                    var names = new string[playersForRec.Count];
                    for (int i = 0; i < playersForRec.Count; i++)
                    {
                        ids[i] = playersForRec[i] != null ? playersForRec[i].playerID : i;
                        names[i] = playersForRec[i] != null && playersForRec[i].fighterData != null
                            ? playersForRec[i].fighterData.fighterName : "";
                    }
                    ReplayRecorder.Begin(settings != null ? settings.matchMode.ToString() : "",
                        StageManager.Instance != null ? "" : "", ids, names);
                }
            }

            // 【第4期】入场表现：倒计时结束、斗士能动的那一刻广播，供表现层播放入场特效
            OnMatchStart?.Invoke();

            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match, _trainingMode ? "训练模式开始" : "比赛开始");

            while (IsMatchActive)
            {
                if (_trainingMode)
                {
                    yield return null;
                    continue;   // 训练模式：不递减时间、不判定结束
                }

                // 【Q30】逐帧录制输入（只在比赛进行中）
                var recPlayers = GameManager.Instance != null ? GameManager.Instance.ActivePlayers : null;
                if (recPlayers != null && recPlayers.Count > 0)
                {
                    // 【Q32】录制前剔除已销毁的斗士引用，否则 ReplayRecorder 里的
                    //   fc.GetComponent 会抛 MissingReferenceException，把本协程整条打断。
                    for (int i = recPlayers.Count - 1; i >= 0; i--)
                        if (recPlayers[i] == null) recPlayers.RemoveAt(i);

                    if (recPlayers.Count > 0) ReplayRecorder.Capture(recPlayers.ToArray());
                }

                // 计时钳到 0（不显示负数时间）
                MatchTimeRemaining = Mathf.Max(0f, MatchTimeRemaining - Time.deltaTime);
                OnTimerUpdated?.Invoke(MatchTimeRemaining);

                // 时间到 → 命数制/时间制都结束；胜者按 命数 → 击飞值(越小越好) 判定
                if (MatchTimeRemaining <= 0f)
                {
                    EndMatch(DecideWinnerByTime());
                    yield break;
                }

                // 命数制：存活玩家 ≤ 1 → 结束
                if (settings.matchMode == GameSettings.MatchMode.Stock)
                {
                    var allPlayers = GameManager.Instance.ActivePlayers;

                    // 【Q32】先剔除僵尸引用：否则 p.StateMachine 会抛 MissingReferenceException，
                    //   协程一断，IsMatchActive 永远停在 false，对局再也不结束。
                    for (int i = allPlayers.Count - 1; i >= 0; i--)
                        if (allPlayers[i] == null) allPlayers.RemoveAt(i);

                    _aliveScratch.Clear();
                    for (int i = 0; i < allPlayers.Count; i++)
                    {
                        var p = allPlayers[i];
                        if (p == null) continue;
                        var st = p.StateMachine.CurrentState;
                        if (st != FighterState.Dead || p.remainingStocks > 0) _aliveScratch.Add(p);
                    }
                    var playersInGame = _aliveScratch;

                    // 诊断日志：每秒打印一次玩家状态
                    if (Time.frameCount % 60 == 0 && SmashDebug.IsOn(DebugChannel.Match))
                    {
                        SmashDebug.Log(DebugChannel.Match,
                            $"[StockCheck] ActivePlayers={allPlayers.Count} playersInGame={playersInGame.Count}");
                        foreach (var p in allPlayers)
                            SmashDebug.Log(DebugChannel.Match,
                                $"  P{p.playerID}: 状态={p.StateMachine.CurrentState} 命数={p.remainingStocks}");
                    }

                    // 【M11-D5】团队赛不走"存活≤1"判定（同队可能剩 2 人），改由 DecideTeamWinner 判
                    if (playersInGame.Count <= 1 && !settings.enableTeamMode)
                    {
                        if (SmashDebug.IsOn(DebugChannel.Match))
                        {
                            SmashDebug.LogWarn(DebugChannel.Match, $"比赛结束！存活={playersInGame.Count}");
                            foreach (var p in playersInGame)
                                SmashDebug.LogWarn(DebugChannel.Match,
                                    $"  幸存者 P{p.playerID} 状态={p.StateMachine.CurrentState} 命数={p.remainingStocks}");
                        }

                        int winnerID = -1;
                        if (playersInGame.Count == 1) winnerID = playersInGame[0].playerID;
                        EndMatch(winnerID);   // GAME! 横幅由 EndMatchSequence 负责延迟
                        yield break;
                    }

                    // 【M11-D5】团队赛胜负：一方全员淘汰 → 另一方获胜
                    // 【为什么单独判】普通规则用"存活 ≤1"结束，但团队赛允许 2 人同时存活
                    //   （同队两人都活着 → 存活数 2，普通规则不会结束，必须按队伍判）
                    if (settings.enableTeamMode)
                    {
                        int teamWinner = DecideTeamWinner();
                        if (teamWinner >= 0)
                        {
                            EndMatch(teamWinner);
                            yield break;
                        }
                    }
                }

                yield return null;
            }
        }

        // 【做什么】M11-D5 团队赛胜负判定
        // 【返回】获胜队伍的**代表 playerID**（该队第一个存活者）；-1 = 尚未分出胜负
        // 【规则】一方全员淘汰（无命数且已死亡）→ 另一方获胜
        private int DecideTeamWinner()
        {
            var cm = CompetitionManager.Instance;
            int[] team = cm != null ? cm.TeamOf : null;
            if (team == null || team.Length == 0) return -1;

            var players = GameManager.Instance.ActivePlayers;
            if (players == null || players.Count == 0) return -1;

            // 统计每队存活人数
            int aliveRed = 0, aliveBlue = 0;
            int repRed = -1, repBlue = -1;

            foreach (var p in players)
            {
                if (p == null) continue;

                int id = p.playerID;
                if (id < 0 || id >= team.Length) continue;

                bool alive = p.StateMachine.CurrentState != FighterState.Dead
                          || p.remainingStocks > 0;
                if (!alive) continue;

                if (team[id] == 0) { aliveRed++; if (repRed < 0) repRed = id; }
                else { aliveBlue++; if (repBlue < 0) repBlue = id; }
            }

            if (aliveRed > 0 && aliveBlue == 0) return repRed;
            if (aliveBlue > 0 && aliveRed == 0) return repBlue;
            return -1;
        }

        // 【做什么】延迟重生：等 gameOverDelay 秒 → 重新注册 → 重绑事件 → Respawn → 同步 UI
        // 【注意】重新注册前先查 _registeredFighters，防止重复注册
        private IEnumerator RespawnAfterDelay(FighterController fighter)
        {
            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match, $"{fighter.name} 等待 {gameOverDelay}s 后重生");

            yield return new WaitForSeconds(gameOverDelay);

            // 只有未注册时才注册（防重复）
            if (!_registeredFighters.Contains(fighter))
            {
                GameManager.Instance.RegisterFighter(fighter);
                _registeredFighters.Add(fighter);
            }

            // 重新订阅事件（先退订再订阅）
            RebindFighterEvents(fighter);

            // 执行重生
            Transform spawn = GetRandomSpawnPoint();
            fighter.Respawn(spawn.position);

            // 重生后：同步 UI
            int id = fighter.playerID;

            if (id >= 0 && id < _stockDisplays.Length && _stockDisplays[id] != null)
            {
                _stockDisplays[id].SetStock(fighter.remainingStocks);

                if (SmashDebug.IsOn(DebugChannel.UI))
                    SmashDebug.Log(DebugChannel.UI, $"P{id} Stock → {fighter.remainingStocks}");
            }

            if (id >= 0 && id < _damageDisplays.Length && _damageDisplays[id] != null)
            {
                _damageDisplays[id].SetPercent(0);      // 伤害归零
                _damageDisplays[id].ResetDisplay();     // 关掉淡入淡出残留
            }

            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match, $"{fighter.name} 重生流程完成");
        }

        #endregion

        #region 7. 事件订阅管理

        // 【做什么】订阅一组斗士的 OnDamaged / OnKilled，并把委托缓存起来
        // 【为什么缓存】闭包每次 += 都是新委托实例，不缓存就退不掉
        private void SubscribeFighterEvents(List<FighterController> players)
        {
            foreach (var f in players)
            {
                if (f == null) continue;

                System.Action<float, FighterController> dmgHandler = (dmg, attacker) => OnFighterDamagedHandler(f, dmg, attacker);
                f.OnDamaged += dmgHandler;
                _damagedHandlers[f] = dmgHandler;

                System.Action<FighterController, int> killHandler = (victim, killerId) => OnFighterKilledHandler(victim, killerId);
                f.OnKilled += killHandler;
                _killedHandlers[f] = killHandler;
            }
        }

        // 【做什么】退订一组斗士的事件并从缓存移除
        private void UnsubscribeFighterEvents(List<FighterController> players)
        {
            foreach (var f in players)
            {
                if (f == null) continue;

                if (_damagedHandlers.TryGetValue(f, out var dmg)) { f.OnDamaged -= dmg; _damagedHandlers.Remove(f); }
                if (_killedHandlers.TryGetValue(f, out var kill)) { f.OnKilled -= kill; _killedHandlers.Remove(f); }
            }
        }

        // 【做什么】重绑单个斗士的事件（先退订旧委托，再订阅新的）
        private void RebindFighterEvents(FighterController f)
        {
            if (f == null) return;

            if (_damagedHandlers.TryGetValue(f, out var dmg)) f.OnDamaged -= dmg;
            if (_killedHandlers.TryGetValue(f, out var kill)) f.OnKilled -= kill;

            System.Action<float, FighterController> newDmg = (d, atk) => OnFighterDamagedHandler(f, d, atk);
            f.OnDamaged += newDmg;
            _damagedHandlers[f] = newDmg;

            System.Action<FighterController, int> newKill = (victim, killerId) => OnFighterKilledHandler(victim, killerId);
            f.OnKilled += newKill;
            _killedHandlers[f] = newKill;
        }

        // 【做什么】对当前所有活跃斗士重绑事件（训练流程补调 —— 训练不走 Battle 状态分支的尾部重绑）
        public void RebindAllFighterEvents()
        {
            var players = GameManager.Instance != null ? GameManager.Instance.ActivePlayers : null;
            if (players == null) return;

            foreach (var f in players) RebindFighterEvents(f);
        }

        #endregion

        #region 8. HUD

        // 【做什么】实例化 HUD 预设体、按约定路径绑定各显示组件、订阅所有事件
        // 【注意】Prefab 层级命名必须严格匹配，代码用 transform.Find 找
        private void SpawnAndBindHUD()
        {
            if (!hudPrefab)
            {
                Debug.LogError("[MatchManager] hudPrefab 未赋值！Inspector 请拖入 UI_HUD.prefab");
                return;
            }

            _hudInstance = Instantiate(hudPrefab);
            _hudInstance.name = "UI_HUD (Runtime)";

            // 初始化注册表
            _registeredFighters.Clear();
            var initPlayers = GameManager.Instance.ActivePlayers;
            foreach (var f in initPlayers) if (f != null) _registeredFighters.Add(f);

            // 自动找中间倒计时（Prefab 里叫 CenterTimer）
            centerTimerText = _hudInstance.transform.Find("CenterTimer")?.GetComponent<TextMeshProUGUI>();
            if (centerTimerText == null)
                Debug.LogWarning("[MatchManager] Prefab 里找不到 CenterTimer 对象或缺少 TextMeshProUGUI");

            // 自动找中间倒计时（Prefab 里叫 CenterCountdown）（整个 HUD 层级递归找组件，层级/名字都不敏感）
            countdownUI = _hudInstance.GetComponentInChildren<CountdownUI>(true);
            if (countdownUI == null)
                Debug.LogWarning("[MatchManager] Prefab 里找不到 CenterCountdown 对象或缺少 CountdownUI 组件");

            // 只绑定双人 P1=0, P2=1
            for (int i = 0; i < 2; i++)
            {
                string pName = i == 0 ? "P1_HUD" : "P2_HUD";
                Transform pRoot = _hudInstance.transform.Find(pName);
                if (!pRoot)
                {
                    Debug.LogError($"[MatchManager] 找不到 {pName}，检查 Prefab 层级命名");
                    continue;
                }

                _damageDisplays[i] = pRoot.Find("DamageDisplay")?.GetComponent<DamageDisplay>();
                _stockDisplays[i] = pRoot.Find("StockDisplay")?.GetComponent<StockDisplay>();

                if (!_damageDisplays[i] || !_stockDisplays[i])
                {
                    Debug.LogError($"[MatchManager] {pName} 缺少 DamageDisplay/StockDisplay 组件");
                    continue;
                }

                // 注入 FighterId（UI 靠它认领自己该显示哪个玩家的数据）
                _damageDisplays[i].SetFighterId(i);
                _stockDisplays[i].SetFighterId(i);

                // 初始化命数/倒计时（从 GameSettings 读取）
                _stockDisplays[i].Init(settings.stockCount, settings.matchTimeSeconds, showTimer: false);
            }

            // 订阅自己的事件
            OnTimerUpdated += OnTimerUpdatedHandler;
            OnGameOver += OnGameOverHandler;

            // 订阅现有斗士事件
            SubscribeFighterEvents(GameManager.Instance.ActivePlayers);

            // 后续加入的斗士通过 GameStateChanged 重新订阅
            GameManager.Instance.OnGameStateChanged += OnGameStateChangedHandler;
        }

        // 【做什么】计时刷新：同步到各 StockDisplay 与中间倒计时文本
        private void OnTimerUpdatedHandler(float remaining)
        {
            foreach (var s in _stockDisplays) if (s != null) s.SyncTime(remaining);

            if (centerTimerText != null)
            {
                int m = Mathf.FloorToInt(remaining / 60f);
                int s = Mathf.FloorToInt(remaining % 60f);
                centerTimerText.text = $"{m:00}:{s:00}";
                centerTimerText.color = remaining <= 30f ? Color.red : Color.white;   // 最后 30s 变红
            }
        }

        // 【做什么】比赛结束：停表
        private void OnGameOverHandler(int winnerID)
        {
            foreach (var s in _stockDisplays) if (s != null) s.SetTimerRunning(false);
            if (centerTimerText != null) centerTimerText.text = "00:00";
        }

        // 【做什么】受伤 → 刷新对应玩家的伤害百分比
        private void OnFighterDamagedHandler(FighterController victim, float damage, FighterController attacker)
        {
            int id = victim.playerID;
            if (id < 0 || id >= _damageDisplays.Length || _damageDisplays[id] == null) return;

            _damageDisplays[id].SetPercent(Mathf.RoundToInt(victim.CurrentDamage));

            if (SmashDebug.IsOn(DebugChannel.UI))
                SmashDebug.Log(DebugChannel.UI, $"P{id} Damage → {victim.CurrentDamage}%");
        }

        // 【做什么】被击杀 → 刷新命数显示
        private void OnFighterKilledHandler(FighterController victim, int killerId)
        {
            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match, $"收到击杀事件: {victim.name} 击杀者={killerId} 剩余命数={victim.remainingStocks}");

            int id = victim.playerID;
            _matchHadKo = true;   // 【M8-D2】本局出现过真实击杀 → EndMatch 不再播 UiConfirm 收场音
            // 统计 KO：killerId 有效且非自己
            if (killerId >= 0 && killerId < _koCounts.Length && killerId != id)
                _koCounts[killerId]++;

            // 【Q33 2026-12-05 根因修复】旧实现在这里 `if (matchMode != Stock) return;`
            //   → 时间制下生命数**永远不刷新**（HUD 恒显示 3），玩家看到"死亡不扣命"。
            //   生命数在两种模式下都是真实规则（时间制也是多命制），所以去掉模式判断。
            if (id < 0 || id >= _stockDisplays.Length || _stockDisplays[id] == null) return;

            _stockDisplays[id].SetStock(victim.remainingStocks);

            if (SmashDebug.IsOn(DebugChannel.UI))
                SmashDebug.Log(DebugChannel.UI, $"P{id} Stock → {victim.remainingStocks}");
        }

        // 【做什么】GameManager 状态变化：进入 Battle 才真正开赛（针对"选完角色才开赛"的流程）
        private void OnGameStateChangedHandler(GameState newState)
        {
            GameState prev = _prevState;
            _prevState = newState;

            bool leavingMatch = prev == GameState.Battle
                             || prev == GameState.Paused
                             || prev == GameState.Result;

            if (newState == GameState.Battle)
            {
                // 【M23·R1 二次补修·关键】进战斗时**先看守卫再决定要不要开赛**。
                //   【为什么不能在上面的 leavingMatch 分支 return】那段 return 会把
                //     "进入 Battle"这一条通知也吞掉 —— 实测表现是 state=Battle 却
                //     _matchStarted=False / coroutine=无（MatchFlow 压根没启动），
                //     比原来的 bug 更彻底。守卫只应影响"离开清场"那一个分支。
                if (CompetitionManager.Instance != null && CompetitionManager.Instance.RestartingRun)
                {
                    if (SmashDebug.IsOn(DebugChannel.Match))
                        SmashDebug.Log(DebugChannel.Match,
                            "[RestartGuard] 赛事重开中进入 Battle，跳过本次离开清场判定");
                }

                if (!_matchStarted)
                {
                    // M4-D2：开赛前先加载所选舞台（回填出生点 / 相机边界）
                    if (StageManager.Instance != null) StageManager.Instance.LoadSelectedStage();
                    settings = GameManager.Instance.gameSettings;   // 规则面板可能刚改过，重读引用

                    // 【M18·缺口2】出生点开赛前随机一次，整局固定：
                    //   必须在舞台加载之后（此时 spawnPoints 才回填）、生成斗士之前。
                    if (GameManager.Instance != null)
                        GameManager.Instance.RandomizeSpawnAssignment(spawnPoints != null ? spawnPoints.Length : 0);

                    // M6-D1：按选人结果重建斗士（清场 → 按槽位类型逐槽生成）
                    // 【顺序】必须先于 ResetMatchData —— 后者依赖 ActivePlayers 已就位
                    FighterSpawnService.SpawnForCurrentMatch();

                    ResetMatchData();                                // 按新规则复位命数/HUD/位置
                    BindPortraits();                                 // 绑定各玩家头像到菱形 HUD

                    // 【M11】赛事关卡特殊规则（低重力 / 巨大化 / 高速）在斗士生成后应用
                    if (CompetitionManager.Instance != null)
                        CompetitionManager.Instance.ApplyPendingModifiersToFighters();

                    StartMatch();
                    _matchStarted = true;
                }

                // 【保留旧行为】进 Battle 后把所有斗士的事件重绑一遍
                //   （SpawnForCurrentMatch 可能刚重建了实例，旧订阅已失效）
                var players = GameManager.Instance.ActivePlayers;
                foreach (var f in players) RebindFighterEvents(f);
                return;
            }

            // 【M23·R1 二次补修】赛事"重新开始"期间，冒险面板会短暂 SwitchState(Title)。
            //   没有这一道守卫时，"离开对局就清场"分支会把刚开好的比赛一起清掉。
            // 【注意】守卫只作用于本分支（newState 不是 Battle 的离开场景），
            //   绝不能像上一版那样写到上面去 —— 那样会把"进入 Battle"也吞掉。
            bool restartGuarded = CompetitionManager.Instance != null
                                  && CompetitionManager.Instance.RestartingRun;

            if ((newState == GameState.Title || newState == GameState.CharacterSelect
                 || newState == GameState.StageSelect || newState == GameState.RuleSelect) && leavingMatch)
            {
                if (restartGuarded)
                {
                    if (SmashDebug.IsOn(DebugChannel.Match))
                        SmashDebug.Log(DebugChannel.Match,
                            $"[RestartGuard] 赛事重开中，跳过离开清场（{prev} → {newState}）");
                    return;
                }

                ResetMatchData();     // 只有"打完/暂停后离开"才清零一次
                return;
            }

            if (newState != GameState.Battle) return;       // 其它状态照旧早退

            // 【M23·R1 二次补修】Battle 分支已在上方统一处理并 return，
            //   走到这里说明 newState 既不是 Battle 也不是离开态 —— 直接结束。
            //   （原"开赛准备"代码块已合并进上方 Battle 分支，避免两份逻辑分叉）
        }

        #endregion

        #region 9. 私有工具

        // 【做什么】中止 GAME! 过渡协程（返回标题/重开时防止旧协程把状态切回 Result）
        private void StopEndSequence()
        {
            if (_endSequenceCoroutine != null)
            {
                StopCoroutine(_endSequenceCoroutine);
                _endSequenceCoroutine = null;
            }
            _endSequenceRunning = false;
        }

        // 【做什么】把当前斗士统计聚合成一场比赛快照，并按名次排序
        private MatchStatsSnapshot BuildMatchStats(int winnerID)
        {
            var gm = GameManager.Instance;
            var gs = gm != null ? gm.gameSettings : settings;
            var stage = gs != null ? gs.GetSelectedStage() : null;

            var snapshot = new MatchStatsSnapshot
            {
                date = System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                mode = gs != null ? gs.matchMode.ToString() : "",
                stageName = stage != null ? stage.stageName : "",
                durationSeconds = _matchStartTime > 0f ? Mathf.Max(0f, Time.time - _matchStartTime) : 0f,
                winnerId = winnerID
            };

            var players = gm != null ? gm.ActivePlayers : null;
            if (players != null)
            {
                foreach (var f in players)
                {
                    if (f == null) continue;
                    snapshot.players.Add(new PlayerMatchStats
                    {
                        playerID = f.playerID,
                        fighterName = f.fighterData != null ? f.fighterData.fighterName : f.name,
                        // 【M18·缺口1】不能再用 pid < playerCount 判人类：
                        //   槽位可空后，pid 2 可能是第 1 个人类，也可能压根是空位/CPU。
                        isHuman = gm != null && gm.IsHumanSlot(f.playerID),
                        kills = f.matchKills,
                        deaths = f.matchDeaths,
                        damageDealt = f.matchDamageDealt,
                        damageTaken = f.matchDamageTaken,
                        maxCombo = f.matchMaxCombo,
                        parryCount = f.matchParryCount,
                        techCount = f.matchTechCount,
                        stocksRemaining = f.remainingStocks,
                        finalDamage = f.CurrentDamage
                    });
                }
            }

            // 排名：胜者优先 → 剩余命数多者 → 伤害低者 → 击杀多者 → playerID 小者
            snapshot.players.Sort((a, b) =>
            {
                int wa = a.playerID == winnerID ? 1 : 0;
                int wb = b.playerID == winnerID ? 1 : 0;
                if (wa != wb) return wb.CompareTo(wa);
                if (a.stocksRemaining != b.stocksRemaining) return b.stocksRemaining.CompareTo(a.stocksRemaining);
                if (!Mathf.Approximately(a.finalDamage, b.finalDamage)) return a.finalDamage.CompareTo(b.finalDamage);
                if (a.kills != b.kills) return b.kills.CompareTo(a.kills);
                return a.playerID.CompareTo(b.playerID);
            });

            for (int i = 0; i < snapshot.players.Count; i++)
                snapshot.players[i].rank = i + 1;

            return snapshot;
        }

        // 【做什么】随机取一个出生点（未配置时退回自身位置）
        private Transform GetRandomSpawnPoint()
        {
            if (spawnPoints == null || spawnPoints.Length == 0) return transform;
            return spawnPoints[Random.Range(0, spawnPoints.Length)];
        }

        // 【做什么】开局出生点
        // 【M18·缺口2】改由 GameManager.spawnSlotAssignment 给出（开局前随机、整局固定），
        //   与 FighterSpawnService.ResolveSpawnPosition 用同一份分配，保证生成位与复位位一致。
        private Transform GetSpawnPointFor(FighterController f)
        {
            if (spawnPoints == null || spawnPoints.Length == 0) return transform;

            GameManager gm = GameManager.Instance;
            int idx = gm != null ? gm.GetSpawnIndexFor(f.playerID) : Mathf.Abs(f.playerID);
            int count = spawnPoints.Length;
            return spawnPoints[((idx % count) + count) % count];
        }

        // 【做什么】训练模式用：对外暴露某斗士的固定出生点坐标（复用 GetSpawnPointFor）
        public Vector3 GetSpawnPositionFor(FighterController f)
        {
            if (f == null) return transform.position;
            return GetSpawnPointFor(f).position;
        }

        // 【做什么】把每个玩家的角色头像绑定到菱形 HUD（读 FighterData.portraitIcon）
        private void BindPortraits()
        {
            var players = GameManager.Instance != null ? GameManager.Instance.ActivePlayers : null;
            if (players == null) return;

            foreach (var f in players)
            {
                if (f == null || f.fighterData == null) continue;
                int id = f.playerID;
                if (id < 0 || id >= _damageDisplays.Length || _damageDisplays[id] == null) continue;
                _damageDisplays[id].SetPortrait(f.fighterData.portraitIcon);
            }
        }

        // 【做什么】时间到判胜：命数多者胜；同命数比击飞值（小者胜）；都相同 = 平局
        // 【返回】胜者 playerID；-1 = 平局/无胜者
        private int DecideWinnerByTime()
        {
            var players = GameManager.Instance != null ? GameManager.Instance.ActivePlayers : null;
            if (players == null || players.Count == 0) return -1;

            FighterController best = null;
            bool draw = false;

            foreach (var p in players)
            {
                if (p == null) continue;
                if (best == null) { best = p; continue; }

                int cmp = CompareWinner(p, best);
                if (cmp > 0) { best = p; draw = false; }   // 出现更优者
                else if (cmp == 0) { draw = true; }        // 与当前最优并列
            }

            return (best != null && !draw) ? best.playerID : -1;
        }

        // 【做什么】比较两名玩家：>0 a 更优，<0 b 更优，0 持平（命数优先，其次击飞值小者优）
        private static int CompareWinner(FighterController a, FighterController b)
        {
            if (a.remainingStocks != b.remainingStocks)
                return a.remainingStocks > b.remainingStocks ? 1 : -1;
            if (!Mathf.Approximately(a.CurrentDamage, b.CurrentDamage))
                return a.CurrentDamage < b.CurrentDamage ? 1 : -1;
            return 0;
        }

        // 【做什么】重开后清零：比分、命数、伤害显示全部归位
        public void StopTrainingMatch()
        {
            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match,
                    "[StopTrainingMatch] 停协程 来自：" + new System.Diagnostics.StackTrace(1, false).GetFrame(1));

            if (matchCoroutine != null)
            {
                StopCoroutine(matchCoroutine);
                matchCoroutine = null;
            }
            IsMatchActive = false;
            _matchStarted = false;
            _isMatchEnding = false;
            _trainingMode = false;
            StopEndSequence();
            if (countdownUI != null) countdownUI.Hide();
        }

        public void ResetMatchData()
        {
            // 【M24·诊断】记录是谁在清场（仅在开启 Match 调试通道时）
            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match,
                    "[ResetMatchData] 调用来自：" + new System.Diagnostics.StackTrace(1, false).GetFrame(1));

            // 1. 停掉正在跑的比赛流程 —— 关键！否则旧 MatchFlow 协程还活着，对局会"继续"
            if (matchCoroutine != null) { StopCoroutine(matchCoroutine); matchCoroutine = null; }
            IsMatchActive = false;
            _matchStarted = false;        // 关键：让下次进 Battle 能重新 StartMatch
            _isMatchEnding = false;
            _matchStartTime = 0f;
            StopEndSequence();

            if (countdownUI != null) countdownUI.Hide();   // 清掉残留的倒计时文字

            // 2. 计时器复位
            MatchTimeRemaining = settings.matchTimeSeconds;
            OnTimerUpdated?.Invoke(MatchTimeRemaining);   // 立刻刷新倒计时文本

            // 3. 斗士复位（伤害/命数/位置/状态）
            foreach (var f in GameManager.Instance.ActivePlayers)
                if (f != null) f.ResetForMatch(GetSpawnPointFor(f).position);   //开局固定出生点

            // 4. HUD 复位（命数用 settings.stockCount，别硬编码 3）
            for (int i = 0; i < _damageDisplays.Length; i++)
                if (_damageDisplays[i] != null) _damageDisplays[i].SetPercent(0);
            for (int i = 0; i < _stockDisplays.Length; i++)
                if (_stockDisplays[i] != null) _stockDisplays[i].SetStock(settings.stockCount);

            // 5. 注册表与 ActivePlayers 保持一致（别留空，否则 OnDestroy 退订会漏）
            _registeredFighters.Clear();
            foreach (var f in GameManager.Instance.ActivePlayers)
                if (f != null) _registeredFighters.Add(f);

            // 5.5 清理死键：被销毁旧斗士的委托缓存（M6-D1 开局销毁重建会留下悬空键，不清会逐局累积）
            foreach (var dead in _damagedHandlers.Keys.Where(k => k == null).ToList()) _damagedHandlers.Remove(dead);
            foreach (var dead in _killedHandlers.Keys.Where(k => k == null).ToList()) _killedHandlers.Remove(dead);

            // 6. 清空 KO 统计
            for (int i = 0; i < _koCounts.Length; i++) _koCounts[i] = 0;
            _matchHadKo = false;   // 【M8-D2】新一局复位收场音标记
        }

        #endregion
    }
}
