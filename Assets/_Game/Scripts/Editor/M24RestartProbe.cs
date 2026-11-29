using System;
using System.Collections;
using System.Reflection;
using System.Text;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using SuperSmashLike.Managers;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEngine;

// ============================================================================
// M24RestartProbe.cs —— 极简、无状态机的重启探针
// ----------------------------------------------------------------------------
// 【为什么再写一个】前一个 M24 向导用"多步状态机 + 定时推进"来编排流程，
//   结果验证脚本自身的时序问题（每帧重入、Step 推进过早、SkipStory 触发旧回调）
//   与产品代码的问题混在一起，排查方向被带偏了好几轮。
//   这个探针只有一个协程，按"等条件成立"线性推进，不做 Step 编号，
//   每条断言都打印当时的现场值 —— 目的是把产品行为与验证脚手架彻底分开。
//
// 流程（全部是真实业务入口）：
//   1. 开冒险 → 选人 → 章节面板 → 开始闯关 → 路线图 → 选节点 → 进 Battle
//   2. 等比赛真正开始（IsMatchActive = true）
//   3. 弄脏 P1 伤害 → 调 RestartCurrentRun()（= 暂停菜单「重新开始」）
//   4. 等回到章节面板 → 再点开始闯关 → 路线图 → 选节点 → 进 Battle
//   5. 等比赛真正开始，检查伤害是否为 0、层数是否为 0
//
// 使用：菜单 SuperSmashLike/55. Probe Restart Reset (M24)
//   报告：G:/OpenCode/UnityClientDev/_m24_check/restart_probe_report.txt
// ============================================================================
namespace SuperSmashLike.EditorTools
{
    public static class M24RestartProbe
    {
        const string KeyRun = "M24Probe.running";

        static readonly string ReportPath =
            "G:/OpenCode/UnityClientDev/_m24_check/restart_probe_report.txt";

        static bool Running
        {
            get => SessionState.GetBool(KeyRun, false);
            set => SessionState.SetBool(KeyRun, value);
        }

        static readonly StringBuilder _sb = new StringBuilder();
        static int _ok, _fail;

        [MenuItem("SuperSmashLike/55. Probe Restart Reset (M24)", false, 55)]
        public static void Run()
        {
            SessionState.EraseBool(KeyRun);

            _sb.Clear();
            _ok = 0; _fail = 0;
            Log("=== 重开重置探针 " + DateTime.Now.ToString("HH:mm:ss") + " ===");

            Running = true;

            if (!EditorApplication.isPlaying)
            {
                Log("进入 Play…");
                EditorApplication.isPlaying = true;
            }

            EditorApplication.update -= Boot;
            EditorApplication.update += Boot;
        }

        static void Boot()
        {
            if (!Running) return;
            if (!EditorApplication.isPlaying) return;
            if (GameManager.Instance == null) return;

            EditorApplication.update -= Boot;

            // 【要点】必须挂在 GameManager（常驻对象）上跑协程，
            //   不能用 static 的 EditorApplication.update 手写等待 —— 那样拿不到 yield。
            GameManager.Instance.StartCoroutine(Flow());
        }

        static IEnumerator Flow()
        {
            var cm = CompetitionManager.EnsureInstance();
            if (cm == null) { Fail("CompetitionManager 不可用"); yield break; }

            // ---------- 阶段 1：开一局冒险 ----------
            Log("");
            Log("[1] 开启冒险：选人 → 章节面板 → 开始闯关");
            cm.OpenCharacterSelectForArcade();
            yield return Wait(0.8f);

            var gm = GameManager.Instance;
            if (gm.CurrentGameState == GameState.CharacterSelect)
            {
                cm.ResolveSelectionFollowUp();
                yield return Wait(0.8f);
            }

            // 开始闯关（弹出序章剧情）
            var panel = UnityEngine.Object.FindObjectOfType<ArcadePanel>(true);
            if (panel != null)
            {
                CallPrivate(panel, "StartArcade");
                yield return Wait(0.5f);
            }

            // 跳过剧情（剧情会拦流程），直到路线图出现
            yield return SkipStoryUntil<RouteMapPanel>(8f);

            // ---------- 阶段 2：选节点开打 ----------
            Log("[2] 路线图确认第一个节点 → 进战斗");
            yield return ConfirmNodeToBattle();

            Log($"[2] 进战斗：state={gm.CurrentGameState} " +
                $"IsMatchActive={MM?.IsMatchActive} coroutine={HasCoroutine()}");

            // ---------- 阶段 3：等比赛真正开始 ----------
            Log("[3] 等倒计时跑完（IsMatchActive 变 true，最多 15 秒）…");
            float t = 0f;
            while (MM != null && !MM.IsMatchActive && t < 15f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }

            if (MM == null || !MM.IsMatchActive)
            {
                Log($"    !! 超时：state={gm.CurrentGameState} IsMatchActive={MM?.IsMatchActive} " +
                    $"_matchStarted={GetField<bool>(MM, "_matchStarted")} coroutine={HasCoroutine()}");
                Fail("首次进战斗后比赛没有开始");
                yield break;
            }

            Log($"    比赛已开始（耗时 {t:0.0}s）");
            Ok("首次进战斗后比赛正常开始");

            // ---------- 阶段 4：弄脏 → 重开 ----------
            var f1 = gm.ActivePlayers.Count > 0 ? gm.ActivePlayers[0] : null;
            if (f1 == null) { Fail("场上无斗士"); yield break; }

            DirtyDamage(f1, 73f);
            float dirtyHp = f1.CurrentDamage;
            Log($"[4] 弄脏：P1 伤害 = {dirtyHp:0.0}%，赛事层 = {cm.ArcadeIndex}，分数 = {cm.ArcadeScore}");
            Ok("弄脏生效", dirtyHp > 1f);

            Log("[4] 调用 RestartCurrentRun()（= 暂停菜单「重新开始」）");
            bool restarted = cm.RestartCurrentRun();
            Ok("RestartCurrentRun 返回 true", restarted);

            yield return Wait(0.6f);

            Log($"    重开后：state={gm.CurrentGameState} Mode={cm.Mode} 层={cm.ArcadeIndex} " +
                $"分数={cm.ArcadeScore} _matchStarted={GetField<bool>(MM, "_matchStarted")}");

            Ok("重开后赛事层数归零", cm.ArcadeIndex == 0);
            Ok("重开后赛事分数归零", cm.ArcadeScore == 0);
            Ok("重开后 MatchManager._matchStarted 复位", !GetField<bool>(MM, "_matchStarted"));

            // ---------- 阶段 5：再进去玩一次 ----------
            Log("[5] 重开后再次开始闯关 → 选节点 → 进战斗");

            var panel2 = UnityEngine.Object.FindObjectOfType<ArcadePanel>(true);
            if (panel2 == null)
            {
                Fail("重开后没有回到冒险章节面板（ArcadePanel 不存在）");
                yield break;
            }
            Ok("重开后回到冒险章节面板");

            CallPrivate(panel2, "StartArcade");
            yield return Wait(0.5f);
            yield return SkipStoryUntil<RouteMapPanel>(8f);
            yield return ConfirmNodeToBattle();

            Log($"[5] 再进战斗：state={gm.CurrentGameState} IsMatchActive={MM?.IsMatchActive} " +
                $"coroutine={HasCoroutine()}");

            // ---------- 阶段 6：等比赛开始，检查是否真的重置 ----------
            Log("[6] 等比赛真正开始（最多 15 秒）…");
            t = 0f;
            while (MM != null && !MM.IsMatchActive && t < 15f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }

            var f2 = gm.ActivePlayers.Count > 0 ? gm.ActivePlayers[0] : null;
            float hpAfter = f2 != null ? f2.CurrentDamage : -1f;

            Log("");
            Log("---------- 最终现场 ----------");
            Log($"  state={gm.CurrentGameState}  IsMatchActive={MM?.IsMatchActive}  " +
                $"_matchStarted={GetField<bool>(MM, "_matchStarted")}  coroutine={HasCoroutine()}");
            Log($"  P1 伤害={hpAfter:0.0}%（重开前 {dirtyHp:0.0}%）");
            Log($"  赛事层={cm.ArcadeIndex}  分数={cm.ArcadeScore}  命={cm.ArcadeLives}");

            Ok("重开后比赛真正开始（IsMatchActive = true）", MM != null && MM.IsMatchActive);
            Ok("重开后 P1 伤害已归零（不是上一局残余）", hpAfter >= 0f && hpAfter < 0.01f);
            // 【判据说明】重开后玩家又选了第一个节点，ArcadeIndex 会记为该节点所在层（=1），
            //   这是正常业务行为，不能断言为 0。真正要证明"没沿用上一局"的是：
            //   分数从 0 起算、命数满值、伤害归零。
            Ok("重开后赛事分数从 0 起算", cm.ArcadeScore == 0);
            Ok("重开后命数为满值 3", cm.ArcadeLives == 3);

            Finish();
        }

        // ------------------------------------------------------------------
        // 子流程
        // ------------------------------------------------------------------

        // 反复跳过剧情，直到目标面板出现或超时
        static IEnumerator SkipStoryUntil<T>(float timeout) where T : Component
        {
            float t = 0f;
            while (t < timeout)
            {
                SkipStory();
                if (UnityEngine.Object.FindObjectOfType<T>(true) != null) yield break;
                if (GameManager.Instance.CurrentGameState == GameState.Battle) yield break;
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            Log("    (跳过剧情超时，继续)");
        }

        // 在路线图上按"前进"，直到真的进 Battle
        static IEnumerator ConfirmNodeToBattle()
        {
            float t = 0f;
            while (t < 12f)
            {
                SkipStory();

                if (GameManager.Instance.CurrentGameState == GameState.Battle) yield break;

                var route = UnityEngine.Object.FindObjectOfType<RouteMapPanel>(true);
                if (route != null) CallPrivate(route, "ConfirmGo");

                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        static void SkipStory()
        {
            var stories = UnityEngine.Object.FindObjectsOfType<StoryPanel>(true);
            foreach (var s in stories)
                if (s != null) CallPrivate(s, "Finish");
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        static MatchManager MM => MatchManager.Instance;

        static bool HasCoroutine()
        {
            var mm = MM;
            if (mm == null) return false;
            var f = mm.GetType().GetField("matchCoroutine", BindingFlags.Instance | BindingFlags.NonPublic);
            return f != null && f.GetValue(mm) != null;
        }

        static T GetField<T>(object o, string name)
        {
            if (o == null) return default;
            var f = o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return f == null ? default : (T)f.GetValue(o);
        }

        static void DirtyDamage(object fighter, float percent)
        {
            if (fighter == null) return;
            var t = fighter.GetType();
            var f = t.GetField("<CurrentDamage>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (f == null)
                foreach (var c in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                    if (c.Name.Contains("CurrentDamage")) { f = c; break; }
            f?.SetValue(fighter, percent);
        }

        static void CallPrivate(object o, string name, params object[] args)
        {
            if (o == null) return;
            var t = o.GetType();
            while (t != null)
            {
                var m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (m != null)
                {
                    try { m.Invoke(o, args); }
                    catch (Exception e) { Log("    (调用 " + name + " 异常：" + e.InnerException?.Message + ")"); }
                    return;
                }
                t = t.BaseType;
            }
        }

        static IEnumerator Wait(float s)
        {
            float t = 0f;
            while (t < s) { t += Time.unscaledDeltaTime; yield return null; }
        }

        static void Ok(string what, bool cond = true) => Expect(what, cond);

        static void Ok(string what) => Expect(what, true);

        static void Expect(string what, bool cond)
        {
            if (cond) { _ok++; Log("  OK   " + what); }
            else { _fail++; Log("  FAIL " + what); }
        }

        static void Fail(string what) { _fail++; Log("  FAIL " + what); }

        static void Log(string s)
        {
            _sb.AppendLine(s);
            Debug.Log("[M24Probe] " + s);
        }

        static void Finish()
        {
            Log("");
            Log($"===== 探针结果：OK {_ok} / FAIL {_fail} =====");

            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ReportPath));
                System.IO.File.WriteAllText(ReportPath, _sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[M24Probe] 报告已写入 " + ReportPath);
            }
            catch (Exception e) { Debug.LogWarning("[M24Probe] 报告写入失败：" + e.Message); }

            Running = false;
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }
    }
}
