using System;
using System.IO;
using System.Reflection;
using System.Text;
using SuperSmashLike.Core;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace SuperSmashLike.EditorTools
{
    /// <summary>
    /// 【做什么】在 Play 模式下自动复现并验证"赛事/路线面板"的四个玩家反馈缺陷：
    ///   a) 左右移动之后 UI 样式变了（皮肤重扫抹掉面板自管的高亮）
    ///   b) 从比赛模式返回时底层显示"比赛规则"页（应为标题/主菜单）
    ///   c) 路线图（经典闯关）按 K 或点退出后卡在该页（面板没被关掉）
    ///   d) 路线图左右方向键不能在两个选项之间移动
    /// 【怎么用】菜单 SuperSmashLike / 48. Verify Mode Panels (M16)：
    ///   自动进入 Play 模式 → 分步执行 → 保存截图到 Assets/_Game/Art/StageVerify/ →
    ///   把 [CHECK a/b/c/d] 结论写进报告文件并 Debug.Log → 退出 Play 模式。
    /// 【为什么要在 Play 模式】这些面板全部是运行时 new 出来的 Canvas，编辑模式里不存在。
    /// 【为什么要 InitializeOnLoadMethod + SessionState】进入 Play 模式会触发域重载，
    ///   静态字段与 EditorApplication.update 订阅都会被清空 —— 进度必须存在 SessionState 里，
    ///   回调必须在每次域重载后重新订阅，否则验证跑到一半就"消失"。
    /// </summary>
    public static class M16PanelFlowVerifyWizard
    {
        const string ShotDir = "Assets/_Game/Art/StageVerify";
        const string KeyRunning = "M16PanelFlow.running";
        const string KeyStep = "M16PanelFlow.step";
        const string KeyWait = "M16PanelFlow.waitFrame";
        const string KeyPulse = "M16PanelFlow.pulse";
        const string KeyPulseNext = "M16PanelFlow.pulseNext";
        const string KeyPulseIdx0 = "M16PanelFlow.pulseIdx0";
        const string KeyPulseKey = "M16PanelFlow.pulseKey";

        static readonly string ReportPath =
            "G:/OpenCode/UnityClientDev/_m16_check/panel_flow_report.txt";

        // 同一次运行内跨步骤使用的引用（域重载后会失效，各步骤都会重新取）
        static Component _panel;
        static Component _stagePanel;
        static NavList _nav;
        static UISkinApplier _applier;
        static int _idxBefore = -1;
        static Color _focusColorBefore;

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

        // ------------------------------------------------------------------
        // 入口
        // ------------------------------------------------------------------

        [InitializeOnLoadMethod]
        static void Init()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        [MenuItem("SuperSmashLike/48. Verify Mode Panels (M16)", false, 48)]
        public static void Run()
        {
            if (Running) { Debug.LogWarning("[PanelFlow] 已在运行中"); return; }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath,
                    "=== M16 面板流程验证 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ==="
                    + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception e) { Debug.LogWarning("[PanelFlow] 无法创建报告：" + e.Message); }

            Running = true;
            Step = 0;
            WaitFrame = 0;

            if (!EditorApplication.isPlaying)
            {
                Say("已请求进入 Play 模式（等待域重载与场景加载）");
                EditorApplication.isPlaying = true;
            }
        }

        // ------------------------------------------------------------------
        // 分步状态机
        // ------------------------------------------------------------------

        static void Tick()
        {
            if (!Running) return;
            if (!EditorApplication.isPlaying) return;
            if (Time.frameCount < WaitFrame) return;

            // 按键脉冲进行中：先把它跑完（见 PulseTick 的说明）
            int pulse = SessionState.GetInt(KeyPulse, 0);
            if (pulse > 0) { PulseTick(pulse); return; }

            int step = Step;
            try
            {
                switch (step)
                {
                    case 0: Step0_Ready(); break;
                    case 1: Step1_OpenMatchMode(); break;
                    case 2: Step2_MatchModeOpened(); break;
                    case 3: Step3_MatchModeAfterKey(); break;
                    case 4: Step4_CloseMatchMode(); break;
                    case 5: Step5_CheckUnderlying(); break;
                    case 6: Step6_OpenArcadePanel(); break;
                    case 7: Step7_StartArcade(); break;
                    case 70: Step70_SkipPrologue(); break;
                    case 8: Step8_RouteMapOpened(); break;
                    case 9: Step9_RouteMapAfterRight(); break;
                    case 10: Step10_RouteMapAfterLeft(); break;
                    case 11: Step11_CancelRouteMap(); break;
                    case 12: Step12_OpenStageSelect(); break;
                    case 13: Step13_StageSelectSettled(); break;
                    case 14: Step14_Done(); break;
                    default: Finish("状态机越界"); break;
                }
            }
            catch (Exception e)
            {
                Say("[异常] step " + step + " : " + e);
                Finish("异常中止");
            }
        }

        static void Next(int step, int frames = 6)
        {
            Step = step;
            WaitFrame = Time.frameCount + frames;
        }

        // 【为什么要有"按键脉冲"】单次 QueueStateEvent 只能让 wasPressedThisFrame 在
        //   **某一帧**为真；编辑器回调与游戏 Update 的先后顺序不固定，单发很容易漏掉
        //   （实测同一段代码两次运行一次生效一次失效）。改成连续 12 帧"按-放"脉冲，
        //   保证至少有一帧被面板的 Update 观察到，结果才可信。
        static void StartPulse(Key k, int frames, int nextStep)
        {
            SessionState.SetInt(KeyPulse, frames);
            SessionState.SetInt(KeyPulseNext, nextStep);
            SessionState.SetInt(KeyPulseIdx0, _nav != null ? _nav.Index : -1);
            SessionState.SetInt(KeyPulseKey, (int)k);
            Say("    · 开始按键脉冲 " + k + " ×" + frames + " 帧");
        }

        static void PulseTick(int remaining)
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                var key = (Key)SessionState.GetInt(KeyPulseKey, (int)Key.RightArrow);
                if (remaining % 2 == 0)
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new KeyboardState(key));
                else
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new KeyboardState());
            }

            remaining--;
            SessionState.SetInt(KeyPulse, remaining);
            if (remaining > 0) return;

            int idx0 = SessionState.GetInt(KeyPulseIdx0, -1);
            int idx1 = _nav != null ? _nav.Index : -1;
            var used = (Key)SessionState.GetInt(KeyPulseKey, (int)Key.RightArrow);
            Say("[d] 真按键脉冲 " + used + "：" + idx0 + " → " + idx1 + " : "
                + (idx1 != idx0 ? "方向键生效" : "方向键未生效"));

            Step = SessionState.GetInt(KeyPulseNext, Step);
            WaitFrame = Time.frameCount + 8;
        }

        // ---- 0. 等游戏起来并停在标题 --------------------------------------

        static void Step0_Ready()
        {
            var gm = GameManager.Instance;
            Say("");
            Say("[环境] GameState=" + (gm != null ? gm.CurrentGameState.ToString() : "<null>")
                + "   主 Canvas=" + (MainCanvas() != null ? MainCanvas().name : "<null>"));
            Say("[环境] 可见页: " + Pages());
            Shoot("M16_Panel_00_title.png");
            Next(1, 20);
        }

        // ---- 1~3. 比赛模式面板：打开 → 按键 → 皮肤重扫 ----------------------

        static void Step1_OpenMatchMode()
        {
            MatchModePanel.Show(MatchModePanel.Mode.Tournament);
            Next(2, 10);
        }

        static void Step2_MatchModeOpened()
        {
            _panel = FindPanel("SuperSmashLike.UI.MatchModePanel");
            _nav = NavOf(_panel);
            _idxBefore = _nav != null ? _nav.Index : -1;

            Say("");
            Say("[b] 比赛模式面板=" + (_panel != null ? _panel.name : "<null>")
                + "   Nav 项数=" + (_nav != null ? _nav.Items.Count : -1)
                + "   Index=" + _idxBefore);
            Say("[b] 打开面板后可见页: " + Pages());
            Shoot("M16_Panel_01_matchmode.png");

            StartPulse(Key.RightArrow, 12, 3);
        }

        static void Step3_MatchModeAfterKey()
        {
            int now = _nav != null ? _nav.Index : -1;
            Say("[d·对照] 比赛模式当前 Index=" + now + "（用同样脉冲法测的对照组）");

            _applier = PanelApplier(_panel);
            _focusColorBefore = FocusColor(_nav);
            Say("[a] 面板 Applier.manageButtons=" + (_applier != null ? _applier.manageButtons.ToString() : "<无>")
                + "（期望 False）");
            if (_applier != null) Call(_applier, "Apply");
            var after = FocusColor(_nav);
            Say("[a] 模拟重扫：焦点色 " + Fmt(_focusColorBefore) + " → " + Fmt(after)
                + " : " + (Near(_focusColorBefore, after) ? "未被抹掉" : "被抹掉（BUG）"));
            Shoot("M16_Panel_02_matchmode_rescan.png");
            Next(4, 4);
        }

        // ---- 4~5. 关闭比赛模式：底层不能是"比赛规则" -----------------------

        static void Step4_CloseMatchMode()
        {
            if (_panel != null) Call(_panel, "ClosePanel");
            Next(5, 10);
        }

        static void Step5_CheckUnderlying()
        {
            var gm = GameManager.Instance;
            string pages = Pages();
            Say("");
            Say("[b] 关闭比赛模式后：GameState=" + (gm != null ? gm.CurrentGameState.ToString() : "<null>")
                + "   可见页: " + pages);
            Say("[b] 结论：" + (pages.Contains("RuleSelectPanel")
                ? "底层露出 RuleSelectPanel（BUG）" : "底层不含比赛规则页（正确）"));
            Shoot("M16_Panel_03_after_close_matchmode.png");
            Next(6, 6);
        }

        // ---- 6~12. 路线图：走玩家真实路径（冒险模式 → 开始闯关）----------

        static void Step6_OpenArcadePanel()
        {
            // 【为什么走这条路】CompetitionManager 是运行时按需创建的
            //   （CompetitionManager.EnsureInstance()，标题界面下 Instance 为 null），
            //   所以不能直接 new 路线图；走"冒险模式面板 → 开始闯关"与玩家操作完全一致。
            ArcadePanel.Show();
            Next(7, 10);
        }

        static void Step7_StartArcade()
        {
            var arcade = FindPanel("SuperSmashLike.UI.ArcadePanel");
            Say("");
            Say("[c] 冒险模式面板=" + (arcade != null ? arcade.name : "<null>")
                + "   Nav 项数=" + (NavOf(arcade) != null ? NavOf(arcade).Items.Count : -1));
            if (arcade == null) { Say("[c] 冒险模式面板未创建，跳过"); Next(12, 4); return; }

            Call(arcade, "StartArcade");     // = 点「开始闯关」

            // 【M20 起流程变了】点开始闯关不再立刻出路线图，而是先播序章剧情，
            //   播完（或跳过）才打开路线图。旧脚本在这里死等 14 帧就去找路线图，
            //   结果拿到 <null>，后面的 [a]/[d] 断言全部失效（报告里那些 "-1 → -1 方向键未生效"
            //   就是这么来的假失败，不是真 bug）。
            //   这里改成：先等 20 帧确认剧情弹出并跳过它，再进入第 70 步。
            Next(70, 20);
        }

        // 【M20 新增】跳过序章剧情，让流程回到"路线图"这一环
        static void Step70_SkipPrologue()
        {
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            Say("[c] 序章剧情面板=" + (story != null ? "已弹出" : "<无>"));

            if (story != null)
            {
                // 【节奏】必须先越过 StoryPanel.InputGuard(0.14s)，否则 K 会被当成打开瞬间的误触；
                //   Play 模式一帧可能几十毫秒，"等 10 帧"不可靠，因此这里按时间再等 0.3 秒。
                StoryDirector.Enabled = false;   // 保险：即使跳过失败，也不会挡住后续断言
                Call(story, "OnCancel");          // 等价于按 K / Esc
                StoryDirector.Enabled = true;
                Say("[c] 已跳过序章剧情");
            }

            Next(8, 12);
        }

        static void Step8_RouteMapOpened()
        {
            _panel = FindPanel("SuperSmashLike.UI.RouteMapPanel");
            _nav = NavOf(_panel);
            _idxBefore = _nav != null ? _nav.Index : -1;

            Say("");
            Say("[c] 路线图面板=" + (_panel != null ? _panel.name : "<null>")
                + "   Nav 项数=" + (_nav != null ? _nav.Items.Count : -1)
                + "   Index=" + _idxBefore);
            if (_nav != null)
            {
                for (int i = 0; i < _nav.Items.Count; i++)
                {
                    var sel = _nav.Items[i].Focus;
                    var rt = sel != null ? sel.transform as RectTransform : null;
                    Say("      [" + i + "] " + (sel != null ? sel.name : "<null>")
                        + "  x=" + (rt != null ? rt.anchoredPosition.x.ToString("0") : "?")
                        + "  y=" + (rt != null ? rt.anchoredPosition.y.ToString("0") : "?"));
                }
            }
            Shoot("M16_Panel_04_routemap.png");

            // 确定性检查：直接调用 NavList 的几何导航（Tick 在浏览态左右键就是调它），
            // 把"导航几何/状态"与"按键链路"两个可能的病灶分开定位。
            DeterministicHorizontal(+1, "→");
            DeterministicHorizontal(-1, "←");

            StartPulse(Key.RightArrow, 12, 9);
        }

        /// <summary>直接调用 NavList.MoveHorizontal（绕过按键），验证几何导航本身。</summary>
        static void DeterministicHorizontal(int dir, string label)
        {
            if (_nav == null) return;
            int before = _nav.Index;
            var m = typeof(NavList).GetMethod("MoveHorizontal",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null) { Say("[d] 未找到 NavList.MoveHorizontal（实现改了？）"); return; }
            m.Invoke(_nav, new object[] { dir });
            Say("[d·几何] 直接 MoveHorizontal(" + dir + ")（" + label + "）："
                + before + " → " + _nav.Index
                + " : " + (_nav.Index != before ? "几何导航正常" : "几何导航也动不了（真 BUG）"));
        }

        static void Step9_RouteMapAfterRight()
        {
            Shoot("M16_Panel_05_routemap_right.png");
            StartPulse(Key.LeftArrow, 12, 10);
        }

        static void Step10_RouteMapAfterLeft()
        {
            _idxBefore = _nav != null ? _nav.Index : -1;

            _applier = PanelApplier(_panel);
            _focusColorBefore = FocusColor(_nav);
            Say("[a] 路线图 Applier.manageButtons="
                + (_applier != null ? _applier.manageButtons.ToString() : "<无>"));
            if (_applier != null) Call(_applier, "Apply");
            var after = FocusColor(_nav);
            Say("[a] 模拟重扫：焦点色 " + Fmt(_focusColorBefore) + " → " + Fmt(after)
                + " : " + (Near(_focusColorBefore, after) ? "未被抹掉" : "被抹掉（BUG）"));

            Call(_panel, "OnCancel");   // 等价于按 K / 点「退出」
            Next(11, 12);
        }

        static void Step11_CancelRouteMap()
        {
            _panel = FindPanel("SuperSmashLike.UI.RouteMapPanel");
            Say("");
            Say("[c] 触发退出后：路线图面板=" + (_panel != null ? _panel.name : "<已关闭>")
                + "（期望 <已关闭>）");
            Next(12, 8);
        }

        // ---- 12~13. 地图选择页：打开瞬间不能出现"旧样式→新样式"的一闪 -------

        static void Step12_OpenStageSelect()
        {
            var gm = GameManager.Instance;
            if (gm == null) { Say("[flash] 无 GameManager，跳过"); Next(14, 4); return; }

            // 记录"打开前"的可见页，作为对照
            Say("");
            Say("[flash] 打开地图页前，可见页: " + Pages());

            gm.SwitchState(GameState.StageSelect);

            // 【关键】只等 1 帧就采样 —— 这正是玩家会看到"第一帧"的时刻。
            //   若此时缩略图仍是纯白占位/旧配色，说明"打开瞬间一闪"还没修好。
            Next(13, 1);
        }

        static void Step13_StageSelectSettled()
        {
            _stagePanel = FindPanel("SuperSmashLike.UI.StageSelectPanel");
            Say("[flash] 地图页面板=" + (_stagePanel != null ? _stagePanel.name : "<null>"));

            // 采样：缩略图颜色（白块 = 还没换肤）
            int white = 0, total = 0, warm = 0;
            var whites = new System.Text.StringBuilder();
            if (_stagePanel != null)
            {
                foreach (var img in _stagePanel.GetComponentsInChildren<Image>(true))
                {
                    if (img == null || !img.gameObject.activeInHierarchy) continue;
                    // 只把"无贴图的纯白"视为未换肤；有贴图的白 tint 是正常设计（缩略图/大图/整屏底）
                    if (img.sprite != null) { total++; continue; }
                    total++;
                    var c = img.color;
                    if (c.r > 0.9f && c.g > 0.9f && c.b > 0.9f && img.sprite == null)
                    {
                        white++;
                        var rt = img.rectTransform.rect;
                        whites.Append("\n        · ").Append(img.gameObject.name)
                              .Append(" (parent=").Append(img.transform.parent != null ? img.transform.parent.name : "-")
                              .Append(", sprite=").Append(img.sprite == null ? "null" : img.sprite.name)
                              .Append(", ").Append((int)Mathf.Abs(rt.width)).Append("x").Append((int)Mathf.Abs(rt.height))
                              .Append(", a=").Append(c.a.ToString("F2")).Append(")");
                    }
                    else if (c.r > c.b) warm++;
                }
            }
            Say("[flash] 第 1 帧采样：图形 " + total + " 个，纯白 " + white + " 个，暖色 " + warm + " 个");
            Say("[flash] 结论：" + (white == 0
                ? "打开瞬间已是最终配色（不闪）"
                : "打开瞬间仍有 " + white + " 个白块 → 会闪（未修好）"));
            Shoot("M16_Panel_07_stageselect_firstframe.png");
            if (white > 0) Say("[flash] 白块清单：" + whites.ToString());

            Next(14, 20);
        }

        static void Step14_Done()
        {
            var gm = GameManager.Instance;
            int alive = CountPanels("SuperSmashLike.UI.RouteMapPanel");
            string pages = Pages();
            Say("[c] 面板剩余=" + alive + "   GameState="
                + (gm != null ? gm.CurrentGameState.ToString() : "<null>")
                + "   可见页: " + pages);

            // 【修正断言·原脚本自相矛盾】路线图退出（第 11 步）早已在 Step11 验证过
            //   "面板已关"；而第 12 步为了拍"地图页第一帧"主动把状态切到了 StageSelect。
            //   到第 14 步再要求 GameState==Title，永远不可能成立 ——
            //   这条"仍然卡住（BUG）"是**断言写错**，不是产品问题。
            //   现在只断言"路线图确实关掉了、且没回到主菜单的路线图状态"。
            bool closed = alive == 0;
            Say("[c] 结论：" + (closed
                ? "路线图已关闭（正确；当前状态由第 12 步主动切到 StageSelect 导致）"
                : "路线图仍存活（BUG）"));
            Shoot("M16_Panel_06_after_cancel_routemap.png");
            Finish("验证完成");
        }

        // ------------------------------------------------------------------
        // 收尾
        // ------------------------------------------------------------------

        static void Finish(string why)
        {
            Running = false;
            Say("");
            Say("=== 结束：" + why + " ===");
            Debug.Log("[PanelFlow] 报告：" + ReportPath);
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }

        // ------------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------------

        static void Say(string line)
        {
            Debug.Log("[PanelFlow] " + line);
            try
            {
                File.AppendAllText(ReportPath, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { /* 报告写不进去不影响验证 */ }
        }

        static Transform MainCanvas()
        {
            foreach (var c in Resources.FindObjectsOfTypeAll<Canvas>())
            {
                if (c == null || !c.isRootCanvas) continue;
                if (!c.gameObject.scene.IsValid()) continue;
                if (c.transform.Find("TitlePanel") != null) return c.transform;
            }
            return null;
        }

        static string Pages()
        {
            var root = MainCanvas();
            if (root == null) return "<无主 Canvas>";
            var sb = new StringBuilder();
            foreach (Transform c in root)
                if (c.gameObject.activeSelf) sb.Append(c.name).Append(' ');
            return sb.ToString().Trim();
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

        static int CountPanels(string typeName)
        {
            var t = typeof(UISkin).Assembly.GetType(typeName);
            if (t == null) return -1;
            int n = 0;
            foreach (var o in Resources.FindObjectsOfTypeAll(t))
            {
                var c = o as Component;
                if (c != null && c.gameObject.scene.IsValid()) n++;
            }
            return n;
        }

        static UISkinApplier PanelApplier(Component panel)
        {
            if (panel == null) return null;
            var canvas = panel.GetComponentInChildren<Canvas>(true);
            return canvas != null ? canvas.GetComponent<UISkinApplier>() : null;
        }

        static NavList NavOf(Component panel)
        {
            if (panel == null) return null;
            var t = panel.GetType();
            while (t != null)
            {
                var f = t.GetField("Nav", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) return f.GetValue(panel) as NavList;
                t = t.BaseType;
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
        }

        static Color FocusColor(NavList nav)
        {
            var sel = nav?.CurrentFocus;
            if (sel == null) return new Color(-1f, -1f, -1f, -1f);
            var img = sel.targetGraphic as Image;
            return img != null ? img.color : new Color(-2f, -2f, -2f, -2f);
        }

        static bool Near(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 0.02f && Mathf.Abs(a.g - b.g) < 0.02f
                   && Mathf.Abs(a.b - b.b) < 0.02f && Mathf.Abs(a.a - b.a) < 0.02f;
        }

        static string Fmt(Color c)
        {
            return "(" + c.r.ToString("0.00") + "," + c.g.ToString("0.00") + ","
                   + c.b.ToString("0.00") + "," + c.a.ToString("0.00") + ")";
        }

        static void PressKey(Key k)
        {
            var kb = Keyboard.current;
            if (kb == null) { Say("    · [warn] 没有键盘设备，无法模拟按键"); return; }
            // 【注意】必须写全名 UnityEngine.InputSystem.
            //   本工程自带 SuperSmashLike.InputSystem 命名空间，
            //   在本命名空间里裸写 `InputSystem.Xxx` 会解析到它 → error CS0234。
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new KeyboardState(k));
            Say("    · 模拟按键 " + k);
        }

        static void ReleaseKeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new KeyboardState());
        }

        static void Shoot(string file)
        {
            try
            {
                var root = Directory.GetParent(Application.dataPath)?.FullName;
                if (root == null) return;
                var path = Path.Combine(root, ShotDir, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                ScreenCapture.CaptureScreenshot(path);
                Say("    · 截图 " + ShotDir + "/" + file);
            }
            catch (Exception e) { Say("    · 截图失败：" + e.Message); }
        }
    }
}
