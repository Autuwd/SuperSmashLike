using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

// ============================================================
// PixelFxImportWizard — pixelfx sprite sheet 批量导入切片
// 职责：
//   1. 读 Art/PixFx/index.json 的切分参数（cols/rows/frameW/frameH/fps/loop）
//   2. 把每张 PNG 按网格切成多帧 Sprite（Multiple 模式）
//   3. 像素画必须的设置：Point 采样、无 mipmap、不压缩
// 使用：SuperSmashLike → 52. Slice PixelFx Sheets
//       或 -executeMethod SuperSmashLike.EditorTools.PixelFxImportWizard.Run
//
// 【重点·用 ISpriteEditorDataProvider 而非已废弃的 spritesheet】
//   Unity 2022 起 TextureImporter.spritesheet 已标记 obsolete 并实际失效，
//   必须走 U2D 的 ISpriteEditorDataProvider 才能写入多帧切片。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class PixelFxImportWizard
    {
        // 【重点·必须放 Resources 下】PixelFxLibrary 用 Resources.LoadAll 按 id 取全部帧，
        //   要求贴图在 Resources 目录内。Art/PixFx 只是原始素材备份，不参与运行。
        private const string Dir = "Assets/_Game/Resources/PixFx";
        private const string IndexPath = "Assets/_Game/Resources/PixFx/index.json";

        [MenuItem("SuperSmashLike/52. Slice PixelFx Sheets", false, 52)]
        public static void Run() => SliceAll();

        [System.Serializable]
        private class SheetMeta
        {
            public string id;
            public string name;
            public int cols;
            public int rows;
            public int frameW;
            public int frameH;
            public int frames;
            public float fps;
            public bool loop;
        }

        [System.Serializable]
        private class Index
        {
            public SheetMeta[] items;   // 直接用数组（JsonUtility 不支持顶层数组，包一层）
        }

        public static void SliceAll()
        {
            var text = File.ReadAllText(IndexPath);
            // index.json 是顶层数组 → 手工包一层再交给 JsonUtility
            var wrapped = "{\"items\":" + text + "}";
            var idx = JsonUtility.FromJson<Index>(wrapped);
            if (idx == null || idx.items == null)
            {
                Debug.LogError("[PixelFx] index.json 解析失败");
                return;
            }

            int ok = 0, fail = 0;
            foreach (var m in idx.items)
            {
                string path = $"{Dir}/{m.name}.png";
                if (!File.Exists(Path.GetFullPath(path)))
                {
                    Debug.LogWarning($"[PixelFx] 贴图缺失：{path}");
                    fail++;
                    continue;
                }
                if (SliceOne(path, m)) ok++;
                else fail++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[PixelFx] 切片完成：成功 {ok}，失败 {fail}");
        }

        private static bool SliceOne(string path, SheetMeta m)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return false;

            // ---- 基础设置（像素画必须）----
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
            importer.filterMode = FilterMode.Point;          // 点采样，否则糊
            importer.mipmapEnabled = false;                  // 像素画不要 mipmap
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.sRGBTexture = true;
            importer.maxTextureSize = 4096;

            // ---- 多帧切片（U2D 接口）----
            var factory = new SpriteDataProviderFactories();
            factory.Init();
            var provider = factory.GetSpriteEditorDataProviderFromObject(importer);
            provider.InitSpriteEditorDataProvider();

            var rects = new List<SpriteRect>();
            int n = m.frames > 0 ? m.frames : m.cols * m.rows;

            for (int i = 0; i < n; i++)
            {
                int cx = i % m.cols;
                int cy = i / m.cols;
                // Unity 的 Sprite 原点在左下，图片行从上往下数 → y 翻转
                int y = (m.rows - 1 - cy) * m.frameH;

                var r = new SpriteRect
                {
                    name = $"{m.name}_{i:D3}",
                    rect = new Rect(cx * m.frameW, y, m.frameW, m.frameH),
                    alignment = SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f),
                    spriteID = GUID.Generate(),
                };
                rects.Add(r);
            }

            provider.SetSpriteRects(rects.ToArray());

            // 帧名 → 自动填充边框（必须设置 nameFileIdTable，否则名字丢失）
            var nameProvider = provider.GetDataProvider<ISpriteNameFileIdDataProvider>();
            if (nameProvider != null)
            {
                var nameIds = new List<SpriteNameFileIdPair>();
                foreach (var r in rects)
                    nameIds.Add(new SpriteNameFileIdPair(r.name, r.spriteID));
                nameProvider.SetNameFileIdPairs(nameIds);
            }

            provider.Apply();
            importer.SaveAndReimport();
            Debug.Log($"[PixelFx] {m.name}: {n} 帧（{m.cols}×{m.rows}，{m.frameW}×{m.frameH}，{m.fps}fps，loop={m.loop}）");
            return true;
        }
    }
}
