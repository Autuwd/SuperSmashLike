// ============================================================================
// UIThemeM16Wizard.cs —— M16 界面重做：把新美术资源写进 UITheme.asset
// ----------------------------------------------------------------------------
// 【这个向导解决的问题】
//   主人反馈"UI 界面像蒙了一层滤镜、按键和背景没有资源设计"。
//   根因在 UISkinApplier：全屏底被填成一块不透明的纯色（theme.bg），
//   按钮只有一张常态框 + ColorTint 乘法染色。
//   代码侧已经改好（UISkin.ApplyBackdrop / ApplyButtonSprites 会优先用美术资源），
//   但**资源引用要落到 UITheme.asset 里才生效**——本向导就是那一步：
//   扫 Assets/_Game/Art/UI 下的约定文件名，逐个写进主题字段，并打印证据。
//
// 【怎么用】
//   菜单 SuperSmashLike/43. Apply M16 UI Art
//   或批处理：-executeMethod SuperSmashLike.EditorTools.UIThemeM16Wizard.Run
//
// 【为什么要打印证据】
//   本项目的交付规则要求"附验证证据"。向导会打印一张表：
//   字段名 | 资源路径 | 九宫格 border | 贴图尺寸，缺哪张一眼可见。
// ============================================================================

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using SuperSmashLike.UI;

namespace SuperSmashLike.EditorTools
{
    public static class UIThemeM16Wizard
    {
        const string ThemePath = "Assets/_Game/Resources/UITheme.asset";
        const string ArtDir = "Assets/_Game/Art/UI";

        /// <summary>字段名 → 文件名（不含扩展名）。字段必须真实存在于 UIThemeAsset 上。</summary>
        static readonly (string field, string file)[] Map =
        {
            ("panelFrame",      "UI_Frame_Panel_9s"),
            ("cardFrame",       "UI_Frame_Card_9s"),
            ("smallFrame",      "UI_Frame_Small_9s"),
            ("tabActiveFrame",  "UI_Tab_Active_9s"),
            ("buttonFrame",     "UI_Btn_Normal_9s"),
            ("buttonNormal",    "UI_Btn_Normal_9s"),
            ("buttonHover",     "UI_Btn_Hover_9s"),
            ("buttonPressed",   "UI_Btn_Pressed_9s"),
            ("buttonDisabled",  "UI_Btn_Disabled_9s"),
            ("header",          "UI_Header_Bar_9s"),
            ("barTrack",        "UI_Bar_Track_9s"),
            ("barFill",         "UI_Bar_Fill_9s"),
            ("parchmentSprite", "UI_Parchment_9s"),
            ("menuBackdrop",    "UI_Bg_MenuSoft"),
            ("titleBackdrop",   "UI_Bg_Title"),
        };

        [MenuItem("SuperSmashLike/43. Apply M16 UI Art", false, 43)]
        public static void Run()
        {
            var theme = AssetDatabase.LoadAssetAtPath<UIThemeAsset>(ThemePath);
            if (theme == null)
            {
                Debug.LogError($"[UIThemeM16] 找不到主题资产：{ThemePath}");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("[UIThemeM16] === M16 UI 资源落地 ===");
            sb.AppendLine("字段 | 资源 | border(px) | 尺寸 | 状态");

            var missing = new List<string>();
            int ok = 0;

            foreach (var (field, file) in Map)
            {
                string path = $"{ArtDir}/{file}.png";
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);

                var fi = typeof(UIThemeAsset).GetField(field);
                if (fi == null)
                {
                    sb.AppendLine($"{field} | {path} | - | - | 字段不存在（跳过）");
                    continue;
                }

                if (sp == null)
                {
                    missing.Add($"{field} <- {file}.png");
                    sb.AppendLine($"{field} | {path} | - | - | 缺资源（保持原值）");
                    continue;
                }

                fi.SetValue(theme, sp);

                var b = sp.border;
                string borderTxt = $"L{b.x:F0} B{b.y:F0} R{b.z:F0} T{b.w:F0}";
                sb.AppendLine($"{field} | {file} | {borderTxt} | {sp.texture.width}x{sp.texture.height} | OK");
                ok++;
            }

            // 整屏底浓度：1 = 原图（标题底不透明；菜单暗角层靠图自身 alpha）
            theme.backdropAlpha = 1f;

            EditorUtility.SetDirty(theme);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            sb.AppendLine($"[UIThemeM16] 写入 {ok}/{Map.Length} 项；缺失 {missing.Count} 项");
            foreach (var m in missing) sb.AppendLine("[UIThemeM16] 缺：" + m);

            // 复核：从资产再读一遍，证明真的落盘了（不是只改了内存对象）
            var reread = AssetDatabase.LoadAssetAtPath<UIThemeAsset>(ThemePath);
            sb.AppendLine("[UIThemeM16] 复核 buttonNormal=" +
                          (reread != null && reread.buttonNormal != null ? reread.buttonNormal.name : "null") +
                          " titleBackdrop=" +
                          (reread != null && reread.titleBackdrop != null ? reread.titleBackdrop.name : "null") +
                          " HasButtonSprites=" + (reread != null && reread.HasButtonSprites));

            Debug.Log(sb.ToString());
        }
    }
}
