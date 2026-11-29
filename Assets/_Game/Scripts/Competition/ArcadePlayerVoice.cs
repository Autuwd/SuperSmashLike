using System.Collections.Generic;
using SuperSmashLike.Core;

// ============================================================
// ArcadePlayerVoice — 玩家角色的台词层（冒险模式）
// 职责：
//   1. 按角色定位（HeroArchetype）提供三组玩家台词：战前 / 战胜后 / 战败后
//   2. 在剧情"播放时"把台词织进某一 Beat 的副本里（不改动剧本缓存）
//   3. 决定"这一句玩家台词什么时候说"（插在第几句之后）
// 架构位置：Competition 层（纯文本 + 纯函数，由 StoryDirector 调用）
//
// 【重点·为什么要单独一层，而不是直接写进 StoryScript】
//   StoryScript.All 是**静态缓存**，一局游戏只构建一次。
//   如果把"骑士的台词"在构建时织进去，玩家退出后换成法师重进，
//   读到的还是骑士那套 —— 因为缓存没重建。
//   所以织入必须发生在**播放时**：每次播放都按当前选人结果现取一份副本。
//
// 【重点·为什么玩家台词要分角色写】
//   主人 2026-11-28 的原话是"玩家角色一句自己的话都没有，代入感弱"。
//   只加一句"……"或"来吧"能凑数，但那不叫代入感。
//   骑士讲誓约、射手讲距离、法师讲代价、蛮族讲部落、刺客讲名字、圣殿讲审判 ——
//   同一个意思（"我准备好了"）六个人必须说成六句不同的话。
//
// 【写作约束】
//   · 玩家台词控制在 16 个汉字内（短句才像"开口"，长句像旁白）
//   · 不写具体人名/地名，保证任何关卡都能用
//   · 不用感叹号收尾超过一次 —— 感叹号堆多了反而没有情绪
// ============================================================
namespace SuperSmashLike.Competition
{
    /// <summary>玩家台词的三种说话时机。</summary>
    public enum PlayerVoiceKind
    {
        PreBattle = 0,   // 开打前（节点入场演出 / 序章 / 终章）
        AfterWin = 1,    // 战胜后（战报 / 尾声）
        AfterLose = 2,   // 战败后（战报 / 落幕）
    }

    public static class ArcadePlayerVoice
    {
        // ------------------------------------------------------------------
        // 对外入口
        // ------------------------------------------------------------------

        /// <summary>
        /// 把玩家台词织进这段剧情，返回**一份新的副本**（原 Beat 不动）。
        /// 【参数】minLines = 织完之后至少要有几句（不足则补，够了就原样返回副本）
        /// </summary>
        public static StoryBeat Weave(StoryBeat beat, HeroArchetype archetype, int minLines = 4)
        {
            if (beat == null) return null;

            var copy = Clone(beat);
            var lines = copy.lines;

            var kind = KindOf(beat.id);
            int seed = StableHash(beat.id);

            // 【M23·文本量】主人反馈"每段多为 1~3 句，偏少"。
            //   只在末尾堆玩家台词会让每段变成"NPC 说一句、玩家自己念三句"，
            //   所以先补 NPC 的展开句（接住原文已有的说话人），再补玩家台词。
            //   目标 4~6 句：NPC 补到 3 句左右，剩下交给玩家。
            int npcTarget = UnityEngine.Mathf.Min(3, UnityEngine.Mathf.Max(0, minLines - 1));
            int npcCount = 0;
            foreach (var l in lines) if (l != null && !l.isPlayer && !StoryScript.IsNarration(l.speaker)) npcCount++;

            if (npcCount < npcTarget)
            {
                // 【接话人】优先用原文里出现过的角色（语气一致），没有就退回通用长者
                string npcSpeaker = PickNpcSpeaker(lines);
                int add = npcTarget - npcCount;
                for (int i = 0; i < add; i++)
                    lines.Add(new StoryLine(npcSpeaker, PickExpansion(seed + i * 6151), NpcPortraitKey(npcSpeaker)));
            }

            // 剩下的缺口用玩家台词填（保证每段至少有玩家的声音）
            int need = minLines - lines.Count;
            if (need <= 0)
            {
                // 句子够了，但整段一句玩家台词都没有 → 至少补一句，这是 R2 的核心诉求
                bool hasPlayer = false;
                foreach (var l in lines) if (l != null && l.isPlayer) { hasPlayer = true; break; }
                if (!hasPlayer) lines.Add(StoryLine.Player(Pick(archetype, kind, seed)));
                return copy;
            }

            // 【插入位置】第 1 句之后先插一句（"接话"感），其余放末尾（"落到自己身上"收尾）。
            //   全塞在开头会变成"玩家自言自语一整段"；全塞末尾又像事后补白。
            int inserted = 0;
            {
                string first = Pick(archetype, kind, seed);
                int at = lines.Count >= 2 ? 1 : lines.Count;
                lines.Insert(at, StoryLine.Player(first));
                inserted++;
            }

            while (inserted < need)
            {
                string next = Pick(archetype, kind, seed + inserted * 7919);
                lines.Add(StoryLine.Player(next));
                inserted++;
            }

            return copy;
        }

        // ------------------------------------------------------------------
        // NPC 展开句（把 1~2 句的段落撑成 3 句左右，且不改人物语气）
        // ------------------------------------------------------------------

        /// <summary>挑原文里最常出现的"有名有姓的说话人"当接话人。</summary>
        private static string PickNpcSpeaker(List<StoryLine> lines)
        {
            string best = "旁白";
            foreach (var l in lines)
            {
                if (l == null || l.isPlayer) continue;
                if (StoryScript.IsNarration(l.speaker)) continue;
                // 只取第一个非旁白角色：一段里换人说话会打乱对话节奏
                best = l.speaker;
                break;
            }
            return best;
        }

        private static string NpcPortraitKey(string speaker)
        {
            if (string.IsNullOrEmpty(speaker)) return "";
            if (speaker.Contains("奥尔登")) return "paladin";
            if (speaker.Contains("格罗姆")) return "barbarian";
            return "";
        }

        // 【写法】这些句子必须"放哪都不违和" —— 它们会被插进任意关卡，
        //   所以不写具体地名、不写具体对手，只写竞技场通用处境。
        // 【容量要求】一局冒险会播 20 段左右、每段补 1~2 句扩展 → 一共要发出约 30 句。
        //   池子只有 12 句时，实测有 4 句重复 5 次（"别抬头找路"连听五遍），
        //   玩家会明显感觉"这人怎么老说同一句"。扩容到 36 句后重复降到偶发。
        private static readonly string[] ExpansionLines =
        {
            "看台上的人不关心你累不累，他们只看你还站不站着。",
            "再往上，风会变，台子会变，只有往上这件事不变。",
            "有些人走到这里就停下了。你现在还没停下。",
            "别抬头找路，脚下的这一块先站稳。",
            "这层的声音比下面小。安静不代表安全。",
            "每次开打前都会觉得不该来。每次也都还是上去了。",
            "他们记不住你的名字，但记得住你倒在哪一层。",
            "把呼吸压下来。慌的人先输。",
            "有人在上面等着看你输。也有人在上面忘了看。",
            "输赢是台面上的事。台阶是台面下的事 —— 先别倒。",
            "这一场结束之后，你还会站在这条路上。",
            "别指望公平。竞技场只承诺一件事：打完了才算数。",
            "石阶是凉的。走久了，脚会先麻，然后才轮到手。",
            "上面那层有人在收拾台面。说明他们刚打完。",
            "你听见的每一声掌声，都是给别人的。暂时是。",
            "站上去之前，先想清楚要带什么下来。",
            "这一层没有熟人。对你是好事。",
            "台边那道旧划痕，是上一场留下的人。",
            "打不动的时候，先退半步，别硬顶。",
            "有人在数你打了几场。那不重要，重要的是还剩几场。",
            "把武器握松一点。握太死，第二下就慢了。",
            "这里没人给你递水。自己记得喘。",
            "往上看，看不到顶。那是对的。",
            "他们说你走不到这里。你现在站在这。",
            "别回头看观众。他们已经决定了要看谁。",
            "每一层都一样窄。区别只在你到的时候还剩多少力气。",
            "风从下往上吹。这说明上面还有出口。",
            "把这一场当成最后一场打，通常就不会是最后一场。",
            "越想快点结束，越容易被拖住。",
            "赢了别站太久。台面会记住你站的位置。",
            "脚底下这块石头，前面有几十个人踩过。都没有留下名字。",
            "你现在听见的心跳，是你自己的。别听错。",
            "手上起茧之前，会先起泡。那很正常。",
            "他们抬走人的时候不敲钟。你可以留心一下。",
            "这一场之后还有下一场。先把这一场打完。",
            "抬头看一眼天。今天的光不太对，但还能打。",
        };

        // 【去重】一局内已经发过的扩展句（避免相邻几段说同一句）
        // 【为什么需要】只靠"按 id 散列"取下标并不可靠：不同段的散列撞到同一个下标很常见，
        //   实测 12 句池子时 4 句各被取了 5 次。这里加一层"本局已用"过滤。
        private static readonly HashSet<string> _usedExpansions = new HashSet<string>();

        private static string PickExpansion(int seed)
        {
            int start = (int)((uint)seed % (uint)ExpansionLines.Length);

            // 从散列位置往后找第一句本局没用过的；全用过了就允许重复（池子耗尽时的合理退化）
            for (int step = 0; step < ExpansionLines.Length; step++)
            {
                string cand = ExpansionLines[(start + step) % ExpansionLines.Length];
                if (!_usedExpansions.Contains(cand))
                {
                    _usedExpansions.Add(cand);
                    return cand;
                }
            }

            return ExpansionLines[start];
        }

        /// <summary>
        /// 按剧情 id 判断这段属于"战前 / 战胜后 / 战败后"。
        /// 【约定】战报 id 是 &lt;storyKey&gt;_win / _lose（见 StoryScript.PostBeatId）；
        ///   角色的尾声/落幕按档案 id 约定是 &lt;hero&gt;_ending / &lt;hero&gt;_defeat。
        /// </summary>
        public static PlayerVoiceKind KindOf(string beatId)
        {
            if (string.IsNullOrEmpty(beatId)) return PlayerVoiceKind.PreBattle;

            if (beatId.EndsWith("_win") || beatId.EndsWith("_ending")) return PlayerVoiceKind.AfterWin;
            if (beatId.EndsWith("_lose") || beatId.EndsWith("_defeat")) return PlayerVoiceKind.AfterLose;
            return PlayerVoiceKind.PreBattle;
        }

        /// <summary>取角色定位：先用赛事档案，取不到再从当前角色反推。</summary>
        public static HeroArchetype ResolveArchetype()
        {
            var cm = CompetitionManager.Instance;
            if (cm != null && cm.ArcadeProfile != null) return cm.ArcadeProfile.archetype;

            var fd = StoryCatalog.PlayerFighter();
            var p = ArcadeCharacterCatalog.Resolve(fd);
            return p != null ? p.archetype : HeroArchetype.Knight;
        }

        // ------------------------------------------------------------------
        // 台词池
        // ------------------------------------------------------------------
        // 【Seed 选取】同一个 beat 每次重开都取同一句（玩家会记得"那句是我说的"），
        //   不同 beat 尽量取不同的句子（靠 id 的稳定散列 + 步进偏移打散）。

        // 【去重】同一池子里本局已经说过的句子（避免相邻几段重复同一句）
        // 【为什么需要】只按 id 散列取下标并不够：不同段的散列撞到同一个下标很常见。
        //   实测 6 句池子时一句被说了 6 次；扩容到 42 句后仍会偶发撞车，故加这层过滤。
        //   key = 角色定位 + 说话时机，各池独立去重。
        private static readonly HashSet<string> _usedLines = new HashSet<string>();

        private static string Pick(HeroArchetype a, PlayerVoiceKind k, int seed)
        {
            var pool = Pool(a, k);
            if (pool == null || pool.Length == 0) return "……";

            int start = (int)((uint)seed % (uint)pool.Length);
            string keyPrefix = ((int)a).ToString() + ":" + ((int)k).ToString() + ":";

            // 从散列位置往后找第一句本局没用过的；全用完了就允许重复（池子耗尽的合理退化）
            for (int step = 0; step < pool.Length; step++)
            {
                string cand = pool[(start + step) % pool.Length];
                string key = keyPrefix + cand;
                if (!_usedLines.Contains(key))
                {
                    _usedLines.Add(key);
                    return cand;
                }
            }

            return pool[start];
        }

        /// <summary>新的一局：清空"本局已说过的句子"记录。</summary>
        public static void ResetUsage()
        {
            _usedExpansions.Clear();
            _usedLines.Clear();
        }

        private static string[] Pool(HeroArchetype a, PlayerVoiceKind k)
        {
            switch (a)
            {
                case HeroArchetype.Archer: return k switch
                {
                    PlayerVoiceKind.AfterWin => Arch_Archer_Win,
                    PlayerVoiceKind.AfterLose => Arch_Archer_Lose,
                    _ => Arch_Archer_Pre,
                };
                case HeroArchetype.Mage: return k switch
                {
                    PlayerVoiceKind.AfterWin => Arch_Mage_Win,
                    PlayerVoiceKind.AfterLose => Arch_Mage_Lose,
                    _ => Arch_Mage_Pre,
                };
                case HeroArchetype.Barbarian: return k switch
                {
                    PlayerVoiceKind.AfterWin => Arch_Barbarian_Win,
                    PlayerVoiceKind.AfterLose => Arch_Barbarian_Lose,
                    _ => Arch_Barbarian_Pre,
                };
                case HeroArchetype.Rogue: return k switch
                {
                    PlayerVoiceKind.AfterWin => Arch_Rogue_Win,
                    PlayerVoiceKind.AfterLose => Arch_Rogue_Lose,
                    _ => Arch_Rogue_Pre,
                };
                case HeroArchetype.Paladin: return k switch
                {
                    PlayerVoiceKind.AfterWin => Arch_Paladin_Win,
                    PlayerVoiceKind.AfterLose => Arch_Paladin_Lose,
                    _ => Arch_Paladin_Pre,
                };
                default: return k switch
                {
                    PlayerVoiceKind.AfterWin => Arch_Knight_Win,
                    PlayerVoiceKind.AfterLose => Arch_Knight_Lose,
                    _ => Arch_Knight_Pre,
                };
            }
        }

        // ---------- 誓约骑士：开口就是承诺与责任 ----------
        // 【容量】每角色 3 组 × 14 句 = 42 句。一局里玩家要说约 20 句（每段至少 1 句），
        //   池子太小会出现"同一个人一句台词说六遍"（实测 6 句池子时最高重复 6 次）。
        private static readonly string[] Arch_Knight_Pre =
        {
            "剑还在，誓约就还在。",
            "这一场，我不退。",
            "让我看看它挡不挡得住。",
            "我立过誓。现在开始算。",
            "站到我身后，或者站到对面。",
            "别替我担心，我背得动。",
            "手上有剑，就不用讲道理。",
            "走上来这一步，我就不打算退。",
            "先看它出什么招。",
            "我带的不是怒气，是承诺。",
            "这一层，我替他们记着。",
            "把路让开。我要上去。",
            "誓约在我这边，不在它那边。",
            "开打之前，我不需要谁同意。",
        };

        private static readonly string[] Arch_Knight_Win =
        {
            "誓约没断，只是又紧了一扣。",
            "这一场算我赢了，下一场再说。",
            "我把它记下了。",
            "剑没钝，手也没抖。",
            "还站得住。继续。",
            "这条路我走到底。",
            "它倒下的地方，会有人扫。",
            "我没有多打赢一点，只是没输。",
            "收剑。下一层。",
            "赢了不该多说。走。",
            "这一下我记住它抬手的动作了。",
            "誓约不认掌声，只认还站着的人。",
            "我还欠他们一个交代。",
            "接着上。别停在这。",
        };

        private static readonly string[] Arch_Knight_Lose =
        {
            "……剑没松。",
            "我输了这一场，不是这一誓。",
            "让我再站起来一次。",
            "这一下，我记住了。",
            "誓约里没有「放弃」这一条。",
            "扶我一下就好。",
            "手还能握。那就没败透。",
            "这一层我欠着，会还。",
            "别记我输。记我还会上来。",
            "剑鞘空着也是空着。",
            "倒下的时候我看见了上面那层。",
            "疼归疼，路还在。",
            "我认这一下，不认这个结局。",
            "让我喘一口。就一口。",
        };

        // ---------- 游猎射手：讲距离、讲节奏 ----------
        private static readonly string[] Arch_Archer_Pre =
        {
            "这个距离，我舒服。",
            "别急着贴上来。",
            "风往这边吹，我算过。",
            "三箭之内解决。",
            "让我先看看它的步点。",
            "退半步不是逃，是找角度。",
            "拉开三米，我就能说话。",
            "它越急，我越好打。",
            "手别抖，弦先稳。",
            "我看的是它的脚，不是它的刀。",
            "箭在壶里，心里就有底。",
            "这个台子够宽，够我绕。",
            "先射一箭试试风向。",
            "远的活我来干。",
        };

        private static readonly string[] Arch_Archer_Win =
        {
            "一箭的事，非要走近。",
            "距离还在我这边。",
            "还没射完，别急着下结论。",
            "这个角度，我练过太多次。",
            "行，箭壶还剩得下。",
            "下一层风更大，得重新算。",
            "它到最后都没摸到我的位置。",
            "赢得省，就能多打两层。",
            "收弦。壶里还够用。",
            "打准比打快值钱。",
            "这一箭我留了很久了。",
            "别夸我准。夸我站得远。",
            "打完还能跑，才叫赢。",
            "往上走吧，趁手还热。",
        };

        private static readonly string[] Arch_Archer_Lose =
        {
            "……被贴上来了。",
            "箭打光了而已。",
            "这个距离，本来不该输。",
            "最后一支箭我留着的。",
            "退不开了。那就这样。",
            "下次先算退路。",
            "被近身那一刻我就知道完了。",
            "壶空了，手也就空了。",
            "差半米，就差一个身位。",
            "这一场我算错了它的速度。",
            "让我把弦解下来。勒得太紧。",
            "输在脚上，不在手上。",
            "下次多带一壶。",
            "我还没射完。真的。",
        };

        // ---------- 星辰法师：讲代价、讲账 ----------
        private static readonly string[] Arch_Mage_Pre =
        {
            "每一分光，都要还的。",
            "这笔账我算得清。",
            "别催我，我在读数。",
            "借来的东西，总会有人来收。",
            "让我试试它怕不怕光。",
            "我知道代价。我还是要。",
            "书翻到这一页，就该念了。",
            "光不会白给，也不会白收。",
            "我数三下。你们退开。",
            "它站的位置，正好在星辉下。",
            "先把代价记上，再动手。",
            "我欠的东西，我自己还。",
            "这一层的气流不对，我调一下。",
            "别站在我前面。会烧到。",
        };

        private static readonly string[] Arch_Mage_Win =
        {
            "账记上了，还没结。",
            "这一步，没欠太多。",
            "光还在。手也还在。",
            "我知道会赢，代价也知道。",
            "再借一点，够用。",
            "这不是运气，是账算准了。",
            "收手。再放一分就要超。",
            "它灭得比我预想的快。",
            "书页没烧到这行，运气不错。",
            "打赢了，但代价照付。",
            "我记得这一招的读法了。",
            "往上走之前，让我合上书。",
            "欠的变少了一点。",
            "光收回来了，还能再借。",
        };

        private static readonly string[] Arch_Mage_Lose =
        {
            "……这一页，我翻错了。",
            "债还在。它不会消失。",
            "手抖了一下，就差这一下。",
            "代价提前付了。",
            "下次先看最后一页。",
            "别扶我，让我自己站起来。",
            "念到一半被截断了。",
            "我把它想简单了。",
            "光散的时候，是很安静的。",
            "这一场我借得太多。",
            "账上加了一笔。我认。",
            "手指还能动，就还能写。",
            "失败也是一种读数。",
            "我记下来了。下次不会是这样。",
        };

        // ---------- 蛮族战士：讲部落、讲火 ----------
        private static readonly string[] Arch_Barbarian_Pre =
        {
            "部落等着火，我等着这一场。",
            "先动手的不一定是赢家。",
            "我爹当年也站过这里。",
            "别跟我讲规矩，讲力气。",
            "这一场打完，我要带东西回去。",
            "来。别磨蹭。",
            "手上的茧够厚了。开始。",
            "我不用耍花招。",
            "台子太小，我收着点打。",
            "谁先退谁是外人。",
            "回去的时候我要带火，不带伤。",
            "山下的孩子在等火。快点。",
            "我不识字，但我认得赢。",
            "拳头握好，别的不用管。",
        };

        private static readonly string[] Arch_Barbarian_Win =
        {
            "火还没取到，但不远了。",
            "这一下，部落会记得。",
            "力气还在。下一层。",
            "我赢得不漂亮，但赢了。",
            "手在抖，是打得值。",
            "再给我一层。",
            "它撞上我的时候，手先软的。",
            "我没用兵器也赢过。",
            "这一场够换一句话了吧。",
            "别抬我。我自己走。",
            "骨头上响了一下。没事。",
            "上面还有火。上去。",
            "赢了就要往前，站着等是浪费。",
            "我还能再打三层。",
        };

        private static readonly string[] Arch_Barbarian_Lose =
        {
            "……站不起来了。",
            "火还在上面，我不能停在这。",
            "摔一次而已。",
            "部落不记输，只记没回来。",
            "把我拖到台边。",
            "下一次，我先出手。",
            "背撞在石头上。还能动。",
            "我输在太急。",
            "这一下我认。",
            "部落不会为我哭。他们只会等我。",
            "手麻了。等一下就好。",
            "火取不回去，我就不回去。",
            "别叫抬人的。我自己走。",
            "疼是好事。疼说明还活着。",
        };

        // ---------- 暗影刺客：讲名字、讲看不见 ----------
        private static readonly string[] Arch_Rogue_Pre =
        {
            "名字是假的，够用就行。",
            "他们看不见我，你们也看不见。",
            "别数我在哪，数不准的。",
            "我不打算正面接。",
            "这一层，谁来当看不见的那个？",
            "开始之前，让我先消失一下。",
            "灯亮着的地方，我不过去。",
            "你听不见脚步，就说明我对了。",
            "我这个人，从来不走正门。",
            "报名的名字可以随便写。",
            "站在光里的人才需要勇气。",
            "这层有几个影子？我数过了。",
            "别问我名字。问了我也不会说。",
            "先动的那一下，通常不是我。",
        };

        private static readonly string[] Arch_Rogue_Win =
        {
            "没人看见，就没人记得。挺好。",
            "名字还活着，人也活着。",
            "这一手，值。",
            "灯灭之前我就走了。",
            "下一次，还是那个假名。",
            "别问我怎么赢的。",
            "它到最后都没转身。",
            "干净活。身上没多余的东西。",
            "登记簿又要改一行了。",
            "这么打省力。也省名声。",
            "我赢的时候，看台通常很安静。",
            "这一层不留痕迹。",
            "手是干净的。这点很重要。",
            "上面还有几层。我继续。",
        };

        private static readonly string[] Arch_Rogue_Lose =
        {
            "……被看清了。",
            "影子先倒了，我还在。",
            "看不见，不代表不会被看见。",
            "这次用的是假名，不亏。",
            "台阶在背后，就还好。",
            "下回换个名字再来。",
            "被逼到灯下了。没办法。",
            "这一手它猜到了。",
            "输得很难看。但没人看见。",
            "名字是假的，疼是真的。",
            "手一滑就什么都露了。",
            "我该更早动手的。",
            "侧门还在。爬起来就从那走。",
            "还有人知道我叫什么吗。",
        };

        // ---------- 圣殿守卫：讲审判、讲规矩 ----------
        private static readonly string[] Arch_Paladin_Pre =
        {
            "我是来判的，也是来被判的。",
            "规矩先，胜负后。",
            "盾立起来了，就别想轻易挪。",
            "这一场，我会写下判词。",
            "审判者也要站上台。我知道。",
            "把你们的规矩摆出来。",
            "我先举盾，再开口。",
            "判词写在胜负之前。",
            "这不是比试。这是审理。",
            "盾不主动伤人。它只是不退。",
            "我按条文来，不按心情。",
            "站上台，就得接受被看。",
            "该我判的，我不会躲。",
            "把手放下来。听我说完。",
        };

        private static readonly string[] Arch_Paladin_Win =
        {
            "判词还得写完。",
            "这一页，写「通过」。",
            "盾没碎，人也没退。",
            "判决是：它不该留。",
            "我按规矩赢的。",
            "下一次审判，我还会来。",
            "条文没有因为我赢了就改。",
            "举盾的人赢一次，要歇很久。",
            "这一场我判得清楚。",
            "收盾。判词留档。",
            "我判它败。理由不必公开。",
            "赢是结果，判是过程。",
            "手在抖，判词还是写完了。",
            "上面那些人，也该被审一审。",
        };

        private static readonly string[] Arch_Paladin_Lose =
        {
            "……判词写了一半。",
            "盾碎了，但判词还没完。",
            "我被判了。这很公平。",
            "规矩不会因为我输了就改。",
            "让我把最后两个字刻完。",
            "这一次，判我。",
            "盾牌落地的时候很响。",
            "我输了这一场审理。",
            "条文里没有说审判者不会倒下。",
            "判词差一个句号。",
            "站不起来，就跪着写完。",
            "我接受这个结果。不解释。",
            "下一次，我会先把盾修好。",
            "审判完了才有资格说话。",
        };

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        private static StoryBeat Clone(StoryBeat src)
        {
            var b = new StoryBeat
            {
                id = src.id,
                chapter = src.chapter,
                stageLabel = src.stageLabel,
                cgCaption = src.cgCaption,
                mood = src.mood,
                cgHoldSeconds = src.cgHoldSeconds,
                lines = new List<StoryLine>(),
            };

            if (src.lines != null)
            {
                foreach (var l in src.lines)
                {
                    if (l == null) { b.lines.Add(new StoryLine()); continue; }
                    b.lines.Add(new StoryLine(l.speaker, l.text, l.portraitKey, l.rightSide)
                    {
                        isPlayer = l.isPlayer,
                    });
                }
            }
            return b;
        }

        /// <summary>
        /// 字符串的稳定散列（不用 string.GetHashCode：它在不同运行/平台可能被随机化，
        /// 会让"同一关每次重开说同一句"这条约定失效）。
        /// </summary>
        private static int StableHash(string s)
        {
            unchecked
            {
                int h = 5381;
                if (s != null)
                    for (int i = 0; i < s.Length; i++)
                        h = (h << 5) + h + s[i];
                return h == int.MinValue ? 0 : h;
            }
        }
    }
}
