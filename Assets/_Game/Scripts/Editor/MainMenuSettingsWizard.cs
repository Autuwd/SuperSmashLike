using SuperSmashLike.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// MainMenuSettingsWizard — 把设置面板接入主页「设置」页（M10）
// 职责：
//   1. 复制 PausePanel 下已验证的 SettingsPanel 层级到 MainMenuRoot/Page6
//   2. 设置主菜单宿主参数：关闭时隐藏 Page6、关闭键交给 MainMenuPanel、禁用暂停冷却
//   3. 幂等：重复运行只重建 Page6/SettingsPanel，不堆叠
// 架构位置：Editor 层（菜单 SuperSmashLike/42.）
//
// 【重点】不手改 .unity YAML；场景结构改动全部经本向导在编辑器内完成。
// 【重点】Page5/Page6 改为满屏锚定；SettingsPanel 内容盒 1060x700，
//   运行时由 MainMenuPanel.FitSettingsContent 按父级尺寸动态缩放；
//   这里保存 1.4 作为编辑器预览值。
// ============================================================
public static class MainMenuSettingsWizard
{
    private const string ScenePath = "Assets/_Game/Scenes/BattleTest.unity";
    private const string MainMenuRootName = "MainMenuRoot";
    private const string PageName = "Page6";
    private const string PanelName = "SettingsPanel";
    private const string PlaceholderName = "P6Info";
    private const string ControlsAssetPath = "Assets/_Game/Input/Controls.inputactions";

    [MenuItem("SuperSmashLike/42. Build Main Menu Settings Page (M10)", false, 42)]
    public static void Run()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var mainMenuRoot = FindInScene(MainMenuRootName);
        var page6 = FindDeep(mainMenuRoot, PageName);
        if (page6 == null)
        {
            Debug.LogError($"[MainMenuSettingsWizard] 未找到 {MainMenuRootName}/{PageName}，中止。");
            return;
        }

        // 主菜单里 Page5/Page6 均改为满屏页（原来为中心 1000x640）
        StretchFullScreen(page6);
        var page5 = FindDeep(mainMenuRoot, "Page5");
        if (page5 != null) StretchFullScreen(page5);

        var pausePanel = FindInScene("PausePanel");
        var template = FindDeep(pausePanel, PanelName);
        if (template == null)
        {
            Debug.LogError("[MainMenuSettingsWizard] 未找到 PausePanel/SettingsPanel 模板，中止。");
            return;
        }

        // 幂等清理：旧克隆 + 占位文字
        var oldPanel = FindDirectChild(page6, PanelName);
        if (oldPanel != null) Object.DestroyImmediate(oldPanel.gameObject);

        var placeholder = FindDirectChild(page6, PlaceholderName);
        if (placeholder != null) Object.DestroyImmediate(placeholder.gameObject);

        // 克隆完整设置面板（引用会在克隆内部自动重映射）
        var clone = Object.Instantiate(template.gameObject, page6, false);
        clone.name = PanelName;
        // 主页里 SettingsPanel 是 Page6 的内容本体：activeSelf 必须为 true，
        // 这样 Page6 激活时 OnEnable 才会回填设置；Page6 本身在场景里仍是 inactive。
        clone.SetActive(true);

        var cloneRt = clone.GetComponent<RectTransform>();
        cloneRt.anchorMin = Vector2.zero;
        cloneRt.anchorMax = Vector2.one;
        cloneRt.offsetMin = Vector2.zero;
        cloneRt.offsetMax = Vector2.zero;
        cloneRt.localScale = Vector3.one;

        var settingsPanel = clone.GetComponent<SettingsPanel>();
        if (settingsPanel == null)
        {
            Debug.LogError("[MainMenuSettingsWizard] 克隆体缺少 SettingsPanel 组件，中止。");
            return;
        }

        // 主菜单宿主参数
        settingsPanel.closeTarget = page6.gameObject;
        settingsPanel.handleCloseInput = false;
        settingsPanel.pinPauseCooldown = false;
        if (settingsPanel.controlsAsset == null)
            settingsPanel.controlsAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.InputSystem.InputActionAsset>(ControlsAssetPath);

        // 内容盒 1060x700 → 编辑器中先给 1.4 的预览缩放；
        // 运行时 MainMenuPanel.FitSettingsContent 会按父级满屏尺寸重新计算。
        if (settingsPanel.contentRoot != null)
        {
            var contentRt = settingsPanel.contentRoot.GetComponent<RectTransform>();
            if (contentRt != null)
            {
                contentRt.localScale = new Vector3(1.4f, 1.4f, 1f);
                contentRt.anchoredPosition = Vector2.zero;
            }
        }

        // 半透明遮罩（保留 Page6 背景层次），内容盒本身不透明
        var bg = clone.GetComponent<Image>();
        if (bg != null) bg.color = new Color(0f, 0f, 0f, 0.35f);

        // 主页里是「返回」而不是暂停面板里的「关闭」
        if (settingsPanel.closeButton != null)
        {
            var label = settingsPanel.closeButton.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = "返回";
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log($"[MainMenuSettingsWizard] 完成：{ScenePath} 的 {MainMenuRootName}/{PageName} 已挂载设置面板" +
                  "（四页 + 返回按钮；关闭键由 MainMenuPanel 处理），场景已保存。");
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

    private static Transform FindDeep(Transform root, string name)
    {
        if (root == null) return null;
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var hit = FindDeep(root.GetChild(i), name);
            if (hit != null) return hit;
        }
        return null;
    }

    private static Transform FindDirectChild(Transform parent, string name)
    {
        if (parent == null) return null;
        for (int i = 0; i < parent.childCount; i++)
        {
            if (parent.GetChild(i).name == name) return parent.GetChild(i);
        }
        return null;
    }

    private static void StretchFullScreen(Transform target)
    {
        if (target == null) return;
        var rt = target.GetComponent<RectTransform>();
        if (rt == null) return;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.anchoredPosition = Vector2.zero;
        rt.localScale = Vector3.one;
    }
}
