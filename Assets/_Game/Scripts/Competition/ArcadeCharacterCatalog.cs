using System.Collections.Generic;
using SuperSmashLike.Core;
using UnityEngine;

// ============================================================
// ArcadeCharacterProfile — 冒险模式的「角色专属章节」档案
// 职责：
//   1. 把"哪个角色 → 哪些关卡 → 哪套剧情"绑定成一张表
//   2. 为每个角色提供独立的：序章 / 尾声 / 落败 剧情，以及章节标题
//   3. 提供该角色专属的关卡名称与对手替换规则
// 架构位置：Competition 层（纯数据 + 纯函数，不依赖 UI）
//
// 【重点·为什么要做"角色专属"而不是一套通用关卡】
//   冒险模式最核心的代入感来自"这一条路是为你这个角色铺的"。
//   如果六个角色走的是同一张图、同一段文本，玩家换角色只换了皮，
//   剧情里的"铁匠给你磨剑"对法师就完全说不通。
//   所以：关卡结构（层数 / 分支数）保持一致，**标题、旁白、对手、语气**按角色重写。
//
// 【重点·为什么键用角色资产名】
//   FighterData 资产名（FD_Knight 等）是稳定的、和存档/配置解耦的标识；
//   fighterName（显示名）可能被本地化或改写。取不到资产名时再退回显示名与职业猜测。
// ============================================================
namespace SuperSmashLike.Competition
{
    // 角色在故事里的"身份定位"——决定章节名与叙事视角
    public enum HeroArchetype
    {
        Knight = 0,      // 誓约骑士：守护与责任
        Archer = 1,      // 游侠射手：独行与猎场
        Mage = 2,        // 星辰法师：知识与代价
        Barbarian = 3,   // 蛮族战士：部落与荣耀
        Rogue = 4,       // 暗影行者：隐瞒与自由
        Paladin = 5,     // 圣殿守卫：信仰与审判
    }

    public class ArcadeCharacterProfile
    {
        /// <summary>匹配用的角色资产名（FD_Knight）</summary>
        public string fighterAssetName = "";
        /// <summary>匹配用的显示名（骑士），资产名匹配不到时兜底</summary>
        public string fighterDisplayName = "";
        /// <summary>角色定位</summary>
        public HeroArchetype archetype = HeroArchetype.Knight;

        /// <summary>章节名，显示在冒险模式面板与序章标题上</summary>
        public string chapterTitle = "";
        /// <summary>一句话副标题（面板上说明这个角色为什么来参赛）</summary>
        public string chapterTagline = "";

        /// <summary>起点层（第 1 层）在本角色线里的名字。空则沿用通用名。</summary>
        public string startLabel = "";

        /// <summary>该角色的序章剧情 id</summary>
        public string prologueId = "";
        /// <summary>该角色的尾声（通关）剧情 id</summary>
        public string endingId = "";
        /// <summary>该角色的落败剧情 id</summary>
        public string defeatId = "";

        /// <summary>
        /// 关卡名覆盖表：key = 通用关卡 id（arcade_r1a），value = 本角色视角的关卡名。
        /// 【注意】只改"显示名与文案"，关卡结构、奖励、难度完全沿用通用表 ——
        ///   否则六个角色 × 十个关卡就是六十套数值，平衡会失控。
        /// </summary>
        public Dictionary<string, string> stageLabels = new();

        /// <summary>
        /// 对手替换：key = 通用关卡 id，value = 该角色专属对手术士资产名。
        /// 【为什么要有】骑士的宿敌是堕落的同门、法师的对手是吞噬星辉的东西 ——
        ///   同一条路在不同角色眼里应该是不同的敌人。
        /// </summary>
        public Dictionary<string, string> opponents = new();

        // ------------------------------------------------------------------
        // 查询
        // ------------------------------------------------------------------

        public string StageLabel(string storyKey, string fallback)
        {
            if (!string.IsNullOrEmpty(storyKey) && stageLabels.TryGetValue(storyKey, out var v)
                && !string.IsNullOrEmpty(v))
                return v;
            return fallback;
        }

        public string OpponentFor(string storyKey, string fallback)
        {
            if (!string.IsNullOrEmpty(storyKey) && opponents.TryGetValue(storyKey, out var v)
                && !string.IsNullOrEmpty(v))
                return v;
            return fallback;
        }

        /// <summary>
        /// 【做什么】按角色档案重新命名一张闯关地图。
        /// 【为什么放在这里而不是 BranchMap】BranchMap 是"通用结构"（层数/奖励/难度），
        ///   角色相关的只有"显示名"和"对手皮肤"。把改写集中在档案这一层，
        ///   BranchMap 保持纯粹，日后加角色也不用动它。
        /// 【注意】只改 label 与 opponentFighter，**不动** reward / cpuDifficulty / isBoss ——
        ///   否则每个角色的平衡会各不相同，评测和调参都会失控。
        /// 【重点·Boss 的 key 不是 arcade_boss】Boss 节点的 storyKey 是
        ///   StoryScript.IdBoss（值 "arcade_boss"），而档案字典里按关卡 id 存。
        ///   早期只查 n.storyKey，Boss 那层永远查不到 → 六个角色的终章名与 Boss 都没被替换，
        ///   全都还是通用的「最终关 · 冠军」。这里对 Boss 额外兜一次。
        /// </summary>
        public void ApplyTo(BranchMap map)
        {
            if (map == null) return;
            foreach (var n in map.Nodes)
            {
                if (n == null) continue;

                // 【起点层】storyKey 为空（入场演出由序章负责），但**名字要换** ——
                //   否则玩家在地图上看到第 1 层还写着通用的「第一关」，一眼就露馅。
                //   约定：起点层的专属名存在 startLabel 里。
                if (n.row == 0 && string.IsNullOrEmpty(n.storyKey))
                {
                    if (!string.IsNullOrEmpty(startLabel)) n.label = startLabel;
                    n.opponentFighter = OpponentFor("arcade_start", n.opponentFighter);
                    continue;
                }

                string key = !string.IsNullOrEmpty(n.storyKey) ? n.storyKey
                           : n.isBoss ? StoryScript.IdBoss : "";

                n.label = StageLabel(key, n.label);
                n.opponentFighter = OpponentFor(key, n.opponentFighter);
            }
        }
    }

    // ============================================================
    // ArcadeCharacterCatalog — 六个角色的专属档案
    // ============================================================
    public static class ArcadeCharacterCatalog
    {
        private static List<ArcadeCharacterProfile> _cache;

        public static List<ArcadeCharacterProfile> All => _cache ??= Build();

        /// <summary>
        /// 按 FighterData 找档案。
        /// 【匹配顺序】资产名 → 显示名 → 资产名/显示名互相包含 → 按定位兜底 → 默认骑士。
        /// 【为什么这么宽容】赛事可能用 forcedSlots 传入资产名不同的变体，
        ///   宁可给一个"气质接近"的章节，也不要让玩家掉进空剧情。
        /// </summary>
        public static ArcadeCharacterProfile Resolve(FighterData fd)
        {
            if (fd == null) return All.Count > 0 ? All[0] : null;

            string asset = (fd.name ?? "").Trim();
            string display = (fd.fighterName ?? "").Trim();

            // ① 精确匹配
            foreach (var p in All)
            {
                if (!string.IsNullOrEmpty(p.fighterAssetName) && p.fighterAssetName == asset) return p;
                if (!string.IsNullOrEmpty(p.fighterDisplayName) && p.fighterDisplayName == display) return p;
            }

            // ② 包含匹配（FD_Knight_Skin2 / 「誓约骑士」这类）
            foreach (var p in All)
            {
                if (!string.IsNullOrEmpty(p.fighterAssetName) && asset.Contains(p.fighterAssetName)) return p;
                if (!string.IsNullOrEmpty(p.fighterAssetName) && asset.Contains(
                        p.fighterAssetName.Replace("FD_", ""), System.StringComparison.OrdinalIgnoreCase)) return p;
                if (!string.IsNullOrEmpty(p.fighterDisplayName) && display.Contains(p.fighterDisplayName)) return p;
            }

            // ③ 按资产名里的关键词猜定位（Knight / Archer / Mage / ...）
            var guess = GuessArchetype(asset + " " + display);
            foreach (var p in All)
                if (p.archetype == guess) return p;

            return All[0];
        }

        private static HeroArchetype GuessArchetype(string haystack)
        {
            string s = haystack.ToLowerInvariant();
            if (s.Contains("archer") || s.Contains("弓") || s.Contains("射")) return HeroArchetype.Archer;
            if (s.Contains("mage") || s.Contains("法")) return HeroArchetype.Mage;
            if (s.Contains("barbarian") || s.Contains("蛮")) return HeroArchetype.Barbarian;
            if (s.Contains("rogue") || s.Contains("刺") || s.Contains("贼")) return HeroArchetype.Rogue;
            if (s.Contains("paladin") || s.Contains("圣")) return HeroArchetype.Paladin;
            return HeroArchetype.Knight;
        }

        // ------------------------------------------------------------------
        // 档案定义
        // ------------------------------------------------------------------

        private static List<ArcadeCharacterProfile> Build()
        {
            return new List<ArcadeCharacterProfile>
            {
                Knight(),
                Archer(),
                Mage(),
                Barbarian(),
                Rogue(),
                Paladin(),
            };
        }

        // ---------- 誓约骑士 ----------
        private static ArcadeCharacterProfile Knight()
        {
            var p = new ArcadeCharacterProfile
            {
                fighterAssetName = "FD_Knight",
                fighterDisplayName = "骑士",
                archetype = HeroArchetype.Knight,
                chapterTitle = "誓约之章 · 断裂的剑誓",
                chapterTagline = "你是最后一个记得那条誓约的人。",
                startLabel = "第一层 · 山门",
                prologueId = "knight_prologue",
                endingId = "knight_ending",
                defeatId = "knight_defeat",
            };

            p.stageLabels["arcade_r1a"] = "第一层 · 旧营火";
            p.stageLabels["arcade_r1b"] = "第一层 · 同门";
            p.stageLabels["arcade_r2a"] = "第二层 · 断桥";
            p.stageLabels["arcade_r2b"] = "第二层 · 失重回廊";
            p.stageLabels["arcade_r3a"] = "第三层 · 誓约碑";
            p.stageLabels["arcade_r3b"] = "第三层 · 石像守卫";
            p.stageLabels["arcade_r4a"] = "第四层 · 疾风试剑";
            p.stageLabels["arcade_r4b"] = "第四层 · 铁壁";
            p.stageLabels["arcade_r5a"] = "第五层 · 百息之限";
            p.stageLabels["arcade_r5b"] = "第五层 · 遗物箱";
            p.stageLabels["arcade_r6a"] = "第六层 · 无人看台";
            p.stageLabels["arcade_r6b"] = "第六层 · 影剑";
            p.stageLabels["arcade_r7a"] = "第七层 · 熔炉之门";
            p.stageLabels["arcade_r7b"] = "第七层 · 霜刃";
            p.stageLabels["arcade_r8a"] = "第八层 · 誓约尽头";
            p.stageLabels["arcade_r8b"] = "第八层 · 无退之路";
            p.stageLabels["arcade_boss"] = "终章 · 蚀日骑士";

            // 骑士线的对手：同门叛徒 / 堕落的守卫，偏重型
            p.opponents["arcade_r1b"] = "FD_Paladin";
            p.opponents["arcade_r6b"] = "FD_Rogue";
            p.opponents["arcade_boss"] = "FD_Paladin";   // 蚀日骑士 = 堕落的同门
            return p;
        }

        // ---------- 游侠射手 ----------
        private static ArcadeCharacterProfile Archer()
        {
            var p = new ArcadeCharacterProfile
            {
                fighterAssetName = "FD_Archer",
                fighterDisplayName = "射手",
                archetype = HeroArchetype.Archer,
                chapterTitle = "游猎之章 · 最后一支箭",
                chapterTagline = "你只带来了三壶箭，而路有十层。",
                startLabel = "第一层 · 哨塔外",
                prologueId = "archer_prologue",
                endingId = "archer_ending",
                defeatId = "archer_defeat",
            };

            p.stageLabels["arcade_r1a"] = "第一层 · 猎场边缘";
            p.stageLabels["arcade_r1b"] = "第一层 · 独木桥";
            p.stageLabels["arcade_r2a"] = "第二层 · 逆风坡";
            p.stageLabels["arcade_r2b"] = "第二层 · 浮空靶场";
            p.stageLabels["arcade_r3a"] = "第三层 · 箭羽堆";
            p.stageLabels["arcade_r3b"] = "第三层 · 重甲猎物";
            p.stageLabels["arcade_r4a"] = "第四层 · 追猎";
            p.stageLabels["arcade_r4b"] = "第四层 · 盾墙";
            p.stageLabels["arcade_r5a"] = "第五层 · 一息三箭";
            p.stageLabels["arcade_r5b"] = "第五层 · 上锁的猎获";
            p.stageLabels["arcade_r6a"] = "第六层 · 无人荒野";
            p.stageLabels["arcade_r6b"] = "第六层 · 影中之物";
            p.stageLabels["arcade_r7a"] = "第七层 · 火线";
            p.stageLabels["arcade_r7b"] = "第七层 · 雪原追踪";
            p.stageLabels["arcade_r8a"] = "第八层 · 最后三支";
            p.stageLabels["arcade_r8b"] = "第八层 · 无处可退";
            p.stageLabels["arcade_boss"] = "终章 · 遮天之翼";

            p.opponents["arcade_r1b"] = "FD_Rogue";
            p.opponents["arcade_r6b"] = "FD_Mage";
            p.opponents["arcade_boss"] = "FD_Mage";   // 遮天之翼 = 空中法师
            return p;
        }

        // ---------- 星辰法师 ----------
        private static ArcadeCharacterProfile Mage()
        {
            var p = new ArcadeCharacterProfile
            {
                fighterAssetName = "FD_Mage",
                fighterDisplayName = "法师",
                archetype = HeroArchetype.Mage,
                chapterTitle = "星辉之章 · 借来的光",
                chapterTagline = "你借来的每一分光，都要还。",
                startLabel = "第一层 · 观星台",
                prologueId = "mage_prologue",
                endingId = "mage_ending",
                defeatId = "mage_defeat",
            };

            p.stageLabels["arcade_r1a"] = "第一层 · 观测台";
            p.stageLabels["arcade_r1b"] = "第一层 · 禁书看守";
            p.stageLabels["arcade_r2a"] = "第二层 · 星轨";
            p.stageLabels["arcade_r2b"] = "第二层 · 无重之室";
            p.stageLabels["arcade_r3a"] = "第三层 · 名字的代价";
            p.stageLabels["arcade_r3b"] = "第三层 · 石像回响";
            p.stageLabels["arcade_r4a"] = "第四层 · 疾星";
            p.stageLabels["arcade_r4b"] = "第四层 · 结界";
            p.stageLabels["arcade_r5a"] = "第五层 · 沙漏与咒";
            p.stageLabels["arcade_r5b"] = "第五层 · 封印之匣";
            p.stageLabels["arcade_r6a"] = "第六层 · 空无一人的讲堂";
            p.stageLabels["arcade_r6b"] = "第六层 · 影之学徒";
            p.stageLabels["arcade_r7a"] = "第七层 · 熔炉与水银";
            p.stageLabels["arcade_r7b"] = "第七层 · 霜之公式";
            p.stageLabels["arcade_r8a"] = "第八层 · 最后的推导";
            p.stageLabels["arcade_r8b"] = "第八层 · 不可逆之式";
            p.stageLabels["arcade_boss"] = "终章 · 吞光者";
            p.opponents["arcade_boss"] = "FD_Mage";       // 吞光者 = 同为法师的堕落者

            p.opponents["arcade_r1b"] = "FD_Paladin";
            p.opponents["arcade_r6b"] = "FD_Rogue";
            return p;
        }

        // ---------- 蛮族战士 ----------
        private static ArcadeCharacterProfile Barbarian()
        {
            var p = new ArcadeCharacterProfile
            {
                fighterAssetName = "FD_Barbarian",
                fighterDisplayName = "蛮族",
                archetype = HeroArchetype.Barbarian,
                chapterTitle = "血誓之章 · 带回火种",
                chapterTagline = "部落的火灭了。你得从别人的竞技场里借一点回来。",
                startLabel = "第一层 · 部族山门",
                prologueId = "barbarian_prologue",
                endingId = "barbarian_ending",
                defeatId = "barbarian_defeat",
            };

            p.stageLabels["arcade_r1a"] = "第一层 · 部族的旧账";
            p.stageLabels["arcade_r1b"] = "第一层 · 车轮战";
            p.stageLabels["arcade_r2a"] = "第二层 · 断崖";
            p.stageLabels["arcade_r2b"] = "第二层 · 浮空兽笼";
            p.stageLabels["arcade_r3a"] = "第三层 · 祖先的名字";
            p.stageLabels["arcade_r3b"] = "第三层 · 石之巨像";
            p.stageLabels["arcade_r4a"] = "第四层 · 追不上的猎物";
            p.stageLabels["arcade_r4b"] = "第四层 · 撞不开的盾";
            p.stageLabels["arcade_r5a"] = "第五层 · 一口气";
            p.stageLabels["arcade_r5b"] = "第五层 · 战利品";
            p.stageLabels["arcade_r6a"] = "第六层 · 无人喝彩";
            p.stageLabels["arcade_r6b"] = "第六层 · 影子里的野兽";
            p.stageLabels["arcade_r7a"] = "第七层 · 大熔炉";
            p.stageLabels["arcade_r7b"] = "第七层 · 冰封猎场";
            p.stageLabels["arcade_r8a"] = "第八层 · 血誓";
            p.stageLabels["arcade_r8b"] = "第八层 · 背靠火堆";
            p.stageLabels["arcade_boss"] = "终章 · 夺火者";
            p.opponents["arcade_boss"] = "FD_Paladin";    // 夺火者 = 披甲的强敌

            p.opponents["arcade_r1b"] = "FD_Knight";
            p.opponents["arcade_r6b"] = "FD_Archer";
            return p;
        }

        // ---------- 暗影行者 ----------
        private static ArcadeCharacterProfile Rogue()
        {
            var p = new ArcadeCharacterProfile
            {
                fighterAssetName = "FD_Rogue",
                fighterDisplayName = "刺客",
                archetype = HeroArchetype.Rogue,
                chapterTitle = "暗影之章 · 没有人见过你",
                chapterTagline = "报名簿上那个名字是假的。这才是你的优势。",
                startLabel = "第一层 · 外墙",
                prologueId = "rogue_prologue",
                endingId = "rogue_ending",
                defeatId = "rogue_defeat",
            };

            p.stageLabels["arcade_r1a"] = "第一层 · 后巷";
            p.stageLabels["arcade_r1b"] = "第一层 · 被盯上的人";
            p.stageLabels["arcade_r2a"] = "第二层 · 屋脊";
            p.stageLabels["arcade_r2b"] = "第二层 · 悬空索道";
            p.stageLabels["arcade_r3a"] = "第三层 · 假名字的墙";
            p.stageLabels["arcade_r3b"] = "第三层 · 走动的甲胄";
            p.stageLabels["arcade_r4a"] = "第四层 · 影子比谁快";
            p.stageLabels["arcade_r4b"] = "第四层 · 铁门后的呼吸";
            p.stageLabels["arcade_r5a"] = "第五层 · 一盏茶的时间";
            p.stageLabels["arcade_r5b"] = "第五层 · 该开的锁";
            p.stageLabels["arcade_r6a"] = "第六层 · 空巷";
            p.stageLabels["arcade_r6b"] = "第六层 · 另一个影子";
            p.stageLabels["arcade_r7a"] = "第七层 · 烟与火";
            p.stageLabels["arcade_r7b"] = "第七层 · 霜上留痕";
            p.stageLabels["arcade_r8a"] = "第八层 · 无人知情";
            p.stageLabels["arcade_r8b"] = "第八层 · 无路则潜";
            p.stageLabels["arcade_boss"] = "终章 · 光下的影子";
            p.opponents["arcade_boss"] = "FD_Rogue";      // 光下的影子 = 同类

            p.opponents["arcade_r1b"] = "FD_Knight";
            p.opponents["arcade_r6b"] = "FD_Paladin";
            return p;
        }

        // ---------- 圣殿守卫 ----------
        private static ArcadeCharacterProfile Paladin()
        {
            var p = new ArcadeCharacterProfile
            {
                fighterAssetName = "FD_Paladin",
                fighterDisplayName = "圣殿",
                archetype = HeroArchetype.Paladin,
                chapterTitle = "审判之章 · 举盾的人",
                chapterTagline = "你被派来审判这场比赛。可你自己也站在台上。",
                startLabel = "第一层 · 圣殿前庭",
                prologueId = "paladin_prologue",
                endingId = "paladin_ending",
                defeatId = "paladin_defeat",
            };

            p.stageLabels["arcade_r1a"] = "第一层 · 圣火";
            p.stageLabels["arcade_r1b"] = "第一层 · 叛教的剑";
            p.stageLabels["arcade_r2a"] = "第二层 · 断誓桥";
            p.stageLabels["arcade_r2b"] = "第二层 · 空悬圣所";
            p.stageLabels["arcade_r3a"] = "第三层 · 审判碑";
            p.stageLabels["arcade_r3b"] = "第三层 · 石之裁判";
            p.stageLabels["arcade_r4a"] = "第四层 · 追讨";
            p.stageLabels["arcade_r4b"] = "第四层 · 盾与盾";
            p.stageLabels["arcade_r5a"] = "第五层 · 最后的晚祷";
            p.stageLabels["arcade_r5b"] = "第五层 · 圣物匣";
            p.stageLabels["arcade_r6a"] = "第六层 · 空无一人的教堂";
            p.stageLabels["arcade_r6b"] = "第六层 · 影中的异端";
            p.stageLabels["arcade_r7a"] = "第七层 · 火刑台";
            p.stageLabels["arcade_r7b"] = "第七层 · 苦修之霜";
            p.stageLabels["arcade_r8a"] = "第八层 · 最后的审判";
            p.stageLabels["arcade_r8b"] = "第八层 · 无路可退";
            p.stageLabels["arcade_boss"] = "终章 · 伪神";

            p.opponents["arcade_r1b"] = "FD_Knight";
            p.opponents["arcade_r6b"] = "FD_Mage";
            p.opponents["arcade_boss"] = "FD_Barbarian";   // 伪神 = 巨大的偶像
            return p;
        }
    }
}
