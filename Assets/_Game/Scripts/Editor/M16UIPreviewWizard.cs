// ============================================================================
// M16UIPreviewWizard.cs —— M16 界面重做：实拍预览 + 状态报告
// ----------------------------------------------------------------------------
// 【为什么需要这个向导】
//   M16 改了三件事（全屏底换美术资源、按钮改 SpriteSwap 多态、游戏内叠层半透明），
//   这三件事都是**视觉结论**，光看代码和编译通过说明不了问题，
//   必须渲染出真实 PNG 给主人目视。本向导就是"改完 UI 拍一张"的固定通道。
//
// 【做法（沿用 M13 已验证的技法）】
//   打开 BattleTest 场景 → 激活全部 UI 根 → 应用主题与 UISkinApplier
//   → 逐个界面只留目标根激活 → 临时把 Canvas 切 ScreenSpaceCamera + RT 渲染
//   → 存 PNG 到 Assets/_Game/Art/UIPreview/ → 还原并**丢弃**场景改动（不保存）。
//   【注意】渲染用的相机 cullingMask 必须 = UI 层，否则拍出来是全黑（M13 踩过）。
//
// 【同时打印状态报告】
//   每个界面一行：全屏底用的是哪张美术、alpha 多少、按钮走了 SpriteSwap 还是 ColorTint。
//   这份文本就是"代码真的生效了"的证据，比单看图片更硬。
//
// 使用：菜单 SuperSmashLike/44. Render M16 UI Previews
//   或批处理 -executeMethod SuperSmashLike.EditorTools.M16UIPreviewWizard.Run
// ============================================================================

using System.Collections.Generic;
using System.IO;
using System.Text;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace SuperSmashLike.EditorTools
{
    public static class M16UIPreviewWizard
    {
        private const string ScenePath = "Assets/_Game/Scenes/BattleTest.unity";
        private const string OutDir = "Assets/_Game/Art/UIPreview";
        private const string ThemePath = "Assets/_Game/Resources/UITheme.asset";

        // 要单独出图的 UI 根（名字 -> 输出文件名）。名字可以是 Canvas 的**子路径**，
        // 例如 "TitlePanel/MainMenuRoot"：主菜单不是 Canvas 的直属子物体，而是标题界面下的一页，
        // 只写 "MainMenuRoot" 会找不到（日志里那行"未找到，跳过"）。
        // hide / show：编辑期预制体里"该藏的不藏、该显的不显"（运行时有脚本切页），
        //   不摆正这两件事，拍出来的就不是玩家真正看到的画面
        //   （例：MainMenuRoot 的 Page0 盖在 7 个菜单按钮上，TitlePanel 的 Start/Training 按钮编辑期是关的）。
        private static readonly (string root, string file, string[] hide, string[] show)[] Shots =
        {
            ("TitlePanel",                 "M16_01_标题页.png",
                new[] { "MainMenuRoot" }, new[] { "Start", "TrainingBtn" }),
            ("TitlePanel/MainMenuRoot",    "M16_02_主菜单.png",
                new[] { "Page0", "Page1", "Page2", "Page3", "Page4", "Page5", "Page6" }, null),
            ("CharacterSelectPanel",       "M16_03_选人页.png", null, null),
            ("StageSelectPanel",           "M16_04_选图页.png", null, null),
            ("RuleSelectPanel",            "M16_05_规则页.png", null, null),
            ("PausePanel",                 "M16_06_暂停页.png", null, null),
            ("ResultsPanel",               "M16_07_结算页.png", null, null),
        };

        [MenuItem("SuperSmashLike/44. Render M16 UI Previews", false, 44)]
        public static void Run()
        {
            var theme = AssetDatabase.LoadAssetAtPath<UIThemeAsset>(ThemePath);
            if (theme == null) { Debug.LogError($"[M16Preview] 主题缺失：{ThemePath}"); return; }

            if (!AssetDatabase.IsValidFolder(OutDir))
                AssetDatabase.CreateFolder("Assets/_Game/Art", "UIPreview");

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid()) { Debug.LogError("[M16Preview] 打不开场景"); return; }

            var canvas = FindRootCanvas();
            if (canvas == null)
            {
                Debug.LogError("[M16Preview] 无根 Canvas");
                EditorSceneManager.CloseScene(scene, true);
                return;
            }

            var roots = new List<GameObject>();
            for (int i = 0; i < canvas.transform.childCount; i++)
                roots.Add(canvas.transform.GetChild(i).gameObject);
            var originalActive = new Dictionary<GameObject, bool>();
            foreach (var r in roots) originalActive[r] = r.activeSelf;

            UISkin.SetTheme(theme);
            foreach (var r in roots) r.SetActive(true);

            var applier = canvas.gameObject.AddComponent<UISkinApplier>();
            applier.Apply();

            // ---- 主题资源自检：15 个字段是否都指向了美术 ----
            var sb = new StringBuilder();
            sb.AppendLine("[M16Preview] === 主题资源自检 ===");
            sb.AppendLine($"panelFrame={N(theme.panelFrame)} cardFrame={N(theme.cardFrame)} smallFrame={N(theme.smallFrame)} tabActive={N(theme.tabActiveFrame)}");
            sb.AppendLine($"button N/H/P/D = {N(theme.buttonNormal)} / {N(theme.buttonHover)} / {N(theme.buttonPressed)} / {N(theme.buttonDisabled)}  HasButtonSprites={theme.HasButtonSprites}");
            sb.AppendLine($"header={N(theme.header)} barTrack={N(theme.barTrack)} barFill={N(theme.barFill)} parchment={N(theme.parchmentSprite)}");
            sb.AppendLine($"titleBackdrop={N(theme.titleBackdrop)} menuBackdrop={N(theme.menuBackdrop)} backdropAlpha={theme.backdropAlpha:F2}");
            sb.AppendLine("[M16Preview] === 逐界面状态 ===");

            foreach (var (rootName, file, hide, show) in Shots)
            {
                var target = ResolveTarget(canvas.transform, roots, rootName);
                if (target == null) { sb.AppendLine($"{rootName}: 未找到，跳过"); continue; }

                // 只留目标所在的"根"激活；再把 Canvas→目标 这一路的父节点全部打开。
                // 【为什么】只 SetActive 目标本身不够：父节点若仍关着，它不会被渲染（拍出来全黑）。
                var ancestorRoot = RootOf(roots, target.transform);
                foreach (var r in roots) r.SetActive(r == ancestorRoot);
                for (var p = target.transform.parent; p != null && p != canvas.transform; p = p.parent)
                    p.gameObject.SetActive(true);

                // 摆正"编辑期状态 ≠ 运行时状态"的差异，让截图接近玩家真实所见
                if (hide != null)
                    foreach (var h in hide)
                    {
                        var ht = target.transform.Find(h);
                        if (ht != null) ht.gameObject.SetActive(false);
                    }
                if (show != null)
                    foreach (var s in show)
                    {
                        var st = target.transform.Find(s);
                        if (st != null) st.gameObject.SetActive(true);
                    }

                // 【关键】手动物理激活一次，触发 OnEnable（缩略图/标签在 OnEnable 里填）
                target.SetActive(false);
                target.SetActive(true);
                FillStageThumbnails(target);

                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(target.GetComponent<RectTransform>());
                Canvas.ForceUpdateCanvases();
                EditorApplication.QueuePlayerLoopUpdate();

                sb.AppendLine(DescribeScreen(target));

                bool ok = Render(canvas, file);
                sb.AppendLine($"{rootName} -> {file} : {(ok ? "已输出" : "失败")}");
            }

            foreach (var r in roots) r.SetActive(originalActive[r]);
            EditorSceneManager.CloseScene(scene, true);
            AssetDatabase.Refresh();
            Debug.Log(sb.ToString());
        }

        private static string N(Sprite s) => s == null ? "null" : s.name;

        /// <summary>
        /// 打印一个界面的"换肤结果"：全屏底 + 按钮多态计数。
        /// 【为什么盯这两样】它们正是 M16 的改动点：
        ///   全屏底决定"还有没有那层死滤镜"；按钮 transition 决定"按键有没有多态反馈"。
        /// </summary>
        private static string DescribeScreen(GameObject root)
        {
            var sb = new StringBuilder();
            var rt = root.GetComponent<RectTransform>();
            float cw = rt != null ? Mathf.Abs(rt.rect.width) : 1920f;
            float ch = rt != null ? Mathf.Abs(rt.rect.height) : 1080f;

            int fulls = 0, spriteSwap = 0, colorTint = 0, other = 0;
            foreach (var img in root.GetComponentsInChildren<Image>(true))
            {
                var r = img.rectTransform.rect;
                if (Mathf.Abs(r.width) >= cw * 0.75f && Mathf.Abs(r.height) >= ch * 0.75f &&
                    img.color.a >= 0.01f && img.gameObject.activeInHierarchy)
                {
                    fulls++;
                    var c = img.color;
                    sb.Append($"   全屏底[{fulls}] {img.name}: sprite={N(img.sprite)} type={img.type} " +
                              $"color=({c.r:F2},{c.g:F2},{c.b:F2},{c.a:F2}) ray={img.raycastTarget}\n");
                }
            }

            foreach (var b in root.GetComponentsInChildren<Button>(true))
            {
                if (b.transition == Selectable.Transition.SpriteSwap) spriteSwap++;
                else if (b.transition == Selectable.Transition.ColorTint) colorTint++;
                else other++;
            }

            sb.Insert(0, $"  {root.name}: 全屏底 {fulls} 层 / 按钮 SpriteSwap {spriteSwap}、ColorTint {colorTint}、其它 {other}\n");
            return sb.ToString();
        }

        private static GameObject FindByName(List<GameObject> list, string name)
        {
            foreach (var g in list) if (g.name == name) return g;
            return null;
        }

        /// <summary>
        /// 解析目标界面：先按 Canvas 直属子物体名匹配；匹配不到再按**相对 Canvas 的路径**找
        /// （"TitlePanel/MainMenuRoot" 这种嵌在别的界面里的一页）。
        /// </summary>
        private static GameObject ResolveTarget(Transform canvas, List<GameObject> roots, string name)
        {
            var direct = FindByName(roots, name);
            if (direct != null) return direct;
            var t = canvas.Find(name);
            return t != null ? t.gameObject : null;
        }

        /// <summary>目标属于哪个 Canvas 直属子根（用于"只留这一路激活"）。</summary>
        private static GameObject RootOf(List<GameObject> roots, Transform target)
        {
            for (var t = target; t != null; t = t.parent)
                foreach (var r in roots)
                    if (r.transform == t) return r;
            return null;
        }

        /// <summary>编辑期手动填舞台缩略图（运行时不走编辑器，这是预览专用的补数据）。</summary>
        private static void FillStageThumbnails(GameObject root)
        {
            const string SoDir = "Assets/_Game/ScriptableObjects/Stages";
            var order = new[] { "SD_Arena", "SD_Colosseum", "SD_Tower", "SD_Forest", "SD_Dungeon" };

            var sprites = new List<Sprite>();
            foreach (var n in order)
            {
                var sd = AssetDatabase.LoadAssetAtPath<ScriptableObject>($"{SoDir}/{n}.asset");
                if (sd == null) continue;
                var so = new SerializedObject(sd);
                var p = so.FindProperty("stageThumbnail");
                if (p != null && p.objectReferenceValue is Sprite sp) sprites.Add(sp);
            }
            if (sprites.Count == 0) return;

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

            var camGo = new GameObject("M16_PreviewCam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 5.4f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.04f, 0.03f, 1f);
            cam.transform.position = new Vector3(0f, 0f, -10f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 30f;
            cam.cullingMask = 1 << UILayer;   // 【注意】不设这个会拍成全黑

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
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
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
