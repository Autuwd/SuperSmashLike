using System.Collections.Generic;
using System.Linq;

// ============================================================
// TournamentBracket — 单败淘汰对阵表（M11-D1/D2）
// 职责：
//   1. 按参赛人数生成标准单败 bracket（4 / 8 / 16，含轮空）
//   2. 随机抽签分配种子位
//   3. 记录胜负并推进胜者到下一轮
//   4. 提供"当前可打的对阵"与最终排名
// 架构位置：Competition 层（纯逻辑，无 Unity 依赖，可单测）
//
// 【重点】bracket 尺寸取 2 的幂：人数不足时补轮空（bye）。
//   轮空方自动晋级，不生成可打的比赛。
// ============================================================
namespace SuperSmashLike.Competition
{
    public class TournamentBracket
    {
        public List<Competitor> Competitors { get; } = new List<Competitor>();
        public List<BracketMatch> Matches { get; } = new List<BracketMatch>();

        public int BracketSize { get; private set; }
        public int RoundCount { get; private set; }

        public bool IsFinished => ChampionId >= 0;

        // 冠军 id（最后一场打完才有）
        public int ChampionId
        {
            get
            {
                var final = Matches.FirstOrDefault(m => m.round == RoundCount - 1);
                return (final != null && final.played) ? final.winnerId : -1;
            }
        }

        // 【做什么】建立对阵表：size 取 >= count 的最小 2 的幂
        public void Build(IList<Competitor> players, bool randomize = true)
        {
            Competitors.Clear();
            Matches.Clear();
            if (players == null || players.Count == 0) { BracketSize = 0; RoundCount = 0; return; }

            Competitors.AddRange(players);

            BracketSize = 1;
            while (BracketSize < players.Count) BracketSize <<= 1;
            RoundCount = 0;
            for (int n = BracketSize; n > 1; n >>= 1) RoundCount++;

            // 种子顺序：先按"每场最多一个轮空"排布，再打乱参赛者顺序
            // 【为什么】直接把候选人和 -1 混在一起随机，会出现"轮空对轮空"的死局
            //   （两个槽都 -1 → 既不是 Pending 也不是 Bye → 永远不会被消费）。
            int matchCount = BracketSize / 2;
            int byeCount = BracketSize - players.Count;

            var ids = new List<int>();
            for (int i = 0; i < players.Count; i++) ids.Add(players[i].id);
            if (randomize) Shuffle(ids);

            var order = new List<int>(BracketSize);
            int cursor = 0;
            for (int i = 0; i < matchCount; i++)
            {
                if (i < byeCount)
                {
                    order.Add(-1);
                    order.Add(ids[cursor++]);
                }
                else
                {
                    order.Add(ids[cursor++]);
                    order.Add(ids[cursor++]);
                }
            }

            for (int r = 0; r < RoundCount; r++)
            {
                int count = BracketSize >> (r + 1);
                for (int i = 0; i < count; i++)
                {
                    Matches.Add(new BracketMatch { round = r, indexInRound = i, slotA = -1, slotB = -1 });
                }
            }

            // 第一轮填种子
            var round0 = Matches.Where(m => m.round == 0).OrderBy(m => m.indexInRound).ToList();
            for (int i = 0; i < round0.Count; i++)
            {
                round0[i].slotA = order[i * 2];
                round0[i].slotB = order[i * 2 + 1];
            }

            // 轮空自动晋级（递归到不能推进为止）
            AutoAdvanceByes();
        }

        // 【做什么】轮空晋级：第一轮里只有一方有人的比赛直接判其胜出并写入下一轮
        // 【重点·必须限定 round==0】后面的轮次在"等上一轮出结果"时同样是
        //   一侧有人、一侧 -1 —— 若把它当轮空，会把人提前推进下一轮，
        //   造成同一人被重复晋级、对阵错位（编译期完全看不出来）。
        public void AutoAdvanceByes()
        {
            foreach (var m in Matches.Where(m => m.round == 0)
                                     .OrderBy(m => m.indexInRound))
            {
                if (m.played || !m.IsBye) continue;

                m.played = true;
                m.winnerId = m.ReadyId;
                Eliminate(m.slotA >= 0 ? m.slotB : m.slotA);
                FeedNext(m);
            }
        }

        // 【做什么】记录一场结果并推进：胜者进入下一轮，败者淘汰
        public void ReportResult(int round, int indexInRound, int winnerId, int killsA = 0, int killsB = 0)
        {
            var m = Matches.FirstOrDefault(x => x.round == round && x.indexInRound == indexInRound);
            if (m == null || m.played) return;
            if (winnerId != m.slotA && winnerId != m.slotB) return;

            m.played = true;
            m.winnerId = winnerId;
            m.killsA = killsA;
            m.killsB = killsB;

            Eliminate(winnerId == m.slotA ? m.slotB : m.slotA);
            FeedNext(m);
        }

        // 【做什么】下一场可打的对阵（按轮次从早到晚）
        public BracketMatch NextPlayable()
        {
            return Matches
                .Where(m => m.IsPending)
                .OrderBy(m => m.round).ThenBy(m => m.indexInRound)
                .FirstOrDefault();
        }

        // 【做什么】某轮内所有已打完的比赛数（进度显示用）
        public int PlayedCountInRound(int round)
            => Matches.Count(m => m.round == round && m.played);

        public int MatchCountInRound(int round)
            => Matches.Count(m => m.round == round);

        // 【做什么】最终排名：冠军 → 亚军 → 四强 → …
        // 【返回】按名次排序的参赛者 id 列表（1 起为冠军）
        public List<int> FinalRanking()
        {
            var result = new List<int>();
            if (RoundCount == 0) return result;

            var final = Matches.FirstOrDefault(m => m.round == RoundCount - 1);
            if (final != null && final.played)
            {
                result.Add(final.winnerId);
                int loser = final.winnerId == final.slotA ? final.slotB : final.slotA;
                if (loser >= 0) result.Add(loser);
            }

            // 从倒数第二轮往前补：被该轮胜者淘汰的人依次排后
            for (int r = RoundCount - 2; r >= 0; r--)
            {
                foreach (var m in Matches.Where(x => x.round == r && x.played)
                                         .OrderBy(x => x.indexInRound))
                {
                    int loser = m.winnerId == m.slotA ? m.slotB : m.slotA;
                    if (loser >= 0 && !result.Contains(loser)) result.Add(loser);
                }
            }

            // 兜底：未出现在上述链路的（理论上不应发生）
            foreach (var c in Competitors)
                if (!result.Contains(c.id)) result.Add(c.id);

            return result;
        }

        public Competitor Find(int id) => Competitors.FirstOrDefault(c => c.id == id);

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        private void Eliminate(int id)
        {
            if (id < 0) return;
            var c = Find(id);
            if (c != null) c.eliminated = true;
        }

        private void FeedNext(BracketMatch m)
        {
            if (m.round + 1 >= RoundCount) return;

            int nextIndex = m.indexInRound / 2;
            var next = Matches.FirstOrDefault(x => x.round == m.round + 1 && x.indexInRound == nextIndex);
            if (next == null) return;

            if (m.indexInRound % 2 == 0) next.slotA = m.winnerId;
            else next.slotB = m.winnerId;

            // 新填进来的对局若立刻构成轮空，交由 AutoAdvanceByes 处理
        }

        private static void Shuffle(List<int> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }    }
}
