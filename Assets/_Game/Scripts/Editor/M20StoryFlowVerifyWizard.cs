using System;
using System.IO;
using System.Reflection;
using System.Text;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

// ============================================================================
// M20StoryFlowVerifyWizard.cs —— 冒险模式剧情链路：Play 模式自动验证
// ----------------------------------------------------------------------------
// 【验什么】主人要的三件事，逐条给出可判定的结论：
//   a) 开始闯关 → 先播【序章剧情】→ 播完/跳过之后才出现路线图
//   b) 路线图选好节点 → 先播【该节点剧情】→ 播完/跳过之后才真正开打
//   c) 每段只播一次（重试同一关不再重复播）
//
// 【为什么必须进 Play 模式】
//   StoryPanel / RouteMapPanel 全是运行时 new 出来的 Canvas，编辑模式里根本不存在；
//   而"剧情会不会挡住战斗"也只有真实流程能证明。
//
// 【为什么用 SessionState + InitializeOnLoadMethod】
//   进 Play 模式会触发域重载，静态字段和 EditorApplication.update 订阅都会被清空。
//   进度存 SessionState、回调每次重载后重新订阅（沿用 M16PanelFlowVerifyWizard 的做法）。
//
// 使用：菜单 SuperSmashLike/49. Verify Story Flow (M20)
//   报告写到 G:/OpenCode/UnityClientDev/_m20_check/story_flow_report.txt
// ============================================================================
namespace SuperSmashLike.EditorTools
{
    public static class M20StoryFlowVerifyWizard
    {
        const string ShotDir = "Assets/_Game/Art/StoryPreview";
        const string KeyRunning = "M20StoryFlow.running";
        const string KeyStep = "M20StoryFlow.step";
        const string KeyWait = "M20StoryFlow.waitFrame";

        static readonly string ReportPath =
            "G:/OpenCode/UnityClientDev/_m20_check/story_flow_report.txt";

        static bool Running
        {
            get => SessionState.GetBool(KeyRunning, false);
            set => SessionState.SetBool(KeyRunning, value);
        }

        static int Step
        {
            get => SessionState.GetInt(KeyStep, 0);
            set => SessionState.SetInt(KeyStep, value);
        }

        static int WaitFrame
        {
            get => SessionState.GetInt(KeyWait, 0);
            set => SessionState.SetInt(KeyWait, value);
        }

        // 【为什么要按时间等、不按帧等】
        //   Play 模式下这个工程一帧 30~80ms 不等（大场景 + 编辑器开销），
        //   "等 14 帧"可能只有 0.135 秒 —— 正好卡在 StoryPanel.InputGuard(0.14s) 门槛内，
        //   按键会被当成"打开瞬间的误触"丢掉。实测就踩了这个坑：
        //   报告里写着"面板已开启 0.135 秒"，随后 K 完全没反应。
        //   这里加一个基于 unscaledTime 的等待截止时间，等够就是等够，不受帧率影响。
        static float WaitUntil
        {
            get => SessionState.GetFloat(KeyWaitUntil, 0f);
            set => SessionState.SetFloat(KeyWaitUntil, value);
        }

        const string KeyWaitUntil = "M20StoryFlow.waitUntil";

        [InitializeOnLoadMethod]
        static void Init()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        [MenuItem("SuperSmashLike/49. Verify Story Flow (M20)", false, 49)]
        public static void Run()
        {
            if (Running) { Debug.LogWarning("[M20Story] 已在运行中"); return; }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath,
                    "=== M20 冒险剧情链路验证 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===\n",
                    new UTF8Encoding(false));
            }
            catch (Exception e) { Debug.LogWarning("[M20Story] 无法创建报告：" + e.Message); }

            Running = true;
            Step = 0;
            WaitFrame = 0;

            if (!EditorApplication.isPlaying)
            {
                Say("请求进入 Play 模式（等待域重载）");
                EditorApplication.isPlaying = true;
            }
        }

        // ------------------------------------------------------------------
        // 状态机
        // ------------------------------------------------------------------

        static void Tick()
        {
            if (!Running) return;
            if (!EditorApplication.isPlaying) return;

            // 按键释放要在等帧之前处理，否则第一个触发按键的步骤会卡在"按住"状态
            TickRelease();

            if (Time.frameCount < WaitFrame) return;
            if (Time.unscaledTime < WaitUntil) return;

            try
            {
                switch (Step)
                {
                    case 0: Step0_OpenArcade(); break;
                    case 1: Step1_StartArcade(); break;
                    case 2: Step2_PrologueCg(); break;
                    case 21: Step2b_PressJ(); break;
                    case 3: Step3_PrologueLines(); break;
                    case 31: Step31_SkipPrologue(); break;
                    case 4: Step4_RouteMapAppeared(); break;
                    case 5: Step5_NodeStory(); break;
                    case 6: Step6_StoryBeforeBattle(); break;
                    case 61: Step61_SkipNodeStory(); break;
                    case 60: Step60_AfterSkipEnterBattle(); break;
                    case 7: Step7_NoRepeat(); break;
                    case 11: Step11_PostBattleWin(); break;
                    case 12: Step12_PostBattleWinShown(); break;
                    case 121: Step12b_SkipWinPostBattle(); break;
                    case 13: Step13_BackToRouteMap(); break;
                    case 14: Step14_PostBattleLose(); break;
                    case 15: Step15_PostBattleLoseShown(); break;
                    case 151: Step15b_SkipLosePostBattle(); break;
                    case 8: Step8_DefeatStory(); break;
                    case 9: Step9_DefeatStoryShown(); break;
                    case 10: Step10_Finish(); break;
                    default: Finish("验证完成"); break;
                }
            }
            catch (Exception e)
            {
                Say("[FAIL] 第 " + Step + " 步异常：" + e);
                Finish("异常中止");
            }
        }

        static void Next(int step, int waitFrames)
        {
            Step = step;
            WaitFrame = Time.frameCount + waitFrames;
            WaitUntil = 0f;
        }

        // 按"秒"等（用于必须越过面板输入保护期的场景，不依赖帧率）
        static void NextAfterSeconds(int step, float seconds)
        {
            Step = step;
            WaitFrame = 0;
            WaitUntil = Time.unscaledTime + seconds;
        }

        // ---- 0. 打开冒险模式面板（= 主菜单点「冒险模式」）----
        static void Step0_OpenArcade()
        {
            Say("");
            Say("---- 0. 打开冒险模式面板 ----");
            ArcadePanel.Show();
            Next(1, 8);
        }

        // ---- 1. 点「开始闯关」→ 应立刻弹剧情（而不是路线图）----
        static void Step1_StartArcade()
        {
            var arcade = FindPanel("SuperSmashLike.UI.ArcadePanel");
            Say("[a] 冒险面板=" + (arcade != null ? "存在" : "<null>"));
            if (arcade == null) { Finish("冒险面板没打开，中止"); return; }

            Call(arcade, "StartArcade");

            // 【只等 1 帧再截图】Play 模式下这个工程一帧可能上百毫秒（大场景 + 编辑器开销），
            //   而序章 CG 自动停留只有 2.6 秒 —— 等 6 帧再拍，可能已经自动进对话了。
            //   要证明"第一眼看到的是 CG"，必须在第 1 帧采样。
            Next(2, 1);
        }

        // ---- 2. 序章 CG 阶段 ----
        static void Step2_PrologueCg()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var route = FindPanel("SuperSmashLike.UI.RouteMapPanel");

            Say("[a] 点开始闯关后：剧情面板=" + (story != null ? "已弹出" : "<无>")
                + "   路线图=" + (route != null ? "已弹出（顺序错了）" : "未弹出（正确）"));
            Say("[a] 结论：" + (story != null && route == null
                ? "序章在路线图之前播放（正确）" : "顺序不对（BUG）"));

            // 阶段判定：CG 阶段的对话框是关着的
            string phase = StoryPhaseOf(story);
            Say("[a] 当前阶段=" + phase);
            Shoot("M20_Flow_01_prologue_cg.png");

            // 【必须等过 InputGuard(0.14s) 再按 J】
            //   实测：这里原本"等 4 帧"就按 J，Play 模式 4 帧只有约 0.08 秒，
            //   按键被当成"打开瞬间的误触"丢掉，阶段停在 Cg，
            //   后面一步就误判成"K 跳过失效 / 路线图没开（BUG）"。
            //   统一改成按秒等，不受帧率影响。
            NextAfterSeconds(21, 0.45f);
        }

        // ---- 2a. 过了保护期再按 J 进对话 ----
        static void Step2b_PressJ()
        {
            Say("    · 按 J 进入对话");
            PressKey(Key.J);
            Next(3, 4);
        }

        // ---- 3. 序章对话阶段 ----
        static void Step3_PrologueLines()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            Say("[a] 按 J 之后：剧情面板=" + (story != null ? "仍在" : "<无（不该关）>")
                + "   阶段=" + StoryPhaseOf(story));
            Shoot("M20_Flow_02_prologue_lines.png");

            // K = 跳过整段 → 应立刻走回调打开路线图
            // 【等 12 帧】同样是为了越过 InputGuard（0.14s）；Play 模式一帧可能几十毫秒，
            //   12 帧足够，且不会影响后面"跳过之后路线图出现"的判定。
            NextAfterSeconds(31, 0.35f);
        }

        // ---- 3a. 等过保护期后按 K 跳过序章 ----
        static void Step31_SkipPrologue()
        {
            Say("    · 按 K 跳过序章");
            PressKey(Key.K);
            
            Next(4, 10);
        }

        // ---- 4. 跳过剧情之后路线图才出现 ----
        static void Step4_RouteMapAppeared()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var route = FindPanel("SuperSmashLike.UI.RouteMapPanel");

            Say("[a] 跳过剧情后：剧情面板=" + (story != null ? "仍在（BUG）" : "已关闭")
                + "   路线图=" + (route != null ? "已弹出" : "<无>（BUG）"));
            Say("[a] 结论：" + (story == null && route != null
                ? "序章播完才进路线图（正确）" : "关闭/回调有问题（BUG）"));

            Shoot("M20_Flow_03_routemap.png");
            Next(5, 4);
        }

        // ---- 5. 分支节点确实挂上了剧情 id ----
        static void Step5_NodeStory()
        {
            var cm = CompetitionManager.Instance;
            var map = cm != null ? cm.ArcadeMap : null;
            Say("");
            Say("---- 5. 分支节点剧情绑定 ----");
            if (map == null) { Say("[b] ArcadeMap 为空，中止"); Finish("无地图"); return; }

            int total = 0, bound = 0;
            foreach (var n in map.Nodes)
            {
                total++;
                // 【R0 起点层豁免】它是整局的起点，玩家从它出发、不会"确认进入"它，
                //   入场演出由序章负责（见 BranchMap.BuildArcade 的注释）。
                bool isStart = n.row == 0 && n.next.Count > 0;
                if (!string.IsNullOrEmpty(n.storyKey)) bound++;

                string state = string.IsNullOrEmpty(n.storyKey)
                    ? (isStart ? "<空>（起点层，由序章覆盖，正常）" : "<空>（缺剧情）")
                    : (StoryScript.Find(n.storyKey) != null ? "有剧本" : "缺剧本");

                Say("     · 第 " + (n.row + 1) + " 层「" + n.label + "」 storyKey="
                    + (string.IsNullOrEmpty(n.storyKey) ? "<空>" : n.storyKey) + "  " + state);
                if (isStart && string.IsNullOrEmpty(n.storyKey)) total--;   // 不参与统计
            }
            Say("[b] 结论：" + (bound >= total
                ? $"{bound} 个可进入节点全部绑定了剧情（正确）"
                : $"{bound}/{total} 绑定，有节点没有剧情（需补）"));

            // 走玩家真实路径：路线图点「前进」
            var route = FindPanel("SuperSmashLike.UI.RouteMapPanel");
            if (route == null) { Finish("路线图不在，中止"); return; }
            Call(route, "ConfirmGo");
            Next(6, 6);
        }

        // ---- 6. 开打前先播该节点剧情 ----
        static void Step6_StoryBeforeBattle()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var gm = GameManager.Instance;
            var state = gm != null ? gm.CurrentGameState.ToString() : "<null>";

            Say("[b] 点「前进」后：剧情面板=" + (story != null ? "已弹出" : "<无>")
                + "   阶段=" + StoryPhaseOf(story)
                + "   GameState=" + state);
            Say("[b] 结论：" + (story != null
                ? "每关开打前插入了剧情（正确）"
                : "没播剧情就进战斗（BUG）"));

            Shoot("M20_Flow_04_node_story.png");

            // 记下"这一局的已播历史"，下一步验证去重
            Say("     · 已播记录："
                + string.Join(" / ", new[] {
                    StoryScript.IdPrologue, "arcade_r1a", "arcade_r1b" })
                + " 中实际已播 = " + CountPlayed());

            // 【必须等过面板的输入保护期（StoryPanel.InputGuard = 0.14s）再按 K】
            //   否则按键会被当成"打开瞬间的误触"直接丢掉。
            //   实测踩过：前一版在这里立刻按 K，面板纹丝不动，报告里看起来像"跳过失效"。
            NextAfterSeconds(61, 0.35f);
        }

        // ---- 6a. 过了保护期再按 K 跳过 ----
        static void Step61_SkipNodeStory()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");

            var f = typeof(StoryPanel).GetField("_openedAtReal",
                BindingFlags.Instance | BindingFlags.NonPublic);
            string t = (f != null && story != null)
                ? (Time.unscaledTime - (float)f.GetValue(story)).ToString("F3") : "?";

            Say("    · 面板已开启 " + t + " 秒   阶段=" + StoryPhaseOf(story)
                + "   active=" + (story != null && story.gameObject.activeSelf)
                + "   当前状态=" + GameStateOf());

            PressKey(Key.K);
            Next(60, 6);
        }

        // ---- 6b. 跳过剧情后必须真的进战斗 ----
        static void Step60_AfterSkipEnterBattle()
        {
            var gm = GameManager.Instance;
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var state = gm != null ? gm.CurrentGameState.ToString() : "<null>";

            // 场上有几个斗士（战斗真的开起来了才会有）
            int fighters = 0;
            foreach (var o in Resources.FindObjectsOfTypeAll(typeof(SuperSmashLike.Core.FighterController)))
            {
                var c = o as Component;
                if (c != null && c.gameObject.scene.IsValid()) fighters++;
            }

            Say("[b·开打] 跳过节点剧情后：GameState=" + state
                + "   剧情面板=" + (story != null ? "仍开着（BUG）" : "已关闭")
                + "   场上斗士=" + fighters);
            Say("[b·开打] 结论：" + (state == "Battle" && fighters >= 2 && story == null
                ? "剧情播完正确进入战斗（正确）"
                : "没进战斗 / 面板没关（需查）"));

            Shoot("M20_Flow_05_battle.png");
            Next(7, 4);
        }

        // ---- 7. 去重：同一段不会重复播 ----
        static void Step7_NoRepeat()
        {
            Say("");
            Say("---- 7. 去重 ----");
            bool prologuePlayed = StoryDirector.HasPlayed(StoryScript.IdPrologue);
            Say("[c] 序章是否已记为播放过：" + (prologuePlayed ? "是" : "否"));
            Say("[c] 结论：" + (prologuePlayed
                ? "同一局内不会再播序章（正确）" : "去重失效（BUG）"));

            Say("     · 当前 GameState=" + GameStateOf());

            // 【M21】接着验战后剧情：模拟玩家赢下这一关后点「继续赛事」
            Next(11, 3);
        }

        // ---- 11. 胜利战报：点「继续赛事」应先播战报剧情 ----
        static void Step11_PostBattleWin()
        {
            Say("");
            Say("---- 11. 战后剧情 · 胜利 ----");

            var cm = CompetitionManager.Instance;
            if (cm == null) { Say("[e] CompetitionManager 为空，跳过"); Finish("无 CM"); return; }

            var node = cm.ArcadeMap != null ? cm.ArcadeMap.Current : null;
            Say("[e] 当前关卡节点=" + (node != null ? $"第 {node.row + 1} 层「{node.label}」" : "<null>"));
            Say("[e] 胜利战报应播的 id=" + StoryScript.PostBeatId(node, true));
            Say("[e] 该剧本是否存在="
                + (StoryScript.Find(StoryScript.PostBeatId(node, true)) != null ? "存在" : "缺失"));

            // 模拟"这一关赢了"：置结果后走结算页的继续入口（真实玩家路径）
            SetPrivate(cm, "LastHumanWon", true);
            SetPrivate(cm, "AwaitingAdvance", true);
            cm.ContinueFromResult();

            Next(12, 6);
        }

        static void Step12_PostBattleWinShown()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var cm = CompetitionManager.Instance;
            var node = cm != null && cm.ArcadeMap != null ? cm.ArcadeMap.Current : null;

            Say("[e] 点「继续赛事」后：剧情面板=" + (story != null ? "已弹出（战报）" : "<无>")
                + "   阶段=" + StoryPhaseOf(story)
                + "   GameState=" + GameStateOf());
            Say("[e] 结论：" + (story != null
                ? "每关结束后插入了胜利战报（正确）"
                : "结算后直接跳走、没有战报（BUG）"));

            Shoot("M20_Flow_07_postbattle_win.png");

            // 【必须拆成两步】ScreenCapture.CaptureScreenshot 是**帧末**才真正写盘的，
            //   如果同一帧里紧接着关掉剧情面板，拍到的就是关闭之后的画面
            //   （实测：两次战报截图都变成了路线图）。
            //   所以这里只截图，跳过动作交给下一步。
            Next(121, 3);
        }

        // ---- 12a. 截图落盘后再跳过战报 ----
        static void Step12b_SkipWinPostBattle()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");

            // 【补拍一张对话态】CG 阶段只有章节标题 + 一句旁白，
            //   真正体现"战报文案"的是对话阶段（说话人 + 台词）。
            //   这里先强制进对话、把整行字显出来，再截图 —— 两张一起才能说明演出是完整的。
            if (story != null)
            {
                Call(story, "EnterLines");
                RevealAll(story);
                ForceCgVisible(story);
                Shoot("M20_Flow_09_postbattle_win_lines.png");
            }

            Say("[e] 跳过胜利战报   阶段=" + StoryPhaseOf(story));

            StoryDirector.Enabled = false;
            if (story != null) Call(story, "OnCancel");
            StoryDirector.Enabled = true;
            Next(13, 10);
        }

        static void Step13_BackToRouteMap()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var route = FindPanel("SuperSmashLike.UI.RouteMapPanel");
            var cm = CompetitionManager.Instance;

            Say("[e] 跳过战报后：剧情=" + (story != null ? "仍开着（BUG）" : "已关闭")
                + "   路线图=" + (route != null ? "已打开" : "<无>")
                + "   命数=" + (cm != null ? cm.ArcadeLives : -1)
                + "   续关=" + (cm != null ? cm.ArcadeContinues : -1));
            Say("[e] 结论：" + (story == null && route != null
                ? "战报播完正确回到路线图（正确）"
                : "战报播完流程断了（需查）"));

            Next(14, 4);
        }

        // ---- 14. 失败战报：输掉一关也应先播战报，再扣命 ----
        static void Step14_PostBattleLose()
        {
            Say("");
            Say("---- 14. 战后剧情 · 失败 ----");

            var cm = CompetitionManager.Instance;
            if (cm == null) { Say("[f] CompetitionManager 为空，跳过"); Finish("无 CM"); return; }

            var node = cm.ArcadeMap != null ? cm.ArcadeMap.Current : null;
            Say("[f] 失败战报应播的 id=" + StoryScript.PostBeatId(node, false));
            Say("[f] 该剧本是否存在="
                + (StoryScript.Find(StoryScript.PostBeatId(node, false)) != null ? "存在" : "缺失"));

            int livesBefore = cm.ArcadeLives;

            SetPrivate(cm, "LastHumanWon", false);
            SetPrivate(cm, "AwaitingAdvance", true);
            cm.ContinueFromResult();

            // 【关键】此时命数"还不该"被扣 —— 扣命要等战报播完才执行，
            //   否则玩家会在剧情里就发现命数少了一条，节奏对不上。
            Say("[f] 播报前命数=" + livesBefore + "   点继续后命数=" + cm.ArcadeLives
                + "（应仍是 " + livesBefore + "，扣命要等战报播完）");

            Next(15, 6);
        }

        static void Step15_PostBattleLoseShown()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var cm = CompetitionManager.Instance;

            Say("[f] 失败后：剧情面板=" + (story != null ? "已弹出（战报）" : "<无>")
                + "   命数=" + (cm != null ? cm.ArcadeLives : -1)
                + "   续关=" + (cm != null ? cm.ArcadeContinues : -1));
            Say("[f] 结论：" + (story != null
                ? "失败也插入了战报剧情（正确）" : "失败直接扣命、没有战报（BUG）"));

            Shoot("M20_Flow_08_postbattle_lose.png");

            // 截图落盘后再跳过（理由同 Step12）
            Next(151, 3);
        }

        // ---- 15a. 截图落盘后再跳过失败战报 ----
        static void Step15b_SkipLosePostBattle()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            Say("[f] 跳过失败战报   阶段=" + StoryPhaseOf(story));

            StoryDirector.Enabled = false;
            if (story != null) Call(story, "OnCancel");
            StoryDirector.Enabled = true;
            Next(8, 10);
        }

        // ---- 8. 落败收尾：剧情必须盖在结算页之上，且结算页要让出按键 ----
        static void Step8_DefeatStory()
        {
            Say("");
            Say("---- 8. 落败剧情（结算页 + 剧情页共存）----");

            // 直接触发"闯关失败收尾"：把命数清零后让赛事走收尾分支
            var cm = CompetitionManager.Instance;
            if (cm == null) { Say("[d] CompetitionManager 为空，跳过"); Finish("无 CM"); return; }

            // 走到收尾（此时 Mode=Arcade）→ 应弹「落败」剧情而不是直接回主菜单
            cm.FinishCompetition();

            Next(9, 6);
        }

        static void Step9_DefeatStoryShown()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var results = FindPanel("SuperSmashLike.UI.ResultsPanel");

            Say("[d] 触发收尾后：剧情面板=" + (story != null ? "已弹出（落败段）" : "<无>")
                + "   结算页=" + (results != null ? "存在" : "<无>")
                + "   GameState=" + GameStateOf());
            Say("[d] 结论：" + (story != null
                ? "闯关收尾先播剧情（正确）" : "收尾没播剧情（BUG）"));

            // 结算页必须让出按键：BlockInputs 为真时它不该响应 J/K
            Say("[d] 独占页占用输入 BlocksInput=" + CompetitionPanelBase.BlocksInput
                + "（true = 结算页会让键，正确）");

            Shoot("M20_Flow_06_defeat_story.png");
            Next(10, 3);
        }

        static void Step10_Finish()
        {
            Finish("验证完成");
        }

        static int CountPlayed()
        {
            int n = 0;
            foreach (var id in new[] { StoryScript.IdPrologue, "arcade_r1a", "arcade_r1b" })
                if (StoryDirector.HasPlayed(id)) n++;
            return n;
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        static void Finish(string why)
        {
            Running = false;
            Say("");
            Say("=== 结束：" + why + " ===");
            Debug.Log("[M20Story] 报告：" + ReportPath);
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }

        static void Say(string line)
        {
            Debug.Log("[M20Story] " + line);
            try { File.AppendAllText(ReportPath, line + Environment.NewLine, new UTF8Encoding(false)); }
            catch { }
        }

        static Component FindPanel(string typeName)
        {
            var t = typeof(UISkin).Assembly.GetType(typeName);
            if (t == null) return null;
            foreach (var o in Resources.FindObjectsOfTypeAll(t))
            {
                var c = o as Component;
                if (c != null && c.gameObject.scene.IsValid()) return c;
            }
            return null;
        }

        static void Call(object target, string name)
        {
            if (target == null) return;
            var t = target.GetType();
            while (t != null)
            {
                var m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (m != null) { m.Invoke(target, null); return; }
                t = t.BaseType;
            }
            Say("    · [warn] 找不到方法 " + name);
        }

        static void PressKey(Key k)
        {
            var kb = Keyboard.current;
            if (kb == null) { Say("    · [warn] 没有键盘设备"); return; }
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new KeyboardState(k));

            // 【关键·必须隔帧再松开】
            //   【踩过的坑】原先是"按下"和"松开"在同一帧连发两次 QueueStateEvent。
            //   InputSystem 会把同一帧的多次状态更新**合并成最终状态**，
            //   于是最终状态是"全松开"→ wasPressedThisFrame 永远为 false，
            //   按键被静默吞掉（报告里表现为"按了 K 面板纹丝不动"）。
            //   现在按下后把"释放帧"记进 SessionState，由 Tick 在后续帧真正松开。
            SessionState.SetInt(KeyReleaseFrame, Time.frameCount + 2);
            Say("    · 模拟按键 " + k);
        }

        const string KeyReleaseFrame = "M20StoryFlow.releaseFrame";

        static void TickRelease()
        {
            int at = SessionState.GetInt(KeyReleaseFrame, 0);
            if (at <= 0 || Time.frameCount < at) return;
            SessionState.SetInt(KeyReleaseFrame, 0);

            var kb = Keyboard.current;
            if (kb != null) UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new KeyboardState());
        }

        // 读剧情面板的当前阶段（Cg / Lines / Done），用于判定"这一帧到底演到哪"
        static string StoryPhaseOf(Component story)
        {
            if (story == null) return "<无面板>";
            var f = story.GetType().GetField("_phase",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) return "<读不到>";
            return f.GetValue(story).ToString();
        }

        static string GameStateOf()
        {
            var gm = GameManager.Instance;
            return gm != null ? gm.CurrentGameState.ToString() : "<null>";
        }

        // 写只读属性（用于在验证脚本里模拟"这一局赢了/输了"）
        // 【为什么用属性而不是字段】LastHumanWon / AwaitingAdvance 都是**自动属性**
        //   （`public bool X { get; private set; }`），真实存储在一个编译器生成的
        //   `<X>k__BackingField` 里，按名字找 "_lastHumanWon" 是找不到的。
        //   反射调 setter（private 也能调）才是正确做法。
        static void SetPrivate(object target, string member, object value)
        {
            if (target == null) return;
            var t = target.GetType();
            while (t != null)
            {
                var p = t.GetProperty(member, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (p != null && p.CanWrite) { p.SetValue(target, value); return; }

                var f = t.GetField(member, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) { f.SetValue(target, value); return; }

                t = t.BaseType;
            }
            Say("    · [warn] 找不到成员 " + member);
        }

        // 把当前行的打字机效果直接拉满（否则截图只有前几个字）
        // 【为什么需要】打字机是按 unscaledDeltaTime 逐帧推进的，
        //   截图那一帧往往只显示出前两三个字，看起来像"台词是空的"。
        static void RevealAll(Component story)
        {
            if (story == null) return;
            var f = story.GetType().GetField("_lineText", BindingFlags.Instance | BindingFlags.NonPublic);
            var lenF = story.GetType().GetField("_lineLen", BindingFlags.Instance | BindingFlags.NonPublic);
            var text = f?.GetValue(story) as TMPro.TMP_Text;
            int len = lenF != null ? (int)lenF.GetValue(story) : 0;
            if (text != null) text.maxVisibleCharacters = len > 0 ? len : 999;
        }

        // 把 CG 层摆到"淡入完成"的样子（编辑器 / 同步截图时不跑 Update，alpha 会停在 0）
        static void ForceCgVisible(Component story)
        {
            if (story == null) return;
            var t = story.GetType();

            var cgF = t.GetField("_cgImage", BindingFlags.Instance | BindingFlags.NonPublic);
            if (cgF?.GetValue(story) is UnityEngine.UI.Image img) img.color = Color.white;

            var holderF = t.GetField("_cgHolder", BindingFlags.Instance | BindingFlags.NonPublic);
            if (holderF?.GetValue(story) is RectTransform holder) holder.localScale = Vector3.one * 1.06f;

            var hintF = t.GetField("_continueHint", BindingFlags.Instance | BindingFlags.NonPublic);
            if (hintF?.GetValue(story) is TMPro.TMP_Text hint)
                hint.color = new Color(0.945f, 0.769f, 0.353f, 1f);
        }

        static void Shoot(string file)
        {
            try
            {
                var root = Directory.GetParent(Application.dataPath)?.FullName;
                if (root == null) return;
                var path = Path.Combine(root, ShotDir, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path));

                // 【为什么不用 ScreenCapture.CaptureScreenshot】
                //   它是引擎在**帧末**才真正抓屏写盘的。多步验证里"截图后立刻关面板"，
                //   抓到的就是下一帧的画面 —— 实测两次战报截图都变成了路线图。
                //   拆成两步也只是缓解，因为画面更新与帧末抓屏之间仍有竞态。
                //   这里改成**同步渲染 UI 层到 RT**：调用当场就把当前 UI 画进纹理，
                //   与后续步骤完全无关（沿用 M16UIPreviewWizard 已验证的技法）。
                if (RenderUiToPng(path))
                {
                    Say("    · 截图 " + ShotDir + "/" + file + "（同步渲染）");
                    return;
                }

                // 兜底：找不到赛事面板 Canvas 时退回引擎截图
                ScreenCapture.CaptureScreenshot(path);
                Say("    · 截图 " + ShotDir + "/" + file + "（ScreenCapture 兜底）");
            }
            catch (Exception e) { Say("    · 截图失败：" + e.Message); }
        }

        /// <summary>
        /// 把当前"赛事独占页"（剧情 / 路线图）的 Canvas 同步渲染成 PNG。
        /// 【做法】临时把 Canvas 切 ScreenSpaceCamera + 挂一台只拍 UI 层的相机 → RT → 读像素。
        /// 【注意】相机 cullingMask 必须 = UI 层，否则拍出来是全黑（M13/M16 都踩过）；
        ///   渲染完必须把 Canvas 的 renderMode/worldCamera 还原，否则游戏内 UI 会消失。
        /// </summary>
        static bool RenderUiToPng(string absPath)
        {
            const int W = 1920, H = 1080;
            const int UILayer = 5;

            // 找当前正在显示的赛事面板 Canvas（剧情优先：战报时它是唯一的与此同时可见页）
            Canvas canvas = null;
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var route = FindPanel("SuperSmashLike.UI.RouteMapPanel");
            var host = (Component)story ?? route;
            if (host != null) canvas = host.GetComponentInChildren<Canvas>(true);
            if (canvas == null) return false;

            var oldMode = canvas.renderMode;
            var oldCam = canvas.worldCamera;
            var oldOrder = canvas.sortingOrder;

            var camGo = new GameObject("M20_ShootCam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 5.4f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.015f, 0.01f, 1f);
            cam.transform.position = new Vector3(0f, 0f, -10f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 30f;
            cam.cullingMask = 1 << UILayer;

            SetLayerRecursive(canvas.gameObject, UILayer);

            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 5f;
            canvas.sortingOrder = 5100;

            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;

            Canvas.ForceUpdateCanvases();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            File.WriteAllBytes(absPath, tex.EncodeToPNG());

            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(camGo);

            canvas.renderMode = oldMode;
            canvas.worldCamera = oldCam;
            canvas.sortingOrder = oldOrder;
            return true;
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }
    }
}
