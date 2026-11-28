// ============================================================================
// UIArtImportWizard.cs —— M16 UI 美术资源导入设置（Sprite 类型 + 九宫格 border）
// ----------------------------------------------------------------------------
// 【这个向导解决的问题】
//   .tools/ui-art/gen_ui_art.py 程序化生成的 14 张 PNG 落盘后，.meta 还是 Unity
//   默认导入（textureType=Default、spriteImportMode=None、spriteBorder=0,0,0,0），
//   于是 AssetDatabase.LoadAssetAtPath<Sprite>(path) 返回 null，
//   UIThemeM16Wizard（菜单 43）一个字段都写不进去。本向导把每张图按文件名
//   设置成可用的九宫格 Sprite，是"生成 PNG"和"写进 UITheme.asset"之间的那一步。
//
// 【怎么用】
//   菜单 SuperSmashLike/42. Import UI Art (M16)
//   或 MCP 脚本：SuperSmashLike.EditorTools.UIArtImportWizard.ImportAll()
//
// 【九宫格 border 为什么按文件名硬编码】
//   每张图的圆角半径与金边宽度在 gen_ui_art.py 的 SPECS 里就定死了，border 必须
//   等于"不能再拉伸的角部尺寸"，否则拉伸时要么把圆角拉变形、要么切到四角铆钉。
//   按钮左右 24 而上下 20：按钮横向要容下更宽的圆角，纵向很少拉伸。
//   两张整屏底图（Title / MenuSoft）是 Simple 拉伸，不设 border。
//
// 【踩坑记录】
//   1) textureType 从 Default 改成 Sprite 的同一批次里写 spriteBorder 可能被丢弃，
//      所以本向导写两遍：先设置全部属性 SaveAndReimport，再回读校验，不一致就补写。
//   2) 96x64 / 96x48 / 32x16 都是 NPOT，npotScale 默认 ToNearest 会重采样糊掉金边，
//      必须显式设成 None。
//   3) UI 贴图不能压缩：textureCompression=Uncompressed，压缩会在金边产生块状色斑。
//   4) UI 贴图不需要 mipmap；九宫格拉伸靠 Clamp 避免边缘重复取样。
// ============================================================================

using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace SuperSmashLike.EditorTools
{
    public static class UIArtImportWizard
    {
        const string ArtDir = "Assets/_Game/Art/UI";

        // 文件名（不含扩展名） + border 左/下/右/上（像素）。全 0 = 不设九宫格（整屏底图）。
        static readonly (string file, float l, float b, float r, float t)[] Specs =
        {
            ("UI_Frame_Panel_9s",  48, 48, 48, 48),   // 大面板：22px 圆角 + 3px 金边 + 四角铆钉
            ("UI_Frame_Card_9s",   24, 24, 24, 24),   // 卡片：12px 圆角 + 2px 金边
            ("UI_Frame_Small_9s",  16, 16, 16, 16),   // 小框：8px 圆角 + 细金线
            ("UI_Btn_Normal_9s",   24, 20, 24, 20),   // 按钮：左右 24 / 上下 20
            ("UI_Btn_Hover_9s",    24, 20, 24, 20),   // 悬停：外发光同样留边
            ("UI_Btn_Pressed_9s",  24, 20, 24, 20),
            ("UI_Btn_Disabled_9s", 24, 20, 24, 20),
            ("UI_Tab_Active_9s",   16, 16, 16, 16),   // 页签：8px 圆角 + 顶部金边
            ("UI_Header_Bar_9s",   12, 12, 12, 12),   // 标题条：7px 圆角
            ("UI_Bar_Track_9s",    6,  6,  6,  6),    // 进度槽：4px 圆角
            ("UI_Bar_Fill_9s",     6,  6,  6,  6),    // 进度条填充
            ("UI_Parchment_9s",    24, 24, 24, 24),   // 羊皮纸：10px 圆角 + 纤维纹
            ("UI_Bg_Title",        0,  0,  0,  0),    // 整屏底：不设九宫格
            ("UI_Bg_MenuSoft",     0,  0,  0,  0),    // 半透明暗角层：不设九宫格
        };

        [MenuItem("SuperSmashLike/42. Import UI Art (M16)", false, 42)]
        public static void Run() => Debug.Log(ImportAll());

        /// <summary>逐张设置导入参数并输出证据表；返回同一份报告文本。</summary>
        public static string ImportAll()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[UIArtImport] === M16 UI 美术资源导入 ===");
            sb.AppendLine("name | textureType | spriteBorder | w x h | sprite");

            int ok = 0, bad = 0;
            foreach (var s in Specs)
            {
                string path = $"{ArtDir}/{s.file}.png";
                string full = FullPath(path);
                if (!File.Exists(full))
                {
                    sb.AppendLine($"{s.file} | - | - | - | 文件缺失（{full}）");
                    bad++;
                    continue;
                }

                var want = new Vector4(s.l, s.b, s.r, s.t);
                Apply(path, want);

                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if (imp == null || sp == null)
                {
                    sb.AppendLine($"{s.file} | {(imp == null ? "?" : ((int)imp.textureType).ToString())} | - | - | Sprite 为 null（导入失败）");
                    bad++;
                    continue;
                }

                var bd = sp.border;
                string btxt = $"L{bd.x:F0} B{bd.y:F0} R{bd.z:F0} T{bd.w:F0}";
                string flag = "OK";
                if (bd != want) { flag = $"border 不符（期望 L{want.x:F0} B{want.y:F0} R{want.z:F0} T{want.w:F0}）"; bad++; }
                else ok++;

                sb.AppendLine($"{s.file} | {(int)imp.textureType} | {btxt} | {sp.texture.width} x {sp.texture.height} | {flag}");
            }

            sb.AppendLine($"[UIArtImport] 合计 {Specs.Length} 张：符合 {ok}，异常 {bad}");
            sb.AppendLine($"[UIArtImport] 抽查 LoadAssetAtPath<Sprite>(\"{ArtDir}/UI_Btn_Normal_9s.png\") != null → " +
                          (AssetDatabase.LoadAssetAtPath<Sprite>($"{ArtDir}/UI_Btn_Normal_9s.png") != null));

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return sb.ToString();
        }

        /// <summary>只读校验（不写任何导入设置），用于复核。</summary>
        public static string Verify()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[UIArtImport] === 只读复核 ===");
            foreach (var s in Specs)
            {
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"{ArtDir}/{s.file}.png");
                if (sp == null) { sb.AppendLine($"{s.file} | null"); continue; }
                var bd = sp.border;
                sb.AppendLine($"{s.file} | {sp.name} | L{bd.x:F0} B{bd.y:F0} R{bd.z:F0} T{bd.w:F0} | {sp.texture.width} x {sp.texture.height}");
            }
            return sb.ToString();
        }

        static void Apply(string path, Vector4 border)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return;

            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.spritePixelsPerUnit = 100f;
            imp.filterMode = FilterMode.Bilinear;            // 非像素画，双线性更顺滑
            imp.mipmapEnabled = false;                       // UI 贴图不需要 mipmap
            imp.alphaIsTransparency = true;
            imp.wrapMode = TextureWrapMode.Clamp;            // 九宫格拉伸时避免边缘重复取样
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.npotScale = TextureImporterNPOTScale.None;   // NPOT 图（96x64 等）不要重采样
            imp.maxTextureSize = 2048;                       // 最大图 1920x1080，必须 >= 2048
            imp.sRGBTexture = true;
            imp.spriteBorder = border;
            imp.SaveAndReimport();

            // 回读校验：改成 Sprite 的同一批次里 spriteBorder 可能被丢弃，补写一次
            var re = AssetImporter.GetAtPath(path) as TextureImporter;
            if (re != null && re.spriteBorder != border)
            {
                re.spriteBorder = border;
                re.SaveAndReimport();
            }
        }

        /// <summary>Assets/... 相对路径 → 绝对路径（不依赖编辑器进程的当前目录）。</summary>
        static string FullPath(string assetPath)
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(root, assetPath).Replace('\\', '/');
        }
    }
}
