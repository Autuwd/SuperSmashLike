using System.Collections.Generic;
using System.Linq;

// ============================================================
// ArcadeCatalog — 经典闯关关卡表 + 评分（M11-D6/D7）
// 职责：
//   1. 提供 8 关推进 + 2 场 Boss 的固定关卡表（对齐 Docs/16 §7.1）
//   2. 按关卡数 + 难度系数 + 关卡评分计算总分与 S/A/B/C 评级
//   3. 提供关卡内的特殊规则标签（低重力 / 巨大化 / 伤害倍率 / 高速）
// 架构位置：Competition 层（纯数据 + 纯函数）
// ============================================================
namespace SuperSmashLike.Competition
{
    public static class ArcadeCatalog
    {
        // 【做什么】生成默认关卡表：8 普通关 + 2 Boss 关
        // 【注意】opponentFighter 存 FighterData 资产名，运行时按名解析；
        //   解析失败的槽位会被运行时替换成可选手里的下一个，不阻断流程。
        public static List<ArcadeStageDef> BuildDefaultStages()
        {
            return new List<ArcadeStageDef>
            {
                new() { index = 1, stageName = "第一关 · 热身",        opponentFighter = "FD_Knight",     cpuDifficulty = 0, baseScore = 800 },
                new() { index = 2, stageName = "第二关 · 弓手",        opponentFighter = "FD_Archer",     cpuDifficulty = 1, baseScore = 900 },
                new() { index = 3, stageName = "第三关 · 法师",        opponentFighter = "FD_Mage",       cpuDifficulty = 1, baseScore = 1000 },
                new() { index = 4, stageName = "第四关 · 蛮族",        opponentFighter = "FD_Barbarian",  cpuDifficulty = 2, baseScore = 1100 },
                new() { index = 5, stageName = "第五关 · 疾风",        opponentFighter = "FD_Rogue",      cpuDifficulty = 2, specialRule = "speedUp",   baseScore = 1200 },
                new() { index = 6, stageName = "第六关 · 守护者",      opponentFighter = "FD_Paladin",    cpuDifficulty = 2, baseScore = 1300 },
                new() { index = 7, stageName = "第七关 · 低重力",      opponentFighter = "FD_Archer",     cpuDifficulty = 3, specialRule = "lowGravity", baseScore = 1400 },
                new() { index = 8, stageName = "第八关 · 限时挑战",    opponentFighter = "FD_Mage",       cpuDifficulty = 3, isTimed = true, timeLimit = 60f, damageTarget = 80f, baseScore = 1500 },
                new() { index = 9, stageName = "第九关 · 巨型蛮族",    opponentFighter = "FD_Barbarian",  cpuDifficulty = 3, specialRule = "giant",     baseScore = 1700 },
                new() { index = 10, stageName = "最终关 · 冠军",       opponentFighter = "FD_Knight",     cpuDifficulty = 3, isBoss = true, baseScore = 2200 },
            };
        }

        // 【做什么】难度系数（简单 0.8 / 普通 1.0 / 困难 1.25）
        public static float DifficultyMul(int difficulty)
            => difficulty <= 0 ? 0.8f : difficulty == 1 ? 1.0f : 1.25f;

        // 【做什么】单关评分：剩余命数 + 剩余时间 + 无伤奖励 → S/A/B/C
        // 【参数】stocksLeft = 通关时剩余命数；damageTaken = 本关累计受伤%；
        //   timeRatio = 剩余时间占比（限时关用，常规关传 1）
        public static float ScoreStage(ArcadeStageDef def, int stocksLeft, float damageTaken, float timeRatio)
        {
            float score = def != null ? def.baseScore : 1000f;

            // 命数加成：每多留一条命 +25%
            score *= 1f + 0.25f * UnityEngine.Mathf.Max(0, stocksLeft - 1);

            // 受伤惩罚：受伤百分比越高，得分越低（最高扣 40%）
            float dmgPenalty = UnityEngine.Mathf.Clamp01(damageTaken / 200f) * 0.4f;
            score *= 1f - dmgPenalty;

            // 时间奖励
            if (def != null && def.isTimed)
                score *= 0.9f + 0.3f * UnityEngine.Mathf.Clamp01(timeRatio);

            return UnityEngine.Mathf.Max(0f, score);
        }

        // 【做什么】评级：按单关得分 / 基础分 的比例
        public static string GradeOf(float score, float baseScore)
        {
            if (baseScore <= 0f) return "C";
            float r = score / baseScore;
            if (r >= 1.35f) return "S";
            if (r >= 1.05f) return "A";
            if (r >= 0.8f) return "B";
            return "C";
        }

        // 【做什么】难度中文名
        public static string DifficultyName(int d)
            => d <= 0 ? "简单" : d == 1 ? "普通" : d == 2 ? "困难" : "地狱";
    }
}
