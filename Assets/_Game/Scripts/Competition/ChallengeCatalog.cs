using System.Collections.Generic;

// ============================================================
// ChallengeCatalog — 挑战模式定义（M11-D8）
// 职责：提供 8 条挑战（对齐 Docs/16 §7.3），含条件与完成判定入口
// 架构位置：Competition 层（纯数据）
//
// 【注意】条件检测需要战斗中的事件（击杀 / 受伤 / 盾反 / 连段），
//   本类只定义"是什么"，判定由 ChallengeTracker 在运行时消费。
// ============================================================
namespace SuperSmashLike.Competition
{
    // 挑战条件类型
    public enum ChallengeKind
    {
        NoDamage,        // 受伤不超过阈值
        SmashOnly,       // 只用 Smash 完成击杀
        ComboDamage,     // 单套连段达到阈值伤害
        FastKill,        // 限时内击杀
        TripleParry,     // 连续完美盾反次数
        StockLimit,      // 以限定命数通关
        LowGravity,      // 低重力赛制下取胜
        GiantKiller,     // 击败巨大化对手
    }

    public class ChallengeSpec
    {
        public string id;
        public string title;
        public string description;
        public int stars;
        public ChallengeKind kind;
        public int cpuDifficulty;

        // 条件参数（按 kind 解释）
        public float thresholdA;
        public int thresholdB;
    }

    public static class ChallengeCatalog
    {
        public static List<ChallengeSpec> BuildDefault()
        {
            return new List<ChallengeSpec>
            {
                new()
                {
                    id = "no_damage", title = "无伤通关", stars = 1,
                    description = "受伤不超过 10% 击败「困难」CPU",
                    kind = ChallengeKind.NoDamage, cpuDifficulty = 2, thresholdA = 10f,
                },
                new()
                {
                    id = "smash_only", title = "只用 Smash", stars = 2,
                    description = "仅用 Smash 攻击击杀 3 个「普通」CPU",
                    kind = ChallengeKind.SmashOnly, cpuDifficulty = 1, thresholdB = 3,
                },
                new()
                {
                    id = "combo_60", title = "百伤连段", stars = 3,
                    description = "单套连段造成 60% 以上伤害",
                    kind = ChallengeKind.ComboDamage, cpuDifficulty = 1, thresholdA = 60f,
                },
                new()
                {
                    id = "fast_kill", title = "快速击杀", stars = 1,
                    description = "10 秒内击杀「普通」CPU",
                    kind = ChallengeKind.FastKill, cpuDifficulty = 1, thresholdA = 10f,
                },
                new()
                {
                    id = "parry_king", title = "盾反之王", stars = 3,
                    description = "连续 3 次完美盾反",
                    kind = ChallengeKind.TripleParry, cpuDifficulty = 2, thresholdB = 3,
                },
                new()
                {
                    id = "stock_press", title = "命数压制", stars = 4,
                    description = "仅用 1 条命击败「困难」CPU",
                    kind = ChallengeKind.StockLimit, cpuDifficulty = 2, thresholdB = 1,
                },
                new()
                {
                    id = "low_gravity", title = "零重力", stars = 2,
                    description = "低重力赛制下击败「普通」CPU",
                    kind = ChallengeKind.LowGravity, cpuDifficulty = 1,
                },
                new()
                {
                    id = "giant_slayer", title = "巨人杀手", stars = 3,
                    description = "击败巨大化「困难」CPU",
                    kind = ChallengeKind.GiantKiller, cpuDifficulty = 2,
                },
            };
        }
    }
}
