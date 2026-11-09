using System.Collections.Generic;

namespace SuperSmashLike.Core
{
    // ============================================================
    // MatchStats — 单场对局统计数据（M9-D1）
    // 职责：承载"结算面板"与后续"历史记录"共用的纯数据快照
    // 架构位置：Core 层（纯数据，不依赖场景对象）
    //
    // 【重点】只存值、不做逻辑：
    //   统计采集在 FighterController，聚合/排名在 MatchManager，
    //   展示在 ResultsPanel；后续写 JSON 历史直接序列化本类型即可。
    // ============================================================

    [System.Serializable]
    public class PlayerMatchStats
    {
        public int playerID;
        public string fighterName = "";
        public bool isHuman;
        public int rank;                 // 1 起
        public int kills;
        public int deaths;
        public float damageDealt;
        public float damageTaken;
        public int maxCombo;
        public int parryCount;
        public int techCount;
        public int stocksRemaining;
        public float finalDamage;        // 结算瞬间的伤害百分比
    }

    [System.Serializable]
    public class MatchStatsSnapshot
    {
        public string date = "";
        public string mode = "";
        public string stageName = "";
        public float durationSeconds;
        public int winnerId = -1;
        public List<PlayerMatchStats> players = new();

        public bool HasWinner => winnerId >= 0;

        public PlayerMatchStats GetPlayer(int playerID)
        {
            for (int i = 0; i < players.Count; i++)
                if (players[i].playerID == playerID) return players[i];
            return null;
        }
    }
}
