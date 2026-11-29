using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEngine;

// ============================================================================
// M23ArcadeFixVerifyWizard.cs —— R1 / R2 / R3 三项反馈的验证
// ----------------------------------------------------------------------------
// 【背景】主人 2026-11-28 在冒险模式里提了三条：
//   R1 冒险模式"重新开始"跑成了普通模式
//   R2 剧情文本偏少，且玩家角色没有台词
//   R3 玩家角色头像应放右侧
//
// 【要回答的问题】
//   R1-a 赛事进行中按"重新开始" → 留在冒险流程（不切 CharacterSelect）
//   R1-b 冒险已收尾后点结算页"再来一局" → 重开冒险（不落到普通 Rematch）
//   R1-c 赛事中途"返回标题" → 清掉 Mode / 强制阵容 / 剧情播放历史
//   R2-a 每段剧情织入后至少 4 句（原文有多段只有 2 句）
//   R2-b 每段至少有一句玩家台词，且六个角色说的是**不同**的话
//   R2-c 织入是副本：StoryScript 原文条数与行数不受影响
//   R3-a StoryLine.isPlayer 标记存在，玩家行默认 rightSide
//   R3-b StoryCatalog.SpeakerName 对玩家行返回"运行时角色的名字"，不是剧本里的说话人
//
// 【为什么不用 Play 模式】
//   这三条里 R1 是"分支走了哪条"，可以用状态标记直接判；
//   R2/R3 是数据与解析规则，编辑模式就能全量算一遍（72 段 × 6 角色 = 432 组合）。
//   走 Play 反而要靠"等几秒、点几下"来猜，判据更弱。
//
// 使用：菜单 SuperSmashLike/52. Verify Arcade Fixes (M23)
//   报告：G:/OpenCode/UnityClientDev/_m23_check/arcade_fix_report.txt
// ============================================================================
namespace SuperSmashLike.EditorTools
{
    public static class M23ArcadeFixVerifyWizard
    {
        static readonly string ReportPath =
            "G:/OpenCode/UnityClientDev/_m23_check/arcade_fix_report.txt";

        static int _ok, _fail;
        static readonly StringBuilder _sb = new StringBuilder();

        [MenuItem("SuperSmashLike/52. Verify Arcade Fixes (M23)", false, 52)]
        public static void Run()
        {
            _ok = 0; _fail = 0;
            _sb.Clear();
            Say("=== 冒险模式 R1/R2/R3 验证 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");

            try
            {
                CheckR1a_PauseRestart();
                CheckR1b_ResultsRematch();
                CheckR1c_QuitClearsState();
                CheckR2_TextVolume();
                CheckR3_PlayerSpeaker();
            }
            catch (Exception e)
            {
                Fail("验证过程抛异常", e.Message);
            }

            Say("");
            Say($"===== 结果：OK {_ok} / FAIL {_fail} =====");

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath, _sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[M23] 报告已写入 " + ReportPath);
            }
            catch (Exception e) { Debug.LogWarning("[M23] 报告写入失败：" + e.Message); }

            Debug.Log(_sb.ToString());
        }

        // ------------------------------------------------------------------
        // R1-a 暂停菜单"重新开始"
        // ------------------------------------------------------------------
        static void CheckR1a_PauseRestart()
        {
            Say("");
            Say("---------- R1-a 暂停菜单「重新开始」 ----------");

            var cmT = typeof(CompetitionManager);
            var pauseT = typeof(PausePanel);

            // ① 入口存在且语义正确（真去改了状态，而不是切去普通选人）
            var restart = pauseT.GetMethod("OnRestart", BindingFlags.Instance | BindingFlags.NonPublic);
            Expect("PausePanel.OnRestart 存在", restart != null);
            Expect("CompetitionManager.RestartCurrentRun() 存在",
                cmT.GetMethod("RestartCurrentRun") != null);
            Expect("CompetitionManager.CanRestartRun 存在",
                cmT.GetProperty("CanRestartRun") != null);

            // ② 源码级判据：OnRestart 里必须问过 RestartCurrentRun
            string body = SourceOf(typeof(PausePanel), "OnRestart");
            Expect("OnRestart 内调用 RestartCurrentRun", body.Contains("RestartCurrentRun"));
            Expect("OnRestart 里 SwitchState(CharacterSelect) 已在赛事分支之后（不被无条件执行）",
                body.IndexOf("RestartCurrentRun", StringComparison.Ordinal) <
                body.IndexOf("SwitchState(GameState.CharacterSelect)", StringComparison.Ordinal));

            // ③ 分支判定：只有冒险/无尽可重开
            var canProp = cmT.GetProperty("CanRestartRun");
            Expect("CanRestartRun 是只读布尔属性（不暴露 setter）",
                canProp != null && canProp.PropertyType == typeof(bool) && !canProp.CanWrite);

            // ④ 重开核心必须清掉三样残留（静态源码判据：读 RestartRunCore 的方法体）
            string core = SourceOf(cmT, "RestartRunCore");
            Expect("重开清 AwaitingAdvance", core.Contains("AwaitingAdvance = false"));
            Expect("重开清 forcedSlots", core.Contains("forcedSlots.Clear()"));
            Expect("重开清剧情历史 StoryDirector.Reset", core.Contains("StoryDirector.Reset"));
            Expect("重开回到冒险面板 ArcadePanel.Show", core.Contains("ArcadePanel.Show"));
        }

        // ------------------------------------------------------------------
        // R1-b 结算页"再来一局"
        // ------------------------------------------------------------------
        static void CheckR1b_ResultsRematch()
        {
            Say("");
            Say("---------- R1-b 结算页「再来一局」 ----------");

            var cmT = typeof(CompetitionManager);
            Expect("CompetitionManager.RestartArcadeAfterFinish() 存在",
                cmT.GetMethod("RestartArcadeAfterFinish") != null);
            Expect("CompetitionManager.LastRunWasArcade 存在",
                cmT.GetProperty("LastRunWasArcade") != null);

            string body = SourceOf(typeof(ResultsPanel), "OnRematch");
            Expect("OnRematch 先问 RestartArcadeAfterFinish", body.Contains("RestartArcadeAfterFinish"));
            Expect("OnRematch 的普通 Rematch 在赛事重开之后（作为兜底）",
                body.IndexOf("RestartArcadeAfterFinish", StringComparison.Ordinal) <
                body.IndexOf("GameManager.Instance.Rematch()", StringComparison.Ordinal));

            // 三个非冒险入口必须把标记清掉，否则"上一局是冒险"会串到锦标赛
            Expect("StartTournament 清 LastRunWasArcade",
                SourceOf(cmT, "StartTournament").Contains("LastRunWasArcade = false"));
            Expect("StartLeague 清 LastRunWasArcade",
                SourceOf(cmT, "StartLeague").Contains("LastRunWasArcade = false"));
            Expect("StartEndless 清 LastRunWasArcade",
                SourceOf(cmT, "StartEndless").Contains("LastRunWasArcade = false"));
            Expect("StartChallenge 清 LastRunWasArcade",
                SourceOf(cmT, "StartChallenge").Contains("LastRunWasArcade = false"));
            Expect("Abort 清 LastRunWasArcade",
                SourceOf(cmT, "Abort").Contains("LastRunWasArcade = false"));
            Expect("StartArcade 置 LastRunWasArcade = true",
                SourceOf(cmT, "StartArcade").Contains("LastRunWasArcade = true"));

            CheckR1b_Runtime();
        }

        // ------------------------------------------------------------------
        // R1-b（运行时）：真的开一局冒险，走完三条路径看状态机的出口对不对
        // ------------------------------------------------------------------
        // 【为什么必须跑一遍】源码判据只能证明"调用写在那"，证明不了
        //   "FinishCompetition 收尾后标记还在"。实测这条链曾让我误判：
        //   Abort（主动退出）会清标记、FinishCompetition（收尾）不会清 ——
        //   两者都在收尾路径上，只读源码很容易混淆，跑一遍才看得出差别。
        // 【M24·补充】这条检查必须在 Play 模式跑：
        //   CompetitionManager.EnsureInstance 会 DontDestroyOnLoad，
        //   编辑模式调用会抛异常（那不是产品缺陷，是编辑器限制）。
        //   因此这里做开关判断 —— 编辑模式跳过并如实标注，不伪造通过。
        static void CheckR1b_Runtime()
        {
            if (!Application.isPlaying)
            {
                Say("");
                Say("---------- R1-b 运行时链路 ----------");
                Say("  SKIP 编辑模式无法构造 CompetitionManager（DontDestroyOnLoad 限制）");
                Say("       运行时链路改由 SuperSmashLike/55. Probe Restart Reset (M24) 在 Play 下验证");
                return;
            }

            var cm = CompetitionManager.EnsureInstance();
            var t = typeof(CompetitionManager);
            bool storyWas = StoryDirector.Enabled;
            StoryDirector.Enabled = false;   // 剧情会拦流程，这里只测状态机

            try
            {
                // ---- 路径1：局中重开 ----
                SetProp("ArcadeScore", 1234); SetProp("ArcadeLives", 1);
                SetProp("ArcadeContinues", 0); SetProp("ArcadeIndex", 5);

                cm.StartArcade(1);
                Expect("开冒险后 IsActive", cm.IsActive);
                Expect("开冒险后 CanRestartRun", cm.CanRestartRun);
                Expect("开冒险后 LastRunWasArcade", cm.LastRunWasArcade);

                SetProp("ArcadeScore", 1234); SetProp("ArcadeLives", 1);
                SetProp("ArcadeContinues", 0); SetProp("ArcadeIndex", 5);

                bool restarted = cm.RestartCurrentRun();
                Expect("RestartCurrentRun 返回 true", restarted);
                Expect("重开后仍在冒险 Mode=Arcade", cm.Mode == CompetitionMode.Arcade);
                Expect("重开后分数归零", cm.ArcadeScore == 0);
                Expect("重开后命数回到 3", cm.ArcadeLives == 3);
                Expect("重开后进度归零", cm.ArcadeIndex == 0);
                Expect("重开后章节仍是同一个角色线",
                    cm.ArcadeProfile != null && !string.IsNullOrEmpty(cm.ArcadeProfile.chapterTitle));

                // ---- 路径2：通关收尾后点"再来一局" ----
                var fin = t.GetMethod("FinishCompetition",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (fin != null) fin.Invoke(cm, null);

                Expect("收尾后 Mode 归 None", cm.Mode == CompetitionMode.None);
                Expect("收尾后仍记得上一局是冒险（否则结算页会掉进普通对战）",
                    cm.LastRunWasArcade);
                bool replay = cm.RestartArcadeAfterFinish();
                Expect("收尾后 RestartArcadeAfterFinish 返回 true", replay);
                Expect("收尾后重开回到冒险 Mode=Arcade", cm.Mode == CompetitionMode.Arcade);
                Expect("收尾后重开分数归零", cm.ArcadeScore == 0);

                // ---- 路径3：主动退出后不能再"重开冒险" ----
                cm.Abort();
                Expect("主动退出后 LastRunWasArcade 被清", !cm.LastRunWasArcade);
                Expect("主动退出后 RestartArcadeAfterFinish 返回 false",
                    !cm.RestartArcadeAfterFinish());
            }
            catch (Exception e)
            {
                Fail("R1 运行时链路", e.Message);
            }
            finally
            {
                // 清场：别把测试用的赛事面板/状态留给编辑器
                foreach (var p in UnityEngine.Object.FindObjectsOfType<ArcadePanel>(true))
                    UnityEngine.Object.DestroyImmediate(p.gameObject);
                if (cm != null) cm.Abort();
                StoryDirector.Enabled = storyWas;
                StoryDirector.Reset();
            }
        }

        // 反射写属性（ArcadeScore 等对外只读，测试里需要造初始状态）
        static void SetProp(string name, object value)
        {
            var p = typeof(CompetitionManager).GetProperty(name);
            if (p != null && p.CanWrite) p.SetValue(CompetitionManager.Instance, value);
        }

        // ------------------------------------------------------------------
        // R1-c 返回标题要清干净
        // ------------------------------------------------------------------
        static void CheckR1c_QuitClearsState()
        {
            Say("");
            Say("---------- R1-c 返回标题 ----------");

            var cmT = typeof(CompetitionManager);
            Expect("CompetitionManager.QuitToTitle() 存在", cmT.GetMethod("QuitToTitle") != null);

            string quit = SourceOf(cmT, "QuitToTitle");
            Expect("QuitToTitle 里 StoryDirector.Reset", quit.Contains("StoryDirector.Reset"));
            Expect("QuitToTitle 走 Abort（清 Mode / forcedSlots）", quit.Contains("Abort()"));

            string pauseQuit = SourceOf(typeof(PausePanel), "OnQuit");
            Expect("PausePanel.OnQuit 赛事进行中改走 QuitToTitle", pauseQuit.Contains("QuitToTitle"));

            // 运行时状态：剧情历史清空后 HasPlayed 必须为 false
            StoryDirector.Reset();
            Expect("StoryDirector.Reset 之后 HasPlayed 恒 false",
                !StoryDirector.HasPlayed(StoryScript.IdPrologue));
        }

        // ------------------------------------------------------------------
        // R2 文本量 + 玩家台词
        // ------------------------------------------------------------------
        static void CheckR2_TextVolume()
        {
            Say("");
            Say("---------- R2 剧情文本量 / 玩家台词 ----------");

            var all = StoryScript.All;
            Say($"  剧本总段数 = {all.Count}");

            // 统计原文里不足 4 句的段（这是主人抱怨"偏少"的客观依据）
            int rawUnder4 = 0, rawMin = int.MaxValue, rawLines = 0;
            foreach (var b in all)
            {
                int c = b.lines != null ? b.lines.Count : 0;
                rawLines += c;
                if (c < 4) rawUnder4++;
                if (c < rawMin) rawMin = c;
            }
            Say($"  原文：不足 4 句的段 = {rawUnder4} / 最少 = {rawMin} 句 / 总行数 = {rawLines}");

            // 六角色 × 全部段落逐个织入
            var archs = (HeroArchetype[])Enum.GetValues(typeof(HeroArchetype));
            int under4 = 0, noPlayer = 0, wovenMin = int.MaxValue, wovenMax = 0;
            int combos = 0;

            foreach (var a in archs)
            {
                foreach (var b in all)
                {
                    var w = ArcadePlayerVoice.Weave(b, a, 4);
                    combos++;
                    int c = w.lines.Count;
                    if (c < 4) under4++;
                    if (c < wovenMin) wovenMin = c;
                    if (c > wovenMax) wovenMax = c;

                    bool hasPlayer = false;
                    foreach (var l in w.lines) if (l != null && l.isPlayer) { hasPlayer = true; break; }
                    if (!hasPlayer) noPlayer++;
                }
            }

            Say($"  织入后：{combos} 个组合，最少 {wovenMin} / 最多 {wovenMax} 句");
            Expect("织入后每段 ≥ 4 句", under4 == 0);
            Expect("织入后每段都有玩家台词", noPlayer == 0);
            Expect("织入后不超过 7 句（不能把短段撑成啰嗦长段）", wovenMax <= 7);

            // 原文不能被污染（织入必须是副本）
            int after = 0;
            foreach (var b in all) after += b.lines.Count;
            Expect("织入不改动 StoryScript 原文行数", after == rawLines);

            // 六个角色说的必须不同（按同一段、同一句位比）
            var sample = StoryScript.Find("arcade_r1a");
            var bag = new HashSet<string>();
            foreach (var a in archs)
            {
                var w = ArcadePlayerVoice.Weave(sample, a, 4);
                foreach (var l in w.lines)
                    if (l != null && l.isPlayer) { bag.Add(l.text); break; }
            }
            Say($"  同段不同角色的玩家台词种类 = {bag.Count} / 6");
            Expect("六个角色在同一段说不同的话", bag.Count == 6);

            // 播放期织入的接线：PlayOnce 里必须调 WeaveAll
            string once = SourceOf(typeof(StoryDirector), "PlayOnce");
            Expect("StoryDirector.PlayOnce 里织入玩家台词", once.Contains("WeaveAll"));
            Expect("织入结果交给 StoryPanel.Play", once.Contains("StoryPanel.Play(woven"));

            CheckR2_NoRepetition(archs);
        }

        // ------------------------------------------------------------------
        // R2-d 一局内的重复率
        // ------------------------------------------------------------------
        // 【为什么单独查】"每段 ≥4 句"很容易做到，但若句子池太小，
        //   玩家会在十几个段落里反复听到同一句 —— 数量达标、体感仍然差。
        //   实测第一版：12 句扩展池 → 4 句各重复 5 次；6 句玩家池 → 一句说 6 次。
        static void CheckR2_NoRepetition(HeroArchetype[] archs)
        {
            Say("");
            Say("---------- R2-d 一局内的台词重复 ----------");

            string[] route =
            {
                "arcade_r1a", "arcade_r2b", "arcade_r3a", "arcade_r4a",
                "arcade_r5b", "arcade_r6a", "arcade_r7b", "arcade_r8a", "arcade_boss",
            };

            foreach (var a in archs)
            {
                ArcadePlayerVoice.ResetUsage();

                var npc = new Dictionary<string, int>();
                var me = new Dictionary<string, int>();
                int beats = 0, lines = 0;

                var ids = new List<string> { StoryScript.IdPrologue };
                foreach (var r in route) { ids.Add(r); ids.Add(r + "_win"); }
                ids.Add(StoryScript.IdEnding);

                foreach (var id in ids)
                {
                    var raw = StoryScript.Find(id);
                    if (raw == null) continue;
                    beats++;

                    var w = ArcadePlayerVoice.Weave(raw, a, 4);
                    lines += w.lines.Count;

                    foreach (var l in w.lines)
                    {
                        if (l == null) continue;
                        if (!l.isPlayer && StoryScript.IsNarration(l.speaker)) continue;
                        Tally(l.isPlayer ? me : npc, l.text);
                    }
                }

                int npcDup = DupCount(npc), meDup = DupCount(me);
                Say($"  {a}: {beats} 段 / {lines} 行（均 {(lines / (float)beats):0.0} 句）" +
                    $" NPC 种类 {npc.Count} 重复 {npcDup} / 玩家种类 {me.Count} 重复 {meDup}");

                Expect($"{a} 的 NPC 台词一局内不重复", npcDup == 0);
                Expect($"{a} 的玩家台词一局内不重复", meDup == 0);
            }

            ArcadePlayerVoice.ResetUsage();
        }

        static void Tally(Dictionary<string, int> d, string k)
        {
            if (string.IsNullOrEmpty(k)) return;
            d.TryGetValue(k, out int v);
            d[k] = v + 1;
        }

        static int DupCount(Dictionary<string, int> d)
        {
            int n = 0;
            foreach (var kv in d) if (kv.Value > 1) n += kv.Value - 1;
            return n;
        }

        // ------------------------------------------------------------------
        // R3 玩家说话人：头像在右 + 名字运行时解析
        // ------------------------------------------------------------------
        static void CheckR3_PlayerSpeaker()
        {
            Say("");
            Say("---------- R3 玩家说话人（头像在右） ----------");

            // ① 数据层
            var f = typeof(StoryLine).GetField("isPlayer");
            Expect("StoryLine.isPlayer 字段存在", f != null);
            Expect("StoryLine.isPlayer 是 bool", f != null && f.FieldType == typeof(bool));

            var mk = StoryLine.Player("测试台词");
            Expect("StoryLine.Player() 生成的行走 isPlayer", mk != null && mk.isPlayer);
            Expect("StoryLine.Player() 生成的行 rightSide = true（头像在右）", mk != null && mk.rightSide);

            // ② 解析层：玩家行的名字取自"当前角色"，不是剧本里的说话人
            var cmT = typeof(StoryCatalog);
            Expect("StoryCatalog.PlayerFighter 存在", cmT.GetMethod("PlayerFighter") != null);
            Expect("StoryCatalog.PlayerDisplayName 存在", cmT.GetMethod("PlayerDisplayName") != null);
            Expect("StoryCatalog.SpeakerName 存在", cmT.GetMethod("SpeakerName") != null);
            Expect("StoryCatalog.SpeakerPortrait 存在", cmT.GetMethod("SpeakerPortrait") != null);

            // 玩家行：SpeakerName 必须忽略 line.speaker 上写的字面量
            var playerLine = StoryLine.Player("x");
            playerLine.speaker = "这个值不该被显示";
            string resolved = StoryCatalog.SpeakerName(playerLine);
            Say($"  玩家行解析出的显示名 = 「{resolved}」");
            Expect("玩家行不使用剧本里写死的 speaker", resolved != "这个值不该被显示");
            Expect("玩家行解析出的名字非空（最差也应是「你」）", !string.IsNullOrEmpty(resolved));

            // NPC 行仍然用 speak 原值
            var npcLine = new StoryLine("仲裁官 奥尔登", "x", "paladin");
            Expect("NPC 行仍使用剧本里的说话人名",
                StoryCatalog.SpeakerName(npcLine) == "仲裁官 奥尔登");

            // ③ 表现层：ApplySideLayout 真的会把头像框挪到右侧
            string layout = SourceOf(typeof(StoryPanel), "ApplySideLayout");
            Expect("ApplySideLayout 存在并镜像头像框 X", layout.Contains("_portraitFrame.anchoredPosition"));
            Expect("ApplySideLayout 镜像名牌 X", layout.Contains("_namePlate.anchoredPosition"));
            Expect("玩家名牌用独立配色（不和 NPC 同色）", layout.Contains("PlayerAccent"));

            string show = SourceOf(typeof(StoryPanel), "NextLine");
            Expect("NextLine 里玩家行走 onRight 分支", show.Contains("onRight"));
            Expect("NextLine 用 SpeakerName 解析显示名（不直接读 line.speaker）",
                show.Contains("StoryCatalog.SpeakerName"));
            Expect("NextLine 不再直接写 _speakerText.text = line.speaker",
                !show.Contains("_speakerText.text = isNarration ? \"\" : line.speaker"));

            string portrait = SourceOf(typeof(StoryPanel), "ApplyPortrait");
            Expect("ApplyPortrait 用 SpeakerPortrait 解析（含玩家头像）",
                portrait.Contains("StoryCatalog.SpeakerPortrait"));
        }

        // ------------------------------------------------------------------
        // 源码读取（判据：行为是否真的写在代码里，而不只是"类型存在"）
        // ------------------------------------------------------------------
        static string SourceOf(Type t, string methodName)
        {
            string path = FindScriptPath(t.Name);
            if (path == null) return "";

            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                string sig = methodName + "(";
                int start = -1;
                for (int i = 0; i < lines.Length; i++)
                {
                    string s = lines[i].Trim();
                    // 只找声明行（不是调用行）：声明行通常以修饰符开头或紧跟返回类型
                    if ((s.Contains("void " + sig) || s.Contains("bool " + sig) || s.Contains("private " + sig)
                         || s.Contains("public " + sig) || s.Contains("internal " + sig))
                        && s.Contains(methodName))
                    { start = i; break; }
                }
                if (start < 0) return "";

                // 从声明行往下取到括号配平为止（最多 200 行）
                var sb = new StringBuilder();
                int depth = 0; bool opened = false;
                for (int i = start; i < lines.Length && i < start + 200; i++)
                {
                    sb.AppendLine(lines[i]);
                    foreach (char c in lines[i])
                    {
                        if (c == '{') { depth++; opened = true; }
                        else if (c == '}') { depth--; }
                    }
                    if (opened && depth <= 0) break;
                }
                return sb.ToString();
            }
            catch { return ""; }
        }

        static string FindScriptPath(string typeName)
        {
            try
            {
                foreach (var guid in AssetDatabase.FindAssets(typeName + " t:MonoScript"))
                {
                    string p = AssetDatabase.GUIDToAssetPath(guid);
                    if (Path.GetFileNameWithoutExtension(p) == typeName) return p;
                }
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------------
        // 断言
        // ------------------------------------------------------------------
        static void Expect(string what, bool cond)
        {
            if (cond) { _ok++; Say("  OK   " + what); }
            else { _fail++; Say("  FAIL " + what); }
        }

        static void Fail(string what, string detail)
        {
            _fail++;
            Say("  FAIL " + what + "：" + detail);
        }

        static void Say(string s)
        {
            _sb.AppendLine(s);
        }
    }
}
