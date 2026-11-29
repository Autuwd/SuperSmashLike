using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// ============================================================
// BranchMap — 分支进度图（闯关 / 无尽共用）
// 职责：
//   1. 用"节点 + 有向边"描述一条可选路径：当前在哪、下一步能去哪
//   2. 每个分支携带不同奖励（回血 / 加命 / 加分 / 特殊规则）
//   3. 提供"只显示可达节点"的布局数据，供 UI 按层绘制
// 架构位置：Competition 层（纯逻辑，无 Unity 依赖）
//
// 【设计】层（row）= 进度深度；同层节点 = 互斥分支。
//   玩家每层只能选一个，选完推进到该节点的后继层。
// ============================================================
namespace SuperSmashLike.Competition
{
    // 分支奖励类型
    public enum BranchReward
    {
        None = 0,
        HealDamage,     // 恢复伤害%（闯关专用）
        ExtraLife,      // +1 命
        ExtraContinue,  // +1 续关
        BonusScore,     // 额外分数
        LowGravity,     // 该分支特殊规则：低重力
        Giant,          // 该分支特殊规则：巨大化对手
        SpeedUp,        // 该分支特殊规则：高速
        Elite,          // 精英战：难度更高、奖励更高
    }

    public class BranchNode
    {
        public int id;
        public int row;             // 第几层（0 起）
        public int column;          // 层内第几个（用于横向排布）
        public string label = "";   // 节点名（如「精英战」「补给点」）
        public string detail = "";  // 一句话说明

        public BranchReward reward = BranchReward.None;
        public float rewardValue;   // 数值（回血力度 / 加分数 / 规则强度）
        public int cpuDifficulty = 1;

        public bool isBoss;
        public bool isTimed;
        public string opponentFighter = "";

        // 【M20·剧情】进入本节点（开打前）要播放的剧情 id，见 StoryScript.Id*
        // 【默认空】由 BranchMap 建图时按"层 + 分支"填好；空则该节点不播剧情。
        public string storyKey = "";

        // 【M21·剧情】本关打完之后的战报剧情 id（胜利 / 失败各一段）
        // 【默认空】留空时 StoryScript.PostBeatId 按 <storyKey>_win / <storyKey>_lose 推导，
        //   所以这里一般不用手填 —— 只有想给某关特殊文案时才显式覆盖。
        public string winStoryKey = "";
        public string loseStoryKey = "";

        // 后继节点 id（分支：同一节点可有多个后继；不同节点可指向同一后继实现汇合）
        public List<int> next = new List<int>();

        public bool visited;
        public bool cleared;
    }

    public class BranchMap
    {
        public List<BranchNode> Nodes { get; } = new();
        public int CurrentId { get; set; } = -1;

        public int RowCount => Nodes.Count == 0 ? 0 : Nodes.Max(n => n.row) + 1;

        public BranchNode Current => Find(CurrentId);

        public BranchNode Find(int id) => Nodes.FirstOrDefault(n => n.id == id);

        public IEnumerable<BranchNode> Row(int row) => Nodes.Where(n => n.row == row).OrderBy(n => n.column);

        // 【做什么】当前可选的下一个节点（从 Current 的后继里取）
        public List<BranchNode> NextChoices()
        {
            var cur = Current;
            if (cur == null) return new List<BranchNode>();

            var list = new List<BranchNode>();
            foreach (int id in cur.next)
            {
                var n = Find(id);
                if (n != null) list.Add(n);
            }
            return list;
        }

        // 【做什么】选择某个后继节点并推进
        public bool Choose(int nodeId)
        {
            var cur = Current;
            if (cur == null) return false;
            if (!cur.next.Contains(nodeId)) return false;

            var n = Find(nodeId);
            if (n == null) return false;

            cur.cleared = true;
            n.visited = true;
            CurrentId = nodeId;
            return true;
        }

        // 【做什么】起点：第 0 层唯一节点
        public void Start()
        {
            var first = Row(0).FirstOrDefault();
            if (first == null) return;
            first.visited = true;
            CurrentId = first.id;
        }

        public bool IsFinished
        {
            get
            {
                var cur = Current;
                return cur != null && cur.next.Count == 0;
            }
        }

        // ------------------------------------------------------------------
        // 预置地图
        // ------------------------------------------------------------------

        // 【做什么】闯关分支图：关卡链 + 每层 2 选 1，最后汇合到 Boss
        // 【M21·扩建】原本只有 5 层（起点 + 3 层分支 + Boss），一条路实际只打 **4 场**，
        //   通关快得像"点了两下就结束了"。现在扩成 **10 层 / 一条路 9 场**：
        //     R0 起点 → R1..R8 各 2 选 1 → R9 Boss
        //   每层 2 个分支 = 8 个可选关卡，路线组合 2^8 = 256 种，重复可玩性也起来了。
        // 【布局】
        //   R0      第一关（起点，热身，不参与分支）
        //   R1   补给点        精英战
        //   R2   标准战        低重力战
        //   R3   休息点        巨型战
        //   R4   疾风战        守护战
        //   R5   限时战        宝箱战
        //   R6   试炼场        暗影战
        //   R7   熔炉战        冰原战
        //   R8   强者之路      背水一战
        //   R9          最终 Boss
        public static BranchMap BuildArcade(int baseDifficulty)
        {
            var m = new BranchMap();

            int d = UnityEngine.Mathf.Clamp(baseDifficulty, 0, 3);

            // R0 起点
            // 【M20·剧情】起点层不单独挂剧情：它的"入场演出"就是整局的序章
            //   （ArcadePanel 点开始闯关时播）。玩家从 R0 只能往 R1 走，
            //   R0 本身永远不会作为"确认进入的节点"被 StartArcadeNode 打开，
            //   所以这里 storyKey 留空是**有意为之**，不是漏配。
            var r0 = Node(m, 0, 0, "第一关", "标准对手 · 热身", d, "FD_Knight");
            r0.detail = "标准对手 · 热身";

            // R1 两个分支
            var r1a = Node(m, 1, 0, "补给点", "轻松对手，胜利恢复 10% 伤害", d, "FD_Mage");
            r1a.reward = BranchReward.HealDamage;
            r1a.rewardValue = 10f;

            var r1b = Node(m, 1, 1, "精英战", "困难对手，奖励 +1 命", Mathf.Min(d + 1, 3), "FD_Barbarian");
            r1b.reward = BranchReward.ExtraLife;
            r1b.rewardValue = 1f;

            // R2 两个分支
            var r2a = Node(m, 2, 0, "标准战", "普通难度，+500 分", d, "FD_Archer");
            r2a.reward = BranchReward.BonusScore;
            r2a.rewardValue = 500f;

            var r2b = Node(m, 2, 1, "低重力战", "低重力赛制，+800 分", Mathf.Min(d + 1, 3), "FD_Rogue");
            r2b.reward = BranchReward.LowGravity;
            r2b.rewardValue = 800f;

            // R3 两个分支
            var r3a = Node(m, 3, 0, "休息点", "恢复 15% 伤害 +1 续关", d, "FD_Paladin");
            r3a.reward = BranchReward.ExtraContinue;
            r3a.rewardValue = 1f;

            var r3b = Node(m, 3, 1, "巨型战", "巨大化对手，+1200 分", Mathf.Min(d + 1, 3), "FD_Barbarian");
            r3b.reward = BranchReward.Giant;
            r3b.rewardValue = 1200f;

            // ---- M21 新增的 R4~R8（让一条路线有 9 场而不是 4 场）----

            // R4
            var r4a = Node(m, 4, 0, "疾风战", "高速对手，考验立回", Mathf.Min(d + 1, 3), "FD_Rogue");
            r4a.reward = BranchReward.SpeedUp;
            r4a.rewardValue = 900f;

            var r4b = Node(m, 4, 1, "守护战", "对手护盾更厚，+1000 分", d, "FD_Paladin");
            r4b.reward = BranchReward.BonusScore;
            r4b.rewardValue = 1000f;

            // R5
            var r5a = Node(m, 5, 0, "限时战", "速杀挑战，+1 续关", Mathf.Min(d + 1, 3), "FD_Archer");
            r5a.reward = BranchReward.ExtraContinue;
            r5a.rewardValue = 1f;

            var r5b = Node(m, 5, 1, "宝箱战", "普通对手，+1400 分", d, "FD_Mage");
            r5b.reward = BranchReward.BonusScore;
            r5b.rewardValue = 1400f;

            // R6
            var r6a = Node(m, 6, 0, "试炼场", "恢复 20% 伤害", d, "FD_Knight");
            r6a.reward = BranchReward.HealDamage;
            r6a.rewardValue = 20f;

            var r6b = Node(m, 6, 1, "暗影战", "困难对手，+1 命", Mathf.Min(d + 1, 3), "FD_Rogue");
            r6b.reward = BranchReward.ExtraLife;
            r6b.rewardValue = 1f;

            // R7
            var r7a = Node(m, 7, 0, "熔炉战", "巨大化对手，+1600 分", Mathf.Min(d + 1, 3), "FD_Barbarian");
            r7a.reward = BranchReward.Giant;
            r7a.rewardValue = 1600f;

            var r7b = Node(m, 7, 1, "冰原战", "低重力赛制，+1500 分", Mathf.Min(d + 1, 3), "FD_Mage");
            r7b.reward = BranchReward.LowGravity;
            r7b.rewardValue = 1500f;

            // R8
            var r8a = Node(m, 8, 0, "强者之路", "地狱难度，+1 续关", 3, "FD_Paladin");
            r8a.reward = BranchReward.ExtraContinue;
            r8a.rewardValue = 1f;

            var r8b = Node(m, 8, 1, "背水一战", "地狱难度，+2000 分", 3, "FD_Barbarian");
            r8b.reward = BranchReward.BonusScore;
            r8b.rewardValue = 2000f;

            // R9 Boss
            var r9 = Node(m, 9, 0, "最终关 · 冠军", "BOSS 战 · 高额基础分", Mathf.Min(d + 1, 3), "FD_Knight");
            r9.isBoss = true;

            // 【M20·剧情】逐节点挂剧情段落（id 定义在 StoryScript）
            r1a.storyKey = "arcade_r1a";
            r1b.storyKey = "arcade_r1b";
            r2a.storyKey = "arcade_r2a";
            r2b.storyKey = "arcade_r2b";
            r3a.storyKey = "arcade_r3a";
            r3b.storyKey = "arcade_r3b";
            r4a.storyKey = "arcade_r4a";
            r4b.storyKey = "arcade_r4b";
            r5a.storyKey = "arcade_r5a";
            r5b.storyKey = "arcade_r5b";
            r6a.storyKey = "arcade_r6a";
            r6b.storyKey = "arcade_r6b";
            r7a.storyKey = "arcade_r7a";
            r7b.storyKey = "arcade_r7b";
            r8a.storyKey = "arcade_r8a";
            r8b.storyKey = "arcade_r8b";
            r9.storyKey = StoryScript.IdBoss;

            // 连线：起点 → R1 两选；之后每层各 → 下一层两选；R8 各 → Boss
            r0.next.AddRange(new[] { r1a.id, r1b.id });
            r1a.next.AddRange(new[] { r2a.id, r2b.id });
            r1b.next.AddRange(new[] { r2a.id, r2b.id });
            r2a.next.AddRange(new[] { r3a.id, r3b.id });
            r2b.next.AddRange(new[] { r3a.id, r3b.id });
            r3a.next.AddRange(new[] { r4a.id, r4b.id });
            r3b.next.AddRange(new[] { r4a.id, r4b.id });
            r4a.next.AddRange(new[] { r5a.id, r5b.id });
            r4b.next.AddRange(new[] { r5a.id, r5b.id });
            r5a.next.AddRange(new[] { r6a.id, r6b.id });
            r5b.next.AddRange(new[] { r6a.id, r6b.id });
            r6a.next.AddRange(new[] { r7a.id, r7b.id });
            r6b.next.AddRange(new[] { r7a.id, r7b.id });
            r7a.next.AddRange(new[] { r8a.id, r8b.id });
            r7b.next.AddRange(new[] { r8a.id, r8b.id });
            r8a.next.Add(r9.id);
            r8b.next.Add(r9.id);

            m.Start();
            return m;
        }

        // 【做什么】无尽可能分支图：6 层，持续 2 选 1，最后一层可继续（无尽循环）
        // 【重点】无尽本质是"无限层"，这里做成 6 层后回到起点式的循环占位，
        //   实际轮数由 EndlessRound 决定，地图用于展示本次可选路径。
        public static BranchMap BuildEndless(int startDifficulty)
        {
            var m = new BranchMap();
            int d = UnityEngine.Mathf.Clamp(startDifficulty, 0, 3);

            var r0 = Node(m, 0, 0, "第 1 波", "随机对手", d, "");

            var r1a = Node(m, 1, 0, "速攻路线", "高速对手 · 连胜 +1 额外计分", d, "");
            r1a.reward = BranchReward.BonusScore;
            r1a.rewardValue = 300f;

            var r1b = Node(m, 1, 1, "稳健路线", "普通对手 · 恢复 8% 伤害", Mathf.Max(d - 1, 0), "");
            r1b.reward = BranchReward.HealDamage;
            r1b.rewardValue = 8f;

            var r2a = Node(m, 2, 0, "精英波", "困难对手 · +1 命", HttpClamp(d + 1), "");
            r2a.reward = BranchReward.ExtraLife;
            r2a.rewardValue = 1f;

            var r2b = Node(m, 2, 1, "补给波", "简单对手 · +600 分", Mathf.Max(d - 1, 0), "");
            r2b.reward = BranchReward.BonusScore;
            r2b.rewardValue = 600f;

            var r3a = Node(m, 3, 0, "低重力波", "低重力赛制 · +900 分", HttpClamp(d + 1), "");
            r3a.reward = BranchReward.LowGravity;
            r3a.rewardValue = 900f;

            var r3b = Node(m, 3, 1, "高速波", "高速对手 · +700 分", HttpClamp(d + 1), "");
            r3b.reward = BranchReward.SpeedUp;
            r3b.rewardValue = 700f;

            var r4 = Node(m, 4, 0, "决胜波", "精英决战 · 连胜纪录 +1", 3, "");
            r4.reward = BranchReward.Elite;

            r0.next.AddRange(new[] { r1a.id, r1b.id });
            r1a.next.AddRange(new[] { r2a.id, r2b.id });
            r1b.next.AddRange(new[] { r2a.id, r2b.id });
            r2a.next.AddRange(new[] { r3a.id, r3b.id });
            r2b.next.AddRange(new[] { r3a.id, r3b.id });
            r3a.next.Add(r4.id);
            r3b.next.Add(r4.id);

            m.Start();
            return m;
        }

        private static int HttpClamp(int d) => UnityEngine.Mathf.Clamp(d, 0, 3);

        private static BranchNode Node(BranchMap m, int row, int col, string label, string detail,
            int difficulty, string opponent)
        {
            var n = new BranchNode
            {
                id = m.Nodes.Count,
                row = row,
                column = col,
                label = label,
                detail = detail,
                cpuDifficulty = UnityEngine.Mathf.Clamp(difficulty, 0, 3),
                opponentFighter = opponent,
            };
            m.Nodes.Add(n);
            return n;
        }

        // 【做什么】奖励的一句话文案（UI 显示用）
        public static string RewardLabel(BranchReward r, float value) => r switch
        {
            BranchReward.HealDamage => $"恢复 {value:0}% 伤害",
            BranchReward.ExtraLife => $"+{value:0} 命",
            BranchReward.ExtraContinue => $"+{value:0} 续关",
            BranchReward.BonusScore => $"+{value:0} 分",
            BranchReward.LowGravity => $"低重力 · +{value:0} 分",
            BranchReward.Giant => $"巨大化对手 · +{value:0} 分",
            BranchReward.SpeedUp => $"高速对手 · +{value:0} 分",
            BranchReward.Elite => "精英战",
            _ => "无",
        };
    }
}
