using System.Collections.Generic;
using System.Linq;
using SuperSmashLike.Competition;
using SuperSmashLike.Managers;
using UnityEngine;
// ============================================================
// CompetitionManager — M11 赛事总控（锦标赛 / 联赛 / 团队 / 闯关 / 无尽 / 挑战）
// 职责：
//   1. 持有当前赛事的进度状态（bracket / 积分 / 关卡 / 连胜）
//   2. 按赛事规则准备"下一场"并驱动 GameManager 进入 Battle
//   3. 消费对局结果（MatchManager.OnGameOver）推进赛事
//   4. 提供 UI 需要读取的只读状态
// 架构位置：Core 层（运行时单例，跨状态存活）
// 依赖：GameManager（强制阵容 / 状态切换）、MatchManager（结果事件）、
//       GameSettings（角色表 / 舞台表）、CompetitionStore（成就持久化）
//
// 【重点】赛事对局不经过选人/选图/规则三段界面：
//   BeginMatch() 直接写入 GameManager.forcedSlots + 选定舞台，再切 Battle。
//   FighterSpawnService 优先读 forcedSlots，因此无需改选人流程。
// ============================================================
namespace SuperSmashLike.Core
{
    public class CompetitionManager : MonoBehaviour
    {
        public static CompetitionManager Instance { get; private set; }

        // 【做什么】在没有实例时创建（主菜单入口调用）
        public static CompetitionManager EnsureInstance()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("CompetitionManager");
            Instance = go.AddComponent<CompetitionManager>();
            DontDestroyOnLoad(go);
            return Instance;
        }

        #region 1. 只读状态

        public CompetitionMode Mode { get; private set; } = CompetitionMode.None;
        public TournamentBracket Bracket { get; private set; }
        public LeagueScheduler League { get; private set; }

        public List<ArcadeStageDef> ArcadeStages { get; private set; } = new();
        public int ArcadeIndex { get; private set; }
        public int ArcadeScore { get; private set; }
        public int ArcadeLives { get; private set; } = 3;
        public int ArcadeContinues { get; private set; } = 3;
        public List<string> ArcadeGrades { get; } = new();

        public int EndlessRound { get; private set; }
        public int EndlessStreak { get; private set; }
        public int EndlessBest { get; private set; }

        public List<ChallengeSpec> ChallengeSpecs { get; private set; } = new();
        public ChallengeSpec ActiveChallenge { get; private set; }

        public bool IsActive => Mode != CompetitionMode.None;
        public bool AwaitingAdvance { get; private set; }
        public string LastSummary { get; private set; } = "";

        // 当前对局的对手信息（UI / 结算显示用）
        public string CurrentOpponentName { get; private set; } = "";
        public string CurrentMatchLabel { get; private set; } = "";

        // 本赛季人类是否获胜（用于结算）
        public bool LastHumanWon { get; private set; }

        #endregion

        #region 2. 运行时私有

        private const int HumanPid = 0;
        private const int OpponentPid = 1;

        private bool _subscribed;
        private GameState _lastState = GameState.Title;
        private int _lastResultFrame = -1;

        // 团队赛：每个 playerID 的队伍（0=红 1=蓝）
        public int[] TeamOf { get; private set; } = { 0, 1, 0, 1 };

        #endregion

        #region 3. 生命周期

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void OnEnable() => Subscribe();
        private void OnDisable() => Unsubscribe();

        private void Update()
        {
            // 【M23·R1 】重开标记的延迟解除：等对局真的跑起来（或超时兜底）
            TickRestartGuard();

            // 【提示】结算推进已改由 ResultsPanel 的「继续赛事」按钮显式调用
            // ContinueFromResult()。这里不再轮询确认键 —— 避免与 EventSystem /
            // 结算面板自身的按键处理同帧重复触发，出现“一下跳过两场”。
        }

        // 【做什么】结算界面点「继续赛事」：推进到下一场，或收尾回主菜单
        // 【注意】入口只有一个（ResultsPanel），保证不会重复推进
        public void ContinueFromResult()
        {
            if (!IsActive) return;
            if (!AwaitingAdvance) return;

            var gm = GameManager.Instance;
            if (gm != null && gm.externalFreeze)
            {
                gm.externalFreeze = false;
                gm.ApplyTimeScale();
            }

            AdvanceAfterMatch();
        }

        private void Subscribe()
        {
            if (_subscribed) return;
            if (GameManager.Instance != null)
                GameManager.Instance.OnGameStateChanged += OnGameStateChanged;

            if (MatchManager.Instance != null)
                MatchManager.Instance.OnGameOver += OnMatchOver;

            _subscribed = true;
        }

        // 【做什么】进入 Battle 时补订 MatchManager（它在场景里，Awake 可能晚于本管理器）
        // 【注意】先退订再订阅，保证多次进 Battle 只保留一份委托
        private void EnsureMatchSubscription()
        {
            var mm = MatchManager.Instance;
            if (mm == null) return;
            mm.OnGameOver -= OnMatchOver;
            mm.OnGameOver += OnMatchOver;
        }

        private void Unsubscribe()
        {
            if (!_subscribed) return;
            if (GameManager.Instance != null)
                GameManager.Instance.OnGameStateChanged -= OnGameStateChanged;
            if (MatchManager.Instance != null)
                MatchManager.Instance.OnGameOver -= OnMatchOver;
            _subscribed = false;
        }

        private void OnGameStateChanged(GameState s)
        {
            // MatchManager 在场景里，准备工作完成后再补订阅一次
            if (s == GameState.Battle) EnsureMatchSubscription();
            _lastState = s;
        }

        #endregion

        #region 4. 启动入口（主菜单调用）

        // 【做什么】锦标赛：count 名参赛者（含 1 名人类），单败淘汰
        public void StartTournament(int participantCount, int cpuDifficulty)
        {
            var players = BuildCompetitors(participantCount, cpuDifficulty);
            Bracket = new TournamentBracket();
            Bracket.Build(players, randomize: true);

            Mode = CompetitionMode.Tournament;
            AwaitingAdvance = false;
            LastRunWasArcade = false;
            LastSummary = $"锦标赛 · {participantCount} 人单败淘汰";

            BeginNextTournamentMatch();
        }

        // 【做什么】联赛：count 名参赛者单循环积分
        public void StartLeague(int participantCount, int cpuDifficulty)
        {
            var players = BuildCompetitors(participantCount, cpuDifficulty);
            League = new LeagueScheduler();
            League.Build(players);

            Mode = CompetitionMode.League;
            AwaitingAdvance = false;
            LastRunWasArcade = false;
            LastSummary = $"联赛 · {participantCount} 人单循环（{League.TotalFixtures} 场）";

            BeginNextLeagueMatch();
        }

        // 【做什么】团队赛：2v2，红蓝分队，关闭友军伤害
        public void StartTeam(int cpuDifficulty)
        {
            Mode = CompetitionMode.Team;
            TeamOf = new[] { 0, 1, 0, 1 };          // P1P3 红 / P2P4 蓝
            AwaitingAdvance = false;
            LastRunWasArcade = false;
            LastSummary = "团队赛 · 2v2 红蓝对抗";

            var gm = GameManager.Instance;
            if (gm != null)
            {
                // 【M18·缺口1】人数口径统一走 ApplyCountsToSlots，同步 slotKinds / playerCount / aiCount，
                //   避免"字段改了但槽位没改"的脱节。
                gm.ApplyCountsToSlots(1, 3);
                gm.gameSettings.enableTeamMode = true;
                gm.gameSettings.enableFriendlyFire = false;
                gm.gameSettings.stockCount = 3;
            }

            PrepareSlots(
                new[] { "P1", "CPU1", "CPU2", "CPU3" },
                new[] { false, true, true, true },
                cpuDifficulty, teamMode: true);

            GoBattle("团队赛 · 2v2");
        }

        // 【做什么】M11-4 只准备锦标赛对阵表，不立刻开打
        // 【为什么】玩家要先在对阵表上看到"谁打谁、怎么晋级"，再决定开赛
        public void PrepareTournament(int participantCount, int cpuDifficulty)
        {
            var players = BuildCompetitors(participantCount, cpuDifficulty);

            Bracket = new TournamentBracket();
            Bracket.Build(players, randomize: true);

            Mode = CompetitionMode.Tournament;
            AwaitingAdvance = false;
            LastRunWasArcade = false;
            LastSummary = $"锦标赛 · {participantCount} 人单败淘汰";
        }

        // 【做什么】从对阵表确认后开始第一场（或继续下一场）
        public void ContinueTournamentFromBracket()
        {
            if (Bracket == null) return;
            if (Bracket.IsFinished) { FinishCompetition(); return; }
            BeginNextTournamentMatch();
        }

        // 【做什么】经典闯关：从第一关开始
        public void StartArcade(int difficulty)
        {
            ArcadeStages = ArcadeCatalog.BuildDefaultStages();
            ArcadeIndex = 0;
            ArcadeScore = 0;
            ArcadeLives = 3;
            ArcadeContinues = 3;
            ArcadeGrades.Clear();
            _arcadeDifficulty = Mathf.Clamp(difficulty, 0, 3);

            Mode = CompetitionMode.Arcade;
            AwaitingAdvance = false;
            LastRunWasArcade = true;
            LastSummary = "经典闯关 · 分支路线";

            // 【M22·角色专属】按当前选定角色生成专属章节与路线：
            //   关卡结构（层数/奖励/难度）沿用通用表，只是把"显示名"与"对手"换成该角色的版本。
            RefreshArcadeProfile();
            ArcadeProfile?.ApplyTo(
                ArcadeMap = BranchMap.BuildArcade(_arcadeDifficulty));

            // 【M11-2】难度确认后不直接开打：先建分支图，交给路线选择页
            if (ArcadeMap == null) ArcadeMap = BranchMap.BuildArcade(_arcadeDifficulty);
            _pendingBranchKind = 0;

            LastSummary = $"{ArcadeProfile?.chapterTitle ?? "经典闯关"} · 分支路线";
        }

        // 【M11-2】分支路线：闯关 / 无尽共用
        public BranchMap ArcadeMap { get; private set; }
        public BranchMap EndlessMap { get; private set; }
        private int _pendingBranchKind;   // 0=闯关 1=无尽

        // 【做什么】按分支节点开打（由 RouteMapPanel 确认路线后调用）
        public void StartArcadeNode(BranchMap map, BranchNode node)
        {
            if (node == null) { FinishCompetition(); return; }

            ArcadeMap = map;
            ArcadeIndex = node.row;      // 层号即进度

            var pool = ResolveFighterPool();
            FighterData fd = ResolveFighterDataByName(node.opponentFighter, pool, node.row);

            PrepareDuel(fd, node.cpuDifficulty, node.label);
            ApplySpecialRule(RuleFromReward(node.reward));

            var gm = GameManager.Instance;
            if (gm != null)
            {
                gm.gameSettings.matchMode = GameSettings.MatchMode.Stock;
                gm.gameSettings.stockCount = Mathf.Clamp(ArcadeLives, 1, 3);
                gm.gameSettings.cpuDifficulty = node.cpuDifficulty;
            }

            LastSummary = $"闯关 · {node.label}（第 {node.row + 1}/{map.RowCount} 层）";
            GoBattle(LastSummary);
        }

        // 【做什么】无尽模式按分支节点开打
        public void StartEndlessNode(BranchMap map, BranchNode node)
        {
            if (node == null) { FinishCompetition(); return; }

            EndlessMap = map;
            EndlessRound = node.row + 1;

            var pool = ResolveFighterPool();
            var fd = pool.Count > 0 ? pool[Random.Range(0, pool.Count)] : null;

            PrepareDuel(fd, node.cpuDifficulty, node.label);
            ApplySpecialRule(RuleFromReward(node.reward));

            var gm = GameManager.Instance;
            if (gm != null)
            {
                gm.gameSettings.matchMode = GameSettings.MatchMode.Stock;
                gm.gameSettings.stockCount = Mathf.Clamp(EndlessLives, 1, 3);
                gm.gameSettings.cpuDifficulty = node.cpuDifficulty;
            }

            LastSummary = $"无尽 · 第 {EndlessRound} 波 · {node.label}";
            GoBattle(LastSummary);
        }

        // 奖励 → 特殊规则
        private static string RuleFromReward(BranchReward r) => r switch
        {
            BranchReward.LowGravity => "lowGravity",
            BranchReward.Giant => "giant",
            BranchReward.SpeedUp => "speedUp",
            _ => "",
        };

        #region 分支奖励入口

        public void ApplyArcadeHeal(float percent)
        {
            _arcadePendingHeal = Mathf.Max(_arcadePendingHeal, percent);
        }

        public void ApplyArcadeExtraLife(int count)
        {
            ArcadeLives = Mathf.Clamp(ArcadeLives + count, 1, 9);
        }

        public void ApplyArcadeExtraContinue(int count)
        {
            ArcadeContinues = Mathf.Clamp(ArcadeContinues + count, 0, 9);
        }

        public void ApplyArcadeBonusScore(int amount)
        {
            ArcadeScore += Mathf.Max(0, amount);
        }

        private float _arcadePendingHeal;
        private int ArcadeLivesBaseline = 3;

        #endregion


        // 【做什么】无尽模式：随机对手，每 5 轮提升难度
        public void StartEndless(int startDifficulty)
        {
            Mode = CompetitionMode.Endless;
            EndlessRound = 1;
            EndlessStreak = 0;
            _endlessDifficulty = Mathf.Clamp(startDifficulty, 0, 3);
            EndlessBest = CompetitionStore.Data != null ? CompetitionStore.Data.endlessBestStreak : 0;
            AwaitingAdvance = false;
            LastRunWasArcade = false;
            LastSummary = "无尽模式 · 分支路线";

            // 【M11-2】同样先建分支图，交给路线选择页
            EndlessMap = BranchMap.BuildEndless(_endlessDifficulty);
        }

        // 无尽模式命数（分支奖励可加命）
        public int EndlessLives { get; private set; } = 2;

        public void SetEndlessLives(int v) => EndlessLives = Mathf.Clamp(v, 1, 9);

        // 【做什么】挑战模式：打指定挑战
        public void StartChallenge(ChallengeSpec spec)
        {
            if (spec == null) return;

            ChallengeSpecs = ChallengeCatalog.BuildDefault();
            ActiveChallenge = spec;
            Mode = CompetitionMode.Challenge;
            AwaitingAdvance = false;
            LastRunWasArcade = false;
            LastSummary = $"挑战 · {spec.title}";

            _challengeDamageTaken = 0f;
            _challengeParryStreak = 0;
            _challengeMaxParryStreak = 0;
            _challengeMaxCombo = 0;
            _challengeMaxComboDamage = 0f;
            _challengeElapsed = 0f;
            _challengeSmashKills = 0;
            _challengeStarted = false;

            StartChallengeMatch(spec);
        }

        #endregion

        #region 5. 对局准备

        private int _arcadeDifficulty = 1;
        private int _endlessDifficulty = 1;

        // 【做什么】建立参赛者列表：1 个人类 + (count-1) 个 CPU
        private List<Competitor> BuildCompetitors(int count, int cpuDifficulty)
        {
            count = Mathf.Clamp(count, 2, 16);

            var list = new List<Competitor>();
            var pool = ResolveFighterPool();

            list.Add(new Competitor
            {
                id = 0,
                displayName = "P1",
                isHuman = true,
                fighterAssetName = pool.Count > 0 ? pool[0].name : "",
            });

            for (int i = 1; i < count; i++)
            {
                list.Add(new Competitor
                {
                    id = i,
                    displayName = $"CPU{i}",
                    isHuman = false,
                    cpuDifficulty = cpuDifficulty,
                    fighterAssetName = pool.Count > 0 ? pool[i % pool.Count].name : "",
                });
            }
            return list;
        }

        // 【做什么】把参赛者写成 GameManager.forcedSlots（1v1：槽 A=人类，槽 B=对手）
        private void PrepareSlots(string[] names, bool[] isCpu, int difficulty, bool teamMode = false)
        {
            var gm = GameManager.Instance;
            if (gm == null) return;

            var pool = ResolveFighterPool();
            gm.forcedSlots.Clear();

            for (int i = 0; i < names.Length; i++)
            {
                FighterData fd = ResolveFighterDataByName(null, pool, i);
                gm.forcedSlots.Add(new GameManager.ForcedSlot
                {
                    fighterData = fd,
                    isCpu = isCpu[i],
                    cpuDifficulty = difficulty,
                    displayName = names[i],
                });
            }

            gm.gameSettings.enableTeamMode = teamMode;
            gm.gameSettings.enableFriendlyFire = false;
        }

        // 【做什么】1v1 强制阵容：人类槽 + 指定对手
        private void PrepareDuel(FighterData opponent, int difficulty, string opponentName)
        {
            var gm = GameManager.Instance;
            if (gm == null) return;

            gm.forcedSlots.Clear();

            // 人类槽：沿用选人结果，没有则取角色表第一个
            FighterData human = gm.gameSettings.GetSelection(0);
            if (human == null)
            {
                var pool = ResolveFighterPool();
                human = pool.Count > 0 ? pool[0] : null;
            }

            if (opponent == null) opponent = human;

            gm.forcedSlots.Add(new GameManager.ForcedSlot
            {
                fighterData = human,
                isCpu = false,
                cpuDifficulty = difficulty,
                displayName = "P1",
            });
            gm.forcedSlots.Add(new GameManager.ForcedSlot
            {
                fighterData = opponent,
                isCpu = true,
                cpuDifficulty = difficulty,
                displayName = opponentName,
            });

            gm.gameSettings.enableTeamMode = false;
            gm.gameSettings.enableFriendlyFire = false;
            CurrentOpponentName = opponentName;
        }

        // 【做什么】进入 Battle：清冻结、切状态
        private void GoBattle(string label)
        {
            CurrentMatchLabel = label;

            var gm = GameManager.Instance;
            if (gm == null) return;

            gm.externalFreeze = false;
            EnsureMatchSubscription();      // 本场景的 MatchManager 实例可能已换

            // 【M24·关键修复】若当前**已经在 Battle**（例如重开后从章节面板直接开打、
            //   或连续选关），SwitchState(Battle) 不会触发 OnGameStateChanged（state 没变），
            //   于是 MatchManager 那套"进战斗就开赛"的逻辑永远不会跑 ——
            //   实测表现：state=Battle 但 matchCoroutine=无、倒计时不出现、界面停在上一局。
            //   【修法】这种情况显式让 MatchManager 重新开赛。
            bool alreadyInBattle = gm.CurrentGameState == GameState.Battle;

            gm.SwitchState(GameState.Battle);
            gm.ApplyTimeScale();

            if (alreadyInBattle)
            {
                var mm = SuperSmashLike.Managers.MatchManager.Instance;
                if (mm != null)
                {
                    if (SmashDebug.IsOn(DebugChannel.Match))
                        SmashDebug.Log(DebugChannel.Match, "[GoBattle] 已在 Battle，显式重新开赛");
                    mm.ForceRestartMatch();
                }
            }

            // 【M23·R1 二次补修】这里**不能**解除"重开中"标记。
            //   解除时机推迟到"对局真正开始跑"（见 TickRestartGuard）。
            QueueRestartGuardRelease();
        }

        // ------------------------------------------------------------------
        // 【M11-5】赛事单场"先进选人、确认后才开打"
        //   Begin*Match 的人类对局不再直接 GoBattle，而是先：
        //     记住待开对手 → RequestCompetitionMatch() 置标志并切去选人界面
        //   CharacterSelectPanel 确认后回调 ResolveSelectionFollowUp()。
        // ------------------------------------------------------------------

        // 选人确认后要做什么
        private enum SelectionFollowUp
        {
            None,          // 未在赛事选人中
            LaunchAppMatch, // 对决式：起手本场（锦标赛 / 联赛）
            OpenEndless,   // 无尽：先建难度与路线选页
            OpenArcade,    // 冒险：先确定角色，再按角色生成专属章节与路线（M22）
        }

        private SelectionFollowUp _followUp = SelectionFollowUp.None;

        // 待开对局的对手参数（对决式用；无尽不设）
        private FighterData _pendingOpponent;
        private int _pendingDifficulty;
        private string _pendingName;

        // 【做什么】记录对决式待开对局并进选人界面
        private void OpenCharacterSelectForAppMatch(FighterData opponent, int difficulty, string opponentName)
        {
            _pendingOpponent = opponent;
            _pendingDifficulty = difficulty;
            _pendingName = opponentName;
            _followUp = SelectionFollowUp.LaunchAppMatch;

            BeginCompetitionCharacterSelect();
        }

        // 【做什么】无尽模式：从主菜单先进选人，确认后再开难度页
        // 【为什么】无尽要求"先确定角色，再进行难度与路线"（用户 M11-5 需求）
        public void OpenCharacterSelectForEndless()
        {
            _followUp = SelectionFollowUp.OpenEndless;
            BeginCompetitionCharacterSelect();
        }

        // 【做什么·M22】冒险模式：从主菜单先进选人，确认后再进章节页
        // 【为什么】主人要求"每个角色都有自己的剧情故事，按角色走对应关卡"。
        //   角色必须先定下来，剧情与关卡才能按角色生成；
        //   而且选人界面本来就能看到角色长什么样、招式是什么，比在冒险面板里下拉更直观。
        public void OpenCharacterSelectForArcade()
        {
            _followUp = SelectionFollowUp.OpenArcade;
            BeginCompetitionCharacterSelect();
        }

        // 【做什么】统一入口：置 1v1 选人 → 切去选人界面
        private void BeginCompetitionCharacterSelect()
        {
            var gm = GameManager.Instance;
            if (gm == null) { _followUp = SelectionFollowUp.None; return; }

            // 【M11-5】赛事单场只让玩家选 P1：1 个人类槽、0 个 CPU 槽。
            //   CPU 对手由 PrepareDuel 用 forcedSlots 预置，不在选人界面手动挑。
            // 【M18·缺口1】走 ApplyCountsToSlots，槽位与计数字段一起改。
            gm.ApplyCountsToSlots(1, 0);
            gm.RequestCompetitionMatch();
        }

        // 【做什么】选人界面确认后调用：按 follow-up 分流
        public void ResolveSelectionFollowUp()
        {
            var mode = _followUp;
            _followUp = SelectionFollowUp.None;

            var gm = GameManager.Instance;
            if (gm != null) gm.CancelCompetitionMatchRequest();

            switch (mode)
            {
                case SelectionFollowUp.LaunchAppMatch:
                    LaunchPendingDuel();
                    break;

                case SelectionFollowUp.OpenEndless:
                    OpenEndlessAfterSelect();
                    break;

                case SelectionFollowUp.OpenArcade:
                    OpenArcadeAfterSelect();
                    break;

                default:
                    break;
            }
        }

        // 【做什么·M22】冒险：选人确认后进入"章节面板"（展示该角色的专属章节）
        private void OpenArcadeAfterSelect()
        {
            // 从"赛事选人"态切回菜单态，让 UIFlowController 收起选人界面；
            // ArcadePanel 是独立 Canvas，会叠加在主菜单之上。
            var gm = GameManager.Instance;
            if (gm != null) gm.SwitchState(GameState.Title);

            SuperSmashLike.UI.ArcadePanel.Show();
        }

        // 【做什么·M22】当前冒险模式选定的角色档案
        // 【为什么缓存在这里】选人界面确认后角色就定了，后面建图、播剧情、
        //   写章节标题都要用它；每次去查 GameSettings.GetSelection(0) 也行，
        //   但赛事中途切到别的角色（例如用 forcedSlots）时容易读到货不对板的值。
        public Competition.ArcadeCharacterProfile ArcadeProfile { get; private set; }

        /// <summary>按当前选定角色刷新档案（进冒险面板、开始闯关时都应调一次）</summary>
        public Competition.ArcadeCharacterProfile RefreshArcadeProfile()
        {
            var gm = GameManager.Instance;
            var fd = gm != null && gm.gameSettings != null ? gm.gameSettings.GetSelection(0) : null;
            ArcadeProfile = Competition.ArcadeCharacterCatalog.Resolve(fd);
            return ArcadeProfile;
        }

        // 【做什么】对决式：用玩家刚选的角色重开这场比赛
        // 【为什么】PrepareDuel 内 human = gameSettings.GetSelection(0)，
        //   选人确认后该值即为玩家所选角色。
        private void LaunchPendingDuel()
        {
            string label = LastSummary;
            if (string.IsNullOrEmpty(label))
                label = _pendingName != null ? $"赛事 · VS {_pendingName}" : "赛事对局";

            PrepareDuel(_pendingOpponent, _pendingDifficulty, _pendingName);
            _pendingOpponent = null;
            _pendingName = null;

            GoBattle(label);
        }

        // 【做什么】无尽：选人确认后进入难度选择页（随后走路线）
        private void OpenEndlessAfterSelect()
        {
            // 从"赛事选人"态切回菜单态，让 UIFlowController 隐藏选人界面；
            // EndlessPanel 是独立 Canvas 的动态 Competition 面板，叠加在主菜单之上。
            var gm = GameManager.Instance;
            if (gm != null) gm.SwitchState(GameState.Title);

            // 起始难度沿用内部分档值（默认普通）；后续在难度页微调
            SuperSmashLike.UI.EndlessPanel.Show();
        }

        #endregion

        #region 6. 锦标赛推进

        private void BeginNextTournamentMatch()
        {
            if (Bracket == null) { FinishCompetition(); return; }

            var m = Bracket.NextPlayable();
            if (m == null) { FinishCompetition(); return; }

            // 人类是否在其中
            var humanComp = Bracket.Find(0);
            bool humanInvolved = m.slotA == 0 || m.slotB == 0;

            if (!humanInvolved)
            {
                // 纯 CPU 对局：按难度模拟一场，直接写入结果
                int a = m.slotA, b = m.slotB;
                var ca = Bracket.Find(a);
                var cb = Bracket.Find(b);
                // 难度高者胜率更高，但保留随机性
                int da = ca != null ? ca.cpuDifficulty : 1;
                int db = cb != null ? cb.cpuDifficulty : 1;
                float pa = 0.5f + (da - db) * 0.15f;
                bool aWins = Random.value < pa;

                Bracket.ReportResult(m.round, m.indexInRound, aWins ? a : b, 0, 0);
                Bracket.AutoAdvanceByes();
                // 继续找下一场（可能是人类场，也可能还是 CPU 场）
                BeginNextTournamentMatch();
                return;
            }

            _currentBracketMatch = m;
            int opponentId = m.slotA == 0 ? m.slotB : m.slotA;
            var opponent = Bracket.Find(opponentId);
            var pool = ResolveFighterPool();
            FighterData fd = ResolveFighterDataByName(opponent?.fighterAssetName, pool, opponentId);

            string roundName = RoundName(m.round, Bracket.RoundCount);
            LastSummary = $"锦标赛 · {roundName} · 第 {m.indexInRound + 1}/{Bracket.MatchCountInRound(m.round)} 场";

            // 【M11-5】人类场先复用普通选人界面选本场角色，确认后由
            //   LaunchPendingDuel() 起手（用刚选的角色）。
            OpenCharacterSelectForAppMatch(fd, opponent?.cpuDifficulty ?? 1,
                opponent?.displayName ?? "CPU");
        }

        private BracketMatch _currentBracketMatch;

        private void BeginNextLeagueMatch()
        {
            if (League == null) { FinishCompetition(); return; }

            var f = League.NextPlayable();
            if (f == null) { FinishCompetition(); return; }

            bool humanInvolved = f.slotA == 0 || f.slotB == 0;

            if (!humanInvolved)
            {
                int a = f.slotA, b = f.slotB;
                var ca = League.Find(a);
                var cb = League.Find(b);
                int da = ca != null ? ca.cpuDifficulty : 1;
                int db = cb != null ? cb.cpuDifficulty : 1;
                float pa = 0.5f + (da - db) * 0.15f;
                bool aWins = Random.value < pa;

                int winner = aWins ? a : b;
                int ka = aWins ? 2 : 1;
                int kb = aWins ? 1 : 2;
                League.ReportResult(f.index, winner, ka, kb);
                BeginNextLeagueMatch();
                return;
            }

            _currentLeagueFixture = f;
            int opponentId = f.slotA == 0 ? f.slotB : f.slotA;
            var opponent = League.Find(opponentId);
            var pool = ResolveFighterPool();
            FighterData fd = ResolveFighterDataByName(opponent?.fighterAssetName, pool, opponentId);

            LastSummary = $"联赛 · 第 {f.round + 1} 轮 · 第 {League.PlayedFixtures + 1}/{League.TotalFixtures} 场";

            // 【M11-5】人类场先进选人，确认后起手
            OpenCharacterSelectForAppMatch(fd, opponent?.cpuDifficulty ?? 1,
                opponent?.displayName ?? "CPU");
        }

        private LeagueFixture _currentLeagueFixture;

        private static string RoundName(int round, int roundCount)
        {
            int remaining = roundCount - round;
            if (remaining == 1) return "决赛";
            if (remaining == 2) return "半决赛";
            if (remaining == 3) return "八强赛";
            return $"第 {round + 1} 轮";
        }

        #endregion

        #region 7. 闯关 / 无尽 / 挑战推进

        private void BeginArcadeStage()
        {
            if (ArcadeIndex >= ArcadeStages.Count) { FinishCompetition(); return; }

            var def = ArcadeStages[ArcadeIndex];
            def.cpuDifficulty = Mathf.Clamp(def.cpuDifficulty + _arcadeDifficulty, 0, 3);

            var pool = ResolveFighterPool();
            FighterData fd = ResolveFighterDataByName(def.opponentFighter, pool, ArcadeIndex);

            PrepareDuel(fd, def.cpuDifficulty, def.stageName);
            ApplySpecialRule(def.specialRule);

            var gm = GameManager.Instance;
            if (gm != null)
            {
                // 闯关用命数制；限时关用时间制
                gm.gameSettings.matchMode = def.isTimed
                    ? GameSettings.MatchMode.Time
                    : GameSettings.MatchMode.Stock;
                gm.gameSettings.stockCount = Mathf.Clamp(ArcadeLives, 1, 3);
                if (def.isTimed) gm.gameSettings.matchTimeSeconds = def.timeLimit;
            }

            LastSummary = $"闯关 · {def.stageName}（{ArcadeIndex + 1}/{ArcadeStages.Count}）";
            GoBattle(LastSummary);
        }

        private void BeginEndlessRound()
        {
            // 每 5 轮提升一档难度
            int diff = Mathf.Clamp(_endlessDifficulty + (EndlessRound - 1) / 5, 0, 3);

            var pool = ResolveFighterPool();
            var fd = pool.Count > 0 ? pool[Random.Range(0, pool.Count)] : null;
            string name = $"第 {EndlessRound} 轮 · {fd?.fighterName ?? "CPU"}";

            PrepareDuel(fd, diff, name);

            var gm = GameManager.Instance;
            if (gm != null)
            {
                gm.gameSettings.matchMode = GameSettings.MatchMode.Stock;
                gm.gameSettings.stockCount = 2;
                gm.gameSettings.cpuDifficulty = diff;
            }

            LastSummary = $"无尽 · 第 {EndlessRound} 轮（连胜 {EndlessStreak}）";
            GoBattle(LastSummary);
        }

        private void StartChallengeMatch(ChallengeSpec spec)
        {
            var pool = ResolveFighterPool();
            var fd = pool.Count > 0 ? pool[spec.id.Length % pool.Count] : null;

            PrepareDuel(fd, spec.cpuDifficulty, $"挑战 · {spec.title}");

            var gm = GameManager.Instance;
            if (gm != null)
            {
                gm.gameSettings.matchMode = GameSettings.MatchMode.Stock;
                gm.gameSettings.stockCount = Mathf.Clamp(spec.thresholdB > 0 ? spec.thresholdB : 3, 1, 3);
                if (spec.kind == ChallengeKind.StockLimit)
                    gm.gameSettings.stockCount = 1;
                gm.gameSettings.cpuDifficulty = spec.cpuDifficulty;
            }

            ApplySpecialRule(spec.kind switch
            {
                ChallengeKind.LowGravity => "lowGravity",
                ChallengeKind.GiantKiller => "giant",
                _ => "",
            });

            GoBattle($"挑战 · {spec.title}");
        }

        // 【做什么】关卡特殊规则：低重力 / 巨大化 / 伤害倍率 / 高速
        // 【注意】通过 GameSettings + FighterController 的公开字段生效，不改资产
        private void ApplySpecialRule(string rule)
        {
            var gm = GameManager.Instance;
            if (gm == null) return;

            switch (rule)
            {
                case "lowGravity":
                    gm.gameSettings.damageRatio = 1f;
                    _pendingGravityMul = 0.55f;
                    break;
                case "giant":
                    _pendingScaleMul = 1.6f;
                    break;
                case "damageUp":
                    gm.gameSettings.damageRatio = 1.5f;
                    break;
                case "speedUp":
                    _pendingSpeedMul = 1.35f;
                    break;
                default:
                    _pendingGravityMul = 1f;
                    _pendingScaleMul = 1f;
                    _pendingSpeedMul = 1f;
                    break;
            }
        }

        private float _pendingGravityMul = 1f;
        private float _pendingScaleMul = 1f;
        private float _pendingSpeedMul = 1f;

        // 【做什么】对局开始后把上一关的特殊规则应用到实际斗士（由 MatchManager 调用）
        public void ApplyPendingModifiersToFighters()
        {
            if (Mathf.Approximately(_pendingGravityMul, 1f)
                && Mathf.Approximately(_pendingScaleMul, 1f)
                && Mathf.Approximately(_pendingSpeedMul, 1f)) return;

            var gm = GameManager.Instance;
            if (gm == null) return;

            foreach (var f in gm.ActivePlayers)
            {
                if (f == null) continue;

                // 只对 CPU 侧（playerID != 0）应用关卡强化
                bool isOpponent = f.playerID != HumanPid;

                if (!Mathf.Approximately(_pendingGravityMul, 1f))
                    f.gravityScale *= _pendingGravityMul;

                if (isOpponent && !Mathf.Approximately(_pendingScaleMul, 1f))
                    f.transform.localScale *= _pendingScaleMul;

                if (isOpponent && !Mathf.Approximately(_pendingSpeedMul, 1f)
                    && f.fighterData != null)
                {
                    f.fighterData.walkSpeed *= _pendingSpeedMul;
                    f.fighterData.runSpeed *= _pendingSpeedMul;
                }
            }

            _pendingGravityMul = 1f;
            _pendingScaleMul = 1f;
            _pendingSpeedMul = 1f;
        }

        #endregion

        #region 8. 结果消费

        private float _challengeDamageTaken;
        private int _challengeParryStreak;
        private int _challengeMaxParryStreak;
        private int _challengeMaxCombo;
        private float _challengeMaxComboDamage;
        private float _challengeElapsed;
        private int _challengeSmashKills;
        private bool _challengeStarted;
        private float _matchStartTime;

        private void OnMatchOver(int winnerId)
        {
            if (!IsActive) return;
            if (Mode == CompetitionMode.None) return;

            bool humanWon = winnerId == HumanPid;
            LastHumanWon = humanWon;

            switch (Mode)
            {
                case CompetitionMode.Tournament: RecordTournament(humanWon); break;
                case CompetitionMode.League: RecordLeague(humanWon); break;
                case CompetitionMode.Team: RecordTeam(humanWon); break;
                case CompetitionMode.Arcade: RecordArcade(humanWon); break;
                case CompetitionMode.Endless: RecordEndless(humanWon); break;
                case CompetitionMode.Challenge: RecordChallenge(humanWon); break;
            }

            AwaitingAdvance = true;
        }

        private void RecordTournament(bool humanWon)
        {
            var m = _currentBracketMatch;
            if (m == null || Bracket == null) return;

            int winner = humanWon ? 0 : (m.slotA == 0 ? m.slotB : m.slotA);
            Bracket.ReportResult(m.round, m.indexInRound, winner);
            Bracket.AutoAdvanceByes();
            _currentBracketMatch = null;

            LastSummary = humanWon
                ? "本场胜利，继续晋级"
                : "本场失利，已被淘汰";
        }

        private void RecordLeague(bool humanWon)
        {
            var f = _currentLeagueFixture;
            if (f == null || League == null) return;

            var stats = MatchManager.Instance != null ? MatchManager.Instance.LastMatchStats : null;
            int killsA = 0, killsB = 0;
            if (stats != null)
            {
                foreach (var p in stats.players)
                {
                    if (p.playerID == f.slotA) killsA = p.kills;
                    else if (p.playerID == f.slotB) killsB = p.kills;
                }
            }

            int winner = humanWon ? 0 : (f.slotA == 0 ? f.slotB : f.slotA);
            League.ReportResult(f.index, winner, killsA, killsB);
            _currentLeagueFixture = null;

            LastSummary = humanWon ? "本场胜利，+3 分" : "本场失利，+0 分";
        }

        private void RecordTeam(bool humanWon)
        {
            LastSummary = humanWon ? "红队获胜！" : "蓝队获胜";
        }

        private void RecordArcade(bool humanWon)
        {
            var def = ArcadeIndex < ArcadeStages.Count ? ArcadeStages[ArcadeIndex] : null;
            var stats = MatchManager.Instance != null ? MatchManager.Instance.LastMatchStats : null;

            float damageTaken = 0f;
            int stocksLeft = ArcadeLives;
            if (stats != null)
            {
                var me = stats.GetPlayer(HumanPid);
                if (me != null)
                {
                    damageTaken = me.damageTaken;
                    stocksLeft = me.stocksRemaining;
                }
            }

            if (humanWon)
            {
                float score = ArcadeCatalog.ScoreStage(def, Mathf.Max(1, stocksLeft), damageTaken, 1f);
                ArcadeScore += Mathf.RoundToInt(score);
                ArcadeGrades.Add(ArcadeCatalog.GradeOf(score, def != null ? def.baseScore : 1000f));
                ArcadeLives = Mathf.Max(1, stocksLeft);     // 保留剩余命数（至少 1）
                ArcadeIndex++;
                LastSummary = $"通关 {def?.stageName} · +{Mathf.RoundToInt(score)} 分";
            }
            else
            {
                // 【M21·修复·一次失败扣两条命】这里**不能**再 ArcadeLives--。
                //   【根因】扣命有两个地方：
                //     ① 本方法（RecordArcade）在"比赛结束事件"里扣一次；
                //     ② AdvanceAfterMatch → AdvanceArcadeCore 在"点继续赛事推进"时又扣一次。
                //   两条路径都会走到，于是每输一局实际掉 2 条命 + 1 次续关。
                //   【实测证据】连续失败时命数轨迹 3 → (赛后2) → (下场开打前1) → (赛后…)，
                //   3 条命只撑得住 1 场半，玩家感觉"赢两局就莫名其妙退出"。
                //   【修法】扣命与续关消费**只由 AdvanceArcadeCore 负责**（它是唯一推进点，
                //   与"是否真的继续"这一决定在同一处），本方法只写结算文案。
                if (ArcadeContinues > 0)
                {
                    LastSummary = $"失败 · 还将消耗 1 次续关（当前续关 {ArcadeContinues} 次）";
                }
                else
                {
                    LastSummary = "命数耗尽，闯关结束";
                }
            }
        }

        private void RecordEndless(bool humanWon)
        {
            if (humanWon)
            {
                EndlessStreak++;
                EndlessRound++;
                if (CompetitionStore.RecordEndlessStreak(EndlessStreak))
                    EndlessBest = EndlessStreak;
                LastSummary = $"第 {EndlessRound - 1} 轮获胜 · 连胜 {EndlessStreak}";
            }
            else
            {
                EndlessBest = Mathf.Max(EndlessBest, CompetitionStore.Data != null
                    ? CompetitionStore.Data.endlessBestStreak : 0);
                LastSummary = $"被击败 · 本次连胜 {EndlessStreak}";
            }
        }

        private void RecordChallenge(bool humanWon)
        {
            var spec = ActiveChallenge;
            if (spec == null) return;

            bool unlocked = EvaluateChallenge(spec, humanWon);
            if (unlocked)
            {
                CompetitionStore.CompleteChallenge(spec.id, LastSummary);
                LastSummary = $"挑战达成：{spec.title}";
            }
            else
            {
                LastSummary = humanWon ? $"未满足「{spec.title}」的达成条件" : $"挑战失败：{spec.title}";
            }
        }

        // 【做什么】挑战条件判定
        // 【注意】当前可实现的条件用真实战斗数据（受伤 / 击杀 / 命数）；
        //   依赖细分事件的条件（三连盾反等）见 ChallengeTracker 的采集。
        private bool EvaluateChallenge(ChallengeSpec spec, bool humanWon)
        {
            if (!humanWon) return false;

            var stats = MatchManager.Instance != null ? MatchManager.Instance.LastMatchStats : null;
            var me = stats != null ? stats.GetPlayer(HumanPid) : null;

            switch (spec.kind)
            {
                case ChallengeKind.NoDamage:
                    return me != null && me.damageTaken <= spec.thresholdA;

                case ChallengeKind.FastKill:
                    return stats != null && stats.durationSeconds <= spec.thresholdA;

                case ChallengeKind.ComboDamage:
                    // 【量纲】阈值 60 是"伤害百分比"，必须用连段累计伤害比较，
                    //   不能拿 maxCombo（段数）来比 —— 那是永远达不到的错量纲。
                    return _challengeMaxComboDamage >= spec.thresholdA;

                case ChallengeKind.TripleParry:
                    return _challengeMaxParryStreak >= spec.thresholdB;

                case ChallengeKind.StockLimit:
                    return me != null && me.stocksRemaining >= 1
                        && GameManager.Instance != null
                        && GameManager.Instance.gameSettings.stockCount <= spec.thresholdB;

                case ChallengeKind.SmashOnly:
                    return _challengeSmashKills >= spec.thresholdB;

                case ChallengeKind.LowGravity:
                case ChallengeKind.GiantKiller:
                    return true;   // 赛制已由 MatchRules 限定，胜利即达成

                default:
                    return true;
            }
        }

        // 【做什么】挑战数据采集入口（由 FighterController / MatchManager 调用）
        public void NoteChallengeDamage(float amount)
        {
            if (Mode != CompetitionMode.Challenge) return;
            _challengeDamageTaken += amount;
        }

        public void NoteChallengeParry(bool success)
        {
            if (Mode != CompetitionMode.Challenge) return;
            if (success)
            {
                _challengeParryStreak++;
                _challengeMaxParryStreak = Mathf.Max(_challengeMaxParryStreak, _challengeParryStreak);
            }
            else _challengeParryStreak = 0;
        }

        public void NoteChallengeCombo(int combo)
        {
            if (Mode != CompetitionMode.Challenge) return;
            _challengeMaxCombo = Mathf.Max(_challengeMaxCombo, combo);
        }

        // 【做什么】挑战「百伤连段」：上报一次连段内的累计伤害（单位 = 伤害百分比）
        public void NoteChallengeComboDamage(float damageInCombo)
        {
            if (Mode != CompetitionMode.Challenge) return;
            _challengeMaxComboDamage = Mathf.Max(_challengeMaxComboDamage, damageInCombo);
        }

        public void NoteChallengeKill(bool bySmash)
        {
            if (Mode != CompetitionMode.Challenge) return;
            if (bySmash) _challengeSmashKills++;
        }

        #endregion

        #region 9. 推进 / 收尾

        // 【做什么】打开分支进度页（闯关/无尽共用）
        // 【时机】难度确认后、以及每场结束后（胜则选下一层，败则扣命后重选）
        private void OpenBranchPanel(int kind)
        {
            var gm = GameManager.Instance;
            if (gm != null)
            {
                gm.externalFreeze = false;
                gm.ApplyTimeScale();
            }

            var map = kind == 0 ? ArcadeMap : EndlessMap;
            UI.RouteMapPanel.Show(
                kind == 0 ? UI.RouteMapPanel.Kind.Arcade : UI.RouteMapPanel.Kind.Endless,
                map,
                kind == 0 ? _arcadeDifficulty : _endlessDifficulty);
        }

        // 【做什么】结算文案（失败/收尾时用）
        public string GoodBadSummary { get; private set; } = "";

        // ==================================================================
        // 【M23·R1】冒险模式内的"重新开始 / 返回标题"必须留在冒险流程里
        // ==================================================================
        // 【问题】主人反馈"冒险模式中途重开，会掉进普通对战模式"。
        // 【根因】重新开始有两处入口，都写成了"回普通流程"：
        //     ① 暂停菜单 PausePanel.OnRestart → 无条件 SwitchState(CharacterSelect)，
        //        且不清 forcedSlots / 不重置 Mode —— 于是下一场变成
        //        "用上一关的强制阵容、按普通对战规则打"的怪状态；
        //     ② 结算页 ResultsPanel.OnRematch → 只有 AwaitingAdvance 时才走
        //        ContinueFromResult，一旦赛事已经收尾（Mode 归 None）就落到
        //        GameManager.Rematch()，也就是普通再来一局。
        // 【修法】把"重开这一局冒险"做成 CompetitionManager 的正式入口：
        //   保留角色与难度，重建路线图，回到章节面板重新开始；而不是切到普通选人。

        /// <summary>
        /// 当前是否处在"可以整局重开"的赛事态（冒险 / 无尽）。
        /// 【为什么不含锦标赛/联赛】那两种是赛程制，重开一局等于重抽签，
        ///   语义与"这一局没打好，重来"不同，暂不提供（避免误按清掉整个赛程）。
        /// </summary>
        public bool CanRestartRun => IsActive
            && (Mode == CompetitionMode.Arcade || Mode == CompetitionMode.Endless);

        /// <summary>
        /// 重开当前这一局（冒险：保留角色与难度，重新生成章节与路线）。
        /// 【返回】true = 已接管重开；false = 当前不是可重开的赛事，调用方走普通流程。
        /// </summary>
        public bool RestartCurrentRun()
        {
            if (!CanRestartRun) return false;
            RestartRunCore();
            return true;
        }

        /// <summary>
        /// 【M23·R1】上一局是不是冒险模式（收尾之后 Mode 已归 None，IsActive=false，
        /// 所以结算页要靠这个标记才知道"再来一局"该重开冒险而不是普通对战）。
        /// 【注意】它不是 IsActive 的副本：FinishCompetition / Abort 都会把它保留下来，
        ///   只有"真正离开冒险去开别的模式"时才清。
        /// </summary>
        public bool LastRunWasArcade { get; private set; }

        /// <summary>
        /// 冒险已收尾后，从结算页"再来一局"重新开这一局冒险。
        /// 【与 RestartCurrentRun 的区别】后者要求赛事仍在进行；这里允许 Mode 已被收尾清掉。
        /// </summary>
        public bool RestartArcadeAfterFinish()
        {
            if (!LastRunWasArcade) return false;
            if (Mode != CompetitionMode.None) return false;   // 还在局中就别抢走

            Mode = CompetitionMode.Arcade;
            RestartRunCore();
            return true;
        }

        // 重开的实际逻辑（不含"是否允许"的判定，两条入口共用）
        private void RestartRunCore()
        {
            // ① 先把"暂停/结算"造成的冻结解开，否则新一局开场是静止的
            var gm = GameManager.Instance;
            if (gm != null)
            {
                gm.externalFreeze = false;
                gm.ApplyTimeScale();
            }

            // ② 清掉上一局的残留：比分 / 命数 / 路线进度 / 已播剧情
            AwaitingAdvance = false;
            _postBattlePlaying = false;
            _finishingForStory = false;
            if (gm != null) gm.forcedSlots.Clear();

            StoryDirector.Reset();

            // ③ 【M23·R1 补修】把对局本身复位 —— 这一步之前漏了，导致
            //    "重开后进游戏还是上一局"（见 ResetMatchForRestart 的注释）。
            // 【注意顺序】必须在切到章节面板**之前**做：先停掉正在跑的 MatchFlow，
            //   否则随后 SwitchState(Title) 与残留协程会互相打架（实测协程会活下来再被掐，
            //   表现为"倒计时闪一下就没了"）。
            ResetMatchForRestart();

            // ③.5 【M24·关键】作废所有挂着的剧情回调。
            //   冒险里"关卡入场剧情 → 确认开打"是一条回调链（ConfirmGo → StartArcadeNode →
            //   GoBattle）。玩家在剧情播到一半点「重新开始」时，重开已经把赛事重置，
            //   但剧情面板还开着、回调还挂着；那个面板一关（哪怕是被别处关掉），
            //   回调立刻执行 → 用**旧的节点**又开一场 → 玩家看到的就是"重开后又回到同一局"。
            StoryDirector.InvalidatePendingCallbacks();

            // ④ 【M24·根因修复】重开后 GameState 必须回到"菜单态"，不能留在 Battle。
            //
            // 【为什么这是本次 bug 的真正根因】
            //   实测（M24RestartProbe）得到干净对照：
            //     首次进战斗：state=Battle → coroutine=True → 3.8s 后 IsMatchActive=True  ✔
            //     重开后进入：state=Battle → coroutine=False → 永远不开赛             ✘
            //   差别在于第二次调用 StartArcadeNode→GoBattle 时，**CurrentGameState 已经是 Battle**
            //   （重开时只弹了章节面板，状态还停在 Battle 没退出来）。
            //   而 GameManager.SwitchState 只在"值变化"时广播 OnGameStateChanged；
            //   MatchManager 的开赛整段逻辑挂在这个广播上 → 广播不来 → MatchFlow 不启动
            //   → 界面上就是"还是上一局的样子"。
            //   【修法】重开结束、弹出章节面板之前，先把状态退回 Title（菜单态），
            //   这样玩家再点"开始闯关"时 state 是由 Title → Battle 的真实跳变，
            //   广播与开赛逻辑都能正常触发。
            var gmForState = GameManager.Instance;
            if (gmForState != null && gmForState.CurrentGameState == GameState.Battle)
            {
                if (SmashDebug.IsOn(DebugChannel.Match))
                    SmashDebug.Log(DebugChannel.Match,
                        "[Restart] 把状态从 Battle 退回 Title（否则再次开打时不会广播，比赛起不来）");
                gmForState.SwitchState(GameState.Title);
            }

            // ⑤ 立起"重开中"标记：下面 ArcadePanel.Show() 也会切到 Title，
            //    没有这个标记时 MatchManager 会把随后刚开好的比赛当成"玩家离开对局"清掉。
            BeginRestartGuard();

            if (Mode == CompetitionMode.Arcade)
            {
                // 【保留角色】RefreshArcadeProfile 会按当前选人结果重新解析档案，
                //   所以重开后仍是同一条角色线，不会跳成别的角色的章节。
                ArcadeStages = ArcadeCatalog.BuildDefaultStages();
                ArcadeIndex = 0;
                ArcadeScore = 0;
                ArcadeLives = 3;
                ArcadeContinues = 3;
                ArcadeGrades.Clear();

                RefreshArcadeProfile();
                ArcadeMap = BranchMap.BuildArcade(_arcadeDifficulty);
                ArcadeProfile?.ApplyTo(ArcadeMap);

                LastRunWasArcade = true;
                LastSummary = $"{ArcadeProfile?.chapterTitle ?? "经典闯关"} · 重新开始";

                // 回章节面板（玩家还能在这里改难度），而不是直接开打
                SuperSmashLike.UI.ArcadePanel.Show();
                return;
            }

            // 无尽：重新开始一轮
            StartEndless(_endlessDifficulty);
            SuperSmashLike.UI.EndlessPanel.Show();
        }

        /// <summary>
        /// 【M23·R1 补修】把"对局"本身复位到可重新开赛的状态。
        ///
        /// 【为什么必须有这一步】主人反馈："重新开始后再进入游戏还是之前的同一局，对局没有重置"。
        /// 根因在 MatchManager 的两个私有状态上（它常驻场景、不会被销毁）：
        ///   · <c>_matchStarted</c> 在开场后置 true，只有 <c>ResetMatchData()</c> 会清回 false；
        ///   · <c>OnGameStateChangedHandler</c> 的整段"开赛准备"包在 <c>if (!_matchStarted)</c> 里。
        ///   于是：重开时只 Reset 了比赛进度（分数/命数/路线），**没碰 MatchManager**
        ///   → <c>_matchStarted</c> 仍为 true → 下次进 Battle 时整段开赛准备被跳过
        ///   → 斗士不重建、HUD 不复位、计时器不重启 = 界面上还是上一局的残余。
        ///
        /// 【为什么不只调 ResetMatchData】它内部会遍历 ActivePlayers 调 ResetForMatch，
        ///   但不会停协程/清"结束过渡"，也不会重置 MatchManager 的 prevState 判定，
        ///   在"赛事面板 → Battle"这种**没经过 CharacterSelect** 的跳转下不够。
        ///   这里两道一起做，保证与"回标题再进"等价。
        /// </summary>
        private static void ResetMatchForRestart()
        {
            var mm = SuperSmashLike.Managers.MatchManager.Instance;
            if (mm == null) return;

            // 只调 ResetMatchData 这一道即可：它内部已经做了
            //   停 MatchFlow 协程 / 清 _matchStarted / 清 _isMatchEnding / StopEndSequence /
            //   关倒计时 / 复位计时 / 好斗士复位 / HUD 归零 / 重建注册表。
            // 【不要在这里先调 StopTrainingMatch】它会把 _trainingMode 置 false，
            //   而该方法本来就是"退出训练"语义；重开冒险并不需要动这个标记。
            mm.ResetMatchData();
        }

        /// <summary>
        /// 【M23·R1 二次补修】"重开进行中"标记。
        ///
        /// 【为什么需要】Play 模式实测（M24 向导）追踪到：重开后再次进游戏的时序是
        ///     Title → Battle（_matchStarted 变 true，开赛成功）
        ///   但随后 <c>IsMatchActive=False</c>、计时回到满值 —— 刚起的 MatchFlow 又被掐掉了。
        ///   根因在 MatchManager 的"离开对局就清场"分支：
        ///     prev 是 Battle/Paused/Result 且 new 是 Title/CharacterSelect/... → ResetMatchData(); return;
        ///   而冒险流程里"回章节面板 / 开面板"会短暂 SwitchState(Title)，
        ///   这一下就被当成"玩家离开了对局"，把刚开好的比赛清掉。
        /// 【修法】重开期间立起标记，MatchManager 见到它就不按"离开对局"清场。
        /// </summary>
        public bool RestartingRun { get; private set; }

        // 重开期间立标记（配对使用，异常路径也要复位，故放在调用处的 try/finally 里）
        private void BeginRestartGuard() => RestartingRun = true;
        private void EndRestartGuard() => RestartingRun = false;

        // 【做什么】延迟解除"重开中"标记：等对局真的跑起来之后才解。
        // 【为什么不能立刻解】实测（帧追踪 + StackTrace）证明：
        //   进 Battle 之后仍有 SwitchState(Title) 的换页（路线图/面板刷新），
        //   标记早解一步，那一下就会被 MatchManager 当成"玩家离开对局"→ ResetMatchData()
        //   → 刚起的 MatchFlow 协程被 StopCoroutine → 界面上就是"还是上一局"。
        // 【何时算"真的跑起来"】MatchManager.IsMatchActive 为 true（即倒计时结束、比赛开始），
        //   或最多等 8 秒兜底（异常路径不能让标记永久挂着，否则后续清场逻辑全被压制）。
        private float _restartGuardDeadline;

        private void QueueRestartGuardRelease()
        {
            _restartGuardDeadline = Time.realtimeSinceStartup + 8f;
        }

        private void TickRestartGuard()
        {
            if (!RestartingRun) return;

            var mm = SuperSmashLike.Managers.MatchManager.Instance;
            bool matchRunning = mm != null && mm.IsMatchActive;

            if (matchRunning || Time.realtimeSinceStartup >= _restartGuardDeadline)
            {
                if (SmashDebug.IsOn(DebugChannel.Match))
                    SmashDebug.Log(DebugChannel.Match,
                        "[RestartGuard] 解除（" + (matchRunning ? "比赛已开始" : "超时兜底") + "）");
                EndRestartGuard();
            }
        }

        /// <summary>
        /// 从赛事中途退出到标题（R1 的第二面）。
        /// 【为什么要单独一个入口】ExitToTitle 是 static 兜底，会无脑 Abort；
        ///   而"退出标题"必须同时清掉 Mode / 强制阵容 / 剧情历史，
        ///   否则下次进冒险时 StoryDirector 还记着上一局的"已播段落"（剧情全被跳过）。
        /// </summary>
        public void QuitToTitle()
        {
            StoryDirector.Reset();
            _postBattlePlaying = false;
            _finishingForStory = false;
            LastRunWasArcade = false;
            Abort();
        }

        private void AdvanceAfterMatch()        {
            AwaitingAdvance = false;

            switch (Mode)
            {
                case CompetitionMode.Tournament:
                    if (Bracket != null && Bracket.IsFinished) FinishCompetition();
                    else BeginNextTournamentMatch();
                    break;

                case CompetitionMode.League:
                    if (League != null && League.IsFinished) FinishCompetition();
                    else BeginNextLeagueMatch();
                    break;

                case CompetitionMode.Team:
                    FinishCompetition();
                    break;

                case CompetitionMode.Arcade:
                {
                    // 【M21·战后剧情】先把"这一关打完"的战报剧情插进来，再接原有的推进逻辑。
                    // 【为什么放在这里而不是 FinishCompetition】
                    //   AdvanceAfterMatch 是"玩家在结算页点继续赛事"的唯一入口，
                    //   此刻分数/评级已经看过，正好由战报承接情绪，再进路线图选下一关。
                    // 【什么时候不播】本场就是整局最后一战（要走去 FinishCompetition 那条路）时跳过 ——
                    //   收尾剧情（尾声 / 落败）本身就是那一段，再插一层战报会连着演两段。
                    bool willEndRun = DecideArcadeRunEnds(!LastHumanWon, out _, out _);

                    if (!willEndRun && PlayArcadePostBattle())
                        return;   // 剧情播完后由回调重新进本方法，继续走下面的推进

                    AdvanceArcadeCore();
                    break;
                }

                case CompetitionMode.Endless:
                    if (LastHumanWon)
                    {
                        EndlessStreak++;
                        CompetitionStore.RecordEndlessStreak(EndlessStreak);
                        if (EndlessMap == null || EndlessMap.IsFinished)
                        {
                            // 走完预置路线：重开一张新图继续（无尽循环）
                            EndlessMap = BranchMap.BuildEndless(_endlessDifficulty + EndlessStreak / 5);
                        }
                        OpenBranchPanel(1);
                    }
                    else
                    {
                        EndlessBest = Mathf.Max(EndlessBest, CompetitionStore.Data != null
                            ? CompetitionStore.Data.endlessBestStreak : 0);
                        GoodBadSummary = $"被击败 · 本次连胜 {EndlessStreak}";
                        FinishCompetition();
                    }
                    break;

                case CompetitionMode.Challenge:
                    FinishCompetition();
                    break;
            }
        }

        // 【M21·剧情】本场结束后是否要播"战报"（胜/负各一段）。
        // 返回 true = 已经弹出剧情面板，调用方必须立即 return（等回调再继续）。
        // 【注意】用 _postBattlePlayed 防止重入：剧情回调里会重新调 AdvanceAfterMatch，
        //   若不在播之前把标记立起来，就会一遍遍地重播同一段战报（死循环）。
        private bool _postBattlePlaying;

        private bool PlayArcadePostBattle()
        {
            if (_postBattlePlaying) return false;
            if (!StoryDirector.Enabled) return false;

            var node = ArcadeMap != null ? ArcadeMap.Current : null;
            string id = StoryScript.PostBeatId(node, LastHumanWon);
            if (string.IsNullOrEmpty(id)) return false;

            var beat = StoryScript.Find(id);
            if (beat == null) return false;

            if (StoryDirector.HasPlayed(id)) return false;   // 本局已看过（重试同一关）就不再看

            _postBattlePlaying = true;

            // 结算页仍然开着；剧情面板的 Canvas 排序更高，会盖在它上面，
            // 且 ResultsPanel 已改为看 CompetitionPanelBase.BlocksInput 让键（M20 修复）。
            StoryDirector.PlayArcadePostBattle(id, beat, () =>
            {
                _postBattlePlaying = false;
                AdvanceAfterMatch();   // 剧情看完 → 回到正常推进
            });
            return true;
        }

        // 【做什么】判断"这次失败会不会直接结束整局"（用于决定要不要插战报）
        // 【注意】这里**只做判断、不改状态**：真正扣命在 AdvanceArcadeCore 里。
        //   早期若边判断边扣命，就会出现"判断一次扣一次、真正推进又扣一次"的双重扣减。
        private bool DecideArcadeRunEnds(bool lost, out int livesAfter, out int continuesAfter)
        {
            livesAfter = ArcadeLives;
            continuesAfter = ArcadeContinues;

            if (!lost)
                return ArcadeMap == null || ArcadeMap.IsFinished;

            livesAfter = ArcadeLives - 1;
            if (livesAfter > 0) return false;

            if (continuesAfter > 0) { continuesAfter--; livesAfter = ArcadeLivesBaseline; return false; }
            return true;
        }

        // 【做什么】闯关的实际推进（原 AdvanceAfterMatch 里的 Arcade 分支内容）
        private void AdvanceArcadeCore()
        {
            if (!LastHumanWon)
            {
                // 失败：扣命 / 消耗续关
                ArcadeLives--;
                if (ArcadeLives <= 0)
                {
                    if (ArcadeContinues > 0)
                    {
                        ArcadeContinues--;
                        ArcadeLives = ArcadeLivesBaseline;
                    }
                    else { FinishCompetition(); return; }
                }
                OpenBranchPanel(0);
            }
            else
            {
                if (ArcadeMap == null || ArcadeMap.IsFinished) { FinishCompetition(); return; }
                OpenBranchPanel(0);
            }
        }

        // 【做什么】赛事收尾：写成就、清理强制阵容、回主菜单
        public void FinishCompetition()
        {
            // 【M20·剧情】闯关收尾先播尾声/落败，播完才真正收尾回主菜单。
            // 【为什么剧情在前、收尾在后】收尾里会 ReturnToTitle 切回主菜单并把标题页点亮，
            //   若先收尾再播剧情，会看到"结算页 → 闪一下主菜单 → 剧情页盖上来"的抖动。
            //   先播则标题页始终被剧情面板的全屏底压着，播完才回主菜单。
            // 【防止递归】尾声回调里会再进本方法，用 _finishingForStory 兜住。
            if (Mode == CompetitionMode.Arcade && !_finishingForStory)
            {
                _finishingForStory = true;

                var gmFreeze = GameManager.Instance;
                if (gmFreeze != null)
                {
                    gmFreeze.externalFreeze = false;
                    gmFreeze.ApplyTimeScale();
                }

                // 通关（走到最后一层且赢下）播「尾声」，中途折戟播「落败」
                // 【注意】不能只看 ArcadeMap.IsFinished：在 Boss 关被打败时地图同样是
                //   "已到最后节点"，那样会把败局当成通关播尾声。
                bool cleared = ArcadeMap != null && ArcadeMap.IsFinished && LastHumanWon;
                System.Action next = () =>
                {
                    _finishingForStory = false;
                    FinalizeCompetitionCore();
                    StoryDirector.Reset();
                };

                if (cleared) StoryDirector.PlayArcadeEnding(next);
                else StoryDirector.PlayArcadeDefeat(next);
                return;
            }

            FinalizeCompetitionCore();
        }

        private bool _finishingForStory;

        // 收尾的实际逻辑（写成就 / 清阵容 / 回主菜单）
        private void FinalizeCompetitionCore()
        {
            if (Mode == CompetitionMode.Arcade)
            {
                string grade = OverallGrade();
                CompetitionStore.RecordArcadeScore(ArcadeScore, grade);
                LastSummary = $"闯关结束 · 总分 {ArcadeScore} · 评级 {grade}";
            }
            else if (Mode == CompetitionMode.Tournament && Bracket != null && Bracket.IsFinished)
            {
                var rank = Bracket.FinalRanking();
                int myRank = rank.IndexOf(0) + 1;
                LastSummary = myRank == 1 ? "锦标赛冠军！" : $"锦标赛第 {myRank} 名";
            }
            else if (Mode == CompetitionMode.League && League != null && League.IsFinished)
            {
                var rows = League.Standings();
                int myRank = rows.FindIndex(r => r.competitorId == 0) + 1;
                LastSummary = $"联赛第 {myRank} 名 · 积分 {rows.FirstOrDefault(r => r.competitorId == 0)?.points ?? 0}";
            }

            var gm = GameManager.Instance;
            if (gm != null) gm.forcedSlots.Clear();

            Mode = CompetitionMode.None;
            AwaitingAdvance = false;
            TeamOf = new[] { 0, 1, 0, 1 };

            if (gm != null) gm.ReturnToTitle();
        }

        // 【做什么】手动退出赛事（返回主菜单）
        public void Abort()
        {
            var gm = GameManager.Instance;
            if (gm != null) gm.forcedSlots.Clear();

            Mode = CompetitionMode.None;
            AwaitingAdvance = false;
            LastRunWasArcade = false;
            _currentBracketMatch = null;
            _currentLeagueFixture = null;

            if (gm != null) gm.ReturnToTitle();
        }

        // 【做什么】静态兜底的"退出到主菜单"入口
        // 【为什么·M11-5】退出按钮 / 返回键不能写成 `Instance?.Abort()`——
        //   若此刻没有竞赛实例（例如从难易入口直接开到路线/对阵图），整句被 null
        //   短路、什么都不做，表现为"按 K/J 退出没反应"。这里无论如何都回主菜单。
        public static void ExitToTitle()
        {
            if (Instance != null) { Instance.Abort(); return; }
            GameManager.Instance?.ReturnToTitle();
        }

        // 【做什么】总评级：S/A/B/C 按平均关卡评级
        public string OverallGrade()
        {
            if (ArcadeGrades.Count == 0) return "C";
            int s = ArcadeGrades.Count(g => g == "S");
            int a = ArcadeGrades.Count(g => g == "A");
            float ratio = (s * 4f + a * 3f + ArcadeGrades.Count(g => g == "B") * 2f
                          + ArcadeGrades.Count(g => g == "C")) / (ArcadeGrades.Count * 4f);

            if (ratio >= 0.85f) return "S";
            if (ratio >= 0.65f) return "A";
            if (ratio >= 0.4f) return "B";
            return "C";
        }

        #endregion

        #region 10. 资源解析

        // 【做什么】可用的角色池（读 GameSettings.selectableFighters）
        private List<FighterData> ResolveFighterPool()
        {
            var gm = GameManager.Instance;
            var gs = gm != null ? gm.gameSettings : null;
            if (gs == null) return new List<FighterData>();

            return gs.GetSelectableFighters()?.Where(f => f != null).ToList()
                   ?? new List<FighterData>();
        }

        // 【做什么】按资产名找角色；找不到则按序号兜底
        private static FighterData ResolveFighterDataByName(string assetName, List<FighterData> pool, int index)
        {
            if (pool == null || pool.Count == 0) return null;

            if (!string.IsNullOrEmpty(assetName))
            {
                var hit = pool.FirstOrDefault(f => f.name == assetName
                                                || f.fighterName == assetName);
                if (hit != null) return hit;
            }

            return pool[Mathf.Abs(index) % pool.Count];
        }

        #endregion
    }
}
