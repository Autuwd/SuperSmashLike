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
        public string[] keepWhiteNames = { "BigPreview", "bigPreview" };   // 场景里的节点叫 bigPreview（小写 b），两边都登记

        /// <summary>
        /// 【M16·职责划分】是否由本应用器接管按钮外观。
        /// 【为什么需要】赛事类面板（CompetitionPanelBase）在运行时自建 Canvas，
        ///   它们的按钮**自己**画九宫格框与焦点高亮（黄色 = 当前选项）。
        ///   而本应用器的按钮通道会把 img.color 统一归白、并把按钮文字强制提亮 ——
        ///   于是每 0.5s 的增量重扫一跑，玩家刚看到的高亮配色就被抹平，
        ///   表现为"左右移动之后界面样式变了"。
        ///   这类面板把本开关设为 false，按钮的框/高亮/文字职责完全留给面板自己。
        /// </summary>
        [Header("接管范围")]
        public bool manageButtons = true;

        [Header("详细日志（打勾后会每次 Apply 都刷 Console，仅排查时开）")]
        public bool verboseLog = false;

        /// <summary>
        /// 【M16·烘焙】本次 Apply 实际改了多少东西。
        /// 这是"皮肤是否已经写进资产"的量化指标：
        ///   · 如果界面数据已烘焙好 → 三个计数全为 0（Apply 只是空跑一遍）
        ///   · 如果还在靠运行时修正 → 计数会一直 > 0
        /// 烘焙向导（UISkinBakeWizard）就是拿这三个数当验收门槛的。
        /// </summary>
        [System.NonSerialized] public int lastBgChanges;
        [System.NonSerialized] public int lastButtonChanges;
        [System.NonSerialized] public int lastTextChanges;
        [System.NonSerialized] public int lastDriftFixes;

        /// <summary>批处理/向导里临时打开日志（不影响场景里的序列化值）。</summary>
        public static bool ForceVerbose = false;

        /// <summary>
        /// 【M16·幂等性】颜色是否真的变了（阈值 0.002，和 ImgSnap 一致）。
        /// 文字计数用它：只有"真的从深字变成亮字"才算一次修正，
        /// 已经是对的颜色再写一遍不算 —— 否则第 2 次 Apply 永远报非 0。
        /// </summary>
        private static bool ColorDiffers(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) > 0.002f
                || Mathf.Abs(a.g - b.g) > 0.002f
                || Mathf.Abs(a.b - b.b) > 0.002f
                || Mathf.Abs(a.a - b.a) > 0.002f;
        }

        private bool Verbose => verboseLog || ForceVerbose;

        private int _lastChildCount = -1;
        private float _nextScan;

        /// <summary>
        /// 【M16·幂等性】一次赋值的"前后对比"快照。
        /// 【为什么需要】旧版的计数是"我执行了几次赋值"，不是"我改了几个值"：
        ///   实测 Diagnose 里第 2 次 Apply 依旧报 bg=37 / button=67 —— 明明界面已经对了，
        ///   代码还在把同样的值重新写一遍。后果有两层：
        ///     ① "还剩多少运行时修正"这个指标永远归不了零，没法判断烘焙是否完成；
        ///     ② 每次 Apply 都触发 UI rebuild（改了 sprite/color 就会置脏），纯属白烧性能。
        ///   所以每个赋值点先用快照比一下：真变了才计数（也才让 Canvas 置脏）。
        /// </summary>
        private struct ImgSnap
        {            public Sprite sprite;
            public Image.Type type;
            public Color color;
            public bool raycast;

            public static ImgSnap Of(Image i) => new ImgSnap
            {
                sprite = i != null ? i.sprite : null,
                type = i != null ? i.type : Image.Type.Simple,
                color = i != null ? i.color : Color.clear,
                raycast = i != null && i.raycastTarget,
            };

            public bool Differs(Image i)
            {
                if (i == null) return false;
                if (sprite != i.sprite || type != i.type || raycast != i.raycastTarget) return true;
                return Mathf.Abs(color.r - i.color.r) > 0.002f
                    || Mathf.Abs(color.g - i.color.g) > 0.002f
                    || Mathf.Abs(color.b - i.color.b) > 0.002f
                    || Mathf.Abs(color.a - i.color.a) > 0.002f;
            }
        }

        /// <summary>
        /// 【M16·幂等性】按钮的"前后对比"快照。
        /// 除了底图，还要看 Button 自己的三件套：transition / spriteState / colors。
        /// 只比 Image 不够：SpriteSwap 换的是 spriteState（四张图挂在 Button 上，不在 Image 上），
        /// 漏了它就会出现"底图没变 → 判成无变化 → 但三态其实每帧都在被重写"的假零。
        /// </summary>
        private struct BtnSnap
        {
            public ImgSnap img;
            public Selectable.Transition transition;
            public SpriteState spriteState;
            public ColorBlock colors;

            public static BtnSnap Of(Button b, Image i) => new BtnSnap
            {
                img = ImgSnap.Of(i),
                transition = b != null ? b.transition : Selectable.Transition.ColorTint,
                spriteState = b != null ? b.spriteState : default,
                colors = b != null ? b.colors : default,
            };

            public bool Differs(Button b, Image i)
            {
                if (b == null) return false;
                return img.Differs(i)
                    || transition != b.transition
                    || !(spriteState.Equals(b.spriteState))
                    || !(colors.Equals(b.colors));
            }
        }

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
            // 静态方法里没有实例字段可读，只认全局开关
            if (ForceVerbose) Debug.Log($"[UISkinApplier] 挂载到 {attached} 个根 Canvas（共 {canvases.Length} 个）");
        }

        #endregion

        private void Awake()
        {
            Apply();
            _lastChildCount = CountTransforms(transform);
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

            // 【M16·防闪烁·核心】整段重扫只在「确实有必要」时才跑。
            //   旧逻辑有两处会无条件 Apply：
            //     ① `_firstFrameDone` 首帧末强制重压；
            //     ② 每 0.5s 发现节点数变化就整份 Apply。
            //   而 Apply 会重写背景/按钮/文字 —— 哪怕值本来就对。对"打开瞬间"来说，
            //   这就等于屏幕上先呈现一次旧样式、再被覆盖成新样式，肉眼即闪烁。
            //   现在：首帧那次改为「只在检测到真的有人被改坏时才 Apply」（见 NeedsRescan），
            //   平时则靠面板自己在 OnEnable 里主动 RequestSettleLayered 定妆。
            if (!_firstFrameDone)
            {
                _firstFrameDone = true;
                if (NeedsRescan()) Apply();
                return;
            }

            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + 0.5f;

            // 运行时会新建节点（选人卡片、招式表条目等）：只有结构变了才值得整份重扫。
            int nowCount = CountTransforms(transform);
            if (nowCount != _lastChildCount)
            {
                _lastChildCount = nowCount;
                Apply();
                return;
            }

            CorrectDriftedTextColors();
        }

        /// <summary>
        /// 有没有"明显还没被皮肤处理过"的图形。
        /// 判据刻意保守：只认两类一眼可见的未处理状态 ——
        ///   ① 纯白无贴图的占位块（旧白板）；② 深蓝黑这类明显不属于暖色主题的底色。
        /// 一处都没有就跳过 Apply，避免把已经正确的界面又"重写一遍"而产生闪动。
        /// </summary>
        private bool NeedsRescan()
        {
            foreach (var img in GetComponentsInChildren<Image>(true))
            {
                if (img == null || !img.gameObject.activeInHierarchy) continue;
                if (IsSkipped(img.gameObject.name)) continue;

                var c = img.color;
                if (c.a < 0.5f) continue;

                // ① 纯白占位块（无贴图）
                if (img.sprite == null && c.r > 0.9f && c.g > 0.9f && c.b > 0.9f) return true;

                // ② 冷色底（蓝明显高于红 → 不是暖色主题该有的颜色）
                float l = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                if (c.b > c.r + 0.08f && l < 0.35f) return true;
            }
            return false;
        }
        /// <summary>统计节点总数（含 inactive）：用来判断"运行时是否新建了界面节点"。</summary>
        private static int CountTransforms(Transform root)
        {
            if (root == null) return 0;
            int n = 1;
            for (int i = 0; i < root.childCount; i++) n += CountTransforms(root.GetChild(i));
            return n;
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
                    // 【M16·防闪烁·关键】按钮（含页签）里的文字**不在这里改**。
                    //   原因：页签激活态的底色是浅色（TabActiveBg 0.87 亮灰），文字本该是深色；
                    //   而 TrySpriteLum 把按钮底图一律判成"暗底"，兜底逻辑就会把这个深字
                    //   反复翻成米白 → 每 0.5s 在"深/浅"之间来回跳一次，肉眼就是抽动/闪烁。
                    //   按钮文字的颜色职责已经完全归 ApplyButtons → ForceButtonTextBright，
                    //   这里再插手只会打架。
                    if (t.GetComponentInParent<UnityEngine.UI.Button>(true) != null) continue;

                    // 【M16·必须看背景再决定】
                    //   这条校正的本意是"深字压深底看不见"，但它是按 0.5s 定时跑的，
                    //   而 ApplyTextColors 会把**羊皮纸/浅底**上的文字正确设成深色（textOnGold）。
                    //   若不看背景就一律提亮，浅底上的深字会在 0.5s 后被强行翻白 →
                    //   "烘焙好的浅底深字"存活不过半秒（烘焙完的资产等于白烘）。
                    //   所以只在背景确实是暗的（bgLum < 0.5）时才提亮。
                    if (ResolveBackgroundLum(t.transform) >= 0.5f) continue;

                    t.color = new Color(theme.textMain.r, theme.textMain.g, theme.textMain.b, c.a);
                    fixedCount++;
                }
            }

            if (fixedCount > 0)
            {
                lastDriftFixes = fixedCount;
                if (Verbose) Debug.Log($"[UISkinApplier] 漂移校正：深色文字改亮 {fixedCount} 个");
            }
        }

        #region 调色板（幂等收敛用）

        /// <summary>
        /// 背景暖化用的**有限离散调色板**：
        ///   索引 0..4 = 深色块的 5 档暖色阶梯（由 theme.bg → theme.card*1.35 插值取 5 个点）
        ///   索引 5   = 浅色块（旧"浅底深字"卡片）的目标色 Lerp(card, parchment, 0.25)
        /// 【为什么必须是有限集合】连续映射没有不动点（提高一点、下次再被当深色继续提），
        ///   只有"吸附到有限集合 + 命中即跳过"才能让第二次 Apply 计数归零。
        /// </summary>
        private static Color[] BackgroundPalette(UIThemeAsset theme, Color liftedBg)
        {
            var top = theme.card * 1.35f;
            var arr = new Color[8];
            for (int i = 0; i < 5; i++)
                arr[i] = Color.Lerp(liftedBg, top, 0.4f + (i / 4f) * 0.75f);
            arr[5] = Color.Lerp(theme.card, theme.parchment, 0.25f);
            // 【重要】另外两条分支的目标色也必须进盘：
            //   pureWhite 分支写 theme.cardAlt、中间灰分支写 theme.card。
            //   漏掉它们的话，第二次 Apply 会把这些色当成"还没暖化的深块"又往阶梯上吸附一次
            //   （实测 Thumb_1..3 / PreviewPanel_3 就是这样每轮都变一点）。
            arr[6] = theme.card;
            arr[7] = theme.cardAlt;
            return arr;
        }

        /// <summary>颜色是否已经在这块调色板上（只比 RGB，不看 alpha）。</summary>
        private static bool IsInPalette(Color c, Color[] palette)
        {
            for (int i = 0; i < palette.Length; i++)
            {
                if (Mathf.Abs(c.r - palette[i].r) <= 0.012f &&
                    Mathf.Abs(c.g - palette[i].g) <= 0.012f &&
                    Mathf.Abs(c.b - palette[i].b) <= 0.012f) return true;
            }
            return false;
        }

        /// <summary>把插值参数 t 吸附到 5 档暖色里最接近的一档（离散化 = 幂等的前提）。</summary>
        private static Color SnapWarmRamp(Color[] palette, float t)
        {
            int step = Mathf.Clamp(Mathf.RoundToInt((t - 0.4f) / 0.75f * 4f), 0, 4);
            return palette[step];
        }

        #endregion

        #region 应用
        /// <summary>
        /// 【M16·防闪烁】让"某个界面根"上挂的应用器**立刻**做一次完整定妆。
        /// 典型用法：面板在 OnEnable 里改完自己的显示数据后调用一次，
        /// 这样"数据就位"和"配色就位"发生在同一帧，不会再出现"先旧样式、后新样式"的一闪。
        /// 找不到应用器时静默返回（让常规 0.5s 重扫兜底）。
        /// </summary>
        public static void RequestSettleLayered(Transform anyChildOfCanvas)
        {
            if (anyChildOfCanvas == null) return;

            var canvas = anyChildOfCanvas.GetComponentInParent<Canvas>();
            if (canvas == null) return;

            var applier = canvas.GetComponent<UISkinApplier>();
            if (applier == null) applier = canvas.GetComponentInParent<UISkinApplier>();
            if (applier == null) return;

            applier.Apply();
        }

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

            // 【M16·防闪烁·关键】Apply 会因为 AddEdgeLine 新建子物体而改变节点总数，
            //   而 LateUpdate 用"节点数变了就整份重扫"判断要不要重扫 —— 于是形成自我触发循环：
            //   Apply → 加 2 个金线 → 节点数变 → 下次扫描又 Apply … 每 0.5s 重写一遍颜色/贴图，
            //   画面上就是持续的轻微跳动。收尾时把基准对齐到当前值，切断这个循环。
            _lastChildCount = CountTransforms(transform);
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
            // 【M16·必做兜底】预制体里的 Canvas 根 RectTransform 常常是 0x0（尺寸运行时才由 Canvas 组件算）。
            //   此时 "图片 >= 画布 75%" 判据退化成 ">= 0" → 任何小图（实测 FrameMeter 的 3x72 光标）
            //   都被当成整屏底，套上 UI_Bg_Title 整屏美术（烘焙 UI_HUD.prefab 时就是这么坏掉的）。
            //   尺寸不可信时按设计分辨率处理。
            if (cw < 100f) cw = 1920f;
            if (ch < 100f) ch = 1080f;

            foreach (var img in GetComponentsInChildren<Image>(true))
            {
                if (img == null) continue;

                // 【M16·底部按键提示条要"有设计"——必须放在 IsSkipped 之前】
                //   skipNames 里有 "Bar"（本来是为了跳过血条/护盾条），而这条叫 KeyHintBarRoot，
                //   名字含 Bar → 会在 IsSkipped 处被提前 continue 掉，下面的分支永远走不到。
                //   实测证据：运行时截图底部仍是一条浅灰横条 sprite=null col=(0.78,0.78,0.78,0.98)。
                //   所以这里先于 skip 处理它：套 barTrack（9 宫格 6px 细边），深木底色。
                //   文字不用管：ApplyTextColors 看到暗底会把黑字自动提亮成米白。
                if (img.gameObject.name.IndexOf("KeyHint", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var thKey = UISkin.Theme;
                    if (thKey != null && thKey.barTrack != null)
                    {
                        var snapKey = ImgSnap.Of(img);
                        img.sprite = thKey.barTrack;
                        img.type = Image.Type.Sliced;
                        img.color = new Color(1f, 1f, 1f, img.color.a);
                        UISkin.ApplyBorderMultiplier(img, thKey, UIThemeAsset.FrameKind.BarTrack);
                        if (snapKey.Differs(img)) framed++;
                        continue;
                    }
                }

                if (IsSkipped(img.gameObject.name)) continue;

                // 【M16·滚动视口/遮罩件不参与换肤】
                //   实测 MoveListUI 里 Viewport 是 1903x904，会被"大图"判据误当成全屏底：
                //   旧版会把它染成底色并**清掉它的 UIMask sprite**，属于改坏了遮罩件。
                if (img.GetComponent<Mask>() != null) continue;
                if (img.GetComponent<RectMask2D>() != null) continue;
                if (img.GetComponent<ScrollRect>() != null) continue;
                if (img.transform.parent != null && img.transform.parent.GetComponent<ScrollRect>() != null) continue;

                // 【重点·必须跳过全屏特效层】
                //   CameraManager 会动态创建 "ParryFlashCanvas/WhiteFlash"：
                //   一块 alpha=0 的全屏白色 Image，用于受击闪白。
                //   上一版因为"纯白就当占位块染色"且**没检查 alpha**，
                //   把它染成 alpha 0.85 的暖棕色 → 全屏蒙了一层灰（主人看到的"灰蒙蒙"）。
                var c0 = img.color;
                // 【M16·半透明"设计面板"不该被 alpha 守卫放过】
                //   旧规则 c0.a < 0.5f 一律跳过，本意是保护特效层（闪白/暗角/淡入）。
                //   但选人页的 PreviewPanel_1..4 是 alpha=0.39 的高饱和色块
                //   （红 1,0.24,0.24 / 蓝 0.22,0.20,0.87 / 黄 0.85,0.72,0.20 / 绿 0.16,0.86,0.19），
                //   它们被跳过 → 深木界面上挂着四块霓虹色，与主题严重冲突。
                //   现在：特效层照旧跳过；名字像"设计面板"的半透明层放行，交给下面的暖化阶梯。
                if (c0.a < 0.5f && !IsTranslucentDesignPanel(img)) continue;
                if (c0.a < 0.02f) continue;                // 完全透明一律不碰
                if (img.GetComponent<Canvas>() != null) continue;
                if (IsEffectOverlay(img.gameObject.name)) continue;

                // 【重点·装饰金线不能被暖化】
                //   themes_FullScreenNoFrame 会在全屏底上挂 UI_SkinEdge_T/B（上下两条 3px 金线）。
                //   它们是**装饰**，颜色必须是 theme.accent；但它们在父底图之后被枚举到，
                //   于是第 2 次 Apply 会把金线当"高饱和浅色块"染成暖棕 → 玩家看到的金边在 0.5s 后消失。
                //   （AddEdgeLine 只在创建时设色、之后不清洗，所以必须在这里跳过。）
                if (img.gameObject.name.StartsWith("UI_SkinEdge")) continue;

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
                // 从这里往下都是"要改这个 Image"，先拍快照，末尾按"真变了没"计数
                var snap = ImgSnap.Of(img);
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

                // 【M16·幂等性·收敛】已经落在调色板上的颜色 → 不再重写。
                //   背景暖化原本是"连续映射"（按 lum 插值），而连续映射**没有不动点**：
                //   第 1 次把 lum 0.10 提到 0.45，第 2 次又把 0.45 当"深色"再提一次 → 每跑一轮都变，
                //   实测 Diagnose 第 2 次仍报 bg=36（颜色一轮比一轮亮，等于永远烘焙不完）。
                //   现在改成**有限离散调色板**：先吸附到某一档，再判断"是否已在盘上"。
                //   同一个颜色跑第二遍必然命中并跳过 → 计数才能真正归零。
                var palette = BackgroundPalette(theme, liftedBg);
                if (!fullScreen && IsInPalette(c, palette))
                {
                    kept++;
                    continue;
                }

                if (fullScreen)
                {
                    // 【M16·去滤镜】全屏底不再染成"一块不透明灰棕纯色"，
                    //   改为按面板换用设计好的美术底（标题页=整屏远景美术，其它=半透明暗角层）。
                    //   没有美术资源时 ApplyBackdrop 内部会退回旧的纯色行为。
                    // 【重点·游戏内叠层要透】暂停/结算/训练菜单这些是**叠在战斗画面上的**，
                    //   旧版把它们填成不透明底色 = 玩家看不到自己的角色（就是主人说的"一层滤镜"）。
                    //   这里按"叠层"给出一个统一的不透明度上限，让战斗画面透出来但不干扰读字。
                    float useAlpha = c.a;
                    if (IsGameplayOverlay(img.transform)) useAlpha = Mathf.Min(c.a, GameplayOverlayAlpha);

                    UISkin.ApplyBackdrop(img, IsTitleSurface(img.transform), useAlpha);
                    if (snap.Differs(img)) recolored++;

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
                        if (snap.Differs(img)) recolored++;
                    }
                    else if (lum < 0.62f)
                    {
                        // 深色块 → 吸附到离散暖色阶梯（保持层次，且保证幂等）
                        float k = Mathf.Clamp01(lum / 0.62f);
                        var col = SnapWarmRamp(palette, 0.4f + k * 0.75f);
                        img.color = new Color(col.r, col.g, col.b, c.a);
                        if (snap.Differs(img)) recolored++;
                    }
                    else if (lum > 0.70f && !IsBuiltinUiSprite(img.sprite))
                    {
                        // 【M16】浅色块 = 旧设计的"浅底 + 深字"卡片（设置页大卡、浅灰条）。
                        // 【重点·别把"选中状态色"当成浅底】规则页的选中行 frameSelected 是
                        //   金黄半透明 (1,0.85,0.2,0.55)，亮度也 >0.70 → 会被这条规则吃掉，
                        //   变成一块米白羊皮纸盖在选中行上（实测截图：整行惨白、字看不清）。
                        //   判据：**高饱和度的半透明色**是状态色，保持纯色不贴图；
                        //   只有"低饱和、偏灰白"的浅块才套羊皮纸。
                        float maxC = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                        float minC = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                        bool saturatedStateColor = (maxC - minC) > 0.25f;

                        if (theme.parchmentSprite != null && !saturatedStateColor &&
                            Mathf.Abs(rect.width) >= 120f && Mathf.Abs(rect.height) >= 40f)
                        {
                            img.sprite = theme.parchmentSprite;
                            img.type = Image.Type.Sliced;
                            img.color = Color.white;
                            UISkin.ApplyBorderMultiplier(img, theme, UIThemeAsset.FrameKind.Parchment);
                            if (snap.Differs(img)) framed++;
                        }
                        else
                        {
                            var col = Color.Lerp(theme.card, theme.parchment, 0.25f);
                            img.color = new Color(col.r, col.g, col.b, c.a);
                            if (snap.Differs(img)) recolored++;
                        }
                    }
                    else if (lum >= 0.62f && lum <= 0.70f && img.sprite == null)
                    {
                        // 【M13】剩余的中间灰（如 KeyHintBarRoot 的 0.78 浅灰条）
                        //   实测它既没被"深色"分支覆盖、也没被"浅色"分支覆盖，
                        //   于是停在 0.78 的冷灰上，与暖色界面明显割裂。
                        //   统一压到主题卡片色（保留 alpha）。
                        img.color = new Color(theme.card.r, theme.card.g, theme.card.b, c.a);
                        if (snap.Differs(img)) recolored++;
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
                        if (UISkin.ApplyFrame(img, UIThemeAsset.FrameKind.Card, true) && snap.Differs(img)) framed++;
                    }
                }
            }

            lastBgChanges = recolored + framed;
            if (Verbose)
                Debug.Log($"[UISkinApplier] 背景：暖化 {recolored} 个，套金框 {framed} 个，保留美术图 {kept} 个");
        }

        /// <summary>是否为 Unity 内置 UI sprite（本质是白色图，应视为纯色底）</summary>
        /// <summary>
        /// 【M16 新增】游戏内叠层的统一不透明度上限。
        /// 0.65 = 战斗画面能透出来、但白字仍清楚；调大更不透明，调小更透。
        /// </summary>
        const float GameplayOverlayAlpha = 0.65f;

        /// <summary>叠在战斗画面之上的界面（暂停/结算/训练菜单/移动表）——它们的底要半透明。</summary>
        static readonly string[] overlayPanelNames =
        {
            "pause", "settings", "results", "training", "movelist", "hud", "keyhint"
        };

        /// <summary>
        /// 【M16 新增】判断这个 Image 是否属于"叠在战斗画面上"的界面。
        /// 判据与 IsTitleSurface 相同：沿父链找到 Canvas 的直属子物体（界面根），看名字。
        /// </summary>
        private static bool IsGameplayOverlay(Transform t)
        {
            var canvas = t != null ? t.GetComponentInParent<Canvas>() : null;
            if (canvas == null) return false;
            var cur = t;
            while (cur != null && cur.parent != canvas.transform)
                cur = cur.parent;
            if (cur == null) return false;
            string n = (cur.name ?? "").ToLowerInvariant();
            for (int i = 0; i < overlayPanelNames.Length; i++)
                if (n.Contains(overlayPanelNames[i])) return true;
            return false;
        }

        /// <summary>
        /// 【M16 新增】判断这个 Image 属于哪个"界面面"——用来决定全屏底用哪张美术。
        /// 判据：沿父链往上走，找到 Canvas 的**直属子物体**（即一个界面根，
        /// 如 TitlePanel / PausePanel / StageSelectPanel），看它名字里是否含 "title"。
        /// 找不到 Canvas 时返回 false（按普通游戏内面板处理）。
        /// 【注意】不能只看自己名字：全屏底的节点名多是 "Background"/"Bg"，
        ///   而"是不是标题页"这个语义挂在界面根上。
        /// </summary>
        private static bool IsTitleSurface(Transform t)
        {
            var canvas = t != null ? t.GetComponentInParent<Canvas>() : null;
            if (canvas == null) return false;
            var cur = t;
            while (cur != null && cur.parent != canvas.transform)
                cur = cur.parent;
            if (cur == null) return false;
            string n = (cur.name ?? "").ToLowerInvariant();
            return n.Contains("title") || n.Contains("mainmenu") || n.Contains("main_menu");
        }

        /// <summary>
        /// 【M16 新增】半透明但属于"设计意图"的面板（不是特效层）。
        /// 判据：半透明 + 尺寸够大 + 名字像信息面板/卡片。
        /// 目前只有选人页的 PreviewPanel_1..4 命中（P1~P4 角色信息卡底板）。
        /// </summary>
        private static bool IsTranslucentDesignPanel(Image img)
        {
            if (img == null) return false;
            string n = (img.gameObject.name ?? "").ToLowerInvariant();
            if (n.Contains("flash") || n.Contains("vignette") || n.Contains("fade") ||
                n.Contains("dim") || n.Contains("overlay")) return false;

            var r = img.rectTransform.rect;
            bool bigEnough = Mathf.Abs(r.width) >= 120f && Mathf.Abs(r.height) >= 80f;
            if (!bigEnough) return false;

            return n.Contains("panel") || n.Contains("card") || n.Contains("preview") ||
                   n.Contains("info") || n.Contains("frame");
        }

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
            // 【M16·别把新美术底清掉】
            //   旧职责是"清掉切片图，只留纯色"（避免框角被拉伸）+ 上下加细金线。
            //   但 M16 起全屏底用的是**整屏拉伸的 Simple 美术图**（titleBackdrop/menuBackdrop），
            //   这里若无条件 sprite=null，就会把刚换上的背景美术又抹回一块纯色 —— 等于改了个寂寞。
            //   判据：sprite 正是主题的整屏底 → 保留 sprite，只做"关射线 + 加金线"。
            bool hasBackdropArt = img.sprite != null &&
                                  (img.sprite == theme.titleBackdrop || img.sprite == theme.menuBackdrop);
            if (!hasBackdropArt)
            {
                img.sprite = null;
                img.type = Image.Type.Simple;
            }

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
            // 【M16·职责划分】面板自管按钮样式时不走这条通道，
            //   否则增量重扫会把面板画的焦点高亮（黄色）与底色一起抹平。
            if (!manageButtons)
            {
                lastButtonChanges = 0;
                if (Verbose) Debug.Log("[UISkinApplier] 按钮通道已关闭（该 Canvas 的按钮由面板自管）");
                return;
            }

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
                // 【M16·按键资源设计】主题配了整套按钮三态美术 → 统一走 SpriteSwap，
                //   比旧的"单框 + ColorTint"多了悬停/按下/禁用三张图，玩家能看出反馈。
                //   放在"已有美术 sprite 且不是切片"判断**之后**：图标类按钮（真实美术）仍旧保留。
                if (UISkin.HasButtonSprites)
                {
                    var snapBtn = BtnSnap.Of(b, img);
                    if (UISkin.ApplyButtonSprites(b))
                    {
                        if (snapBtn.Differs(b, img)) changed++;
                        UISkin.ForceButtonTextBright(b);
                        UISkin.AddFocusOutline(b);
                        continue;
                    }
                    skipped++;
                    continue;
                }

                var rect = img.rectTransform.rect;
                bool tiny = Mathf.Abs(rect.width) < 110f;
                var kind = tiny ? UIThemeAsset.FrameKind.Small : UIThemeAsset.FrameKind.Button;

                var snapFrame = BtnSnap.Of(b, img);
                if (!UISkin.ApplyFrame(img, kind, true))
                {
                    skipped++;
                    continue;
                }

                // 【重点】换完框必须把底色归白：
                //   ColorTint 是把 colors 乘到 targetGraphic.color 上，
                //   底色若残留深棕（被 ApplyBackgrounds 染过），金框会被乘成黑框。
                img.color = Color.white;

                UISkin.ApplyButtonColors(b);
                UISkin.ForceButtonTextBright(b);   // 按钮文字强制亮色（不吃背景亮度规则）
                UISkin.AddFocusOutline(b);

                if (snapFrame.Differs(b, img)) changed++;
            }

            lastButtonChanges = changed;
            if (Verbose)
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
                        var before = t.color;
                        t.color = new Color(tm.textMain.r, tm.textMain.g, tm.textMain.b, before.a);
                        if (ColorDiffers(t.color, before)) n++;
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
                        if (ColorDiffers(t.color, c)) n++;
                    }
                    else if (c.b > c.r + 0.04f)
                    {
                        // 亮但偏蓝 → 换成暖米白
                        t.color = new Color(theme.textMain.r, theme.textMain.g, theme.textMain.b, c.a);
                        if (ColorDiffers(t.color, c)) n++;
                    }
                }
                else
                {
                    // 亮底 → 文字要暗
                    if (textLum > 0.5f)
                    {
                        t.color = new Color(theme.textOnGold.r, theme.textOnGold.g, theme.textOnGold.b, c.a);
                        if (ColorDiffers(t.color, c)) n++;
                    }
                }
            }

            lastTextChanges = n;
            if (n > 0 && Verbose) Debug.Log($"[UISkinApplier] 文字：对比度修正 {n} 个");
        }

        /// <summary>
        /// 向上找最近一个"不透明的 Image"，用它的亮度当作文字所在背景的亮度。
        /// 找不到则按全屏底（暗）处理。
        /// </summary>
        private static float ResolveBackgroundLum(Transform from)
        {
            var theme = UISkin.Theme;
            Transform t = from.parent;
            while (t != null)
            {
                var img = t.GetComponent<Image>();
                if (img != null && img.color.a >= 0.5f)
                {
                    // 【M16·美术资源不能按 tint 判亮暗（预览图实测的坑）】
                    //   Image.color 对美术底/九宫格框都被设成纯白 (1,1,1,1)：它是乘法 tint，
                    //   不是背景真正的颜色。按 tint 算亮度恒等于 1.0 = "亮背景" → 标题被判深色，
                    //   深字压深木底，M16 预览里"暂停""选择地图""P1 获胜"几乎看不见。
                    //   改为先认出它是主题里的哪张资源，用对应调色板颜色算亮度。
                    float spriteLum;
                    if (TrySpriteLum(img.sprite, theme, out spriteLum)) return spriteLum;

                    var c = img.color;
                    return c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                }
                t = t.parent;
            }
            return 0.1f;   // 默认按暗底
        }

        /// <summary>
        /// 把主题里的"设计资源"映射到它**看起来**的颜色亮度（而不是 tint）。
        /// 返回 false = 不是已知设计资源（按普通 Image.color 处理）。
        /// </summary>
        private static bool TrySpriteLum(Sprite s, UIThemeAsset theme, out float lum)
        {
            lum = 0f;
            if (s == null || theme == null) return false;

            Color c;
            if (s == theme.titleBackdrop || s == theme.menuBackdrop) c = theme.bg;        // 深木整屏底
            else if (s == theme.parchmentSprite) c = theme.parchment;                     // 浅色纸 → 深字
            else if (s == theme.cardFrame || s == theme.altFrame) c = theme.card;
            else if (s == theme.barFill) c = theme.accent;                                // 金色条 → 深字
            else if (s == theme.panelFrame || s == theme.smallFrame || s == theme.tabActiveFrame ||
                     s == theme.header || s == theme.banner || s == theme.buttonFrame ||
                     s == theme.buttonNormal || s == theme.buttonHover || s == theme.buttonPressed ||
                     s == theme.buttonDisabled || s == theme.barTrack) c = theme.bg;      // 深木框/凹槽
            else return false;

            lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
            return true;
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
