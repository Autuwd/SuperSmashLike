using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// ============================================================
// StageBuilderWindow — 「场景搭建器」一键工具（M16）
// ------------------------------------------------------------
// 解决什么问题：
//   一键搭建舞台的功能早就有了（StageVisualWizard.Run），但它埋在
//   SuperSmashLike 菜单的 65 个条目里，而且菜单编号已经撞车
//   （41 出现 5 次、42 出现 5 次、43 出现 4 次），根本找不到。
//   更麻烦的是它只能"5 张一起全建"，改一张图的雾色也要等全套重跑。
//
// 这个窗口把能力收拢成一处：
//   · 勾选要建哪几张舞台（默认只勾三张主图）
//   · 「强制重建贴图」开关（改了调色板但忘了 bump 版本号时用）
//   · 「搭完自动出验证图」开关（3 张 × 5 机位，960x540 PNG）
//   · 一个大按钮 = 一键搭建
//   · 结果区内联显示每张图成功/失败，失败带异常摘要（不再只看 Console）
//
// 菜单：SuperSmashLike → ★ 场景搭建器（一键）
// 批处理入口：StageBuilderWindow.BuildAndReport(names, force, verify)
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public class StageBuilderWindow : EditorWindow
    {
        private const string MenuPath = "SuperSmashLike/★ 场景搭建器（一键）";

        /// <summary>默认只勾三张主图 —— 斗兽场/高塔是支线，日常调参用不到。</summary>
        private static readonly bool[] DefaultSelection = { true, true, true, false, false };

        private bool[] _selected = (bool[])DefaultSelection.Clone();
        private bool _forceRebuildTextures;
        private bool _autoVerify = true;

        private Vector2 _scroll;
        private string _lastResult = "";
        private int _lastBuiltCount;
        private int _lastFailedCount;

        [MenuItem(MenuPath, false, 0)]
        public static void Open()
        {
            var w = GetWindow<StageBuilderWindow>(false, "场景搭建器", true);
            w.minSize = new Vector2(430f, 520f);
            w.Show();
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("一键搭建舞台", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "只改外观：材质 / 天穹 / 地面扩展 / 外围点缀 / 光照与雾 / 缩略图。\n" +
                "平台位置、缩放、碰撞体、出生点、出界边界一律不动（手感零风险）。",
                MessageType.Info);

            DrawStageList();
            DrawOptions();
            DrawActionButtons();
            DrawResult();

            EditorGUILayout.EndScrollView();
        }

        private void DrawStageList()
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("要搭建的舞台", EditorStyles.boldLabel);

            var names = StageVisualWizard.AllStageNames;
            if (_selected == null || _selected.Length != names.Length)
                _selected = (bool[])DefaultSelection.Clone();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("全选", EditorStyles.miniButtonLeft, GUILayout.Width(56)))
                for (int i = 0; i < _selected.Length; i++) _selected[i] = true;
            if (GUILayout.Button("全不选", EditorStyles.miniButtonMid, GUILayout.Width(64)))
                for (int i = 0; i < _selected.Length; i++) _selected[i] = false;
            if (GUILayout.Button("恢复默认", EditorStyles.miniButtonRight, GUILayout.Width(72)))
                _selected = (bool[])DefaultSelection.Clone();
            GUILayout.FlexibleSpace();
            int sel = 0;
            foreach (var b in _selected) if (b) sel++;
            EditorGUILayout.LabelField($"已选 {sel} / {names.Length}", GUILayout.Width(96));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(2);
            for (int i = 0; i < names.Length; i++)
            {
                EditorGUILayout.BeginHorizontal();
                _selected[i] = EditorGUILayout.ToggleLeft(
                    $"{StageVisualWizard.DisplayNameOf(names[i])}  ({names[i]})",
                    _selected[i], GUILayout.Width(300));
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("预览", EditorStyles.miniButton, GUILayout.Width(46)))
                    PingPrefab(names[i]);
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawOptions()
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("选项", EditorStyles.boldLabel);
            _forceRebuildTextures = EditorGUILayout.ToggleLeft(
                "强制重建贴图缓存（改了调色板后用）", _forceRebuildTextures);
            _autoVerify = EditorGUILayout.ToggleLeft(
                "搭完自动生成验证渲染图（3 图 × 5 机位）", _autoVerify);
        }

        private void DrawActionButtons()
        {
            EditorGUILayout.Space(10);

            int sel = 0;
            foreach (var b in _selected) if (b) sel++;

            using (new EditorGUI.DisabledScope(sel == 0))
            {
                var label = sel == 0 ? "一键搭建（先勾选舞台）"
                                     : $"一键搭建（{sel} 张）";
                var oldBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.55f, 0.85f, 0.55f);
                if (GUILayout.Button(label, GUILayout.Height(38)))
                    BuildSelected();
                GUI.backgroundColor = oldBg;
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("只出验证图（不重建）", GUILayout.Height(24)))
            {
                StageVisualWizard.RunVerify();
                _lastResult = "验证渲染完成 → Assets/_Game/Art/StageVerify";
                _lastBuiltCount = _lastFailedCount = 0;
            }
            if (GUILayout.Button("打开验证图目录", GUILayout.Height(24)))
                EditorUtility.RevealInFinder("Assets/_Game/Art/StageVerify");
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("打开场景 BattleTest", GUILayout.Height(24)))
                OpenBattleTest();
            if (GUILayout.Button("全部重来（5 张 + 验证）", GUILayout.Height(24)))
            {
                for (int i = 0; i < _selected.Length; i++) _selected[i] = true;
                BuildSelected();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawResult()
        {
            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("上次结果", EditorStyles.boldLabel);

            if (string.IsNullOrEmpty(_lastResult))
            {
                EditorGUILayout.HelpBox("还没有执行过。", MessageType.None);
                return;
            }

            var type = _lastFailedCount > 0 ? MessageType.Warning
                     : (_lastBuiltCount > 0 ? MessageType.Info : MessageType.None);
            EditorGUILayout.HelpBox(_lastResult, type);
        }

        private void BuildSelected()
        {
            var names = new List<string>();
            var all = StageVisualWizard.AllStageNames;
            for (int i = 0; i < all.Length && i < _selected.Length; i++)
                if (_selected[i]) names.Add(all[i]);

            try
            {
                AssetDatabase.SaveAssets();
                var results = StageVisualWizard.BuildStages(names.ToArray(), _forceRebuildTextures);

                int ok = 0, fail = 0;
                var okList = new List<string>();
                var failList = new List<string>();
                foreach (var r in results)
                {
                    if (r.StartsWith("[失败]")) { fail++; failList.Add(r); }
                    else { ok++; okList.Add(StageVisualWizard.DisplayNameOf(r)); }
                }

                if (_autoVerify && ok > 0)
                    StageVisualWizard.RunVerify();

                _lastBuiltCount = ok;
                _lastFailedCount = fail;

                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"成功 {ok} 张：{string.Join("、", okList)}");
                if (fail > 0) sb.AppendLine($"失败 {fail} 张：{string.Join("；", failList)}");
                if (_autoVerify && ok > 0) sb.AppendLine("验证图已输出到 Assets/_Game/Art/StageVerify");
                _lastResult = sb.ToString();

                Debug.Log("[StageBuilder] " + _lastResult.Replace("\n", " "));
                if (fail == 0 && ok > 0) EditorUtility.RevealInFinder("Assets/_Game/Art/StageVerify");
            }
            catch (System.Exception e)
            {
                _lastBuiltCount = 0;
                _lastFailedCount = 1;
                _lastResult = $"搭建过程抛异常：{e.GetType().Name}: {e.Message}\n（详细堆栈见 Console）";
                Debug.LogException(e);
            }
            Repaint();
        }

        private static void PingPrefab(string prefabName)
        {
            var p = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/_Game/Prefabs/Stages/{prefabName}.prefab");
            if (p != null) { Selection.activeObject = p; EditorGUIUtility.PingObject(p); }
            else Debug.LogWarning($"[StageBuilder] 预制体不存在：{prefabName}");
        }

        private static void OpenBattleTest()
        {
            const string path = "Assets/_Game/Scenes/BattleTest.unity";
            if (UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Single);
        }

        // ============================================================
        // 无 GUI 入口（批处理 / MCP 脚本调用）
        // ------------------------------------------------------------
        // 窗口按钮与这里共用同一条路径，所以"窗口能用"就等于"批处理能用"，
        // 不会出现"UI 一套、脚本另一套"的分叉。
        // ============================================================
        /// <summary>
        /// 搭建指定舞台并返回人类可读报告（不依赖窗口实例）。
        /// names 传 null/空 → 建全部 5 张。
        /// </summary>
        public static string BuildAndReport(string[] names, bool forceRebuildTextures, bool verify)
        {
            var results = StageVisualWizard.BuildStages(names, forceRebuildTextures);

            int ok = 0, fail = 0;
            var sb = new System.Text.StringBuilder();
            sb.Append("[场景搭建器] ");
            foreach (var r in results)
            {
                if (r.StartsWith("[失败]")) { fail++; sb.Append($"\n  ✗ {r}"); }
                else { ok++; sb.Append($"\n  ✓ {r}（{StageVisualWizard.DisplayNameOf(r)}）"); }
            }

            if (verify && ok > 0)
            {
                StageVisualWizard.RunVerify();
                sb.Append("\n  验证图 → Assets/_Game/Art/StageVerify");
            }

            sb.Append($"\n合计：成功 {ok} / 失败 {fail}（共 {results.Count}）");
            return sb.ToString();
        }
    }
}
