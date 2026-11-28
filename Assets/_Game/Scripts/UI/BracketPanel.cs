using System.Collections.Generic;
using System.Linq;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// BracketPanel — 对称式淘汰赛对阵图（独立面板）
// 职责：
//   1. 左侧 / 右侧对阵向上汇聚到中间决赛（任天堂大乱斗式对称布局）
//   2. 当前场比赛高亮 + 两名选手向中央汇聚的动画
//   3. 败者打红色 X 表示淘汰
// 架构位置：UI 层（由 MatchModePanel 在配置完成后自动打开）
//
// 【布局】列 = 轮次（从两侧向中间推进），行 = 对阵序号。
//   第 1 轮在最左/最右两端，决赛在正中。
//   左半区从下往上汇聚、右半区从下往上汇聚，最终在中央相遇。
// ============================================================
namespace SuperSmashLike.UI
{
    public class BracketPanel : CompetitionPanelBase
    {
        private TournamentBracket _bracket;
        private string _title = "锦标赛";
        private int _difficulty = 1;

        // 汇聚动画
        private float _animStart = -1f;
        private const float AnimDuration = 0.55f;

        private RectTransform _graphRoot;
        private readonly Dictionary<int, MatchCardView> _matchCards = new();
        private Button _startBtn;

        // 一张对阵卡的引用集合
        private class MatchCardView
        {
            public RectTransform rt;
            public TMP_Text labelA;
            public Vector2 basePos;
            public bool init;
        }

        protected override string PanelTitle => _title + " · 对阵表";

        // 【做什么】打开对阵图面板
        public static BracketPanel Show(TournamentBracket bracket, string title, int difficulty)
        {
            foreach (var old in FindObjectsOfType<BracketPanel>(true))
                if (old != null) DestroyImmediate(old.gameObject);

            s_reqBracket = bracket;
            s_reqTitle = title;
            s_reqDifficulty = difficulty;

            var go = new GameObject("BracketPanel");
            return go.AddComponent<BracketPanel>();
        }

        private static TournamentBracket s_reqBracket;
        private static string s_reqTitle;
        private static int s_reqDifficulty;

        protected override void Awake()
        {
            _bracket = s_reqBracket;
            _title = string.IsNullOrEmpty(s_reqTitle) ? "锦标赛" : s_reqTitle;
            _difficulty = s_reqDifficulty;
            base.Awake();
            PlayConvergeAnimation();
        }

        protected override void BuildContent()
        {
            // 【版式】图区：顶部避开标题(y=455)，底部留到 -270；再往下是说明(–350)与按钮(–425)
            _graphRoot = CreateBox("Graph", new Vector2(0f, 85f), new Vector2(1800f, 540f),
                new Color(0f, 0f, 0f, 0f));

            CreateText(PanelRoot, "Foot",
                "胜者向中央汇聚晋级 · 败者标记红色 [X] 淘汰 · 决赛胜者为冠军",
                20f, TextDim, new Vector2(0f, -350f), new Vector2(1600f, 30f), FontStyles.Normal);

            // 底部按钮行：左右并排，避免压住 Hint
            _startBtn = CreateButton(PanelRoot, "开始第一场", new Vector2(-190f, -425f),
                new Vector2(340f, 66f), StartFirstMatch, 25f);
            AddItem(_startBtn);

            AddItem(CreateButton(PanelRoot, "退出", new Vector2(190f, -425f),
                new Vector2(240f, 60f), ExitToTitleAndClose));

            DrawBracket();
        }

        protected override void OnHorizontal(int dir) { }

        // ------------------------------------------------------------------
        // 绘制
        // ------------------------------------------------------------------

        // 【做什么】画对称 bracket
        // 【布局】以决赛列为对称轴：左半区向左展开，右半区向右展开
        //   rounds=3:  [左1] [左2] [决赛] [右2] [右1]
        //   第 r 轮的列偏移 = (rounds-1-r) * colW * 0.5，左右各一份
        private void DrawBracket()
        {
            ClearChildren(_graphRoot);
            _matchCards.Clear();

            if (_bracket == null || _bracket.BracketSize < 2) return;

            int rounds = _bracket.RoundCount;
            int size = _bracket.BracketSize;

            // 列宽：总可用 1700，左右各占 (rounds-1) 列 + 中间 1 列
            // 【注意】中间决赛列需要额外留白，否则左右各一列会与它挤在一起
            int sideCols = Mathf.Max(1, rounds - 1) * 2;
            float colW = Mathf.Min(300f, 1680f / Mathf.Max(1, sideCols + 1.6f));

            for (int r = 0; r < rounds; r++)
            {
                var ms = _bracket.Matches.Where(m => m.round == r)
                                        .OrderBy(m => m.indexInRound).ToList();
                if (ms.Count == 0) continue;

                // 本轮在对称轴两侧各占一列（决赛 r=rounds-1 只有中间一列）
                bool isFinal = r == rounds - 1;
                float offsetFromCenter = (rounds - 1 - r) * colW;

                // 该轮的比赛分成左右两半（前半左、后半右）
                int half = ms.Count / 2;

                for (int i = 0; i < ms.Count; i++)
                {
                    var m = ms[i];

                    // 列位置：前半在左，后半在右；决赛居中
                    float x = isFinal ? 0f
                            : (i < half ? -offsetFromCenter : offsetFromCenter);

                    // 列内第几场（左右各自从 0 开始）
                    int idxInHalf = isFinal ? i : (i < half ? i : i - half);
                    int countInHalf = isFinal ? ms.Count : Mathf.Max(1, half);

                    // 【垂直】同轮两场分处上下对称高度，越往决赛越向中线靠拢
                    //   图区高 540 → 可用垂直跨度上限约 420
                    float span = 420f - r * 100f;
                    float halfSpan = Mathf.Max(50f, span * 0.5f);

                    float y;
                    if (countInHalf <= 1)
                    {
                        y = 0f;                                 // 该侧只有一场 → 居中
                    }
                    else
                    {
                        // 同侧第一场在下、第二场在上
                        y = (idxInHalf == 0) ? -halfSpan : halfSpan;
                        // 同侧超过两场时线性铺开
                        if (countInHalf > 2)
                        {
                            float step2 = span / (countInHalf - 1);
                            y = span * 0.5f - idxInHalf * step2;
                        }
                    }

                    DrawMatchCard(m, new Vector2(x, y), colW - 18f, r);
                }
            }

            // 冠军位（图区顶部中央）
            var champ = CreateText(_graphRoot, "Champion",
                _bracket.IsFinished ? "* 冠军已产生 *" : "（决赛胜者 = 冠军）",
                24f, Accent, new Vector2(0f, 250f), new Vector2(600f, 36f), FontStyles.Bold);
            champ.alignment = TextAlignmentOptions.Center;
        }

        private void DrawMatchCard(BracketMatch m, Vector2 pos, float width, int round)
        {
            bool played = m.played;
            bool isNext = !played && m.slotA >= 0 && m.slotB >= 0;
            bool isBye = !played && ((m.slotA >= 0) != (m.slotB >= 0));

            Color bg = played ? new Color(0.13f, 0.15f, 0.19f, 0.95f)
                     : isNext ? Accent                              // 【M11-5】待打这场用黄色高亮突出
                     : isBye ? new Color(0.15f, 0.14f, 0.10f, 0.9f)
                     : new Color(0.10f, 0.11f, 0.14f, 0.8f);

            var card = CreateBox($"M{round}_{m.indexInRound}", pos, new Vector2(width, 64f), bg);

            string nameA = NameOf(m.slotA);
            string nameB = NameOf(m.slotB);

            // 胜者高亮、败者红叉
            bool aWon = played && m.winnerId == m.slotA && m.slotA >= 0;
            bool bWon = played && m.winnerId == m.slotB && m.slotB >= 0;
            bool aLost = played && m.slotA >= 0 && m.winnerId != m.slotA;
            bool bLost = played && m.slotB >= 0 && m.winnerId != m.slotB;

            // 【M11-5】选手按各自的 P1-P4 专属颜色上色；CPU 不高亮（保持暗色）
            Color baseA = SlotColor(m.slotA);
            Color baseB = SlotColor(m.slotB);

            var tA = CreateText(card, "A", $"{nameA}{(aLost ? "  [X]" : "")}", 18f,
                aLost ? Bad : (aWon ? Good : baseA),
                new Vector2(0f, 14f), new Vector2(width - 12f, 26f), FontStyles.Bold);
            tA.alignment = TextAlignmentOptions.Center;

            var tB = CreateText(card, "B", $"{nameB}{(bLost ? "  [X]" : "")}", 18f,
                bLost ? Bad : (bWon ? Good : baseB),
                new Vector2(0f, -14f), new Vector2(width - 12f, 26f), FontStyles.Bold);
            tB.alignment = TextAlignmentOptions.Center;

            _matchCards[m.round * 100 + m.indexInRound] = new MatchCardView
            {
                rt = card,
                labelA = tA,
                basePos = pos,
            };
        }

        private string NameOf(int id)
        {
            if (id < 0) return "—";
            var c = _bracket.Find(id);
            return c != null ? c.displayName : $"#{id}";
        }

        // 【M11-5】选手专属配色：人类选手按 P1..P4 用各自的专属色，CPU 不高亮
        private static readonly Color[] PColors =
        {
            new(1f, 0.35f, 0.35f),   // P1 红
            new(0.40f, 0.60f, 1f),   // P2 蓝
            new(1f, 0.90f, 0.35f),   // P3 黄
            new(0.45f, 0.85f, 0.45f) // P4 绿
        };

        private Color SlotColor(int id)
        {
            if (id < 0) return TextDim;
            var c = _bracket.Find(id);
            // 人类参赛者 → 按 id 映射专属色；CPU / 无信息 → 不高亮（暗色）
            if (c != null && c.isHuman && id >= 0 && id < PColors.Length) return PColors[id];
            return TextDim;
        }

        // ------------------------------------------------------------------
        // 汇聚动画
        // ------------------------------------------------------------------

        // 【做什么】当前场比赛的两名选手从两侧向中央汇聚
        // 【实现】不额外建对象，直接让对阵卡从左右偏移收拢到原位
        private void PlayConvergeAnimation()
        {
            var next = _bracket?.NextPlayable();
            if (next == null) return;

            int key = next.round * 100 + next.indexInRound;
            if (!_matchCards.TryGetValue(key, out var entry) || entry.rt == null) return;

            _animStart = Time.unscaledTime;
        }

        // 【M16】原来是 `private void Update()` —— 隐藏了基类的 `protected virtual void Update()`，
        //   编译报 warning CS0114。功能上靠显式 `base.Update()` 侥幸正确，但这是"看起来在飞其实是撞大运"：
        //   一旦有人把 base.Update() 删掉，基类的导航/提交/返回就会静默失效。
        //   改成 override，让编译器替我们守住这条链。
        protected override void Update()
        {
            // 先跑基类导航
            base.Update();

            // 汇聚动画
            if (_animStart < 0f) return;

            var next = _bracket?.NextPlayable();
            if (next == null) { _animStart = -1f; return; }

            int key = next.round * 100 + next.indexInRound;
            if (!_matchCards.TryGetValue(key, out var entry) || entry.rt == null) { _animStart = -1f; return; }

            float t = Mathf.Clamp01((Time.unscaledTime - _animStart) / AnimDuration);

            // 缓出：从左右各偏 140 收拢回原位
            float offset = Mathf.Lerp(140f, 0f, 1f - Mathf.Pow(1f - t, 3f));
            var rt = entry.rt;

            rt.anchoredPosition = new Vector2(entry.basePos.x + offset, entry.basePos.y);

            float s = Mathf.Lerp(1.12f, 1f, t);
            rt.localScale = new Vector3(s, s, 1f);

            if (t >= 1f)
            {
                rt.anchoredPosition = entry.basePos;
                rt.localScale = Vector3.one;
                _animStart = -1f;
            }
        }

        // ------------------------------------------------------------------
        // 开赛
        // ------------------------------------------------------------------

        private void StartFirstMatch()
        {
            var cm = CompetitionManager.Instance;
            if (cm == null) return;

            ClosePanel();
            cm.ContinueTournamentFromBracket();
        }

        protected override void OnCancel()
        {
            ExitToTitleAndClose();
        }

        // 【修复·M16】对阵表的"退出/返回"同样必须自己关面板：
        //   只调 ExitToTitle() 的话赛事中止了，但本面板 Canvas（order=5100）仍在，
        //   玩家看到的就是"界面没反应"。（与 RouteMapPanel 同一处 bug。）
        private void ExitToTitleAndClose()
        {
            SuperSmashLike.Core.CompetitionManager.ExitToTitle();
            ClosePanel();
        }

        protected override void RefreshHighlights()
        {
            // 【M11-5】对阵表里的可选项（开始第一场 / 退出）聚焦时用黄色高亮，
            //   与页签的灰白高亮、以及"按 P1-P4 专属色上色的选手"区分开。
            for (int i = 0; i < Nav.Items.Count; i++)
            {
                var item = Nav.Items[i];
                var img = item?.Focus != null ? item.Focus.targetGraphic as Image : null;
                if (img == null) continue;
                img.color = (Nav.Index == i) ? selectionColor : CardColor;
            }
        }
    }
}
