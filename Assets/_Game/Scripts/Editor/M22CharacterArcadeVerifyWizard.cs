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
// M22CharacterArcadeVerifyWizard.cs —— 角色专属冒险章节：结构验证
// ----------------------------------------------------------------------------
// 【要回答的问题】
//   主人要的是"每个角色都有自己的剧情故事，按角色走对应关卡"。必须证明：
//     a) 冒险模式入口会先进选人（而不是直接开面板）
//     b) 六个角色各自解析到**不同**的章节标题、序章、尾声、落败
//     c) 同一张地图经过角色档案改写后，关卡名与 Boss 对手都不同
//     d) 选人 → 冒险面板 → 开始闯关 → 序章，这条链路真的跑得通
//
// 【做法】先关剧情开关（剧情是交互式的，会卡住自动流程），
//   纯逻辑部分逐个角色算一遍；链路部分走真实入口（选人确认回调）。
//
// 使用：菜单 SuperSmashLike/51. Verify Character Arcade (M22)
//   报告：G:/OpenCode/UnityClientDev/_m22_check/character_arcade_report.txt
// ============================================================================
namespace SuperSmashLike.EditorTools
{
    public static class M22CharacterArcadeVerifyWizard
    {
        const string KeyRunning = "M22Arcade.running";
        const string KeyStep = "M22Arcade.step";
        const string KeyWait = "M22Arcade.waitFrame";

        static readonly string ReportPath =
            "G:/OpenCode/UnityClientDev/_m22_check/character_arcade_report.txt";

        static bool Running { get => SessionState.GetBool(KeyRunning, false); set => SessionState.SetBool(KeyRunning, value); }
        static int Step { get => SessionState.GetInt(KeyStep, 0); set => SessionState.SetInt(KeyStep, value); }
        static int WaitFrame { get => SessionState.GetInt(KeyWait, 0); set => SessionState.SetInt(KeyWait, value); }

        [InitializeOnLoadMethod]
        static void Init()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        [MenuItem("SuperSmashLike/51. Verify Character Arcade (M22)", false, 51)]
        public static void Run()
        {
            if (Running) { Debug.LogWarning("[M22Arcade] 已在运行"); return; }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath,
                    "=== 角色专属冒险章节验证 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===\n",
                    new UTF8Encoding(false));
            }
            catch (Exception e) { Debug.LogWarning("[M22Arcade] 报告创建失败：" + e.Message); }

            Running = true; Step = 0; WaitFrame = 0;

            if (!EditorApplication.isPlaying)
            {
                Say("请求进入 Play 模式");
                EditorApplication.isPlaying = true;
            }
        }

        static void Tick()
        {
            if (!Running || !EditorApplication.isPlaying) return;
            if (Time.frameCount < WaitFrame) return;

            try
            {
                switch (Step)
                {
                    case 0: Step0_PerCharacterData(); break;
                    case 1: Step1_EnterFromMainMenu(); break;
                    case 2: Step2_CharacterSelectShown(); break;
                    case 3: Step3_ArcadePanelAfterSelect(); break;
                    case 4: Step4_StartRunPrologue(); break;
                    default: Finish("验证完成"); break;
                }
            }
            catch (Exception e)
            {
                Say("[FAIL] 第 " + Step + " 步异常：" + e);
                Finish("异常中止");
            }
        }

        // ---- 0. 逐角色：章节 / 剧情 / 关卡名是否真的不同 ----
        static void Step0_PerCharacterData()
        {
            Say("");
            Say("========== A. 六个角色的章节数据 ==========");

            string[] names = { "FD_Knight", "FD_Archer", "FD_Mage", "FD_Barbarian", "FD_Rogue", "FD_Paladin" };
            var seenChapter = new System.Collections.Generic.HashSet<string>();
            var seenStage = new System.Collections.Generic.HashSet<string>();
            var seenBoss = new System.Collections.Generic.HashSet<string>();
            int ok = 0;

            foreach (var assetName in names)
            {
                var fd = FindFighterData(assetName);
                if (fd == null) { Say($"  {assetName}: 找不到资产，跳过"); continue; }

                var p = ArcadeCharacterCatalog.Resolve(fd);
                if (p == null) { Say($"  {assetName}: 无档案"); continue; }

                var map = BranchMap.BuildArcade(1);
                p.ApplyTo(map);
                var row1 = System.Linq.Enumerable.ToList(map.Row(1));
                var boss = map.Nodes[map.Nodes.Count - 1];

                bool hasPro = StoryScript.Find(p.prologueId) != null;
                bool hasEnd = StoryScript.Find(p.endingId) != null;
                bool hasDef = StoryScript.Find(p.defeatId) != null;

                Say($"  {p.fighterDisplayName,-4} 章节={p.chapterTitle}");
                Say($"       序章={p.prologueId}({(hasPro ? "有" : "缺")})"
                    + $" 尾声={p.endingId}({(hasEnd ? "有" : "缺")})"
                    + $" 落败={p.defeatId}({(hasDef ? "有" : "缺")})");
                Say($"       第2层=[{row1[0].label} / {row1[1].label}]  终章={boss.label} Boss={boss.opponentFighter}");

                seenChapter.Add(p.chapterTitle);
                seenStage.Add(row1[0].label + "|" + row1[1].label);
                seenBoss.Add(boss.label);

                if (hasPro && hasEnd && hasDef) ok++;
            }

            Say("");
            Say("[A] 有完整剧情的角色数 = " + ok + " / 6");
            Say("[A] 不同章节标题数 = " + seenChapter.Count + "（应 6）");
            Say("[A] 不同关卡组合数 = " + seenStage.Count + "（应 6）");
            Say("[A] 不同终章名数 = " + seenBoss.Count + "（应 6）");
            Say("[A] 结论：" + (ok == 6 && seenChapter.Count == 6 && seenStage.Count == 6 && seenBoss.Count == 6
                ? "六个角色完全独立（正确）"
                : "角色之间有串味（需查）"));

            Next(1, 4);
        }

        // ---- 1. 从主菜单点「冒险模式」→ 应先出选人 ----
        static void Step1_EnterFromMainMenu()
        {
            Say("");
            Say("========== B. 入口链路 ==========");

            StoryDirector.Enabled = false;   // 剧情另验，这里只验流程

            var cm = CompetitionManager.EnsureInstance();
            cm.OpenCharacterSelectForArcade();

            Say("[B] 调用了 OpenCharacterSelectForArcade()（等价于点「冒险模式」）");
            Next(2, 10);
        }

        static void Step2_CharacterSelectShown()
        {
            var gm = GameManager.Instance;
            var select = FindPanel("SuperSmashLike.UI.CharacterSelectPanel");
            var arcade = FindPanel("SuperSmashLike.UI.ArcadePanel");

            Say("[B] 当前状态=" + (gm != null ? gm.CurrentGameState.ToString() : "<null>")
                + "   选人界面=" + (select != null && select.gameObject.activeInHierarchy ? "已显示" : "<未显示>")
                + "   冒险面板=" + (arcade != null ? "已弹出（顺序错了）" : "未弹出（正确）"));

            bool ok = gm != null && gm.CurrentGameState == GameState.CharacterSelect
                      && arcade == null
                      && gm.competitionMatchRequested;

            Say("[B] 结论：" + (ok
                ? "冒险模式先进选人、不直接开面板（正确）"
                : "入口顺序不对（需查）"));

            // 模拟"玩家选好角色并确认"
            var fd = FindFighterData("FD_Mage");   // 故意选法师，验证确实切到法师线
            if (fd != null && gm != null)
            {
                gm.gameSettings.SetSelection(0, fd);
                Say("[B] 已把 P1 选为 FD_Mage（法师）以验证角色切换");
            }

            CompetitionManager.Instance?.ResolveSelectionFollowUp();
            Next(3, 10);
        }

        static void Step3_ArcadePanelAfterSelect()
        {
            var arcade = FindPanel("SuperSmashLike.UI.ArcadePanel");
            var cm = CompetitionManager.Instance;
            string chapter = cm != null && cm.ArcadeProfile != null ? cm.ArcadeProfile.chapterTitle : "<null>";

            Say("[B] 选人确认后：冒险面板=" + (arcade != null ? "已打开" : "<未打开>")
                + "   当前档案=" + chapter);
            Say("[B] 结论：" + (arcade != null && chapter.Contains("星辉")
                ? "选法师后进入了星辉之章（正确）"
                : "没有按所选角色切换章节（需查）"));

            Shoot("M22_01_arcade_panel_mage.png");

            // 点「开始闯关」
            Call(arcade, "StartArcade");
            Next(4, 8);
        }

        static void Step4_StartRunPrologue()
        {
            var cm = CompetitionManager.Instance;
            var story = FindPanel("SuperSmashLike.UI.StoryPanel");
            var route = FindPanel("SuperSmashLike.UI.RouteMapPanel");

            Say("[B] 点开始闯关后：剧情=" + (story != null ? "已弹出" : "<无（剧情开关被关，属正常）>")
                + "   路线图=" + (route != null ? "已打开" : "<未打开>"));

            if (cm != null && cm.ArcadeMap != null)
            {
                var boss = cm.ArcadeMap.Nodes[cm.ArcadeMap.Nodes.Count - 1];
                Say("[B] 本局地图终章=" + boss.label + "  Boss=" + boss.opponentFighter
                    + "   层数=" + cm.ArcadeMap.RowCount);
                Say("[B] 结论：" + (boss.label.Contains("吞光者")
                    ? "法师局的地图已按法师线生成（正确）"
                    : "地图没有按角色改写（需查）"));
            }

            StoryDirector.Enabled = true;
            Shoot("M22_02_routemap_mage.png");
            Next(9, 4);
        }

        // ------------------------------------------------------------------
        static FighterData FindFighterData(string assetName)
        {
            const string dir = "Assets/_Game/ScriptableObjects/Characters/";
            var fd = AssetDatabase.LoadAssetAtPath<FighterData>(dir + assetName + ".asset");
            if (fd != null) return fd;

            // 兜底：从 GameSettings 的可选列表里按名找
            var gm = GameManager.Instance;
            var pool = gm != null && gm.gameSettings != null ? gm.gameSettings.GetSelectableFighters() : null;
            if (pool != null)
                foreach (var f in pool)
                    if (f != null && f.name == assetName) return f;
            return null;
        }

        static void Finish(string why)
        {
            Running = false;
            StoryDirector.Enabled = true;
            Say("");
            Say("=== 结束：" + why + " ===");
            Debug.Log("[M22Arcade] 报告：" + ReportPath);
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }

        static void Next(int step, int waitFrames)
        {
            Step = step;
            WaitFrame = Time.frameCount + waitFrames;
        }

        static void Say(string line)
        {
            Debug.Log("[M22Arcade] " + line);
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

        // 同步渲染当前赛事面板（冒险面板 / 路线图）到 PNG
        // 【为什么不用 ScreenCapture】它帧末才写盘，紧接着切面板就会拍成下一帧画面。
        static void Shoot(string file)
        {
            try
            {
                const int W = 1920, H = 1080, UILayer = 5;
                var host = FindPanel("SuperSmashLike.UI.ArcadePanel")
                        ?? FindPanel("SuperSmashLike.UI.RouteMapPanel")
                        ?? FindPanel("SuperSmashLike.UI.StoryPanel");
                if (host == null) { Say("    · [warn] 无面板可拍"); return; }

                var canvas = host.GetComponentInChildren<Canvas>(true);
                if (canvas == null) { Say("    · [warn] 面板无 Canvas"); return; }

                var oldMode = canvas.renderMode;
                var oldCam = canvas.worldCamera;
                var oldOrder = canvas.sortingOrder;

                var camGo = new GameObject("M22_ShootCam", typeof(Camera));
                var cam = camGo.GetComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = 5.4f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.06f, 0.04f, 0.03f, 1f);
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

                var root = Directory.GetParent(Application.dataPath)?.FullName;
                var dir = Path.Combine(root ?? ".", "Assets/_Game/Art/StoryPreview");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, file), tex.EncodeToPNG());

                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(camGo);

                canvas.renderMode = oldMode;
                canvas.worldCamera = oldCam;
                canvas.sortingOrder = oldOrder;

                Say("    · 截图 Assets/_Game/Art/StoryPreview/" + file);
            }
            catch (Exception e) { Say("    · 截图失败：" + e.Message); }
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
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
    }
}
