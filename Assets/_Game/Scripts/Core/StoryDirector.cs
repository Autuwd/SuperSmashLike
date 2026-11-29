using System;
using System.Collections.Generic;
using SuperSmashLike.Competition;
using SuperSmashLike.UI;
using UnityEngine;

// ============================================================
// StoryDirector — 冒险模式剧情调度（决定"什么时候演、演哪段"）
// 职责：
//   1. 开场：冒险模式点「开始闯关」后、路线图之前播序章
//   2. 每关：路线图确认节点后、真正开打之前播该节点段落
//   3. 终章：Boss 节点战前播终章（已并进节点剧情，无需额外分支）
//   4. 收尾：闯关结束后播尾声
//   5. 历史：同一场闯关里已放过的段落不重复播（重试同一关不再放一遍）
// 架构位置：Core 层（流程编排；不含任何绘制代码）
//
// 【重点·为什么单独一层而不是写进各面板】
//   剧情插入点分散在 ArcadePanel / RouteMapPanel / CompetitionManager 三处，
//   如果各自 `StoryPanel.Play(...)`，就会出现：
//     · 三处各写一遍"播完再继续"的回调，容易有一处忘记
//     · 无法做"本局已播过就跳过"的去重（各自看不到别人的历史）
//   收口到这里后，各面板只问一句 `StoryDirector.GateArcadeNode(...)`。
//
// 【重点·关键约定：先关面板、再播剧情、最后进战斗】
//   StoryPanel 继承 CompetitionPanelBase，会 ClaimInstance 顶掉当前赛事面板。
//   所以调用方必须：ClosePanel() → StoryDirector.xxx(..., 继续动作) 。
// ============================================================
namespace SuperSmashLike.Core
{
    public static class StoryDirector
    {
        // 本局已播放过的剧情 id（每次 StartArcade 重置）
        private static readonly HashSet<string> _played = new();

        // 剧情总开关（设置项 / 调试可关）
        public static bool Enabled = true;

        // 【做什么】新的一局闯关开始：清空播放历史
        public static void BeginArcadeRun()
        {
            _played.Clear();
            ArcadePlayerVoice.ResetUsage();   // 扩展句的"本局已用"也要清，否则新一局没新句子
        }

        // ------------------------------------------------------------------
        // 【M24·关键修复】"这一局"的代际号 —— 用来作废旧剧情回调
        // ------------------------------------------------------------------
        // 【解决什么问题】主人反馈："重新开始后再进入游戏还是之前的同一局，对局没有重置"。
        //   真正的原因不是 MatchManager 没清状态，而是**旧的剧情回调还在跑**：
        //   剧情面板的 Finish() 会执行 s_onDone，而那个回调通常是
        //   "ConfirmGo → StartArcadeNode → GoBattle"。玩家在剧情播放中途点「重新开始」时，
        //   重开流程已经把赛事重置了，但剧情面板还开着、回调还挂着；
        //   一旦那个面板被关（或被我们的 SkipStory 关掉），回调立刻执行，
        //   用**旧的路线图/旧的节点**又开了一场比赛 —— 于是"重开后又回到同一局"。
        // 【修法】每次重开都把代际号 +1；剧情回调执行前核对代际号，
        //   不一致说明这一局已经作废，直接丢弃回调（不抛异常、不启动战斗）。
        private static int _generation;

        public static int Generation => _generation;

        /// <summary>作废所有尚未执行完的剧情回调（重新开始 / 退出赛事时调用）。</summary>
        public static void InvalidatePendingCallbacks()
        {
            _generation++;
        }

        // ------------------------------------------------------------------
        // 【M23·玩家台词 + 玩家说话人】统一在"播放前"织入
        // ------------------------------------------------------------------
        // 【为什么收口在这里】剧情的四个入口（序章 / 节点 / 战报 / 收尾）都走 PlayOnce，
        //   在 PlayOnce 里织一次，四个入口自动全部生效，不必逐个改调用方。
        // 【为什么不织进 StoryScript 的缓存】StoryScript.All 是静态缓存、一局只构建一次。
        //   玩家退出后换角色重进，缓存里的"骑士台词"还在 —— 织入必须发生在播放时。
        // 【注意】织入产生的是副本：StoryScript 里的原文保持原样，
        //   验证向导读原文比对"每段几句话"时才不会被玩家台词污染。
        private const int MinLinesPerBeat = 4;

        // 【注意·不要用共享缓冲区】StoryPanel.Play 会把传进去的 List 存进静态字段、
        //   整个演出期间都在读它。若这里复用一个 static List，下一次 Play 一 Clear，
        //   正在播的那段就会突然变空（表现为"文字卡住不动 / 直接跳完"）。
        //   每次新建一份 —— 剧情是低频事件（一局几十次），这点分配完全无所谓。
        private static List<StoryBeat> WeaveAll(List<StoryBeat> beats)
        {
            if (beats == null || beats.Count == 0) return beats;

            var archetype = ArcadePlayerVoice.ResolveArchetype();
            var outList = new List<StoryBeat>(beats.Count);

            foreach (var b in beats)
            {
                var w = ArcadePlayerVoice.Weave(b, archetype, MinLinesPerBeat);
                if (w != null) outList.Add(w);
            }
            return outList;
        }

        // 【做什么】冒险模式开场：播该角色的序章 → 然后执行 next（通常是打开路线图）
        // 【M22】不再固定播 arcade_prologue：每个角色有自己的序章（knight_prologue 等）。
        //   档案缺失时回落到通用序章，保证流程不断。
        public static void PlayArcadePrologue(Action next)
        {
            var profile = CurrentProfile();
            string id = profile != null && !string.IsNullOrEmpty(profile.prologueId)
                ? profile.prologueId
                : StoryScript.IdPrologue;

            var beat = StoryScript.Find(id);
            if (beat == null) { next?.Invoke(); return; }

            PlayOnce(id, new List<StoryBeat> { beat }, next);
        }

        // 【做什么】冒险模式收尾：播该角色的尾声 → 然后执行 next
        public static void PlayArcadeEnding(Action next)
        {
            var profile = CurrentProfile();
            string id = profile != null && !string.IsNullOrEmpty(profile.endingId)
                ? profile.endingId
                : StoryScript.IdEnding;

            var beat = StoryScript.Find(id);
            if (beat == null) { next?.Invoke(); return; }

            PlayOnce(id, new List<StoryBeat> { beat }, next);
        }

        // 【做什么】冒险模式中途落败：播该角色的落败段 → 然后执行 next
        public static void PlayArcadeDefeat(Action next)
        {
            var profile = CurrentProfile();
            string id = profile != null && !string.IsNullOrEmpty(profile.defeatId)
                ? profile.defeatId
                : StoryScript.IdDefeat;

            var beat = StoryScript.Find(id);
            if (beat == null) { next?.Invoke(); return; }

            PlayOnce(id, new List<StoryBeat> { beat }, next);
        }

        // 当前冒险角色档案（角色专属剧情都从这里取 id）
        private static SuperSmashLike.Competition.ArcadeCharacterProfile CurrentProfile()
        {
            var cm = CompetitionManager.Instance;
            return cm != null ? cm.ArcadeProfile : null;
        }

        // 【做什么】路线图选好节点、将要开打之前：播该节点段落 → 然后执行 next（真正开打）
        // 【参数】node = 刚确认的分支节点；label 仅用于日志
        public static void PlayArcadeNode(BranchNode node, Action next)
        {
            string id = StoryScript.BeatIdForNode(node);
            var beat = StoryScript.Find(id);

            if (beat == null)
            {
                // 该节点没配剧情：直接开打（保证流程不会因为缺文本而卡住）
                next?.Invoke();
                return;
            }

            PlayOnce(id, new List<StoryBeat> { beat }, next);
        }

        // 【做什么】某一关打完之后（结算页点「继续赛事」时）播该关的战报（胜 / 负）
        // 【参数】id = StoryScript.PostBeatId 算出来的战报 id；beat = 对应剧本
        // 【为什么单独开一个入口而不是复用 PlayOnce】
        //   战报是"关卡级"的，一局里每关胜负各一段、id 都不同，
        //   由调用方（CompetitionManager）算好 id 传进来，去重仍由这里统一管。
        public static void PlayArcadePostBattle(string id, StoryBeat beat, Action next)
        {
            PlayOnce(id, new List<StoryBeat> { beat }, next);
        }

        // 【做什么】这次闯关是否已经播过该段剧情
        public static bool HasPlayed(string id)
            => !string.IsNullOrEmpty(id) && _played.Contains(id);

        // ------------------------------------------------------------------
        // 内部
        // ------------------------------------------------------------------

        // 【做什么】播放一段（若本局已播过则跳过）
        // 【注意】把 judge 放在 Play 之前、且用 _played 记 id，而不是在回调里记：
        //   玩家按 K 跳过时不会走"播完"分支，若只在播完时记，跳过的那段下次还会再放。
        private static void PlayOnce(string id, List<StoryBeat> beats, Action next)
        {
            if (!Enabled || beats == null || beats.Count == 0 || beats[0] == null)
            {
                next?.Invoke();
                return;
            }

            if (!string.IsNullOrEmpty(id) && _played.Contains(id))
            {
                next?.Invoke();
                return;
            }

            if (!string.IsNullOrEmpty(id)) _played.Add(id);

            // 【M23】播前织入玩家台词（副本，不动剧本缓存）
            var woven = WeaveAll(beats);

            // 【M24】记住"这是第几局"的回调：执行前核对代际号，
            //   本局已被重开/退出作废时丢弃（否则旧回调会把玩家又送回上一场比赛）。
            int gen = _generation;
            Action guarded = () =>
            {
                if (gen != _generation)
                {
                    // 这一局已经作废：不再继续推进（不启动战斗、不开面板）
                    UnityEngine.Debug.Log("[StoryDirector] 丢弃过期剧情回调（本局已重开/退出）");
                    return;
                }
                next?.Invoke();
            };

            // 【重要】剧情面板是独占页，会顶掉现有的赛事面板；
            //   调用方必须已经在自己的 Show/Close 中处理好先后顺序。
            StoryPanel.Play(woven, guarded);
        }

        // 【做什么】重置调度器（换场景 / 退出赛事时清理静态状态）
        public static void Reset()
        {
            _played.Clear();
            ArcadePlayerVoice.ResetUsage();
        }
    }
}
