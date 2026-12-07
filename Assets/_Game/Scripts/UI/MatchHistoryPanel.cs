using System.Collections.Generic;
using System.Text;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// MatchHistoryPanel — 对战记录面板（M9-D2/D3）
// 职责：
//   1. 展示总场次 / 人类胜率 / 角色使用统计
//   2. 展示最近 50 场记录列表，点击查看详情
//   3. 一键清空记录
// 架构位置：UI 层
// 数据来源：MatchHistoryStore（本地 JSON）
//
// 【重点】整个面板在运行时构建 —— 不依赖场景里预先摆好的 UI，
//   避免手改 .unity 文件，也方便在标题/结算等任意界面复用。
// ============================================================
namespace SuperSmashLike.UI
{
    public class MatchHistoryPanel : MonoBehaviour
    {
        #region 1. 静态入口

        private static MatchHistoryPanel _instance;
        private static int _closedFrame = -1;

        public static bool IsOpen => _instance != null;

        // 【重点】关闭当帧仍要拦截底层菜单输入：
        //   面板 Update 与 MainMenuPanel.Update 的执行顺序不确定，
        //   若面板先销毁，同一帧的 K/Esc 会被底层菜单再消费一次（记录面板一关就跳回主页）。
        public static bool BlocksInput => IsOpen || Time.frameCount == _closedFrame;

        public static void Show()
        {
            if (_instance != null)
            {
                _instance.Refresh();
                return;
            }

            _closedFrame = -1;
            var go = new GameObject("MatchHistoryPanel");
            go.AddComponent<MatchHistoryPanel>();
        }

        #endregion

        #region 2. 运行时状态

        private TMP_FontAsset _font;
        private TMP_Text _summaryText;
        private RectTransform _listContent;
        private TMP_Text _detailText;
        private Button _clearButton;
        private Button _closeButton;
        private TMP_Text _clearLabel;
        private ScrollRect _scrollRect;

        private readonly List<GameObject> _rows = new();
        private readonly List<Image> _rowImages = new();
        private int _selectedIndex = -1;
        private bool _clearArmed;
        private int _lastClearFrame = -1;

        // 0=记录列表，1=清空按钮，2=关闭按钮
        private int _focus;
        private float _openedAt;

        private static readonly Color PanelColor = new(0.07f, 0.08f, 0.11f, 0.98f);
        private static readonly Color ListColor = new(0.04f, 0.05f, 0.08f, 0.94f);
        private static readonly Color DetailColor = new(0.05f, 0.06f, 0.09f, 0.94f);
        private static readonly Color RowNormal = new(0.10f, 0.11f, 0.15f, 0.96f);
        private static readonly Color RowSelected = new(0.22f, 0.26f, 0.36f, 0.98f);
        private static readonly Color TextMain = new(0.92f, 0.94f, 0.98f);
        private static readonly Color TextDim = new(0.68f, 0.73f, 0.82f);
        private static readonly Color Accent = new(1f, 0.82f, 0.29f);

        #endregion

        #region 3. Unity 生命周期

        private void Awake()
        {
            _instance = this;
            _font = ResolveFont();
            BuildUI();
        }

        private void OnEnable()
        {
            _openedAt = Time.unscaledTime;
            Refresh();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            if (Time.unscaledTime < _openedAt + 0.12f) return;

            if (MenuInput.CancelPressed())
            {
                Hide();
                return;
            }

            HandleNavigation();
        }

        private void Hide()
        {
            _closedFrame = Time.frameCount;
            Destroy(gameObject);
        }

        #endregion

        #region 4. UI 构建

        private void BuildUI()
        {
            // Canvas：独立 Overlay，排序高于场景主 Canvas
            var canvasGo = new GameObject("Canvas",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);

            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // 全屏遮罩：拦截底层 UI 点击
            // 【U19 视觉】必须**完全不透明**：旧值 0.72 会让主菜单的
            //   「开始游戏/比赛模式/设置/退出游戏」透上来，与面板文字叠成"乱码"（实测截图确认）。
            var dim = CreateImage(canvasGo.transform, "Dim", new Color(0f, 0f, 0f, 1f));
            Stretch(dim.rectTransform);

            var panel = CreateImage(canvasGo.transform, "Panel", PanelColor);
            panel.rectTransform.sizeDelta = new Vector2(1560f, 880f);

            // 【U20】标题 400 / 过滤条 320 / 摘要 246 三行分开，不再互相压住
            var title = CreateText(panel.transform, "Title", "对战记录", 46f, TextMain,
                TextAlignmentOptions.Center, new Vector2(0f, 400f), new Vector2(1200f, 60f),
                FontStyles.Bold, false);
            title.characterSpacing = 4f;

            _summaryText = CreateText(panel.transform, "Summary", "", 22f, TextDim,
                TextAlignmentOptions.Center, new Vector2(0f, 246f), new Vector2(1420f, 66f),
                FontStyles.Normal, true);

            // 【U19】左列表 720 宽（中心 -400）、右详情 720 宽（中心 +400）：
            //   两者边界 = -40 / +40，中间留 80px 空隙，不再互相覆盖。
            var listRoot = CreateImage(panel.transform, "ListRoot", ListColor);
            listRoot.rectTransform.sizeDelta = new Vector2(720f, 500f);
            listRoot.rectTransform.anchoredPosition = new Vector2(-400f, -40f);

            var scroll = listRoot.gameObject.AddComponent<ScrollRect>();
            var viewport = CreateImage(listRoot.transform, "Viewport", new Color(0f, 0f, 0f, 0f));
            Stretch(viewport.rectTransform, 10f, 10f, 10f, 10f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var contentGo = new GameObject("Content",
                typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(viewport.transform, false);

            _listContent = contentGo.GetComponent<RectTransform>();
            _listContent.anchorMin = new Vector2(0f, 1f);
            _listContent.anchorMax = new Vector2(1f, 1f);
            _listContent.pivot = new Vector2(0.5f, 1f);
            _listContent.anchoredPosition = Vector2.zero;
            _listContent.sizeDelta = Vector2.zero;

            var layout = contentGo.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(4, 4, 4, 4);
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = contentGo.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.content = _listContent;
            scroll.viewport = viewport.rectTransform;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32f;
            _scrollRect = scroll;

            // 右侧详情（U02：角色图 / 地图图放这里，不再挤在列表行）
            var detailRoot = CreateImage(panel.transform, "DetailRoot", DetailColor);
            detailRoot.rectTransform.sizeDelta = new Vector2(720f, 500f);
            detailRoot.rectTransform.anchoredPosition = new Vector2(400f, -40f);

            // 详情区顶部的两张图（U02）
            _detailWinnerIcon = CreateImage(detailRoot.transform, "WinnerIcon", new Color(1f, 1f, 1f, 0f));
            _detailWinnerIcon.rectTransform.anchorMin = _detailWinnerIcon.rectTransform.anchorMax = new Vector2(0f, 1f);
            _detailWinnerIcon.rectTransform.pivot = new Vector2(0f, 1f);
            _detailWinnerIcon.rectTransform.anchoredPosition = new Vector2(24f, -20f);
            _detailWinnerIcon.rectTransform.sizeDelta = new Vector2(150f, 150f);
            _detailWinnerIcon.preserveAspect = true;
            _detailWinnerIcon.raycastTarget = false;

            _detailStageIcon = CreateImage(detailRoot.transform, "StageIcon", new Color(1f, 1f, 1f, 0f));
            _detailStageIcon.rectTransform.anchorMin = _detailStageIcon.rectTransform.anchorMax = new Vector2(1f, 1f);
            _detailStageIcon.rectTransform.pivot = new Vector2(1f, 1f);
            _detailStageIcon.rectTransform.anchoredPosition = new Vector2(-24f, -20f);
            _detailStageIcon.rectTransform.sizeDelta = new Vector2(240f, 150f);
            _detailStageIcon.preserveAspect = true;
            _detailStageIcon.raycastTarget = false;

            _detailText = CreateText(detailRoot.transform, "DetailText", "", 20f, TextMain,
                TextAlignmentOptions.TopLeft, Vector2.zero, new Vector2(672f, 300f),
                FontStyles.Normal, true);
            // 文字区从两张图下面开始（150 高 + 上下留白）
            _detailText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _detailText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _detailText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _detailText.rectTransform.offsetMin = new Vector2(24f, 16f);
            _detailText.rectTransform.offsetMax = new Vector2(-24f, -182f);

            // 底部按钮（U07：三个按钮按视觉顺序登记，←→ 才能正确切换）
            _clearButton = CreateButton(panel.transform, "ClearBtn", "清空记录",
                new Vector2(-300f, -400f), new Vector2(280f, 66f), OnClearClicked);
            _clearLabel = _clearButton.GetComponentInChildren<TMP_Text>(true);

            _replayButton = CreateButton(panel.transform, "ReplayBtn", "播放回放",
                new Vector2(0f, -400f), new Vector2(280f, 66f), PlayLatestReplay);

            _closeButton = CreateButton(panel.transform, "CloseBtn", "关闭",
                new Vector2(300f, -400f), new Vector2(280f, 66f), Hide);

            _buttonOrder.Clear();
            _buttonOrder.Add(_clearButton);
            _buttonOrder.Add(_replayButton);
            _buttonOrder.Add(_closeButton);
            _buttonIndex = 0;

            var hint = CreateText(panel.transform, "Hint",
                "←→ 切模式 / 选按钮    ↑↓ 选记录    J / A 确认    K / B 关闭", 18f, TextDim,
                TextAlignmentOptions.Center, new Vector2(0f, -452f), new Vector2(1200f, 30f),
                FontStyles.Normal, false);
            hint.raycastTarget = false;

            BuildModeFilter(panel.transform);
            SetFocus(FocusList);
        }

        // 【U02】详情区里的两张图（列表行不再放图标）
        private Image _detailWinnerIcon;
        private Image _detailStageIcon;
        private int _filterIndex;


        // ============================================================
        // Q30：回放入口
        // ============================================================
        private Button _replayButton;

        private void PlayLatestReplay()
        {
            var clip = ReplayStore.Latest(string.IsNullOrEmpty(_modeFilter) ? null : _modeFilter);
            if (clip == null)
            {
                clip = ReplayStore.Latest();   // 当前模式没有 → 退回最近一局
            }

            if (clip == null)
            {
                if (_detailText != null)
                    _detailText.text = "还没有可回放的对局。\n回放数据从「本版本之后完成的对局」开始录制。";
                return;
            }

            ReplayPanel.Show(clip);
        }

        // ============================================================
        // Q30：分模式过滤
        // ============================================================
        private string _modeFilter;                 // null = 全部
        private readonly List<Button> _modeButtons = new();
        private readonly List<string> _modeKeys = new();

        private void BuildModeFilter(Transform parent)
        {
            _modeButtons.Clear();
            _modeKeys.Clear();

            var modes = MatchHistoryStore.Modes();
            _modeKeys.Add(null);      // "全部规则"
            for (int i = 0; i < modes.Count; i++) _modeKeys.Add(modes[i]);

            // 【U05】按钮文案必须过 ModeLabel：旧实现直接用模式枚举名 → 界面漏出 "Stock"/"Time"
            // 【U15】"全部" 改成 "全部规则"，避免玩家以为是"全部记录"
            int n = _modeKeys.Count;
            float totalW = n * 150f + (n - 1) * 12f;
            float startX = -totalW * 0.5f + 75f;

            for (int i = 0; i < n; i++)
            {
                string key = _modeKeys[i];
                string label = key == null ? "全部规则" : ModeLabel(key);

                var b = CreateButton(parent, "Filter_" + i, label,
                    new Vector2(startX + i * 162f, 320f), new Vector2(150f, 46f),
                    () =>
                    {
                        _filterIndex = i;
                        _modeFilter = key;
                        Refresh();
                        SetFocus(FocusFilter);
                    });

                _modeButtons.Add(b);
            }

            // 过滤条位于标题(386)与摘要(238)之间，高度 46 → 306±23 = 283..329，不重叠
            _filterIndex = 0;
            RefreshModeFilterTint();
        }

        // 【U04】过滤条也要有"当前焦点"的可视反馈，否则手柄 ←→ 切了却看不出来
        private void RefreshFilterFocusRing()
        {
            for (int i = 0; i < _modeButtons.Count; i++)
            {
                var img = _modeButtons[i].targetGraphic as Image;
                if (img == null) continue;
                bool current = _modeFilter == _modeKeys[i];
                bool focused = _focus == FocusFilter && i == _filterIndex;
                img.color = focused ? Accent
                          : current ? RowSelected
                          : RowNormal;
            }
        }

        private void RefreshModeFilterTint()
        {
            for (int i = 0; i < _modeButtons.Count; i++)
            {
                var img = _modeButtons[i].targetGraphic as Image;
                if (img == null) continue;
                bool on = _modeKeys[i] == _modeFilter;
                img.color = on ? RowSelected : RowNormal;
            }
        }

        #endregion

        #region 5. 数据刷新

        private void Refresh()
        {
            MatchHistoryStore.Load();

            _clearArmed = false;
            if (_clearLabel != null) _clearLabel.text = "清空记录";

            var summary = MatchHistoryStore.BuildSummary();
            var summarySb = new StringBuilder();
            summarySb.Append($"总场次  {summary.totalMatches}     人类胜场  {summary.humanWins}     人类胜率  {summary.humanWinRate * 100f:0.0}%");
            summarySb.Append("\n角色使用：");

            if (summary.characterUsage.Count == 0)
            {
                summarySb.Append("暂无");
            }
            else
            {
                int limit = Mathf.Min(6, summary.characterUsage.Count);
                for (int i = 0; i < limit; i++)
                {
                    if (i > 0) summarySb.Append("    ·    ");
                    var usage = summary.characterUsage[i];
                    summarySb.Append($"{usage.fighterName} {usage.uses}场/{usage.wins}胜");
                }
            }

            if (_summaryText != null) _summaryText.text = summarySb.ToString();

            ClearRows();

            // 【Q30】按当前模式过滤后的记录（_modeFilter 为 null = 全部）
            var records = string.IsNullOrEmpty(_modeFilter)
                ? MatchHistoryStore.Records
                : MatchHistoryStore.RecordsOfMode(_modeFilter);

            if (records == null || records.Count == 0)
            {
                _selectedIndex = -1;
                if (_detailText != null)
                    _detailText.text = string.IsNullOrEmpty(_modeFilter)
                        ? "暂无对战记录。\n完成一场对战后会自动保存在这里。"
                        : $"「{_modeFilter}」模式下还没有记录。";
                CreateEmptyRow();
                SetFocus(0);   // 空列表时留在列表层，避免误触"清空"
                return;
            }

            for (int i = 0; i < records.Count; i++)
                CreateRecordRow(i, records[i]);

            SelectRecord(Mathf.Clamp(_selectedIndex, 0, records.Count - 1));
        }

        private void ClearRows()
        {
            for (int i = 0; i < _rows.Count; i++)
                if (_rows[i] != null) Destroy(_rows[i]);

            _rows.Clear();
            _rowImages.Clear();
        }

        private void CreateEmptyRow()
        {
            var text = CreateText(_listContent, "Empty", "暂无记录", 22f, TextDim,
                TextAlignmentOptions.Center, Vector2.zero, new Vector2(660f, 70f),
                FontStyles.Normal, false);
            _rows.Add(text.gameObject);
        }

        private void CreateRecordRow(int index, MatchStatsSnapshot record)
        {
            var go = new GameObject($"Record_{index}",
                typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(_listContent, false);

            var img = go.GetComponent<Image>();
            img.color = RowNormal;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 0.92f, 0.65f);
            colors.selectedColor = new Color(1f, 0.92f, 0.65f);
            colors.pressedColor = new Color(0.85f, 0.78f, 0.55f);
            btn.colors = colors;

            var nav = btn.navigation;
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;

            btn.onClick.AddListener(() => SelectRecord(index));

            var le = go.GetComponent<LayoutElement>();
            le.minHeight = 78f;
            le.preferredHeight = 78f;

            // 【U02 2026-12-05】行内不再放角色图 / 地图图 —— 主人要求挪到右侧详情区。
            //   行内只留"#编号 + 日期 + 地图/规则/时长/胜者"文本，行高不再被图标挤占。
            // 【U03】行首加对局编号（倒序：最新一局编号最大，与"总场次"呼应）
            var allRecs = CurrentRecords();
            int total = allRecs != null ? allRecs.Count : 0;
            string seq = $"#{Mathf.Max(1, total - index)}";

            // 【注意】CreateText 会 Stretch 到父级：两个标签都得显式摆位，不能都 Stretch
            var label = CreateText(go.transform, "Text", "", 19f, TextMain,
                TextAlignmentOptions.Left, Vector2.zero, new Vector2(680f, 70f),
                FontStyles.Normal, true);
            var lrt = label.rectTransform;
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(16f, 4f);
            lrt.offsetMax = new Vector2(-14f, -4f);
            label.text = FormatRow(record, seq);

            _rows.Add(go);
            _rowImages.Add(img);
        }

        /// <summary>【Q30】在记录行左侧放一个小图标（左对齐，垂直居中）。</summary>
        private static void MakeIcon(Transform parent, string name, Sprite sprite,
            Vector2 anchored, float size, bool wide = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = anchored;
            rt.sizeDelta = wide ? new Vector2(size * 1.6f, size) : new Vector2(size, size);

            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.preserveAspect = true;
            img.raycastTarget = false;
        }

        /// <summary>【Q30】从记录里解析胜者角色的立绘。</summary>
        private static Sprite ResolveWinnerPortrait(MatchStatsSnapshot record)
        {
            if (record == null) return null;

            string name = null;
            var winner = record.GetPlayer(record.winnerId);
            if (winner != null) name = winner.fighterName;

            if (string.IsNullOrEmpty(name))
            {
                // 平局/无胜者：退回第 1 个玩家（记录里总有参战者）
                if (record.players != null && record.players.Count > 0)
                    name = record.players[0]?.fighterName;
            }
            if (string.IsNullOrEmpty(name)) return null;

            return FindFighterSprite(name);
        }

        private static Sprite FindFighterSprite(string fighterName)
        {
            var gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            var list = gs != null ? gs.GetSelectableFighters() : null;
            if (list != null)
            {
                foreach (var fd in list)
                    if (fd != null && fd.fighterName == fighterName && fd.portraitIcon != null)
                        return fd.portraitIcon;
            }
            return null;
        }

        private static Sprite ResolveStageThumb(string stageName)
        {
            if (string.IsNullOrEmpty(stageName)) return null;

            var gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            var list = gs != null ? gs.GetSelectableStages() : null;
            if (list != null)
            {
                foreach (var sd in list)
                    if (sd != null && sd.stageName == stageName && sd.stageThumbnail != null)
                        return sd.stageThumbnail;
            }
            return null;
        }

        /// <summary>当前视图下的记录列表（受模式过滤影响）。</summary>
        private IReadOnlyList<MatchStatsSnapshot> CurrentRecords()
            => string.IsNullOrEmpty(_modeFilter)
                ? MatchHistoryStore.Records
                : MatchHistoryStore.RecordsOfMode(_modeFilter);

        private void SelectRecord(int index)
        {
            var records = CurrentRecords();
            if (records == null || index < 0 || index >= records.Count) return;

            // 【注意】这里不再写 _focus —— 焦点层级由 SetFocus 独占管理，
            //   旧实现顺手 `_focus = 0`，会把用户刚切到按钮行的焦点又拽回列表。
            _selectedIndex = index;

            for (int i = 0; i < _rowImages.Count; i++)
            {
                if (_rowImages[i] == null) continue;
                _rowImages[i].color = i == index ? RowSelected : RowNormal;
            }

            if (index < _rows.Count && _rows[index] != null && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(_rows[index]);

            var rec = records[index];
            if (_detailText != null)
                _detailText.text = FormatDetail(rec);

            // 【U02】角色图 / 地图图挪到右侧详情区顶部
            if (_detailWinnerIcon != null)
            {
                var sp = ResolveWinnerPortrait(rec);
                _detailWinnerIcon.sprite = sp;
                _detailWinnerIcon.color = sp != null ? Color.white : new Color(1f, 1f, 1f, 0f);
            }
            if (_detailStageIcon != null)
            {
                var sp = ResolveStageThumb(rec != null ? rec.stageName : null);
                _detailStageIcon.sprite = sp;
                _detailStageIcon.color = sp != null ? Color.white : new Color(1f, 1f, 1f, 0f);
            }

            ScrollToSelected(index, records.Count);
        }

        // 【做什么】局外导航
        // ============================================================
        // 【Q27 修复 2026-12-05】对战记录"父子焦点穿透"
        // ------------------------------------------------------------
        // 现象：在列表里上下查看某一局时，焦点会一路穿透到底部的「清空记录 / 关闭」，
        //       于是在"看记录"和"按按钮"之间没有边界，很容易误触清空。
        // 根因：旧实现用**一个** `_focus` 同时表示"列表行(0) / 清空(1) / 关闭(2)"，
        //       上下键在 0→1→2 之间连续穿透，列表与按钮之间没有层级。
        //
        // 修法：引入**两级焦点**（父 = 列表，子 = 按钮行），并加一个显式的「查看」动作：
        //   · 父级（_focus==0，列表）：↑↓ 只选记录；**A/回车 = 查看详情（进入子级）**；
        //     ←→ 不再能跳到按钮；要离开列表必须按 B/K（关闭面板）。
        //   · 子级（_focus==1|2，按钮行）：只有在这里 ←→ 才在「清空 / 关闭」之间切换，
        //     ↑ 返回父级（列表），A 执行当前按钮。
        //   这样"看记录时按上下"永远不会越过边界去碰按钮。
        // ============================================================
        // 【U04/U07/U19/U20 修复 2026-12-05】焦点层级重排（旧实现只有"列表/清空/关闭"三级，
        //   且列表层没有任何"去按钮"的出路 → 手柄一进来就被困住）。
        //   新层级：
        //     0 = 顶部模式过滤条（←→ 切换）
        //     1 = 记录列表（↑↓ 选记录，确认进详情）
        //     2 = 底部按钮行（←→ 在 清空/回放/关闭 之间切换）
        private const int FocusFilter = 0;
        private const int FocusList = 1;
        private const int FocusButtons = 2;

        private void HandleNavigation()
        {
            var records = CurrentRecords();
            int count = records != null ? records.Count : 0;

            Vector2 axis = MenuInput.ResolveAxis(MenuInput.Down(KeyCode.UpArrow, Key.UpArrow)    || MenuInput.Down(KeyCode.W, Key.W),
                MenuInput.Down(KeyCode.DownArrow, Key.DownArrow) || MenuInput.Down(KeyCode.S, Key.S),
                MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow) || MenuInput.Down(KeyCode.A, Key.A),
                MenuInput.Down(KeyCode.RightArrow, Key.RightArrow) || MenuInput.Down(KeyCode.D, Key.D),
                0.18f, "history");

            int vertical   = (int)axis.y;   // -1=上, 1=下
            int horizontal = (int)axis.x;   // -1=左, 1=右

            // ---------- 0：模式过滤条 ----------
            if (_focus == FocusFilter)
            {
                if (horizontal != 0)
                {
                    int n = _modeKeys.Count;
                    if (n > 0)
                    {
                        _filterIndex = (_filterIndex + horizontal + n) % n;
                        _modeFilter = _modeKeys[_filterIndex];
                        Refresh();
                        SetFocus(FocusFilter);
                    }
                }
                if (vertical > 0) { SetFocus(FocusList); return; }   // ↓ 进列表
                if (MenuInput.SubmitPressed() && vertical <= 0 && _modeKeys.Count > 0)
                {
                    _modeFilter = _modeKeys[_filterIndex];
                    Refresh();
                    SetFocus(FocusList);
                }
                return;
            }

            // ---------- 1：记录列表 ----------
            // 【U04 设计取舍】上下键在列表里到底"选记录"还是"离开列表"？
            //   若两者都做（旧写法），同一帧既把选中行移到末尾又跳去按钮，体感极乱。
            //   这里采用格斗游戏菜单的通行做法：
            //     · 列表里 ↑↓ 只选记录，到顶部/底部后**继续按**才越界离开；
            //     · 越界离开用"到边界后再按一次"判定（下面 else 分支只在没移动时生效）。
            if (_focus == FocusList)
            {
                bool moved = false;
                if (vertical != 0 && count > 0)
                {
                    int next = Mathf.Clamp(_selectedIndex + vertical, 0, count - 1);
                    if (next != _selectedIndex) { SelectRecord(next); moved = true; }
                }

                if (!moved)
                {
                    if (vertical < 0) { SetFocus(FocusFilter); return; }   // 已在顶部再按 ↑
                    if (vertical > 0) { SetFocus(FocusButtons); return; }  // 已在底部再按 ↓
                }

                if (MenuInput.SubmitPressed() && count > 0) SelectRecord(_selectedIndex);
                return;
            }

            // ---------- 2：底部按钮行 ----------
            if (horizontal != 0)
            {
                int n = _buttonOrder.Count;
                _buttonIndex = Mathf.Clamp(_buttonIndex + horizontal, 0, Mathf.Max(0, n - 1));
                SetFocus(FocusButtons);
            }
            if (vertical > 0) { SetFocus(FocusList); return; }   // ↑ 回列表
            if (vertical < 0 && _modeKeys.Count > 0) { SetFocus(FocusFilter); return; }

            if (MenuInput.SubmitPressed()) ActivateCurrentButton();
        }

        private void ActivateCurrentButton()
        {
            if (_buttonIndex < 0 || _buttonIndex >= _buttonOrder.Count) return;
            var b = _buttonOrder[_buttonIndex];
            if (b != null) b.onClick.Invoke();
        }

        // 【U07】按钮行按视觉顺序（左→右）登记，←→ 才不会乱跳
        private readonly List<Button> _buttonOrder = new();
        private int _buttonIndex;

        private void SetFocus(int focus)
        {
            _focus = focus;

            for (int i = 0; i < _modeButtons.Count; i++)
            {
                var img = _modeButtons[i].targetGraphic as Image;
                if (img != null)
                {
                    bool on = _modeKeys[i] == _modeFilter;
                    img.color = on ? RowSelected : RowNormal;
                }
            }
            RefreshFilterFocusRing();

            if (focus == FocusList)
            {
                SelectRecord(_selectedIndex);
                return;
            }

            if (focus == FocusButtons && _buttonOrder.Count > 0)
            {
                _buttonIndex = Mathf.Clamp(_buttonIndex, 0, _buttonOrder.Count - 1);
                ClearButtonHighlights();
                var img = _buttonOrder[_buttonIndex].targetGraphic as Image;
                if (img != null) img.color = Accent;
                if (EventSystem.current != null)
                    EventSystem.current.SetSelectedGameObject(_buttonOrder[_buttonIndex].gameObject);
            }
        }

        private void ClearButtonHighlights()
        {
            for (int i = 0; i < _buttonOrder.Count; i++)
            {
                var img = _buttonOrder[i] != null ? _buttonOrder[i].targetGraphic as Image : null;
                if (img != null) img.color = new Color(0.16f, 0.19f, 0.25f, 0.98f);
            }
        }

        private void ScrollToSelected(int index, int count)
        {
            if (_scrollRect == null) return;

            if (count <= 1)
            {
                _scrollRect.verticalNormalizedPosition = 1f;
                return;
            }

            _scrollRect.verticalNormalizedPosition =
                1f - Mathf.Clamp01(index / (float)(count - 1));
        }

        private static string FormatRow(MatchStatsSnapshot record, string seq)
        {
            if (record == null) return "";

            var winner = record.GetPlayer(record.winnerId);
            string winnerText = winner != null
                ? $"P{winner.playerID + 1} {winner.fighterName} 获胜"
                : "平局";

            // 【U03】行首编号 + 日期；第二行放地图/规则/时长/胜者
            return $"{seq}  {record.date}\n{StageLabel(record)} · {ModeLabel(record.mode)} · {DurationLabel(record.durationSeconds)} · {winnerText}";
        }

        private static string FormatDetail(MatchStatsSnapshot record)
        {
            if (record == null) return "";

            var sb = new StringBuilder();
            sb.AppendLine($"<b>{record.date}</b>");
            sb.AppendLine($"{StageLabel(record)}    ·    {ModeLabel(record.mode)}    ·    {DurationLabel(record.durationSeconds)}");

            var winner = record.GetPlayer(record.winnerId);
            sb.AppendLine(winner != null
                ? $"胜者：P{winner.playerID + 1}  {winner.fighterName}"
                : "胜者：平局");
            sb.AppendLine();

            if (record.players != null)
            {
                for (int i = 0; i < record.players.Count; i++)
                {
                    var p = record.players[i];
                    if (p == null) continue;

                    string role = p.isHuman ? "玩家" : "CPU";
                    sb.AppendLine($"<b>{RankLabel(p.rank)}  P{p.playerID + 1}  {p.fighterName}</b>  ({role})");
                    sb.AppendLine($"KO {p.kills}    死亡 {p.deaths}    造成 {p.damageDealt:0}%    承受 {p.damageTaken:0}%");
                    sb.AppendLine($"连击 {p.maxCombo}    盾反 {p.parryCount}    受身 {p.techCount}    剩余命数 {p.stocksRemaining}");
                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }

        private static string StageLabel(MatchStatsSnapshot record)
        {
            return string.IsNullOrEmpty(record.stageName) ? "未知舞台" : record.stageName;
        }

        private static string ModeLabel(string mode)
        {
            return mode switch
            {
                "Stock" => "命数制",
                "Time" => "时间制",
                "Training" => "训练",
                _ => string.IsNullOrEmpty(mode) ? "未知规则" : mode,
            };
        }

        private static string DurationLabel(float seconds)
        {
            int total = Mathf.Max(0, Mathf.RoundToInt(seconds));
            return $"{total / 60:00}:{total % 60:00}";
        }

        private static string RankLabel(int rank)
        {
            return rank switch
            {
                1 => "1st",
                2 => "2nd",
                3 => "3rd",
                4 => "4th",
                _ => $"#{rank}",
            };
        }

        #endregion

        #region 6. 按钮动作

        private void OnClearClicked()
        {
            // 手写 J/A 确认与 EventSystem Submit 可能同帧各触发一次 → 只认第一次。
            if (_lastClearFrame == Time.frameCount) return;
            _lastClearFrame = Time.frameCount;

            if (!_clearArmed)
            {
                _clearArmed = true;
                if (_clearLabel != null) _clearLabel.text = "再次点击确认";
                return;
            }

            MatchHistoryStore.Clear();
            Refresh();
        }

        #endregion

        #region 7. UI 工具

        private static TMP_FontAsset ResolveFont()
        {
            TMP_FontAsset fallback = null;
            foreach (var text in FindObjectsOfType<TMP_Text>(true))
            {
                if (text == null || text.font == null) continue;
                if (fallback == null) fallback = text.font;
                if (text.font.HasCharacter('对') || text.font.name.IndexOf("MSYH", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return text.font;
            }
            return fallback != null ? fallback : TMP_Settings.defaultFontAsset;
        }

        private static Image CreateImage(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;

            var img = go.GetComponent<Image>();
            img.color = color;
            return img;
        }

        private TMP_Text CreateText(Transform parent, string name, string text, float fontSize,
            Color color, TextAlignmentOptions alignment, Vector2 pos, Vector2 size,
            FontStyles style, bool wrap)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = _font != null ? _font : TMP_Settings.defaultFontAsset;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.enableWordWrapping = wrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;
            tmp.richText = true;
            return tmp;
        }

        private Button CreateButton(Transform parent, string name, string label,
            Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            img.color = new Color(0.16f, 0.19f, 0.25f, 0.98f);

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 0.92f, 0.65f);
            colors.selectedColor = new Color(1f, 0.92f, 0.65f);
            colors.pressedColor = new Color(0.85f, 0.78f, 0.55f);
            btn.colors = colors;

            var nav = btn.navigation;
            nav.mode = Navigation.Mode.None;
            btn.navigation = nav;

            btn.onClick.AddListener(onClick);

            var text = CreateText(go.transform, "Text (TMP)", label, 24f, TextMain,
                TextAlignmentOptions.Center, Vector2.zero, size, FontStyles.Normal, false);
            Stretch(text.rectTransform);

            return btn;
        }

        private static void Stretch(RectTransform rt, float left = 0f, float top = 0f,
            float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        #endregion
    }
}
