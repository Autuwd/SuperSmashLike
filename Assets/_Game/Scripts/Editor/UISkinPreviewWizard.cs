using System.IO;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// UISkinPreviewWizard — UI 皮肤实拍预览（编辑器工具，只读）
// 职责：
//   1. 打开 BattleTest 场景，**把所有 UI 根激活**（TitlePanel/MainMenuRoot 等默认 inactive）
//   2. 应用暖色皮肤
//   3. 用 ScreenSpaceCamera + RT 渲染出真实 PNG，逐个界面存盘
//   4. 立即关闭场景丢弃改动（不保存）
// 使用：-batchmode -executeMethod SuperSmashLike.EditorTools.UISkinPreviewWizard.Run
//
// 【重点·上一版为何渲染成黑/只有背景】
//   1) 相机 cullingMask=0 → 什么都没拍到（已修）
//   2) UI 根多数 m_IsActive=0（TitlePanel=0 / CharacterSelect=0 / StageSelect=0），
//      只渲染到 MainMenuRoot 的一张深色底 → 看起来"只有背景没按钮"。
//   本版在渲染前把所有 Canvas 子根全部 SetActive(true)，并按分组逐个出图。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class UISkinPreviewWizard
    {
        private const string ScenePath = "Assets/_Game/Scenes/BattleTest.unity";
        private const string OutDir = "Assets/_Game/Art/StageUI";
        private const string ThemePath = "Assets/_Game/Resources/UITheme.asset";

        // 要单独出图的 UI 根（名字 → 输出文件名）
        private static readonly (string root, string file)[] Shots =
        {
            ("TitlePanel", "UI_01_标题页.png"),
            ("MainMenuRoot", "UI_02_主菜单.png"),
            ("CharacterSelectPanel", "UI_03_选人页.png"),
            ("StageSelectPanel", "UI_04_选图页.png"),
            ("RuleSelectPanel", "UI_05_规则页.png"),
        };

        public static void Run()
        {
            var theme = AssetDatabase.LoadAssetAtPath<UIThemeAsset>(ThemePath);
            if (theme == null) { Debug.LogError($"[Preview] 主题缺失：{ThemePath}"); return; }

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) { Debug.LogError("[Preview] 打不开场景"); return; }

            var canvas = FindRootCanvas();
            if (canvas == null) { Debug.LogError("[Preview] 无根 Canvas"); EditorSceneManager.CloseScene(scene, true); return; }

            // ---- 1. 收集所有 UI 根并记录原激活状态 ----
            var roots = new System.Collections.Generic.List<GameObject>();
            for (int i = 0; i < canvas.transform.childCount; i++)
            {
                var go = canvas.transform.GetChild(i).gameObject;
                roots.Add(go);
            }
            var originalActive = new System.Collections.Generic.Dictionary<GameObject, bool>();
            foreach (var r in roots) originalActive[r] = r.activeSelf;

            Debug.Log($"[Preview] Canvas 子根 {roots.Count} 个：");
            foreach (var r in roots)
                Debug.Log($"[Preview]   {r.name} active={r.activeSelf}");

            // ---- 2. 应用皮肤（先全部激活，才能让 applier 看到所有元素）----
            UISkin.SetTheme(theme);
            foreach (var r in roots) r.SetActive(true);

            var applier = canvas.gameObject.AddComponent<UISkinApplier>();
            applier.Apply();

            // ---- 3. 逐个界面出图：只显示目标根 ----
            foreach (var (rootName, file) in Shots)
            {
                var target = FindByName(roots, rootName);
                if (target == null) { Debug.Log($"[Preview] 跳过 {rootName}（未找到）"); continue; }

                foreach (var r in roots) r.SetActive(r == target);
                Canvas.ForceUpdateCanvases();

                // 【关键】缩略图等资源是在 OnEnable 里赋值的，编辑器预览不会走生命周期。
                //   这里手动激活一次目标根，触发 OnEnable → 缩略图/labels 才会真正填充，
                //   否则渲染出来的就是"白块占位"，会误判成皮肤 bug。
                target.SetActive(false);
                target.SetActive(true);

                // 【关键·模拟运行时】缩略图由 StageSelectPanel.OnEnable 从 StageData 赋值，
                //   编辑器里不会自动触发。这里按 StageData 顺序手动填上，
                //   否则预览出来是白块，会误判成皮肤 bug。
                FillStageThumbnails(target);

                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(target.GetComponent<RectTransform>());
                Canvas.ForceUpdateCanvases();

                // 让面板的延时刷新（Start/协程）有机会跑一帧
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();

                bool ok = Render(canvas, file);
                Debug.Log($"[Preview] {rootName} → {file} : {(ok ? "已输出" : "失败")}");
            }

            // ---- 4. 还原 + 丢弃 ----
            foreach (var r in roots) r.SetActive(originalActive[r]);
            EditorSceneManager.CloseScene(scene, true);
            AssetDatabase.Refresh();
            Debug.Log("[Preview] 完成（场景未保存）");
        }

        private static GameObject FindByName(System.Collections.Generic.List<GameObject> list, string name)
        {
            foreach (var g in list) if (g.name == name) return g;
            return null;
        }

        /// <summary>
        /// 编辑期手动填缩略图：从 SD_*.asset 读 stageThumbnail，按名字塞给
        /// StageSelectPanel 的 thumbnails / bigPreview（只影响本次预览渲染）。
        /// </summary>
        private static void FillStageThumbnails(GameObject root)
        {
            const string SoDir = "Assets/_Game/ScriptableObjects/Stages";
            var order = new[] { "SD_Arena", "SD_Colosseum", "SD_Tower", "SD_Forest", "SD_Dungeon" };

            var sprites = new System.Collections.Generic.List<Sprite>();
            foreach (var n in order)
            {
                var sd = AssetDatabase.LoadAssetAtPath<ScriptableObject>($"{SoDir}/{n}.asset");
                if (sd == null) continue;
                var so = new SerializedObject(sd);
                var p = so.FindProperty("stageThumbnail");
                if (p != null && p.objectReferenceValue is Sprite sp) sprites.Add(sp);
            }
            if (sprites.Count == 0) return;

            // 缩略图（3 个）与 大图预览
            var imgs = root.GetComponentsInChildren<Image>(true);
            int ti = 0;
            foreach (var img in imgs)
            {
                if (ti < sprites.Count && (img.name.Contains("Thumb") || img.name.Contains("Thumbnail")))
                {
                    img.sprite = sprites[ti];
                    img.color = Color.white;
                    ti++;
                }
                if (img.name == "BigPreview")
                {
                    img.sprite = sprites[Mathf.Min(1, sprites.Count - 1)];
                    img.color = Color.white;
                }
            }
            Debug.Log($"[Preview] 手动填充缩略图 {ti} 个 + 大图预览");
        }

        private static Canvas FindRootCanvas()
        {
            foreach (var c in Object.FindObjectsOfType<Canvas>())
                if (c.transform.parent == null) return c;
            return null;
        }

        private static bool Render(Canvas canvas, string fileName)
        {
            const int W = 1920, H = 1080;
            const int UILayer = 5;

            var oldMode = canvas.renderMode;
            var oldCam = canvas.worldCamera;

            var camGo = new GameObject("M13_PreviewCam", typeof(Camera));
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

            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 2;
            cam.targetTexture = rt;

            Canvas.ForceUpdateCanvases();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            string path = $"{OutDir}/{fileName}";
            File.WriteAllBytes(path, tex.EncodeToPNG());

            cam.targetTexture = null;
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);

            canvas.renderMode = oldMode;
            canvas.worldCamera = oldCam;

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.maxTextureSize = 2048;
                imp.SaveAndReimport();
            }
            return true;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }
    }
}
