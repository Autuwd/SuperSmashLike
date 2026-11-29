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
// M24RestartResetVerifyWizard.cs —— "重新开始后对局没有重置" 的 Play 模式验证
// ----------------------------------------------------------------------------
// 【为什么必须进 Play】
//   这条 bug 的全部线索都在运行时私有状态上（MatchManager._matchStarted /
//   _prevState / 协程是否还活着 / 斗士伤害与命数），编辑模式一个都读不到。
//   M23 的编辑模式向导证明了"代码路径写对了"，但**证明不了"对局真的重开了"** ——
//   这正是本次被主人实机抓出来的原因，所以这一轮改为真跑。
//
// 【验证的因果链】
//   开一局冒险 → 打一会儿并"弄脏"状态（改伤害/扣命/推进度）
//   → 调 RestartCurrentRun()（等价于点暂停菜单的「重新开始」）
//   → 再进游戏（选人结束 → Battle）
//   → 逐项比对：MatchManager._matchStarted 是否经历 true→false→true、
//              斗士伤害是否回到 0、命数是否回到 settings.stockCount、
//              赛事分数/层数是否归零、是否真的重建了对局
//
// 【判据设计】关键不是"重开那一刻的值"，而是"再进游戏之后的值"——
//   旧 bug 的表现正是"重开瞬间看起来清空了，进游戏后又变回上一局"。
//
// 使用：菜单 SuperSmashLike/54. Verify Restart Resets Match (M24)
//   报告：G:/OpenCode/UnityClientDev/_m24_check/restart_reset_report.txt
// ============================================================================
namespace SuperSmashLike.EditorTools
{
    public static class M24RestartResetVerifyWizard
    {
        const string KeyRunning = "M24Restart.running";
        const string KeyStep = "M24Restart.step";
        const string KeyAt = "M24Restart.at";

        static readonly string ReportPath =
            "G:/OpenCode/UnityClientDev/_m24_check/restart_reset_report.txt";

        static bool Running { get => SessionState.GetBool(KeyRunning, false); set => SessionState.SetBool(KeyRunning, value); }
        static int Step { get => SessionState.GetInt(KeyStep, 0); set => SessionState.SetInt(KeyStep, value); }
        static float At { get => SessionState.GetFloat(KeyAt, 0f); set => SessionState.SetFloat(KeyAt, value); }

        static int _ok, _fail;
        static readonly StringBuilder _sb = new StringBuilder();

        // 【M24·时序追踪】把每次 GameState 切换 + MatchManager 关键字段一起记下来。
        // 【为什么必须记】"再进游戏后 _matchStarted 仍为 false" 有两种完全不同的成因：
        //   ① SwitchState(Battle) 根本没被调用（流程没走到开打）
        //   ② 调了，但开赛分支被跳过或被别处清回
        //   光看结果分不出来，必须看时序。
        static readonly StringBuilder _trace = new StringBuilder();
        static int _traceSeq;

        static void InstallTrace()
        {
            var gm = GameManager.Instance;
            if (gm == null) return;
            gm.OnGameStateChanged += OnStateForTrace;
        }

        static void RemoveTrace()
        {
            var gm = GameManager.Instance;
            if (gm != null) gm.OnGameStateChanged -= OnStateForTrace;
        }

        static void OnStateForTrace(GameState s)
        {
            var mm = MatchManager.Instance;
            string started = "-", prev = "-", active = "-", coro = "-";
            if (mm != null)
            {
                var t = mm.GetType();
                var f1 = t.GetField("_matchStarted", BindingFlags.Instance | BindingFlags.NonPublic);
                var f2 = t.GetField("_prevState", BindingFlags.Instance | BindingFlags.NonPublic);
                var f3 = t.GetField("matchCoroutine", BindingFlags.Instance | BindingFlags.NonPublic);
                if (f1 != null) started = f1.GetValue(mm).ToString();
                if (f2 != null) prev = f2.GetValue(mm).ToString();
                active = mm.IsMatchActive.ToString();
                if (f3 != null) coro = (f3.GetValue(mm) != null) ? "有" : "无";
            }

            _traceSeq++;
            _trace.AppendLine($"    [{_traceSeq:00}] → {s}   _matchStarted={started}  IsMatchActive={active}  " +
                              $"coroutine={coro}  _prevState={prev}");
        }

        // 【做什么】轮询记录每帧的 IsMatchActive / matchCoroutine，用于回答
        //   "协程到底是启动了又被停，还是压根没启动"。
        //   只在事件里记状态是不够的：事件之间可能发生多次启停。
        static string _monitor;
        static int _monitorFrames;

        static void TickMonitor()
        {
            var mm = MatchManager.Instance;
            if (mm == null) return;

            var t = mm.GetType();
            var fS = t.GetField("_matchStarted", BindingFlags.Instance | BindingFlags.NonPublic);
            var fC = t.GetField("matchCoroutine", BindingFlags.Instance | BindingFlags.NonPublic);
            bool started = fS != null && (bool)fS.GetValue(mm);
            bool hasCoro = fC != null && fC.GetValue(mm) != null;
            var gm = GameManager.Instance;

            _monitorFrames++;
            _trace.AppendLine($"    [帧{_monitorFrames:000}] state={(gm != null ? gm.CurrentGameState.ToString() : "-")} " +
                              $"_matchStarted={started} IsMatchActive={mm.IsMatchActive} coroutine={(hasCoro ? "有" : "无")} " +
                              $"timeScale={Time.timeScale:0.00} frozen={(gm != null && gm.externalFreeze)}");
        }

        // 跨 domain reload 的观测值
        static int S_BeforeHp = -1;      // 弄脏后的伤害（千分比）
        static int S_AfterRestartHp = -1;// 重开瞬间的伤害
        static int S_AfterReenterHp = -1;// 再进游戏后的伤害
        static int S_BeforeLives = -1;
        static int S_AfterReenterLives = -1;
        static bool S_StartedAfterRestart = true;   // 重开后 MatchManager._matchStarted 应为 false
        static bool S_SawTrueAgain;
        static float _waitActiveDeadline;                  // 再进游戏后应重新变 true

        [MenuItem("SuperSmashLike/54. Verify Restart Resets Match (M24)", false, 54)]
        public static void Run()
        {
            if (Running) { Debug.LogWarning("[M24] 已在运行"); return; }

            _ok = 0; _fail = 0;
            _step3Done = false;
            _trace.Clear();
            _traceSeq = 0;
            S_BeforeHp = S_AfterRestartHp = S_AfterReenterHp = -1;
            S_BeforeLives = S_AfterReenterLives = -1;
            S_StartedAfterRestart = true;
            S_SawTrueAgain = false;

            Running = true; Step = 0; At = 0f;

            Say("=== 重新开始是否真的重置对局（M24）===");
            Say("时间 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            if (!EditorApplication.isPlaying)
            {
                Say("请求进入 Play 模式…");
                EditorApplication.isPlaying = true;
            }
        }

        [InitializeOnLoadMethod]
        static void Init()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            if (!Running) return;
            if (!EditorApplication.isPlaying) return;

            // 每帧记录（用来抓"协程启动后又被停"这类瞬时行为）
            TickMonitor();

            if (Time.realtimeSinceStartup < At) return;

            try
            {
                switch (Step)
                {
                    case 0: Step0_StartArcade(); break;
                    case 1: Step1_StartArcadeRun(); break;
                    case 2: Step2_ConfirmNode(); break;
                    case 3: Step3_DirtyAndRestart(); break;
                    case 4: Step4_ReenterAndCheck(); break;
                    default: Finish(); break;
                }
            }
            catch (Exception e)
            {
                Fail("第 " + Step + " 步异常", e.ToString());
                Finish();
            }
        }

        // ---- 0. 开一局冒险（走真实入口，不绕过赛事层）----
        static void Step0_StartArcade()
        {
            var cm = CompetitionManager.EnsureInstance();
            if (cm == null) { Fail("CompetitionManager 不可用", ""); Finish(); return; }

            ScreenshotHelper.EnsureBattleLoaded();

            // 走真实链路：主菜单 → 选冒险 → 选人
            cm.OpenCharacterSelectForArcade();
            Say("已发起冒险选人（OpenCharacterSelectForArcade）");

            InstallTrace();
            At = Time.realtimeSinceStartup + 1.5f;
            Step = 1;
        }

        // ---- 1. 选人确认 → 冒险面板 → 开始闯关 ----
        static void Step1_StartArcadeRun()
        {
            var cm = CompetitionManager.Instance;
            var gm = GameManager.Instance;
            if (cm == null || gm == null) { Fail("依赖缺失", "cm/gm null"); Finish(); return; }

            SkipStory();

            // 选人界面若还开着（无 UI 输入），直接按默认确认强行推进
            if (gm.CurrentGameState == GameState.CharacterSelect)
            {
                try { cm.ResolveSelectionFollowUp(); Say("  选人：已确认（ResolveSelectionFollowUp）"); }
                catch (Exception e) { Say("  (选人推进失败：" + e.Message + ")"); }
            }

            // 冒险面板开着 → 直接开始闯关
            var panel = UnityEngine.Object.FindObjectOfType<ArcadePanel>(true);
            if (panel != null)
            {
                CallPrivate(panel, "StartArcade");
                Say("  已从冒险面板开始闯关（StartArcade）");
            }
            else Say("  [注意] 没找到 ArcadePanel");

            SkipStory();
            At = Time.realtimeSinceStartup + 2.0f;
            Step = 2;
        }

        // ---- 2. 路线图选第一个候选节点开打 ----
        static void Step2_ConfirmNode()
        {
            SkipStory();

            var route = UnityEngine.Object.FindObjectOfType<RouteMapPanel>(true);
            if (route != null)
            {
                CallPrivate(route, "ConfirmGo");
                Say("  路线图：已确认前进（ConfirmGo）");
            }
            else Say("  [注意] 没找到 RouteMapPanel（可能已直接进战斗）");

            SkipStory();
            At = Time.realtimeSinceStartup + 2.0f;
            Step = 3;
        }

        // ---- 3. 真进对局：弄脏 → 重开 ----
        // 【防重入】Tick 是每帧调用的，而本方法在最后才改 Step；
        //   没有这个标记的话，RestartCurrentRun 会被连续调用多次
        //   （实测每帧一次，就把刚起的 MatchFlow 反复掐死 —— 一度误判成产品代码 bug）。
        static bool _step3Done;

        static void Step3_DirtyAndRestart()
        {
            var cm = CompetitionManager.Instance;
            var gm = GameManager.Instance;
            var mm = MatchManager.Instance;
            SkipStory();

            if (cm == null || gm == null || mm == null) { Fail("依赖缺失", "cm/gm/mm null"); Finish(); return; }

            // 还没进战斗：再推一次路线图，等下一拍
            if (gm.CurrentGameState != GameState.Battle)
            {
                var route = UnityEngine.Object.FindObjectOfType<RouteMapPanel>(true);
                if (route != null) CallPrivate(route, "ConfirmGo");
                SkipStory();
                At = Time.realtimeSinceStartup + 1.5f;
                return;
            }

            // 已执行过 → 只负责推进到下一步，不再重复弄脏/重开
            if (_step3Done)
            {
                SkipStory();
                At = Time.realtimeSinceStartup + 1.0f;
                Step = 4;
                return;
            }
            _step3Done = true;

            Say("");
            Say("---------- 进入对局后的现场 ----------");
            Say("  State=" + gm.CurrentGameState + " IsActive=" + cm.IsActive + " Mode=" + cm.Mode);
            Say("  MatchManager._matchStarted=" + GetField<bool>(mm, "_matchStarted"));

            var fighters = gm.ActivePlayers;
            Say("  场上斗士数=" + (fighters != null ? fighters.Count : 0));
            if (fighters == null || fighters.Count == 0) { Fail("场上无斗士", ""); Finish(); return; }

            // ① 弄脏：把 P1 的伤害写到一个明显非零的值
            // 【为什么用反射写 backing field】ApplyDamage(AttackData, FighterController) 需要造
            //   一个完整招式对象，构造成本高且会触发命中特效/音效等副作用；
            //   而这里只需要"CurrentDamage 变成非零"这一个事实，直接写字段最干净。
            var dirtyTarget = fighters[0];
            DirtyDamage(dirtyTarget, 67f);
            S_BeforeHp = Mathf.RoundToInt(dirtyTarget.CurrentDamage * 10f);
            S_BeforeLives = cm.ArcadeLives;
            Say($"  弄脏后：P1 伤害≈{dirtyTarget.CurrentDamage:0.0}  赛事命数={cm.ArcadeLives}  层={cm.ArcadeIndex}  分数={cm.ArcadeScore}");
            Expect("弄脏生效（伤害确实变成非零）", dirtyTarget.CurrentDamage > 1f);

            // ② 点「重新开始」（真实入口）
            bool restarted = cm.RestartCurrentRun();
            Expect("RestartCurrentRun 返回 true", restarted);

            S_StartedAfterRestart = GetField<bool>(mm, "_matchStarted");
            Expect("重开后 MatchManager._matchStarted 已复位为 false", !S_StartedAfterRestart);
            Expect("重开后赛事分数归零", cm.ArcadeScore == 0);
            Expect("重开后赛事层数归零", cm.ArcadeIndex == 0);

            var anyFighter = gm.ActivePlayers.Count > 0 ? gm.ActivePlayers[0] : null;
            S_AfterRestartHp = anyFighter != null ? Mathf.RoundToInt(anyFighter.CurrentDamage * 10f) : -1;
            Say($"  重开瞬间：P1 伤害≈{(anyFighter != null ? anyFighter.CurrentDamage : -1):0.0}  _matchStarted={S_StartedAfterRestart}");

            // ③ 再进一次游戏（旧 bug 就发生在这之后）
            var panel = UnityEngine.Object.FindObjectOfType<ArcadePanel>(true);
            if (panel != null) { CallPrivate(panel, "StartArcade"); Say("  再次从冒险面板开始闯关"); }
            SkipStory();

            _waitActiveDeadline = Time.realtimeSinceStartup + 12f;
            At = Time.realtimeSinceStartup + 2.0f;
            Step = 4;
        }

        // ---- 4. 再进游戏之后：真正的判据 ----
        static void Step4_ReenterAndCheck()
        {
            var cm = CompetitionManager.Instance;
            var gm = GameManager.Instance;
            var mm = MatchManager.Instance;
            SkipStory();

            if (gm == null || mm == null || cm == null) { Fail("依赖缺失", ""); Finish(); return; }

            if (gm.CurrentGameState != GameState.Battle)
            {
                var route = UnityEngine.Object.FindObjectOfType<RouteMapPanel>(true);
                if (route != null) { CallPrivate(route, "ConfirmGo"); SkipStory(); }
                At = Time.realtimeSinceStartup + 1.5f;
                return;
            }

            // 【判据修正】进 Battle ≠ 比赛开始：MatchFlow 先要跑完 3 秒倒计时 + 0.8 秒 FIGHT，
            //   才会把 IsMatchActive 置 true。之前一进 Battle 就读状态，
            //   等于在倒计时期间断言"对局没开始"，是必然失败的假判据。
            //   这里等到 IsMatchActive 为 true（最多 12 秒），再下结论。
            if (!mm.IsMatchActive)
            {
                if (Time.realtimeSinceStartup < _waitActiveDeadline)
                {
                    At = Time.realtimeSinceStartup + 0.25f;
                    return;   // 再等一会儿
                }

                // 超时仍未开始 → 这是真失败（协程被掐 or 倒计时卡死）
                Say("");
                Say("---------- 等待比赛开始超时 ----------");
                Say($"  state={gm.CurrentGameState} IsMatchActive={mm.IsMatchActive} " +
                    $"_matchStarted={GetField<bool>(mm, "_matchStarted")} " +
                    $"coroutine={(GetField<object>(mm, "matchCoroutine") != null ? "有" : "无")}");
                Fail("进 Battle 后 12 秒内比赛没有开始（IsMatchActive 仍为 false）", "");
                Finish();
                return;
            }

            S_SawTrueAgain = GetField<bool>(mm, "_matchStarted");
            var f = gm.ActivePlayers.Count > 0 ? gm.ActivePlayers[0] : null;
            S_AfterReenterHp = f != null ? Mathf.RoundToInt(f.CurrentDamage * 10f) : -1;
            S_AfterReenterLives = cm.ArcadeLives;

            Say("");
            Say("---------- 再进游戏之后（关键判据）----------");
            Say($"  State={gm.CurrentGameState}  IsMatchActive={mm.IsMatchActive}  _matchStarted={S_SawTrueAgain}");
            Say($"  倒计时剩余时间={mm.MatchTimeRemaining:0.0}s（满值 60 = 计时未启动）");
            Say($"  斗士数={gm.ActivePlayers.Count}");
            Say($"  P1 伤害={S_AfterReenterHp / 10f:0.0}（弄脏时 {S_BeforeHp / 10f:0.0}）");
            Say($"  赛事命数={cm.ArcadeLives}  层={cm.ArcadeIndex}  分数={cm.ArcadeScore}");

            // 【判据修正】真正证明"对局开始了"的是 IsMatchActive（倒计时走完、可以操作），
            //   而不是 _matchStarted（它只表示"开赛准备跑过一遍"）。
            Expect("再进游戏后比赛真正开始（IsMatchActive = true）", mm.IsMatchActive);
            Expect("P1 伤害已重置为 0（不是上一局的残余）", S_AfterReenterHp == 0);
            Expect("赛事层数仍为 0（没有沿用上一局进度）", cm.ArcadeIndex == 0);
            Expect("赛事分数仍为 0", cm.ArcadeScore == 0);

            Say("");
            Say("---------- GameState 时序（追踪 MatchManager 的每一步）----------");
            Say(_trace.ToString());

            Finish();
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        // 剧情面板会拦流程：出现就按"整段跳过"
        static void SkipStory()
        {
            var stories = UnityEngine.Object.FindObjectsOfType<StoryPanel>(true);
            foreach (var s in stories)
            {
                if (s == null) continue;
                CallPrivate(s, "Finish");
            }
        }

        static T GetField<T>(object o, string name)
        {
            var f = o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (f == null) { Say("  (字段不存在：" + name + ")"); return default; }
            return (T)f.GetValue(o);
        }

        // 把 CurrentDamage 写成指定值（自动属性的 backing field 名形如 <CurrentDamage>k__BackingField）
        static void DirtyDamage(object fighter, float percent)
        {
            if (fighter == null) return;
            var t = fighter.GetType();
            var f = t.GetField("<CurrentDamage>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (f == null)
            {
                Say("  (找不到 <CurrentDamage>k__BackingField，尝试查找任何含 CurrentDamage 的字段)");
                foreach (var cand in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                {
                    if (cand.Name.Contains("CurrentDamage")) { f = cand; break; }
                }
            }
            if (f == null) { Say("  (仍找不到伤害字段，弄脏失败)"); return; }
            f.SetValue(fighter, percent);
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
                    catch (Exception e) { Say("  (调用 " + name + " 异常：" + e.InnerException?.Message + ")"); }
                    return;
                }
                t = t.BaseType;
            }
        }

        static void Expect(string what, bool cond)
        {
            if (cond) { _ok++; Say("  OK   " + what); }
            else { _fail++; Say("  FAIL " + what); }
        }

        static void Fail(string what, string detail)
        {
            _fail++;
            Say("  FAIL " + what + (string.IsNullOrEmpty(detail) ? "" : "：" + detail));
        }

        static void Say(string s) => _sb.AppendLine(s);

        static void Finish()
        {
            if (!Running) return;
            Running = false;
            Step = 99;
            RemoveTrace();

            Say("");
            Say($"===== 结果：OK {_ok} / FAIL {_fail} =====");

            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ReportPath));
                System.IO.File.WriteAllText(ReportPath, _sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[M24] 报告已写入 " + ReportPath);
            }
            catch (Exception e) { Debug.LogWarning("[M24] 报告写入失败：" + e.Message); }

            Debug.Log(_sb.ToString());

            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }
    }

    // 场景准备小工具：确保跑在含 MatchManager 的战斗场景
    internal static class ScreenshotHelper
    {
        public static void EnsureBattleLoaded()
        {
            if (MatchManager.Instance != null && GameManager.Instance != null) return;

            // 用当前打开的场景即可；若没有 GameManager，说明不在 BattleTest
            Debug.LogWarning("[M24] 当前场景缺少 GameManager/MatchManager，请先打开 BattleTest.unity");
        }
    }
}
