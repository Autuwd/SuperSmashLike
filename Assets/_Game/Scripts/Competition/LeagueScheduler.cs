using System.Collections.Generic;
using System.Linq;

// ============================================================
// LeagueScheduler — 循环联赛赛程 + 积分榜（M11-D3/D4）
// 职责：
//   1. 生成 N×(N-1)/2 场单循环赛程（圆桌轮转法，保证每人每轮最多一场）
//   2. 记录胜负 → 维护积分榜（胜 3 / 平 1 / 负 0）
//   3. 同分排序：积分 → 相互胜负 → 总击杀 → 净击杀
//   4. 提供当前可打的下一场
// 架构位置：Competition 层（纯逻辑，无 Unity 依赖）
// ============================================================
namespace SuperSmashLike.Competition
{
    public class LeagueScheduler
    {
        public List<Competitor> Competitors { get; } = new List<Competitor>();
        public List<LeagueFixture> Fixtures { get; } = new List<LeagueFixture>();

        // 每个参赛者的统计（id → 统计）
        private readonly Dictionary<int, LeagueStanding> _standings = new Dictionary<int, LeagueStanding>();

        public bool IsFinished => Fixtures.Count > 0 && Fixtures.All(f => f.played);
        public int TotalFixtures => Fixtures.Count;
        public int PlayedFixtures => Fixtures.Count(f => f.played);

        // 【做什么】按参赛者列表生成单循环赛程
        // 【算法】圆桌轮转：固定一个虚拟轮空位（奇数人时补位），每轮旋转配对
        public void Build(IList<Competitor> players)
        {
            Competitors.Clear();
            Fixtures.Clear();
            _standings.Clear();
            if (players == null || players.Count < 2) return;

            Competitors.AddRange(players);
            foreach (var c in Competitors)
            {
                _standings[c.id] = new LeagueStanding
                {
                    competitorId = c.id,
                    displayName = c.displayName,
                };
            }

            // 圆桌轮转：人数为奇数时补一个 -1 空位
            var seats = Competitors.Select(c => c.id).ToList();
            if (seats.Count % 2 == 1) seats.Add(-1);

            int n = seats.Count;
            int rounds = n - 1;
            int perRound = n / 2;

            var list = new List<LeagueFixture>();
            var rot = new List<int>(seats);

            for (int r = 0; r < rounds; r++)
            {
                for (int i = 0; i < perRound; i++)
                {
                    int a = rot[i];
                    int b = rot[n - 1 - i];
                    if (a < 0 || b < 0) continue;   // 轮空场次跳过

                    list.Add(new LeagueFixture
                    {
                        index = list.Count,
                        round = r,
                        slotA = a,
                        slotB = b,
                    });
                }

                // 旋转：固定第 0 位，其余右移一位
                int last = rot[n - 1];
                rot.RemoveAt(n - 1);
                rot.Insert(1, last);
            }

            Fixtures.AddRange(list);
        }

        // 【做什么】记录一场结果（winnerId = -1 视为平局）
        public void ReportResult(int fixtureIndex, int winnerId, int killsA = 0, int killsB = 0)
        {
            var f = Fixtures.FirstOrDefault(x => x.index == fixtureIndex);
            if (f == null || f.played) return;

            f.played = true;
            f.killsA = killsA;
            f.killsB = killsB;

            if (winnerId < 0 || (winnerId != f.slotA && winnerId != f.slotB))
            {
                f.winnerId = -2;   // 平局
                ApplyDraw(f.slotA, f.slotB, killsA, killsB);
            }
            else
            {
                f.winnerId = winnerId;
                bool aWon = winnerId == f.slotA;
                ApplyWin(winnerId, aWon ? f.slotB : f.slotA,
                         aWon ? killsA : killsB,
                         aWon ? killsB : killsA);
            }
        }

        // 【做什么】当前可打的下一场（第一个未打）
        public LeagueFixture NextPlayable()
            => Fixtures.Where(f => !f.played).OrderBy(f => f.round).ThenBy(f => f.index).FirstOrDefault();

        // 【做什么】积分榜排序
        // 【排序】积分 → 相互胜负 → 总击杀 → 净击杀 → id（稳定）
        public List<LeagueStanding> Standings()
        {
            var rows = _standings.Values.ToList();

            rows.Sort((x, y) =>
            {
                if (x.points != y.points) return y.points.CompareTo(x.points);

                // 相互胜负：两人之间已打过的场次，胜者优先
                // 【约定】Sort 的负值表示 x 排在 y 前，故 x 曾胜 y 时返回负数
                int h2h = HeadToHead(x.competitorId, y.competitorId);
                if (h2h != 0) return h2h;

                if (x.kills != y.kills) return y.kills.CompareTo(x.kills);
                if (x.GoalDiff != y.GoalDiff) return y.GoalDiff.CompareTo(x.GoalDiff);
                return x.competitorId.CompareTo(y.competitorId);
            });

            return rows;
        }

        // 【返回】<0 表示 a 应排在 b 前（a 曾胜 b）；>0 表示 b 更优；0 表示未交手/平局
        private int HeadToHead(int a, int b)
        {
            foreach (var f in Fixtures)
            {
                if (!f.played) continue;
                bool pair = (f.slotA == a && f.slotB == b) || (f.slotA == b && f.slotB == a);
                if (!pair) continue;
                if (f.winnerId == a) return -1;
                if (f.winnerId == b) return 1;
                return 0;   // 平局 → 等同分，继续下一判据
            }
            return 0;
        }

        // 【参数】winnerKills / loserKills 已按"胜者侧 / 败者侧"归位，
        //   不要在这里再按 slotA/slotB 反推 —— 获胜方可能是 B 槽。
        private void ApplyWin(int winner, int loser, int winnerKills, int loserKills)
        {
            if (_standings.TryGetValue(winner, out var w) && w != null)
            {
                w.played++;
                w.wins++;
                w.points += 3;
                w.kills += winnerKills;
                w.killsAgainst += loserKills;
            }
            if (_standings.TryGetValue(loser, out var l) && l != null)
            {
                l.played++;
                l.losses++;
                l.kills += loserKills;
                l.killsAgainst += winnerKills;
            }
        }

        private void ApplyDraw(int a, int b, int killsA, int killsB)
        {
            if (_standings.TryGetValue(a, out var sa) && sa != null)
            {
                sa.played++;
                sa.draws++;
                sa.points += 1;
                sa.kills += killsA;
                sa.killsAgainst += killsB;
            }
            if (_standings.TryGetValue(b, out var sb) && sb != null)
            {
                sb.played++;
                sb.draws++;
                sb.points += 1;
                sb.kills += killsB;
                sb.killsAgainst += killsA;
            }
        }

        public Competitor Find(int id) => Competitors.FirstOrDefault(c => c.id == id);
    }
}
