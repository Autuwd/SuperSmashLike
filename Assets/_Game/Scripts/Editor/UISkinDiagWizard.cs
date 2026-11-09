using System.Collections.Generic;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// UISkinDiagWizard — 皮肤生效实况诊断（编辑器工具，只读）
// 职责：把"皮肤到底改成什么样了"逐条打印出来，用于判断观感问题的根因。
// 使用：-batchmode -executeMethod SuperSmashLike.EditorTools.UISkinDiagWizard.Run
// 【注意】只读：打开场景做诊断后立即丢弃（不保存）
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class UISkinDiagWizard
    {
        private const string ScenePath = "Assets/_Game/Scenes/BattleTest.unity";
        private const string ThemePath = "Assets/_Game/Resources/UITheme.asset";

        public static void Run()
        {
            var theme = AssetDatabase.LoadAssetAtPath<UIThemeAsset>(ThemePath);
            Debug.Log($"[Diag] theme={(theme != null ? theme.name : "NULL")}");
            if (theme == null) return;

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

            UISkin.SetTheme(theme);
            var canvas = FindRootCanvas();
            Debug.Log($"[Diag] canvas={(canvas != null ? canvas.name : "NULL")}");
            if (canvas == null) { EditorSceneManager.CloseScene(scene, true); return; }

            var applier = canvas.gameObject.AddComponent<UISkinApplier>();
            applier.Apply();

            // ---- 重点：dump 尺寸大、仍接近纯白的 Image（这类就是画面上的白块）----
            Debug.Log("[Diag] ==== 仍然偏白的 Image（排查白块） ====");
            int whiteCount = 0;
            foreach (var img in canvas.GetComponentsInChildren<Image>(true))
            {
                if (img == null || !img.enabled) continue;
                var c = img.color;
                float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                if (lum < 0.72f) continue;

                var r = img.rectTransform.rect;
                if (Mathf.Abs(r.width) < 60f) continue;

                string sp = img.sprite != null ? img.sprite.name : "none";
                string tex = img.sprite != null && img.sprite.texture != null ? img.sprite.texture.name : "-";
                Debug.Log($"[Diag] WHITE '{GetPath(img.transform)}' sprite={sp} tex={tex} " +
                          $"color=({c.r:F2},{c.g:F2},{c.b:F2},{c.a:F2}) rect={r.width:F0}x{r.height:F0}");
                whiteCount++;
                if (whiteCount > 30) { Debug.Log("[Diag] ...(截断)"); break; }
            }
            if (whiteCount == 0) Debug.Log("[Diag] 没有残留白块");

            EditorSceneManager.CloseScene(scene, true);
            Debug.Log("[Diag] 完成");
        }

        private static string GetPath(Transform t)
        {
            var parts = new List<string>();
            while (t != null) { parts.Insert(0, t.name); t = t.parent; }
            return string.Join("/", parts);
        }

        private static Canvas FindRootCanvas()
        {
            foreach (var c in Object.FindObjectsOfType<Canvas>())
                if (c.transform.parent == null) return c;
            return null;
        }
    }
}
