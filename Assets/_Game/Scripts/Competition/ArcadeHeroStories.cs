using System.Collections.Generic;

// ============================================================
// ArcadeHeroStories — 六个角色的专属剧情（序章 / 尾声 / 落败）
// 职责：
//   1. 每个角色一套独立的入场动机、通关结局、失败收场
//   2. 与 ArcadeCharacterCatalog 的档案一一对应（id 在那边登记）
// 架构位置：Competition 层（纯文本数据，由 StoryScript 汇总进总表）
//
// 【重点·为什么单独拆一个文件】
//   StoryScript.cs 已经是"关卡剧情"的总表（9 层 × 入场 + 胜 + 负 ≈ 50 段）。
//   再往里塞 6 个角色 × 3 段 = 18 段，那个文件会变成 1500 行、难以定位。
//   按"关卡的"与"角色的"拆开，改哪一类就只动哪一个文件。
//
// 【写作约束】（与 StoryScript 一致，改动时别破坏）
//   · 每行不超过约 40 个汉字（对话框一行放得下）
//   · 旁白统一用 StoryScript.NarrationSpeaker（「旁白」）
//   · 角色自己的台词要能听出"这个人是谁"：骑士讲誓约、射手讲距离、法师讲代价、
//     蛮族讲部落、刺客讲名字、圣殿讲审判
// ============================================================
namespace SuperSmashLike.Competition
{
    internal static class ArcadeHeroStories
    {
        /// <summary>把六个角色的 18 段剧情追加入总表。</summary>
        public static void AppendAll(List<StoryBeat> list)
        {
            Append(list, "knight",
                chapter: "誓约之章 · 断裂的剑誓",
                stageLabel: "诸界竞技场 · 报名处",
                caption: "你把断掉的剑誓重新绑了一遍。",
                mood: StoryMood.Dawn,
                lines: new[]
                {
                    new StoryLine("旁白", "百年前，骑士团在这里立誓守护日冕。后来誓约断了，人散了。"),
                    new StoryLine("旁白", "你是最后一个还记得那条誓约的人。"),
                    new StoryLine("仲裁官 奥尔登", "誓约挡不住蚀日。剑可以。", "paladin"),
                    new StoryLine("旁白", "你把剑插回鞘里。这次不是为了荣耀。"),
                },
                endingCaption: "日冕重新亮起时，你听见很远的地方有人立誓。",
                endingLines: new[]
                {
                    new StoryLine("旁白", "日冕亮起来的时候，看台上有人在重复那条旧誓约。"),
                    new StoryLine("旁白", "一个、两个，然后整座竞技场都在念。"),
                    new StoryLine("仲裁官 奥尔登", "誓约没断。只是没人念而已。", "paladin"),
                },
                defeatCaption: "剑断了。誓约还没断。",
                defeatLines: new[]
                {
                    new StoryLine("旁白", "剑在最后一击时折成了两段。"),
                    new StoryLine("旁白", "但你没有松手 —— 折了的剑也能立着。"),
                    new StoryLine("仲裁官 奥尔登", "下一次来，带上新的誓约。", "paladin"),
                });

            Append(list, "archer",
                chapter: "游猎之章 · 最后一支箭",
                stageLabel: "诸界竞技场 · 外环",
                caption: "三壶箭，十层路。",
                mood: StoryMood.Dusk,
                lines: new[]
                {
                    new StoryLine("旁白", "你带了三十支箭。竞技场有十层，每层至少三个人。"),
                    new StoryLine("旁白", "数学不太好，但你也算过。"),
                    new StoryLine("铁匠 格罗姆", "箭我多磨了几支。别省着。", "barbarian"),
                    new StoryLine("旁白", "你把第一支箭搭上弦，没拉满。"),
                },
                endingCaption: "最后一支箭，你没有射出去。",
                endingLines: new[]
                {
                    new StoryLine("旁白", "走到顶层的时候，箭壶里还剩一支。"),
                    new StoryLine("旁白", "你没有射。你把它插进了台面的缝里。"),
                    new StoryLine("铁匠 格罗姆", "留着吧。下次还来。", "barbarian"),
                },
                defeatCaption: "箭壶空了。",
                defeatLines: new[]
                {
                    new StoryLine("旁白", "你摸到箭壶底的时候，摸到的是空的。"),
                    new StoryLine("旁白", "空手站在台中央，比任何一次拉弓都安静。"),
                    new StoryLine("铁匠 格罗姆", "箭打光了不算输。人还在就行。", "barbarian"),
                });

            Append(list, "mage",
                chapter: "星辉之章 · 借来的光",
                stageLabel: "诸界竞技场 · 观星台",
                caption: "每一分借来的光，都有账。",
                mood: StoryMood.Night,
                lines: new[]
                {
                    new StoryLine("旁白", "法师的力量从来不是自己的 —— 是向星辉借的。"),
                    new StoryLine("旁白", "借光要还。竞技场是唯一能还清的地方。"),
                    new StoryLine("仲裁官 奥尔登", "你确定还得清？", "paladin"),
                    new StoryLine("旁白", "你合上书。答案写在最后一页，但你没翻。"),
                },
                endingCaption: "账结清了。星辉收回了它的光。",
                endingLines: new[]
                {
                    new StoryLine("旁白", "日冕亮起时，你手里的光暗了下去。"),
                    new StoryLine("旁白", "那不是失去 —— 是还完了。"),
                    new StoryLine("仲裁官 奥尔登", "从此以后，你的光是你自己的。", "paladin"),
                },
                defeatCaption: "账没还清。",
                defeatLines: new[]
                {
                    new StoryLine("旁白", "书在最后一页自己合上了。"),
                    new StoryLine("旁白", "债还在。它不会因为一次失败就消失。"),
                    new StoryLine("仲裁官 奥尔登", "那就再来一次。账，总是要还的。", "paladin"),
                });

            Append(list, "barbarian",
                chapter: "血誓之章 · 带回火种",
                stageLabel: "诸界竞技场 · 铁门外",
                caption: "部落的火，灭了三天。",
                mood: StoryMood.Inferno,
                lines: new[]
                {
                    new StoryLine("旁白", "部落的火灭了。不是因为雨，是因为没人去取新的。"),
                    new StoryLine("旁白", "按规矩，取火的人得先打赢一场。"),
                    new StoryLine("铁匠 格罗姆", "带上这个。你爹当年也拿的它。", "barbarian"),
                    new StoryLine("旁白", "你把那块磨得发亮的铁握进了手心。"),
                },
                endingCaption: "火种带回去了。",
                endingLines: new[]
                {
                    new StoryLine("旁白", "你从日冕上引了一簇火，装进带进去的陶罐。"),
                    new StoryLine("旁白", "回程的路上，你一直用身体挡着风。"),
                    new StoryLine("铁匠 格罗姆", "烧起来了。整座山都看得见。", "barbarian"),
                },
                defeatCaption: "火种没能带回去。",
                defeatLines: new[]
                {
                    new StoryLine("旁白", "陶罐碎在台面上，火苗跳了两下就灭了。"),
                    new StoryLine("旁白", "你在原地站了很久，直到看台上的人走完。"),
                    new StoryLine("铁匠 格罗姆", "火灭了还能再点。人回来就行。", "barbarian"),
                });

            Append(list, "rogue",
                chapter: "暗影之章 · 没有人见过你",
                stageLabel: "诸界竞技场 · 侧门",
                caption: "报名簿上那个名字，是假的。",
                mood: StoryMood.Night,
                lines: new[]
                {
                    new StoryLine("旁白", "报名簿上写着一个名字。那个名字昨天还不存在。"),
                    new StoryLine("旁白", "这就是你的优势 —— 没人知道你是谁，也就没人知道该防什么。"),
                    new StoryLine("仲裁官 奥尔登", "登记簿不会记错。只是它记的不是真名。", "paladin"),
                    new StoryLine("旁白", "你笑了一下，侧身走进了阴影里。"),
                },
                endingCaption: "登记簿上，那个名字被划掉了。",
                endingLines: new[]
                {
                    new StoryLine("旁白", "通关之后，登记簿上那个假名被人划了一道。"),
                    new StoryLine("旁白", "划线的人不知道是谁划的。也没人看见你离开。"),
                    new StoryLine("仲裁官 奥尔登", "下次，用真名也没关系。", "paladin"),
                },
                defeatCaption: "名字还留在簿上。",
                defeatLines: new[]
                {
                    new StoryLine("旁白", "你被抬出去的时候，登记簿还摊在桌上。"),
                    new StoryLine("旁白", "那个假名静静躺在纸面上，像个没兑现的玩笑。"),
                    new StoryLine("仲裁官 奥尔登", "假的也好。至少它记住你了。", "paladin"),
                });

            Append(list, "paladin",
                chapter: "审判之章 · 举盾的人",
                stageLabel: "诸界竞技场 · 审判席",
                caption: "你被派来审判这场比赛。",
                mood: StoryMood.Dawn,
                lines: new[]
                {
                    new StoryLine("旁白", "圣殿让你来审判这场试炼 —— 判定它是否还配存在。"),
                    new StoryLine("旁白", "但要审判它，你得先站到台上。"),
                    new StoryLine("仲裁官 奥尔登", "审判者也要被审判。这是规矩。", "paladin"),
                    new StoryLine("旁白", "你把盾立在身侧。它比任何一次都沉。"),
                },
                endingCaption: "审判结束了。判词是：留下。",
                endingLines: new[]
                {
                    new StoryLine("旁白", "通关之后，你在判词上写了两个字：留下。"),
                    new StoryLine("旁白", "圣殿会不满。但判词是你写的。"),
                    new StoryLine("仲裁官 奥尔登", "第一次有人这么判。", "paladin"),
                },
                defeatCaption: "判词没写完。",
                defeatLines: new[]
                {
                    new StoryLine("旁白", "判词写到一半，盾碎了。"),
                    new StoryLine("旁白", "你跪在台面上，把最后两个字用手刻进了石缝。"),
                    new StoryLine("仲裁官 奥尔登", "刻下去的，就算数。", "paladin"),
                });
        }

        // ------------------------------------------------------------------
        // 组装
        // ------------------------------------------------------------------

        private static void Append(List<StoryBeat> list,
            string key,
            string chapter, string stageLabel, string caption, StoryMood mood,
            StoryLine[] lines,
            string endingCaption, StoryLine[] endingLines,
            string defeatCaption, StoryLine[] defeatLines)
        {
            list.Add(Beat(key + "_prologue", chapter, stageLabel, caption, mood, 2.6f, lines));

            list.Add(Beat(key + "_ending",
                chapter.Split('·')[0].Trim() + " · 尾声",
                stageLabel, endingCaption, StoryMood.Dawn, 2.4f, endingLines));

            list.Add(Beat(key + "_defeat",
                chapter.Split('·')[0].Trim() + " · 落幕",
                stageLabel, defeatCaption, StoryMood.Dusk, 1.8f, defeatLines));
        }

        private static StoryBeat Beat(string id, string chapter, string stageLabel,
            string caption, StoryMood mood, float hold, StoryLine[] lines)
        {
            return new StoryBeat
            {
                id = id,
                chapter = chapter,
                stageLabel = stageLabel,
                cgCaption = caption,
                mood = mood,
                cgHoldSeconds = hold,
                lines = new List<StoryLine>(lines ?? new StoryLine[0]),
            };
        }
    }
}
