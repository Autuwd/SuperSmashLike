using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// ============================================================
// M13VerifyWizard — M13 交付自检（编辑器工具，只读）
// 职责：一次性核对本次改动的全部产物是否就位，输出结构化报告。
// 使用：-batchmode -executeMethod SuperSmashLike.EditorTools.M13VerifyWizard.Run
// 【注意】只读：不创建、不修改任何资产
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class M13VerifyWizard
    {
        public static void Run()
        {
            var report = new List<string>();
            int fail = 0;

            void Check(string name, bool ok, string detail = "")
            {
                report.Add($"{(ok ? "OK  " : "FAIL")} | {name} {detail}");
                if (!ok) fail++;
            }

            // ---- 1. 主题资产 ----
            var theme = AssetDatabase.LoadAssetAtPath<UI.UIThemeAsset>(
                "Assets/_Game/Resources/UITheme.asset");
            Check("UITheme.asset 存在", theme != null);
            if (theme != null)
            {
                Check("  正文字体", theme.bodyFont != null, theme.bodyFont != null ? theme.bodyFont.name : "");
                Check("  标题字体", theme.titleFont != null, theme.titleFont != null ? theme.titleFont.name : "");
                Check("  数字字体", theme.numberFont != null, theme.numberFont != null ? theme.numberFont.name : "");
                Check("  面板大框", theme.panelFrame != null, theme.panelFrame != null ? theme.panelFrame.name : "");
                Check("  卡片框", theme.cardFrame != null);
                Check("  按钮框", theme.buttonFrame != null);
                Check("  羊皮纸", theme.parchment != null);
                Check("  菱形框", theme.diamond != null);
                Check("  横幅", theme.banner != null);
                Check("  条状槽", theme.barTrack != null);
                Check("  条状填充", theme.barFill != null);
            }

            // ---- 2. 运行时类型 ----
            Check("UISkin", Exists("SuperSmashLike.UI.UISkin"));
            Check("UISkinApplier", Exists("SuperSmashLike.UI.UISkinApplier"));
            Check("UIThemeAsset", Exists("SuperSmashLike.UI.UIThemeAsset"));
            Check("StageAtmosphere", Exists("SuperSmashLike.Stage.StageAtmosphere"));
            Check("StagePostFX", Exists("SuperSmashLike.Stage.StagePostFX"));

            // ---- 3. 后处理包 ----
            bool hasPp = System.IO.Directory.Exists(
                "Library/PackageCache");
            var manifest = System.IO.File.ReadAllText("Packages/manifest.json");
            Check("manifest 声明 postprocessing", manifest.Contains("com.unity.postprocessing"));
            var ppType = System.Type.GetType(
                "UnityEngine.Rendering.PostProcessing.PostProcessVolume, Unity.Postprocessing.Runtime");
            Check("后处理程序集可加载", ppType != null);

            // ---- 4. 五张舞台 ----
            var stages = new[]
            {
                ("BattleArena", "M13_Backdrop", "M13_KeyLight", "M13_Atmosphere"),
                ("Stage_Colosseum", "M13_Backdrop", "M13_KeyLight", "M13_Atmosphere"),
                ("Stage_Tower", "M13_Backdrop", "M13_KeyLight", "M13_Atmosphere"),
                ("Stage_Forest", "M13_Backdrop", "M13_KeyLight", "M13_Atmosphere"),
                ("Stage_Dungeon", "M13_Backdrop", "M13_KeyLight", "M13_Atmosphere"),
            };
            foreach (var (name, backdrop, keyLight, atmo) in stages)
            {
                string path = $"Assets/_Game/Prefabs/Stages/{name}.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Check($"{name} 预制体", prefab != null);
                if (prefab == null) continue;

                // 硬碰撞体/出界/出生点不受影响的旁证
                int colliders = prefab.GetComponentsInChildren<Collider2D>(true).Length;
                int spawns = 0;
                foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith("SpawnPoint")) spawns++;
                Check($"  {name} 碰撞体数未丢", colliders >= 8, $"colliders={colliders}");
                Check($"  {name} 出生点 4 个", spawns == 4, $"spawns={spawns}");

                bool hasBackdrop = false, hasKey = false, hasAtmo = false;
                foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == backdrop) hasBackdrop = true;
                    if (t.name == keyLight) hasKey = true;
                    if (t.name == atmo) hasAtmo = true;
                }
                Check($"  {name} 远景背板", hasBackdrop);
                Check($"  {name} 主光源", hasKey);
                Check($"  {name} 氛围组件", hasAtmo);
            }

            // ---- 5. 缩略图 ----
            var thumbs = new[]
            {
                ("BattleArena", "SD_Arena"), ("Stage_Colosseum", "SD_Colosseum"),
                ("Stage_Tower", "SD_Tower"), ("Stage_Forest", "SD_Forest"),
                ("Stage_Dungeon", "SD_Dungeon"),
            };
            foreach (var (png, so) in thumbs)
            {
                string p = $"Assets/_Game/Art/StageUI/{png}.png";
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(p);
                Check($"{png} 缩略图", sprite != null,
                    sprite != null ? $"{tex.width}x{tex.height}" : "缺失");

                // StageData 是否已指向新缩略图
                var sd = AssetDatabase.LoadAssetAtPath<ScriptableObject>(
                    $"Assets/_Game/ScriptableObjects/Stages/{so}.asset");
                if (sd != null)
                {
                    var sobj = new SerializedObject(sd);
                    var prop = sobj.FindProperty("stageThumbnail");
                    bool linked = prop != null && prop.objectReferenceValue != null &&
                                  (prop.objectReferenceValue as Sprite) == sprite;
                    Check($"  {so} 引用新缩略图", linked);
                }
            }

            // ---- 6. 材质 ----
            string[] mats =
            {
                "BattleArena_Main_Mat", "BattleArena_Side_Mat", "BattleArena_Top_Mat",
                "Stage_Colosseum_Main_Mat", "Stage_Tower_Main_Mat",
                "Stage_Forest_Main_Mat", "Stage_Dungeon_Main_Mat",
            };
            foreach (var m in mats)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"Assets/_Game/Prefabs/Material/{m}.mat");
                bool hasTex = mat != null && mat.GetTexture("_MainTex") != null;
                Check($"材质 {m} 有贴图", hasTex);
            }

            // ---- 7. 皮肤可生效（数量校验）----
            Check("UISkin.ResetCache 可调用", HasMethod("SuperSmashLike.UI.UISkin", "ResetCache"));
            Check("UISkinApplier.Apply 可调用", HasMethod("SuperSmashLike.UI.UISkinApplier", "Apply"));

            // ---- 输出 ----
            Debug.Log("========== M13 交付自检 ==========");
            foreach (var line in report) Debug.Log("[M13] " + line);
            Debug.Log($"[M13] 结论：{(fail == 0 ? "全部通过" : fail + " 项失败")}（共 {report.Count} 项）");
        }

        private static bool Exists(string typeName)
        {
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.GetType(typeName, false) != null) return true;
            }
            return false;
        }

        private static bool HasMethod(string typeName, string method)
        {
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(typeName, false);
                if (t == null) continue;
                foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
                    if (m.Name == method) return true;
            }
            return false;
        }
    }
}
