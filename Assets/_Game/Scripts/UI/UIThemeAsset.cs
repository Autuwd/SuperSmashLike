using TMPro;
using UnityEngine;

// ============================================================
// UIThemeAsset — 全项目唯一的 UI 视觉令牌表（颜色 / 字体 / 九宫格图）
// 职责：
//   1. 把所有"散在各面板脚本里的硬编码颜色"收口成一份可编辑资产
//   2. 提供九宫格框体 / 羊皮纸 / 条 / 横幅等切片图引用 + 目标边角尺寸
// 架构位置：UI 层基础设施（数据）
// 存放位置：Assets/_Game/Resources/UITheme.asset（UISkin 运行时按名加载）
//
// 【重点·风格定为「奇幻暖色」】（2026-11-08 主人拍板方案 1）
//   上一版用 SPR_FantasyWarrior_Frame_Box_03（灰蓝粗石框）配深冷蓝底，
//   冷暖硬拼 → 既不统一、也"看不出换了素材"。本版全部改暖色系：
//     底：深胡桃木色  卡片：羊皮纸暖棕  强调：古金
//     框：金色木框（Frame_Box_Small_01 / Frame_Box_04）
//   并且禁止冷色调（不再出现 0.055,0.065,0.09 这类蓝黑）。
//
// 【重点·九宫格边角尺寸】Synty 的 spriteBorder 是**原图像素值**（Frame_Box_Small_01
//   边角 30px、Frame_Box_04 边角 150px），差异极大。若直接用 Image.type=Sliced
//   默认 pixelsPerUnitMultiplier=1，150px 的角会撑满整个按钮。
//   这里声明每种框的**目标渲染边角尺寸**（画布单位，1920x1080 参考分辨率），
//   UISkin 再按 sprite.border 反算 pixelsPerUnitMultiplier，并在小控件上自动限幅。
// ============================================================
namespace SuperSmashLike.UI
{
    [CreateAssetMenu(menuName = "SuperSmashLike/UI Theme", fileName = "UITheme")]
    public class UIThemeAsset : ScriptableObject
    {
        public enum FrameKind
        {
            Panel = 0,      // 全屏/大面板外框（金角大框）
            Card = 1,       // 卡片/条目底框
            Button = 2,     // 按钮常态
            Parchment = 4,  // 羊皮纸内容底
            BarTrack = 5,   // 条状槽
            BarFill = 6,    // 条状填充
            Diamond = 7,    // 菱形（HUD 头像块）
            Banner = 8,     // 竖切横幅
            Header = 9,     // 顶部装饰
            Small = 10,     // 小号金框（行/页签/小按钮）
            TabActive = 11, // 页签激活态底
            Alt = 12,       // 次级/隔行（银框，用于层次对比）
        }

        #region 颜色令牌（奇幻暖色系）

        [Header("底色（暖胡桃木，已提亮以保证可读性）")]
        public Color bg = new(0.180f, 0.140f, 0.105f, 1f);          // 全屏底（提亮版）
        public Color bgTop = new(0.235f, 0.183f, 0.137f, 1f);       // 底图上部渐变
        public Color bgVignette = new(0.086f, 0.063f, 0.047f, 1f);  // 四周压暗

        [Header("卡片/面板（比底色亮一档，形成层次）")]
        public Color card = new(0.262f, 0.204f, 0.153f, 0.97f);     // 卡片底
        public Color cardAlt = new(0.208f, 0.157f, 0.117f, 0.95f);  // 次级卡片
        public Color parchment = new(0.855f, 0.792f, 0.667f, 1f);   // 羊皮纸

        [Header("强调与语义")]
        public Color accent = new(0.945f, 0.769f, 0.353f, 1f);       // 古金（选中/标题）
        public Color accentDeep = new(0.647f, 0.478f, 0.196f, 1f);  // 暗金（框线/按下）
        public Color good = new(0.510f, 0.784f, 0.431f, 1f);
        public Color bad = new(0.843f, 0.400f, 0.341f, 1f);

        [Header("文字（暖白，不用冷蓝白）")]
        public Color textMain = new(0.937f, 0.898f, 0.816f, 1f);    // 米白
        public Color textDim = new(0.694f, 0.643f, 0.545f, 1f);     // 灰褐
        public Color textOnGold = new(0.118f, 0.086f, 0.043f, 1f);  // 金底上的深字
        public Color outline = new(0.031f, 0.020f, 0.012f, 0.9f);

        #endregion

        [Header("字体（正文必须支持中文）")]
        public TMP_FontAsset titleFont;
        public TMP_FontAsset bodyFont;
        public TMP_FontAsset numberFont;

        #region 九宫格切片

        [Header("九宫格切片（全部暖色金框/羊皮纸，按用途分层）")]
        public Sprite panelFrame;       // 大面板（箭头金框 Box_09）
        public Sprite cardFrame;        // 卡片（简洁金框 Box_21）
        public Sprite buttonFrame;      // 按钮（荆棘金框 Box_13）
        public Sprite altFrame;         // 次级/隔行（银框 Box_23，与金框形成层次对比）
        public Sprite parchmentSprite;  // 羊皮纸
        public Sprite barTrack;
        public Sprite barFill;
        public Sprite diamond;
        public Sprite banner;
        public Sprite header;
        public Sprite smallFrame;       // 小号金线框
        public Sprite tabActiveFrame;

        // ---------- M16 新增：整屏背景资源（替掉"一层死滤镜"）----------
        // 【重点·为什么要有这两个字段】
        //   之前全屏底是**纯色** theme.bg（0.180,0.140,0.105）+ 全屏 Image 不透明，
        //   于是整个菜单看上去像蒙了一层灰棕色滤镜，没有任何设计感。
        //   现在拆成两张设计好的美术资源：
        //     titleBackdrop —— 标题页整屏远景美术底（不透明，有渐变/辉光/剪影/暗角）
        //     menuBackdrop  —— 游戏内面板的半透明暗角层（中心透出 3D 场景，四周压暗保可读）
        [Header("M16 整屏背景资源（留空则退回纯色 theme.bg 旧行为）")]
        public Sprite titleBackdrop;
        public Sprite menuBackdrop;

        [Tooltip("整屏背景整体浓度：1 = 原图；调小可让 3D 场景透出更多")]
        [Range(0f, 1f)] public float backdropAlpha = 1f;

        // ---------- M16 新增：按钮三态切片（SpriteSwap）----------
        // 【重点】之前按钮只有一张常态框，高亮靠 Outline 描边，
        //   悬停/按下在美术上看不出差别（主人反馈"按键没资源设计"）。
        //   齐套后走 Selectable.Transition.SpriteSwap：常态/悬停/按下/禁用各自成图。
        [Header("M16 按钮三态切片（留空则退回单框 + ColorTint 旧行为）")]
        public Sprite buttonNormal;
        public Sprite buttonHover;
        public Sprite buttonPressed;
        public Sprite buttonDisabled;

        public bool HasButtonSprites => buttonNormal != null;

        [Header("目标渲染边角尺寸（画布单位，1920x1080 参考分辨率）")]
        public float panelBorder = 46f;
        public float cardBorder = 20f;
        public float buttonBorder = 14f;
        public float parchmentBorder = 40f;
        public float barBorder = 8f;
        public float bannerBorder = 12f;
        public float headerBorder = 0f;
        public float smallBorder = 10f;

        [Tooltip("小控件边角自动限幅：边角不超过控件短边的该比例")]
        [Range(0.12f, 0.60f)] public float borderClampRatio = 0.40f;

        #endregion

        public Sprite GetSprite(FrameKind kind)
        {
            switch (kind)
            {
                case FrameKind.Panel: return panelFrame;
                case FrameKind.Card: return cardFrame;
                case FrameKind.Button: return buttonFrame;
                case FrameKind.Parchment: return parchmentSprite;
                case FrameKind.BarTrack: return barTrack;
                case FrameKind.BarFill: return barFill;
                case FrameKind.Diamond: return diamond;
                case FrameKind.Banner: return banner;
                case FrameKind.Header: return header;
                case FrameKind.Small: return smallFrame;
                case FrameKind.TabActive: return tabActiveFrame != null ? tabActiveFrame : smallFrame;
                case FrameKind.Alt: return altFrame != null ? altFrame : cardFrame;
            }
            return null;
        }

        public float GetBorder(FrameKind kind)
        {
            switch (kind)
            {
                case FrameKind.Panel: return panelBorder;
                case FrameKind.Card: return cardBorder;
                case FrameKind.Button: return buttonBorder;
                case FrameKind.Parchment: return parchmentBorder;
                case FrameKind.BarTrack: return barBorder;
                case FrameKind.BarFill: return barBorder;
                case FrameKind.Banner: return bannerBorder;
                case FrameKind.Header: return headerBorder;
                case FrameKind.Small: return smallBorder;
                case FrameKind.TabActive: return smallBorder;
                case FrameKind.Alt: return cardBorder;
            }
            return 0f;
        }
    }
}
