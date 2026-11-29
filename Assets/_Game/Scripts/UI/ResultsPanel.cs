using SuperSmashLike.Core;
using SuperSmashLike.Managers;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// ResultsPanel — 结算面板（M9-D1）
// 职责：
//   1. 显示胜者 / GAME! 后的排名（1st–4th）
//   2. 显示每位玩家的本场统计（KO/伤害/连击/盾反/受身）
//   3. 冠军高亮 + 脉动效果
//   4. 再来一局 / 返回主菜单
// 架构位置：UI 层
// 数据来源：MatchManager.LastMatchStats（PlayerMatchStats 快照）
//
// 【重点】排名卡是运行时生成的 —— 不依赖场景里预先摆好的 4 张卡，
//   这样 1–4 人局都能自适应，也不需要手改 .unity 文件。
// ============================================================
namespace SuperSmashLike.UI
{
    public class ResultsPanel : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Header("Legacy Texts")]
        [SerializeField] private TMP_Text resultTitle;
        [SerializeField] private TMP_Text statsText;
        [SerializeField] private Button[] navButtons;

        [Header("Navigation")]
        [Tooltip("方向键/手柄选中的按钮高亮色")]
        [SerializeField] private Color selectionColor = new Color(1f, 0.85f, 0.2f, 1f);
        [Tooltip("手柄方向重复延迟（秒）")]
        [SerializeField] private float navRepeatDelay = 0.18f;

        [Header("M9-D1 Ranking")]
        [SerializeField] private float cardWidth = 300f;
        [SerializeField] private float cardHeight = 330f;
        [SerializeField] private float cardSpacing = 18f;
        [SerializeField] private float championPulse = 0.025f;

        #endregion

        #region 2. 运行时状态

        private int _lastWinnerId = -1;
        private MatchStatsSnapshot _snapshot;
        private string _titleOverride;
        private string _statsOverride;

        private RectTransform _rankRoot;
        private Outline _championOutline;
        private RectTransform _championCard;
        private readonly List<GameObject> _cards = new();

        private int _navIndex;
        private float _nextNavTime;
        private float _openedAt;

        private static readonly Color Gold = new(1f, 0.82f, 0.29f);
        private static readonly Color Silver = new(0.78f, 0.84f, 0.92f);
        private static readonly Color Bronze = new(0.82f, 0.53f, 0.28f);
        private static readonly Color Gray = new(0.55f, 0.58f, 0.64f);

        #endregion

        #region 3. Unity 生命周期

        private void Awake()
        {
            if (navButtons == null || navButtons.Length == 0)
                navButtons = CollectButtons();
        }

        private void OnEnable()
        {
            _openedAt = Time.unscaledTime;
            _nextNavTime = 0f;

            EnsureLayout();
            WireButtons();
            Render();
            BuildNav();

            _navIndex = FindRematchIndex();
            SelectNav(_navIndex);
            ApplyCompetitionLabels();
        }

        private void OnDisable()
        {
            ClearNavSelection();
            UnwireButtons();
            ClearCards();
        }

        private void Update()
        {
            // 冠军卡脉动：用 unscaledTime —— 结算时 Time.timeScale 通常为 0
            if (_championCard != null)
            {
                float s = 1f + Mathf.Sin(Time.unscaledTime * 3f) * championPulse;
                _championCard.localScale = Vector3.one * s;

                if (_championOutline != null)
                {
                    Color c = Gold;
                    c.a = 0.65f + 0.35f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3f));
                    _championOutline.effectColor = c;
                }
            }

            HandleNavigation();
        }

        #endregion

        #region 4. 公开 API

        // 【做什么】M9-D1 主入口：用 MatchManager 的完整快照渲染排名与统计
        public void SetResults(MatchStatsSnapshot snapshot)
        {
            _snapshot = snapshot;
            _lastWinnerId = snapshot != null ? snapshot.winnerId : -1;
            _titleOverride = null;
            _statsOverride = null;

            if (isActiveAndEnabled)
            {
                EnsureLayout();
                Render();
            }
        }

        // 【做什么】兼容旧调用：只有胜者、没有统计快照
        public void SetWinner(int winnerId)
        {
            _snapshot = null;
            _lastWinnerId = winnerId;
            _titleOverride = FormatWinner(winnerId);
            _statsOverride = "";

            if (isActiveAndEnabled)
            {
                EnsureLayout();
                Render();
            }
        }

        // 【做什么】兼容旧调用：胜者 + 每名玩家 KO 数
        public void SetStats(int winnerId, int[] koCounts, int playerCount)
        {
            _snapshot = null;
            _lastWinnerId = winnerId;
            _titleOverride = FormatWinner(winnerId);

            var sb = new System.Text.StringBuilder();
            int count = Mathf.Min(playerCount, koCounts != null ? koCounts.Length : 0);
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append("    ");
                sb.Append($"P{i + 1} KO {koCounts[i]}");
            }
            _statsOverride = sb.ToString();

            if (isActiveAndEnabled)
            {
                EnsureLayout();
                Render();
            }
        }

        // 【做什么】兼容旧调用：P1/P2 简化统计
        public void SetStats(int p1Kills, int p1Deaths, int p2Kills, int p2Deaths,
                             float durationSeconds, int winnerId)
        {
            _snapshot = null;
            _lastWinnerId = winnerId;
            _titleOverride = FormatWinner(winnerId);
            _statsOverride =
                $"P1  KO {p1Kills} / 死亡 {p1Deaths}      " +
                $"P2  KO {p2Kills} / 死亡 {p2Deaths}      " +
                $"时长 {Mathf.FloorToInt(durationSeconds / 60f):00}:{Mathf.FloorToInt(durationSeconds % 60f):00}";

            if (isActiveAndEnabled)
            {
                EnsureLayout();
                Render();
            }
        }

        // 【做什么】兼容旧调用：直接给标题/统计文本
        public void SetStats(string title, string stats)
        {
            _snapshot = null;
            _titleOverride = title;
            _statsOverride = stats;

            if (isActiveAndEnabled)
            {
                EnsureLayout();
                Render();
            }
        }

        #endregion

        #region 5. 渲染

        private void Render()
        {
            if (resultTitle == null || statsText == null) return;

            if (_snapshot != null && _snapshot.players != null && _snapshot.players.Count > 0)
            {
                resultTitle.text = FormatWinner(_snapshot.winnerId);
                resultTitle.color = _snapshot.winnerId >= 0 ? Gold : Color.white;
                resultTitle.fontSize = 58f;

                statsText.text = FormatMatchSummary(_snapshot);
                statsText.color = new Color(0.16f, 0.19f, 0.25f);   // 浅灰面板上用深色，保证对比度
                statsText.fontSize = 24f;
                statsText.alignment = TextAlignmentOptions.Center;

                if (_rankRoot != null) _rankRoot.gameObject.SetActive(true);
                BuildCards();
            }
            else
            {
                resultTitle.text = string.IsNullOrEmpty(_titleOverride)
                    ? FormatWinner(_lastWinnerId)
                    : _titleOverride;
                resultTitle.color = _lastWinnerId >= 0 ? Gold : Color.white;

                statsText.text = _statsOverride ?? "";
                statsText.color = new Color(0.16f, 0.19f, 0.25f);
                statsText.alignment = TextAlignmentOptions.Center;

                if (_rankRoot != null) _rankRoot.gameObject.SetActive(false);
                ClearCards();
            }
        }

        private static string FormatWinner(int winnerId)
        {
            return winnerId >= 0 ? $"P{winnerId + 1} 获胜！" : "平局";
        }

        private static string FormatMatchSummary(MatchStatsSnapshot snapshot)
        {
            int seconds = Mathf.Max(0, Mathf.RoundToInt(snapshot.durationSeconds));
            string mode = snapshot.mode == "Stock" ? "命数制"
                        : snapshot.mode == "Time" ? "时间制"
                        : snapshot.mode;
            string stage = string.IsNullOrEmpty(snapshot.stageName) ? "未知舞台" : snapshot.stageName;
            return $"{stage}    ·    {mode}    ·    {seconds / 60:00}:{seconds % 60:00}";
        }

        #endregion

        #region 6. 排名卡

        private void BuildCards()
        {
            ClearCards();
            if (_rankRoot == null || _snapshot == null) return;

            var players = _snapshot.players;
            float totalWidth = players.Count * cardWidth + Mathf.Max(0, players.Count - 1) * cardSpacing;
            _rankRoot.sizeDelta = new Vector2(Mathf.Max(600f, totalWidth), cardHeight + 20f);

            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                bool champion = p.playerID == _snapshot.winnerId;
                CreateCard(p, champion);
            }
        }

        private void CreateCard(PlayerMatchStats p, bool champion)
        {
            Color rankColor = RankColor(p.rank);

            var go = new GameObject($"Rank_{p.rank}_P{p.playerID + 1}",
                typeof(RectTransform), typeof(Image), typeof(Outline), typeof(VerticalLayoutGroup));
            go.transform.SetParent(_rankRoot, false);

            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(cardWidth, cardHeight);

            var bg = go.GetComponent<Image>();
            bg.color = champion
                ? new Color(0.24f, 0.19f, 0.07f, 0.96f)
                : new Color(0.08f, 0.09f, 0.12f, 0.92f);

            var outline = go.GetComponent<Outline>();
            outline.effectColor = rankColor;
            outline.effectDistance = champion ? new Vector2(4f, -4f) : new Vector2(2f, -2f);
            outline.useGraphicAlpha = false;

            var layout = go.GetComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 14, 14);
            layout.spacing = 4f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var badge = champion ? "CHAMPION" : "";
            CreateText(go.transform, "Rank", RankLabel(p.rank), 40f, rankColor,
                FontStyles.Bold, 48f);
            CreateText(go.transform, "Name", FormatName(p), 25f, Color.white,
                FontStyles.Bold, 36f);
            CreateText(go.transform, "Stats", FormatPlayerStats(p), 22f,
                new Color(0.88f, 0.91f, 0.97f), FontStyles.Normal, 132f);
            CreateText(go.transform, "Badge", badge, 20f, Gold,
                FontStyles.Bold, 26f);

            _cards.Add(go);

            if (champion)
            {
                _championCard = rt;
                _championOutline = outline;
            }
        }

        private static string FormatName(PlayerMatchStats p)
        {
            string name = string.IsNullOrEmpty(p.fighterName) ? "Fighter" : p.fighterName;
            return p.isHuman ? $"P{p.playerID + 1}  {name}" : $"P{p.playerID + 1}  {name}  CPU";
        }

        private static string FormatPlayerStats(PlayerMatchStats p)
        {
            return $"KO  {p.kills}     死亡  {p.deaths}\n" +
                   $"造成  {p.damageDealt:0}%     承受  {p.damageTaken:0}%\n" +
                   $"最大连击  {p.maxCombo}\n" +
                   $"盾反  {p.parryCount}     受身  {p.techCount}";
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

        private static Color RankColor(int rank)
        {
            return rank switch
            {
                1 => Gold,
                2 => Silver,
                3 => Bronze,
                _ => Gray,
            };
        }

        private TextMeshProUGUI CreateText(Transform parent, string name, string text,
            float fontSize, Color color, FontStyles style, float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
            go.transform.SetParent(parent, false);

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = resultTitle != null ? resultTitle.font : TMP_Settings.defaultFontAsset;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;

            var le = go.GetComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;

            return tmp;
        }

        private void ClearCards()
        {
            for (int i = 0; i < _cards.Count; i++)
                if (_cards[i] != null) Destroy(_cards[i]);
            _cards.Clear();

            _championCard = null;
            _championOutline = null;
        }

        #endregion

        #region 7. 布局与按钮

        // 【做什么】把旧标题/统计/按钮挪开，为 4 张排名卡腾出中间区域
        private void EnsureLayout()
        {
            if (resultTitle != null)
                resultTitle.rectTransform.anchoredPosition = new Vector2(0f, 360f);

            if (statsText != null)
            {
                statsText.rectTransform.anchoredPosition = new Vector2(0f, 255f);
                statsText.rectTransform.sizeDelta = new Vector2(1200f, 50f);
            }

            if (_rankRoot == null)
            {
                var go = new GameObject("RankRoot",
                    typeof(RectTransform), typeof(HorizontalLayoutGroup));
                go.transform.SetParent(transform, false);

                _rankRoot = go.GetComponent<RectTransform>();
                _rankRoot.anchorMin = new Vector2(0.5f, 0.5f);
                _rankRoot.anchorMax = new Vector2(0.5f, 0.5f);
                _rankRoot.pivot = new Vector2(0.5f, 0.5f);
                _rankRoot.anchoredPosition = new Vector2(0f, -10f);
                _rankRoot.sizeDelta = new Vector2(1300f, cardHeight + 20f);

                var h = go.GetComponent<HorizontalLayoutGroup>();
                h.childAlignment = TextAnchor.MiddleCenter;
                h.spacing = cardSpacing;
                h.childControlWidth = false;
                h.childControlHeight = false;
                h.childForceExpandWidth = false;
                h.childForceExpandHeight = false;
            }

            // 按钮下移，避免和排名卡重叠；按文本区分左右
            if (navButtons != null)
            {
                foreach (var b in navButtons)
                {
                    if (b == null) continue;
                    var rt = b.GetComponent<RectTransform>();
                    if (rt == null) continue;

                    bool isRematch = IsRematchButton(b);
                    rt.anchoredPosition = new Vector2(isRematch ? -170f : 170f, -340f);
                }
            }
        }

        private void WireButtons()
        {
            if (navButtons == null) return;

            foreach (var b in navButtons)
            {
                if (b == null) continue;
                b.onClick.RemoveListener(OnRematch);
                b.onClick.RemoveListener(OnReturnToTitle);

                if (IsRematchButton(b)) b.onClick.AddListener(OnRematch);
                else b.onClick.AddListener(OnReturnToTitle);
            }
        }

        private void UnwireButtons()
        {
            if (navButtons == null) return;

            foreach (var b in navButtons)
            {
                if (b == null) continue;
                b.onClick.RemoveListener(OnRematch);
                b.onClick.RemoveListener(OnReturnToTitle);
            }
        }

        private static bool IsRematchButton(Button b)
        {
            var label = b.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return false;
            string t = label.text ?? "";
            return t.Contains("再来") || t.Contains("重赛") || t.Contains("Rematch");
        }

        private Button[] CollectButtons()
        {
            var all = GetComponentsInChildren<Button>(true);
            var list = new List<Button>();
            foreach (var b in all)
            {
                if (b == null) continue;
                list.Add(b);
            }
            return list.ToArray();
        }

        #region 8. 结算菜单导航

        // 【做什么】结算按钮统一接管方向键/手柄导航：
        //   左右或上下切换，J / 小键盘1 / 手柄 A 确认，K / Esc / 手柄 B 返回标题。
        private void HandleNavigation()
        {
            if (navButtons == null || navButtons.Length == 0) return;
            if (Time.unscaledTime < _openedAt + 0.15f) return;

            // 【M20·剧情】赛事独占页（剧情 / 路线图）盖在结算页上时，结算页必须让出按键。
            //   【为什么必须管】剧情页和结算页是两个各自轮询键盘的组件，
            //   谁都没拦谁 → 玩家按 J 推进台词的同时，结算页也判到 J，
            //   可能顺手触发「继续赛事」或「返回标题」，把赛事推进两次 / 直接退出。
            //   CompetitionPanelBase.BlocksInput 是工程既有的"独占页占用输入"判据，
            //   TitlePanel / MainMenuPanel 早就用了，结算页漏掉了。
            if (CompetitionPanelBase.BlocksInput) return;

            int dir = 0;

            if (MenuInput.LeftPressed() || MenuInput.UpPressed())
                dir = -1;
            else if (MenuInput.RightPressed() || MenuInput.DownPressed())
                dir = 1;

            if (dir == 0 && Time.unscaledTime >= _nextNavTime)
            {
                Vector2 nav = MenuInput.GamepadNav();
                if (nav.x > 0.5f || nav.y < -0.5f) dir = 1;
                else if (nav.x < -0.5f || nav.y > 0.5f) dir = -1;
            }

            if (dir != 0)
            {
                _navIndex = (_navIndex + dir + navButtons.Length) % navButtons.Length;
                SelectNav(_navIndex);
                _nextNavTime = Time.unscaledTime + navRepeatDelay;
                return;
            }

            if (MenuInput.KeyboardSubmitPressed())
            {
                var button = navButtons[_navIndex];
                if (button != null && button.interactable)
                    button.onClick.Invoke();
                return;
            }

            if (MenuInput.CancelPressed())
                OnReturnToTitle();
        }
        private void BuildNav()
        {
            if (navButtons == null) return;

            for (int i = 0; i < navButtons.Length; i++)
            {
                var b = navButtons[i];
                if (b == null) continue;

                // 由本脚本统一处理方向，避免 EventSystem 自动导航与手写导航双重移动。
                var nav = b.navigation;
                nav.mode = Navigation.Mode.None;
                b.navigation = nav;

                var colors = b.colors;
                colors.selectedColor = selectionColor;
                colors.highlightedColor = selectionColor;
                colors.pressedColor = selectionColor * 0.82f;
                colors.colorMultiplier = 1f;
                colors.fadeDuration = 0.05f;
                b.colors = colors;
            }
        }

        private int FindRematchIndex()
        {
            if (navButtons == null) return 0;

            for (int i = 0; i < navButtons.Length; i++)
            {
                var b = navButtons[i];
                if (b != null && IsRematchButton(b)) return i;
            }

            return 0;
        }

        private void SelectNav(int index)
        {
            if (navButtons == null || navButtons.Length == 0) return;

            _navIndex = Mathf.Clamp(index, 0, navButtons.Length - 1);
            var button = navButtons[_navIndex];
            if (button == null) return;

            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(button.gameObject);
        }

        private void ClearNavSelection()
        {
            if (EventSystem.current == null || navButtons == null) return;

            var selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null) return;

            for (int i = 0; i < navButtons.Length; i++)
            {
                if (navButtons[i] != null && navButtons[i].gameObject == selected)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                    return;
                }
            }
        }

        #endregion

        private void OnRematch()
        {
            // 【M11】赛事进行中：点主按钮 = 继续赛事流程（推进下一场 / 收尾）
            var cm = Core.CompetitionManager.Instance;
            if (cm != null && cm.IsActive)
            {
                cm.ContinueFromResult();
                return;
            }

            // 【M23·R1】赛事已收尾但玩家是在冒险里打的：再来一局应该"重开这一局冒险"，
            //   而不是掉进普通对战（GameManager.Rematch）。
            //   【为什么会走到这里】FinishCompetition 会把 Mode 归 None 并回主菜单，
            //   此后 Instance 仍在但 IsActive=false；旧代码在这里直接落到普通 Rematch。
            //   【判据】用"上一局是不是冒险"而不是 IsActive —— 赛事已经结束了。
            if (cm != null && cm.RestartArcadeAfterFinish())
                return;

            if (GameManager.Instance != null)
                GameManager.Instance.Rematch();
        }

        // 【做什么】赛事模式下改写按钮文案：
        //   主按钮 = 继续赛事，次按钮 = 退出赛事
        private void ApplyCompetitionLabels()
        {
            var cm = Core.CompetitionManager.Instance;
            if (cm == null || !cm.IsActive)
            {
                if (_statsOverride != null) return;
                return;
            }

            if (navButtons == null) return;
            foreach (var b in navButtons)
            {
                if (b == null) continue;
                var label = b.GetComponentInChildren<TMP_Text>(true);
                if (label == null) continue;
                label.text = IsRematchButton(b) ? "继续赛事" : "退出赛事";
            }
        }

        private void OnReturnToTitle()
        {
            // 【M11】赛事进行中：退出 = 中止赛事，回标题
            var cm = Core.CompetitionManager.Instance;
            if (cm != null && cm.IsActive)
            {
                cm.Abort();
                return;
            }

            if (GameManager.Instance != null)
                GameManager.Instance.ReturnToTitle();
        }

        #endregion
    }
}
