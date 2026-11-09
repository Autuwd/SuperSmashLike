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
        private float _nextNavTime;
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
            _nextNavTime = 0f;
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
            var dim = CreateImage(canvasGo.transform, "Dim", new Color(0f, 0f, 0f, 0.72f));
            Stretch(dim.rectTransform);

            var panel = CreateImage(canvasGo.transform, "Panel", PanelColor);
            panel.rectTransform.sizeDelta = new Vector2(1500f, 820f);

            var title = CreateText(panel.transform, "Title", "对战记录", 46f, TextMain,
                TextAlignmentOptions.Center, new Vector2(0f, 360f), new Vector2(1200f, 64f),
                FontStyles.Bold, false);
            title.characterSpacing = 4f;

            _summaryText = CreateText(panel.transform, "Summary", "", 23f, TextDim,
                TextAlignmentOptions.Center, new Vector2(0f, 292f), new Vector2(1380f, 76f),
                FontStyles.Normal, true);

            // 左侧记录列表
            var listRoot = CreateImage(panel.transform, "ListRoot", ListColor);
            listRoot.rectTransform.sizeDelta = new Vector2(700f, 520f);
            listRoot.rectTransform.anchoredPosition = new Vector2(-380f, -20f);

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

            // 右侧详情
            var detailRoot = CreateImage(panel.transform, "DetailRoot", DetailColor);
            detailRoot.rectTransform.sizeDelta = new Vector2(650f, 520f);
            detailRoot.rectTransform.anchoredPosition = new Vector2(420f, -20f);

            _detailText = CreateText(detailRoot.transform, "DetailText", "", 20f, TextMain,
                TextAlignmentOptions.TopLeft, Vector2.zero, new Vector2(600f, 470f),
                FontStyles.Normal, true);
            Stretch(_detailText.rectTransform, 24f, 20f, 24f, 20f);

            // 底部按钮
            _clearButton = CreateButton(panel.transform, "ClearBtn", "清空记录",
                new Vector2(-250f, -370f), new Vector2(280f, 64f), OnClearClicked);
            _clearLabel = _clearButton.GetComponentInChildren<TMP_Text>(true);

            _closeButton = CreateButton(panel.transform, "CloseBtn", "关闭",
                new Vector2(250f, -370f), new Vector2(280f, 64f), Hide);

            var hint = CreateText(panel.transform, "Hint",
                "↑↓ 选择记录    ←→ 切换按钮    J/A 确认    K/B 关闭", 18f, TextDim,
                TextAlignmentOptions.Center, new Vector2(0f, -410f), new Vector2(1000f, 28f),
                FontStyles.Normal, false);
            hint.raycastTarget = false;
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

            var records = MatchHistoryStore.Records;
            if (records == null || records.Count == 0)
            {
                _selectedIndex = -1;
                if (_detailText != null) _detailText.text = "暂无对战记录。\n完成一场对战后会自动保存在这里。";
                CreateEmptyRow();
                SetFocus(2);   // 空列表时默认落在"关闭"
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

            var label = CreateText(go.transform, "Text (TMP)", FormatRow(record), 19f, TextMain,
                TextAlignmentOptions.Left, Vector2.zero, new Vector2(660f, 70f),
                FontStyles.Normal, true);
            Stretch(label.rectTransform, 14f, 4f, 14f, 4f);

            _rows.Add(go);
            _rowImages.Add(img);
        }

        private void SelectRecord(int index)
        {
            var records = MatchHistoryStore.Records;
            if (records == null || index < 0 || index >= records.Count) return;

            _focus = 0;
            _selectedIndex = index;

            for (int i = 0; i < _rowImages.Count; i++)
            {
                if (_rowImages[i] == null) continue;
                _rowImages[i].color = i == index ? RowSelected : RowNormal;
            }

            if (index < _rows.Count && _rows[index] != null && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(_rows[index]);

            if (_detailText != null)
                _detailText.text = FormatDetail(records[index]);

            ScrollToSelected(index, records.Count);
        }

        // 【做什么】局外导航：↑↓ 选记录；到列表边缘后进入底部按钮；
        //   ←→ 在"清空/关闭"之间切换；J/A 确认；K/B 已由 Update 直接关闭。
        private void HandleNavigation()
        {
            var records = MatchHistoryStore.Records;
            int count = records != null ? records.Count : 0;

            int vertical = 0;
            if (MenuInput.Down(KeyCode.UpArrow, Key.UpArrow) ||
                MenuInput.Down(KeyCode.W, Key.W)) vertical = -1;
            else if (MenuInput.Down(KeyCode.DownArrow, Key.DownArrow) ||
                     MenuInput.Down(KeyCode.S, Key.S)) vertical = 1;

            int horizontal = 0;
            if (MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow) ||
                MenuInput.Down(KeyCode.A, Key.A)) horizontal = -1;
            else if (MenuInput.Down(KeyCode.RightArrow, Key.RightArrow) ||
                     MenuInput.Down(KeyCode.D, Key.D)) horizontal = 1;

            if (Time.unscaledTime >= _nextNavTime)
            {
                Vector2 nav = MenuInput.GamepadNav();
                if (vertical == 0)
                {
                    if (nav.y > 0.5f) vertical = -1;
                    else if (nav.y < -0.5f) vertical = 1;
                }
                if (horizontal == 0)
                {
                    if (nav.x < -0.5f) horizontal = -1;
                    else if (nav.x > 0.5f) horizontal = 1;
                }

                if (vertical != 0 || horizontal != 0)
                    _nextNavTime = Time.unscaledTime + 0.18f;
            }

            if (_focus == 0)
            {
                if (vertical != 0 && count > 0)
                {
                    int next = _selectedIndex + vertical;
                    if (next < 0) SetFocus(2);
                    else if (next >= count) SetFocus(1);
                    else SelectRecord(next);
                }
                return;
            }

            if (horizontal != 0)
                SetFocus(_focus == 1 ? 2 : 1);

            if (vertical != 0)
            {
                if (vertical < 0)
                {
                    if (count > 0) SelectRecord(Mathf.Clamp(_selectedIndex, 0, count - 1));
                    else SetFocus(2);
                }
                else
                {
                    SetFocus(_focus == 1 ? 2 : 1);
                }
            }

            if (MenuInput.KeyboardSubmitPressed())
            {
                if (_focus == 1) OnClearClicked();
                else Hide();
            }
        }

        private void SetFocus(int focus)
        {
            _focus = Mathf.Clamp(focus, 1, 2);
            Button button = _focus == 1 ? _clearButton : _closeButton;
            if (button != null && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(button.gameObject);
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

        private static string FormatRow(MatchStatsSnapshot record)
        {
            if (record == null) return "";

            var winner = record.GetPlayer(record.winnerId);
            string winnerText = winner != null
                ? $"P{winner.playerID + 1} {winner.fighterName} 获胜"
                : "平局";

            return $"#{record.date}\n{StageLabel(record)} · {ModeLabel(record.mode)} · {DurationLabel(record.durationSeconds)} · {winnerText}";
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
