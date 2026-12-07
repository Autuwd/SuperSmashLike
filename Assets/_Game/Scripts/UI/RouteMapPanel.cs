using System.Collections.Generic;
using System.Linq;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// RouteMapPanel — 路线图独立面板（杀戮尖塔式，自底向上）
// 职责：
//   1. 独立的路线选择界面（不再与难度选择同屏）
//   2. 自底向上树状布局：底层起点、顶层终点
//   3. 高亮当前位置节点，只允许选"当前可走"的下一层节点
//   4. 每场结束后自动回到本面板选下一步
// 架构位置：UI 层（闯关 / 无尽共用）
//
// 【布局】row=0 在最底，row=max 在最上；
//   同层节点横向均分，节点间用 ^ 表示"可向上走"。
// ============================================================
namespace SuperSmashLike.UI
{
    public class RouteMapPanel : CompetitionPanelBase
    {
        public enum Kind { Arcade, Endless }

        private Kind _kind;
        private BranchMap _map;
        private int _baseDifficulty;

        private RectTransform _graphRoot;
        private TMP_Text _statusText;
        private TMP_Text _detailText;
        private Button _goBtn;
        private Button _exitBtn;

        // 下一层可选节点（玩家用左右在它们之间挑）
        private List<BranchNode> _choices = new();
        private int _choiceIdx;
        private readonly List<Button> _choiceBtns = new();

        // 图上可走节点 ÷ 对应 Image（左右切换时同步"当前选中"的高亮）
        private readonly List<(BranchNode node, Image img)> _nodeVisuals = new();

        protected override string PanelTitle
            => _kind == Kind.Arcade ? "经典闯关 · 路线" : "无尽模式 · 路线";

        // 【做什么】打开路线面板
        public static RouteMapPanel Show(Kind kind, BranchMap map, int baseDifficulty)
        {
            foreach (var old in FindObjectsOfType<RouteMapPanel>(true))
                if (old != null) DestroyImmediate(old.gameObject);

            s_kind = kind;
            s_map = map;
            s_diff = baseDifficulty;

            var go = new GameObject("RouteMapPanel");
            return go.AddComponent<RouteMapPanel>();
        }

        private static Kind s_kind;
        private static BranchMap s_map;
        private static int s_diff;

        protected override void Awake()
        {
            _kind = s_kind;
            _map = s_map;
            _baseDifficulty = s_diff;

            if (_map == null)
                _map = _kind == Kind.Arcade
                    ? BranchMap.BuildArcade(_baseDifficulty)
                    : BranchMap.BuildEndless(_baseDifficulty);

            base.Awake();
        }

        protected override void BuildContent()
        {
            // 【M21·10 层适配】原布局是给 5 层设计的，扩到 10 层后图区底部直接压到
            //   候选按钮上（实测第 1 层节点与按钮重叠）。
            // 【竖向坐标预算】参考分辨率 1920x1080，y 正向上、负向下，可见区间约 ±540：
            //     骨架标题  y=+455（48 号字，占 +419..+491）—— 基线不改，其它元素避开它
            //     状态行    y=+400（25 号字，占 +381..+419）
            //     图   区   中心 +18、高 700（占 -332..+368）  ← 全部省出来的空间给它
            //     说明行    y=-352（21 号字，占 -367..-337）
            //     候选行    y=-402、高 70（占 -437..-367）
            //     前进/退出 y=-462、高 52（占 -488..-436）
            //     底部提示  y=-500（骨架，占 -518..-482）
            _statusText = CreateText(PanelRoot, "Status", "", 25f, TextMain,
                new Vector2(0f, 400f), new Vector2(1700f, 40f), FontStyles.Bold);

            _graphRoot = CreateBox("Graph", new Vector2(0f, 18f), new Vector2(1700f, 700f),
                new Color(0f, 0f, 0f, 0f));

            // 说明行贴在候选行上方（层数多时这句要让它别压到图上）
            _detailText = CreateText(PanelRoot, "Detail", "", 21f, Accent,
                new Vector2(0f, -352f), new Vector2(1600f, 30f), FontStyles.Normal);

            // 下一层的候选按钮（左右切换，J 确认前进）
            var row = CreateBox("ChoiceRow", new Vector2(0f, -402f), new Vector2(1700f, 70f),
                new Color(0f, 0f, 0f, 0f));
            _choiceRow = row;

            // 底部按钮：左右并排并抬高，避开底部 Hint
            // 【注意】前进/退出不在这里 AddItem 进导航 ——
            //   导航顺序要求"候选按钮在前、前进/退出在后"（左右先在候选间选路线），
            //   由 RefreshAll → RebuildNavigation 在候选之后统一追加。
            _goBtn = CreateButton(PanelRoot, "前进", new Vector2(-170f, -462f),
                new Vector2(280f, 52f), ConfirmGo, 23f);

            _exitBtn = CreateButton(PanelRoot, "退出", new Vector2(170f, -462f),
                new Vector2(220f, 48f), ExitToTitleAndClose);

            RefreshAll();
        }

        private RectTransform _choiceRow;

        // ------------------------------------------------------------------
        // 刷新
        // ------------------------------------------------------------------

        private void RefreshAll()
        {
            _choices = _map.NextChoices();
            _choiceIdx = Mathf.Clamp(_choiceIdx, 0, Mathf.Max(0, _choices.Count - 1));

            _statusText.text = StatusLine();
            BuildChoiceButtons();     // 重建候选按钮（缩写导航由 RebuildNavigation 统一处理）
            RebuildNavigation();      // 整段重建导航：候选在前，前进 / 退出在后
            DrawGraph();
            RefreshHighlights();
        }

        // 【做什么】整段重建导航列表
        // ============================================================
        // 【Q26 修复 2026-12-05】无尽 / 剧情模式"选择重复 + 父子焦点穿透"
        // ------------------------------------------------------------
        // 现象（主人实测）：
        //   ① 底部按钮与上方路线图**都能左右移动** → 两套焦点并存，玩家分不清在选什么；
        //   ② 确定后没有锁定跳转，↑↓ 仍能在父按钮（候选）与子按钮（前进/退出）之间来回跑。
        // 根因：候选节点、前进、退出被 AddItem 进**同一个**一维导航列表，
        //   于是 ←→ 可以跨过"路线候选"这一层，直接落到下一行的动作按钮上。
        // 修法（父/子两级，只允许单向跨越）：
        //   · 父级 = 路线候选（唯一能用 ←→ 左右切换的东西）；
        //   · 子级 = 前进 / 退出（只能从父级**按确认**进入，进入后 ←→ 才在这两个之间切）；
        //   · 在父级按 ←→ 绝不外溢；在子级按 ↑ 才回到父级。
        // ============================================================
        private void RebuildNavigation()
        {
            Nav.Clear();
            for (int i = 0; i < _choiceBtns.Count; i++) AddItem(_choiceBtns[i]);
            if (_goBtn != null) AddItem(_goBtn);
            if (_exitBtn != null) AddItem(_exitBtn);
            RespinChoiceFocusSync();  // 候选的聚焦变化重新驱动 _choiceIdx
        }

        private string StatusLine()
        {
            var cur = _map.Current;
            if (cur == null) return "";

            var cm = CompetitionManager.Instance;
            string pos = _kind == Kind.Arcade
                ? $"第 {cur.row + 1} / {_map.RowCount} 层"
                : $"第 {cur.row + 1} 波";

            string extra = _kind == Kind.Arcade
                ? $"总分 {cm?.ArcadeScore ?? 0}    命数 {cm?.ArcadeLives ?? 3}"
                : $"连胜 {cm?.EndlessStreak ?? 0}";

            return $"{pos}    ·    {cur.label}        {extra}";
        }

        private void BuildChoiceButtons()
        {
            ClearChildren(_choiceRow);
            _choiceBtns.Clear();

            if (_choices.Count == 0)
            {
                CreateText(_choiceRow, "End", "已到达路线终点 —— 按「前进」结算",
                    24f, Accent, Vector2.zero, new Vector2(900f, 36f), FontStyles.Bold);
                _detailText.text = "";
                return;
            }

            float totalW = _choices.Count * 520f + (_choices.Count - 1) * 50f;
            float startX = -totalW * 0.5f + 260f;

            for (int i = 0; i < _choices.Count; i++)
            {
                var node = _choices[i];
                int captured = i;

                string label = $"{node.label}    {RewardText(node)}";
                var b = CreateButton(_choiceRow, label,
                    new Vector2(startX + i * 570f, 0f), new Vector2(500f, 62f),
                    () => { _choiceIdx = captured; RefreshAll(); }, 21f);

                _choiceBtns.Add(b);
            }

            _detailText.text = "当前选择：" + RewardText(_choices[_choiceIdx]);
        }

        // 【做什么】让候选按钮的聚焦变化驱动 _choiceIdx，与左右键浏览同步
        private void RespinChoiceFocusSync()
        {
            // 【为什么】RebuildNavigation 后候选必然占 Nav 最前 0..n-1 位；
            //   逐个给候选的 OnFocusChanged 挂上"选中 → 同步 _choiceIdx"。
            for (int i = 0; i < _choiceBtns.Count && i < Nav.Items.Count; i++)
            {
                int captured = i;
                Nav.Items[i].OnFocusChanged = grad =>
                {
                    if (grad == 1)
                    {
                        _choiceIdx = captured;
                        _detailText.text = "当前选择：" +
                            (_choices.Count > captured ? RewardText(_choices[captured]) : "");
                    }
                };
            }
        }

        // 【做什么】画自底向上的树状路线
        // 【坐标】row 0 在底部（y 最小），row max 在顶部
        private void DrawGraph()
        {
            ClearChildren(_graphRoot);
            _nodeVisuals.Clear();

            int rows = _map.RowCount;
            if (rows == 0) return;

            // 【M21·10 层适配】图区高 700（中心 +18，占 -332..+368），层图往下留给候选按钮。
            // 【为什么 usableH 是 560 而不是 640】图区中心在 +18、半径 350，可用下界约 -332；
            //   而说明行在 -352、候选行中心 -402。若让层图铺满 640（底到 -302）还能接受，
            //   但第 1 层节点框会有半个身子垂到 -332 以下、贴住说明行（实测重叠）。
            //   取 560 让底层节点中心落在约 -280、底边 -310，与说明行留出 20px 空隙。
            float usableH = 560f;
            float rowH = rows > 1 ? usableH / (rows - 1) : 0f;

            // 【为什么要有上限】层数少时（5 层）层距会到 140，节点之间空得太开、
            //   整张图"散掉"；上限 96 保持聚拢。
            // 【为什么下限是 50】18 层（无尽）时 560/17 = 33 —— 再压缩节点就认不出字了，
            //   此时宁可让图略微超出图区，也不要把节点压成一条线。
            rowH = Mathf.Clamp(rowH, 50f, 96f);

            // 【关键】实际占用高度要重新按 clamp 后的层距算，否则 10 层时
            //   clamp 到 96 → 实际只占 864 > 560，图会以 -432 为中心铺到 -350 以下。
            float actualH = rowH * (rows - 1);
            float bottomY = -actualH * 0.5f + 32f;   // +32：整体上抬，给底层节点让出说明行的空隙

            // 节点尺寸随层距收缩（留 10px 上下缝）
            float boxH = Mathf.Clamp(rowH - 10f, 42f, 68f);
            float boxW = Mathf.Clamp(boxH * 4.3f, 200f, 300f);
            float nameSize = boxH >= 64f ? 20f : 17f;
            float rewSize = boxH >= 64f ? 16f : 14f;

            for (int r = 0; r < rows; r++)
            {
                var nodes = _map.Row(r).ToList();
                if (nodes.Count == 0) continue;

                float y = bottomY + r * rowH;

                // 层标（左侧）
                CreateText(_graphRoot, "Lbl" + r,
                    _kind == Kind.Arcade ? $"第 {r + 1} 层" : $"第 {r + 1} 波",
                    18f, TextDim, new Vector2(-740f, y), new Vector2(120f, 26f), FontStyles.Normal);

                float spacing = 420f;
                float startX = -(nodes.Count - 1) * spacing * 0.5f;

                for (int i = 0; i < nodes.Count; i++)
                {
                    var node = nodes[i];
                    bool isCur = node.id == _map.CurrentId;
                    bool isNext = _choices.Any(n => n.id == node.id);
                    bool chosen =
                        isNext && _choices.Count > 0 && _choices[_choiceIdx].id == node.id;

                    Color bg, txt;
                    if (isCur) { bg = CardFocus; txt = Accent; }
                    else if (chosen) { bg = Accent; txt = new Color(0.12f, 0.10f, 0.03f); }
                    else if (isNext) { bg = CardSel; txt = TextMain; }
                    else if (node.visited) { bg = new Color(0.16f, 0.20f, 0.26f, 0.9f); txt = TextDim; }
                    else { bg = new Color(0.09f, 0.10f, 0.13f, 0.7f); txt = new Color(0.38f, 0.40f, 0.45f); }

                    var box = CreateBox($"N{r}_{i}", new Vector2(startX + i * spacing, y),
                        new Vector2(boxW, boxH), bg);

                    // 可走节点登记进 _nodeVisuals，供左右切换时同步"当前选择"高亮
                    var boxImg = box.GetComponent<Image>();
                    if (boxImg != null && isNext)
                        _nodeVisuals.Add((node, boxImg));

                    // 当前节点加一个明显的"你在这里"标记
                    // 【窄框时缩短前缀】"【当前】"占 4 个字，框窄了会挤掉关卡名
                    string head = isCur ? (boxW >= 260f ? "【当前】" : "▶") 
                                : isNext ? (boxW >= 260f ? "【可选】" : "") : "";
                    CreateText(box, "Name", head + node.label, nameSize, txt,
                        new Vector2(0f, boxH * 0.18f), new Vector2(boxW - 10f, nameSize + 8f), FontStyles.Bold);
                    CreateText(box, "Rew", RewardText(node), rewSize,
                        isNext || isCur ? TextDim : new Color(0.34f, 0.36f, 0.40f),
                        new Vector2(0f, -boxH * 0.18f), new Vector2(boxW - 10f, rewSize + 6f), FontStyles.Normal);

                    // 向上连线：当前节点 → 下一层候选
                    if (isNext && rowH > 20f)
                    {
                        CreateText(_graphRoot, "Up" + r + "_" + i, "^", 18f, Accent,
                            new Vector2(startX + i * spacing, y + rowH * 0.5f),
                            new Vector2(24f, 20f), FontStyles.Bold);
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // 前进
        // ------------------------------------------------------------------

        private void ConfirmGo()
        {
            if (_choices.Count == 0)
            {
                // 路线走完 → 收尾
                CompetitionManager.Instance?.FinishCompetition();
                ClosePanel();
                return;
            }

            var node = _choices[Mathf.Clamp(_choiceIdx, 0, _choices.Count - 1)];

            // 推进地图 + 应用奖励
            _map.Choose(node.id);
            ApplyReward(node);

            ClosePanel();

            var cm = CompetitionManager.Instance;
            if (_kind == Kind.Arcade)
            {
                // 【M20·剧情】每关开打前播本节点的对话 + CG，播完才真正开打。
                // 【顺序】ClosePanel → 剧情 → StartArcadeNode：
                //   剧情面板是赛事独占页（sortingOrder 5100），会在 ClaimInstance 里
                //   顶掉仍存活的路线图；先关掉自己可避免"两层独占页互相关闭"的闪屏。
                StoryDirector.PlayArcadeNode(node, () => cm?.StartArcadeNode(_map, node));
            }
            else
            {
                cm?.StartEndlessNode(_map, node);
            }
        }

        private void ApplyReward(BranchNode node)
        {
            var cm = CompetitionManager.Instance;
            if (cm == null) return;

            switch (node.reward)
            {
                case BranchReward.HealDamage: cm.ApplyArcadeHeal(node.rewardValue); break;
                case BranchReward.ExtraLife: cm.ApplyArcadeExtraLife((int)node.rewardValue); break;
                case BranchReward.ExtraContinue:
                    cm.ApplyArcadeExtraContinue((int)node.rewardValue);
                    cm.ApplyArcadeHeal(15f);
                    break;
                case BranchReward.BonusScore:
                case BranchReward.LowGravity:
                case BranchReward.Giant:
                case BranchReward.SpeedUp:
                    cm.ApplyArcadeBonusScore(Mathf.RoundToInt(node.rewardValue));
                    break;
            }
        }

        // ------------------------------------------------------------------
        // 高亮
        // ------------------------------------------------------------------

        protected override void RefreshHighlights()
        {
            int n = _choiceBtns.Count;   // 前进 = n, 退出 = n+1

            // 候选按钮（索引 0..n-1，位于导航最前）：
            //   当前焦点/选中项用黄色（Accent），与 Tab 的灰白区分开
            for (int i = 0; i < n; i++)
            {
                var img = _choiceBtns[i].targetGraphic as Image;
                if (img == null) continue;

                bool focused = Nav.Index == i;
                bool chosen = i == _choiceIdx;

                img.color = focused ? Accent : (chosen ? CardFocus : CardColor);

                var lb = _choiceBtns[i].GetComponentInChildren<TMP_Text>(true);
                if (lb != null) lb.color = focused || chosen ? TextMain : TextDim;
            }

            // 前进 / 退出（导航最后两格）
            if (_goBtn != null) StyleActionButton(_goBtn, Nav.Index == n);
            if (_exitBtn != null) StyleActionButton(_exitBtn, Nav.Index == n + 1);

            RefreshGraphSelection();
        }

        // 【M16 修复·左右键语义】记录"按方向键之前"焦点在哪一格。
        // 【为什么不能记在 RefreshHighlights 里】基类 Update 的顺序是
        //   Nav.Tick()（几何移动 → 焦点真的变了就立刻 ApplyFocus() → RefreshHighlights()）
        //   → 之后才进 switch 调 OnHorizontal()；等 OnHorizontal 跑起来，Nav.Index 已经是新值了。
        //   只有在 base.Update() 之前抓一份，才知道玩家按键时焦点原本在哪一行。
        private int _navIdxBeforeTick = -1;

        protected override void Update()
        {
            _navIdxBeforeTick = Nav.Index;

            // 【Q26】父级守卫：焦点在候选区时，不允许通过任何路径越过候选区
            //   （防止几何导航/外部 SetIndex 把焦点直接甩到「前进 / 退出」）
            int choiceCount = _choiceBtns.Count;
            if (choiceCount > 0 && Nav.Index >= choiceCount && _navIdxBeforeTick < choiceCount)
                Nav.SetIndex(Mathf.Clamp(_choiceIdx, 0, choiceCount - 1));

            base.Update();
        }

        // 【做什么】同步图上的"当前选中"写法：选中的候选节点亮黄，其余可走节点保持蓝灰
        // 【为什么】图上与底部候选按钮共用同一视觉语言：黄色 = 当前选择
        private void RefreshGraphSelection()
        {
            int? chosenId = _choices.Count > 0 ? _choices[_choiceIdx].id : (int?)null;
            foreach (var (node, img) in _nodeVisuals)
            {
                if (img == null) continue;
                img.color =
                    node.id == chosenId ? Accent : CardSel;
            }
        }

        private static void StyleActionButton(Button b, bool focused)
        {
            var img = b.targetGraphic as Image;
            if (img != null) img.color = focused ? Accent : CardColor;
            var lb = b.GetComponentInChildren<TMP_Text>(true);
            if (lb != null) lb.color = focused ? TextMain : TextDim;
        }

        // 【M16 修复·左右键语义】玩家反馈："方向键左右移动不能在两个选项中移动"。
        // 【根因】浏览态的左右是 NavList 的**几何**移动：score = 水平距离 + |垂直距离| × 3。
        //   候选按钮在 y=-355 那一行，「前进 / 退出」在 y=-432 那一行；
        //   从「补贴点」(x=-285) 按 → 时，「前进」的水平距离只有 115（候选「精英战」是 570），
        //   115 + 77×3 = 346 < 570 → 焦点被吸到下一行的「前进」上，
        //   于是玩家看到的就是"左右键在两个选项之间动不了"。
        // 【修法】按键前焦点在候选行 → 左右只在候选之间切换，并手动把描边/放大/选中拉回来；
        //   按键前焦点在「前进 / 退出」行 → 保留几何导航（它本来就能在这两个之间左右移动）。
        protected override void OnHorizontal(int dir)
        {
            int n = _choiceBtns.Count;
            if (n == 0) return;

            bool wasOnChoice = _navIdxBeforeTick >= 0 && _navIdxBeforeTick < n;
            if (!wasOnChoice) return;

            int target = Mathf.Clamp(_navIdxBeforeTick + dir, 0, n - 1);
            if (target == _navIdxBeforeTick && Nav.Index == target) return;

            _choiceIdx = target;
            if (target < Nav.Items.Count) Nav.SetIndex(target);
            _detailText.text = "当前选择：" + (_choices.Count > target ? RewardText(_choices[target]) : "");
            DrawGraph();
            ApplyFocus();   // 描边/放大/EventSystem 选中一起跟到新候选
        }

        protected override void OnCancel()
        {
            ExitToTitleAndClose();
        }

        // ============================================================
        // 【Q26 修复 2026-12-05】父子焦点隔离（无尽 / 剧情路线页）
        // ------------------------------------------------------------
        // 层级定义：
        //   父级 = 路线候选行（_choiceBtns，唯一能用 ←→ 左右切换的对象）
        //   子级 = 前进 / 退出（只能由"在父级按确认"进入）
        // 规则：
        //   ① 父级内 ←→ 只在候选间移动，绝不落到下一行的动作按钮；
        //   ② 父级内 ↑↓ **原地不动**（本页没有可上下走的兄弟层）；
        //   ③ 在父级按确认 = 锁定当前候选并进入子级（本页真正的"确定"）；
        //   ④ 子级内 ←→ 在「前进 / 退出」之间切；↑ 回到父级。
        // 【副作用说明】原来"↑↓ 直接在候选与按钮间跳"是有意为之的便利，
        //   但它正是主人反馈的"父子穿透"，且会让确认键的语义变得不可预测，
        //   所以按清单要求收紧。
        // ============================================================
        private bool InChildLevel =>
            Nav.Index >= _choiceBtns.Count;   // 索引越过候选区 = 位于动作按钮行

        // 【Q26】父级按确认 = 进入子级（锁定选择），而不是直接"前进"
        //   基类 SubmitCurrent() 会调当前项的 onClick；这里改成两级语义：
        //   父级确认 → 只做"进入子级"，真正的执行留到子级再按一次确认。
        protected override void SubmitCurrent()
        {
            int n = _choiceBtns.Count;

            // 父级：确认 = 锁定当前候选 + 焦点移到「前进」
            if (n > 0 && _navIdxBeforeTick >= 0 && _navIdxBeforeTick < n)
            {
                _choiceIdx = Mathf.Clamp(_navIdxBeforeTick, 0, Mathf.Max(0, _choices.Count - 1));
                _detailText.text = "当前选择：" + (_choices.Count > _choiceIdx ? RewardText(_choices[_choiceIdx]) : "");
                RefreshGraphSelection();
                if (n < Nav.Items.Count) Nav.SetIndex(n);   // 跳到「前进」
                ApplyFocus();
                return;
            }

            base.SubmitCurrent();   // 子级：正常执行按钮
        }

        // 【修复·M16】退出/返回必须"先收赛事、再关面板"。
        //   旧实现只调 CompetitionManager.ExitToTitle()：赛事确实中止了、
        //   GameState 也回到了 Title，但本面板的 Canvas（sortingOrder = 5100）
        //   没有任何人关闭它 → 玩家看到的还是这一页，表现为
        //   "按 K / 点退出都没反应、卡死在这个界面"。
        private void ExitToTitleAndClose()
        {
            SuperSmashLike.Core.CompetitionManager.ExitToTitle();
            ClosePanel();
        }

        private static string RewardText(BranchNode n)
            => BranchMap.RewardLabel(n.reward, n.rewardValue);
    }
}
