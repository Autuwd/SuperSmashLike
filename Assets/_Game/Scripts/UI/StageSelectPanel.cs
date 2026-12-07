using SuperSmashLike.Core;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// StageSelectPanel — 地图选择界面（M4-D2）
// 交互：←→/A D 切换舞台 ｜ J/Space/Enter 确认 ｜ K/Esc 返回
// 依赖：GameSettings（读可选舞台 / 写选中舞台）、GameManager（切状态）
// 架构位置：UI 层
// ============================================================
namespace SuperSmashLike.UI
{
    public class StageSelectPanel : MonoBehaviour
    {
        #region 1. Inspector 配置

        // 【2026-12-06】槽位数量不再固定为 3：Build() 会按地图数量从已有槽位克隆补足。
        //   场景里预置 3 组（ThumbFrame_1..3 / ThumbName_1..3），这里只是初始容量。
        [Header("Thumbnails (运行时按地图数量自动扩展)")]
        [SerializeField] private Image[] thumbnails = new Image[3];      // 缩略图
        [SerializeField] private Image[] thumbFrames = new Image[3];     // 高亮边框
        [SerializeField] private TextMeshProUGUI[] thumbNames = new TextMeshProUGUI[3];

        [Header("Preview")]
        [SerializeField] private Image bigPreview;                        // 大图预览
        [SerializeField] private TextMeshProUGUI nameText;                // 舞台名称
        [SerializeField] private TextMeshProUGUI infoText;                // 尺寸 / 出界边界
        [SerializeField] private TextMeshProUGUI hintText;                // 操作提示

        [Header("Colors")]
        [SerializeField] private Color frameIdle = new Color(1f, 1f, 1f, 0.25f);
        [SerializeField] private Color frameSelected = new Color(1f, 0.85f, 0.2f, 1f);

        #endregion

        #region 2. 运行时状态

        private readonly List<StageData> _stages = new List<StageData>();
        private int _index;

        // 【Q23】选图预览 BGM 的去重：同一张图不重复起播
        private string _lastPreviewStage;
        private const float GpRepeat = 0.18f;

        #endregion

        #region 3. 生命周期

        private void OnEnable()
        {
            Build();
            Refresh();

            // 【M16·防闪烁】面板"打开瞬间闪一下、之后不再闪"的根因：
            //   SetActive(true) 会先触发本组件的 OnEnable（上面两行在这里把缩略图/边框设成
            //   白块占位与旧配色），而把它们改成暖色的工作发生在 UISkinApplier 的
            //   「首帧末强制重压」或「0.5s 节点数变化重扫」里 —— 于是屏幕上会先出现一帧
            //   "旧样式"，紧接着被换成"新样式"，肉眼就是闪一下。
            //   这里在同一个 OnEnable 调用栈内主动请求一次皮肤定妆，让第一帧就是最终样式。
            UISkinApplier.RequestSettleLayered(transform);
        }

        private void Update()
        {
            if (GameManager.Instance == null) return;
            if (GameManager.Instance.StateChangedThisFrame) return;
            if (GameManager.Instance.CurrentGameState != GameState.StageSelect) return;
            if (_stages.Count == 0) return;

            // 【2026-12-06 滑动动画】每帧推进胶片位置插值。
            //   用 unscaledDeltaTime：暂停/慢动作时菜单也该正常滑动。
            TickCarousel(Time.unscaledDeltaTime);

            int prev = _index;

            // 【2026-12-06 胶片轮播】只需要左右：选中项永远在中间，
            //   按 ← 把列表往前滚一格、按 → 往后滚一格；到首尾自动循环。
            //   【为什么不要上下】轮播是单轴（横向胶片），上下不再有语义；
            //   保留上下会让玩家误以为还有第二行（上一版多行布局的残留认知）。
            Vector2 axis = MenuInput.ResolveAxis(
                false, false,
                MenuInput.LeftPressed(), MenuInput.RightPressed(), GpRepeat, "stage");

            if (axis.x < -0.5f)      _index = (_index - 1 + _stages.Count) % _stages.Count;
            else if (axis.x > 0.5f)  _index = (_index + 1) % _stages.Count;

            // 【滑动版】索引变化不再 Refresh 重排（那会瞬切内容），
            //   只刷新底部大图与文字；3 张缩略图的位置由 TickCarousel 连续插值自然滑过去。
            if (prev != _index) RefreshDetail();
            // 确认 / 返回：键盘 J·小键盘1·回车·空格 + 手柄 A；键盘 K·小键盘2·Esc + 手柄 B
            if (MenuInput.SubmitPressed() || MenuInput.Down(KeyCode.Space, Key.Space)) Confirm();
            else if (MenuInput.CancelPressed()) Back();
        }

        #endregion

        #region 4. 数据与刷新

        private void Build()
        {
            _stages.Clear();
            var gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            if (gs != null)
            {
                var list = gs.GetSelectableStages();
                if (list != null)
                    foreach (var s in list) if (s != null) _stages.Add(s);
            }

            // 【2026-12-06 修「地图只显示 3 张」】按数据量补足缩略图槽位
            // ------------------------------------------------------------
            // 【现象】数据层有 5 张地图（U38 已验证 GetSelectableStages 返回 5 张），
            //   但界面只显示 3 张，第 4、5 张完全看不见。
            // 【根因】本面板的槽位是**场景里手工预置的 3 组**（ThumbFrame_1..3 +
            //   ThumbName_1..3 + 对应 Image/边框），序列化数组长度固定为 3。
            //   Refresh() 只遍历 `thumbnails.Length`（=3）→ 第 4、5 张永远没有槽位可画。
            //   增加地图数据时没人会同步去场景里补槽位，所以这个坑会反复出现。
            // 【修法】不依赖场景预置数量：按 `_stages.Count` 从**已有槽位克隆**出足够多的槽位，
            //   再统一重排成多行。以后再加地图，槽位自动跟着长出来，不用动场景。
            EnsureSlotCount(_stages.Count);

            // 默认对齐到当前已选舞台
            int start = 0;
            var sel = gs != null ? gs.GetSelectedStage() : null;
            if (sel != null) { int i = _stages.IndexOf(sel); if (i >= 0) start = i; }
            _index = Mathf.Clamp(start, 0, Mathf.Max(0, _stages.Count - 1));

            // 【注意】重排必须在 _index 确定之后调用也无所谓（纯位置计算），
            //   但放在这里可以保证"打开面板那一刻就是最终布局"，没有中间态。
            Relayout();
        }

        // ============================================================
        // 【做什么】把缩略图槽位补足到至少 count 个（从已有槽位克隆）
        // 【为什么克隆而不是代码新建】现成的槽位包含：边框图、缩略图、名字文本、
        //   以及它们各自的锚点/字号/配色（由 UISkinApplier 统一刷过）。
        //   代码新建会丢掉这一整套视觉，还得再手写一遍尺寸，容易和主题不一致。
        // 【注意】克隆出来的对象要加入同一数组，Refresh() 才能统一遍历。
        // ============================================================
        private void EnsureSlotCount(int count)
        {
            if (count <= 0) return;
            if (thumbnails == null) thumbnails = new Image[0];
            if (thumbFrames == null) thumbFrames = new Image[0];
            if (thumbNames == null) thumbNames = new TextMeshProUGUI[0];

            // 一个槽位都还没有 → 无从克隆，直接放弃（场景装配问题，不是本函数能救的）
            if (thumbnails.Length == 0 || thumbnails[0] == null) return;
            if (thumbnails.Length >= count) return;

            // 用第 0 组作为模板：Frame 是父，Thumbnail 与 Name 都挂在它下面
            var templateFrame = thumbnails[0].transform.parent;    // ThumbFrame_1
            if (templateFrame == null) return;

            var tFrameParent = templateFrame.parent;               // StageSelectPanel
            // 名字文本可能与 Frame 同级（实测同级），也可能在 Frame 下 —— 两种情况都兼容
            var templateName = (thumbNames.Length > 0 && thumbNames[0] != null) ? thumbNames[0] : null;

            int need = count - thumbnails.Length;

            var newThumbs = new List<Image>(thumbnails);
            var newFrames = new List<Image>(thumbFrames);
            var newNames = new List<TextMeshProUGUI>(thumbNames);

            for (int i = 0; i < need; i++)
            {
                int slot = thumbnails.Length + i;   // 新槽位的序号（1 起 = slot）

                // 1) 克隆边框
                var frameGO = Instantiate(templateFrame.gameObject, tFrameParent);
                frameGO.name = $"ThumbFrame_{slot + 1}";
                var frameImg = frameGO.GetComponent<Image>();
                if (frameImg == null) frameImg = frameGO.AddComponent<Image>();  // 兜底

                // 2) 克隆缩略图（原缩略图是 Frame 的子物体）
                var srcThumb = thumbnails[0];
                var thumbGO = Instantiate(srcThumb.gameObject, frameGO.transform);
                thumbGO.name = $"Thumb_{slot + 1}";
                var thumbImg = thumbGO.GetComponent<Image>();

                // 3) 克隆名字
                TextMeshProUGUI nameTmp = null;
                if (templateName != null)
                {
                    var nameGO = Instantiate(templateName.gameObject,
                        templateName.transform.parent == templateFrame ? frameGO.transform : tFrameParent);
                    nameGO.name = $"ThumbName_{slot + 1}";
                    nameTmp = nameGO.GetComponent<TextMeshProUGUI>();
                }

                newThumbs.Add(thumbImg);
                newFrames.Add(frameImg);
                newNames.Add(nameTmp);
            }

            thumbnails = newThumbs.ToArray();
            thumbFrames = newFrames.ToArray();
            thumbNames = newNames.ToArray();
        }

        // ============================================================
        // 【做什么】把已存在的槽位重排成多行（每行最多 PerRow 个），并让大图预览下移
        // ------------------------------------------------------------
        // 【布局来源】实测场景里 3 个槽位是手工摆的：
        //   ThumbFrame_1 pos=(-320, 210)、_2 pos=(0, 210)、_3 pos=(320, 210)，
        //   ThumbName_N pos=(x, 120)，尺寸 250×150 / 300×40。
        //   也就是说"间距 320、行高 90（210-120）"就是它原本的栅格。
        //   这里直接沿用这组数值，保证新增行与原样式完全一致。
        // 【为什么大图要下移】原布局里大图在 y=-60（260 高），而槽位只占一行；
        //   一旦变成两行，第二行会压到大图上 → 必须把大图与下面的文字整体下移。
        // ============================================================
        // ============================================================
        // 【2026-12-06 第三次改版：横向循环胶片轮播】
        // ------------------------------------------------------------
        // 【主人要求】"地图显示是横着的左右循环显示地图选项，当前选中的地图处于中间，
        //   未选中的在两侧，然后左右循环列表变更中间的三张地图显示，选中的中间那张地图
        //   放大一圈显示，然后底部是地图的详细显示和信息，整体的感觉像一个循环的胶片播放器"
        //
        // 【设计】只保留 3 个"可见位"：左 / 中 / 右。
        //   · 选中项永远画在中间位（放大 1.15 倍 + 金色描边）
        //   · 上/下一个画在右侧、下/上一个画在左侧
        //   · 左右循环时，3 个位子重新"轮转"分配内容 → 视觉上像胶片在滑动
        //   · 两侧的位子缩小到 0.78 倍并压暗，形成景深
        //
        // 【为什么用"位"而不移动槽位坐标】胶片感来自"内容在动、框不动"。
        //   如果把 3 个槽位本身左右平移，中间永远是同一个框 → 反而看不出轮播。
        //   现在是"槽位固定在左中右三点，每次只换它们显示哪张图"，
        //   再配合位置/缩放插值，就有胶片推进的观感。
        // ============================================================

        // ============================================================
        // 【2026-12-06 第四版：真·胶片滑动动画】
        // ------------------------------------------------------------
        // 【主人要求】"加一个滑动的效果，并且现在三张地图的距离相距有些远"
        //
        // 【与上一版的本质区别】
        //   上一版：3 个位子坐标固定，切换时**瞬间**把内容换成左/中/右三张图。
        //     问题：框不动、内容跳，看起来是"换牌"不是"胶片走位"。
        //   本版：**每个槽位永久绑定一张地图**，各自维护一个连续的"位置值 p"
        //     （单位：格，0 = 正中，-1 = 左边，+1 = 右边）。
        //     切换时所有槽位的 p 目标同时 ±1，再用 SmoothDamp 插值 →
        //     三张图**一起向左/向右平移**，这才是胶片推进的观感。
        //
        // 【环绕（首尾衔接）怎么做】槽位 p 的目标用**带符号最短距离**：
        //     d = stageIdx - _index，再折到 [-n/2, n/2]。
        //   当某张图从"最左"绕到"最右"时，它的 p 会从 -2 跳到 +2 ——
        //   这两个位置都在可视区外（|p| > 1.75），所以直接**瞬移**而不是插值，
        //   玩家看不到跳跃，只看到它从另一侧滑进来。
        // ============================================================

        // ---------- 布局常量 ----------
        private const float SlotSpacing = 310f;    // 【收紧】上一版 400 → 310（主人反馈"相距有些远"）
        private const float SlotY = 210f;          // 缩略图带中心高度
        private const float BaseW = 250f;
        private const float BaseH = 150f;

        private const float ScaleCenter = 1.18f;   // 中间放大
        private const float ScaleSide = 0.78f;     // 两侧缩小

        private const float AlphaCenter = 1f;      // 中间不透明
        private const float AlphaSide = 0.55f;     // 两侧压暗

        // 可视范围：|p| ≤ 1.75 显示；超过则完全隐藏（+ 瞬移点）
        private const float VisibleRange = 1.75f;

        // 滑动平滑时间（越小越快；0.16 接近街霸6 选人页的手感）
        private const float SlideSmoothTime = 0.16f;

        // ---------- 每个槽位的动画状态 ----------
        private float[] _slotP;      // 当前动画位置（格）
        private float[] _slotVel;    // SmoothDamp 速度缓存
        private RectTransform[] _slotRT;
        private RectTransform[] _nameRT;
        private CanvasGroup[] _slotCG;
        private bool _carouselInit;

        /// <summary>初始化动画状态数组（槽位数量变化时重建）</summary>
        private void EnsureCarouselArrays()
        {
            int n = thumbnails != null ? thumbnails.Length : 0;
            if (_slotRT != null && _slotRT.Length == n) return;

            _slotRT = new RectTransform[n];
            _nameRT = new RectTransform[n];
            _slotCG = new CanvasGroup[n];
            _slotP = new float[n];
            _slotVel = new float[n];
            _carouselInit = false;

            for (int i = 0; i < n; i++)
            {
                if (thumbnails[i] == null) continue;
                _slotRT[i] = thumbnails[i].transform.parent as RectTransform;
                _nameRT[i] = (thumbNames != null && i < thumbNames.Length && thumbNames[i] != null)
                    ? thumbNames[i].rectTransform : null;

                if (_slotRT[i] != null)
                {
                    _slotCG[i] = _slotRT[i].GetComponent<CanvasGroup>();
                    if (_slotCG[i] == null) _slotCG[i] = _slotRT[i].gameObject.AddComponent<CanvasGroup>();
                }
            }
        }

        /// <summary>把某张图相对当前选中项的最短有符号距离（单位：格）</summary>
        private int SignedDistance(int stageIdx, int total)
        {
            int d = stageIdx - _index;
            // 折到 [-total/2, total/2]
            int half = total / 2;
            if (d > half) d -= total;
            else if (d < -half) d += total;
            return d;
        }

        // ============================================================
        // 【做什么】静态布局（与动画无关的部分）：位置高度、尺寸、底部大图与文字
        // 【调用时机】Build 末尾 / 窗口尺寸变化
        // ============================================================
        private void Relayout()
        {
            EnsureCarouselArrays();
            int n = thumbnails != null ? thumbnails.Length : 0;
            if (n == 0) return;

            for (int i = 0; i < n; i++)
            {
                var rt = _slotRT != null ? _slotRT[i] : null;
                if (rt == null) continue;
                rt.sizeDelta = new Vector2(BaseW, BaseH);
            }

            // ---------- 底部：大图详情 + 信息 ----------
            const float previewH = 300f;
            float previewCenterY = -150f;

            if (bigPreview != null)
            {
                float w = previewH * (560f / 315f);
                bigPreview.rectTransform.sizeDelta = new Vector2(w, previewH);
                bigPreview.rectTransform.anchoredPosition = new Vector2(0f, previewCenterY);
            }

            float textBase = previewCenterY - previewH * 0.5f - 45f;
            if (nameText != null)
                nameText.rectTransform.anchoredPosition = new Vector2(0f, textBase);
            if (infoText != null)
                infoText.rectTransform.anchoredPosition = new Vector2(0f, textBase - 52f);
            if (hintText != null)
            {
                hintText.rectTransform.anchoredPosition = new Vector2(0f, textBase - 122f);
                hintText.fontSize = 26f;
            }
        }

        // ============================================================
        // 【做什么】同步内容（每张槽位永远显示自己那张图，这里只设首次贴图与配色）
        // 【为什么不再"换内容"】每槽固定绑一张图是滑动动画成立的前提；
        //   一旦还去换 sprite，滑动过程中会出现"图变了位置没变"的错乱。
        // ============================================================
        private void ApplyCarousel()
        {
            EnsureCarouselArrays();
            int n = thumbnails != null ? thumbnails.Length : 0;
            int total = _stages.Count;
            if (n == 0 || total == 0) return;

            var th = UISkin.Theme;
            var warm = th != null ? th.cardAlt : new Color(0.129f, 0.098f, 0.075f, 0.95f);

            for (int i = 0; i < n; i++)
            {
                var thumb = thumbnails[i];
                var rt = _slotRT != null ? _slotRT[i] : null;
                if (thumb == null || rt == null) continue;

                // 槽位 i 永久对应地图 i（超出地图数量的槽位隐藏）
                bool has = i < total;
                rt.gameObject.SetActive(has);
                if (!has) continue;

                var sprite = _stages[i].stageThumbnail;
                if (thumb.sprite != sprite) thumb.sprite = sprite;
                thumb.enabled = true;
                thumb.color = sprite != null ? Color.white : warm;

                if (_nameRT != null && _nameRT[i] != null)
                {
                    var nm = thumbNames[i];
                    if (nm.text != _stages[i].stageName) nm.text = _stages[i].stageName;
                    nm.gameObject.SetActive(true);
                }
            }
        }

        // ============================================================
        // 【做什么】每帧推进滑动动画
        // ------------------------------------------------------------
        // ① 算每槽的目标 p（带符号最短距离）
        // ② 若新旧目标都远在屏幕外（|p| > VisibleRange 且符号相反）→ 直接瞬移，
        //    避免"从最左飞到最右"的长距离插值（那会看到一张图横穿整个屏幕）
        // ③ SmoothDamp 插值 → 位置、缩放、透明度、名字都跟着 p 连续变化
        // ============================================================
        private void TickCarousel(float dt)
        {
            int n = thumbnails != null ? thumbnails.Length : 0;
            int total = _stages.Count;
            if (n == 0 || total == 0 || _slotRT == null) return;

            if (!_carouselInit)
            {
                // 首帧直接吸附到目标位置，避免开场从 0 滑一片
                for (int i = 0; i < n; i++)
                {
                    _slotP[i] = SignedDistance(i, total);
                    _slotVel[i] = 0f;
                }
                _carouselInit = true;
            }

            for (int i = 0; i < n; i++)
            {
                var rt = _slotRT[i];
                if (rt == null) continue;
                // 【关键·2026-12-06】不能跳过 !activeSelf 的槽位！
                //   上一版这里写了 `|| !rt.gameObject.activeSelf` → 一旦某槽滑出可视区被
                //   SetActive(false)，它**再也不会被计算**，p 永远卡在离场时的值，
                //   之后无论怎么切换都不会重新进场（实测 slot4 卡在 -1.802 不动）。
                //   正确做法：所有槽位都参与插值，显隐由**计算完的最终 p** 决定（见下方 SetActive）。

                float target = SignedDistance(i, total);
                float cur = _slotP[i];

                // ② 环绕瞬移：从"最左"直接跳到"最右"（或反之），避免长距离横穿屏幕
                // 【为什么原来的判据是错的】旧写法 `Sign(cur) != Sign(target)` 会把
                //   "cur=1.8(向右滑)、target=-1.8"判成需要瞬移，于是每帧都重置 →
                //   实测 slotP 卡在 ±1.8008 永不收敛（Console 里看得到但位置不动）。
                // 【正确判据】只有当**跨越了环绕边界**时才瞬移，即槽位 p 的目标值
                //   与当前值分处 [−n/2, n/2] 的两端且步长超过半圈 —— 用"变化量绝对值 > n/2"判定。
                int halfN = Mathf.Max(1, total / 2);
                if (Mathf.Abs(target - cur) > halfN + 0.5f)
                {
                    cur = target;
                    _slotVel[i] = 0f;
                }

                // ③ 插值
                cur = Mathf.SmoothDamp(cur, target, ref _slotVel[i], SlideSmoothTime, Mathf.Infinity, dt);
                // 足够接近就吸附，避免长期残留极小速度
                if (Mathf.Abs(cur - target) < 0.001f) { cur = target; _slotVel[i] = 0f; }
                _slotP[i] = cur;

                float ap = Mathf.Abs(cur);

                // 位置
                rt.anchoredPosition = new Vector2(cur * SlotSpacing, SlotY);

                // 缩放与透明度：按 |p| 连续插值（0→中间态，1→两侧态）
                float t = Mathf.Clamp01(ap);
                float scale = Mathf.Lerp(ScaleCenter, ScaleSide, t);
                rt.localScale = new Vector3(scale, scale, 1f);

                // 超出可视范围的部分额外淡出（|p| 1 → 1.75 之间渐隐）
                float fade = 0f;
                if (ap > 1f) fade = Mathf.Clamp01((ap - 1f) / (VisibleRange - 1f));
                float alpha = Mathf.Lerp(AlphaCenter, AlphaSide, t) * (1f - fade);

                if (_slotCG[i] != null) _slotCG[i].alpha = alpha;
                rt.gameObject.SetActive(ap <= VisibleRange + 0.05f);

                // 名字：跟着位置走，中间的更靠下（因为图被放大）
                var nameRT = _nameRT[i];
                if (nameRT != null)
                {
                    float drop = (BaseH * scale) * 0.5f + 30f;
                    nameRT.anchoredPosition = new Vector2(cur * SlotSpacing, SlotY - drop);
                    float nameScale = Mathf.Lerp(1f, 0.85f, t);
                    nameRT.localScale = Vector3.one * nameScale;

                    bool center = ap < 0.5f;
                    var nm = nameRT.GetComponent<TMPro.TextMeshProUGUI>();
                    if (nm != null)
                    {
                        nm.color = center ? UISkin.Accent : UISkin.TextDim;
                        nm.fontStyle = center ? FontStyles.Bold : FontStyles.Normal;
                        var cg = nameRT.GetComponent<CanvasGroup>();
                        if (cg == null) cg = nameRT.gameObject.AddComponent<CanvasGroup>();
                        cg.alpha = alpha;
                    }
                }

                // 边框：越靠中越亮（连续插值，滑动时不会突变）
                if (thumbFrames != null && i < thumbFrames.Length && thumbFrames[i] != null)
                {
                    thumbFrames[i].color = Color.Lerp(frameIdle, frameSelected, 1f - t);
                }
            }
        }
        /// <summary>
        /// 【全量刷新】布局 + 内容 + 详情。用于 Build 之后与外部强制刷新。
        /// 【滑动版】索引变化时**不要**调它 —— 那会重排槽位、打断动画。
        ///   索引变化只调 RefreshDetail()，缩略图位置由 TickCarousel 插值滑过去。
        /// </summary>
        private void Refresh()
        {
            Relayout();
            ApplyCarousel();
            RefreshDetail();
        }

        /// <summary>只刷新底部大图与文字（索引变化时用这个，不碰缩略图）</summary>
        private void RefreshDetail()
        {
            if (_stages.Count == 0)
            {
                if (nameText != null) nameText.text = "无舞台";
                if (infoText != null) infoText.text = "";
                if (bigPreview != null) bigPreview.enabled = false;
                return;
            }

            var sd = _stages[_index];
            if (nameText != null) nameText.text = sd.stageName;

            // 【Q23】选图预览 BGM：高亮哪张图就放哪张图的战斗曲
            // 【注意】只在"索引真的变了"或"首次进入"时触发，避免 Refresh 被其它路径
            //   （主题刷新/分辨率变化）调用时反复重新起播同一首。
            if (sd.stageName != _lastPreviewStage)
            {
                _lastPreviewStage = sd.stageName;
                AudioManager.PreviewStageMusic(sd.stageName);
            }
            if (bigPreview != null)
            {
                bigPreview.enabled = sd.stageThumbnail != null;
                bigPreview.sprite = sd.stageThumbnail;

                // 【M16·防闪烁·关键】大图预览的 color 之前完全没被设置过：
                //   场景里预置的是**纯白**，而 skipNames 里没有它、keepWhiteNames 写的是
                //   "BigPreview"（大小写对不上 "bigPreview"），于是 UISkinApplier 会在之后
                //   某一帧把它染色 → 屏幕上先出现一大块白板、再变成正常图，就是"打开地图页
                //   闪一下"。这里按"有没有缩略图"直接给出最终色，一次到位。
                bigPreview.color = sd.stageThumbnail != null
                    ? Color.white
                    : (UISkin.Theme != null ? UISkin.Theme.cardAlt : new Color(0.129f, 0.098f, 0.075f, 0.95f));
                bigPreview.raycastTarget = false;
            }
            if (infoText != null)
                infoText.text = $"尺寸：{SizeLabel(sd)}    出界边界：{sd.blastZoneWidth:F0} × {sd.blastZoneHeight:F0}";
            if (hintText != null)
                hintText.text = $"{_index + 1} / {_stages.Count}";   // 按键提示改由全局 KeyHintBar 显示
        }

        private string SizeLabel(StageData sd)
        {
            float w = sd.blastZoneWidth;
            if (w <= 26f) return "小型";
            if (w <= 32f) return "中型";
            return "大型";
        }

        #endregion

        #region 5. 操作

        private void Confirm()
        {
            var gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            if (gs == null || _stages.Count == 0) return;

            gs.SetSelectedStage(_stages[_index]);   // 锁定
            // 训练流程：跳过规则选择，直接进训练
            if (GameManager.Instance.trainingRequested)
                GameManager.Instance.StartTraining();
            else
                GameManager.Instance.SwitchState(GameState.RuleSelect);
        }

        private void Back()
        {
            if (GameManager.Instance != null)
                GameManager.Instance.SwitchState(GameState.CharacterSelect);
        }

        #endregion
    }
}
