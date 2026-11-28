using System.Collections.Generic;
using System.Text;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// UISkinBakeWizard — 把「运行时换皮」烘焙进资产（M16）
// ------------------------------------------------------------
// 【为什么需要这个工具】
//   UISkinApplier 是一层**运行时**换皮：它在场景加载后扫一遍 Canvas，
//   把旧主题留下的颜色/贴图改成暖金主题。好处是不用动几十个手搭的预制体，
//   代价是：
//     · 每次开面板都要扫一遍 Graphic（还有 0.5s 一次的漂移校正）
//     · 打开面板的第一帧会露出旧配色（先旧后新）
//     · 界面最终长什么样由代码决定，在 Scene/Inspector 里看不出来
//   这个向导把"那一次运行时修改"的结果**写回资产**（场景 + UI 预制体），
//   于是皮肤变成数据，运行时那层就变成"空跑"（计数全 0）。
//
// 【验收门槛】烘焙后用 Diagnose() 再跑一次 Apply，正确的结果是：
//     bg=0  button=0  text=0  drift=0
//   任何一项 > 0 都说明"还有东西在靠运行时修"，报告里会列出是哪张资产。
//
// 【注意】烘焙是**冻结**：以后改了 UITheme.asset 的颜色，不会自动反映到已烘焙的
//   场景/预制体上，必须重新跑一次本向导。
//
// 菜单：SuperSmashLike → 46. Bake UI Skin into Assets (M16)
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class UISkinBakeWizard
    {
        private const string ScenePath = "Assets/_Game/Scenes/BattleTest.unity";
        private const string ThemePath = "Assets/_Game/Resources/UITheme.asset";

        /// <summary>需要一并烘焙的 UI 预制体（它们会被运行时 Instantiate）。</summary>
        private static readonly string[] UiPrefabs =
        {
            "Assets/_Game/Prefabs/UI/Card.prefab",
            "Assets/_Game/Prefabs/UI/MoveListItem.prefab",
            "Assets/_Game/Prefabs/UI/FrameMeter.prefab",
            "Assets/_Game/Prefabs/UI/UI_HUD.prefab",
        };

        [MenuItem("SuperSmashLike/46. Bake UI Skin into Assets (M16)", false, 46)]
        public static void BakeMenu()
        {
            if (!EditorUtility.DisplayDialog(
                    "烘焙 UI 皮肤",
                    "把当前运行时换皮的结果写入 BattleTest 场景与 4 个 UI 预制体。\n\n" +
                    "· 这是**不可逆的资产改写**（可撤销：git checkout）\n" +
                    "· 之后改 UITheme 颜色不会自动生效，需重新烘焙\n\n" +
                    "继续？", "烘焙", "取消"))
                return;

            string report = Bake();
            Debug.Log(report);
            EditorUtility.DisplayDialog("烘焙完成", report, "好");
        }

        [MenuItem("SuperSmashLike/47. Diagnose UI Skin Drift (M16)", false, 47)]
        public static void DiagnoseMenu()
        {
            string report = Diagnose();
            Debug.Log(report);
            EditorUtility.DisplayDialog("皮肤漂移诊断", report, "好");
        }

        // ============================================================
        // 只读诊断：不改任何资产，只报告"还有多少东西靠运行时修"
        // ============================================================
        public static string Diagnose()
        {
            var sb = new StringBuilder();
            sb.AppendLine("皮肤漂移诊断（只读）");
            sb.AppendLine("理想值：全部 0（= 皮肤已写进资产，运行时无需修）");
            sb.AppendLine();

            var theme = AssetDatabase.LoadAssetAtPath<UIThemeAsset>(ThemePath);
            if (theme == null) return "UITheme.asset 加载失败";
            UISkin.SetTheme(theme);

            // ---- 场景 ----
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var canvas = FindRootCanvas();
            if (canvas != null)
            {
                var applier = canvas.GetComponent<UISkinApplier>() ?? canvas.gameObject.AddComponent<UISkinApplier>();
                applier.Apply();     // 第一次：把旧值修成新值（这一步的变化量 = 还没烘焙的量）
                int bg1 = applier.lastBgChanges, btn1 = applier.lastButtonChanges,
                    txt1 = applier.lastTextChanges, drift1 = applier.lastDriftFixes;

                applier.Apply();     // 第二次：如果已烘焙，这次应该几乎为 0
                int bg2 = applier.lastBgChanges, btn2 = applier.lastButtonChanges,
                    txt2 = applier.lastTextChanges, drift2 = applier.lastDriftFixes;

                sb.AppendLine($"[场景] BattleTest.unity / Canvas");
                sb.AppendLine($"   第 1 次 Apply：bg={bg1} button={btn1} text={txt1} drift={drift1}");
                sb.AppendLine($"   第 2 次 Apply：bg={bg2} button={btn2} text={txt2} drift={drift2}   ← 未烘焙量");
            }
            else sb.AppendLine("[场景] 找不到根 Canvas");
            EditorSceneManager.CloseScene(scene, true);

            // ---- 预制体 ----
            foreach (var path in UiPrefabs)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) { sb.AppendLine($"[预制体] {path} 不存在"); continue; }

                var contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var applier = contents.GetComponent<UISkinApplier>();
                    bool added = false;
                    if (applier == null) { applier = contents.AddComponent<UISkinApplier>(); added = true; }
                    applier.Apply();
                    int bg1 = applier.lastBgChanges, btn1 = applier.lastButtonChanges,
                        txt1 = applier.lastTextChanges, drift1 = applier.lastDriftFixes;
                    applier.Apply();
                    int bg2 = applier.lastBgChanges, btn2 = applier.lastButtonChanges,
                        txt2 = applier.lastTextChanges, drift2 = applier.lastDriftFixes;

                    sb.AppendLine($"[预制体] {System.IO.Path.GetFileName(path)}" + (added ? "（原本没有 Applier）" : ""));
                    sb.AppendLine($"   第 1 次 Apply：bg={bg1} button={btn1} text={txt1} drift={drift1}");
                    sb.AppendLine($"   第 2 次 Apply：bg={bg2} button={btn2} text={txt2} drift={drift2}   ← 未烘焙量");
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
            }

            return sb.ToString();
        }

        // ============================================================
        // 烘焙：把运行时改出来的值写回资产
        // ------------------------------------------------------------
        // 关键顺序：先 Apply()（在编辑器里跑一遍运行时逻辑），
        // 再 SaveScene / SaveAsPrefabAsset。这样存下去的就是"改完之后"的值。
        // 场景里**不保留** UISkinApplier 组件：烘焙之后它没必要再跑
        // （运行时_仍需要_它兜底的只有赛事面板那种纯代码自建 Canvas，它们自己挂）。
        // ============================================================
        public static string Bake()
        {
            var sb = new StringBuilder();
            sb.AppendLine("UI 皮肤烘焙");
            sb.AppendLine();

            var theme = AssetDatabase.LoadAssetAtPath<UIThemeAsset>(ThemePath);
            if (theme == null) return "UITheme.asset 加载失败，已中止";
            UISkin.SetTheme(theme);

            int bakedScene = 0, bakedPrefabs = 0;

            // ---------- 1. 场景 ----------
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var canvas = FindRootCanvas();
            if (canvas != null)
            {
                var applier = canvas.GetComponent<UISkinApplier>();
                bool added = false;
                if (applier == null) { applier = canvas.gameObject.AddComponent<UISkinApplier>(); added = true; }

                applier.Apply();
                int bg = applier.lastBgChanges, btn = applier.lastButtonChanges,
                    txt = applier.lastTextChanges, drift = applier.lastDriftFixes;
                sb.AppendLine($"[场景] Canvas：已写入 bg={bg} button={btn} text={txt} drift={drift}");

                // 烘焙后不再需要运行时组件（自己挂的那个要移除；原本就有的保留但关掉）
                if (added) Object.DestroyImmediate(applier, true);
                else applier.enabled = false;

                EditorSceneManager.MarkSceneDirty(scene);
                bool ok = EditorSceneManager.SaveScene(scene);
                sb.AppendLine($"[场景] 保存 BattleTest.unity：{(ok ? "成功" : "失败")}");
                bakedScene = ok ? 1 : 0;
            }
            else sb.AppendLine("[场景] 找不到根 Canvas，跳过");

            // ---------- 2. UI 预制体 ----------
            foreach (var path in UiPrefabs)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                {
                    sb.AppendLine($"[预制体] {path} 不存在，跳过");
                    continue;
                }

                var contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var applier = contents.GetComponent<UISkinApplier>();
                    if (applier == null) applier = contents.AddComponent<UISkinApplier>();

                    applier.Apply();
                    int bg = applier.lastBgChanges, btn = applier.lastButtonChanges,
                        txt = applier.lastTextChanges, drift = applier.lastDriftFixes;

                    // 存盘前把这个临时组件摘掉（它只是干活的工具，不该留在资源里）
                    Object.DestroyImmediate(applier, true);

                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    sb.AppendLine($"[预制体] {System.IO.Path.GetFileName(path)}：已写入 bg={bg} button={btn} text={txt} drift={drift}");
                    bakedPrefabs++;
                }
                catch (System.Exception e)
                {
                    sb.AppendLine($"[预制体] {path} 烘焙失败：{e.GetType().Name}: {e.Message}");
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // ---------- 3. 复检 ----------
            sb.AppendLine();
            sb.AppendLine($"烘焙完成：场景 {bakedScene} 个 + 预制体 {bakedPrefabs} 个。");
            sb.AppendLine("复检（第 2 次 Apply 的未烘焙量）请跑菜单 47. Diagnose UI Skin Drift。");
            return sb.ToString();
        }

        private static Canvas FindRootCanvas()
        {
            foreach (var c in Object.FindObjectsOfType<Canvas>())
                if (c.transform.parent == null) return c;
            return null;
        }
    }
}
