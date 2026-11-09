using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// ============================================================
// CompetitionPanelBase — 赛事类面板基类（统一导航 + 统一构建工具）
// 职责：
//   1. 提供全屏 Canvas / 面板 / 标题 / 提示 的标准骨架
//   2. 提供 NavList 驱动的键盘·手柄导航（子类只需 AddItem 登记选项）
//   3. 提供按钮、文本、分栏容器等构建工具
// 架构位置：UI 层基类
//
// 【重点】子类不再写任何按键判断：
//   在 BuildContent() 里 AddItem(按钮) 登记，导航/高亮/确认全由基类完成。
//   这解决了"每加一个面板就要重抄一遍按键"的历史问题。
// ============================================================
namespace SuperSmashLike.UI
{
    public abstract class CompetitionPanelBase : MonoBehaviour
    {
        #region 静态实例管理

        private static CompetitionPanelBase _active;
        private static int _closedFrame = -1;

        public static bool BlocksInput
            => (_active != null && _active.isActiveAndEnabled) || Time.frameCount == _closedFrame;

        protected static void ClaimInstance(CompetitionPanelBase p)
        {
            // 【重点·面板互斥】同类面板自己管自己（各 Show 里已清理），
            //   但"配置面板 → 对阵表/路线图"这类跨类切换必须显式关闭前者，
            //   否则两个 Canvas 都设 sortingOrder=5100，后创建的会盖住先创建的
            //   （表现为"点了开始，界面还是原来那页"）。
            if (_active != null && _active != p)
            {
                _active.gameObject.SetActive(false);
                Object.Destroy(_active.gameObject);
            }

            _active = p;

            // 【重点·M13 修复：必须隐藏底层主界面】
            //   实测：点"比赛模式"后赛事 Canvas 起来了（order=5100），
            //   但 TitlePanel 仍 active=True → 两层同时显示 = 主人反馈的"界面重叠"。
            //   赛事面板是全屏独占页，打开时应当把主菜单整页收起来。
            HideUnderlyingMenu(true);
        }

        /// <summary>底层主菜单（TitlePanel/MainMenuRoot 那条 UI）显隐控制</summary>
        private static void HideUnderlyingMenu(bool hide)
        {
            var root = GameObject.Find("Canvas");
            if (root == null) return;

            // MainMenuRoot 是 TitlePanel 的子物体；把 TitlePanel 整个收起即可
            var tp = root.transform.Find("TitlePanel");
            if (tp != null) tp.gameObject.SetActive(!hide);

            // 其余全屏页（选人/选图/结算）也一并收起，避免叠在一起
            string[] others = { "CharacterSelectPanel", "StageSelectPanel", "RuleSelectPanel" };
            foreach (var n in others)
            {
                var t = root.transform.Find(n);
                if (t != null) t.gameObject.SetActive(!hide);
            }
        }

        /// <summary>赛事面板关闭时恢复主菜单</summary>
        protected static void RestoreUnderlyingMenu()
        {
            HideUnderlyingMenu(false);
        }

        protected static void ReleaseInstance(CompetitionPanelBase p)
        {
            if (_active == p)
            {
                _active = null;
                _closedFrame = Time.frameCount;

                // 【M13】赛事面板关闭 → 把底层主菜单恢复显示，
                //   否则玩家退回主界面时是一片空白。
                RestoreUnderlyingMenu();
            }
        }

        #endregion

        #region 颜色

        // 【重构·M13 暖色版】颜色令牌收口到 UIThemeAsset（Resources/UITheme.asset）。
        //   【重点】原先这里写死一整套冷蓝黑 (0.055,0.065,0.09)，
        //   导致"比赛模式 UI 与主界面差距过大"——赛事面板是冷色，主界面也冷但主界面
        //   走的是场景预制体、有自己的一套取值，两者天然不一致。
        //   现在改成「运行时从主题取色」，主题改一次则全局同步。
        //   【降级】主题缺失时回落到暖色常量（与主题默认值一致）。
        protected static Color BgColor =>
            UISkin.Theme != null ? UISkin.Theme.bg : new Color(0.098f, 0.075f, 0.058f, 1f);
        protected static Color CardColor =>
            UISkin.Theme != null ? UISkin.Theme.card : new Color(0.176f, 0.137f, 0.102f, 0.97f);
        protected static Color CardFocus =>
            UISkin.Theme != null ? UISkin.Theme.accent : new Color(0.945f, 0.769f, 0.353f, 1f);
        protected static Color CardSel =>
            UISkin.Theme != null ? UISkin.Theme.cardAlt : new Color(0.129f, 0.098f, 0.075f, 0.95f);
        protected static Color TextMain =>
            UISkin.Theme != null ? UISkin.Theme.textMain : new Color(0.937f, 0.898f, 0.816f, 1f);
        protected static Color TextDim =>
            UISkin.Theme != null ? UISkin.Theme.textDim : new Color(0.694f, 0.643f, 0.545f, 1f);
        protected static Color Accent =>
            UISkin.Theme != null ? UISkin.Theme.accent : new Color(0.945f, 0.769f, 0.353f, 1f);
        protected static Color Good =>
            UISkin.Theme != null ? UISkin.Theme.good : new Color(0.510f, 0.784f, 0.431f, 1f);
        protected static Color Bad =>
            UISkin.Theme != null ? UISkin.Theme.bad : new Color(0.843f, 0.400f, 0.341f, 1f);

        #endregion

        #region 运行时

        protected TMP_FontAsset Font;
        protected Canvas Canvas;
        protected RectTransform PanelRoot;
        protected TMP_Text TitleText;
        protected TMP_Text HintText;

        protected readonly NavList Nav = new();
        protected readonly List<GameObject> Spawned = new();

        protected float OpenedAt;

        #endregion

        #region 生命周期模板

        protected virtual void Awake()
        {
            ClaimInstance(this);
            Font = ResolveFont();
            BuildSkeleton();
            BuildContent();
            ApplyFocus(true);
        }

        protected virtual void Update()
        {
            // 打开后极短冷却，避免"上一面板的确认键"顺带触发本面板
            if (Time.unscaledTime < OpenedAt + 0.12f) return;

            int before = Nav.Index;
            bool wasAdjusting = Nav.IsAdjusting;
            var a = Nav.Tick();

            // 【重点·高亮必须随焦点刷新】Nav.Tick() 内部会改 Nav.Index，
            //   但只有 SetIndex 的 OnFocusChanged 回调会通知；面板的高亮是
            //   RefreshHighlights() 画的，不在这里补刷就会出现"焦点动了、画面没动"。
            if (Nav.Index != before) ApplyFocus();

            // 调整态进出时也要刷一次（子类据此画"正在调节"的视觉提示）
            if (wasAdjusting != Nav.IsAdjusting) RefreshHighlights();

            switch (a)
            {
                case NavAction.Cancel:
                    OnCancel();
                    return;

                case NavAction.Submit:
                    SubmitCurrent();
                    return;

                case NavAction.TabPrev:
                    OnTabSwitch(-1);
                    ApplyFocus();
                    return;

                case NavAction.TabNext:
                    OnTabSwitch(1);
                    ApplyFocus();
                    return;

                case NavAction.Left:
                case NavAction.Right:
                    RefreshHighlights();
                    // 调整态下的左右 = 调值，已由 Nav.Tick 内 Adjust(d) 消费；
                    // 这里仍通知一次，供子类刷新数值文案。
                    OnHorizontal(a == NavAction.Left ? -1 : 1);
                    return;

                case NavAction.Up:
                case NavAction.Down:
                    RefreshHighlights();
                    return;
            }
        }

        // 子类重写：左右键被消费后的回调（用于刷新数值文案）
        protected virtual void OnHorizontal(int dir) { }

        // 子类重写：Q/E 切换页签（无页签的面板忽略即可）
        protected virtual void OnTabSwitch(int dir) { }

        #region 页签（Tab 条）

        // 【重点·M11-5】Tab 条独立于 Nav.Items：
        //   - 方向键（上下左右）永远不进入 Tab 条，只走 Q/E —— 用户明确要求
        //   - Tab 用"选项高亮色（黄）"表示当前页，与内容区选中色区分开
        private readonly List<Button> _tabs = new();
        protected int ActiveTabIndex { get; private set; }

        // 【做什么】登记一个页签按钮（不进入方向键导航）
        protected void AddTab(Button tab)
        {
            if (tab == null) return;
            _tabs.Add(tab);
            StyleTab(tab, false);
        }

        protected void SetTabLabel(Button tab, string label)
        {
            if (tab == null) return;
            var t = tab.GetComponentInChildren<TMP_Text>(true);
            if (t != null) t.text = label;
        }

        // 【做什么】设置当前页并刷新页签配色
        protected void SetActiveTab(int index)
        {
            ActiveTabIndex = Mathf.Clamp(index, 0, Mathf.Max(0, _tabs.Count - 1));
            for (int i = 0; i < _tabs.Count; i++)
                StyleTab(_tabs[i], i == ActiveTabIndex);
        }

        // 【做什么】页签配色：当前页 = 灰白高亮（区别于内容子对象的"黄色"高亮）
        // 【注意·M11-5】视觉语言：
        //   - Tab（当前页签）→ 灰白底，让玩家一眼知道"现在切到哪个分栏"
        //   - 内容区/子对象（当前选项）→ 黄色（Accent/selectionColor）
        //   这样玩家能清楚分辨"焦点在页签上"还是"焦点在子选项上"。
        private static readonly Color TabActiveBg = new(0.87f, 0.89f, 0.93f, 1f);
        private static readonly Color TabActiveText = new(0.09f, 0.10f, 0.12f, 1f);

        private void StyleTab(Button tab, bool active)
        {
            if (tab == null) return;

            var img = tab.targetGraphic as Image;
            if (img != null)
                img.color = active ? TabActiveBg : CardColor;

            var lbl = tab.GetComponentInChildren<TMP_Text>(true);
            if (lbl != null)
                lbl.color = active ? TabActiveText : TextDim;
        }

        // 选项高亮色（内容区/子对象统一使用；Tab 不再用黄色）
        protected Color selectionColor = new Color(1f, 0.85f, 0.2f, 1f);

        #endregion

        protected virtual void OnDestroy()
        {
            ReleaseInstance(this);
        }

        // 子类实现：构建页面内容（AddItem 登记可选项）
        protected abstract void BuildContent();

        // 标题文案
        protected abstract string PanelTitle { get; }

        // 返回键：默认关闭返回上一级
        protected virtual void OnCancel() => ClosePanel();

        protected void ClosePanel()
        {
            ReleaseInstance(this);
            Destroy(gameObject);
        }

        #endregion

        #region 提交

        // 【做什么】触发当前选中项
        protected void SubmitCurrent()
        {
            var item = Nav.Current;
            if (item == null) return;

            // 自定义提交优先（行级可调项可用）
            if (item.Submit != null) { item.Submit(); return; }

            var s = item.Focus;
            if (s == null) return;

            if (s is Toggle tg) { tg.isOn = !tg.isOn; return; }

            if (s is TMP_Dropdown dd)
            {
                if (dd.IsExpanded) dd.Hide();
                else dd.Show();
                return;
            }

            if (s is Button btn && btn.interactable) btn.onClick.Invoke();
        }

        // 【做什么】把焦点刷到当前项（子类可重写以自定义高亮）
        protected virtual void ApplyFocus(bool instant = false)
        {
            RefreshHighlights();

            var cur = Nav.CurrentFocus;
            if (cur != null && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(cur.gameObject);

            // 【M13·高亮强化】仅设 EventSystem 选中对象是不够的：
            //   若按钮 transition 不是 ColorTint、或 targetGraphic 被别的图形盖住，
            //   画面上根本看不出焦点在哪（主人反馈"高亮不明显"就是这个）。
            //   这里额外做三件事：描边开/关 + 轻微放大 + 强制回刷三态色。
            ApplyFocusVisual(cur);
        }

        private Selectable _prevFocus;

        private void ApplyFocusVisual(Selectable cur)
        {
            // ---- 上一个焦点：还原 ----
            if (_prevFocus != null && _prevFocus != cur)
            {
                var pimg = _prevFocus.targetGraphic as Image;
                if (pimg != null)
                {
                    var po = pimg.GetComponent<Outline>();
                    if (po != null) po.enabled = false;
                    pimg.rectTransform.localScale = Vector3.one;
                }
            }

            // ---- 当前焦点：强化 ----
            if (cur != null)
            {
                var img = cur.targetGraphic as Image;
                if (img == null) img = cur.GetComponent<Image>();
                if (img != null)
                {
                    var o = img.GetComponent<Outline>();
                    if (o == null) o = img.gameObject.AddComponent<Outline>();
                    var theme = UISkin.Theme;
                    o.effectColor = theme != null
                        ? new Color(theme.accent.r, theme.accent.g, theme.accent.b, 0.9f)
                        : new Color(1f, 0.82f, 0.29f, 0.9f);
                    o.effectDistance = new Vector2(3f, -3f);
                    o.useGraphicAlpha = false;
                    o.enabled = true;

                    // 轻微放大 8%，让焦点有"弹起"的肉眼可见差别
                    img.rectTransform.localScale = new Vector3(1.08f, 1.08f, 1f);

                    // 强制回刷三态色（有些面板会覆盖 colors，这里再统一一次）
                    if (cur is Button b) UISkin.ApplyButtonColors(b);
                }

                // 同时给该行的文字上金，视觉上整行被点亮
                var label = cur.GetComponentInChildren<TMP_Text>(true);
                if (label != null)
                {
                    var theme = UISkin.Theme;
                    label.color = theme != null ? theme.accent : new Color(1f, 0.82f, 0.29f);
                }
            }

            _prevFocus = cur;
        }

        // 子类重写：按 Nav.Index 刷新所有项的外观
        protected virtual void RefreshHighlights() { }

        #endregion

        #region 选项登记

        // 【做什么】登记一个可选项到导航列表
        protected T AddItem<T>(T comp) where T : Selectable
        {
            if (comp == null) return comp;

            // 关掉 UGUI 自动导航：方向完全由 NavList 接管，
            // 否则 EventSystem 会和 NavList 同帧各移动一次（历史"一下跳两格"的根因）
            var nav = comp.navigation;
            nav.mode = Navigation.Mode.None;
            comp.navigation = nav;

            Nav.Add(comp);
            AttachHover(Nav.Items.Count - 1, comp);

            return comp;
        }

        // 【做什么】登记"行级可调项"：焦点落在行容器上，左右改数值
        // 【参数】row = 焦点载体（通常是整行按钮/背景），adjust = (dir) => 是否消费
        protected NavItem AddAdjustableRow(Selectable row, System.Func<int, bool> adjust,
            System.Action submit = null)
        {
            if (row == null) return null;

            var nav = row.navigation;
            nav.mode = Navigation.Mode.None;
            row.navigation = nav;

            var item = new NavItem { Focus = row, Adjust = adjust, Submit = submit };
            Nav.Add(item);
            AttachHover(Nav.Items.Count - 1, row);

            return item;
        }

        // 【做什么】鼠标悬停 → 同步焦点（鼠标与键盘共用同一个高亮）
        private void AttachHover(int index, Selectable target)
        {
            var trig = target.gameObject.GetComponent<EventTrigger>();
            if (trig == null) trig = target.gameObject.AddComponent<EventTrigger>();
            trig.triggers.Clear();

            var entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            entry.callback.AddListener(_ =>
            {
                Nav.SetIndex(index);
                ApplyFocus();
            });
            trig.triggers.Add(entry);
        }

        #endregion

        #region 骨架构建

        private void BuildSkeleton()
        {
            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);

            Canvas = canvasGo.GetComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.sortingOrder = 5100;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // 【M13·皮肤】赛事面板是运行时自建的 Canvas（不是场景里的根 Canvas），
            //   自举挂载器不会命中它，所以在这里直接挂一个皮肤应用器。
            //   顺序在 BuildContent 之前，但运行时新建的子对象由 LateUpdate 增量重扫兜底。
            canvasGo.AddComponent<UISkinApplier>();

            // 全屏不透明底：彻底挡住底层主菜单，避免"半透明残影"
            var bg = CreateImage(canvasGo.transform, "Bg", BgColor);
            Stretch(bg.rectTransform);

            // 【M13·皮肤】全屏底**不套九宫格框**。
            // 【为什么】实测把 Frame_Box_18（金刺大框）铺满 1920x1080 后，四个金刺被拉到
            //   屏幕四角压在 Bg 上 → 看起来像"两层 UI 叠着"（主人反馈的界面重叠直接原因）。
            //   九宫格框只用于有明确尺寸的中小部件，全屏底一律纯色。
            var frame = CreateImage(canvasGo.transform, "PanelFrame", Color.white);
            Stretch(frame.rectTransform);
            frame.raycastTarget = false;
            frame.gameObject.SetActive(false);

            PanelRoot = bg.rectTransform;

            TitleText = CreateText(PanelRoot, "Title", PanelTitle, 48f, TextMain,
                new Vector2(0f, 455f), new Vector2(1700f, 72f), FontStyles.Bold);
            TitleText.alignment = TextAlignmentOptions.Center;

            HintText = CreateText(PanelRoot, "Hint",
                "↑↓ / ←→ 选择     J / 回车 确定     K / Esc 返回", 22f, TextDim,
                new Vector2(0f, -500f), new Vector2(1700f, 36f), FontStyles.Normal);

            OpenedAt = Time.unscaledTime;
        }

        #endregion

        #region 构建工具

        protected Button CreateButton(Transform parent, string label, Vector2 pos, Vector2 size,
            UnityEngine.Events.UnityAction onClick, float fontSize = 22f)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            img.color = Color.white;
            // 【M13·皮肤】按钮底框换成暖金九宫格（主题缺失时回落纯色）
            if (!UISkin.ApplyFrame(img, UIThemeAsset.FrameKind.Button, true))
                img.color = CardColor;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;

            // 【M13·高亮】统一三态色（金）+ 选中描边，保证键盘/手柄高亮看得见
            UISkin.ApplyButtonColors(btn);
            UISkin.AddFocusOutline(btn);

            // 尺寸已知后重新限幅边角（否则小按钮的框会被压扁）
            UISkin.RefreshFrame(img, UIThemeAsset.FrameKind.Button);

            btn.onClick.AddListener(onClick);

            var t = CreateText(go.transform, "Text (TMP)", label, fontSize, TextMain,
                Vector2.zero, size, FontStyles.Normal);
            Stretch(t.rectTransform);

            Spawned.Add(go);
            return btn;
        }

        protected TMP_Text CreateText(Transform parent, string name, string text, float fontSize,
            Color color, Vector2 pos, Vector2 size, FontStyles style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = Font != null ? Font : TMP_Settings.defaultFontAsset;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Overflow;
            return tmp;
        }

        protected Image CreateImage(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;

            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        // 【做什么】创建一个居中的分栏容器（返回其 RectTransform，用于放置内容）
        protected RectTransform CreateBox(string name, Vector2 pos, Vector2 size, Color color)
        {
            var img = CreateImage(PanelRoot, name, color);
            var rt = img.rectTransform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        protected static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        protected static TMP_FontAsset ResolveFont()
        {
            TMP_FontAsset fallback = null;
            foreach (var t in FindObjectsOfType<TMP_Text>(true))
            {
                if (t == null || t.font == null) continue;
                if (fallback == null) fallback = t.font;
                if (t.font.HasCharacter('赛')) return t.font;
            }
            return fallback != null ? fallback : TMP_Settings.defaultFontAsset;
        }

        #endregion

        #region 清理

        // 【重点】先 SetActive(false) 再 Destroy：
        //   Destroy 帧末才生效，同一帧里新旧内容会叠在一起（"文字重叠"的根因）
        protected void ClearSpawned()
        {
            for (int i = 0; i < Spawned.Count; i++)
            {
                if (Spawned[i] == null) continue;
                Spawned[i].SetActive(false);
                Destroy(Spawned[i]);
            }
            Spawned.Clear();
        }

        protected void ClearChildren(RectTransform root)
        {
            if (root == null) return;
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                var c = root.GetChild(i).gameObject;
                c.SetActive(false);
                Destroy(c);
            }
        }

        #endregion
    }
}
