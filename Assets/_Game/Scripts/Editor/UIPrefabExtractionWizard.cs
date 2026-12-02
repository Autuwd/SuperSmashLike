// ============================================================
// UIPrefabExtractionWizard — 把 BattleTest 场景里"长在场景中"的大面板抽成 prefab
// ============================================================
// 【做什么】
//   按依赖顺序把三个 UI 面板从场景抽成 Prefab 资产，场景里只保留 Prefab 实例：
//     1. Canvas/PausePanel/SettingsPanel   -> Assets/_Game/Prefabs/UI/UI_SettingsPanel.prefab
//     2. Canvas/TitlePanel/MainMenuRoot/Page6/SettingsPanel
//                                          -> UI_SettingsPanel 的第二个实例（用 override 承载差异）
//     3. Canvas/PausePanel                 -> Assets/_Game/Prefabs/UI/UI_PausePanel.prefab
//     4. Canvas/TitlePanel                 -> Assets/_Game/Prefabs/UI/UI_TitlePanel.prefab
// 【为什么】
//   1.61MB / 59316 行的场景文件里，最大两块就是 TitlePanel(955 对象) 与 PausePanel(714 对象)。
//   抽成 prefab 后，改这两块 UI 不再污染场景 diff，也能单独复用。
// 【为什么要按这个顺序】
//   PausePanel 与 TitlePanel 内部都含有 SettingsPanel。先把 SettingsPanel 抽成 prefab，
//   上层的 PausePanel/TitlePanel 抽出去时才会自动形成"嵌套 Prefab"，而不是各自固化一份副本。
// 【幂等性】
//   重复运行不会重复创建：若目标路径已存在 prefab 且场景对象已是它的实例，直接跳过。
// ============================================================

using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using SuperSmashLike.UI;

namespace SuperSmashLike.EditorTools
{
    public static class UIPrefabExtractionWizard
    {
        private const string ScenePath = "Assets/_Game/Scenes/BattleTest.unity";
        private const string PrefabDir = "Assets/_Game/Prefabs/UI";

        private const string SettingsPrefabPath = PrefabDir + "/UI_SettingsPanel.prefab";
        private const string PausePrefabPath = PrefabDir + "/UI_PausePanel.prefab";
        private const string TitlePrefabPath = PrefabDir + "/UI_TitlePanel.prefab";

        [MenuItem("Tools/SuperSmashLike/UI/抽取大面板为 Prefab", priority = 220)]
        public static void Run()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                Debug.LogError($"[UIPrefabExtractionWizard] 请在 {ScenePath} 下运行（当前：{scene.path}）。");
                return;
            }

            EnsureDir(PrefabDir);

            var pausePanel = FindInScene("PausePanel");
            var titlePanel = FindInScene("TitlePanel");
            if (pausePanel == null || titlePanel == null)
            {
                Debug.LogError("[UIPrefabExtractionWizard] 未找到 PausePanel 或 TitlePanel，中止。");
                return;
            }

            // ---- 1. 暂停面板里的 SettingsPanel（作为标准版：closeTarget=null, handle=true, pin=true）----
            var pauseSettings = pausePanel.Find("SettingsPanel");
            if (pauseSettings == null)
            {
                Debug.LogError("[UIPrefabExtractionWizard] 未找到 PausePanel/SettingsPanel，中止。");
                return;
            }
            ExtractSettings(pauseSettings.gameObject, pauseSettings);

            // ---- 2. 主菜单 Page6 里的 SettingsPanel：换成同一 prefab 的实例 + 覆盖 ----
            var page6 = titlePanel.Find("MainMenuRoot/Page6");
            if (page6 == null)
            {
                Debug.LogError("[UIPrefabExtractionWizard] 未找到 TitlePanel/MainMenuRoot/Page6，中止。");
                return;
            }
            var page6Settings = page6.Find("SettingsPanel");
            if (page6Settings != null && !IsPrefabInstance(page6Settings.gameObject))
            {
                ReplaceWithMainMenuVariant(page6, page6Settings.gameObject);
            }

            // ---- 3. PausePanel 整体 ----
            ExtractPanel(pausePanel.gameObject, PausePrefabPath);

            // ---- 4. TitlePanel 整体 ----
            ExtractPanel(titlePanel.gameObject, TitlePrefabPath);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("[UIPrefabExtractionWizard] 完成：UI_SettingsPanel / UI_PausePanel / UI_TitlePanel 已抽出，场景已保存。");
            Report();
        }

        // ============================================================
        // 1. SettingsPanel：抽 prefab（标准版）
        // ============================================================
        private static void ExtractSettings(GameObject go, Transform t)
        {
            if (IsPrefabInstance(go)) return;
            PrefabUtility.SaveAsPrefabAssetAndConnect(go, SettingsPrefabPath, InteractionMode.AutomatedAction);
            Debug.Log($"[UIPrefabExtractionWizard] SettingsPanel -> {SettingsPrefabPath}");
        }

        // ============================================================
        // 2. Page6/SettingsPanel：用同一 prefab 的实例替换，差异走 override
        // ============================================================
        private static void ReplaceWithMainMenuVariant(Transform page6, GameObject oldGo)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(SettingsPrefabPath);
            if (asset == null)
            {
                Debug.LogError($"[UIPrefabExtractionWizard] 未找到 {SettingsPrefabPath}，跳过 Page6 替换。");
                return;
            }

            // 记住旧对象的兄弟序号与局部变换，保证层级位置不变
            int siblingIndex = oldGo.transform.GetSiblingIndex();
            var oldRt = oldGo.GetComponent<RectTransform>();
            var anchorMin = oldRt.anchorMin;
            var anchorMax = oldRt.anchorMax;
            var offsetMin = oldRt.offsetMin;
            var offsetMax = oldRt.offsetMax;
            var localScale = oldRt.localScale;
            var anchoredPos = oldRt.anchoredPosition;

            Object.DestroyImmediate(oldGo);

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset, page6);
            inst.name = "SettingsPanel";
            inst.transform.SetSiblingIndex(siblingIndex);

            var rt = inst.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            rt.localScale = localScale;
            rt.anchoredPosition = anchoredPos;

            var sp = inst.GetComponent<SettingsPanel>();

            // --- 覆盖 1：宿主参数（主菜单页由 MainMenuPanel 统一处理关闭键）---
            sp.closeTarget = page6.gameObject;
            sp.handleCloseInput = false;
            sp.pinPauseCooldown = false;
            if (sp.controlsAsset == null)
                sp.controlsAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(
                    "Assets/_Game/Settings/Input/GameControls.inputactions");
            PrefabUtility.RecordPrefabInstancePropertyModifications(sp);

            // --- 覆盖 2：内容盒编辑期预览缩放 1.4（运行时 MainMenuPanel.FitSettingsContent 重算）---
            if (sp.contentRoot != null)
            {
                var contentRt = sp.contentRoot.GetComponent<RectTransform>();
                if (contentRt != null)
                {
                    contentRt.localScale = new Vector3(1.4f, 1.4f, 1f);
                    contentRt.anchoredPosition = Vector2.zero;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(contentRt);
                }
            }

            // --- 覆盖 3：背景遮罩透明度 0.35（暂停面板是 0.55 不透明底）---
            var bg = inst.GetComponent<Image>();
            if (bg != null)
            {
                bg.color = new Color(0f, 0f, 0f, 0.35f);
                PrefabUtility.RecordPrefabInstancePropertyModifications(bg);
            }

            // --- 覆盖 4：关闭按钮文案「返回」---
            if (sp.closeButton != null)
            {
                var label = sp.closeButton.GetComponentInChildren<TMPro.TMP_Text>(true);
                if (label != null)
                {
                    label.text = "返回";
                    PrefabUtility.RecordPrefabInstancePropertyModifications(label);
                }
            }

            // Page6 里的设置面板是内容本体，activeSelf 必须为 true
            inst.SetActive(true);

            Debug.Log("[UIPrefabExtractionWizard] Page6/SettingsPanel 已替换为 UI_SettingsPanel 实例（4 项 override）");
        }

        // ============================================================
        // 3/4. 整块面板抽 prefab
        // ============================================================
        private static void ExtractPanel(GameObject go, string path)
        {
            if (IsPrefabInstance(go)) return;

            // 抽 prefab 前记录：面板内部指向「面板之外」的场景对象引用（prefab 资产存不下，要补成实例 override）
            var external = CollectExternalRefs(go.transform);

            PrefabUtility.SaveAsPrefabAssetAndConnect(go, path, InteractionMode.AutomatedAction);
            Debug.Log($"[UIPrefabExtractionWizard] {go.name} -> {path}");

            // 补回外部引用
            foreach (var e in external)
            {
                var so = new SerializedObject(e.Component);
                var prop = so.FindProperty(e.PropertyPath);
                if (prop == null) continue;
                prop.objectReferenceValue = e.Target;
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.RecordPrefabInstancePropertyModifications(e.Component);
                Debug.Log($"[UIPrefabExtractionWizard]   补回外部引用 {e.Component.GetType().Name}.{e.PropertyPath} -> {e.TargetName}");
            }
        }

        private struct ExtRef
        {
            public Component Component;
            public string PropertyPath;
            public Object Target;
            public string TargetName;
        }

        // 找出「面板内部组件 → 面板外部对象」的引用
        private static List<ExtRef> CollectExternalRefs(Transform root)
        {
            var inside = new HashSet<int>();
            foreach (var o in root.GetComponentsInChildren<Component>(true))
                if (o != null) inside.Add(o.gameObject.GetInstanceID());
            inside.Add(root.gameObject.GetInstanceID());

            var list = new List<ExtRef>();
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                var so = new SerializedObject(c);
                var it = so.GetIterator();
                while (it.NextVisible(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var v = it.objectReferenceValue;
                    if (v == null) continue;
                    GameObject targetGo = v as GameObject;
                    if (targetGo == null && v is Component vc) targetGo = vc.gameObject;
                    if (targetGo == null) continue;
                    if (inside.Contains(targetGo.GetInstanceID())) continue;

                    list.Add(new ExtRef
                    {
                        Component = c,
                        PropertyPath = it.propertyPath,
                        Target = v,
                        TargetName = targetGo.name
                    });
                }
            }
            return list;
        }

        // ============================================================
        // 工具
        // ============================================================
        private static bool IsPrefabInstance(GameObject go)
        {
            return PrefabUtility.GetPrefabInstanceStatus(go) == PrefabInstanceStatus.Connected;
        }

        private static void EnsureDir(string dir)
        {
            if (!AssetDatabase.IsValidFolder(dir))
            {
                var parent = System.IO.Path.GetDirectoryName(dir).Replace('\\', '/');
                var name = System.IO.Path.GetFileName(dir);
                if (!AssetDatabase.IsValidFolder(parent)) EnsureDir(parent);
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        private static Transform FindInScene(string name)
        {
            foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.name == name) return root.transform;
                var hit = FindDeep(root.transform, name);
                if (hit != null) return hit;
            }
            return null;
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var hit = FindDeep(t.GetChild(i), name);
                if (hit != null) return hit;
            }
            return null;
        }

        // ============================================================
        // 验收：打印场景与 prefab 的结构摘要
        // ============================================================
        [MenuItem("Tools/SuperSmashLike/UI/校验面板 Prefab 抽取结果", priority = 221)]
        public static void Report()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("===== 面板 Prefab 抽取结果 =====");

            foreach (var path in new[] { SettingsPrefabPath, PausePrefabPath, TitlePrefabPath })
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null) { sb.AppendLine($"{path} : 缺失"); continue; }
                int n = asset.GetComponentsInChildren<Transform>(true).Length;
                sb.AppendLine($"{System.IO.Path.GetFileName(path)} : {n} 个节点, {new System.IO.FileInfo(path).Length / 1024f:F1} KB");
            }

            var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            foreach (var name in new[] { "TitlePanel", "PausePanel" })
            {
                var t = FindInScene(name);
                if (t == null) { sb.AppendLine($"{name} : 场景中缺失"); continue; }
                var status = PrefabUtility.GetPrefabInstanceStatus(t.gameObject);
                sb.AppendLine($"场景 {name} : PrefabInstanceStatus={status}, 子节点={t.GetComponentsInChildren<Transform>(true).Length}");
            }

            // 场景里 SettingsPanel 的数量与所属 prefab
            int spCount = 0;
            foreach (var r in roots)
                foreach (var sp in r.GetComponentsInChildren<SettingsPanel>(true))
                {
                    spCount++;
                    var src = PrefabUtility.GetCorrespondingObjectFromSource(sp.gameObject);
                    var srcPath = src != null ? AssetDatabase.GetAssetPath(src) : "(场景内非实例)";
                    sb.AppendLine($"SettingsPanel @ {GetPath(sp.transform)} -> {srcPath}");
                }
            sb.AppendLine($"SettingsPanel 总数 = {spCount}（期望 2，且两者同源 prefab）");

            // UIFlowController 引用校验（字段为 private [SerializeField]，只能用 SerializedObject 读）
            foreach (var r in roots)
                foreach (var uf in r.GetComponentsInChildren<UIFlowController>(true))
                {
                    var so = new SerializedObject(uf);
                    foreach (var field in new[] { "titlePanel", "pausePanel", "characterSelectPanel", "resultsPanel" })
                    {
                        var prop = so.FindProperty(field);
                        var v = prop != null ? prop.objectReferenceValue : null;
                        sb.AppendLine($"UIFlowController.{field} = {Describe(v)}");
                    }
                }

            // PausePanel.moveListUI 外部引用校验
            foreach (var r in roots)
                foreach (var p in r.GetComponentsInChildren<PausePanel>(true))
                {
                    var so = new SerializedObject(p);
                    var prop = so.FindProperty("moveListUI");
                    var v = prop != null ? prop.objectReferenceValue : null;
                    sb.AppendLine($"PausePanel.moveListUI = {Describe(v)}");
                }

            sb.AppendLine("===== end =====");
            Debug.Log(sb.ToString());
        }

        private static string GetPath(Transform t)
        {
            var s = t.name;
            var p = t.parent;
            while (p != null) { s = p.name + "/" + s; p = p.parent; }
            return s;
        }

        // ObjectReference 可能是 GameObject / Component / 其他资产，统一转成可读路径
        private static string Describe(Object v)
        {
            if (v == null) return "NULL";
            if (v is Component c) return GetPath(c.transform);
            if (v is GameObject g) return GetPath(g.transform);
            return v.name;
        }
    }
}
