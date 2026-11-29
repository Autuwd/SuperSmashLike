using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// ArcadePanel — 经典闯关独立面板
// 职责：难度选择 + 关卡/规则说明 + 开始（开始后先进分支进度页）
// 架构位置：UI 层（继承 CompetitionPanelBase）
//
// 【M22·角色专属章节】
//   入口改成"先选人、再进这里"。本面板会显示：
//     · 当前扮演的是谁（角色立绘名 + 章节标题 + 一句副标题）
//     · 该角色这条线的关卡清单（名字已按角色改写，不是通用名）
//   换角色就换章节、换关卡名、换对手 —— 走的是同一个面板，只是数据源不同。
// ============================================================
namespace SuperSmashLike.UI
{
    public class ArcadePanel : CompetitionPanelBase
    {
        private int _difficulty = 1;
        private TMP_Text _infoText;
        private TMP_Text _heroText;
        private RectTransform _stageRoot;
        private ArcadeCharacterProfile _profile;

        protected override string PanelTitle => "冒险模式";

        public static void Show()
        {
            foreach (var old in FindObjectsOfType<ArcadePanel>(true))
                if (old != null) DestroyImmediate(old.gameObject);

            var go = new GameObject("ArcadePanel");
            go.AddComponent<ArcadePanel>();
        }

        protected override void BuildContent()
        {
            // 【M22】先解析"当前扮演谁"，标题与副标题都跟着变
            var cm = CompetitionManager.Instance;
            _profile = cm != null ? cm.RefreshArcadeProfile() : null;

            // 【去重】SubTitle 只留"章节名"，Hero 行只留"引文"，
            //   路线标题只留"路线预览"——早期三处都把章节名写全，屏幕上同一句话重复三遍。
            CreateText(PanelRoot, "SubTitle",
                _profile != null ? _profile.chapterTitle : "10 关推进 · 分支路线 · 特殊规则 · S/A/B/C 评分",
                26f, Accent, new Vector2(0f, 398f), new Vector2(1600f, 34f), FontStyles.Bold);

            _heroText = CreateText(PanelRoot, "Hero", "", 21f, TextDim,
                new Vector2(0f, 358f), new Vector2(1600f, 30f), FontStyles.Normal);

            _infoText = CreateText(PanelRoot, "Info", "", 22f, TextMain,
                new Vector2(0f, 318f), new Vector2(1600f, 60f), FontStyles.Normal);

            _stageRoot = CreateBox("StageRoot", new Vector2(0f, 20f), new Vector2(1500f, 440f),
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

            // 【M22】顶部显示"你是谁、为什么来"——让玩家一眼确认走的是哪条线
            // 【注意】这里只放引文，不再重复章节名（章节名已经在标题下面那行）
            if (_heroText != null)
            {
                _heroText.text = _profile != null ? $"「{_profile.chapterTagline}」" : "";
            }

            _infoText.text =
                $"难度：{DifficultyName(_difficulty)}    命数 3    续关 3 次\n" +
                $"历史最佳：{CompetitionStore.Data.arcadeBestScore} 分（{CompetitionStore.Data.arcadeBestGrade}）";

            ClearChildren(_stageRoot);

            // 关卡预览（按角色改写后的名字，玩家看到的就是自己这条线）
            var map = BranchMap.BuildArcade(_difficulty);
            _profile?.ApplyTo(map);

            CreateText(_stageRoot, "Title",
                "路线预览（每层二选一）",
                22f, Accent, new Vector2(0f, 196f), new Vector2(1300f, 34f), FontStyles.Bold);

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

                // 【10 层放得下】440 高的容器 / 10 行 = 每行约 40px，字号 19 刚好不挤
                var t = CreateText(_stageRoot, "L" + r, line, 19f,
                    r == rows - 1 ? Accent : TextMain,
                    new Vector2(0f, 152f - r * 38f), new Vector2(1440f, 32f), FontStyles.Normal);
                t.alignment = TextAlignmentOptions.Left;
            }

            CreateText(_stageRoot, "Note",
                "每层二选一：不同分支的对手难度与奖励不同（回血 / 加命 / 加分 / 特殊规则）",
                18f, TextDim, new Vector2(0f, -212f), new Vector2(1400f, 28f), FontStyles.Normal);
        }

        private void StartArcade()
        {
            var cm = CompetitionManager.EnsureInstance();
            ClosePanel();

            // 【M20·剧情】新的一局：清空"已播段落"历史，序章只在每局第一次播
            StoryDirector.BeginArcadeRun();

            // 【M11-4】难度确认 → 打开独立的路线图面板（杀戮尖塔式），选完路线才开打
            cm.StartArcade(_difficulty);

            // 【M20·剧情】开始闯关 → 序章 CG + 对话 → 播完才进路线图
            // 【为什么先 ClosePanel 再播】StoryPanel 是赛事独占面板，会 ClaimInstance
            //   顶掉当前面板；若顺序反过来，本面板的 ReleaseInstance 会把主菜单恢复出来，
            //   出现"关一格 → 闪主菜单 → 剧情页盖上去"的抖动。
            StoryDirector.PlayArcadePrologue(
                () => RouteMapPanel.Show(RouteMapPanel.Kind.Arcade, cm.ArcadeMap, _difficulty));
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
