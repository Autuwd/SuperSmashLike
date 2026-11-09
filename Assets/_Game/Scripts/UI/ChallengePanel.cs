using System.Collections.Generic;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// ChallengePanel — 挑战模式独立面板
// 职责：列出 8 条挑战（含完成状态），选中即开打
// 架构位置：UI 层（继承 CompetitionPanelBase）
// ============================================================
namespace SuperSmashLike.UI
{
    public class ChallengePanel : CompetitionPanelBase
    {
        private TMP_Text _infoText;
        private readonly List<Button> _items = new();

        protected override string PanelTitle => "挑战模式";

        public static void Show()
        {
            foreach (var old in FindObjectsOfType<ChallengePanel>(true))
                if (old != null) DestroyImmediate(old.gameObject);

            var go = new GameObject("ChallengePanel");
            go.AddComponent<ChallengePanel>();
        }

        protected override void BuildContent()
        {
            CompetitionStore.Load();
            var specs = ChallengeCatalog.BuildDefault();

            _infoText = CreateText(PanelRoot, "Info",
                $"已完成 {CompetitionStore.CompletedCount} / {specs.Count} · 达成条件后自动记录（本地存档）",
                23f, TextDim, new Vector2(0f, 390f), new Vector2(1600f, 40f), FontStyles.Normal);

            _items.Clear();

            // 8 条挑战：纵向排列，全部可导航
            float y = 300f;
            foreach (var spec in specs)
            {
                var s = spec;
                bool done = CompetitionStore.IsChallengeCompleted(s.id);
                string stars = new string('★', Mathf.Clamp(s.stars, 1, 4));

                string label = $"{(done ? "[已完成] " : "")}{s.title}   {stars}   {s.description}";
                var b = CreateButton(PanelRoot, label, new Vector2(0f, y),
                    new Vector2(1500f, 52f), () => StartChallenge(s), 21f);

                AddItem(b);
                _items.Add(b);

                // 已完成项用绿色文字标识
                if (done)
                {
                    var t = b.GetComponentInChildren<TMP_Text>(true);
                    if (t != null) t.color = Good;
                }

                y -= 58f;
            }

            AddItem(CreateButton(PanelRoot, "返回", new Vector2(0f, -435f), new Vector2(280f, 60f),
                ClosePanel));
        }

        private void StartChallenge(ChallengeSpec spec)
        {
            var cm = CompetitionManager.EnsureInstance();
            ClosePanel();
            cm.StartChallenge(spec);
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
    }
}
