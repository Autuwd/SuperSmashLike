using UnityEngine;
using UnityEngine.UI;

// ============================================================
// UISkinApplier — 运行时全局套皮肤（自举，无需改场景）
// 职责：
//   1. 游戏启动时给每个根 Canvas 挂上本组件
//   2. 把纯色底板 Image 统一换成「深胡桃木底 + 金框」
//   3. 把按钮底图换成暖金框 + 明确三态色 + 选中描边
// 架构位置：UI 层基础设施（自举）
//
// 【重点·为什么用运行时自举而不是构建期改场景】
//   实测：用编辑器向导打开 BattleTest.unity 再保存，Unity 会重新序列化整个场景，
//   42353 → 58198 行、382 → 538 个 GameObject（嵌套预制体被展开），回归风险不可接受。
//   运行时自举后场景文件 0 改动，效果等价，且新增面板自动纳入。
//
// 【重点·本版重做要点】（2026-11-08 主人反馈驱动）
//   a) 上一版只改按钮，**面板底色没动** → 深蓝底 + 金色框 = 冷暖拼贴，
//      所以"暗色亮色结合"。本版把纯色底板也统一成暖胡桃木色。
//   b) 上一版把**头像/图标/进度条**也误当成按钮底色处理 → 图标被金框盖住。
//      本版用 collectNames + skipNames 双向白名单，且只动 alpha 高的纯色底。
//   c) 高亮"不明显" → 现在按钮选中时同时启用 Outline 描边 + 放大 + 金色 tint。
//
// 【重点·不破坏布局】只改 Image 的 sprite/type/color/pixelsPerUnitMultiplier，
//   绝不改 RectTransform 的锚点/尺寸/位置 —— 换皮不改版式。
// ============================================================
namespace SuperSmashLike.UI
{
    [DefaultExecutionOrder(-100)]
    public class UISkinApplier : MonoBehaviour
    {
        [Header("换皮开关")]
        public bool applyButtons = true;
        public bool applyBackgrounds = true;
        public bool applyTextColors = true;

        [Header("识别为「面板大框」的对象名（精确匹配）")]
        public string[] panelNames = { "Background", "TitlePanel", "PageGraphics", "Bg", "PanelFrame" };

        [Header("跳过换皮的对象名（子串匹配：头像/图标/遮罩/滑块/滚动条/下拉模板）")]
        public string[] skipNames =
        {
            "Portrait", "Diamond", "Thumbnail", "Icon", "Mask",
            "Slider", "Handle", "Scrollbar", "Dropdown", "Template",
            "Arrow", "Checkmark", "M13_", "Rim", "Glow", "Bar",
            // 【注意】不要写 "Preview"：会误伤 BigPreview（那是纯白占位块，
            //   恰恰是需要暖化的对象）。
        };

        [Header("即使无 sprite 也保持纯白的对象名（这类是深色底上的必要亮色）")]
        public string[] keepWhiteNames = { "BigPreview" };

        private int _lastChildCount = -1;
        private float _nextScan;

        #region 自举

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(
            UnityEngine.SceneManagement.Scene scene,
            UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            AttachToCanvas();
        }

        /// <summary>给场景中的根 Canvas 挂上应用器</summary>
        public static void AttachToCanvas()
        {
            // 【重点】必须用健壮加载，不能直接用 Theme：
            //   sceneLoaded 时机 Resources 常未就绪 → Theme 为 null → 直接 return
            //   → 整套皮肤从未挂载（这就是"按钮没换素材"的根因）。
            if (UISkin.LoadThemeRobust() == null)
            {
                Debug.LogWarning("[UISkinApplier] 主题加载失败，皮肤层不启用（查 Resources/UITheme.asset）");
                return;
            }

            var canvases = Object.FindObjectsOfType<Canvas>();
            int attached = 0;
            for (int i = 0; i < canvases.Length; i++)
            {
                var c = canvases[i];
                if (c == null) continue;
                if (c.transform.parent != null) continue;   // 只要根 Canvas
                if (c.GetComponent<UISkinApplier>() != null) continue;
                c.gameObject.AddComponent<UISkinApplier>();
                attached++;
            }
            Debug.Log($"[UISkinApplier] 挂载到 {attached} 个根 Canvas（共 {canvases.Length} 个）");
        }

        #endregion

        private void Awake()
        {
            Apply();
            _lastChildCount = transform.childCount;
            _firstFrameDone = false;
        }

        // 【重点·时序】MainMenuPanel / SettingsPanel 等组件在自己的 OnEnable 里
        //   会把按钮颜色、文字颜色重新设成旧值（StyleRootButtons 就是典型）。
        //   我们 Awake 早于它们的 OnEnable → 设置被覆盖 → "高亮没了、字又变深了"。
        //   所以在第一帧末尾再压一遍，确保皮肤最终生效。
        private bool _firstFrameDone;

        private void LateUpdate()
        {
            if (UISkin.LoadThemeRobust() == null) return;

            // ---- 第一次：第一帧末强制重压（压过各面板的 OnEnable）----
            if (!_firstFrameDone)
            {
                _firstFrameDone = true;
                Apply();
                return;
            }

            // ---- 之后：定期轻量校正 ----
            // 【重点·为何不只比子节点数】主页"个人中心"页里的按钮是运行时创建的，
            //   创建后 Canvas 子节点数没变 → 只比数量会永远漏掉它，
            //   表现为"那两个按钮文字一直是深色"（主人截图里看不清的那两个）。
            //   改为：每 0.5s 做一次"只看不改结构"的校正——仅修正不合规的文字颜色，
            //   不重建、不改布局，开销很小。
            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + 0.5f;

            CorrectDriftedTextColors();
        }

        /// <summary>
        /// 轻量校正：把"深色字压在深色背景上"或"按钮里的深色字"改回米白。
        /// 不动布局、不动 sprite，只改 TMP 颜色。
        /// </summary>
        private void CorrectDriftedTextColors()
        {
            var theme = UISkin.Theme;
            if (theme == null) return;

            int fixedCount = 0;
            foreach (var t in GetComponentsInChildren<TMPro.TMP_Text>(true))
            {
                if (t == null) continue;
                if (t.text != null && t.text.Contains("<color=")) continue;

                var c = t.color;
                if (c.a < 0.05f) continue;

                // 深色文字（亮度 < 0.35）几乎总是错的：我们的背景全是暖棕/深色
                float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                if (lum < 0.35f)
                {
                    t.color = new Color(theme.textMain.r, theme.textMain.g, theme.textMain.b, c.a);
                    fixedCount++;
                }
            }

            if (fixedCount > 0)
                Debug.Log($"[UISkinApplier] 漂移校正：深色文字改亮 {fixedCount} 个");
        }

        #region 应用

        public void Apply()
        {
            if (UISkin.LoadThemeRobust() == null) return;

            // 顺序：先换底，再换按钮（按钮要压在底上），最后统一文字色
            if (applyBackgrounds) ApplyBackgrounds();
            if (applyButtons) ApplyButtons();
            if (applyTextColors) ApplyTextColors();

            // 【重点·最后一步：重建当前焦点的高亮】
            //   ApplyButtons → AddFocusOutline 会把所有描边重置为 enabled=false，
            //   把刚才页面已经设好的焦点高亮一并清掉（实测 outline=False 但 scale=1.06）。
            //   所以扫完必须重新点亮当前 EventSystem 选中项。
            RestoreCurrentFocusVisual();
        }

        /// <summary>重新点亮 EventSystem 当前选中项的金色描边</summary>
        private void RestoreCurrentFocusVisual()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null) return;
            var go = es.currentSelectedGameObject;
            if (go == null) return;

            var g = go.GetComponent<UnityEngine.UI.Graphic>();
            if (g == null) g = go.GetComponentInChildren<UnityEngine.UI.Graphic>();
            if (g != null) UISkin.SetOutlineVisible(g, true);
        }

        /// <summary>
        /// 纯色底板 → 深胡桃木色；命名的大面板 → 再叠金框。
        /// 【重点·上一版的核心 bug】场景里 11 个全屏底图用的是 **Unity 内置 sprite**
        ///   （名字叫 "Background"/"UISprite"，来自 UISprite 图集），
        ///   上一版判定 `img.sprite != null → 跳过`，于是所有全屏底图都没被处理，
        ///   画面仍是原来的浅灰底 → "暗色亮色结合"、且看着像没换皮。
        ///   本版先识别"内置 UI sprite"，把它当作纯色底板处理（清 sprite + 染暖色），
        ///   只有真正的美术图（缩略图/头像/图标）才跳过。
        /// 【重点·亮度】主人反馈"暗得难以看清"。深胡桃木底过暗会让文字与框都发闷，
        ///   这里把底色提亮一档（bg → bgLifted），并在画面上叠一层暖金氛围色。
        /// </summary>
        private void ApplyBackgrounds()
        {
            var theme = UISkin.Theme;
            int recolored = 0, framed = 0, kept = 0;

            // 【重点·直接用主题色，不要自己再"提亮"】
            //   上一版写了 bg*2.2+0.03 算出 0.426 的土棕色，把主题定义的颜色完全冲掉了：
            //   主题里已经是提亮过的暖胡桃木 (0.180,0.140,0.105)，
            //   再乘 2.2 就变成发灰的土黄（主人反馈"还是灰蒙蒙/暗色亮色混着"）。
            //   现在直接用 theme.bg / theme.card，主题改一处全局生效。
            var liftedBg = theme.bg;

            var canvasRt = GetComponent<RectTransform>();
            float cw = canvasRt != null ? Mathf.Abs(canvasRt.rect.width) : 1920f;
            float ch = canvasRt != null ? Mathf.Abs(canvasRt.rect.height) : 1080f;

            foreach (var img in GetComponentsInChildren<Image>(true))
            {
                if (img == null) continue;
                if (IsSkipped(img.gameObject.name)) continue;

                // 【重点·必须跳过全屏特效层】
                //   CameraManager 会动态创建 "ParryFlashCanvas/WhiteFlash"：
                //   一块 alpha=0 的全屏白色 Image，用于受击闪白。
                //   上一版因为"纯白就当占位块染色"且**没检查 alpha**，
                //   把它染成 alpha 0.85 的暖棕色 → 全屏蒙了一层灰（主人看到的"灰蒙蒙"）。
                var c0 = img.color;
                if (c0.a < 0.5f) continue;                 // 透明/半透明层一律不碰
                if (img.GetComponent<Canvas>() != null) continue;
                if (IsEffectOverlay(img.gameObject.name)) continue;

                // 【重点·按钮底图不能被当"背景块"染色】
                //   实测：RootBtn0~6 的 color 被染成 RGBA(0.208,0.157,0.117)，
                //   金框 sprite 被这层颜色乘成深棕 → 画面上"金框变成黑框"。
                //   按钮的 Image 由 ApplyButtons 单独处理（保持白，让金框显色）。
                if (img.GetComponent<Button>() != null) continue;
                if (img.GetComponentInParent<Button>() != null) continue;

                // 【重点】大图预览是缩略图容器：运行时会被挂上真实缩略图，
                //   编辑器里它是纯白占位。这里保持白色，否则实机缩略图会被染色。
                if (Match(keepWhiteNames, img.gameObject.name)) { kept++; continue; }

                bool builtin = IsBuiltinUiSprite(img.sprite);
                if (img.sprite != null && !builtin)
                {
                    kept++;              // 真美术图 → 保留
                    continue;
                }
                if (img.type != Image.Type.Simple && img.type != Image.Type.Sliced) continue;

                var rect = img.rectTransform.rect;
                float w = Mathf.Abs(rect.width), h = Mathf.Abs(rect.height);
                bool fullScreen = w >= cw * 0.75f && h >= ch * 0.75f;

                // 【重点·纯白大图预览 ≠ 全屏底】
                //   bigPreview 这种"占位预览图"尺寸很大（超过画布 75%），
                //   上一版把它当全屏底染成深色 → 仍是突兀的浅/深块。
                //   判据：无 sprite + 接近纯白 → 一律按"占位块"处理，不管多大。
                float lumNow = img.color.r * 0.299f + img.color.g * 0.587f + img.color.b * 0.114f;
                bool pureWhiteNow = img.sprite == null &&
                                    img.color.r > 0.9f && img.color.g > 0.9f && img.color.b > 0.9f;
                if (pureWhiteNow) fullScreen = false;

                if (builtin)
                {
                    // 内置 sprite 只是"白色贴图"，等价于纯色底 → 清掉，改染暖色
                    img.sprite = null;
                    img.type = Image.Type.Simple;
                }

                var c = img.color;
                if (fullScreen)
                {
                    // 全屏底：提亮后的暖胡桃木（alpha 保留，遮罩类仍透明）
                    img.color = new Color(liftedBg.r, liftedBg.g, liftedBg.b, c.a);
                    recolored++;

                    // 【重点·全屏底关掉 raycastTarget】
                    //   全屏 Image 若参与命中测试，会吃掉整屏鼠标事件 →
                    //   表现为"鼠标点击按钮没反应"（主人反馈的点击无效）。
                    img.raycastTarget = false;
                }
                else
                {
                    float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;

                    // 【重点·纯白空图 = 占位块】
                    //   场景里有若干"空 Image + 纯白"的占位（缩略图/大图预览），
                    //   在深色 UI 里就是刺眼白板。
                    bool pureWhite = img.sprite == null && c.r > 0.9f && c.g > 0.9f && c.b > 0.9f;
                    if (pureWhite)
                    {
                        // 【注意】保留原 alpha：不要把"缩略图容器"改透明，也不要给不透明块加透明度
                        img.color = new Color(theme.cardAlt.r, theme.cardAlt.g, theme.cardAlt.b, c.a);
                        recolored++;
                    }
                    else if (lum < 0.62f)
                    {
                        // 深色块 → 映射到提亮后的暖色阶梯（保持层次，不铺平）
                        float k = Mathf.Clamp01(lum / 0.62f);
                        var col = Color.Lerp(liftedBg, theme.card * 1.35f, 0.4f + k * 0.75f);
                        img.color = new Color(col.r, col.g, col.b, c.a);
                        recolored++;
                    }
                    else if (lum > 0.70f && !IsBuiltinUiSprite(img.sprite))
                    {
                        // 浅色块也要暖化（KeyHintBar 之类的浅灰条在深色 UI 里同样突兀）
                        var col = Color.Lerp(theme.card, theme.parchment, 0.25f);
                        img.color = new Color(col.r, col.g, col.b, c.a);
                        recolored++;
                    }
                    else if (lum >= 0.62f && lum <= 0.70f && img.sprite == null)
                    {
                        // 【M13】剩余的中间灰（如 KeyHintBarRoot 的 0.78 浅灰条）
                        //   实测它既没被"深色"分支覆盖、也没被"浅色"分支覆盖，
                        //   于是停在 0.78 的冷灰上，与暖色界面明显割裂。
                        //   统一压到主题卡片色（保留 alpha）。
                        img.color = new Color(theme.card.r, theme.card.g, theme.card.b, c.a);
                        recolored++;
                    }
                }

                // 命名的大面板额外套金框
                if (Match(panelNames, img.gameObject.name))
                {
                    // 【重点·全屏底不加切片框】
                    //   实测 Frame_Box_18 边角 220px，铺满 1920x1080 时四角金刺
                    //   被拉到屏幕四角 → 看起来像"多出一层/两层UI叠着"（主人反馈的叠加）。
                    //   全屏底只保留纯色 + 四边细金线（由 AddScreenFrameLines 添加）。
                    if (fullScreen)
                    {
                        themes_FullScreenNoFrame(img, theme);
                    }
                    else
                    {
                        if (UISkin.ApplyFrame(img, UIThemeAsset.FrameKind.Card, true)) framed++;
                    }
                }
            }

            Debug.Log($"[UISkinApplier] 背景：暖化 {recolored} 个，套金框 {framed} 个，保留美术图 {kept} 个");
        }

        /// <summary>是否为 Unity 内置 UI sprite（本质是白色图，应视为纯色底）</summary>
        private static bool IsBuiltinUiSprite(Sprite s)
        {
            if (s == null) return false;
            string sn = s.name ?? "";
            if (sn == "Background" || sn == "UISprite" || sn == "UIMask" || sn == "InputFieldBackground")
                return true;

            var tex = s.texture;
            if (tex == null) return true;
            string tn = tex.name ?? "";
            return tn == "UISprite" || tn == "Background" || tn == "Builtin" || tn == "unity_builtin_extra";
        }

        /// <summary>
        /// 全屏底：清掉美术 sprite，只保留纯色 + 上下两条细金线（子物体，不影响原布局）。
        /// 【为什么不用九宫格框】任何带装饰角的框在全屏 1920x1080 下都会被拉到屏幕四角，
        ///   看起来像"多出一层边框"，与内部面板叠在一起就成了"两层UI重叠"。
        /// </summary>
        private void themes_FullScreenNoFrame(Image img, UIThemeAsset theme)
        {
            // 只保留纯色底，去掉任何切片图（避免角部装饰被拉伸）
            img.sprite = null;
            img.type = Image.Type.Simple;

            // 【重点·全屏底必须关掉 raycastTarget】
            //   实测：TitlePanel 是 1920x1080 全屏 Image 且 raycastTarget=True，
            //   它会吃掉整个屏幕的鼠标事件 → "鼠标点击没有效果"（主人反馈）。
            //   背景只是背景，不该参与命中测试。
            img.raycastTarget = false;

            var rt = img.rectTransform;
            AddEdgeLine(rt, "UI_SkinEdge_T", new Vector2(0f, 1f), new Vector2(1f, 1f), theme.accent);
            AddEdgeLine(rt, "UI_SkinEdge_B", new Vector2(0f, 0f), new Vector2(1f, 0f), theme.accent);
        }

        /// <summary>在某 RectTransform 的顶/底边加一条 3px 金线（幂等）</summary>
        private static void AddEdgeLine(RectTransform parent, string name, Vector2 anchorMin,
            Vector2 anchorMax, Color color)
        {
            if (parent.Find(name) != null) return;

            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = new Vector2(0.5f, 0.5f);

            // 顶边向下一段，底边向上翻 → 都落在屏幕内侧
            if (anchorMin.y > 0.5f)
            {
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(0f, 3f);
            }
            else
            {
                rt.anchoredPosition = new Vector2(0f, 2f);
                rt.sizeDelta = new Vector2(0f, 3f);
            }

            var im = go.GetComponent<Image>();
            im.color = new Color(color.r, color.g, color.b, 0.7f);
            im.raycastTarget = false;
        }

        /// <summary>按钮底图换暖金框 + 三态色 + 描边</summary>
        private void ApplyButtons()
        {
            var buttons = GetComponentsInChildren<Button>(true);
            int changed = 0, skipped = 0;

            for (int i = 0; i < buttons.Length; i++)
            {
                var b = buttons[i];
                if (b == null) continue;
                if (IsSkipped(b.gameObject.name)) continue;

                var img = b.targetGraphic as Image;
                if (img == null) img = b.GetComponent<Image>();
                if (img == null) continue;

                // 已有美术 sprite 且不是切片 → 保留（那是角色头像/图标类按钮）
                if (img.sprite != null && img.type != Image.Type.Sliced &&
                    !img.sprite.name.StartsWith("SPR_FantasyWarrior_Frame_Box"))
                {
                    skipped++;
                    UISkin.ApplyButtonColors(b);   // 只统一高亮色
                    UISkin.ForceButtonTextBright(b);
                    continue;
                }

                // 【重点·判据用"宽度"而不是"短边"】
                //   主菜单按钮是 420x56：短边只有 56 → 被误判成"小按钮"用了 Small 细线框，
                //   于是画面上一排细线，看起来"没换素材"。
                //   真正的"小按钮"是宽的窄的都小（如 +/- 按钮 70x48），
                //   所以用**宽度**做判据：宽度 < 110 才算小。
                var rect = img.rectTransform.rect;
                bool tiny = Mathf.Abs(rect.width) < 110f;
                var kind = tiny ? UIThemeAsset.FrameKind.Small : UIThemeAsset.FrameKind.Button;

                if (!UISkin.ApplyFrame(img, kind, true))
                {
                    skipped++;
                    continue;
                }
                changed++;

                // 【重点】换完框必须把底色归白：
                //   ColorTint 是把 colors 乘到 targetGraphic.color 上，
                //   底色若残留深棕（被 ApplyBackgrounds 染过），金框会被乘成黑框。
                img.color = Color.white;

                UISkin.ApplyButtonColors(b);
                UISkin.ForceButtonTextBright(b);   // 按钮文字强制亮色（不吃背景亮度规则）
                UISkin.AddFocusOutline(b);
            }

            Debug.Log($"[UISkinApplier] 按钮：共 {buttons.Length}，换皮 {changed}，保留 {skipped}");
        }

        /// <summary>
        /// 文字对比度自动修正。
        /// 【重点·上一版的核心 bug】上一版只把"偏蓝的冷白"改成米白，
        ///   但场景里大量标签文字原本是**深色**（为原来浅灰底设计的）。
        ///   背景换成深胡桃木后，深字压深底 → 完全看不清。
        ///   本版按"文字所在背景的明暗"决定文字该亮还是该暗：
        ///     背景暗 → 文字必须亮（textMain）；背景亮 → 文字必须暗（textOnGold）。
        /// </summary>
        private void ApplyTextColors()
        {
            var theme = UISkin.Theme;
            int n = 0;

            foreach (var t in GetComponentsInChildren<TMPro.TMP_Text>(true))
            {
                if (t == null) continue;
                var c = t.color;
                if (c.a <= 0.05f) continue;

                // 【重点·按钮文字一律跳过】
                //   上一版最大的 bug：ResolveBackgroundLum 从父节点向上找不透明 Image，
                //   而文字是按钮的子物体 → 它把「按钮自己的金框」当成亮背景，
                //   于是把按钮文字改成深色 → 深底深字，几乎看不见（主人截图就是这个）。
                //   按钮文字改由 ForceButtonTextBright 统一处理（永远亮色）。
                if (t.GetComponentInParent<Button>() != null)
                {
                    // 【补充·M13】运行时创建的按钮（个人中心的"对战记录/返回主菜单"）
                    //   不经过 ApplyButtons，这里兜底把它们的文字也归为亮色。
                    if (!(t.text != null && t.text.Contains("<color=")) &&
                        t.color.r < 0.45f && t.color.g < 0.45f && t.color.b < 0.45f)
                    {
                        var tm = UISkin.Theme;
                        t.color = new Color(tm.textMain.r, tm.textMain.g, tm.textMain.b, t.color.a);
                        n++;
                    }
                    continue;
                }

                float bgLum = ResolveBackgroundLum(t.transform);
                float textLum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;

                if (bgLum < 0.5f)
                {
                    // 暗底 → 文字要亮
                    if (textLum < 0.55f)
                    {
                        t.color = new Color(theme.textMain.r, theme.textMain.g, theme.textMain.b, c.a);
                        n++;
                    }
                    else if (c.b > c.r + 0.04f)
                    {
                        // 亮但偏蓝 → 换成暖米白
                        t.color = new Color(theme.textMain.r, theme.textMain.g, theme.textMain.b, c.a);
                        n++;
                    }
                }
                else
                {
                    // 亮底 → 文字要暗
                    if (textLum > 0.5f)
                    {
                        t.color = new Color(theme.textOnGold.r, theme.textOnGold.g, theme.textOnGold.b, c.a);
                        n++;
                    }
                }
            }

            if (n > 0) Debug.Log($"[UISkinApplier] 文字：对比度修正 {n} 个");
        }

        /// <summary>
        /// 向上找最近一个"不透明的 Image"，用它的亮度当作文字所在背景的亮度。
        /// 找不到则按全屏底（暗）处理。
        /// </summary>
        private static float ResolveBackgroundLum(Transform from)
        {
            Transform t = from.parent;
            while (t != null)
            {
                var img = t.GetComponent<Image>();
                if (img != null && img.color.a >= 0.5f)
                {
                    var c = img.color;
                    return c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                }
                t = t.parent;
            }
            return 0.1f;   // 默认按暗底
        }

        #endregion

        #region 工具

        private bool Match(string[] list, string name)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Length; i++)
                if (list[i] == name) return true;
            return false;
        }

        private bool IsSkipped(string name)
        {
            if (skipNames == null || string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < skipNames.Length; i++)
                if (name.Contains(skipNames[i])) return true;
            return false;
        }

        // ---- 调试用（MCP 验证期临时暴露，不影响运行逻辑）----
        public bool DebugIsSkipped(string n) => IsSkipped(n);
        public bool DebugIsEffectOverlay(string n) => IsEffectOverlay(n);
        public bool DebugIsBuiltin(Sprite s) => IsBuiltinUiSprite(s);

        /// <summary>
        /// 全屏特效/闪白覆盖层：绝对不能被当成"背景块"染色。
        /// 【重点】CameraManager 的 ParryFlashCanvas / WhiteFlash 就在这里，
        ///   它是 alpha=0 的全屏白 Image，被染色就会变成一层挡住整个画面的罩子。
        /// </summary>
        private static bool IsEffectOverlay(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.Contains("Flash") || name.Contains("Vignette") ||
                   name.Contains("Overlay") || name.Contains("Fade") ||
                   name.Contains("Damage") || name.Contains("HitFx");
        }

        #endregion
    }
}
