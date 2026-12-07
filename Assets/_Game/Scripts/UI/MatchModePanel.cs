using System.Collections.Generic;
using System.Linq;
using System.Text;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// MatchModePanel — 比赛模式独立面板（锦标赛 / 联赛 / 团队赛）
// 职责：
//   1. 三种赛制的配置（人数 / 难度）与启动
//   2. 开赛前显示赛程表：每场对阵的选手 + 晋级路线
// 架构位置：UI 层（继承 CompetitionPanelBase，导航由基类统一处理）
//
// 【重点】不再与闯关/无尽挤在同一个 Tab 面板里 —— 每个模式一个独立面板，
//   标题即模式名，不存在"切 Tab"这一步。
// ============================================================
namespace SuperSmashLike.UI
{
    public class MatchModePanel : CompetitionPanelBase
    {
        public enum Mode { Tournament, League, Team }

        private Mode _mode = Mode.Tournament;
        private int _participants = 8;
        private int _difficulty = 1;

        // 赛程表容器
        private RectTransform _scheduleRoot;
        private TMP_Text _bodyText;

        private readonly List<Button> _modeButtons = new();

        protected override string PanelTitle => _mode switch
        {
            Mode.Tournament => "比赛模式 · 锦标赛",
            Mode.League => "比赛模式 · 联赛",
            _ => "比赛模式 · 团队赛",
        };

        // 【做什么】打开面板：mode 决定初始赛制
        public static void Show(Mode mode)
        {
            // 已有面板实例则原地切换赛制（避免叠两个）
            var existing = FindObjectsOfType<MatchModePanel>(true);
            if (existing != null && existing.Length > 0)
            {
                for (int i = 1; i < existing.Length; i++)
                    if (existing[i] != null) Destroy(existing[i].gameObject);

                existing[0].SwitchMode(mode);
                return;
            }

            s_requestedMode = mode;
            var go = new GameObject("MatchModePanel");
            go.AddComponent<MatchModePanel>();
        }

        // 【重点】AddComponent 同步执行 Awake，实例字段来不及赋 → 用静态暂存
        private static Mode s_requestedMode = Mode.Tournament;

        protected override void Awake()
        {
            _mode = s_requestedMode;
            base.Awake();

            // 页签在 BuildContent 里登记完毕后再落定高亮
            SetActiveTab((int)_mode);
        }

        private void SwitchMode(Mode mode)
        {
            _mode = mode;
            TitleText.text = PanelTitle;
            SetActiveTab((int)mode);       // 页签高亮（黄色）
            Rebuild();
        }

        // 【做什么】Q/E 在锦标赛 / 联赛 / 团队赛之间切换（方向键不参与）
        protected override void OnTabSwitch(int dir)
        {
            int n = 3;
            int cur = (int)_mode;
            int next = ((cur + dir) % n + n) % n;
            SwitchMode((Mode)next);
        }

        protected override void BuildContent()
        {
            // 【M11-5】赛制切换是"页签"，不是内容项：
            //   方向键永远不进入这一行，只用 Q/E 切换（用户明确要求）。
            var row = CreateBox("ModeRow", new Vector2(0f, 370f), new Vector2(900f, 64f),
                new Color(0f, 0f, 0f, 0f));

            _modeButtons.Clear();
            for (int i = 0; i < 3; i++)
            {
                var mode = (Mode)i;
                string label = mode switch
                {
                    Mode.Tournament => "锦标赛",
                    Mode.League => "联赛",
                    _ => "团队赛",
                };

                var b = CreateButton(row, label, new Vector2(-300f + i * 300f, 0f),
                    new Vector2(270f, 58f), () => SwitchMode(mode), 24f);

                AddTab(b);              // 进页签列表（不参与方向键导航）
                _modeButtons.Add(b);
            }

            // 【M11-4】赛程表已拆成独立面板（BracketPanel），这里只放配置与说明
            _bodyText = CreateText(PanelRoot, "Body", "", 22f, TextDim,
                new Vector2(0f, 265f), new Vector2(1660f, 90f), FontStyles.Normal);

            CreateText(PanelRoot, "ModeHint",
                "Q / E 切换赛制     ←→ 选择配置项     J 确定后 ←→ 调值     再按 J 开始",
                21f, TextDim, new Vector2(0f, 180f), new Vector2(1600f, 36f), FontStyles.Normal);

            // 【Q28】一级阶段提示：让"现在在哪个阶段"一眼可读
            _stageText = CreateText(PanelRoot, "StageHint", "", 20f, Accent,
                new Vector2(0f, 148f), new Vector2(1600f, 32f), FontStyles.Bold);

            // 配置行
            _participants = Mathf.Clamp(_participants, 4, 16);

            // 【重点·行级可调项】「人数」「难度」各自一行：
            //   浏览态左右只移焦点；按 J 进入调整态后左右才改数值（M11-5 新语义）
            _participantBtn = CreateButton(PanelRoot, "", new Vector2(-330f, -330f),
                new Vector2(420f, 66f), () => { ConfirmRow(ref _participantsConfirmed); }, 24f);
            AddAdjustableRow(_participantBtn, d =>
            {
                _participants = Mathf.Clamp(_participants + d * 2, 4, 16);
                _participantsConfirmed = true;      // 【Q28】调过值即视为"已确定"
                RefreshConfigLabels();
                Rebuild();
                return true;
            });

            _difficultyBtn = CreateButton(PanelRoot, "", new Vector2(160f, -330f),
                new Vector2(360f, 66f), () => { ConfirmRow(ref _difficultyConfirmed); }, 24f);
            AddAdjustableRow(_difficultyBtn, d =>
            {
                _difficulty = Mathf.Clamp(_difficulty + d, 0, 3);
                _difficultyConfirmed = true;        // 【Q28】
                RefreshConfigLabels();
                Rebuild();
                return true;
            });

            AddItem(CreateButton(PanelRoot, "开始", new Vector2(600f, -330f), new Vector2(240f, 72f),
                StartCompetition, 26f));

            AddItem(CreateButton(PanelRoot, "返回", new Vector2(0f, -440f), new Vector2(280f, 60f),
                ClosePanel));

            RefreshConfigLabels();
            Rebuild();
        }

        private Button _participantBtn;
        private Button _difficultyBtn;

        /// <summary>【Q28】在调整态按 J 退出时，把该行标记为"已确定"。</summary>
        private void ConfirmRow(ref bool flag)
        {
            flag = true;
            RefreshConfigLabels();
        }

        // 【做什么】刷新两个可调行的显示文案（含 ← → 提示）
        // ============================================================
        // 【Q28 修复 2026-12-05】"人数与难度点确定后与未确定没有视觉区别"
        // ------------------------------------------------------------
        // 根因：两个可调行只有"焦点/非焦点"两种配色（导航焦点色），
        //   而**是否已经进入调整态、值是否被改过**完全没有视觉表达。
        //   玩家按 J 进入调整态后，画面与按之前一模一样，无法确认"我现在能改了"。
        // 修法：三态显式区分 ——
        //   ① 未确定：常规底色 + 「← 值 →」
        //   ② 调整态（按 J 后）：高亮底 + 「◆ 值 ◇」+ 括号提示"←→ 调值，J 确认"
        //   ③ 已确认（调整态里按过 J 退出）：保留绿色描边，表示"这项定下来了"
        // ============================================================
        private bool _participantsConfirmed, _difficultyConfirmed;

        private void RefreshConfigLabels()
        {
            SetConfigLabel(_participantBtn, "人数", _participants.ToString(), _participantsConfirmed, 0);
            SetConfigLabel(_difficultyBtn, "难度", DifficultyName(_difficulty), _difficultyConfirmed, 0);
        }

        private void SetConfigLabel(Button b, string title, string value, bool confirmed, int unused)
        {
            if (b == null) return;

            bool adjusting = Nav.IsAdjusting && Nav.Index >= 0 && Nav.Index < Nav.Items.Count
                             && Nav.Items[Nav.Index]?.Focus == b;

            string text;
            if (adjusting) text = $"◆  {title} {value}  ◇\n（←→ 调值，J 确认）";
            else if (confirmed) text = $"{title} {value}  ✓";
            else text = $"←  {title} {value}  →";

            var t = b.GetComponentInChildren<TMP_Text>(true);
            if (t != null && t.text != text) t.text = text;

            // 三态底色
            var img = b.targetGraphic as Image;
            if (img != null)
            {
                Color want = adjusting
                    ? new Color(0.95f, 0.72f, 0.20f, 1f)      // 调整态：亮黄
                    : confirmed
                        ? new Color(0.28f, 0.62f, 0.42f, 1f)  // 已确认：绿
                        : CardColor;                           // 未确定：常规
                if (img.color != want) img.color = want;
            }
        }

        private static void SetButtonLabel(Button b, string text)
        {
            if (b == null) return;
            var t = b.GetComponentInChildren<TMP_Text>(true);
            if (t != null) t.text = text;
        }

        // 【做什么】刷新说明文案（赛程表已移到 BracketPanel，这里只做配置摘要）
        private void Rebuild()
        {
            if (TitleText != null) TitleText.text = PanelTitle;
            RefreshModeButtons();
            RefreshConfigLabels();

            switch (_mode)
            {
                case Mode.Tournament:
                {
                    int size = 4;
                    while (size < _participants) size <<= 1;
                    int rounds = 0;
                    for (int n = size; n > 1; n >>= 1) rounds++;
                    int byes = size - _participants;

                    _bodyText.text =
                        $"单败淘汰 · {_participants} 人 · {rounds} 轮 · 共 {size - 1} 场\n" +
                        $"难度：{DifficultyName(_difficulty)}" +
                        (byes > 0 ? $"    （{byes} 个轮空位自动晋级）" : "");
                    break;
                }

                case Mode.League:
                {
                    int total = _participants * (_participants - 1) / 2;
                    _bodyText.text =
                        $"单循环积分赛 · {_participants} 人 · 共 {total} 场\n" +
                        $"积分：胜 3 / 平 1 / 负 0    难度：{DifficultyName(_difficulty)}";
                    break;
                }

                default:
                    _bodyText.text =
                        $"2v2 红蓝对抗 · 4 人同屏 · 友军伤害关闭\n难度：{DifficultyName(_difficulty)}";
                    break;
            }
        }

        // 【Q28 修复 2026-12-05】补一级「模式选择」
        // ------------------------------------------------------------
        // 现象：主人反馈"除锦标赛外流程不完整；缺一级模式选择，应先选模式再选人数/难度"。
        // 根因：三个赛制虽然能切（页签 + Q/E），但页签只显示高亮、**不表达"下一步"**；
        //   玩家看到的是一屏平铺的配置，不知道"现在是选模式阶段还是配人数阶段"。
        // 修法：把模式切换提升为显式的第一级（页签加上阶段提示），
        //   并在配置区顶部标出当前阶段 —— 让流程变得可读：
        //     阶段 1：选择赛制（Q/E 或 ←→ 在页签上）
        //     阶段 2：调整人数 / 难度（J 进入调整态，←→ 调值，再按 J 确定）
        //     阶段 3：开始
        // ============================================================
        private TMP_Text _stageText;

        /// <summary>赛制按钮配色统一由基类 SetActiveTab 管理，这里保留空实现（调用点不变）。</summary>
        private void RefreshModeButtons() { }

        private void RefreshStageHint()
        {
            if (_stageText == null) return;

            bool anyAdjusting = Nav.IsAdjusting;
            string stage = anyAdjusting
                ? "阶段 2 / 3 · 正在调整数值（←→ 调值，J 确认）"
                : (_participantsConfirmed || _difficultyConfirmed)
                    ? "阶段 2 / 3 · 配置已确认，可按「开始」进入赛程"
                    : "阶段 1 / 3 · 选赛制 → 调人数/难度 → 开始";

            if (_stageText.text != stage) _stageText.text = stage;
        }

        protected override void RefreshHighlights()
        {
            // 【M11-5】Nav 里只剩内容项（赛制按钮已移到页签，不在其中），
            //   所以这里只按"是否当前焦点"染色；当前处于调整态的项加一层强调。
            for (int i = 0; i < Nav.Items.Count; i++)
            {
                var item = Nav.Items[i];
                var img = item?.Focus != null ? item.Focus.targetGraphic as Image : null;
                if (img == null) continue;

                bool focused = Nav.Index == i;

                if (focused)
                    img.color = selectionColor;   // 【M11-5】子对象/内容项高亮 = 黄色，与灰白页签区分
                else
                    img.color = CardColor;
            }
        }

        

        #region 启动

        // 【做什么】配置完成后按「开始」
        // 【流程】锦标赛 → 先生成 bracket → 打开独立对阵表面板（不立刻开打）
        //         联赛 / 团队 → 直接进入
        private void StartCompetition()
        {
            var cm = CompetitionManager.EnsureInstance();
            ClosePanel();

            switch (_mode)
            {
                case Mode.Tournament:
                {
                    // 只建对阵表，不开打；由 BracketPanel 确认后启动第一场
                    cm.PrepareTournament(_participants, _difficulty);
                    BracketPanel.Show(cm.Bracket, "锦标赛",
                        _difficulty);
                    break;
                }
                case Mode.League:
                    cm.StartLeague(_participants, _difficulty);
                    break;
                default:
                    cm.StartTeam(_difficulty);
                    break;
            }
        }

        #endregion

        private static string DifficultyName(int d) => d switch
        {
            0 => "简单",
            1 => "普通",
            2 => "困难",
            _ => "疯狂",
        };
    }
}
