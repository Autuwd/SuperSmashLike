using System.IO;
using SuperSmashLike.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// UISkinWizard — M13 统一皮肤（奇幻暖色版）一键落地（编辑器工具）
// 职责：生成 Resources/UITheme.asset，把所有切片/颜色/字体写进去。
// 使用：SuperSmashLike → 40. Build UI Theme (M13 Warm)
//       或 -batchmode -executeMethod SuperSmashLike.EditorTools.UISkinWizard.Run
//
// 【本版重做要点】（2026-11-08 主人反馈驱动）
//   1. 上一版用的 Frame_Box_03 是**灰蓝色**粗石框，配深冷蓝底 → 冷暖硬拼、
//      对比度极低，"换皮了也看不出来"。本版全部换成**暖金色木框**。
//   2. 颜色从冷蓝黑 (0.055,0.065,0.09) 改为**深胡桃木** (0.098,0.075,0.058)，
//      文字从冷白 (0.92,0.94,0.98) 改为**米白** (0.937,0.898,0.816)。
//   3. 框体选型全部实图比对过：大面板 = 金刺框(Box_18)，卡片 = 纯金细框(Box_19)，
//      按钮 = 金木框(Small_01)，小控件 = 金细框(Small_02)。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class UISkinWizard
    {
        private const string ThemeDir = "Assets/_Game/Resources";
        private const string ThemePath = "Assets/_Game/Resources/UITheme.asset";

        private const string FontBody = "Assets/_Game/Fonts/MSYH_Dynamic SDF.asset";
        private const string FontTitle = "Assets/_Game/Fonts/MSYH_Regular SDF.asset";
        private const string FontNumber = "Assets/_Game/Fonts/Grenze-SemiBold SDF.asset";

        private const string SpriteDir =
            "Assets/Synty/InterfaceFantasyWarriorHUD/Sprites/FantasyWarrior";

        [MenuItem("SuperSmashLike/40. Build UI Theme (M13 Warm)", false, 40)]
        public static void Setup() => Run();

        public static void Run()
        {
            EnsureDir(ThemeDir);

            var theme = AssetDatabase.LoadAssetAtPath<UIThemeAsset>(ThemePath);
            if (theme == null)
            {
                theme = ScriptableObject.CreateInstance<UIThemeAsset>();
                AssetDatabase.CreateAsset(theme, ThemePath);
            }

            // ==================== 字体 ====================
            theme.bodyFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontBody);
            theme.titleFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontTitle);
            theme.numberFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontNumber);
            if (theme.numberFont == null) theme.numberFont = theme.bodyFont;

            if (theme.bodyFont == null)
                Debug.LogWarning($"[UISkinWizard] 正文中文字体缺失：{FontBody}");
            if (theme.titleFont == null)
                Debug.LogWarning($"[UISkinWizard] 标题字体缺失：{FontTitle}");

            // ==================== 九宫格切片（暖色金框·分层用框）====================
            // 【换素材说明】原方案只用 4 张图、且大面板用了 Box_18（金刺框），
            //   全屏拉伸时四角金刺会被拉到屏幕四角（"两层UI叠着"的观感来源）。
            //   现按用途分层选图，全部实图比对过：
            //     Box_09 箭头金框    — 角部装饰克制的精致金框（大面板）
            //     Box_21 简洁金框    — 带角饰的清金框（卡片）
            //     Box_13 荆棘金框    — 粗边框有质感（按钮）
            //     Box_23 银色框      — 冷银对比，用于次级/隔行（区分层次）
            //     Small_01/Small_02  — 小尺寸线条框（页签/小控件）
            theme.panelFrame = Load("SPR_FantasyWarrior_Frame_Box_09");             // 大面板（箭头金框）
            theme.cardFrame = Load("SPR_FantasyWarrior_Frame_Box_21_Variant_01");   // 卡片（简洁金框）
            // 【按钮换框·关键】实测 Box_13 边角 240px，而主菜单按钮只有 56px 高，
            //   边框被压成细线、荆棘纹理全丢（看起来"没换素材"）。
            //   Box_07 边角 100px，配合 0.40 限幅（56×0.40=22.4px）能保住框的立体感。
            theme.buttonFrame = Load("SPR_FantasyWarrior_Frame_Box_07");            // 按钮（中边角金框）
            theme.smallFrame = Load("SPR_FantasyWarrior_Frame_Box_Small_01");       // 小控件（金木线框）
            theme.tabActiveFrame = Load("SPR_FantasyWarrior_Frame_Box_Small_02");   // 页签（细线框）
            theme.altFrame = Load("SPR_FantasyWarrior_Frame_Box_23");               // 次级/隔行（银框）
            theme.parchmentSprite = Load("SPR_FantasyWarrior_Box_Parchment_01");    // 羊皮纸
            theme.barTrack = Load("SPR_FantasyWarrior_Bar_Horizontal_01");          // 条槽
            theme.barFill = Load("SPR_FantasyWarrior_Bar_Horizontal_04");           // 金色填充
            theme.diamond = Load("SPR_FantasyWarrior_Frame_Diamond_01");            // 菱形
            theme.banner = Load("SPR_FantasyWarrior_Banner_01");                    // 横幅
            theme.header = Load("SPR_FantasyWarrior_Frame_Top_01");                 // 顶部装饰

            // ==================== 目标边角尺寸 ====================
            // 【关键】这些值决定"框看起来有多粗"。
            //   Box_09/21/23 边角 120~140px，Box_13 边角 240px，Small_01/02 边角 30px；
            //   UISkin 会按 border/目标 反算 mult，再按控件短边限幅（borderClampRatio）。
            theme.panelBorder = 42f;     // 大面板：角部装饰要看得见
            theme.cardBorder = 18f;
            theme.buttonBorder = 16f;    // 按钮：稍粗，更有"可点击"感
            theme.parchmentBorder = 40f;
            theme.barBorder = 8f;
            theme.bannerBorder = 12f;
            theme.smallBorder = 12f;
            theme.borderClampRatio = 0.40f;

            // ==================== 颜色令牌（奇幻暖色·提亮版）====================
            // 【重点】上一版 bg=0.098 太暗，主人反馈"暗得难以看清"。
            //   提亮到 0.180（约 1.8 倍），卡片再亮一档形成层次，
            //   同时保持暖色系，文字仍是米白（对比度足够）。
            theme.bg = new Color(0.180f, 0.140f, 0.105f, 1f);
            theme.bgTop = new Color(0.235f, 0.183f, 0.137f, 1f);
            theme.bgVignette = new Color(0.086f, 0.063f, 0.047f, 1f);
            theme.card = new Color(0.262f, 0.204f, 0.153f, 0.97f);
            theme.cardAlt = new Color(0.208f, 0.157f, 0.117f, 0.95f);
            theme.parchment = new Color(0.855f, 0.792f, 0.667f, 1f);
            theme.accent = new Color(1f, 0.820f, 0.310f, 1f);        // 提亮古金（高亮更醒目）
            theme.accentDeep = new Color(0.784f, 0.580f, 0.196f, 1f);
            theme.good = new Color(0.443f, 0.800f, 0.392f, 1f);
            theme.bad = new Color(0.898f, 0.361f, 0.302f, 1f);
            theme.textMain = new Color(0.972f, 0.945f, 0.882f, 1f);  // 更亮的米白
            theme.textDim = new Color(0.760f, 0.706f, 0.612f, 1f);
            theme.textOnGold = new Color(0.118f, 0.086f, 0.043f, 1f);
            theme.outline = new Color(0.031f, 0.020f, 0.012f, 0.9f);

            EditorUtility.SetDirty(theme);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // ==================== 自检输出 ====================
            int missing = 0;
            foreach (var s in new[]
            {
                theme.panelFrame, theme.cardFrame, theme.buttonFrame, theme.smallFrame,
                theme.parchmentSprite, theme.barTrack, theme.barFill, theme.diamond,
                theme.banner, theme.header,
            })
                if (s == null) missing++;

            Debug.Log($"[UISkinWizard] 主题已写入 {ThemePath}（切片缺失 {missing} 项）");
            if (missing > 0)
                Debug.LogError($"[UISkinWizard] 有 {missing} 张切片未找到，请检查 {SpriteDir}");
        }

        private static Sprite Load(string name)
        {
            string path = $"{SpriteDir}/{name}.png";
            var s = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (s == null) Debug.LogWarning($"[UISkinWizard] 切片缺失：{path}");
            return s;
        }

        private static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace("\\", "/");
            string name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent)) AssetDatabase.CreateFolder(parent, name);
        }
    }
}
