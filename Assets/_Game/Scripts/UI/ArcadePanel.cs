using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// ArcadePanel — 经典闯关独立面板
// 职责：难度选择 + 关卡/规则说明 + 开始（开始后先进分支进度页）
// 架构位置：UI 层（继承 CompetitionPanelBase）
// ============================================================
namespace SuperSmashLike.UI
{
    public class ArcadePanel : CompetitionPanelBase
    {
        private int _difficulty = 1;
        private TMP_Text _infoText;
        private RectTransform _stageRoot;

        protected override string PanelTitle => "经典闯关";

        public static void Show()
        {
            foreach (var old in FindObjectsOfType<ArcadePanel>(true))
                if (old != null) DestroyImmediate(old.gameObject);

            var go = new GameObject("ArcadePanel");
            go.AddComponent<ArcadePanel>();
        }

        protected override void BuildContent()
        {
            CreateText(PanelRoot, "SubTitle",
                "10 关推进 · 分支路线 · 特殊规则 · S/A/B/C 评分",
                24f, TextDim, new Vector2(0f, 395f), new Vector2(1600f, 36f), FontStyles.Normal);

            _infoText = CreateText(PanelRoot, "Info", "", 22f, TextMain,
                new Vector2(0f, 340f), new Vector2(1600f, 64f), FontStyles.Normal);

            _stageRoot = CreateBox("StageRoot", new Vector2(0f, 30f), new Vector2(1500f, 470f),
                new Color(0f, 0f, 0f, 0f));

            AddItem(CreateButton(PanelRoot, "难度 −", new Vector2(-320f, -330f), new Vector2(230f, 62f),
                () => { _difficulty = Mathf.Max(0, _difficulty - 1); Refresh(); }));

            AddItem(CreateButton(PanelRoot, "难度 +", new Vector2(-60f, -330f), new Vector2(230f, 62f),
                () => { _difficulty = Mathf.Min(3, _difficulty + 1); Refresh(); }));

            AddItem(CreateButton(PanelRoot, "开始闯关", new Vector2(300f, -330f), new Vector2(320f, 72f),
                StartArcade, 26f));

            AddItem(CreateButton(PanelRoot, "返回", new Vector2(0f, -435f), new Vector2(280f, 60f),
                ClosePanel));

            Refresh();
        }

        private void Refresh()
        {
            CompetitionStore.Load();

            _infoText.text =
                $"难度：{DifficultyName(_difficulty)}    命数 3    续关 3 次\n" +
                $"历史最佳：{CompetitionStore.Data.arcadeBestScore} 分（{CompetitionStore.Data.arcadeBestGrade}）";

            ClearChildren(_stageRoot);

            // 关卡预览（从分支图取各层节点，展示真实路线而非固定 10 关）
            var map = BranchMap.BuildArcade(_difficulty);
            CreateText(_stageRoot, "Title", "可能遇到的关卡路线", 24f, Accent,
                new Vector2(0f, 205f), new Vector2(1200f, 36f), FontStyles.Bold);

            int rows = map.RowCount;
            for (int r = 0; r < rows; r++)
            {
                var nodes = System.Linq.Enumerable.ToList(map.Row(r));
                string line = $"第 {r + 1} 层：";
                for (int i = 0; i < nodes.Count; i++)
                {
                    var n = nodes[i];
                    if (i > 0) line += "    ／    ";
                    line += $"{n.label}（{BranchMap.RewardLabel(n.reward, n.rewardValue)}）";
                }

                var t = CreateText(_stageRoot, "L" + r, line, 20f,
                    r == rows - 1 ? Accent : TextMain,
                    new Vector2(0f, 160f - r * 44f), new Vector2(1400f, 36f), FontStyles.Normal);
                t.alignment = TextAlignmentOptions.Left;
            }

            CreateText(_stageRoot, "Note",
                "每层二选一：不同分支的对手难度与奖励不同（回血 / 加命 / 加分 / 特殊规则）",
                19f, TextDim, new Vector2(0f, -215f), new Vector2(1400f, 30f), FontStyles.Normal);
        }

        private void StartArcade()
        {
            var cm = CompetitionManager.EnsureInstance();
            ClosePanel();

            // 【M11-4】难度确认 → 打开独立的路线图面板（杀戮尖塔式），选完路线才开打
            cm.StartArcade(_difficulty);
            RouteMapPanel.Show(RouteMapPanel.Kind.Arcade, cm.ArcadeMap, _difficulty);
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
