using System.Collections.Generic;
using UnityEngine;

// ============================================================
// StoryScript — 冒险模式的剧情脚本（纯数据 + 纯文本）
// 职责：
//   1. 定义"章节 / 演出 / 对话行"三级结构（StoryBeat / StoryLine）
//   2. 内置冒险模式（经典闯关分支路线）的默认剧情文本
//   3. 提供"关卡节点 → 剧情段落"的 id 解析
// 架构位置：Competition 层（纯数据，不依赖 UI / 场景）
//
// 【重点·为什么文本写在代码里、美术放在 ScriptableObject 里】
//   文本是"一定得有"的东西：缺了故事就断了，不该依赖某个资产是否被生成；
//   CG / 头像属于美术资源，允许为空 —— 为空时 StoryPanel 会程序化生成一张
//   风格化的远景图顶上，保证演出不缺画面。
//   所以：StoryScript 负责文字（本文件），StoryCatalog 负责可选美术覆盖。
//
// 【重点·剧情播放时机】见 StoryDirector：
//   冒险模式开场（序章）→ 路线图；每选一个节点开打前 → 该节点的段落；
//   Boss 前 → 终章 CG；通关 → 尾声。
// ============================================================
namespace SuperSmashLike.Competition
{
    // 演出基调：决定程序化 CG 的配色（晨光 / 黄昏 / 夜晚 / 灼日）
    public enum StoryMood
    {
        Dawn = 0,
        Dusk = 1,
        Night = 2,
        Inferno = 3,
    }

    // 一行对话
    [System.Serializable]
    public class StoryLine
    {
        [Tooltip("说话人；留空 = 旁白（不显示名牌与头像）")]
        public string speaker = "";

        [Tooltip("头像键（对应 StoryCatalog.speakers）；留空则按说话人自动匹配")]
        public string portraitKey = "";

        [TextArea(2, 4)]
        public string text = "";

        [Tooltip("头像画在对话框右侧（默认左侧）")]
        public bool rightSide;

        [Tooltip("这一行是「玩家操作的角色」在说话：\n" +
                 "· 显示名与头像在运行时按当前选人结果解析（剧本里不写死角色名）\n" +
                 "· 头像固定画在对话框右侧，与 NPC 的左侧形成左右对话的视觉关系")]
        public bool isPlayer;

        public StoryLine() { }

        public StoryLine(string speaker, string text, string portraitKey = "", bool rightSide = false)
        {
            this.speaker = speaker;
            this.text = text;
            this.portraitKey = portraitKey;
            this.rightSide = rightSide;
        }

        /// <summary>
        /// 造一行"玩家自己说的话"。
        /// 【为什么剧本里不写角色名】冒险模式是"先选人、再进章节"，
        ///   同一段剧本要能被六个角色共用 —— 名字写死成「骑士」时，
        ///   玩家选法师就会看到骑士在替他说话。所以这里只标记"这是玩家"，
        ///   真实姓名与头像等到播放时按 GameSettings.GetSelection(0) 现查。
        /// </summary>
        public static StoryLine Player(string text)
            => new StoryLine { isPlayer = true, rightSide = true, text = text };
    }

    // 一段剧情（一次演出 + 若干对话）
    [System.Serializable]
    public class StoryBeat
    {
        [Tooltip("剧情 id，见 StoryScript.Id* 常量；关卡节点通过 BranchNode.storyKey 指向它")]
        public string id = "";

        [Tooltip("章节标题，如「序章 · 日蚀之约」")]
        public string chapter = "";

        [Tooltip("副标题 / 地点，如「诸界竞技场 · 报名处」")]
        public string stageLabel = "";

        [Tooltip("CG 阶段下方的一行旁白")]
        public string cgCaption = "";

        public StoryMood mood = StoryMood.Dawn;

        [Tooltip("CG 停留秒数（可被 J 提前结束）")]
        public float cgHoldSeconds = 1.2f;

        public List<StoryLine> lines = new();

        public bool HasLines => lines != null && lines.Count > 0;
    }

    public static class StoryScript
    {
        // 【重点】剧情 id 常量：改名字只改这里，别散落在业务代码里写字面量
        public const string IdPrologue = "arcade_prologue";
        public const string IdBoss = "arcade_boss";
        public const string IdEnding = "arcade_ending";
        public const string IdDefeat = "arcade_defeat";

        /// <summary>旁白的说话人写法（剧本里用「旁白」比空串更易读，渲染时按旁白处理）。</summary>
        public const string NarrationSpeaker = "旁白";

        /// <summary>
        /// 这一行是不是旁白。
        /// 【为什么要有这个判定】剧本里旁白故意写成「旁白」而不是空串 ——
        ///   打开剧本文件一眼就能看出哪几行不是角色在说话。
        ///   但渲染时必须把它当旁白：不显示名牌、不显示头像框、正文整宽居中。
        ///   早期版本只判空串，结果旁白也挂上了「旁白」名牌和一个巨大的「旁」字占位。
        /// </summary>
        public static bool IsNarration(string speaker)
            => string.IsNullOrEmpty(speaker) || speaker == NarrationSpeaker;

        private static List<StoryBeat> _cache;

        // 【做什么】冒险模式默认剧情（缓存一份，运行时只读）
        public static List<StoryBeat> All => _cache ??= BuildDefault();

        public static StoryBeat Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var b in All)
                if (b != null && b.id == id) return b;
            return null;
        }

        // 【做什么】关卡节点 → 剧情 id
        // 【规则】优先用节点自带的 storyKey（BranchMap 里写好），
        //   没写就按层号兜底（arcade_row0/1/...），两者都没有返回空。
        public static string BeatIdForNode(BranchNode node)
        {
            if (node == null) return "";
            if (!string.IsNullOrEmpty(node.storyKey)) return node.storyKey;
            if (!string.IsNullOrEmpty(node.label))
                return "arcade_row" + node.row;
            return "";
        }

        // 【做什么】关卡打完之后（进结算页之后、点「继续赛事」时）要播的剧情 id
        // 【规则】① 先用节点上显式挂的 winStoryKey / loseStoryKey；
        //         ② 没挂则按约定推导 <storyKey>_win / <storyKey>_lose。
        //   【为什么留约定兜底】以后新增关卡只写 storyKey，胜/负两段按命名补上就能生效，
        //   不必每加一层都去改 BranchMap 的字段（少一处漏配的机会）。
        public static string PostBeatId(BranchNode node, bool won)
        {
            if (node == null) return "";

            string explicitId = won ? node.winStoryKey : node.loseStoryKey;
            if (!string.IsNullOrEmpty(explicitId)) return explicitId;

            if (!string.IsNullOrEmpty(node.storyKey))
                return node.storyKey + (won ? "_win" : "_lose");

            return "";
        }

        /// <summary>
        /// 追加一段"中途关卡"的入场剧情（M21 扩建的第五~八层用）。
        /// 【为什么做成一个方法】这 10 段的骨架完全一样（2 句台词 + 标题 + 基调），
        ///   手抄 10 遍容易漏字段（比如漏 mood 就会默认成 Dawn）。用参数化写法更稳。
        /// </summary>
        private static void AddMidArcade(List<StoryBeat> list, string id, string chapter,
            string stageLabel, StoryMood mood, string caption,
            string speaker1, string line1, string speaker2 = null, string line2 = null,
            string portrait2 = "")
        {
            var lines = new List<StoryLine> { new(speaker1, line1) };
            if (!string.IsNullOrEmpty(line2)) lines.Add(new StoryLine(speaker2, line2, portrait2));

            list.Add(new StoryBeat
            {
                id = id,
                chapter = chapter,
                stageLabel = stageLabel,
                cgCaption = caption,
                mood = mood,
                cgHoldSeconds = 1.1f,
                lines = lines,
            });
        }

        /// <summary>
        /// 【紧张度】战报段的 CG 基调配色。
        /// </summary>
        /// <param name="list">目标剧本列表</param>
        /// <param name="nodeStoryKey">主线的推进剧情 id（arcade_r1a 等），战报 id = key_win / key_lose</param>
        private static void AddPostBattle(List<StoryBeat> list, string nodeStoryKey,
            string winTitle, StoryMood winMood, string winCaption, StoryLine[] winLines,
            string loseTitle, StoryMood loseMood, string loseCaption, StoryLine[] loseLines)
        {
            // 【停留时长】1.6 秒：短到不拖节奏，又足够让 CG 淡入(0.45s)走完并被看清。
            //   【踩过的坑】最早写 0.9 秒，淡入还没结束就自动进对话了 ——
            //   玩家（和验证截图）看到的都是一片黑，等于这段 CG 白做。
            list.Add(new StoryBeat
            {
                id = nodeStoryKey + "_win",
                chapter = winTitle,
                stageLabel = "诸界竞技场 · 战报",
                cgCaption = winCaption,
                mood = winMood,
                cgHoldSeconds = 1.6f,
                lines = new List<StoryLine>(winLines ?? new StoryLine[0]),
            });

            list.Add(new StoryBeat
            {
                id = nodeStoryKey + "_lose",
                chapter = loseTitle,
                stageLabel = "诸界竞技场 · 战报",
                cgCaption = loseCaption,
                mood = loseMood,
                cgHoldSeconds = 1.6f,
                lines = new List<StoryLine>(loseLines ?? new StoryLine[0]),
            });
        }

        /// <summary>
        /// 默认剧本。结构：序章 → 每层分支各一段 → 每关战报（胜/负）→ 终章（Boss）→ 尾声。
        /// 【写法约定】每行不超过约 40 个汉字，对话框一行放得下（超出会自动换行，但不要写成长段落）。
        /// </summary>
        public static List<StoryBeat> BuildDefault()
        {
            var list = new List<StoryBeat>();

            // 【M22·角色专属】先把六个角色的序章/尾声/落败灌进总表。
            //   这些段的 id 形如 knight_prologue / archer_ending / mage_defeat，
            //   由 ArcadeCharacterCatalog 的档案（prologueId / endingId / defeatId）指向。
            //   【注意·顺序】必须在下面的通用段落之后也要能查到 —— Find 是线性遍历，
            //   顺序不影响查询；这里放最前只是为了让"角色内容"在文件里靠前，便于维护。
            ArcadeHeroStories.AppendAll(list);

            list.Add(new StoryBeat
            {
                id = IdPrologue,
                chapter = "序章 · 日蚀之约",
                stageLabel = "诸界竞技场 · 报名处",
                cgCaption = "百年一届的试炼，在这一天重新开门。",
                mood = StoryMood.Dawn,
                cgHoldSeconds = 2.6f,
                lines = new List<StoryLine>
                {
                    new("旁白",
                        "诸界竞技场每百年开启一次。赢家拿走日冕的光，输家留下自己的名字。"),
                    new("仲裁官 奥尔登",
                        "注册簿上还有一个空位。填上去，就不能反悔了。", "paladin"),
                    new("铁匠 格罗姆",
                        "武器我给你磨过了。走到顶层，别回头。", "barbarian"),
                    new("旁白",
                        "日冕熄灭前的最后一场试炼，开始了。"),
                },
            });

            // ---------------- 第一层 ----------------
            list.Add(new StoryBeat
            {
                id = "arcade_r1a",
                chapter = "第一层 · 补给点",
                stageLabel = "看台下的旧火盆",
                cgCaption = "火盆还没熄，空气里都是铁锈味。",
                mood = StoryMood.Dawn,
                cgHoldSeconds = 1.1f,
                lines = new List<StoryLine>
                {
                    new("铁匠 格罗姆",
                        "先烤烤手。上面那些人不讲道理。", "barbarian"),
                    new("铁匠 格罗姆",
                        "但你的剑讲。", "barbarian"),
                },
            });

            list.Add(new StoryBeat
            {
                id = "arcade_r1b",
                chapter = "第一层 · 精英战",
                stageLabel = "封死的铁门",
                cgCaption = "铁门在身后落下，没有退路。",
                mood = StoryMood.Dusk,
                cgHoldSeconds = 1.1f,
                lines = new List<StoryLine>
                {
                    new("仲裁官 奥尔登",
                        "精英战不设退路。赢，或者被记住。", "paladin"),
                    new("旁白",
                        "看台上有人吹了声口哨。"),
                },
            });

            // ---------------- 第二层 ----------------
            list.Add(new StoryBeat
            {
                id = "arcade_r2a",
                chapter = "第二层 · 标准战",
                stageLabel = "悬空的石台",
                cgCaption = "第二层的风里，开始有了呼声。",
                mood = StoryMood.Dawn,
                cgHoldSeconds = 1.1f,
                lines = new List<StoryLine>
                {
                    new("旁白",
                        "看台上有人在喊你的名字 —— 尽管你还没有名字。"),
                    new("仲裁官 奥尔登",
                        "别听观众的。听脚步。", "paladin"),
                },
            });

            list.Add(new StoryBeat
            {
                id = "arcade_r2b",
                chapter = "第二层 · 低重力战",
                stageLabel = "失重的空腔",
                cgCaption = "碎石在头顶缓慢地转。",
                mood = StoryMood.Night,
                cgHoldSeconds = 1.1f,
                lines = new List<StoryLine>
                {
                    new("铁匠 格罗姆",
                        "重力被抽走了七成。", "barbarian"),
                    new("铁匠 格罗姆",
                        "落地的时机，就是你的命。", "barbarian"),
                },
            });

            // ---------------- 第三层 ----------------
            list.Add(new StoryBeat
            {
                id = "arcade_r3a",
                chapter = "第三层 · 休息点",
                stageLabel = "刻满名字的墙",
                cgCaption = "墙上刻满了名字，很多已经磨平。",
                mood = StoryMood.Dusk,
                cgHoldSeconds = 1.1f,
                lines = new List<StoryLine>
                {
                    new("旁白",
                        "你在休息点的墙上，看见历届挑战者刻下的名字。"),
                    new("仲裁官 奥尔登",
                        "他们都没能到顶层。", "paladin"),
                    new("仲裁官 奥尔登",
                        "所以，别在这里睡着。", "paladin"),
                },
            });

            list.Add(new StoryBeat
            {
                id = "arcade_r3b",
                chapter = "第三层 · 巨型战",
                stageLabel = "会走路的石墙",
                cgCaption = "通道尽头传来石墙移动的声音。",
                mood = StoryMood.Inferno,
                cgHoldSeconds = 1.1f,
                lines = new List<StoryLine>
                {
                    new("旁白",
                        "通道尽头传来石墙移动的声音，一下，又一下。"),
                    new("铁匠 格罗姆",
                        "那不是人。是竞技场自己在走路。", "barbarian"),
                },
            });

            // ---------------- 第四~八层（M21 扩建：把一条路从 4 场拉到 9 场）----------------
            AddMidArcade(list, "arcade_r4a", "第四层 · 疾风战", "追着风跑的人",
                StoryMood.Dusk, "风声盖过了看台的声音。",
                "旁白", "对手的脚几乎不落地。你听见的每一步都比自己的快半拍。",
                "铁匠 格罗姆", "打快的，别追。让他来追你。", "barbarian");

            AddMidArcade(list, "arcade_r4b", "第四层 · 守护战", "举盾不动的门",
                StoryMood.Dawn, "那面盾比人还高。",
                "旁白", "对手把盾立在台面上，像一扇不肯开的门。",
                "仲裁官 奥尔登", "盾后面是活人。绕过去就行。", "paladin");

            AddMidArcade(list, "arcade_r5a", "第五层 · 限时战", "漏斗里的沙",
                StoryMood.Inferno, "沙漏被翻过来的时候，看台安静了。",
                "旁白", "看台上方升起一只巨大的沙漏。",
                "仲裁官 奥尔登", "这一场有时间。时间到了，两个人都算输。", "paladin");

            AddMidArcade(list, "arcade_r5b", "第五层 · 宝箱战", "台中央的旧箱子",
                StoryMood.Dawn, "箱子上的锁早就锈死了。",
                "旁白", "台子中央摆着一只旧木箱，锁已经锈成一块铁疙瘩。",
                "铁匠 格罗姆", "赢了它，箱子归你。里面是什么，我也不知道。", "barbarian");

            AddMidArcade(list, "arcade_r6a", "第六层 · 试炼场", "没有观众的走道",
                StoryMood.Night, "这里的看台是空的。",
                "旁白", "走到第六层，看台忽然空了。没有呼声，只有自己的脚步。",
                "旁白", "你第一次听见自己呼吸的声音。");

            AddMidArcade(list, "arcade_r6b", "第六层 · 暗影战", "影子比人先到",
                StoryMood.Night, "你的影子先动了。",
                "旁白", "对手还没出现，你的影子先动了。",
                "仲裁官 奥尔登", "暗影战不公布对手是谁。看影子就够了。", "paladin");

            AddMidArcade(list, "arcade_r7a", "第七层 · 熔炉战", "底下是烧红的铁",
                StoryMood.Inferno, "热浪把空气扭成一片晃。",
                "旁白", "台面底下传来烧红的铁在冷却时的那种响声。",
                "铁匠 格罗姆", "掉下去不是出界，是烫死。站稳。", "barbarian");

            AddMidArcade(list, "arcade_r7b", "第七层 · 冰原战", "结霜的台面",
                StoryMood.Night, "呼出的气在面前结成了白雾。",
                "旁白", "台面结了一层薄霜。每一步都要先试一下。",
                "铁匠 格罗姆", "重心压低，别信脚下的摩擦力。", "barbarian");

            AddMidArcade(list, "arcade_r8a", "第八层 · 强者之路", "最后一道门",
                StoryMood.Inferno, "门后传来震动的掌声。",
                "旁白", "这是最后一层分支。门后的掌声，比之前任何一层都响。",
                "仲裁官 奥尔登", "过了这道门，上面就没有退路了。", "paladin");

            AddMidArcade(list, "arcade_r8b", "第八层 · 背水一战", "退路被拆掉了",
                StoryMood.Night, "身后的台阶一级一级沉下去。",
                "旁白", "身后的台阶正在一级一级沉进台面里。",
                "铁匠 格罗姆", "背水一战的意思不是勇敢，是没得选。", "barbarian");

            // ---------------- 终章 ----------------
            list.Add(new StoryBeat
            {
                id = IdBoss,
                chapter = "终章 · 蚀日",
                stageLabel = "顶层 · 冠军之战",
                cgCaption = "顶层的天空，缺了一块。",
                mood = StoryMood.Inferno,
                cgHoldSeconds = 2.8f,
                lines = new List<StoryLine>
                {
                    new("旁白",
                        "顶层的天空缺了一块。日冕被钉在正中，像一只被挖掉的眼睛。"),
                    new("蚀日者",
                        "又一个来借光的蝼蚁。"),
                    new("蚀日者",
                        "日冕在我手里，光就是我的。"),
                    new("旁白",
                        "你把武器举过头顶。这一次，不是为了掌声。"),
                },
            });

            // ---------------- 战后战报（M21）----------------
            // 【设计】每关打完、看完结算页点「继续赛事」时播一段，胜/负各一份。
            //   【为什么放在结算之后而不是之前】结算页本身就是"结果"，玩家先看清分数与评级，
            //   再让剧情承接情绪 —— 先剧情再结算会变成"打完先听人说话，然后才知道自己多少分"。
            //   【美术】这些段落一律不配 CG（cg 缺省用基调程序化图），主要靠文字收束情绪，
            //   与"推进前的大演出"形成节奏对比：大关前给画面，小关后给文字。
            AddPostBattle(list, "arcade_r1a",
                winTitle: "战报 · 看台下的火盆",
                winMood: StoryMood.Dawn,
                winCaption: "火盆又被添了一把柴。",
                winLines: new[]
                {
                    new StoryLine("旁白", "看台上开始有人喊你的名字了 —— 虽然还喊得不整齐。"),
                    new StoryLine("铁匠 格罗姆", "第一场而已，别飘。", "barbarian"),
                },
                loseTitle: "战报 · 火盆熄了",
                loseMood: StoryMood.Dusk,
                loseCaption: "火盆里的炭，暗下去一半。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "你从台边爬回来，手里的武器还在抖。"),
                    new StoryLine("铁匠 格罗姆", "命还在，就还有下一场。", "barbarian"),
                });

            AddPostBattle(list, "arcade_r1b",
                winTitle: "战报 · 铁门之后",
                winMood: StoryMood.Dusk,
                winCaption: "铁门那头，传来零星的掌声。",
                winLines: new[]
                {
                    new StoryLine("旁白", "精英战的铁门缓缓升起，看台上难得安静了一瞬。"),
                    new StoryLine("仲裁官 奥尔登", "记住这一下。后面的人会比他们更狠。", "paladin"),
                },
                loseTitle: "战报 · 倒在铁门前",
                loseMood: StoryMood.Night,
                loseCaption: "铁门没有开。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "铁门始终没开。你是从侧门被抬出去的。"),
                    new StoryLine("仲裁官 奥尔登", "精英战不设退路 —— 这句话不是吓唬人的。", "paladin"),
                });

            AddPostBattle(list, "arcade_r2a",
                winTitle: "战报 · 悬空石台",
                winMood: StoryMood.Dawn,
                winCaption: "风把旗子吹得笔直。",
                winLines: new[]
                {
                    new StoryLine("旁白", "你已经站到了第二层的高度，风开始变大。"),
                    new StoryLine("仲裁官 奥尔登", "往下看一眼。记住这个高度。", "paladin"),
                },
                loseTitle: "战报 · 从石台落下",
                loseMood: StoryMood.Dusk,
                loseCaption: "碎石还在头顶慢慢地转。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "落地的瞬间，你听见看台上有人叹气。"),
                    new StoryLine("旁白", "也有人在笑。"),
                });

            AddPostBattle(list, "arcade_r2b",
                winTitle: "战报 · 失重之后",
                winMood: StoryMood.Night,
                winCaption: "碎石终于落回了地面。",
                winLines: new[]
                {
                    new StoryLine("旁白", "重力回来了。你落地的声音很实，说明还站得住。"),
                    new StoryLine("铁匠 格罗姆", "抽走七成重力还能打，有点东西。", "barbarian"),
                },
                loseTitle: "战报 · 悬在半空",
                loseMood: StoryMood.Night,
                loseCaption: "你分不清是下落，还是漂着。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "在失重里，连失败都来得慢一些。"),
                    new StoryLine("铁匠 格罗姆", "落地那一刻没抓准。就这一下。", "barbarian"),
                });

            AddPostBattle(list, "arcade_r3a",
                winTitle: "战报 · 刻名之墙",
                winMood: StoryMood.Dusk,
                winCaption: "墙上的名字，又多活了一天。",
                winLines: new[]
                {
                    new StoryLine("旁白", "你在墙上摸到一处还没磨平的刻痕，是刚才那位的名字。"),
                    new StoryLine("仲裁官 奥尔登", "别刻。你没到刻名字的时候。", "paladin"),
                },
                loseTitle: "战报 · 名字提前留下",
                loseMood: StoryMood.Night,
                loseCaption: "有人在墙上补了一刀。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "有人在你名字的位置上，先刻了一笔。"),
                    new StoryLine("仲裁官 奥尔登", "还没完。这笔记账，不算数。", "paladin"),
                });

            AddPostBattle(list, "arcade_r3b",
                winTitle: "战报 · 石墙倒下",
                winMood: StoryMood.Inferno,
                winCaption: "通道安静了。",
                winLines: new[]
                {
                    new StoryLine("旁白", "石墙裂开的声音持续了很久，然后突然停了。"),
                    new StoryLine("铁匠 格罗姆", "那就是竞技场自己在走路。你把它打停了。", "barbarian"),
                },
                loseTitle: "战报 · 被石墙碾过",
                loseMood: StoryMood.Inferno,
                loseCaption: "通道尽头，石墙还在往前挪。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "石墙没有停。它甚至没有为你放慢一点。"),
                    new StoryLine("铁匠 格罗姆", "巨型的对手，硬碰是下策。", "barbarian"),
                });

            AddPostBattle(list, "arcade_boss",
                winTitle: "战报 · 日冕归来",
                winMood: StoryMood.Inferno,
                winCaption: "被钉住的天空，松动了一角。",
                winLines: new[]
                {
                    new StoryLine("蚀日者", "……光，本来就该有人看着。"),
                    new StoryLine("旁白", "蚀日者跪下去的时候，日冕从天空正中脱落。"),
                },
                loseTitle: "战报 · 蚀日之下",
                loseMood: StoryMood.Night,
                loseCaption: "顶层的光，彻底灭了。",
                loseLines: new[]
                {
                    new StoryLine("蚀日者", "蝼蚁就是蝼蚁。"),
                    new StoryLine("旁白", "你还有最后一次机会。看台没有散。"),
                });

            AddPostBattle(list, "arcade_r4a",
                winTitle: "战报 · 追上风",
                winMood: StoryMood.Dusk, winCaption: "风声停了。",
                winLines: new[]
                {
                    new StoryLine("旁白", "你终于踩住了那个快了半拍的节奏。"),
                    new StoryLine("铁匠 格罗姆", "记住这个感觉。后面还有更快的。", "barbarian"),
                },
                loseTitle: "战报 · 被风甩开",
                loseMood: StoryMood.Night, loseCaption: "风还在跑。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "你还站在原地的时候，对手已经绕完了一圈。"),
                    new StoryLine("铁匠 格罗姆", "追是追不上的。得学会等。", "barbarian"),
                });

            AddPostBattle(list, "arcade_r4b",
                winTitle: "战报 · 盾倒了",
                winMood: StoryMood.Dawn, winCaption: "那扇门终于开了。",
                winLines: new[]
                {
                    new StoryLine("旁白", "你把那面盾从台边推了下去，声音很闷。"),
                    new StoryLine("仲裁官 奥尔登", "盾不是墙。墙不会累。", "paladin"),
                },
                loseTitle: "战报 · 撞在盾上",
                loseMood: StoryMood.Dusk, loseCaption: "盾后面的人连一步都没退。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "你撞上去的每一下，都被稳稳地吃掉。"),
                    new StoryLine("仲裁官 奥尔登", "绕。这句话我说过一次了。", "paladin"),
                });

            AddPostBattle(list, "arcade_r5a",
                winTitle: "战报 · 抢在沙漏之前",
                winMood: StoryMood.Inferno, winCaption: "最后一粒沙停住了。",
                winLines: new[]
                {
                    new StoryLine("旁白", "沙漏落下最后一把沙的时候，台面上只剩下你。"),
                    new StoryLine("仲裁官 奥尔登", "时间是你的朋友，也是他的。", "paladin"),
                },
                loseTitle: "战报 · 被时间判负",
                loseMood: StoryMood.Dusk, loseCaption: "沙漏见底了。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "终场时你和对手都还站着，但计时器不认这个。"),
                    new StoryLine("仲裁官 奥尔登", "限时战里，拖就是输。", "paladin"),
                });

            AddPostBattle(list, "arcade_r5b",
                winTitle: "战报 · 箱子开了",
                winMood: StoryMood.Dawn, winCaption: "锈锁碎了一地。",
                winLines: new[]
                {
                    new StoryLine("旁白", "箱子里没有金子，只有一张写着字的纸。"),
                    new StoryLine("铁匠 格罗姆", "上面写什么？……算了，别念。", "barbarian"),
                },
                loseTitle: "战报 · 箱子留在原地",
                loseMood: StoryMood.Dusk, loseCaption: "锁还是那副锈锁。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "你被抬下去的时候，箱子还摆在台中央。"),
                    new StoryLine("铁匠 格罗姆", "东西不会跑。人先得活着。", "barbarian"),
                });

            AddPostBattle(list, "arcade_r6a",
                winTitle: "战报 · 空看台的掌声",
                winMood: StoryMood.Night, winCaption: "空荡的看台，忽然响了一下。",
                winLines: new[]
                {
                    new StoryLine("旁白", "空荡的看台上，不知从哪里响了一声拍手。"),
                    new StoryLine("旁白", "只有一声。但确实是给你的。"),
                },
                loseTitle: "战报 · 没有人看见",
                loseMood: StoryMood.Night, loseCaption: "你倒下的时候，没有人鼓掌。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "这一层输掉，连名字都不会被记住 —— 因为没人看见。"),
                    new StoryLine("旁白", "只有你自己知道刚才发生了什么。"),
                });

            AddPostBattle(list, "arcade_r6b",
                winTitle: "战报 · 影子停住了",
                winMood: StoryMood.Night, winCaption: "影子终于和你对齐了。",
                winLines: new[]
                {
                    new StoryLine("旁白", "暗影散开时，你的影子重新落回脚边。"),
                    new StoryLine("仲裁官 奥尔登", "暗影战赢的从来不是力气。", "paladin"),
                },
                loseTitle: "战报 · 影子先倒下",
                loseMood: StoryMood.Night, loseCaption: "影子比你早一步倒下。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "你还没明白发生了什么，影子已经不在了。"),
                    new StoryLine("仲裁官 奥尔登", "看清影子，比看清人重要。", "paladin"),
                });

            AddPostBattle(list, "arcade_r7a",
                winTitle: "战报 · 熔炉冷却",
                winMood: StoryMood.Inferno, winCaption: "热浪退下去了。",
                winLines: new[]
                {
                    new StoryLine("旁白", "台面底下的响声慢慢低下去，像有人在里头关了火。"),
                    new StoryLine("铁匠 格罗姆", "站得稳，比打得狠值钱。", "barbarian"),
                },
                loseTitle: "战报 · 被烫退",
                loseMood: StoryMood.Inferno, loseCaption: "台面还是烫的。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "你是被烫得退到台边，才被打下去的。"),
                    new StoryLine("铁匠 格罗姆", "我说了站稳。", "barbarian"),
                });

            AddPostBattle(list, "arcade_r7b",
                winTitle: "战报 · 霜化了",
                winMood: StoryMood.Dawn, winCaption: "台面上多了一串脚印。",
                winLines: new[]
                {
                    new StoryLine("旁白", "霜化了，台面上留下你和对手交错的脚印。"),
                    new StoryLine("铁匠 格罗姆", "冰上打架，先学会摔。", "barbarian"),
                },
                loseTitle: "战报 · 滑出台面",
                loseMood: StoryMood.Night, loseCaption: "霜面上一道长长的划痕。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "你不是被打下去的，是滑下去的。"),
                    new StoryLine("铁匠 格罗姆", "冰面不认力气，只认重心。", "barbarian"),
                });

            AddPostBattle(list, "arcade_r8a",
                winTitle: "战报 · 门开了一条缝",
                winMood: StoryMood.Inferno, winCaption: "门后的掌声更响了。",
                winLines: new[]
                {
                    new StoryLine("旁白", "门开了一条缝。里面传出的掌声，是给上一个人的。"),
                    new StoryLine("仲裁官 奥尔登", "进去以后，就没有别的路了。", "paladin"),
                },
                loseTitle: "战报 · 门没有开",
                loseMood: StoryMood.Night, loseCaption: "门始终是关的。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "你倒在门槛前，门没有开。"),
                    new StoryLine("仲裁官 奥尔登", "差一步也是差。", "paladin"),
                });

            AddPostBattle(list, "arcade_r8b",
                winTitle: "战报 · 背水之上",
                winMood: StoryMood.Inferno, winCaption: "身后已经没有台阶了。",
                winLines: new[]
                {
                    new StoryLine("旁白", "你回头看了一眼 —— 那里现在是一片平地。"),
                    new StoryLine("铁匠 格罗姆", "没得选的时候，人反而打得最好。", "barbarian"),
                },
                loseTitle: "战报 · 无路可退",
                loseMood: StoryMood.Night, loseCaption: "台阶早就沉下去了。",
                loseLines: new[]
                {
                    new StoryLine("旁白", "想退的时候才发现，退路已经被拆干净了。"),
                    new StoryLine("铁匠 格罗姆", "背水一战，输也是站着输的。", "barbarian"),
                });

            // ---------------- 尾声 ----------------
            list.Add(new StoryBeat
            {
                id = IdEnding,
                chapter = "尾声 · 破晓",
                stageLabel = "诸界竞技场 · 顶层",
                cgCaption = "日冕重新亮起时，看台上很久没有声音。",
                mood = StoryMood.Dawn,
                cgHoldSeconds = 2.4f,
                lines = new List<StoryLine>
                {
                    new("旁白",
                        "日冕重新亮起时，看台上没有欢呼 —— 只有很长的安静。"),
                    new("仲裁官 奥尔登",
                        "注册簿上，你的名字后面该写什么？", "paladin"),
                    new("铁匠 格罗姆",
                        "写「回来了」。", "barbarian"),
                    new("旁白",
                        "诸界竞技场，第一百零七届试炼，到此为止。"),
                },
            });

            // ---------------- 落败 ----------------
            list.Add(new StoryBeat
            {
                id = IdDefeat,
                chapter = "落幕 · 名字留在这里",
                stageLabel = "诸界竞技场 · 出口",
                cgCaption = "看台的呼声停了，铁门重新打开。",
                mood = StoryMood.Dusk,
                cgHoldSeconds = 1.8f,
                lines = new List<StoryLine>
                {
                    new("旁白",
                        "铁门重新打开了。看台上的人已经开始散去。"),
                    new("仲裁官 奥尔登",
                        "你的名字，会刻在墙上。", "paladin"),
                    new("仲裁官 奥尔登",
                        "下次再来，不用重新报名。", "paladin"),
                    new("铁匠 格罗姆",
                        "剑我先留着。", "barbarian"),
                },
            });

            return list;
        }
    }
}
