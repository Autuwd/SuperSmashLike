using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// UISkin — UI 皮肤应用器（把 UIThemeAsset 套到 Image / Button / TMP_Text 上）
// 职责：
//   1. 运行时按名加载 Resources/UITheme.asset（缺失时返回 null，全部退化到旧样式）
//   2. 提供 ApplyFrame / ApplyButton / ApplyTitle 等统一入口
//   3. 自动算九宫格 pixelsPerUnitMultiplier，并按控件尺寸限幅
// 架构位置：UI 层基础设施（服务）
//
// 【重点·九宫格边角换算 + 限幅】
//   uGUI 内部：渲染边角(canvas单位) = sprite.border / multipliedPixelsPerUnit
//   multipliedPixelsPerUnit = (spritePPU / canvasRefPPU) × pixelsPerUnitMultiplier
//   常见 spritePPU = canvasRefPPU = 100 ⇒ 渲染边角 = border / multiplier
//   ⇒ pixelsPerUnitMultiplier = border / 期望边角尺寸
//
//   【上一版 bug】按钮 420x56，期望边角 14，但没限幅 → 边角 20px×2 = 40px，
//   56 高的按钮中间只剩 16px，框被压扁变形，看起来像"没换素材"。
//   本版加 ClampBorder：边角 ≤ 控件短边 × borderClampRatio（默认 0.26）。
//   因此必须在控件尺寸已知后调用（Awake 之后 layout 已算好）。
//
// 【重点·降级安全】主题缺失、切片缺失、字体缺失时一律回退原纯色表现。
// ============================================================
namespace SuperSmashLike.UI
{
    public static class UISkin
    {
        private const string ThemePath = "UITheme";

        private static UIThemeAsset _theme;
        private static bool _loaded;

        /// <summary>运行时主题（首次访问时加载；找不到返回 null）</summary>
        public static UIThemeAsset Theme
        {
            get
            {
                if (!_loaded)
                {
                    _theme = Resources.Load<UIThemeAsset>(ThemePath);
                    // 【重点】只在"确实加载到了"时才锁定缓存；
                    //   批处理/首次导入时 Resources 可能尚未就绪，
                    //   若此时把 _loaded 置 true 会永久锁定为 null（皮肤层永远不生效）。
                    if (_theme != null) _loaded = true;
                }
                return _theme;
            }
        }

        private static string[] _candidatePaths;

        /// <summary>
        /// 多路径兜底加载。
        /// 【重点·为何需要】`[RuntimeInitializeOnLoadMethod(BeforeSceneLoad)]` 阶段
        ///   Resources.Load 时常拿不到对象（资源系统还没就绪），
        ///   导致 AttachToCanvas 里 `Theme == null` 直接 return → 整套皮肤从未挂载。
        ///   这是"58 个按钮换了皮、实机却还是默认灰按钮"的根因。
        ///   这里不依赖 Resources：先用 Resources.Load，失败则用 AssetDatabase 路径（仅编辑器），
        ///   再失败则用「已加载对象里找同名 UITheme」兜底。
        /// </summary>
        public static UIThemeAsset LoadThemeRobust()
        {
            if (_theme != null) return _theme;

            // 1) 标准 Resources
            _theme = Resources.Load<UIThemeAsset>(ThemePath);
            if (_theme != null) { _loaded = true; return _theme; }

#if UNITY_EDITOR
            // 2) 编辑器下走 AssetDatabase（不受 Resources 就绪时机影响）
            if (_candidatePaths == null)
                _candidatePaths = new[]
                {
                    "Assets/_Game/Resources/UITheme.asset",
                    "Assets/Resources/UITheme.asset",
                };
            foreach (var p in _candidatePaths)
            {
                _theme = UnityEditor.AssetDatabase.LoadAssetAtPath<UIThemeAsset>(p);
                if (_theme != null) { _loaded = true; return _theme; }
            }
#endif

            // 3) 已加载对象兜底（编辑器热重载 / 首次导入时有效）
            var all = Resources.FindObjectsOfTypeAll<UIThemeAsset>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                _theme = all[i];
                _loaded = true;
                return _theme;
            }

            return null;
        }

        /// <summary>编辑器/批处理里主动注入主题（避免依赖 Resources 导入时序）</summary>
        public static void SetTheme(UIThemeAsset theme)
        {
            _theme = theme;
            _loaded = theme != null;
        }

        /// <summary>清空缓存（资源重新导入后强制重载）</summary>
        public static void ResetCache()
        {
            _theme = null;
            _loaded = false;
        }

        #region 颜色 / 字体

        public static Color Bg => Theme != null ? Theme.bg : new Color(0.098f, 0.075f, 0.058f, 1f);
        public static Color Card => Theme != null ? Theme.card : new Color(0.176f, 0.137f, 0.102f, 0.97f);
        public static Color TextMain => Theme != null ? Theme.textMain : new Color(0.937f, 0.898f, 0.816f, 1f);
        public static Color TextDim => Theme != null ? Theme.textDim : new Color(0.694f, 0.643f, 0.545f, 1f);
        public static Color Accent => Theme != null ? Theme.accent : new Color(0.945f, 0.769f, 0.353f, 1f);

        public static TMP_FontAsset BodyFont(TMP_FontAsset fallback)
        {
            var f = Theme != null ? Theme.bodyFont : null;
            return f != null ? f : fallback;
        }

        public static TMP_FontAsset TitleFont(TMP_FontAsset fallback)
        {
            var f = Theme != null ? Theme.titleFont : null;
            return f != null ? f : fallback;
        }

        /// <summary>数字字体（Grenze 无 CJK 字形，只用于纯数字/英文文案）</summary>
        public static TMP_FontAsset NumberFont(TMP_FontAsset fallback)
        {
            var f = Theme != null ? Theme.numberFont : null;
            return f != null ? f : fallback;
        }

        #endregion

        #region 九宫格

        /// <summary>
        /// 把一个 Image 套成九宫格框体；图缺失时保持当前纯色表现。
        /// 【重点】会自动按控件当前尺寸限幅边角，避免小控件的框被压扁。
        /// </summary>
        public static bool ApplyFrame(Image img, UIThemeAsset.FrameKind kind, bool keepColor = true,
            float tint = 1f)
        {
            if (img == null) return false;
            var theme = Theme;
            if (theme == null) return false;

            var sprite = theme.GetSprite(kind);
            if (sprite == null) return false;

            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.preserveAspect = false;

            // 菱形/横幅/顶部装饰是固定比例图，不切片（切了会破形）
            if (kind == UIThemeAsset.FrameKind.Diamond ||
                kind == UIThemeAsset.FrameKind.Header)
            {
                img.type = Image.Type.Simple;
                img.preserveAspect = true;
            }

            ApplyBorderMultiplier(img, theme, kind);

            if (!keepColor || img.color.a <= 0.02f)
                img.color = Color.white;
            else if (tint != 1f)
            {
                var c = img.color;
                img.color = new Color(c.r * tint, c.g * tint, c.b * tint, c.a);
            }
            return true;
        }

        /// <summary>
        /// 计算并写入 pixelsPerUnitMultiplier：
        /// 先按"期望边角尺寸"算，再按控件短边限幅。
        /// </summary>
        public static void ApplyBorderMultiplier(Image img, UIThemeAsset theme,
            UIThemeAsset.FrameKind kind)
        {
            if (img == null || img.sprite == null || theme == null) return;

            float borderPx = Mathf.Max(
                Mathf.Max(img.sprite.border.x, img.sprite.border.y),
                Mathf.Max(img.sprite.border.z, img.sprite.border.w));

            float target = theme.GetBorder(kind);
            if (borderPx <= 0f || target <= 0f) return;

            // ---- 限幅：边角不得超过控件短边的 borderClampRatio ----
            var rect = img.rectTransform.rect;
            float shortSide = Mathf.Min(Mathf.Abs(rect.width), Mathf.Abs(rect.height));
            if (shortSide > 1f)
            {
                float maxBorder = shortSide * theme.borderClampRatio;
                if (target > maxBorder) target = maxBorder;
            }

            img.pixelsPerUnitMultiplier = Mathf.Max(0.01f, borderPx / Mathf.Max(0.01f, target));
        }

        /// <summary>控件尺寸变化后重新限幅（例如内容区重排）</summary>
        public static void RefreshFrame(Image img, UIThemeAsset.FrameKind kind)
        {
            if (img == null) return;
            ApplyBorderMultiplier(img, Theme, kind);
        }

        /// <summary>把 Image 设成纯色填充（无图/不适合切片的场合）</summary>
        public static void ApplySolid(Image img, Color color)
        {
            if (img == null) return;
            img.sprite = null;
            img.type = Image.Type.Simple;
            img.color = color;
        }

        #endregion

        #region 按钮

        /// <summary>
        /// 套按钮皮肤：暖金框 + 明确的三态色。
        /// 【重点·高亮要明显】上一版 normal=白、sel=金，但框本身是灰蓝，
        ///   金 tint 乘在灰蓝上偏脏。现在框是暖金色，tint 会得到鲜明的金黄。
        /// </summary>
        public static void ApplyButton(Button btn, UIThemeAsset.FrameKind kind = UIThemeAsset.FrameKind.Button)
        {
            if (btn == null) return;
            var img = btn.targetGraphic as Image;
            if (img == null) img = btn.GetComponent<Image>();

            // 【M16】主题里配齐了按钮三态美术 → 走 SpriteSwap（常态/悬停/按下/禁用各自成图），
            //   不再靠 ColorTint 乘法染色（那套在深棕框上几乎看不出悬停）。
            if (ApplyButtonSprites(btn)) return;

            if (img != null)
            {
                img.color = Color.white;   // 切片图自身带色，先归白
                if (!ApplyFrame(img, kind, true))
                    img.color = Theme != null ? Theme.card : new Color(0.176f, 0.137f, 0.102f, 0.97f);
            }

            ApplyButtonColors(btn);
        }

        /// <summary>主题是否配了整套按钮三态切片。</summary>
        public static bool HasButtonSprites
        {
            get { var t = Theme; return t != null && t.HasButtonSprites; }
        }

        /// <summary>
        /// 【M16 新增】把按钮切成 SpriteSwap 多态皮肤。
        /// 【重点·为什么用 SpriteSwap 而不是 ColorTint】
        ///   ColorTint 是**乘法**：白底框 × 金色 = 框被冲成纯黄白（木纹丢失，见 ApplyButtonColors 注释）；
        ///   且悬停只改亮度，看不出"被指到"的设计感。
        ///   SpriteSwap 每个状态换一张图 → 悬停可以做成"描边亮起 + 内部提亮"，按下可以"整体下沉变暗"。
        /// 【注意·顺序陷阱】ApplyButtonColors 会把 transition 拽回 ColorTint，
        ///   所以本方法必须在它之后调用（或干脆不调它）——见本方法末尾的 transition 赋值。
        /// 【注意·targetGraphic】按钮高亮由 targetGraphic 驱动；若按钮的图不在 targetGraphic 上，
        ///   这里会尝试把 Image 找回来，找不到就放弃（返回 false，退回旧行为，不抛异常）。
        /// 返回 true = 已按 SpriteSwap 落地。
        /// </summary>
        public static bool ApplyButtonSprites(Button btn, UIThemeAsset.FrameKind kind = UIThemeAsset.FrameKind.Button)
        {
            if (btn == null) return false;
            var theme = Theme;
            if (theme == null || !theme.HasButtonSprites) return false;

            var img = btn.targetGraphic as Image;
            if (img == null) img = btn.GetComponent<Image>();
            if (img == null) img = btn.GetComponentInChildren<Image>(true);
            if (img == null) return false;

            img.sprite = theme.buttonNormal;
            img.type = Image.Type.Sliced;
            img.color = Color.white;
            ApplyBorderMultiplier(img, theme, kind);

            var st = btn.spriteState;
            st.highlightedSprite = theme.buttonHover != null ? theme.buttonHover : theme.buttonNormal;
            st.pressedSprite = theme.buttonPressed != null ? theme.buttonPressed : theme.buttonNormal;
            st.selectedSprite = theme.buttonHover != null ? theme.buttonHover : theme.buttonNormal;
            st.disabledSprite = theme.buttonDisabled != null ? theme.buttonDisabled : theme.buttonNormal;
            btn.spriteState = st;

            // 【重点】SpriteSwap 下 colors 不再生效，但保留一份全白 colors 以防有人切回 ColorTint
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.pressedColor = Color.white;
            colors.disabledColor = Color.white;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.05f;
            btn.colors = colors;

            btn.transition = Selectable.Transition.SpriteSwap;
            return true;
        }

        /// <summary>
        /// 统一按钮三态色。
        /// 【重点·为什么 normal/selected 都必须是白】
        ///   实测教训：上一版把 selectedColor 设成金色 (1,0.82,0.31)，
        ///   但 ColorTint 是**乘到 targetGraphic 上**的：
        ///   白底金色木框 × 金色 = 整块框被冲成纯黄白，木纹全丢（"选中就变白框"）。
        ///   所以三态全部归白（不做乘法染色），
        ///   高亮改由「Outline 金色描边 + 放大」表达，那才是能看清的。
        /// </summary>
        public static void ApplyButtonColors(Button btn)
        {
            if (btn == null) return;

            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white;   // 不染色，靠描边表达
            colors.selectedColor = Color.white;      // 同上
            colors.pressedColor = new Color(0.86f, 0.86f, 0.86f, 1f); // 按下略微压暗
            colors.disabledColor = new Color(0.55f, 0.52f, 0.48f, 0.55f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.05f;
            btn.colors = colors;

            // 【M16】若已切成 SpriteSwap（有整套三态美术），不要拽回 ColorTint
            if (btn.transition != Selectable.Transition.ColorTint &&
                btn.transition != Selectable.Transition.Animation &&
                btn.transition != Selectable.Transition.SpriteSwap)
                btn.transition = Selectable.Transition.ColorTint;
        }

        /// <summary>
        /// 强制按钮文字为亮色。
        /// 【重点·上一版的 bug】ApplyTextColors 用"向上找不透明 Image 的亮度"判背景，
        ///   但文字是按钮的子物体 → 它把**按钮自己的金框**当成亮背景，
        ///   于是把文字改成深色 → 深底上的深字，几乎看不见。
        /// 【本版补充】实测 PersonalRecordsBtn / PersonalBackBtn 的文字是
        ///   RGBA(0.118,0.086,0.043)（= textOnGold 近黑），压在深棕底上完全不可读。
        ///   这里不仅处理"太暗"，也处理"用了 textOnGold"的情况，统一成米白。
        /// </summary>
        public static void ForceButtonTextBright(Button btn)
        {
            if (btn == null) return;
            var theme = Theme;
            if (theme == null) return;

            foreach (var t in btn.GetComponentsInChildren<TMP_Text>(true))
            {
                if (t == null) continue;
                var c = t.color;

                // 【注意】保留富文本标记色的情况（如 <color=#00FF66>已确认</color>）
                //   这类整段文字会被 TMP 解析成标记色，我们不该强行改。
                if (t.text != null && t.text.Contains("<color=")) continue;

                t.color = new Color(theme.textMain.r, theme.textMain.g, theme.textMain.b, c.a);
            }
        }

        /// <summary>额外给按钮加"选中放大 + 金色描边"的强化高亮（只做一次）</summary>
        public static void AddFocusOutline(Button btn)
        {
            if (btn == null) return;
            var img = btn.targetGraphic as Image;
            if (img == null) return;

            var outline = img.GetComponent<Outline>();
            if (outline == null)
            {
                outline = img.gameObject.AddComponent<Outline>();
                outline.effectDistance = new Vector2(3f, -3f);
                outline.useGraphicAlpha = false;
            }
            var theme = Theme;
            outline.effectColor = theme != null
                ? new Color(theme.accent.r, theme.accent.g, theme.accent.b, 0.95f)
                : new Color(1f, 0.82f, 0.29f, 0.95f);

            // 【重点】默认关闭；焦点由各面板在切换时显式开启（SetOutlineVisible）。
            //   【上一版 bug】原写 outline.enabled = false 就再也没人开过，
            //   于是"高亮完全看不见"。现在提供显式开关，并由面板调用。
            outline.enabled = false;
        }

        /// <summary>显式开关某个控件的金色描边（高亮/取消高亮用）</summary>
        public static void SetOutlineVisible(Graphic g, bool on)
        {
            if (g == null) return;
            var o = g.GetComponent<Outline>();
            if (o == null)
            {
                if (!on) return;
                o = g.gameObject.AddComponent<Outline>();
                var theme = Theme;
                o.effectColor = theme != null
                    ? new Color(theme.accent.r, theme.accent.g, theme.accent.b, 0.95f)
                    : new Color(1f, 0.82f, 0.29f, 0.95f);
                o.effectDistance = new Vector2(3f, -3f);
                o.useGraphicAlpha = false;
            }
            o.enabled = on;
        }

        #endregion

        #region 文本

        public static void ApplyText(TMP_Text t, bool isTitle = false)
        {
            if (t == null) return;
            var theme = Theme;
            if (theme == null) return;

            // 【重点·字体只换标题】正文必须保留 CJK 字体；
            //   Grenze/Texturina 无中文字形，正文换上去会整片变方块。
            if (isTitle && theme.titleFont != null && theme.titleFont.HasCharacter('赛'))
                t.font = theme.titleFont;
        }

        public static void ApplyOutline(TMP_Text t, float width = 1.2f)
        {
            if (t == null) return;
            var theme = Theme;
            if (theme == null) return;
            var o = t.fontSharedMaterial;
            if (o != null)
            {
                o.SetFloat(ShaderUtilities.ID_OutlineWidth, width);
                o.SetColor(ShaderUtilities.ID_OutlineColor, theme.outline);
            }
        }

        #endregion

        #region 面板底

        /// <summary>
        /// 全屏底：优先使用**设计好的美术底**，没有资源时才退回纯色。
        /// 【重点·这就是"去掉一层滤镜"的落点】
        ///   旧实现 sprite=null + color=theme.bg(0.18,0.14,0.105)：
        ///   全屏 Image 被填成一块不透明灰棕纯色，视觉上就是蒙了一层滤镜，没有任何设计。
        ///   现在分两种底：
        ///     isTitle=true  → theme.titleBackdrop（整屏远景美术底：渐变+辉光+剪影+暗角，不透明）
        ///     isTitle=false → theme.menuBackdrop （半透明暗角层：中心透出 3D 场景，四周压暗保文字可读）
        ///   两者都没有时，才退回旧的纯色底（保证老工程不炸）。
        /// 【注意】raycastTarget 必须关掉：全屏底吃到点击会把下面所有按钮废掉。
        /// </summary>
        public static void ApplyBackdrop(Image img, bool isTitle = false, float alphaScale = 1f)
        {
            if (img == null) return;
            var theme = Theme;

            // 【重点·两种全屏层，别混用】
            //   alpha >= 0.9 → "整页"背景（标题页/选人页/结算页/舞台选择页/暂停页）：
            //     原设计就是不透明地把 3D 场景盖住 → 用整屏美术底 titleBackdrop（渐变+辉光+剪影+暗角）。
            //   alpha <  0.9 → "半透明遮罩"（移动表 0.39 / 设置弹窗 0.35）：
            //     它的职责是压暗后面的东西 → 用暗角层 menuBackdrop，并按原 alpha 淡化。
            //   这样既去掉了"一整片死色"，又不会把遮罩层误做成不透明底（那会让弹窗后面全黑）。
            bool opaquePage = alphaScale >= 0.9f;

            Sprite art = null;
            if (theme != null)
            {
                art = (opaquePage || isTitle) ? theme.titleBackdrop : theme.menuBackdrop;
                // 兜底：目标那张缺失时用另一张，避免退回纯色
                if (art == null) art = (opaquePage || isTitle) ? theme.menuBackdrop : theme.titleBackdrop;
            }

            if (art != null)
            {
                img.sprite = art;
                img.type = Image.Type.Simple;   // 整屏底不能切片（拉伸会破形）
                img.preserveAspect = false;
                float a = opaquePage
                    ? 1f
                    : Mathf.Clamp01(theme.backdropAlpha) * Mathf.Clamp01(alphaScale);
                img.color = new Color(1f, 1f, 1f, a);
                img.raycastTarget = false;
                return;
            }

            img.sprite = null;
            img.type = Image.Type.Simple;
            var fallback = theme != null ? theme.bg : new Color(0.098f, 0.075f, 0.058f, 1f);
            img.color = new Color(fallback.r, fallback.g, fallback.b, Mathf.Clamp01(alphaScale));
            img.raycastTarget = false;
        }

        #endregion
    }
}
