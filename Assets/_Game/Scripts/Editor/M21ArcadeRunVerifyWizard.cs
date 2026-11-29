using System;
using System.IO;
using System.Reflection;
using System.Text;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEngine;

// ============================================================================
// M21ArcadeRunVerifyWizard.cs —— 冒险模式"整局跑通"结构验证
// ----------------------------------------------------------------------------
// 【要回答的问题】
//   主人反馈"赢了两局就退出了"，并问"剧情模式有几关"。
//   这两个问题都不能靠读代码猜，必须跑一遍真实流程数出来：
//     · 实际会打几场？
//     · 第几场之后赛事被结束（Mode → None）？
//     · 有没有哪一层被跳过 / 重复？
//
// 【做法·为什么可以同步跑完】
//   本向导先把 StoryDirector.Enabled 关掉 —— 剧情是**人机交互**（等玩家按 J/K），
//   而这里要验的是**关卡推进的结构**（几层、几条路、何时收尾）。
//   关掉剧情后整条链路（路线图 ConfirmGo → StartArcadeNode → GoBattle →
//   结算继续 → AdvanceAfterMatch）全是同步调用，一次 Tick 就能跑完一整局，
//   不需要等帧、不会有时序假象。
//   【注意】剧情是否真的插入由 M20StoryFlowVerifyWizard 单独验，两边互不替代。
//
// 使用：菜单 SuperSmashLike/50. Verify Full Arcade Run (M21)
//   报告：G:/OpenCode/UnityClientDev/_m20_check/arcade_run_report.txt
// ============================================================================
namespace SuperSmashLike.EditorTools
{
    public static class M21ArcadeRunVerifyWizard
    {
        const string KeyRunning = "M21Run.running";
        const string KeyStep = "M21Run.step";
        const string KeyWait = "M21Run.waitFrame";

        static readonly string ReportPath =
            "G:/OpenCode/UnityClientDev/_m20_check/arcade_run_report.txt";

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

        [InitializeOnLoadMethod]
        static void Init()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        [MenuItem("SuperSmashLike/50. Verify Full Arcade Run (M21)", false, 50)]
        public static void Run()
        {
            if (Running) { Debug.LogWarning("[M21Run] 已在运行"); return; }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath,
                    "=== 冒险模式整局结构验证 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===\n",
                    new UTF8Encoding(false));
            }
            catch (Exception e) { Debug.LogWarning("[M21Run] 报告创建失败：" + e.Message); }

            Running = true;
            Step = 0;
            WaitFrame = 0;

            if (!EditorApplication.isPlaying)
            {
                Say("请求进入 Play 模式");
                EditorApplication.isPlaying = true;
            }
        }

        static void Tick()
        {
            if (!Running) return;
            if (!EditorApplication.isPlaying) return;
            if (Time.frameCount < WaitFrame) return;

            try
            {
                switch (Step)
                {
                    case 0:
                        Step0_Prepare();
                        break;
                    case 1:
                        Step1_WalkWinPath();
                        break;
                    case 2:
                        Step2_WalkLosePath();
                        break;
                    default:
                        Finish("验证完成");
                        break;
                }
            }
            catch (Exception e)
            {
                Say("[FAIL] 第 " + Step + " 步异常：" + e);
                Finish("异常中止");
            }
        }

        // ---- 0. 关掉剧情、打开冒险面板（剧情另有专项验证）----
        static void Step0_Prepare()
        {
            // 【关键】关剧情才能同步跑完整局，见文件头说明
            StoryDirector.Enabled = false;

            ArcadePanel.Show();
            Next(1, 4);
        }

        // ---- 1. 全程走"每场都赢"的路径，数一共打几场 ----
        static void Step1_WalkWinPath()
        {
            Say("");
            Say("========== 路径 A：每场都赢 ==========");

            var arcade = FindPanel("SuperSmashLike.UI.ArcadePanel");
            if (arcade == null) { Say("[A] 冒险面板没打开，中止"); Finish("无面板"); return; }
            Call(arcade, "StartArcade");

            RunPath(expectWin: true);

            Next(2, 4);
        }

        // ---- 2. 再跑一遍"每场都输"的路径（看扣命与续关是否正确收尾）----
        static void Step2_WalkLosePath()
        {
            Say("");
            Say("========== 路径 B：每场都输 ==========");

            // 收掉可能残留的面板 / 赛事，从干净状态重开一局
            Cleanup();
            StoryDirector.Enabled = false;

            ArcadePanel.Show();
            var arcade = FindPanel("SuperSmashLike.UI.ArcadePanel");
            if (arcade != null) Call(arcade, "StartArcade");

            RunPath(expectWin: false);

            Next(9, 4);
        }

        // ==================================================================
        // 核心：驱动一整局
        // ==================================================================

        static void RunPath(bool expectWin)
        {
            var cm = CompetitionManager.Instance;
            if (cm == null) { Say("  CompetitionManager 为空"); return; }

            Say($"  起始：层数={cm.ArcadeMap?.RowCount}  命数={cm.ArcadeLives}  续关={cm.ArcadeContinues}");
            Say($"  地图节点总数={cm.ArcadeMap?.Nodes.Count}");

            int battle = 0;
            string prevLabel = "";

            for (int guard = 0; guard < 30; guard++)
            {
                // 每轮开始都应停在路线图上（第一轮由 StartArcade 打开）
                var route = FindPanel("SuperSmashLike.UI.RouteMapPanel");
                if (route == null)
                {
                    Say($"  #{guard} 路线图不在 → 流程终止（Mode={cm.Mode}）");
                    break;
                }

                var map = cm.ArcadeMap;
                var choices = map != null ? map.NextChoices() : null;
                if (choices == null || choices.Count == 0)
                {
                    Say($"  #{guard} 当前节点无候选（IsFinished={map?.IsFinished}）→ 流程终止");
                    break;
                }

                var node = choices[0];
                battle++;

                int livesBefore = cm.ArcadeLives;
                int contBefore = cm.ArcadeContinues;

                Say($"  第 {battle} 场：第 {node.row + 1} 层「{node.label}」  剧本={node.storyKey}"
                    + (prevLabel == node.label ? "  ★与上一场重复" : "")
                    + $"   开打前 命数={livesBefore} 续关={contBefore}");
                prevLabel = node.label;

                // 玩家点「前进」：推地图 + 开打
                Call(route, "ConfirmGo");

                // 【关键·走真实入口】不能只伪造 LastHumanWon —— 那样会绕过 RecordArcade，
                //   把"胜负处理"整段跳过，从而看不到真实的扣命/计分逻辑。
                //   这里直接触发比赛结束事件（OnMatchOver），和真实战斗结束时完全同一条代码路径。
                int winnerId = expectWin ? 0 : 1;
                TriggerMatchOver(cm, winnerId);

                Say($"      赛后：命数={cm.ArcadeLives}（变化 {cm.ArcadeLives - livesBefore:+#;-#;0}）"
                    + $"   续关={cm.ArcadeContinues}   AwaitingAdvance={cm.AwaitingAdvance}");

                if (!cm.AwaitingAdvance)
                {
                    Say($"      ! 赛后 AwaitingAdvance=false，结算页「继续赛事」将无法推进（流程卡死）");
                }

                cm.ContinueFromResult();

                if (cm.Mode == CompetitionMode.None)
                {
                    Say($"  → 第 {battle} 场之后赛事结束（Mode=None，回主菜单）");
                    break;
                }
            }

            Say($"  【结论】本路径实际战斗 {battle} 场");

            var fm = cm.ArcadeMap;
            if (fm != null)
            {
                var sb = new StringBuilder();
                sb.Append("  最终地图：");
                foreach (var n in fm.Nodes)
                    sb.Append($"[{n.row + 1}层 {n.label}{(n.visited ? "✓" : "")}] ");
                Say(sb.ToString());
            }

            Cleanup();
        }

        // 触发"比赛结束"事件（等价于真实打完一局）
        // 【为什么用反射调私有方法】OnMatchOver 是 MatchManager.OnGameOver 的订阅者，
        //   真实流程由事件触发。这里没有真打完一局，直接调用同一个方法体，
        //   保证 RecordArcade（计分 / 扣命 / 评级）真正执行，而不是被绕过。
        static void TriggerMatchOver(CompetitionManager cm, int winnerId)
        {
            var m = typeof(CompetitionManager).GetMethod("OnMatchOver",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (m == null) { Say("      [warn] 找不到 OnMatchOver"); return; }
            m.Invoke(cm, new object[] { winnerId });
        }

        // ==================================================================
        // 工具
        // ==================================================================

        static void Cleanup()
        {
            // 关掉残留的赛事面板
            foreach (var name in new[]
            {
                "SuperSmashLike.UI.RouteMapPanel",
                "SuperSmashLike.UI.StoryPanel",
                "SuperSmashLike.UI.ArcadePanel",
            })
            {
                var p = FindPanel(name);
                if (p != null)
                {
                    var m = p.GetType().GetMethod("ClosePanel",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    m?.Invoke(p, null);
                }
            }

            var cm = CompetitionManager.Instance;
            if (cm != null && cm.Mode != CompetitionMode.None) cm.Abort();
            StoryDirector.Reset();
        }

        static void Finish(string why)
        {
            Running = false;
            StoryDirector.Enabled = true;   // 还原开关，别把工程留在"剧情关闭"状态
            Say("");
            Say("=== 结束：" + why + " ===");
            Debug.Log("[M21Run] 报告：" + ReportPath);
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }

        static void Next(int step, int waitFrames)
        {
            Step = step;
            WaitFrame = Time.frameCount + waitFrames;
        }

        static void Say(string line)
        {
            Debug.Log("[M21Run] " + line);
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
    }
}
