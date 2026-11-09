using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// ============================================================
// M11PlaceholderCleanupWizard — 清理 M11 遗留的占位页文字
// 职责：
//   把 MainMenuRoot/Page1、Page3、Page4 里的"（占位）/（功能待实现）"
//   文字替换成真实的功能说明，避免玩家/答辩评委看到过期文案。
// 架构位置：Editor 层（菜单 SuperSmashLike/43.）
//
// 【重点】这三个页已不再被代码打开（入口改由 CompetitionPanel 承接），
//   但场景里仍留着旧文字；只要有任何路径显示它们，就会造成"功能没做"的误判。
//   本向导只改文字，不删页面 —— 保留层级可随时回退。
// ============================================================
public static class M11PlaceholderCleanupWizard
{
    private const string ScenePath = "Assets/_Game/Scenes/BattleTest.unity";
    private const string MenuRoot = "MainMenuRoot";

    private static readonly (string page, string title, string body)[] Targets =
    {
        ("Page1", "比赛模式",
         "锦标赛（4 / 8 / 16 人单败淘汰）\n" +
         "联赛（单循环积分赛 · 胜 3 平 1 负 0）\n" +
         "团队赛（2v2 红蓝对抗 · 友军伤害关闭）\n\n" +
         "已由「赛事中心」承接，从主页点本项直接进入"),

        ("Page3", "冒险模式",
         "经典闯关（10 关 · 含 2 场 Boss）\n" +
         "特殊规则：低重力 / 巨大化 / 高速 / 伤害倍率\n" +
         "命数 3 + 续关 3 次 · S/A/B/C 评分\n\n" +
         "已由「赛事中心」承接，从主页点本项直接进入"),

        ("Page4", "无尽模式",
         "随机对手连续挑战 · 每 5 轮提升一档难度\n" +
         "连胜纪录本地保存\n\n" +
         "已由「赛事中心」承接，从主页点本项直接进入"),
    };

    [MenuItem("SuperSmashLike/43. Clean M11 Placeholder Pages", false, 43)]
    public static void Run()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var root = FindRoot(MenuRoot);
        if (root == null)
        {
            Debug.LogError($"[M11Cleanup] 找不到 {MenuRoot}，中止。");
            return;
        }

        int changed = 0;
        foreach (var (pageName, title, body) in Targets)
        {
            var page = FindDeep(root, pageName);
            if (page == null)
            {
                Debug.LogWarning($"[M11Cleanup] 未找到 {pageName}，跳过。");
                continue;
            }

            var texts = page.GetComponentsInChildren<TMP_Text>(true);
            if (texts == null || texts.Length == 0)
            {
                Debug.LogWarning($"[M11Cleanup] {pageName} 内没有 TMP 文本，跳过。");
                continue;
            }

            // 第一个文本是标题行，其余（通常是同一段多行文本）写说明正文
            TMP_Text main = texts[0];
            main.text = $"{title}\n\n{body}";
            main.alignment = TextAlignmentOptions.Center;

            // 若该页有多段独立文本，把后续的也统一成正文，避免残留旧文案
            for (int i = 1; i < texts.Length; i++)
            {
                if (texts[i] == null) continue;
                texts[i].text = body;
                texts[i].alignment = TextAlignmentOptions.Center;
            }

            EditorUtility.SetDirty(main);
            changed++;
            Debug.Log($"[M11Cleanup] {pageName} 已更新为「{title}」说明（{texts.Length} 个文本对象）");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"[M11Cleanup] 完成：更新 {changed} 个占位页，场景已保存。");
    }

    private static Transform FindRoot(string name)
    {
        foreach (var go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (go.name == name) return go.transform;
            var hit = FindDeep(go.transform, name);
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
}
