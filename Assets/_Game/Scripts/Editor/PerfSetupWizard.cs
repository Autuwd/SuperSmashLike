// ============================================================
// PerfSetupWizard.cs — M10-D2 性能优化一键装配
// ------------------------------------------------------------
// 【做什么】
//   1) 把 _Game/Art 下的 UI 图标/舞台 UI 贴图收敛为 512 上限 + 关 Mipmap
//   2) 创建 SpriteAtlas（UI_Atlas.spriteatlas）并打包，降低 UI DrawCall
//   3) 立即 PackAtlases 并校验 spriteCount
// 【为什么】
//   UI 贴图按 2048 导入且开 Mipmap，内存与带宽浪费；散图各自一个材质批次，
//   图集可把它们合成少数几张大图，减少 SetPass/DrawCall。
// 【怎么用】
//   菜单 Tools/SuperSmashLike/42. Setup UI Sprite Atlas (M10-D2)
//   或批处理调用 PerfSetupWizard.SetupAndSave()
// ============================================================
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace SuperSmashLike.EditorTools
{
    public static class PerfSetupWizard
    {
        private const string AtlasPath = "Assets/_Game/Art/UI_Atlas.spriteatlas";

        // 参与图集的 UI 贴图（Icon / StageUI / 通用白块与箭头）
        private static readonly string[] TextureFolders =
        {
            "Assets/_Game/Art/Icon",
            "Assets/_Game/Art/StageUI",
        };

        private static readonly string[] ExtraTextures =
        {
            "Assets/_Game/Art/Sprite/UI_White.png",
            "Assets/_Game/Art/Sprite/ICON_SM_Prop_Arrow_02.png",
        };

        [MenuItem("Tools/SuperSmashLike/42. Setup UI Sprite Atlas (M10-D2)")]
        public static void SetupAndSave()
        {
            Debug.Log("[PerfSetupWizard] " + Run());
        }

        // 【做什么】可被 MCP / -executeMethod 调用的静态入口，返回结果摘要
        public static string Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "跳过：Play Mode 中不修改导入设置";

            var sb = new StringBuilder();
            var textures = CollectTextures();
            sb.Append("贴图=").Append(textures.Count);

            int resized = ApplyTextureSettings(textures);
            sb.Append(" 改导入=").Append(resized);

            var atlas = CreateOrUpdateAtlas(textures);
            if (atlas == null) return sb.Append(" 图集创建失败").ToString();

            SpriteAtlasUtility.PackAtlases(new[] { atlas }, EditorUserBuildSettings.activeBuildTarget);
            AssetDatabase.SaveAssets();
            sb.Append(" 图集spriteCount=").Append(atlas.spriteCount);
            sb.Append(" 图集路径=").Append(AtlasPath);
            return sb.ToString();
        }

        // 收集目标贴图：优先扫文件夹，再补两张通用图；只取 TextureImporter 且为 Sprite 的资产
        private static List<Texture2D> CollectTextures()
        {
            var list = new List<Texture2D>();
            var seen = new HashSet<string>();

            foreach (var folder in TextureFolders)
            {
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (seen.Add(path)) AddIfSprite(list, path);
                }
            }

            foreach (var path in ExtraTextures)
                if (seen.Add(path)) AddIfSprite(list, path);

            return list;
        }

        private static void AddIfSprite(List<Texture2D> list, string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null || importer.textureType != TextureImporterType.Sprite) return;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null) list.Add(tex);
        }

        // UI 贴图不需要 2048 与 Mipmap：512 上限 + 关 Mipmap + Clamp，省内存/带宽
        // 【注意】用 StartAssetEditing 批量合并导入，避免 13 次 SaveAndReimport 逐个触发刷新（会拖到 MCP 超时）
        private static int ApplyTextureSettings(List<Texture2D> textures)
        {
            int changed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var tex in textures)
                {
                    string path = AssetDatabase.GetAssetPath(tex);
                    var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (importer == null) continue;

                    bool dirty = false;
                    if (importer.maxTextureSize > 512) { importer.maxTextureSize = 512; dirty = true; }
                    if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
                    if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                    if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; dirty = true; }

                    if (dirty)
                    {
                        importer.SaveAndReimport();
                        changed++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.Refresh();
            return changed;
        }

        // 创建或复用图集，重置成员与打包参数（幂等）
        private static SpriteAtlas CreateOrUpdateAtlas(List<Texture2D> textures)
        {
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AtlasPath);
            if (atlas == null)
            {
                atlas = new SpriteAtlas();
                AssetDatabase.CreateAsset(atlas, AtlasPath);
            }

            // 先移除旧成员（SpriteAtlasExtensions.Remove 对不存在的项是安全的）
            var existing = new Sprite[atlas.spriteCount];
            atlas.GetSprites(existing);
            if (existing.Length > 0) SpriteAtlasExtensions.Remove(atlas, existing);

            SpriteAtlasExtensions.Add(atlas, textures.ToArray());

            var packing = atlas.GetPackingSettings();
            packing.padding = 4;
            packing.blockOffset = 1;
            packing.enableRotation = false;          // UI 旋转会破坏九宫格朝向
            packing.enableTightPacking = true;
            packing.enableAlphaDilation = true;       // 防止缩放采样边缘漏色
            atlas.SetPackingSettings(packing);

            var texSettings = atlas.GetTextureSettings();
            texSettings.generateMipMaps = false;      // UI 不随距离缩小
            texSettings.readable = false;
            texSettings.sRGB = true;
            texSettings.filterMode = FilterMode.Bilinear;
            atlas.SetTextureSettings(texSettings);

            var platform = atlas.GetPlatformSettings("Standalone");
            platform.overridden = true;
            platform.maxTextureSize = 1024;
            platform.textureCompression = TextureImporterCompression.CompressedHQ;
            platform.compressionQuality = 60;
            atlas.SetPlatformSettings(platform);

            EditorUtility.SetDirty(atlas);
            AssetDatabase.SaveAssets();
            return atlas;
        }
    }
}
