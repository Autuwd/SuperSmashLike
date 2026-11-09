using System.IO;
using SuperSmashLike.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// PixelFxWizard — pixelfx 素材验证演示（M14 原型）
// 职责：
//   1. 把 pixelfx 导出的 sprite sheet 按行列切成多帧 Sprite（Multiple 模式）
//   2. 生成一个可播放的 UI 演示面板（在标题页叠加），循环播放特效
// 使用：SuperSmashLike → 50. Build PixelFx Demo
//       或 -batchmode -executeMethod SuperSmashLike.EditorTools.PixelFxWizard.Run
//
// 【素材来源】patch-gg/pixelfx（MIT 授权，可商用）
//   导出命令：node tools/render-meta.mjs（详见 .tools/pixelfx）
//
// 【重点·这是原型验证】目的只有一个：让主人在真实场景里看到
//   像素特效 × 3D 低多边形角色的实际观感，判断风格是否可接受。
//   如果可接受再全量接入；不可接受就删掉这个演示。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class PixelFxWizard
    {
        private const string ArtDir = "Assets/_Game/Art/PixFx";

        // 每张图的切分参数（来自 pixelfx 的 meta：cols/rows/frameSize/fps/loop）
        private struct SheetInfo
        {
            public string file;
            public int cols, rows;
            public int frameW, frameH;
            public int fps;
            public bool loop;
        }

        private static readonly SheetInfo[] Sheets =
        {
            new SheetInfo { file = "impacts_crit-hit",    cols = 5, rows = 6, frameW = 216, frameH = 136, fps = 30, loop = false },
            new SheetInfo { file = "holy_divine-shield",  cols = 9, rows = 8, frameW = 88,  frameH = 84,  fps = 30, loop = true  },
        };

        [MenuItem("SuperSmashLike/50. Build PixelFx Demo", false, 50)]
        public static void Setup() => Run();

        public static void Run()
        {
            SliceAllSheets();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[PixelFxWizard] 完成：sprite sheet 已切片");
        }

        [MenuItem("SuperSmashLike/51. Add PixelFx Demo Panel", false, 51)]
        public static void AddDemoPanel() => BuildDemoPanel();

        /// <summary>
        /// 面试用演示面板：在标题页右侧摆两个循环播放的像素特效，
        /// 尺寸按"技能特效在游戏里应有的比例"设定，便于判断与 3D 角色的匹配度。
        /// </summary>
        public static void BuildDemoPanel()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                "Assets/_Game/Scenes/BattleTest.unity", UnityEditor.SceneManagement.OpenSceneMode.Single);
            if (!scene.IsValid()) { Debug.LogError("[PixelFx] 打不开场景"); return; }

            var canvasGo = GameObject.Find("Canvas");
            if (canvasGo == null) { Debug.LogError("[PixelFx] 找不到 Canvas"); return; }

            // 幂等：先删旧的
            var old = canvasGo.transform.Find("PixelFxDemo");
            if (old != null) Object.DestroyImmediate(old.gameObject);

            var root = new GameObject("PixelFxDemo", typeof(RectTransform));
            root.transform.SetParent(canvasGo.transform, false);
            var rootRt = root.GetComponent<RectTransform>();
            rootRt.anchorMin = rootRt.anchorMax = new Vector2(1f, 0.5f);
            rootRt.pivot = new Vector2(1f, 0.5f);
            rootRt.anchoredPosition = new Vector2(-40f, 0f);
            rootRt.sizeDelta = new Vector2(420f, 620f);

            // 半透明底，便于看清像素边缘与 3D 背景的对比
            var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(root.transform, false);
            var bgRt = bg.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = bgRt.offsetMax = Vector2.zero;
            bg.GetComponent<Image>().color = new Color(0.05f, 0.05f, 0.07f, 0.75f);

            // 两个特效展示位
            AddFxSlot(root.transform, "impacts_crit-hit",    "命中特效 crit-hit",   new Vector2(0f, 150f),  216f, 136f);
            AddFxSlot(root.transform, "holy_divine-shield",  "护盾 divine-shield",   new Vector2(0f, -140f), 88f,  84f);

            // 说明文字
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(root.transform, false);
            var lrt = label.GetComponent<RectTransform>();
            lrt.anchorMin = lrt.anchorMax = new Vector2(0.5f, 1f);
            lrt.pivot = new Vector2(0.5f, 1f);
            lrt.anchoredPosition = new Vector2(0f, -8f);
            lrt.sizeDelta = new Vector2(400f, 40f);
            var lt = label.GetComponent<TextMeshProUGUI>();
            lt.text = "pixelfx 原型（MIT）";
            lt.fontSize = 22f;
            lt.alignment = TextAlignmentOptions.Center;
            lt.color = new Color(1f, 0.82f, 0.31f);
            lt.raycastTarget = false;

            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
            Debug.Log("[PixelFx] 演示面板已添加到场景（Play 后在屏幕右侧可见）");
        }

        private static void AddFxSlot(Transform parent, string sheetName, string title,
            Vector2 pos, float w, float h)
        {
            // 标题
            var tGo = new GameObject("Title_" + sheetName, typeof(RectTransform), typeof(TextMeshProUGUI));
            tGo.transform.SetParent(parent, false);
            var trt = tGo.GetComponent<RectTransform>();
            trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 0.5f);
            trt.anchoredPosition = pos + new Vector2(0f, h * 0.5f + 44f);
            trt.sizeDelta = new Vector2(380f, 30f);
            var t = tGo.GetComponent<TextMeshProUGUI>();
            t.text = title;
            t.fontSize = 19f;
            t.alignment = TextAlignmentOptions.Center;
            t.color = new Color(0.95f, 0.92f, 0.86f);
            t.raycastTarget = false;

            // 特效图（放在"棋盘格"底上，便于判断像素边缘与透明区域）
            var bgGo = new GameObject("FxBg_" + sheetName, typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(parent, false);
            var brt = bgGo.GetComponent<RectTransform>();
            brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f);
            brt.anchoredPosition = pos;
            brt.sizeDelta = new Vector2(w * 2.2f, h * 2.2f);
            bgGo.GetComponent<Image>().color = new Color(0.16f, 0.14f, 0.12f, 1f);

            var fxGo = new GameObject("Fx_" + sheetName, typeof(RectTransform), typeof(Image));
            fxGo.transform.SetParent(parent, false);
            var rt = fxGo.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(w * 2f, h * 2f);

            var img = fxGo.GetComponent<Image>();
            img.raycastTarget = false;
            img.color = Color.white;
            img.type = Image.Type.Simple;
            img.preserveAspect = true;

            var frames = LoadFrames(sheetName);
            if (frames.Length == 0)
            {
                Debug.LogWarning($"[PixelFx] {sheetName} 没有切出帧，先跑 50 号菜单");
                return;
            }

            var player = fxGo.AddComponent<PixelFxPlayer>();
            player.target = img;
            player.fps = 30f;
            // 【关键】两个都设循环：crit-hit 原本是 one-shot（0.9s 播完就没了），
            //   不循环的话在静态截图里只能看到最后一帧（几乎透明）→ 误以为没效果。
            player.loop = true;
            player.frames = frames;
        }

        private static Sprite[] LoadFrames(string sheetName)
        {
            var list = new System.Collections.Generic.List<Sprite>();
            var all = AssetDatabase.LoadAllAssetsAtPath($"{ArtDir}/{sheetName}.png");
            foreach (var o in all)
            {
                var sp = o as Sprite;
                if (sp != null) list.Add(sp);
            }
            // 按子资源名排序，保证帧序正确
            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return list.ToArray();
        }

        // ==================== 切片 ====================

        private static void SliceAllSheets()
        {
            foreach (var s in Sheets)
            {
                string path = $"{ArtDir}/{s.file}.png";
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null)
                {
                    Debug.LogWarning($"[PixelFxWizard] 找不到贴图：{path}");
                    continue;
                }

                // 关键设置
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Multiple;
                importer.filterMode = FilterMode.Point;      // 像素画必须点采样，否则糊
                importer.mipmapEnabled = false;              // 像素画不要 mipmap
                importer.alphaIsTransparency = true;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.Uncompressed;

                // 按网格切帧
                int n = s.cols * s.rows;
                var metas = new SpriteMetaData[n];
                for (int i = 0; i < n; i++)
                {
                    int cx = i % s.cols;
                    int cy = i / s.cols;
                    // Unity 的 Sprite 坐标原点在左下角，图片行是从上往下数 → 要翻转 y
                    int y = (s.rows - 1 - cy) * s.frameH;

                    metas[i] = new SpriteMetaData
                    {
                        name = $"{s.file}_{i:D3}",
                        rect = new Rect(cx * s.frameW, y, s.frameW, s.frameH),
                        alignment = (int)SpriteAlignment.Center,
                        pivot = new Vector2(0.5f, 0.5f),
                    };
                }
                importer.spritesheet = metas;
                importer.SaveAndReimport();
                Debug.Log($"[PixelFxWizard] {s.file}: 切成 {n} 帧（{s.cols}×{s.rows}，每帧 {s.frameW}×{s.frameH}）");
            }
        }
    }
}
