using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// TrainingMenuPanel — 训练菜单（Esc 开关）
// 视觉/交互沿用暂停菜单：垂直按钮列 + 黄色选中高亮；行文字显示当前开关状态
//   0 继续（关闭菜单）
//   1 CPU（木桩）   开/关
//   2 无敌          开/关
//   3 慢动作        开/关
//   4 判定框        开/关
//   5 帧数据面板    开/关
//   6 HUD           开/关
//   7 位置 / 状态   > 【M18-B1】打开摆位子页（原"重置位置"）
//   8 退出训练
// 【M18-B1/B2】标签页扩到 4 个：训练 / 摆位·状态 / 预设 / 主菜单
//   摆位页：P1/P2 各 13 行（重置 / 左中右上平台 / XY 微调 / 伤害 0·50·100·150）
//   预设页：保存槽 1-3 / 加载槽 1-3 / 清空全部 / 返回训练页
// 导航：↑↓ / W S / 手柄左摇杆·十字键 移动
//   J / 小键盘1 / 回车 / 空格 / 手柄A 确认
//   K / 小键盘2 / 手柄B 关闭（Esc 由 TrainingModeController 统一 toggle）
// ============================================================
namespace SuperSmashLike.Training
{
    public class TrainingMenuPanel : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Header("每行右侧的 开/关 状态字（留空则自动按名字 Status/State 或文本 开/关 查找）")]
        public TMP_Text[] rowStatusTexts = new TMP_Text[9];

        [Header("Refs")]
        public TrainingModeController controller;
        public TrainingBoxOverlay boxOverlay;
        public TrainingFrameDataPanel framePanel;

        [Header("标签页（横向）")]
        public GameObject trainPage;      // 训练页（现有 9 行）
        public GameObject mainPage;       // 主菜单页
        public Button[] tabButtons;       // 顶部标签按钮
        public TMP_Text tabTitle;         // 当前页名
        public Button[] mainButtons;      // 主菜单页按钮（继续 / 退出训练）

        // 【M18-B1/B2】子页：摆位 / 预设。
        // 【为什么运行时自建而不是让向导摆】这两个页的行数是"每玩家 13 行 × 2"，
        //   写进 TrainingSceneWizard 会让那个 664 行的向导再膨胀一大截，
        //   而且以后调行数还要重跑向导。运行时按同一套按钮模板克隆即可，
        //   外观与现有行完全一致（模板就是 rowButtons[0]）。
        [Header("子页（留空 = 运行时自建）")]
        public GameObject placePage;      // 摆位页（B1）
        public GameObject presetPage;     // 预设页（B2）

        [Header("Rows（按顺序）0继续 1CPU 2无敌 3慢动作 4判定框 5帧数据 6HUD 7重置 8退出")]
        public Button[] rowButtons = new Button[9];
        public TextMeshProUGUI[] rowLabels = new TextMeshProUGUI[9];

        [Header("Nav")]
        [Tooltip("选中高亮色（黄色，与暂停菜单一致）")]
        public Color selectionColor = new Color(1f, 0.85f, 0.2f, 1f);
        public float navRepeatDelay = 0.18f;

        #endregion

        #region 2. 运行时状态

        private int _index;
        private float _nextNav;
        private int _tab;
        private TMP_Text[] _rowStatus;   // 每行右侧的"开/关"状态字
        private SuperSmashLike.UI.MoveListUI _moveList;

        // 【M18-B1/B2】子页导航：每页一组按钮，与 _index 配合做上下选择
        private Button[] _placeButtons;
        private TMP_Text[] _placeLabels;
        private Button[] _presetButtons;
        private TMP_Text[] _presetLabels;
        private bool _subPagesBuilt;

        /// <summary>【M18-B1】按平铺下标触发摆位行（下标 = pid * 13 + row）。</summary>
        private void ActivatePlaceByIndex(int index)
        {
            if (index < 0) return;
            int pid = index / PlaceRowsPerPlayer;
            int row = index % PlaceRowsPerPlayer;
            if (pid > 1) return;
            ActivatePlaceRow(pid, row);
        }

        /// <summary>【M18-B2】按平铺下标触发预设行。</summary>
        private void ActivatePresetByIndex(int index) => ActivatePresetRow(index);

        private Button[] ActiveButtons
        {
            get
            {
                if (_tab == 1) return mainButtons;
                if (_tab == 2) return _placeButtons;
                if (_tab == 3) return _presetButtons;
                return rowButtons;
            }
        }

        #endregion

        #region 3. 生命周期

        private void OnEnable()
        {
            _index = 0;
            // 引用兜底（重排布局后组件引用可能丢失 → 开关点了没反应）
            if (controller == null) controller = Object.FindObjectOfType<TrainingModeController>(true);
            if (boxOverlay == null) boxOverlay = Object.FindObjectOfType<TrainingBoxOverlay>(true);
            if (framePanel == null) framePanel = Object.FindObjectOfType<TrainingFrameDataPanel>(true);

            OrderMainButtons();   // 主菜单按钮按视觉位置(上→下)排序，保证循环顺序与所见一致

            ApplyRowColors();
            ApplyRowClicks();
            StretchStatusTexts();
            Refresh();
            SelectTab(0);
        }

        // 【做什么】取某行的"开/关"状态字：优先用接线，其次自动按名字/内容查找（不再运行时新建）
        private TMP_Text StatusText(int i)
        {
            if (rowStatusTexts != null && i < rowStatusTexts.Length && rowStatusTexts[i] != null)
                return rowStatusTexts[i];

            if (rowButtons != null && i < rowButtons.Length && rowButtons[i] != null)
            {
                foreach (var t in rowButtons[i].GetComponentsInChildren<TMP_Text>(true))
                {
                    if (t == null) continue;
                    var n = t.gameObject.name;
                    if (n.Contains("Status") || n.Contains("State") || t.text == "开" || t.text == "关")
                        return t;
                }
            }
            return null;
        }

        // 【做什么】把每行的状态字拉伸到与按钮一样大
        private void StretchStatusTexts()
        {
            if (rowButtons == null) return;
            for (int i = 0; i < rowButtons.Length; i++)
            {
                var st = StatusText(i);
                if (st == null) continue;
                var rt = st.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
        }

        // 【做什么】切换标签页（横向：训练 / 摆位 / 预设 / 主菜单）
        public void SelectTab(int t)
        {
            _tab = Mathf.Clamp(t, 0, 3);
            BuildSubPagesIfNeeded();
            if (trainPage != null) trainPage.SetActive(_tab == 0);
            if (placePage != null) placePage.SetActive(_tab == 2);
            if (presetPage != null) presetPage.SetActive(_tab == 3);
            if (mainPage != null) mainPage.SetActive(_tab == 1);
            if (tabTitle != null) tabTitle.text = TabName(_tab);

            // 标签按钮：字体黑色 + 选中用"底色高亮"（不再把字变黄）
            if (tabButtons != null)
                for (int i = 0; i < tabButtons.Length; i++)
                {
                    if (tabButtons[i] == null) continue;
                    var tcb = tabButtons[i].colors;
                    bool on = (i == _tab);
                    tcb.normalColor = on ? selectionColor : Color.white;
                    tcb.selectedColor = selectionColor;
                    tcb.highlightedColor = selectionColor;
                    tabButtons[i].colors = tcb;

                    var t2 = tabButtons[i].GetComponentInChildren<TMP_Text>(true);
                    if (t2 != null) t2.color = Color.black;
                }

            _index = 0;
            Refresh();
            if (ActiveButtons != null && ActiveButtons.Length > 0) SelectRow(0);
        }

        private static string TabName(int tab)
        {
            switch (tab)
            {
                case 1: return "主菜单";
                case 2: return "摆位 / 状态";
                case 3: return "预设";
                default: return "训练";
            }
        }

        // 【做什么】主菜单按钮按 RectTransform 的 y 从大到小排序（上→下），
        //   使方向键循环顺序与界面所见一致（不受重排布局影响）
        private void OrderMainButtons()
        {
            if (mainButtons == null || mainButtons.Length < 2) return;
            System.Array.Sort(mainButtons, (a, b) =>
            {
                if (a == null || b == null) return 0;
                var ra = a.GetComponent<RectTransform>();
                var rb = b.GetComponent<RectTransform>();
                float ya = ra != null ? ra.anchoredPosition.y : 0f;
                float yb = rb != null ? rb.anchoredPosition.y : 0f;
                return yb.CompareTo(ya);
            });
        }

        // 【做什么】主菜单动作：按"按钮上显示的文字"分发（与玩家所见一致，不受物体名/顺序影响）
        private void ActivateMain(int i)
        {
            var act = mainButtons;
            if (act == null || i < 0 || i >= act.Length || act[i] == null) return;

            var t = act[i].GetComponentInChildren<TMP_Text>(true);
            string label = t != null ? t.text : "";

            if (label.Contains("出招表")) ShowMoveList();
            else if (label.Contains("重新开始")) RestartGame();
            else if (label.Contains("标题") || label.Contains("退出")) { if (controller != null) controller.ExitTraining(); }
            else { if (controller != null) controller.SetMenu(false); }   // 继续
        }

        private void RestartGame()
        {
            if (controller != null) controller.ExitTraining();
            // 重新开始 → 走"训练流程"（选人→选图→训练），而不是回普通流程
            if (GameManager.Instance != null) GameManager.Instance.RequestTraining();
        }

        private void ShowMoveList()
        {
            // 【注意】出招表面板平时是关闭(未激活)的，必须 includeInactive=true 才找得到
            var ml = Object.FindObjectOfType<SuperSmashLike.UI.MoveListUI>(true);
            if (ml == null) return;

            ml.transform.SetAsLastSibling();   // 置顶：避免被全屏的训练菜单挡住
            var gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            var fd = gs != null ? gs.GetSelection(0) : null;
            ml.ShowFor(fd, 0, true);
        }

        // 【做什么】给每行按钮绑定 onClick（鼠标点击也能用，不只是键盘索引）
        private void ApplyRowClicks()
        {
            if (rowButtons != null)
                for (int i = 0; i < rowButtons.Length; i++)
                {
                    var b = rowButtons[i]; if (b == null) continue;
                    int idx = i;
                    b.onClick.RemoveAllListeners();
                    b.onClick.AddListener(() => Activate(idx));
                }
            if (tabButtons != null)
                for (int i = 0; i < tabButtons.Length; i++)
                {
                    var b = tabButtons[i]; if (b == null) continue;
                    int idx = i;
                    b.onClick.RemoveAllListeners();
                    b.onClick.AddListener(() => SelectTab(idx));
                }
            // 【注意】不再动 mainButtons 的 onClick —— 留给在 Inspector 手动连线（更可靠）
        }

        // ===== 供 Inspector 里给主菜单按钮连线（public）=====
        public void MenuContinue() { if (controller != null) controller.SetMenu(false); }
        public void MenuRestart() => RestartGame();
        public void MenuShowMoveList() => ShowMoveList();
        public void MenuExitTraining() { if (controller != null) controller.ExitTraining(); }

        private void Update()
        {
            // 出招表打开时：由本面板负责响应"关闭"键（出招表自身不处理关闭）
            if (_moveList == null) _moveList = Object.FindObjectOfType<SuperSmashLike.UI.MoveListUI>(true);
            if (_moveList != null && _moveList.gameObject.activeSelf)
            {
                var gp0 = Gamepad.current;
                if (Input.GetKeyDown(KeyCode.K) || Input.GetKeyDown(KeyCode.Keypad2)
                    || (gp0 != null && gp0.buttonEast.wasPressedThisFrame))
                    _moveList.Close();
                return;
            }

            var gp = Gamepad.current;

            // ---- 切换标签页（Q/E 或 手柄 LB/RB）----
            int tabDir = 0;
            if (Input.GetKeyDown(KeyCode.Q) || Input.GetKeyDown(KeyCode.Tab)) tabDir = -1;
            else if (Input.GetKeyDown(KeyCode.E)) tabDir = 1;
            if (tabDir == 0 && gp != null && Time.unscaledTime >= _nextNav)
            {
                if (gp.leftShoulder.wasPressedThisFrame) { tabDir = -1; _nextNav = Time.unscaledTime + navRepeatDelay; }
                else if (gp.rightShoulder.wasPressedThisFrame) { tabDir = 1; _nextNav = Time.unscaledTime + navRepeatDelay; }
            }
            if (tabDir != 0 && tabButtons != null && tabButtons.Length > 0)
            {
                SelectTab((_tab + tabDir + tabButtons.Length) % tabButtons.Length);
                return;
            }

            // ---- 关闭（Esc 由控制器 toggle，这里只管 K/小键盘2/手柄B）----
            if (Input.GetKeyDown(KeyCode.K) || Input.GetKeyDown(KeyCode.Keypad2)
                || (gp != null && gp.buttonEast.wasPressedThisFrame))
            {
                if (controller != null) controller.SetMenu(false);
                return;
            }

            // ---- 确认 / 切换 ----
            if (Input.GetKeyDown(KeyCode.J) || Input.GetKeyDown(KeyCode.Keypad1)
                || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space)
                || (gp != null && gp.buttonSouth.wasPressedThisFrame))
            {
                // 【M18-B1/B2】按当前页分发：训练页走 acti；摆位/预设页走各自的行处理
                if (_tab == 0) Activate(_index);
                else if (_tab == 1) ActivateMain(_index);
                else if (_tab == 2) ActivatePlaceByIndex(_index);
                else if (_tab == 3) ActivatePresetByIndex(_index);
                return;
            }

            // ---- 上下移动 ----
            int dir = 0;
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) dir = -1;
            else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) dir = 1;

            if (dir == 0 && gp != null && Time.unscaledTime >= _nextNav)
            {
                Vector2 nav = gp.leftStick.ReadValue();
                Vector2 dpad = gp.dpad.ReadValue();
                if (dpad.sqrMagnitude > nav.sqrMagnitude) nav = dpad;
                if (nav.y > 0.5f) dir = -1;
                else if (nav.y < -0.5f) dir = 1;
            }

            var act = ActiveButtons;
            if (dir != 0 && act != null && act.Length > 0)
            {
                _index = (_index + dir + act.Length) % act.Length;
                SelectRow(_index);
                _nextNav = Time.unscaledTime + navRepeatDelay;
            }
        }

        #endregion

        #region 4. 行操作

        private void Activate(int i)
        {
            switch (i)
            {
                case 0: if (controller != null) controller.SetMenu(false); break;
                case 1: if (controller != null) controller.SetCpuEnabled(!controller.CpuEnabled); break;
                case 2: if (controller != null) controller.Invincible = !controller.Invincible; break;
                case 3: if (controller != null) controller.SetSlowMo(!controller.SlowMoActive); break;
                case 4: if (boxOverlay != null) boxOverlay.showBoxes = !boxOverlay.showBoxes; break;
                case 5: ToggleFrameData(); break;
                case 6: if (controller != null) controller.SetHudVisible(!controller.HudVisible); break;
                // 【M18-B1】第 7 行由"重置位置"改为"位置 / 状态"→ 打开摆位子页。
                //   重置功能没有丢，它变成了子页第 0 行（P1/P2 各一个"重置到出生点"）。
                case 7: SelectTab(2); break;
                case 8: if (controller != null) controller.ExitTraining(); break;
            }
            Refresh();
        }

        // 【做什么】切换"帧数据"：同时控制 帧数据面板 + 帧数表（统一开关）
        private void ToggleFrameData()
        {
            bool now = !FrameDataVisible();
            if (controller != null) controller.FrameDataOn = now;
            var go = FrameDataTarget();
            if (go != null) go.SetActive(now);
        }

        private bool FrameDataVisible()
        {
            if (controller != null) return controller.FrameDataOn;
            var go = FrameDataTarget();
            return go == null || go.activeSelf;
        }

        private GameObject FrameDataTarget()
        {
            if (framePanel == null) return null;
            return framePanel.frameText != null ? framePanel.frameText.gameObject : framePanel.gameObject;
        }

        // 【做什么】按当前各模块真实状态刷新每行文字
        public void Refresh()
        {
            if (rowLabels == null) return;
            SetLabel(0, "继续");
            SetLabel(1, $"CPU（木桩）   {(controller != null && !controller.CpuEnabled ? "开" : "关")}");
            SetLabel(2, $"无敌   {(controller != null && controller.Invincible ? "开" : "关")}");
            SetLabel(3, $"慢动作   {(controller != null && controller.SlowMoActive ? "开" : "关")}");
            SetLabel(4, $"判定框   {(boxOverlay != null && boxOverlay.showBoxes ? "开" : "关")}");
            SetLabel(5, $"帧数据面板   {(FrameDataVisible() ? "开" : "关")}");
            SetLabel(6, $"HUD   {(controller != null && controller.HudVisible ? "开" : "关")}");
            SetLabel(7, "位置 / 状态   >");
            SetLabel(8, "退出训练");

            // 开关行：开=按钮底色高亮（绿），关=白
            SetRowState(1, controller != null && !controller.CpuEnabled);   // 木桩开 = CPU 冻结
            SetRowState(2, controller != null && controller.Invincible);
            SetRowState(3, controller != null && controller.SlowMoActive);
            SetRowState(4, boxOverlay != null && boxOverlay.showBoxes);
            SetRowState(5, FrameDataVisible());
            // 【M18-B1/B2】标签页扩到 4 个：训练 / 摆位 / 预设 / 主菜单。
            //   原 tabButtons 只有 2 个（训练 / 主菜单），运行时补两个按钮，
            //   外观克隆 tabButtons[0]，位置向右顺延（每个 150 宽 + 20 间距）。
            EnsureFourTabs();
            RefreshSubPageLabels();
        }

        /// <summary>把顶部标签扩到 4 个（幂等）。</summary>
        private void EnsureFourTabs()
        {
            if (tabButtons != null && tabButtons.Length >= 4) return;
            if (tabButtons == null || tabButtons.Length == 0 || tabButtons[0] == null) return;

            var list = new System.Collections.Generic.List<Button>(tabButtons);
            while (list.Count < 4)
            {
                var src = list[0];
                var clone = Instantiate(src.gameObject, src.transform.parent);
                clone.name = $"TabBtn{list.Count}";
                var rt = clone.GetComponent<RectTransform>();
                if (rt != null) rt.anchoredPosition = new Vector2(-85f + 170f * list.Count, 0f);
                var btn = clone.GetComponent<Button>();
                int idx = list.Count;
                if (btn != null)
                {
                    btn.onClick.RemoveAllListeners();
                    btn.onClick.AddListener(() => SelectTab(idx));
                }
                list.Add(btn);
            }

            string[] names = { "训练", "主菜单", "摆位", "预设" };
            for (int i = 0; i < list.Count && i < names.Length; i++)
            {
                var t = list[i].GetComponentInChildren<TMP_Text>(true);
                if (t != null) t.text = names[i];
            }
            tabButtons = list.ToArray();
        }

        /// <summary>【M18-B1/B2】刷新子页标签（摆位页显示坐标/伤害，预设页显示槽摘要）。</summary>
        private void RefreshSubPageLabels()
        {
            // ---- 摆位页 ----
            if (_placeLabels != null && _placeLabels.Length >= PlaceRowsPerPlayer * 2)
            {
                for (int pid = 0; pid < 2; pid++)
                {
                    var f = controller != null ? controller.GetPlayer(pid) : null;
                    string pos = f != null
                        ? $"({f.transform.position.x:0.0}, {f.transform.position.y:0.0})"
                        : "(未就绪)";
                    string dmg = f != null ? $"{f.CurrentDamage:0}%" : "-";
                    string face = f == null ? "-" : (f.isFacingRight ? "右" : "左");
                    string head = $"P{pid + 1}  {pos}  伤害 {dmg}  朝{face}";

                    int b = pid * PlaceRowsPerPlayer;
                    SetSubLabel(_placeLabels, b + 0, $"{head}    重置到出生点");
                    SetSubLabel(_placeLabels, b + 1, "位置：左侧");
                    SetSubLabel(_placeLabels, b + 2, "位置：中央");
                    SetSubLabel(_placeLabels, b + 3, "位置：右侧");
                    SetSubLabel(_placeLabels, b + 4, "位置：上平台");
                    SetSubLabel(_placeLabels, b + 5, "X 微调  -0.5");
                    SetSubLabel(_placeLabels, b + 6, "X 微调  +0.5");
                    SetSubLabel(_placeLabels, b + 7, "Y 微调  -0.5");
                    SetSubLabel(_placeLabels, b + 8, "Y 微调  +0.5");
                    SetSubLabel(_placeLabels, b + 9, "伤害 0%");
                    SetSubLabel(_placeLabels, b + 10, "伤害 50%");
                    SetSubLabel(_placeLabels, b + 11, "伤害 100%");
                    SetSubLabel(_placeLabels, b + 12, "伤害 150%");

                    // 只有"表头行"（第 0 行）加粗，其余保持常规，方便一眼找到分组
                    var lab = _placeLabels[b];
                    if (lab != null) lab.fontStyle = FontStyles.Bold;
                }
            }

            // ---- 预设页 ----
            if (_presetLabels != null && _presetLabels.Length >= PresetRowCount)
            {
                for (int i = 0; i < 3; i++)
                    SetSubLabel(_presetLabels, i, $"保存当前为槽 {i + 1}   [{TrainingPresetStore.SummaryOf(i)}]");
                for (int i = 0; i < 3; i++)
                    SetSubLabel(_presetLabels, 3 + i, $"加载槽 {i + 1}   [{TrainingPresetStore.SummaryOf(i)}]");
                SetSubLabel(_presetLabels, 6, "清空全部预设");
                SetSubLabel(_presetLabels, 7, "返回训练页");
            }
        }

        private static void SetSubLabel(TMP_Text[] arr, int i, string s)
        {
            if (arr == null || i < 0 || i >= arr.Length) return;
            var t = arr[i];
            if (t != null) t.text = s;
        }

        // 【做什么】按开关状态给按钮上底色高亮（开=绿 / 关=白），并在右侧写"开/关"
        // 【注意】"开"高亮与"选中"高亮叠加：选中时用两者混合色
        private void SetRowState(int i, bool on)
        {
            if (rowButtons == null || i >= rowButtons.Length || rowButtons[i] == null) return;
            var b = rowButtons[i];

            var onColor = new Color(0.45f, 0.9f, 0.45f, 1f);
            var cb = b.colors;
            cb.normalColor = on ? onColor : Color.white;
            cb.selectedColor = on ? Color.Lerp(onColor, selectionColor, 0.5f) : selectionColor;
            cb.highlightedColor = cb.selectedColor;
            b.colors = cb;
        }

        private void SetLabel(int i, string s)
        {
            if (rowLabels.Length > i && rowLabels[i] != null) rowLabels[i].text = s;
        }

        // 【做什么】给所有按钮（训练行 / 主菜单行 / 标签）设黄色选中高亮 + 关闭自动导航
        private void ApplyRowColors()
        {
            StyleButtons(rowButtons);
            StyleButtons(mainButtons);
            StyleButtons(tabButtons);
        }

        private void StyleButtons(Button[] arr)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                var b = arr[i];
                if (b == null) continue;
                var nav = b.navigation;
                nav.mode = Navigation.Mode.None;
                b.navigation = nav;

                var cb = b.colors;
                cb.normalColor = Color.white;
                cb.selectedColor = selectionColor;
                cb.highlightedColor = selectionColor;
                cb.pressedColor = selectionColor * 0.8f;
                cb.colorMultiplier = 1f;
                cb.fadeDuration = 0.05f;
                b.colors = cb;
            }
        }

        private void SelectRow(int i)
        {
            var act = ActiveButtons;
            if (act == null || act.Length == 0) return;
            if (i < 0 || i >= act.Length) return;
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(act[i].gameObject);
        }

        #endregion

        #region 5. 【M18-B1/B2】摆位页 / 预设页

        /// <summary>
        /// 运行时构建两个子页。窗口尺寸与现有 trainPage 一致（全屏铺满），
        /// 行模板直接克隆 rowButtons[0]，所以字体、底图、高亮规则跟现有 9 行完全一致。
        /// </summary>
        private void BuildSubPagesIfNeeded()
        {
            if (_subPagesBuilt) return;
            _subPagesBuilt = true;

            if (rowButtons == null || rowButtons.Length == 0 || rowButtons[0] == null) return;

            var parent = rowButtons[0].transform.parent;   // trainPage
            if (parent == null) return;
            var container = parent.parent;                 // menuRoot
            if (container == null) return;

            BuildPlacePage(container);
            BuildPresetPage(container);
        }

        private GameObject CreatePage(Transform menuRoot, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(menuRoot, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            go.SetActive(false);
            return go;
        }

        /// <summary>克隆一行（与 trainPage 的行同款），返回按钮与标签。</summary>
        private Button CloneRow(Transform page, int rowIndex, float y, string text, out TextMeshProUGUI label)
        {
            GameObject go = Instantiate(rowButtons[0].gameObject, page);
            go.name = $"SubRow{rowIndex}";
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, y);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(540f, 40f);

            var btn = go.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                var cb = btn.colors;
                cb.normalColor = Color.white;
                btn.colors = cb;
            }

            label = go.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
            {
                label.text = text;
                label.fontSize = 22;
                label.color = Color.black;
                label.raycastTarget = false;
            }
            return btn;
        }

        // —— 摆位页行定义：每玩家 13 行，P1 在左列、P2 在右列 ——
        //   【为什么做成两列而不是 26 行竖排】26 行竖排在 1080p 下每行只有 ~30px，
        //   再小就读不清；两列各 13 行，行高能保住 40px。
        private const int PlaceRowsPerPlayer = 13;

        private void BuildPlacePage(Transform menuRoot)
        {
            placePage = CreatePage(menuRoot, "PlacePage");
            var list = new System.Collections.Generic.List<Button>();
            var labels = new System.Collections.Generic.List<TMP_Text>();

            for (int pid = 0; pid < 2; pid++)
            {
                float x = pid == 0 ? -270f : 270f;
                for (int r = 0; r < PlaceRowsPerPlayer; r++)
                {
                    float y = 0.84f - r * 0.062f;
                    TextMeshProUGUI lab;
                    var b = CloneRow(placePage.transform, list.Count, y, "", out lab);
                    if (b == null) continue;
                    var rt = b.GetComponent<RectTransform>();
                    rt.anchoredPosition = new Vector2(x, 0f);
                    rt.sizeDelta = new Vector2(500f, 40f);
                    if (lab != null) lab.fontSize = 20;

                    int player = pid;
                    int row = r;
                    b.onClick.AddListener(() => ActivatePlaceRow(player, row));

                    list.Add(b);
                    labels.Add(lab);
                }
            }
            _placeButtons = list.ToArray();
            _placeLabels = labels.ToArray();
        }

        private void ActivatePlaceRow(int pid, int row)
        {
            if (controller == null) return;
            switch (row)
            {
                // 0 = 重置到出生点
                case 0: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Spawn); break;
                // 1..4 = 左 / 中 / 右 / 上平台
                case 1: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Left); break;
                case 2: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Center); break;
                case 3: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Right); break;
                case 4: controller.PlacePlayer(pid, TrainingModeController.PlaceKind.Top); break;
                // 5/6 = X 微调 -/+（每步 0.5）
                case 5: controller.NudgePlayer(pid, -0.5f, 0f); break;
                case 6: controller.NudgePlayer(pid, 0.5f, 0f); break;
                // 7/8 = Y 微调 -/+
                case 7: controller.NudgePlayer(pid, 0f, -0.5f); break;
                case 8: controller.NudgePlayer(pid, 0f, 0.5f); break;
                // 9..12 = 伤害 0 / 50 / 100 / 150
                case 9: controller.SetPlayerDamage(pid, 0f); break;
                case 10: controller.SetPlayerDamage(pid, 50f); break;
                case 11: controller.SetPlayerDamage(pid, 100f); break;
                case 12: controller.SetPlayerDamage(pid, 150f); break;
            }

            // B1/B2 衔接：记住玩家用了哪个预设落点，预设保存时才有值可存
            if (row >= 0 && row <= 4)
                _lastPlace[pid] = (TrainingModeController.PlaceKind)row;

            Refresh();
        }

        // —— 预设页行定义 ——
        //   0..2 保存槽 1..3 / 3..5 加载槽 1..3 / 6 清空全部 / 7 返回训练页
        private const int PresetRowCount = 8;

        private void BuildPresetPage(Transform menuRoot)
        {
            presetPage = CreatePage(menuRoot, "PresetPage");
            var list = new System.Collections.Generic.List<Button>();
            var labels = new System.Collections.Generic.List<TMP_Text>();

            for (int r = 0; r < PresetRowCount; r++)
            {
                float y = 0.66f - r * 0.082f;
                TextMeshProUGUI lab;
                var b = CloneRow(presetPage.transform, r, y, "", out lab);
                if (b == null) continue;
                int row = r;
                b.onClick.AddListener(() => ActivatePresetRow(row));
                list.Add(b);
                labels.Add(lab);
            }
            _presetButtons = list.ToArray();
            _presetLabels = labels.ToArray();
        }

        private void ActivatePresetRow(int row)
        {
            if (controller == null) return;
            if (row >= 0 && row <= 2) { SavePresetToSlot(row); }
            else if (row >= 3 && row <= 5) { LoadPresetFromSlot(row - 3); }
            else if (row == 6) { TrainingPresetStore.ClearAll(); Refresh(); }
            else if (row == 7) { SelectTab(0); }
            Refresh();
        }

        /// <summary>把当前训练状态存进槽（不含暂停状态与菜单开关，见 TrainingPresetStore 注释）。</summary>
        private void SavePresetToSlot(int slot)
        {
            if (controller == null) return;
            var p = new TrainingPreset
            {
                name = $"槽 {slot + 1}",
                cpuEnabled = controller.CpuEnabled,
                invincible = controller.Invincible,
                slowMo = controller.SlowMoActive,
                slowMoScale = controller.slowMoScale,
                showBoxes = boxOverlay != null && boxOverlay.showBoxes,
                frameData = controller.FrameDataOn,
                hud = controller.HudVisible,
                p1Place = (int)_lastPlace[0],
                p2Place = (int)_lastPlace[1],
                p1Damage = DamageOf(controller.player1),
                p2Damage = DamageOf(controller.player2),
                p1FaceRight = controller.player1 != null && controller.player1.isFacingRight,
                p2FaceRight = controller.player2 != null && controller.player2.isFacingRight,
            };
            TrainingPresetStore.SetSlot(slot, p);
            Debug.Log($"[TrainingPreset] 已保存槽 {slot + 1}：{TrainingPresetStore.SummaryOf(slot)}");
        }

        private static float DamageOf(FighterController f) => f != null ? f.CurrentDamage : 0f;

        /// <summary>加载槽：逐项还原。顺序有讲究 —— 先恢复开关，再摆位/伤害。</summary>
        private void LoadPresetFromSlot(int slot)
        {
            var p = TrainingPresetStore.GetSlot(slot);
            if (p == null)
            {
                Debug.Log($"[TrainingPreset] 槽 {slot + 1} 无预设");
                ShowToast($"槽 {slot + 1} 没有预设");
                return;
            }

            controller.SetCpuEnabled(p.cpuEnabled);
            controller.Invincible = p.invincible;
            controller.slowMoScale = Mathf.Clamp(p.slowMoScale, 0.05f, 1f);
            controller.SetSlowMo(p.slowMo);
            controller.FrameDataOn = p.frameData;
            controller.SetHudVisible(p.hud);
            if (boxOverlay != null) boxOverlay.showBoxes = p.showBoxes;

            // 【顺序】摆位会调 ResetToSpawn（清伤害），所以伤害必须在摆位之后设
            controller.PlacePlayer(0, (TrainingModeController.PlaceKind)Mathf.Clamp(p.p1Place, 0, TrainingModeController.PlaceKindCount - 1));
            controller.PlacePlayer(1, (TrainingModeController.PlaceKind)Mathf.Clamp(p.p2Place, 0, TrainingModeController.PlaceKindCount - 1));
            controller.SetPlayerDamage(0, p.p1Damage);
            controller.SetPlayerDamage(1, p.p2Damage);
            controller.SetPlayerFacing(0, p.p1FaceRight);
            controller.SetPlayerFacing(1, p.p2FaceRight);

            _lastPlace[0] = (TrainingModeController.PlaceKind)Mathf.Clamp(p.p1Place, 0, TrainingModeController.PlaceKindCount - 1);
            _lastPlace[1] = (TrainingModeController.PlaceKind)Mathf.Clamp(p.p2Place, 0, TrainingModeController.PlaceKindCount - 1);

            Debug.Log($"[TrainingPreset] 已加载槽 {slot + 1}");
            Refresh();
        }

        // 记录上次用的落点，保存时需要知道"玩家选了哪个预设"
        private readonly TrainingModeController.PlaceKind[] _lastPlace =
            { TrainingModeController.PlaceKind.Spawn, TrainingModeController.PlaceKind.Spawn };

        /// <summary>轻量提示（没有 Toast 系统时退化为 Debug.Log，避免为空提示去新建 UI）。</summary>
        private void ShowToast(string msg)
        {
            if (tabTitle != null)
            {
                tabTitle.text = msg;
                CancelInvoke(nameof(RestoreTabTitle));
                Invoke(nameof(RestoreTabTitle), 1.5f);
            }
            else Debug.Log($"[TrainingMenu] {msg}");
        }

        private void RestoreTabTitle()
        {
            if (tabTitle != null) tabTitle.text = TabName(_tab);
        }

        #endregion
    }
}
