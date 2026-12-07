using System.IO;
using UnityEditor;
using UnityEngine;

// ============================================================
// InputIconSetupWizard — Q21：把 Synty 键位图标导入为 Sprite 并验证
// ------------------------------------------------------------
// 【为什么需要它】
//   TrainingInputDisplay 改用 Resources.Load<Sprite>("InputIcons/xxx") 取按键图片。
//   但直接把 png 丢进 Resources 目录，Unity 默认导入类型是 Texture，
//   Sprite 字段会拿到 null → 输入条仍然只剩文字兜底（等于没图片化）。
//   本向导把 Assets/_Game/Resources/InputIcons/*.png 统一设成 Sprite 并保存。
// 【幂等】重复执行只改 TextureType，不会破坏已有引用。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class InputIconSetupWizard
    {
        private const string IconDir = "Assets/_Game/Resources/InputIcons";

        [MenuItem("Tools/SuperSmashLike/62. Setup Input Icons (Q21)", priority = 620)]
        public static void Run()
        {
            if (!Directory.Exists(IconDir))
            {
                Debug.LogError($"[InputIcon] 目录不存在: {IconDir}");
                return;
            }

            var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { IconDir });
            int changed = 0, ok = 0, failed = 0;

            foreach (var guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                bool dirty = false;
                if (importer.textureType != TextureImporterType.Sprite)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    dirty = true;
                }
                // UI 用图：关闭 mipmap / 用双线性，避免小图在 HUD 上糊
                if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
                if (importer.filterMode != FilterMode.Bilinear) { importer.filterMode = FilterMode.Bilinear; dirty = true; }

                if (dirty) { importer.SaveAndReimport(); changed++; }
            }

            AssetDatabase.Refresh();

            // 逐个验证 Resources 加载路径是否真的能拿到 Sprite
            string[] names =
            {
                "Kb_Right", "Kb_Left", "Kb_Up", "Kb_Down", "Kb_Space", "Kb_Key",
                "Pad_Dpad_Right", "Pad_Dpad_Left", "Pad_Dpad_Up", "Pad_Dpad_Down",
                "Pad_A", "Pad_X", "Pad_Y", "Pad_LT",
            };

            foreach (var n in names)
            {
                var s = Resources.Load<Sprite>("InputIcons/" + n);
                if (s != null) { ok++; }
                else { failed++; Debug.LogWarning($"[InputIcon] 加载失败: InputIcons/{n}（类型可能不是 Sprite）"); }
            }

            Debug.Log($"[InputIcon] 导入完成：改写 {changed} 个 / 加载成功 {ok} / 失败 {failed}");
            AssetDatabase.SaveAssets();
        }
    }
}
