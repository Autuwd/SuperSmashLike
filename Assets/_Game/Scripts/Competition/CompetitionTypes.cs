using System;
using System.Collections.Generic;

// ============================================================
// CompetitionTypes — M11 赛事系统的纯数据类型
// 职责：为锦标赛 / 联赛 / 团队赛 / 闯关 / 无尽 / 挑战 提供
//       可序列化的参赛者、对阵、积分、关卡、挑战定义
// 架构位置：Competition 层（纯数据，不依赖场景对象）
//
// 【注意】Unity 的 JsonUtility 不支持 Dictionary，
//   所有容器一律用 List<T>，键值关系用 id / 字段表达。
// ============================================================
namespace SuperSmashLike.Competition
{
    // 赛事模式：GameManager 用它决定"这一局属于哪条流程"
    public enum CompetitionMode
    {
        None = 0,        // 普通对战 / 训练
        Tournament = 1,  // 锦标赛（单败淘汰）
        League = 2,      // 联赛（循环积分）
        Team = 3,        // 团队赛（红蓝 2v2）
        Arcade = 4,      // 经典闯关
        Endless = 5,     // 无尽模式
        Challenge = 6,   // 挑战模式
    }

    // 一名参赛者（人类或 CPU）
    [Serializable]
    public class Competitor
    {
        public int id;                      // 全局唯一（0..N-1），也用作 bracket 种子下标
        public string displayName = "";     // 显示名：P1 / CPU1 / 角色名
        public bool isHuman;
        public bool eliminated;
        public int cpuDifficulty = 1;       // 0..3
        public string fighterAssetName = ""; // FighterData 资产名（运行时解析）

        public Competitor Clone() => new Competitor
        {
            id = id,
            displayName = displayName,
            isHuman = isHuman,
            eliminated = eliminated,
            cpuDifficulty = cpuDifficulty,
            fighterAssetName = fighterAssetName,
        };
    }

    // 单场对阵（锦标赛 / 联赛共用）
    [Serializable]
    public class BracketMatch
    {
        public int round;            // 0 = 第一轮
        public int indexInRound;     // 本轮内第几场
        public int slotA = -1;       // 参赛者 id，-1 = 空/未定
        public int slotB = -1;
        public int winnerId = -1;    // -1 = 未打
        public bool played;
        public int killsA;
        public int killsB;

        public bool IsPending => !played && slotA >= 0 && slotB >= 0;
        public bool IsBye => !played && ((slotA >= 0) != (slotB >= 0));
        public int ReadyId => slotA >= 0 ? slotA : slotB;
    }

    // 循环赛赛程（联赛）
    [Serializable]
    public class LeagueFixture
    {
        public int index;
        public int round;
        public int slotA = -1;
        public int slotB = -1;
        public int winnerId = -1;   // -1 = 未打；-2 = 平局
        public bool played;
        public int killsA;
        public int killsB;
    }

    // 积分榜一行
    [Serializable]
    public class LeagueStanding
    {
        public int competitorId;
        public string displayName = "";
        public int played;
        public int wins;
        public int draws;
        public int losses;
        public int points;          // 胜 3 / 平 1 / 负 0
        public int kills;           // 总击杀（同分规则用）
        public int killsAgainst;

        public int GoalDiff => kills - killsAgainst;
    }

    // 闯关关卡定义
    [Serializable]
    public class ArcadeStageDef
    {
        public int index;                   // 1 起
        public string stageName = "";       // 关卡名
        public string opponentFighter = ""; // 对手 FighterData 资产名
        public int cpuDifficulty = 1;
        public bool isBoss;                 // Boss 关
        public bool isTimed;                // 限时挑战关
        public float timeLimit = 60f;       // 限时关秒数
        public float damageTarget = 80f;    // 限时关目标伤害
        public string specialRule = "";     // "" / lowGravity / giant / damageUp / speedUp
        public int baseScore = 1000;        // 基础分（评分用）

        public string RuleLabel => specialRule switch
        {
            "lowGravity" => "低重力",
            "giant" => "巨大化对手",
            "damageUp" => "伤害 1.5 倍",
            "speedUp" => "高速对手",
            _ => "标准",
        };
    }

    // 挑战定义 + 完成状态
    [Serializable]
    public class ChallengeDef
    {
        public string id = "";              // 稳定键（存档用）
        public string title = "";
        public string description = "";
        public int stars;                   // 难度星级 1..4
        public int cpuDifficulty = 1;
        public bool completed;
        public string bestNote = "";        // 完成时的一句话记录
    }

    // 赛事存档（无尽头衔 / 挑战完成状态）
    [Serializable]
    public class CompetitionSave
    {
        public int version = 1;
        public int endlessBestStreak;
        public int arcadeBestScore;
        public string arcadeBestGrade = "";
        public List<string> completedChallenges = new List<string>();
    }
}
