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
            LastSummary = $"联赛 · {participantCount} 人单循环（{League.TotalFixtures} 场）";

            BeginNextLeagueMatch();
        }

        // 【做什么】团队赛：2v2，红蓝分队，关闭友军伤害
        public void StartTeam(int cpuDifficulty)
        {
            Mode = CompetitionMode.Team;
            TeamOf = new[] { 0, 1, 0, 1 };          // P1P3 红 / P2P4 蓝
            AwaitingAdvance = false;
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
            LastSummary = "经典闯关 · 分支路线";

            // 【M11-2】难度确认后不直接开打：先建分支图，交给路线选择页
            ArcadeMap = BranchMap.BuildArcade(_arcadeDifficulty);
            _pendingBranchKind = 0;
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
            gm.SwitchState(GameState.Battle);
            gm.ApplyTimeScale();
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

                default:
                    break;
            }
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
                ArcadeLives--;
                if (ArcadeContinues > 0)
                {
                    ArcadeContinues--;
                    LastSummary = $"失败 · 剩余续关 {ArcadeContinues} 次";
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

        // 结算文案（失败/收尾时用）
        public string GoodBadSummary { get; private set; } = "";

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
                            else { FinishCompetition(); break; }
                        }
                        OpenBranchPanel(0);
                    }
                    else
                    {
                        if (ArcadeMap == null || ArcadeMap.IsFinished) { FinishCompetition(); break; }
                        OpenBranchPanel(0);
                    }
                    break;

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

        // 【做什么】赛事收尾：写成就、清理强制阵容、回主菜单
        public void FinishCompetition()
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
