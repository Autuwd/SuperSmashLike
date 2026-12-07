using System.Collections.Generic;
using System.Text;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// CareerPanel — 个人中心：角色信息 + 奖杯成就（Q29，2026-12-05）
// ------------------------------------------------------------
// 【主人要求（清单 Q29）】
//   1. 角色信息界面：每个角色的**胜率 / 场次 / 历史对局**；
//   2. 成就奖杯（金/银/铜）：
//      · 未解锁 → **奖杯剪影 + 问号占位**，相关信息隐藏；
//      · 已解锁 → 显示奖杯 + **获得方式**；
//   3. **点击奖杯弹出子界面**：显示金银铜三色奖杯及各自信息。
//
// 【U08/U09/U21 修复（2026-12-05 第二轮）】
//   · U08 乱码：旧实现用 TMP_Settings.defaultFontAsset（英文 SDF，无中文字形）→ 中文全是方框。
//     改为 ResolveFont() 从场景里已有的 TMP 文本反查工程主字体（MSYH）。
//   · U08 关不掉 / U09 选不中：旧实现完全没有导航逻辑（只靠 UGUI onClick，
//     而工程全局 sendNavigationEvents=false）。新增完整的两级导航：
//     页签（←→）→ 内容（↑↓/奖杯卡片）→ 关闭按钮，确认/返回键走 MenuInput。
//   · U21 布局重叠：统计卡与按钮区、内容区与关闭按钮重新按"高度+间距"排布。
// ============================================================
namespace SuperSmashLike.UI
{
    public class CareerPanel : MonoBehaviour
    {
        private enum Tab { Characters = 0, Trophies = 1 }

        // 焦点层级：0=页签行  1=内容区  2=关闭按钮  3=奖杯子界面
        private const int FocusTabs = 0;
        private const int FocusContent = 1;
        private const int FocusClose = 2;
        private const int FocusDetail = 3;

        private Tab _tab = Tab.Characters;
        private RectTransform _content;
        private TMP_Text _tabTitle;
        private TMP_FontAsset _font;
        private Canvas _canvas;

        private readonly List<Button> _tabs = new();
        private readonly List<Button> _trophyCards = new();
        private Button _closeBtn;

        private int _focus = FocusTabs;
        private int _tabIndex;
        private int _cardIndex;

        private GameObject _trophyDetail;   // 奖杯子界面
        private TMP_Text _trophyDetailTitle;
        private TMP_Text _trophyDetailBody;
        private Button _detailBackBtn;
        private readonly List<Trophy> _currentTrophies = new();

        // 三色
        private static readonly Color Gold = new Color(1f, 0.82f, 0.25f, 1f);
        private static readonly Color Silver = new Color(0.80f, 0.82f, 0.86f, 1f);
        private static readonly Color Bronze = new Color(0.85f, 0.58f, 0.33f, 1f);
        private static readonly Color Locked = new Color(0.28f, 0.28f, 0.32f, 1f);
        private static readonly Color PanelBg = new Color(0.10f, 0.09f, 0.08f, 0.96f);
        private static readonly Color TabIdle = new Color(0.30f, 0.30f, 0.34f, 1f);
        private static readonly Color SelectedRing = new Color(1f, 0.85f, 0.20f, 1f);

        // 【做什么】是否正在显示（供 MainMenuPanel 拦截输入，避免同帧两层都吃按键）
        public static bool IsOpen => _instance != null;
        private static CareerPanel _instance;

        public static void Show()
        {
            foreach (var old in FindObjectsOfType<CareerPanel>(true))
                if (old != null) Destroy(old.gameObject);

            var go = new GameObject("CareerPanel");
            go.AddComponent<CareerPanel>();
        }

        private void Awake()
        {
            _instance = this;
            BuildUi();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        // ============================================================
        // 外壳
        // ============================================================
        private void BuildUi()
        {
            _canvas = GetComponent<Canvas>();
            if (_canvas == null) _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 5200;
            if (GetComponent<CanvasScaler>() == null)
            {
                var cs = gameObject.AddComponent<CanvasScaler>();
                cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                cs.referenceResolution = new Vector2(1920f, 1080f);
                cs.matchWidthOrHeight = 0.5f;
            }
            if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();
            if (FindObjectOfType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                DontDestroyOnLoad(es);
            }

            // 全屏底
            var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(transform, false);
            var brt = bg.GetComponent<RectTransform>();
            brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one;
            brt.offsetMin = Vector2.zero; brt.offsetMax = Vector2.zero;
            var bimg = bg.GetComponent<Image>();
            // 【U08 视觉】必须**不透明**：旧值 0.92 会让主菜单的「开始游戏/设置/退出游戏」
            //   透上来，与生涯表格文字叠在一起，看着像"乱码"（实测截图确认）。
            bimg.color = new Color(0.045f, 0.042f, 0.038f, 1f);
            bimg.raycastTarget = true;

            // 【U08 根因】这里原来是 TMP_Settings.defaultFontAsset（英文 SDF）→ 中文全变方框
            _font = ResolveFont();

            // 标题（必须挂在 transform 上：NewText 默认挂到 _content，会被内容区坐标系带偏）
            _tabTitle = NewText("标题", "个人中心 · 角色生涯", 46f, Color.white,
                new Vector2(0f, 452f), new Vector2(1200f, 60f), FontStyles.Bold);
            _tabTitle.transform.SetParent(transform, false);
            _tabTitle.rectTransform.anchorMin = _tabTitle.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _tabTitle.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _tabTitle.rectTransform.anchoredPosition = new Vector2(0f, 452f);
            _tabTitle.rectTransform.sizeDelta = new Vector2(1200f, 60f);

            // 两个页签
            MakeTab("角色生涯", Tab.Characters, -160f);
            MakeTab("奖杯成就", Tab.Trophies, 160f);

            // 内容区（上界 320 → 下界 -300 之间，给关闭按钮留出空间）
            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(transform, false);
            _content = contentGo.GetComponent<RectTransform>();
            _content.anchorMin = _content.anchorMax = new Vector2(0.5f, 0.5f);
            _content.pivot = new Vector2(0.5f, 0.5f);
            _content.sizeDelta = new Vector2(1560f, 620f);
            _content.anchoredPosition = new Vector2(0f, 10f);

            // 关闭按钮（U21：下移到 -398，与内容区下缘 -300 之间留 36px）
            _closeBtn = MakeButton("关闭", new Vector2(0f, -398f), new Vector2(280f, 68f), () =>
            {
                HideTrophyDetail();
                Destroy(gameObject);
            });
            _closeBtn.name = "CloseBtn";
            _closeBtn.transform.SetParent(transform, false);

            RenderAll();
            SetFocus(FocusTabs);
        }

        private void MakeTab(string label, Tab tab, float x)
        {
            var b = MakeButton(label, new Vector2(x, 368f), new Vector2(300f, 66f), () =>
            {
                _tab = tab;
                _tabIndex = (int)tab;
                HideTrophyDetail();
                RenderAll();
                SetFocus(FocusContent);   // 点页签 → 焦点落到内容区
            });
            b.name = "Tab_" + tab;
            _tabs.Add(b);
        }

        // ============================================================
        // 导航（U09 的核心修复：旧实现完全没有导航）
        // ============================================================
        private void Update()
        {
            // 子界面打开时，全部输入归子界面
            if (_trophyDetail != null) { HandleDetailInput(); return; }

            if (MenuInput.CancelPressed())
            {
                Destroy(gameObject);   // U08：K/Esc/手柄B 一律能关
                return;
            }

            Vector2 nav = MenuInput.GamepadNavRepeat(MenuInput.NavInitialDelay, "career");
            int dx = 0, dy = 0;
            if (MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow) || MenuInput.Down(KeyCode.A, Key.A)) dx = -1;
            else if (MenuInput.Down(KeyCode.RightArrow, Key.RightArrow) || MenuInput.Down(KeyCode.D, Key.D)) dx = 1;
            else if (MenuInput.Down(KeyCode.UpArrow, Key.UpArrow) || MenuInput.Down(KeyCode.W, Key.W)) dy = 1;
            else if (MenuInput.Down(KeyCode.DownArrow, Key.DownArrow) || MenuInput.Down(KeyCode.S, Key.S)) dy = -1;
            else if (nav.x < -0.5f) dx = -1;
            else if (nav.x > 0.5f) dx = 1;
            else if (nav.y > 0.5f) dy = 1;
            else if (nav.y < -0.5f) dy = -1;

            if (dx != 0)
            {
                if (_focus == FocusTabs)
                {
                    _tabIndex = (_tabIndex + dx + _tabs.Count) % _tabs.Count;
                    _tab = (Tab)_tabIndex;
                    HideTrophyDetail();
                    RenderAll();
                    SetFocus(FocusTabs);
                }
                else if (_focus == FocusContent && _tab == Tab.Trophies && _trophyCards.Count > 0)
                {
                    // 奖杯 3 列网格：左右移动一格
                    _cardIndex = Mathf.Clamp(_cardIndex + dx, 0, _trophyCards.Count - 1);
                    SetFocus(FocusContent);
                }
            }

            if (dy != 0)
            {
                if (_focus == FocusTabs && dy < 0) SetFocus(FocusContent);
                else if (_focus == FocusContent)
                {
                    if (_tab == Tab.Trophies && _trophyCards.Count > 3 && dy != 0)
                    {
                        // 3 列 × 2 行：上下跨行
                        int next = _cardIndex + (dy > 0 ? 3 : -3);
                        if (next >= 0 && next < _trophyCards.Count) _cardIndex = next;
                        else if (dy < 0) SetFocus(FocusClose);   // 已在末行再往下 → 关闭按钮
                        SetFocus(FocusContent);
                    }
                    else if (dy < 0) SetFocus(FocusClose);
                    else SetFocus(FocusTabs);
                }
                else if (_focus == FocusClose && dy > 0) SetFocus(FocusContent);
            }

            if (MenuInput.SubmitPressed())
            {
                if (_focus == FocusTabs && _tabIndex >= 0 && _tabIndex < _tabs.Count)
                {
                    // 在页签上按确认 = 切到该页并进入内容区
                    _tab = (Tab)_tabIndex;
                    HideTrophyDetail();
                    RenderAll();
                    SetFocus(FocusContent);
                }
                else if (_focus == FocusContent)
                {
                    if (_tab == Tab.Trophies && _cardIndex >= 0 && _cardIndex < _currentTrophies.Count)
                        ShowTrophyDetail(_currentTrophies[_cardIndex]);
                }
                else if (_focus == FocusClose)
                {
                    HideTrophyDetail();
                    Destroy(gameObject);
                }
            }
        }

        private void HandleDetailInput()
        {
            if (MenuInput.CancelPressed())
            {
                HideTrophyDetail();
                SetFocus(FocusContent);
                return;
            }
            if (MenuInput.SubmitPressed()) HideTrophyDetail();
        }

        private void SetFocus(int level)
        {
            _focus = level;

            // 页签高亮：选中页签金色，当前焦点所在行再额外描边
            for (int i = 0; i < _tabs.Count; i++)
            {
                var img = _tabs[i].targetGraphic as Image;
                if (img != null)
                    img.color = (i == (int)_tab) ? Gold : TabIdle;
            }

            // 奖杯卡片描边
            for (int i = 0; i < _trophyCards.Count; i++)
            {
                var img = _trophyCards[i].targetGraphic as Image;
                if (img == null) continue;
                bool on = level == FocusContent && i == _cardIndex;
                img.color = on ? new Color(0.24f, 0.20f, 0.10f, 0.98f) : PanelBg;
            }

            // 关闭按钮高亮
            if (_closeBtn != null)
            {
                var img = _closeBtn.targetGraphic as Image;
                if (img != null) img.color = level == FocusClose
                    ? SelectedRing
                    : new Color(0.34f, 0.32f, 0.30f, 1f);
            }

            // 把 UGUI 选中态也指过去（鼠标 + 视觉一致）
            if (EventSystem.current != null)
            {
                GameObject target = null;
                if (level == FocusTabs && _tabIndex >= 0 && _tabIndex < _tabs.Count) target = _tabs[_tabIndex].gameObject;
                else if (level == FocusContent && _tab == Tab.Trophies && _cardIndex >= 0 && _cardIndex < _trophyCards.Count)
                    target = _trophyCards[_cardIndex].gameObject;
                else if (level == FocusClose && _closeBtn != null) target = _closeBtn.gameObject;
                EventSystem.current.SetSelectedGameObject(target);
            }
        }

        // ============================================================
        // 渲染
        // ============================================================
        private void RenderAll()
        {
            // 页签配色统一交给 SetFocus（它同时管"当前页 vs 当前焦点"两件事）
            _tabIndex = Mathf.Clamp(_tabIndex, 0, Mathf.Max(0, _tabs.Count - 1));
            _tab = (Tab)_tabIndex;

            for (int i = 0; i < _tabs.Count; i++)
            {
                var img = _tabs[i].targetGraphic as Image;
                if (img != null) img.color = (i == (int)_tab) ? Gold : TabIdle;
            }

            ClearChildren(_content);
            _trophyCards.Clear();
            _currentTrophies.Clear();
            _cardIndex = 0;

            if (_tab == Tab.Characters) RenderCharacters();
            else RenderTrophies();

            // 标题随页签变化（U13：标题居中、文案明确）
            if (_tabTitle != null)
                _tabTitle.text = _tab == Tab.Characters ? "个人中心 · 角色生涯" : "个人中心 · 奖杯成就";
        }

        private void RenderCharacters()
        {
            var summary = MatchHistoryStore.BuildSummary();
            var recs = MatchHistoryStore.Records;

            // 【U21 布局重排】内容区 620 高（+320 → -300），从上往下按"行高 + 间隙"排，
            //   把概览/表头/角色行/最近对局全部压在内容区内，不再与关闭按钮打架。
            // 概览
            string head =
                $"总对局  {summary.totalMatches} 场" +
                $"     人类胜场  {summary.humanWins}" +
                $"     总胜率  {summary.humanWinRate * 100f:F1}%";
            NewText("Overview", head, 28f, new Color(0.92f, 0.90f, 0.85f),
                new Vector2(0f, 268f), new Vector2(1480f, 44f), FontStyles.Bold);

            // 角色表头
            NewText("Head", "角色                  场次        胜场        胜率", 24f,
                new Color(0.70f, 0.68f, 0.64f), new Vector2(0f, 218f),
                new Vector2(1400f, 36f), FontStyles.Normal);

            // 角色列表（按场次降序，最多 5 行；再多就交给"最近对局"区）
            int rowY = 172;
            int shown = 0;
            foreach (var u in summary.characterUsage)
            {
                if (shown >= 5) break;

                string line = $"{PadRight(u.fighterName, 14)}  {u.uses,6}    {u.wins,6}    {u.WinRate * 100f,6:F1}%";
                NewText("Row" + shown, line, 24f, Color.white,
                    new Vector2(0f, rowY), new Vector2(1400f, 34f), FontStyles.Normal);

                rowY -= 40;
                shown++;
            }

            if (shown == 0)
            {
                NewText("Empty", "还没有对局记录 —— 打一局后会在这里出现角色数据。", 24f,
                    new Color(0.65f, 0.63f, 0.60f), new Vector2(0f, 150f),
                    new Vector2(1400f, 40f), FontStyles.Normal);
                rowY = 100;
            }

            // 最近对局（Q29 的"历史对局"）
            NewText("RecentTitle", "最近对局", 26f, Gold,
                new Vector2(0f, rowY - 16f), new Vector2(1400f, 34f), FontStyles.Bold);

            int recentY = rowY - 58;
            int recentShown = 0;
            for (int i = 0; i < recs.Count && recentShown < 4; i++)
            {
                var r = recs[i];
                if (r == null) continue;

                var w = r.GetPlayer(r.winnerId);
                string win = w != null ? $"P{w.playerID + 1} {w.fighterName} 胜" : "平局";
                string line = $"{r.date}   {StageLabel(r)}   {ModeLabel(r.mode)}   {win}";

                NewText("Recent" + recentShown, line, 21f, new Color(0.82f, 0.80f, 0.76f),
                    new Vector2(0f, recentY), new Vector2(1400f, 30f), FontStyles.Normal);

                recentY -= 34;
                recentShown++;
            }

            // 底部提示（告诉玩家怎么退出 —— U08 的"关不掉"体感修复）
            NewText("Hint", "K / Esc / 手柄B 返回    A / J 确认", 20f,
                new Color(0.60f, 0.58f, 0.55f), new Vector2(0f, -272f),
                new Vector2(1400f, 30f), FontStyles.Normal);
        }

        // 【U15】枚举值不能直接当 UI 文案：Stock/Time 要翻成中文
        private static string ModeLabel(string mode)
        {
            if (string.IsNullOrEmpty(mode)) return "—";
            switch (mode)
            {
                case "Stock": return "命数制";
                case "Time": return "时间制";
                default: return mode;
            }
        }

        private static string StageLabel(MatchStatsSnapshot r)
            => r != null && !string.IsNullOrEmpty(r.stageName) ? r.stageName : "—";


        // ============================================================
        // Q29：奖杯成就
        // ============================================================
        private class Trophy
        {
            public string id;
            public string title;
            public string howTo;        // 获得方式
            public Color color;
            public bool unlocked;
            public int progress;        // 0..100
            public string progressText;
        }

        private List<Trophy> BuildTrophies()
        {
            var summary = MatchHistoryStore.BuildSummary();
            int matches = summary.totalMatches;
            int wins = summary.humanWins;
            int chars = summary.characterUsage.Count;

            int maxUses = 0;
            foreach (var u in summary.characterUsage) if (u.uses > maxUses) maxUses = u.uses;

            var list = new List<Trophy>
            {
                new Trophy
                {
                    id = "gold_first_win", title = "首胜之杯", color = Gold,
                    howTo = "赢得你的第一场对战",
                    unlocked = wins >= 1, progress = Mathf.Clamp(wins * 100, 0, 100),
                    progressText = $"{Mathf.Min(wins, 1)}/1",
                },
                new Trophy
                {
                    id = "gold_ten_wins", title = "十胜之杯", color = Gold,
                    howTo = "累计赢得 10 场对战",
                    unlocked = wins >= 10, progress = Mathf.Clamp(wins * 10, 0, 100),
                    progressText = $"{wins}/10",
                },
                new Trophy
                {
                    id = "silver_veteran", title = "百战之杯", color = Silver,
                    howTo = "累计完成 30 场对战",
                    unlocked = matches >= 30, progress = Mathf.Clamp(matches * 100 / 30, 0, 100),
                    progressText = $"{matches}/30",
                },
                new Trophy
                {
                    id = "silver_allrounder", title = "全能之杯", color = Silver,
                    howTo = "使用过全部 6 名角色",
                    unlocked = chars >= 6, progress = Mathf.Clamp(chars * 100 / 6, 0, 100),
                    progressText = $"{chars}/6",
                },
                new Trophy
                {
                    id = "bronze_explorer", title = "见习之杯", color = Bronze,
                    howTo = "完成第一场对战",
                    unlocked = matches >= 1, progress = Mathf.Clamp(matches * 100, 0, 100),
                    progressText = $"{Mathf.Min(matches, 1)}/1",
                },
                new Trophy
                {
                    id = "bronze_loyal", title = "专精之杯", color = Bronze,
                    howTo = "同一角色使用满 10 场",
                    unlocked = maxUses >= 10, progress = Mathf.Clamp(maxUses * 10, 0, 100),
                    progressText = $"{maxUses}/10",
                },
            };

            return list;
        }

        private void RenderTrophies()
        {
            var trophies = BuildTrophies();
            _currentTrophies.Clear();
            _currentTrophies.AddRange(trophies);

            NewText("Hint", "未解锁的奖杯显示为剪影 + 问号；已解锁显示获得方式。A / 点击奖杯查看详情",
                22f, new Color(0.68f, 0.66f, 0.62f), new Vector2(0f, 258f),
                new Vector2(1480f, 40f), FontStyles.Normal);

            // 3 列 × 2 行（内容区 620 高，卡片 190 + 行距 30 → 两行共 410，放得下）
            int cols = 3;
            float startX = -460f;
            float startY = 140f;
            for (int i = 0; i < trophies.Count; i++)
            {
                var t = trophies[i];
                int c = i % cols;
                int r = i / cols;

                float x = startX + c * 460f;
                float y = startY - r * 225f;

                MakeTrophyCard(t, new Vector2(x, y));
            }

            NewText("Hint2", "←→ 选奖杯    ↑↓ 换行    A 查看详情    K / Esc / 手柄B 返回", 20f,
                new Color(0.60f, 0.58f, 0.55f), new Vector2(0f, -278f),
                new Vector2(1400f, 30f), FontStyles.Normal);
        }

        private void MakeTrophyCard(Trophy t, Vector2 pos)
        {
            var card = new GameObject("Trophy_" + t.id, typeof(RectTransform), typeof(Image), typeof(Button));
            card.transform.SetParent(_content, false);
            var rt = card.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(400f, 190f);

            var img = card.GetComponent<Image>();
            img.color = PanelBg;
            img.raycastTarget = true;

            var btn = card.GetComponent<Button>();
            btn.targetGraphic = img;
            int captured = _trophyCards.Count;
            btn.onClick.AddListener(() =>
            {
                _cardIndex = captured;
                SetFocus(FocusContent);
                ShowTrophyDetail(t);
            });
            _trophyCards.Add(btn);

            // 奖杯图形（代码拼接：杯身梯形 + 底座 + 双耳）
            Color tint = t.unlocked ? t.color : Locked;
            MakeTrophyShape(card.transform, tint, t.unlocked, new Vector2(-120f, 18f));

            // 标题 / 信息
            string titleText = t.unlocked ? t.title : "？？？";
            NewText_Into(card.transform, "Title", titleText, 26f,
                t.unlocked ? t.color : new Color(0.55f, 0.55f, 0.58f),
                new Vector2(60f, 48f), new Vector2(240f, 34f), FontStyles.Bold);

            string body = t.unlocked
                ? t.howTo
                : $"未解锁  {t.progressText}";
            NewText_Into(card.transform, "Body", body, 20f,
                new Color(0.78f, 0.76f, 0.72f),
                new Vector2(60f, 4f), new Vector2(250f, 52f), FontStyles.Normal);

            // 进度条（未解锁时给百分比，已解锁时不显示）
            if (!t.unlocked)
            {
                var barBg = new GameObject("BarBg", typeof(RectTransform), typeof(Image));
                barBg.transform.SetParent(card.transform, false);
                var brt = barBg.GetComponent<RectTransform>();
                brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f);
                brt.pivot = new Vector2(0.5f, 0.5f);
                brt.anchoredPosition = new Vector2(60f, -56f);
                brt.sizeDelta = new Vector2(240f, 10f);
                barBg.GetComponent<Image>().color = new Color(0.20f, 0.20f, 0.24f, 1f);

                var fill = new GameObject("BarFill", typeof(RectTransform), typeof(Image));
                fill.transform.SetParent(barBg.transform, false);
                var frt = fill.GetComponent<RectTransform>();
                frt.anchorMin = new Vector2(0f, 0f);
                frt.anchorMax = new Vector2(Mathf.Clamp01(t.progress / 100f), 1f);
                frt.offsetMin = Vector2.zero;
                frt.offsetMax = Vector2.zero;
                fill.GetComponent<Image>().color = t.color;
            }
        }

        /// <summary>用矩形拼一个简笔奖杯（不依赖美术资源）。</summary>
        private void MakeTrophyShape(Transform parent, Color color, bool unlocked, Vector2 pos)
        {
            var root = new GameObject("TrophyShape", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            var rt = root.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(140f, 160f);

            // 杯身（上宽下窄：用一个矩形 + 底部窄矩形近似）
            AddBar(root.transform, color, new Vector2(0f, 24f), new Vector2(96f, 74f));
            AddBar(root.transform, color, new Vector2(0f, -22f), new Vector2(46f, 22f));
            // 底座
            AddBar(root.transform, color, new Vector2(0f, -46f), new Vector2(78f, 12f));
            // 双耳
            AddBar(root.transform, color, new Vector2(-56f, 36f), new Vector2(14f, 40f));
            AddBar(root.transform, color, new Vector2(56f, 36f), new Vector2(14f, 40f));

            // 未解锁：叠一个问号（剪影效果）
            if (!unlocked)
            {
                NewText_Into(root.transform, "Question", "?", 60f,
                    new Color(0.62f, 0.62f, 0.66f), new Vector2(0f, 24f),
                    new Vector2(80f, 80f), FontStyles.Bold);
            }
        }

        private void AddBar(Transform parent, Color color, Vector2 pos, Vector2 size)
        {
            var go = new GameObject("Bar", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        // ============================================================
        // 奖杯子界面（点击奖杯弹出）
        // ============================================================
        private void ShowTrophyDetail(Trophy t)
        {
            HideTrophyDetail();

            _trophyDetail = new GameObject("TrophyDetail", typeof(RectTransform), typeof(Image));
            _trophyDetail.transform.SetParent(transform, false);
            var rt = _trophyDetail.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(760f, 560f);

            var bg = _trophyDetail.GetComponent<Image>();
            bg.color = new Color(0.08f, 0.08f, 0.10f, 0.98f);
            bg.raycastTarget = true;

            // 大号奖杯
            MakeTrophyShape(_trophyDetail.transform, t.unlocked ? t.color : Locked,
                t.unlocked, new Vector2(0f, 120f));

            string title = t.unlocked ? t.title : "未解锁的奖杯";
            _trophyDetailTitle = NewText_Into(_trophyDetail.transform, "T", title, 40f,
                t.unlocked ? t.color : new Color(0.60f, 0.60f, 0.64f),
                new Vector2(0f, 10f), new Vector2(700f, 56f), FontStyles.Bold);

            string body = t.unlocked
                ? $"获得方式：{t.howTo}\n\n品级：{(t.color == Gold ? "金" : t.color == Silver ? "银" : "铜")}"
                : $"尚未解锁\n\n解锁条件：{t.howTo}\n当前进度：{t.progressText}（{t.progress}%）";
            _trophyDetailBody = NewText_Into(_trophyDetail.transform, "B", body, 24f,
                new Color(0.85f, 0.83f, 0.80f), new Vector2(0f, -110f),
                new Vector2(700f, 180f), FontStyles.Normal);

            // 关闭子界面（U09：做成可导航的按钮，并记录引用供键盘/手柄触发）
            _detailBackBtn = MakeButton("返回", Vector2.zero, new Vector2(240f, 60f), () =>
            {
                HideTrophyDetail();
                SetFocus(FocusContent);
            });
            _detailBackBtn.transform.SetParent(_trophyDetail.transform, false);
            var crt = _detailBackBtn.GetComponent<RectTransform>();
            crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.pivot = new Vector2(0.5f, 0.5f);
            crt.anchoredPosition = new Vector2(0f, -225f);
            crt.sizeDelta = new Vector2(240f, 60f);

            _focus = FocusDetail;
        }

        private void HideTrophyDetail()
        {
            if (_trophyDetail != null)
            {
                Destroy(_trophyDetail);
                _trophyDetail = null;
            }
        }

        // 【U08 根因修复】取"工程主字体"（含中文字形），而不是 TMP_Settings.defaultFontAsset。
        //   理由：默认字体是英文 SDF → 所有中文渲染成方框（主人看到的"乱码"就是这个）。
        // 【实测数据（2026-12-05）】
        //   LiberationSans SDF  hasChinese=False glyphs=250   ← TMP 默认，中文全方框
        //   MSYH_Dynamic SDF    hasChinese=True  glyphs=876   ← 工程主字体，正确
        //   Grenze-SemiBold SDF hasChinese=False              ← 英文标题字体
        // 【为什么先按名字找】场景里现存 TMP 文本的第一顺位可能是英文标题字体，
        //   只靠"第一个有中文的"会受遍历顺序影响；先按名字锚定 MSYH 最稳。
        private static TMP_FontAsset ResolveFont()
        {
            // 1) 已加载的 TMP 字体里挑 MSYH / 含"角"字形的
            TMP_FontAsset chinese = null;
            foreach (var t in FindObjectsOfType<TMP_Text>(true))
            {
                if (t == null || t.font == null) continue;
                var f = t.font;
                if (f.name.IndexOf("MSYH", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return f;
                if (chinese == null && f.HasCharacter(0x89D2)) chinese = f;   // 0x89D2 = '角'
            }
            if (chinese != null) return chinese;

            // 2) 已加载到内存的全部 TMP 字体资产里按名字找（Resources.FindObjectsOfTypeAll
            //    能覆盖场景没引用但已被加载的资产，例如工程主字体只被某个 Prefab 引用过）
            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (f == null) continue;
                if (f.name.IndexOf("MSYH", System.StringComparison.OrdinalIgnoreCase) >= 0
                    && f.HasCharacter(0x89D2))
                    return f;
            }

            // 3) 兜底：TMP 默认字体（会显示方框，但不会崩）
            return TMP_Settings.defaultFontAsset;
        }

        // ============================================================
        // UI 小工具
        // ============================================================
        private TMP_Text NewText(string name, string text, float size, Color color,
            Vector2 pos, Vector2 sizeDelta, FontStyles style)
            => NewText_Into(_content, name, text, size, color, pos, sizeDelta, style);

        private TMP_Text NewText_Into(Transform parent, string name, string text, float size,
            Color color, Vector2 pos, Vector2 sizeDelta, FontStyles style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;

            var t = go.GetComponent<TextMeshProUGUI>();
            if (_font != null) t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = style;
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            t.enableWordWrapping = false;
            return t;
        }

        private Button MakeButton(string label, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            img.color = new Color(0.34f, 0.32f, 0.30f, 1f);

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);

            var txt = NewText_Into(go.transform, "Label", label, 26f, Color.white,
                Vector2.zero, new Vector2(size.x - 16f, size.y - 8f), FontStyles.Bold);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = Vector2.zero;
            txt.rectTransform.offsetMax = Vector2.zero;
            // 【U13】按钮文字一律居中（旧实现部分左对齐，看起来像"文字跑偏"）
            txt.alignment = TextAlignmentOptions.Center;
            txt.enableWordWrapping = false;

            return btn;
        }

        private static void ClearChildren(RectTransform root)
        {
            if (root == null) return;
            for (int i = root.childCount - 1; i >= 0; i--)
                Destroy(root.GetChild(i).gameObject);
        }

        private static string PadRight(string s, int len)
        {
            if (string.IsNullOrEmpty(s)) return new string(' ', len);
            // 中文按 2 宽度估算
            int w = 0;
            foreach (var ch in s) w += ch > 127 ? 2 : 1;
            if (w >= len) return s;
            return s + new string(' ', len - w);
        }
    }
}
