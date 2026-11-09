using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// EndlessPanel — 无尽模式独立面板
// 职责：难度选择 + 分支路线说明 + 开始（开始后先进分支进度页）
// 架构位置：UI 层（继承 CompetitionPanelBase）
// ============================================================
namespace SuperSmashLike.UI
{
    public class EndlessPanel : CompetitionPanelBase
    {
        private int _difficulty = 1;
        private TMP_Text _infoText;
        private RectTransform _routeRoot;

        protected override string PanelTitle => "无尽模式";

        public static void Show()
        {
            foreach (var old in FindObjectsOfType<EndlessPanel>(true))
                if (old != null) DestroyImmediate(old.gameObject);

            var go = new GameObject("EndlessPanel");
            go.AddComponent<EndlessPanel>();
        }

        protected override void BuildContent()
        {
            CreateText(PanelRoot, "SubTitle",
                "随机对手 · 分支选路 · 每 5 轮提升难度 · 连胜纪录本地保存",
                24f, TextDim, new Vector2(0f, 395f), new Vector2(1600f, 36f), FontStyles.Normal);

            _infoText = CreateText(PanelRoot, "Info", "", 22f, TextMain,
                new Vector2(0f, 340f), new Vector2(1600f, 64f), FontStyles.Normal);

            _routeRoot = CreateBox("RouteRoot", new Vector2(0f, 30f), new Vector2(1500f, 470f),
                new Color(0f, 0f, 0f, 0f));

            AddItem(CreateButton(PanelRoot, "难度 −", new Vector2(-320f, -330f), new Vector2(230f, 62f),
                () => { _difficulty = Mathf.Max(0, _difficulty - 1); Refresh(); }));

            AddItem(CreateButton(PanelRoot, "难度 +", new Vector2(-60f, -330f), new Vector2(230f, 62f),
                () => { _difficulty = Mathf.Min(3, _difficulty + 1); Refresh(); }));

            AddItem(CreateButton(PanelRoot, "开始无尽", new Vector2(300f, -330f), new Vector2(320f, 72f),
                StartEndless, 26f));

            AddItem(CreateButton(PanelRoot, "返回", new Vector2(0f, -435f), new Vector2(280f, 60f),
                ClosePanel));

            Refresh();
        }

        private void Refresh()
        {
            CompetitionStore.Load();

            int best = CompetitionStore.Data != null ? CompetitionStore.Data.endlessBestStreak : 0;
            _infoText.text =
                $"起始难度：{DifficultyName(_difficulty)}\n" +
                $"历史最高连胜：{best}    每 5 轮提升一档难度";

            ClearChildren(_routeRoot);

            var map = BranchMap.BuildEndless(_difficulty);
            CreateText(_routeRoot, "Title", "可选路线（每波二选一）", 24f, Accent,
                new Vector2(0f, 205f), new Vector2(1200f, 36f), FontStyles.Bold);

            int rows = map.RowCount;
            for (int r = 0; r < rows; r++)
            {
                var nodes = System.Linq.Enumerable.ToList(map.Row(r));
                string line = $"第 {r + 1} 波：";
                for (int i = 0; i < nodes.Count; i++)
                {
                    var n = nodes[i];
                    if (i > 0) line += "    ／    ";
                    line += $"{n.label}（{BranchMap.RewardLabel(n.reward, n.rewardValue)}）";
                }

                var t = CreateText(_routeRoot, "L" + r, line, 20f, TextMain,
                    new Vector2(0f, 160f - r * 44f), new Vector2(1400f, 36f), FontStyles.Normal);
                t.alignment = TextAlignmentOptions.Left;
            }

            CreateText(_routeRoot, "Note",
                "高风险分支：对手更强，但奖励更高（加命 / 加分 / 特殊规则）",
                19f, TextDim, new Vector2(0f, -215f), new Vector2(1400f, 30f), FontStyles.Normal);
        }

        private void StartEndless()
        {
            var cm = CompetitionManager.EnsureInstance();
            ClosePanel();

            cm.StartEndless(_difficulty);
            RouteMapPanel.Show(RouteMapPanel.Kind.Endless, cm.EndlessMap, _difficulty);
        }

        protected override void RefreshHighlights()
        {
            for (int i = 0; i < Nav.Items.Count; i++)
            {
                var img = Nav.Items[i]?.Focus != null ? Nav.Items[i].Focus.targetGraphic as Image : null;
                if (img == null) continue;
                img.color = Nav.Index == i ? selectionColor : CardColor;
            }
        }

        private static string DifficultyName(int d) => d switch
        {
            0 => "简单",
            1 => "普通",
            2 => "困难",
            _ => "疯狂",
        };
    }
}
