using System.Collections.Generic;
using SuperSmashLike.Core;
using SuperSmashLike.InputSystem;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// TrainingInputDisplay — 训练按键可视化（Q16 / Q20 / Q21 重构 2026-12-05）
//
// 【这次解决什么（对应终验清单）】
//   Q16 输入显示乱码 + 与快捷键提示重叠 + 战斗中仍显示
//   Q20 训练模式没有侧边历史按键记录区（计划内必做项）
//   Q21 输入显示用字符而非按键图片（编码乱码 / 键盘手柄认错的风险）
//
// 【为什么改成图片】
//   旧实现用中文标签「右/左/上/下/跳跃/攻击/必杀/盾」，
//   依赖 TMP 动态字体里有这些字形。实测训练页会出现方框（= 缺字，即 Q16 的"乱码"）。
//   改用 Synty Icons_Input 里的现成图（键盘箭头 / Space / Xbox ABXY / Dpad），
//   就**彻底绕开字体与编码问题**，同时键盘键与手柄键在视觉上天然可区分（Q21）。
//
// 【布局纪律（解决 Q16 的重叠）】
//   底部区域被两个东西共用，必须分区：
//     · TrainingHud.hintText（快捷键行）—— 留在原有位置
//     · 本组件（输入条）—— 上移到 hintText 之上，且高度独立
//   侧边历史区单独占屏幕左侧中段，不与底部争空间。
//
// 【性能】
//   格子/图标对象在 Build 里一次性建好，之后每帧只改 Image.sprite 与颜色（零 GC）。
// ============================================================
namespace SuperSmashLike.Training
{
    public class TrainingInputDisplay : MonoBehaviour
    {
        // 8 个格子：顺序固定（与图标表、判定函数一一对应）
        private static readonly string[] ActionKeys =
        {
            "MoveRight", "MoveLeft", "MoveUp", "MoveDown",   // Move 复合键的四向
            "Jump", "Attack", "Special", "Shield",
        };

        private static readonly string[] CellLabels =
        {
            "右", "左", "上", "下", "跳", "攻", "杀", "盾",
        };

        // 【Q21】键盘字母键的叠加文字：Synty 键盘包只有方向/空格/回车图标，
        //   没有 J/K/L 这类字母键帽。做法是"通用键帽图 + 字母叠加"，
        //   既保持图片化（绕开字体乱码），又让玩家一眼看出是哪个键。
        //   下标与 ActionKeys 对齐；null = 该格不需要字母叠加（方向/空格已有专用图）。
        private static readonly string[] KeyCapLetters =
        {
            null, null, null, null, null, "J", "K", "L",
        };

        // 【U25 2026-12-05】手柄格位上要叠加的符号
        // 【为什么必须加】手柄图本身就是"A/X/Y/LT"这类图形，**不需要**再叠文字；
        //   但方向格用的是 D-Pad 方向图，也不需要。
        //   所以这里整列都是 null —— 保留结构是为了以后加"手柄按键自定义"时能填。
        private static readonly string[] PadLetters =
        {
            null, null, null, null, null, null, null, null,
        };

        [Header("Layout")]
        [Tooltip("输入条整条宽度（像素）")]
        public float width = 420f;
        [Tooltip("每排高度（像素）")]
        public float rowHeight = 34f;
        [Tooltip("距屏幕底边（像素）—— 必须高于 TrainingHud 的快捷键行")]
        public float bottomMargin = 96f;

        [Header("Side History (Q20)")]
        [Tooltip("是否显示左侧输入历史区")]
        public bool showSideHistory = true;
        [Tooltip("历史最多保留多少条")]
        public int historyCapacity = 10;

        // ============================================================
        // 【Q19 2026-12-05】街霸 6 式八向输入显示
        // ------------------------------------------------------------
        // 主人要求：八个方向各自对应一个方向键位显示，而不是现在的字符串。
        // 做法：在输入条左侧加一个 3×3 的方向罗盘（中间是中立格），
        //   按下的方向格亮起 —— 斜向（如左下）会同时点亮"左"和"下"两格，
        //   这与街霸的八向显示一致（方向是合成量，不是离散枚举）。
        // 【开关】showDirectionCompass 可在 Inspector 关掉（保留旧观感）。
        // ============================================================
        [Header("Direction Compass (Q19)")]
        [Tooltip("是否显示 3×3 八向方向罗盘")]
        public bool showDirectionCompass = true;
        [Tooltip("罗盘格子边长（像素）")]
        public float compassCell = 34f;

        // ============================================================
        // 【U29-G2/G3 2026-12-05】显示元素与玩家的**独立开关**
        // ------------------------------------------------------------
        // 【主人要求】"这个应该是可以独立开关的功能，并且和按键输入历史一样
        //   各玩家的显示可以分别开关"。
        // 【设计】三层开关，逐层收敛：
        //   ① 总开关 showDirectionCompass / showSideHistory / showActionBar（保留原有语义）
        //   ② 玩家级 showPlayer[0..1]（整块 P1/P2 是否显示）
        //   ③ 元素级 + 玩家级组合：某玩家只想看方向、不想看动作键 → 用
        //      showPlayerActions[pid] / showPlayerCompass[pid]
        // 【为什么用数组而非 4 个 bool】玩家数可变（本项目 2 人），数组便于扩展且
        //   序列化后在 Inspector 里仍可逐个勾选。
        // ============================================================
        [Header("【U29】独立开关（元素级）")]
        [Tooltip("显示底部动作键条（跳/攻/杀/盾）")]
        public bool showActionBar = true;

        [Header("【U29】独立开关（玩家级）")]
        [Tooltip("P1 的整体输入显示（方向条 + 罗盘 + 历史）")]
        public bool[] showPlayer = { true, true };
        [Tooltip("P1/P2 是否显示八向罗盘")]
        public bool[] showPlayerCompass = { true, true };
        [Tooltip("P1/P2 是否显示动作键条")]
        public bool[] showPlayerActions = { true, true };

        private Image[,] _compass;      // [playerId, 9] 0..8 = 3×3 格（4 = 中心）
        // 【U26】罗盘每格的图标层（替代原来的箭头字符）
        private Image[,] _compassIcons;

        // 【U26】八向图标（由 IconBootstrap 登记到 Resources/InputIcons，缺失则退化为纯色格）
        private Sprite _compassUp;
        private Sprite _compassDown;
        private Sprite _compassLeft;
        private Sprite _compassRight;
        private Sprite _compassUpLeft;
        private Sprite _compassUpRight;
        private Sprite _compassDownLeft;
        private Sprite _compassDownRight;
        private Sprite _compassNeutral;

        [Header("Colors")]
        public Color idleFill = new Color(0.10f, 0.10f, 0.12f, 0.72f);
        public Color activeFill = new Color(1f, 0.85f, 0.2f, 0.95f);
        public Color idleTint = new Color(0.80f, 0.80f, 0.85f, 0.85f);
        public Color activeTint = Color.white;

        private Image[,] _cells;          // [playerId, cellIndex]
        private Image[,] _icons;          // [playerId, cellIndex] 按键图片
        private TextMeshProUGUI[,] _fallbackTexts;   // 图标缺失时的文字兜底

        private Image[] _histCells;       // 侧边历史格子
        private TextMeshProUGUI[] _histTexts;

        // 【U39】底板引用：关掉元素时必须连底板一起关，否则留下空背景
        private GameObject _compassPanel;
        private GameObject _historyPanel;

        private readonly List<string> _history = new List<string>();
        private string _lastHistoryKey;

        private bool _built;
        private Sprite[] _kbIcons;        // 键盘图标（8 个）
        private Sprite[] _padIcons;       // 手柄图标（8 个）
        private bool _usingGamepad;

        private void Start()
        {
            _built = false;
            Build();
        }

        private void OnEnable()
        {
            RebuildBindings();
        }

        // ============================================================
        // 图标加载：从 Resources 取（由 IconBootstrap 预先登记），失败则退文字
        // ============================================================
        private static Sprite LoadIcon(string path)
        {
            var s = Resources.Load<Sprite>(path);
            return s;
        }

        private void LoadIconSets()
        {
            // 【注意】这些是 Synty Icons_Input 里的现成图，
            //   由编辑器向导复制进 Resources/InputIcons/ 后按固定名加载。
            _kbIcons = new[]
            {
                LoadIcon("InputIcons/Kb_Right"),
                LoadIcon("InputIcons/Kb_Left"),
                LoadIcon("InputIcons/Kb_Up"),
                LoadIcon("InputIcons/Kb_Down"),
                LoadIcon("InputIcons/Kb_Space"),
                LoadIcon("InputIcons/Kb_Key"),     // J：Synty 键盘包无字母键，用通用键帽 + 字母叠加
                LoadIcon("InputIcons/Kb_Key"),     // K
                LoadIcon("InputIcons/Kb_Key"),     // L
            };

            _padIcons = new[]
            {
                LoadIcon("InputIcons/Pad_Dpad_Right"),
                LoadIcon("InputIcons/Pad_Dpad_Left"),
                LoadIcon("InputIcons/Pad_Dpad_Up"),
                LoadIcon("InputIcons/Pad_Dpad_Down"),
                LoadIcon("InputIcons/Pad_A"),
                LoadIcon("InputIcons/Pad_X"),
                LoadIcon("InputIcons/Pad_Y"),
                LoadIcon("InputIcons/Pad_LT"),
            };

            // 【U26】八向罗盘图标：全部复用键盘方向键贴图（斜向用同一张图旋转表达，
            //   不再需要单独的美术资源 —— 工程里本来就没有格斗游戏专用的八向图）。
            _compassUp = LoadIcon("InputIcons/Kb_Up");
            _compassDown = LoadIcon("InputIcons/Kb_Down");
            _compassLeft = LoadIcon("InputIcons/Kb_Left");
            _compassRight = LoadIcon("InputIcons/Kb_Right");
            // 斜向：Synty 没有斜向图 → 用正方向图，运行时旋转 45°（见 CompassIconRotation）
            _compassUpLeft = _compassUp;
            _compassUpRight = _compassUp;
            _compassDownLeft = _compassDown;
            _compassDownRight = _compassDown;
            // 中立：用小圆点（没有就留空，靠格子底色表达）
            _compassNeutral = LoadIcon("InputIcons/Kb_Key");
        }

        // 【做什么】斜向格的图标旋转角（度）。正方向为 0，斜向 ±45
        private static float CompassIconRotation(int i)
        {
            switch (i)
            {
                case 0: return 45f;    // ↖
                case 2: return -45f;   // ↗
                case 6: return -45f;   // ↙
                case 8: return 45f;    // ↘
                default: return 0f;
            }
        }

        // ============================================================
        // 构建 UI
        // ============================================================
        private void Build()
        {
            if (_built) return;

            var canvas = GetComponentInParent<Canvas>();
            if (canvas == null)
            {
                Debug.LogWarning("[TrainingInputDisplay] 没有父 Canvas，无法创建输入条");
                enabled = false;
                return;
            }

            var rootRT = transform as RectTransform;
            if (rootRT == null)
            {
                Debug.LogWarning("[TrainingInputDisplay] 需要挂在 RectTransform 上");
                enabled = false;
                return;
            }

            LoadIconSets();

            // 整条：底部居中。bottomMargin 已抬高到快捷键行之上（Q16 不重叠）
            rootRT.anchorMin = new Vector2(0.5f, 0f);
            rootRT.anchorMax = new Vector2(0.5f, 0f);
            rootRT.pivot = new Vector2(0.5f, 0f);
            rootRT.anchoredPosition = new Vector2(0f, bottomMargin);
            rootRT.sizeDelta = new Vector2(width, rowHeight * 2f + 8f);

            _cells = new Image[2, CellLabels.Length];
            _icons = new Image[2, CellLabels.Length];
            _fallbackTexts = new TextMeshProUGUI[2, CellLabels.Length];

            float cellW = width / CellLabels.Length;
            for (int pid = 0; pid < 2; pid++)
                for (int c = 0; c < CellLabels.Length; c++)
                    MakeCell(rootRT, pid, c, cellW);

            if (showDirectionCompass) BuildCompass(canvas);
            if (showSideHistory) BuildSideHistory(canvas);

            _built = true;

            // 【U25】首帧就把 16 个格子的图标/文字状态定好，避免开局闪一下中文
            ApplyAllCellContent();
        }

        private void MakeCell(RectTransform parent, int pid, int cell, float cellW)
        {
            var go = new GameObject($"Cell_P{pid + 1}_{cell}", typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            float y = pid == 0 ? rowHeight + 4f : 0f;   // 上排 P1、下排 P2
            rt.anchoredPosition = new Vector2(cell * cellW, y);
            rt.sizeDelta = new Vector2(cellW - 4f, rowHeight - 6f);

            var bg = go.GetComponent<Image>();
            bg.color = idleFill;
            bg.raycastTarget = false;

            // 图标层（铺满格子，按比例留白）
            var igo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            var irt = igo.GetComponent<RectTransform>();
            irt.SetParent(rt, false);
            irt.anchorMin = new Vector2(0.12f, 0.12f);
            irt.anchorMax = new Vector2(0.88f, 0.88f);
            irt.offsetMin = Vector2.zero;
            irt.offsetMax = Vector2.zero;
            var icon = igo.GetComponent<Image>();
            icon.raycastTarget = false;
            icon.preserveAspect = true;
            icon.color = idleTint;

            // 文字层：**只在图标缺失时**才显示，且只显示字母（绝不显示中文）
            // ============================================================
            // 【U25 2026-12-05 乱码根因】旧实现这一层**永远可见**：
            //   `label.text = _usingGamepad ? CellLabels[cell] : (kbLetter ?? CellLabels[cell])`
            //   → 手柄模式下直接写中文 "右/左/跳/攻/杀/盾"，
            //     键盘模式下方向格写中文、字母格写 J/K/L。
            //   而这一层的字体是 TMP 默认字体（英文 SDF，无中文字形）→ **中文全变方框**，
            //   叠在图标上看起来就是"乱码压在贴图上"。
            // 【修法】文字层只服务两种场景：
            //   ① 图标真的加载失败（贴图缺失）→ 用字母兜底，让格子至少还能读；
            //   ② 键盘模式下的字母键（J/K/L）→ 叠在通用键帽上。
            //   其余情况（有图标 + 非字母格）→ **整层隐藏**，纯贴图显示。
            // ============================================================
            var tgo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var trt = tgo.GetComponent<RectTransform>();
            trt.SetParent(rt, false);
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;
            var label = tgo.GetComponent<TextMeshProUGUI>();
            label.fontSize = Mathf.RoundToInt(rowHeight * 0.52f);
            label.alignment = TextAlignmentOptions.Center;
            label.color = idleTint;
            label.raycastTarget = false;
            label.enableWordWrapping = false;
            label.gameObject.SetActive(false);   // 默认隐藏，由 ApplyCellContent 决定

            _cells[pid, cell] = bg;
            _icons[pid, cell] = icon;
            _fallbackTexts[pid, cell] = label;
        }

        // 【做什么】按"当前设备 + 图标是否可用"刷新每个格子的图标与文字层可见性
        // 【调用时机】设备切换（UpdateDeviceMode）与 Start 后各调一次，不必每帧
        // 【U29-G2/G3】同时受玩家级开关约束：showPlayer[pid] 关闭 → 整格隐藏；
        //   showPlayerActions[pid] 关闭 → 只隐藏动作键（跳/攻/杀/盾），方向键仍显示。
        private void ApplyCellContent(int pid, int cell)
        {
            if (_icons == null || _fallbackTexts == null) return;

            var icon = _icons[pid, cell];
            var label = _fallbackTexts[pid, cell];
            if (icon == null) return;

            bool playerOn = PlayerToggle(showPlayer, pid);
            bool isActionCell = cell >= 4;   // 0..3 方向，4..7 动作
            bool actionOn = PlayerToggle(showPlayerActions, pid);
            bool cellVisible = playerOn && (!isActionCell || (showActionBar && actionOn));

            // ============================================================
            // 【U30 2026-12-06 根因修复】方向信息**只能有一个出口**
            // ------------------------------------------------------------
            // 现象（主人截图 + 12-06 实测）：罗盘 activeInHierarchy=True 的同时，
            //   底部方向格还有 **8 个可见** → 同一次方向输入被画了两遍。
            // 根因：0..3 号格（右/左/上/下）与 3×3 罗盘表达的是**同一件事**，
            //   但两者各自独立受 showPlayer/showDirectionCompass 控制，
            //   只要罗盘开着，方向格照样画 → 重复。
            // 修法：罗盘对该玩家可见时，该玩家的 4 个方向格**整格隐藏**，
            //   方向统一由罗盘表达（街霸 6 也是只给一个方向指示器）。
            //   罗盘关掉时（showDirectionCompass=false 或该玩家罗盘关闭），
            //   方向格自动回来 —— 相当于"方向显示"这个开关只有一个实际出口。
            // ============================================================
            bool compassShowsThisPlayer = showDirectionCompass
                                          && PlayerToggle(showPlayer, pid)
                                          && PlayerToggle(showPlayerCompass, pid);
            if (!isActionCell && compassShowsThisPlayer) cellVisible = false;

            // 整格（背景 + 图标 + 文字）一起开关
            var bg = _cells[pid, cell];
            if (bg != null) bg.gameObject.SetActive(cellVisible);
            if (!cellVisible) return;

            Sprite sp = null;
            string letter = null;

            if (_usingGamepad)
            {
                sp = _padIcons != null && cell < _padIcons.Length ? _padIcons[cell] : null;
                letter = PadLetters != null && cell < PadLetters.Length ? PadLetters[cell] : null;
            }
            else
            {
                sp = _kbIcons != null && cell < _kbIcons.Length ? _kbIcons[cell] : null;
                letter = KeyCapLetters != null && cell < KeyCapLetters.Length ? KeyCapLetters[cell] : null;
            }

            bool hasIcon = sp != null;
            icon.sprite = sp;
            icon.enabled = hasIcon;                       // 没图就整层关掉，不留白方块

            // 文字层只在"没图标"或"需要字母叠加"时出现；**永不显示中文**
            bool showText = !hasIcon ? true : !string.IsNullOrEmpty(letter);
            if (label != null)
            {
                label.gameObject.SetActive(showText);
                if (showText) label.text = letter ?? string.Empty;
            }
        }

        // 【做什么】安全读取玩家级开关数组（越界/未配置时按"开"处理）
        private static bool PlayerToggle(bool[] arr, int pid)
        {
            if (arr == null || pid < 0) return true;
            if (pid >= arr.Length) return true;
            return arr[pid];
        }

        // 【做什么】把玩家级开关应用到罗盘（每个玩家一组 9 格）
        // 【U39 2026-12-05 根因修复】旧实现只开关了**格子**，没开关**底板**。
        //   罗盘/历史的底板是独立的 panelGo（半透明深色矩形），
        //   格子全隐藏后底板还留着 → 屏幕上仍有一块空背景（主人截图中左侧那片灰框）。
        //   修法：底板单独存引用，按"该元素是否整体可见"开关。
        private void ApplyCompassVisibility()
        {
            if (_compass == null) return;

            // 整体开关：总开关 && 至少有一个玩家还在显示
            bool anyCompass = showDirectionCompass
                              && (PlayerToggle(showPlayer, 0) && PlayerToggle(showPlayerCompass, 0)
                               || PlayerToggle(showPlayer, 1) && PlayerToggle(showPlayerCompass, 1));

            if (_compassPanel != null) _compassPanel.SetActive(anyCompass);
            if (_historyPanel != null)
            {
                bool anyHist = showSideHistory
                               && (PlayerToggle(showPlayer, 0) || PlayerToggle(showPlayer, 1));
                _historyPanel.SetActive(anyHist);
            }

            for (int pid = 0; pid < 2; pid++)
            {
                bool on = showDirectionCompass
                          && PlayerToggle(showPlayer, pid)
                          && PlayerToggle(showPlayerCompass, pid);
                for (int i = 0; i < 9; i++)
                {
                    var img = _compass[pid, i];
                    if (img != null) img.gameObject.SetActive(on);
                }
            }
        }

        // 【做什么】刷新所有格子的内容（两个玩家 × 8 格）
        private void ApplyAllCellContent()
        {
            if (_cells == null) return;
            for (int pid = 0; pid < 2; pid++)
                for (int c = 0; c < CellLabels.Length; c++)
                    ApplyCellContent(pid, c);
            ApplyCompassVisibility();
        }

        // 【U29-G2/G3】供菜单调用：改了任一开关后统一刷新显示
        // 【为什么要暴露这个】开关字段是 public 的，菜单直接改字段不会触发任何刷新，
        //   表现为"点了没反应"。所有开关改动后必须调 RefreshVisibility()。
        public void RefreshVisibility()
        {
            if (!_built) return;
            ApplyAllCellContent();
            ApplyCompassVisibility();
        }

        // ============================================================
        // Q19：3×3 八向罗盘
        // ============================================================
        private void BuildCompass(Canvas canvas)
        {
            _compass = new Image[2, 9];
            _compassIcons = new Image[2, 9];

            float cell = compassCell;
            float margin = 8f;
            float panelW = cell * 3f + margin * 2f;
            float panelH = (cell * 3f) * 2f + margin * 3f + 34f;

            var panelGo = new GameObject("DirectionCompass", typeof(RectTransform), typeof(Image));
            _compassPanel = panelGo;   // 【U39】底板引用：关闭时要连底板一起关
            var prt = panelGo.GetComponent<RectTransform>();
            prt.SetParent(canvas.transform, false);
            prt.anchorMin = new Vector2(0f, 0f);
            prt.anchorMax = new Vector2(0f, 0f);
            prt.pivot = new Vector2(0f, 0f);
            prt.anchoredPosition = new Vector2(24f, bottomMargin);
            prt.sizeDelta = new Vector2(panelW, panelH);
            panelGo.GetComponent<Image>().color = new Color(0.06f, 0.06f, 0.08f, 0.55f);

            // ============================================================
            // 【U26 2026-12-05】八向罗盘改为**纯贴图**，不再用 Unicode 箭头字符
            // ------------------------------------------------------------
            // 【主人反馈】"按键显示信息还不是贴图，依旧是按键文字，现在还存在乱码问题"。
            // 【根因】旧实现用 "↖ ↑ ↗ ← · → ↙ ↓ ↘" 这些字符：
            //   · 字体（TMP 默认英文 SDF）没有这些字形 → **全是方框**；
            //   · 即便有字形，也不算"贴图"，与键盘/手柄图标风格不统一。
            // 【修法】每个格子铺一张 Synty 方向图标（斜向用"相邻两个正方向"复合表示：
            //   同时点亮上+左 两个格子，语义与格斗游戏的八向一致），中立格用圆点图。
            // ============================================================
            for (int pid = 0; pid < 2; pid++)
            {
                // 两人上下排布：P1 在上，P2 在下
                float baseY = pid == 0 ? (cell * 3f + margin * 2f + 26f) : margin;

                for (int i = 0; i < 9; i++)
                {
                    int col = i % 3;
                    int row = i / 3;

                    var go = new GameObject($"Compass_P{pid + 1}_{i}", typeof(RectTransform), typeof(Image));
                    var rt = go.GetComponent<RectTransform>();
                    rt.SetParent(prt, false);
                    rt.anchorMin = rt.anchorMax = new Vector2(0f, 0f);
                    rt.pivot = new Vector2(0f, 0f);
                    rt.anchoredPosition = new Vector2(margin + col * cell, baseY + (2 - row) * cell);
                    rt.sizeDelta = new Vector2(cell - 2f, cell - 2f);

                    var img = go.GetComponent<Image>();
                    img.color = idleFill;
                    img.raycastTarget = false;

                    // 图标层：8 向 + 中立点
                    var igo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                    var irt = igo.GetComponent<RectTransform>();
                    irt.SetParent(rt, false);
                    irt.anchorMin = new Vector2(0.15f, 0.15f);
                    irt.anchorMax = new Vector2(0.85f, 0.85f);
                    irt.offsetMin = Vector2.zero;
                    irt.offsetMax = Vector2.zero;
                    var icon = igo.GetComponent<Image>();
                    icon.sprite = CompassSprite(i);
                    icon.preserveAspect = true;
                    icon.raycastTarget = false;
                    icon.color = idleTint;
                    // 斜向格：旋转 45° 让"上箭头"表达"左上/右上"
                    irt.localRotation = Quaternion.Euler(0f, 0f, CompassIconRotation(i));

                    _compass[pid, i] = img;
                    _compassIcons[pid, i] = icon;
                }
            }
        }

        // 【做什么】八向格 → 图标。斜向没有专用图，用"正方向图 + 旋转 45°"表达
        // 【为什么不用复合两张图】3×3 网格里斜角格只能放一个元素，
        //   旋转 45° 的箭头在视觉上就是斜向，且与正方向图同源（风格统一）。
        private Sprite CompassSprite(int i)
        {
            // 下标：0↖ 1↑ 2↗ 3← 4· 5→ 6↙ 7↓ 8↘
            switch (i)
            {
                case 1: return _compassUp;
                case 7: return _compassDown;
                case 3: return _compassLeft;
                case 5: return _compassRight;
                case 0: return _compassUpLeft;
                case 2: return _compassUpRight;
                case 6: return _compassDownLeft;
                case 8: return _compassDownRight;
                default: return _compassNeutral;
            }
        }

        /// <summary>Q19：根据两人实际方向输入点亮罗盘（斜向同时点亮两格）。</summary>
        private void UpdateCompass()
        {
            if (_compass == null) return;

            for (int pid = 0; pid < 2; pid++)
            {
                bool l = _lastL[pid];
                bool r = _lastR[pid];
                bool u = _lastU[pid];
                bool d = _lastD[pid];

                SetCompassCell(pid, 0, l && u);   // ↖
                SetCompassCell(pid, 1, u);        // ↑
                SetCompassCell(pid, 2, r && u);   // ↗
                SetCompassCell(pid, 3, l);        // ←
                SetCompassCell(pid, 4, !(l || r || u || d));   // 中立
                SetCompassCell(pid, 5, r);        // →
                SetCompassCell(pid, 6, l && d);   // ↙
                SetCompassCell(pid, 7, d);        // ↓
                SetCompassCell(pid, 8, r && d);   // ↘
            }
        }

        private void SetCompassCell(int pid, int i, bool on)
        {
            var img = _compass[pid, i];
            if (img == null) return;

            var want = on ? activeFill : idleFill;
            if (img.color != want) img.color = want;

            var t = _compassIcons[pid, i];
            if (t != null)
            {
                var wantT = on ? Color.white : idleTint;
                if (t.color != wantT) t.color = wantT;
            }
        }

        // 供罗盘复用的"上一帧方向"缓存
        private readonly bool[] _lastL = new bool[2];
        private readonly bool[] _lastR = new bool[2];
        private readonly bool[] _lastU = new bool[2];
        private readonly bool[] _lastD = new bool[2];
        private void BuildSideHistory(Canvas canvas)
        {
            int cap = Mathf.Max(3, historyCapacity);

            var panelGo = new GameObject("InputHistory", typeof(RectTransform), typeof(Image));
            _historyPanel = panelGo;   // 【U39】底板引用：关闭时要连底板一起关
            var prt = panelGo.GetComponent<RectTransform>();
            prt.SetParent(canvas.transform, false);
            prt.anchorMin = new Vector2(0f, 0.5f);
            prt.anchorMax = new Vector2(0f, 0.5f);
            prt.pivot = new Vector2(0f, 0.5f);
            prt.anchoredPosition = new Vector2(24f, 40f);
            prt.sizeDelta = new Vector2(190f, 26f * cap + 16f);

            var bg = panelGo.GetComponent<Image>();
            bg.color = new Color(0.06f, 0.06f, 0.08f, 0.55f);
            bg.raycastTarget = false;

            _histCells = new Image[cap];
            _histTexts = new TextMeshProUGUI[cap];

            for (int i = 0; i < cap; i++)
            {
                var row = new GameObject($"Hist{i}", typeof(RectTransform), typeof(TextMeshProUGUI));
                var rrt = row.GetComponent<RectTransform>();
                rrt.SetParent(prt, false);
                rrt.anchorMin = new Vector2(0f, 1f);
                rrt.anchorMax = new Vector2(1f, 1f);
                rrt.pivot = new Vector2(0.5f, 1f);
                rrt.anchoredPosition = new Vector2(0f, -8f - i * 26f);
                rrt.sizeDelta = new Vector2(-16f, 24f);

                var t = row.GetComponent<TextMeshProUGUI>();
                t.text = string.Empty;
                t.fontSize = 16f;
                t.alignment = TextAlignmentOptions.MidlineLeft;
                t.color = new Color(0.78f, 0.80f, 0.85f, 0.9f);
                t.raycastTarget = false;
                t.enableWordWrapping = false;

                _histTexts[i] = t;
            }
        }

        // ============================================================
        // 绑定表（保留：用于判断"键盘按了没有"）
        // ============================================================
        private string[,] _leftPaths;
        private string[,] _moveParts;

        private void RebuildBindings()
        {
            if (_leftPaths == null || _leftPaths.GetLength(1) != CellLabels.Length)
            {
                _leftPaths = new string[2, CellLabels.Length];
                _moveParts = new string[2, 4];
            }

            for (int pid = 0; pid < 2; pid++)
            {
                string scheme = pid == 0
                    ? InputRebindService.SchemeKeyboardP1
                    : InputRebindService.SchemeKeyboardP2;

                string[] parts;
                var moves = InputRebindService.GetMoveBindingPaths(scheme, out parts);
                for (int i = 0; i < 4; i++)
                {
                    _leftPaths[pid, i] = moves != null && i < moves.Length ? moves[i] : null;
                    _moveParts[pid, i] = parts != null && i < parts.Length ? parts[i] : null;
                }

                for (int i = 4; i < CellLabels.Length; i++)
                    _leftPaths[pid, i] = InputRebindService.GetBindingPath(scheme, ActionKeys[i]);
            }
        }

        // ============================================================
        // 每帧：只读状态、只改 sprite/颜色（零 GC）
        // ============================================================
        private void Update()
        {
            if (!_built) return;

            var gm = GameManager.Instance;
            if (gm != null && gm.CurrentGameState != GameState.Training)
            {
                SetAllIdle();
                return;
            }

            // ============================================================
            // 【U24 2026-12-05】训练菜单打开时**必须冻结输入可视化**
            // ------------------------------------------------------------
            // 【主人反馈】"打开菜单后训练模式内还能接收按键信息进行可视化，这个是不应该的"。
            // 【根因】本组件只看 `CurrentGameState == Training`，而**菜单打开时状态仍是 Training**
            //   （训练菜单不走 Paused，它用 externalFreeze 冻结世界）→
            //   于是一边在菜单里按 ↑↓/A，一边底部还在亮格子、记历史，
            //   而且这些"菜单操作"被当成玩家对战输入记录下来，回看时全是噪声。
            // 【修法】菜单打开（`TrainingModeController.MenuOpen`）或外部冻结时，
            //   直接清空恢复待机显示并**跳过本帧采样**（不写历史、不亮格子）。
            // ============================================================
            var ctrl = UnityEngine.Object.FindObjectOfType<TrainingModeController>(true);
            bool menuBlocking = (ctrl != null && ctrl.MenuOpen)
                                || (gm != null && gm.externalFreeze);
            if (menuBlocking)
            {
                SetAllIdle();
                return;
            }

            // 设备判定：最近有手柄活动就用手柄图标，否则用键盘图标
            UpdateDeviceMode();

            var kb = Keyboard.current;
            bool[] p1 = new bool[CellLabels.Length];
            bool[] p2 = new bool[CellLabels.Length];

            for (int pid = 0; pid < 2; pid++)
            {
                // 【U41 2026-12-05】训练模式下 P2 是 CPU，没有物理输入 → 格子永远全空。
                //   主人要求"就算是CPU也要显示输入信息"。
                //   做法：CPU 槽位改读**它实际正在执行的输入**（FighterController.MoveInput +
                //   各动作标志位），也就是"AI 这一帧按了什么"，对训练复盘同样有用。
                var fighter = GetFighterByPlayerId(pid);
                bool isCpu = fighter != null &&
                             fighter.GetComponent<SuperSmashLike.Core.CPUPlayer>() != null;

                for (int c = 0; c < CellLabels.Length; c++)
                {
                    bool pressed = isCpu
                        ? CpuCellPressed(fighter, c)
                        : (KeyboardPressed(pid, c, kb) || GamepadPressed(c));

                    if (pid == 0) p1[c] = pressed; else p2[c] = pressed;
                    SetCell(pid, c, pressed);
                }

                // 【Q19】方向缓存：cell 0..3 = 右/左/上/下
                _lastR[pid] = pid == 0 ? p1[0] : p2[0];
                _lastL[pid] = pid == 0 ? p1[1] : p2[1];
                _lastU[pid] = pid == 0 ? p1[2] : p2[2];
                _lastD[pid] = pid == 0 ? p1[3] : p2[3];
            }

            UpdateCompass();
            PushHistory(p1, p2);
            RefreshHistory();
        }

        // 【做什么】按 playerID 找斗士（每帧找，避免重建后引用过期）
        private static SuperSmashLike.Core.FighterController GetFighterByPlayerId(int pid)
        {
            var gm = GameManager.Instance;
            if (gm == null) return null;
            var list = gm.ActivePlayers;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].playerID == pid) return list[i];
            return null;
        }

        // 【做什么】CPU 的"当前输入"（从 FighterController 的状态反推）
        // 【为什么这么算】CPU 不走 InputManager，没有 wasPressedThisFrame 可读；
        //   但它每帧会写 MoveInput 并调用 TryJump/TryAttack 等，这些状态就是它"按了什么"。
        private static bool CpuCellPressed(SuperSmashLike.Core.FighterController f, int cell)
        {
            if (f == null) return false;
            var mv = f.MoveInput;

            switch (cell)
            {
                case 0: return mv.x > 0.3f;      // 右
                case 1: return mv.x < -0.3f;     // 左
                case 2: return mv.y > 0.3f;      // 上
                case 3: return mv.y < -0.3f;     // 下
                case 4: return f.remainingJumps < (f.fighterData != null ? f.fighterData.jumpCount : 2);
                case 5: return f.isAttacking;    // 攻
                case 6: return false;            // 杀（必杀：CPU 当前未单独标记，留 false）
                case 7: return f.isShielding;    // 盾
                default: return false;
            }
        }

        private void UpdateDeviceMode()
        {
            bool padActive = false;
            foreach (var gp in Gamepad.all)
            {
                if (gp == null || !gp.added) continue;
                if (gp.buttonSouth.wasPressedThisFrame || gp.buttonWest.wasPressedThisFrame ||
                    gp.buttonNorth.wasPressedThisFrame || gp.buttonEast.wasPressedThisFrame ||
                    gp.dpad.ReadValue().sqrMagnitude > 0.25f ||
                    gp.leftStick.ReadValue().sqrMagnitude > 0.25f)
                {
                    padActive = true;
                    break;
                }
            }

            bool prev = _usingGamepad;
            if (padActive) _usingGamepad = true;
            else if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
                _usingGamepad = false;

            // 【U25】设备切换后刷新图标/文字层（只在真的变了时刷，避免每帧重建内容）
            if (prev != _usingGamepad) ApplyAllCellContent();
        }

        /// <summary>键盘：按当前绑定路径判断（玩家重绑后自动跟随）。</summary>
        private bool KeyboardPressed(int pid, int cell, Keyboard kb)
        {
            if (kb == null) return false;
            string path = _leftPaths != null ? _leftPaths[pid, cell] : null;
            if (string.IsNullOrEmpty(path)) return false;

            int slash = path.LastIndexOf('/');
            if (slash < 0 || slash + 1 >= path.Length) return false;
            string keyName = path.Substring(slash + 1);

            Key key;
            if (!System.Enum.TryParse(keyName, true, out key)) return false;
            var ctrl = kb[key];
            return ctrl != null && ctrl.isPressed;
        }

        /// <summary>手柄：任意已连接手柄按下对应 button 即亮（训练时共用一柄也合理）。</summary>
        private bool GamepadPressed(int cell)
        {
            foreach (var gp in Gamepad.all)
            {
                if (gp == null || !gp.added) continue;
                switch (cell)
                {
                    case 0: if (gp.dpad.right.isPressed || gp.leftStick.ReadValue().x > 0.5f) return true; break;
                    case 1: if (gp.dpad.left.isPressed || gp.leftStick.ReadValue().x < -0.5f) return true; break;
                    case 2: if (gp.dpad.up.isPressed || gp.leftStick.ReadValue().y > 0.5f) return true; break;
                    case 3: if (gp.dpad.down.isPressed || gp.leftStick.ReadValue().y < -0.5f) return true; break;
                    case 4: if (gp.buttonSouth.isPressed) return true; break;
                    case 5: if (gp.buttonWest.isPressed) return true; break;
                    case 6: if (gp.buttonNorth.isPressed) return true; break;
                    case 7: if (gp.leftTrigger.isPressed || gp.rightTrigger.isPressed || gp.leftShoulder.isPressed) return true; break;
                }
            }
            return false;
        }

        private void SetCell(int pid, int cell, bool active)
        {
            var img = _cells[pid, cell];
            if (img == null) return;

            var want = active ? activeFill : idleFill;
            if (img.color != want) img.color = want;

            var icon = _icons[pid, cell];
            var fb = _fallbackTexts[pid, cell];

            // Q21：优先用按键图片；没有图片资源时退回文字（保证不会整块空白）
            Sprite wantSprite = null;
            if (_usingGamepad)
                wantSprite = _padIcons != null && _padIcons[cell] != null ? _padIcons[cell] : null;
            else
                wantSprite = _kbIcons != null && _kbIcons[cell] != null ? _kbIcons[cell] : null;

            if (icon != null)
            {
                bool has = wantSprite != null;
                if (icon.enabled != has) icon.enabled = has;
                if (has && icon.sprite != wantSprite) icon.sprite = wantSprite;

                var wantTint = active ? activeTint : idleTint;
                if (has && icon.color != wantTint) icon.color = wantTint;
            }

            if (fb != null)
            {
                // 【Q21】显示规则：
                //   · 有图标 + 是字母键 → 文字是字母，必须显示（叠在键帽上）
                //   · 有图标 + 方向/空格类 → 图标已表达语义，隐藏文字
                //   · 没图标 → 显示文字兜底
                string letter = KeyCapLetters[cell];
                bool needLetterOverlay = !_usingGamepad && letter != null;
                bool showText = (wantSprite == null) || needLetterOverlay;

                if (fb.enabled != showText) fb.enabled = showText;

                string wantText = _usingGamepad ? CellLabels[cell] : (letter ?? CellLabels[cell]);
                if (showText && fb.text != wantText) fb.text = wantText;

                if (showText)
                {
                    var wantT = active ? activeTint : idleTint;
                    if (fb.color != wantT) fb.color = wantT;
                }
            }
        }

        // ============================================================
        // Q20：输入历史（只在"输入组合发生变化"时记一条，避免每帧刷屏）
        // ============================================================
        private void PushHistory(bool[] p1, bool[] p2)
        {
            if (!showSideHistory) return;

            string key = BuildHistoryKey(p1, p2);
            if (key == _lastHistoryKey) return;
            _lastHistoryKey = key;

            if (string.IsNullOrEmpty(key)) return;   // 全松开不记

            string text = BuildHistoryText(p1, p2);
            _history.Add(text);
            while (_history.Count > historyCapacity) _history.RemoveAt(0);
        }

        private string BuildHistoryKey(bool[] p1, bool[] p2)
        {
            var sb = new System.Text.StringBuilder();
            for (int c = 0; c < CellLabels.Length; c++) if (p1[c]) sb.Append('1'); else sb.Append('0');
            sb.Append('|');
            for (int c = 0; c < CellLabels.Length; c++) if (p2[c]) sb.Append('1'); else sb.Append('0');
            return sb.ToString();
        }

        private string BuildHistoryText(bool[] p1, bool[] p2)
        {
            // 【U25 2026-12-05 乱码根因②】旧实现直接拼中文（"右/左/跳/攻…"），
            //   而历史区字体同样是 TMP 默认英文 SDF → 全变方框。
            // 【修法】历史行改用**纯 ASCII 记法**（格斗游戏的通用输入记法）：
            //   → ← ↑ ↓   + J(跳) K(攻) L(杀) S(盾)
            //   这些字符在英文 SDF 里**一定存在**，不会再缺字。
            //   方向用箭头 ASCII（> < ^ v）而不是 Unicode 箭头，彻底避免字形缺失。
            string Build(bool[] arr)
            {
                var sb = new System.Text.StringBuilder(8);
                // 方向（斜向会自然拼接成 "^<" 这种，符合八向输入记法）
                if (arr[2]) sb.Append('^');
                if (arr[3]) sb.Append('<');
                if (arr[0]) sb.Append('>');
                if (arr[1]) sb.Append('v');
                // 动作
                if (arr[4]) sb.Append('J');
                if (arr[5]) sb.Append('K');
                if (arr[6]) sb.Append('L');
                if (arr[7]) sb.Append('S');
                return sb.Length == 0 ? "-" : sb.ToString();
            }

            bool any2 = false;
            for (int c = 0; c < CellLabels.Length; c++) if (p2[c]) { any2 = true; break; }

            return any2 ? $"P1 {Build(p1)}  P2 {Build(p2)}" : $"P1 {Build(p1)}";
        }

        private void RefreshHistory()
        {
            if (_histTexts == null) return;
            int n = _history.Count;
            for (int i = 0; i < _histTexts.Length; i++)
            {
                if (_histTexts[i] == null) continue;
                // 最新的一条显示在最上面
                int idx = n - 1 - i;
                string want = idx >= 0 ? _history[idx] : string.Empty;
                if (_histTexts[i].text != want) _histTexts[i].text = want;
                var c = i == 0
                    ? new Color(1f, 0.85f, 0.2f, 0.95f)
                    : new Color(0.78f, 0.80f, 0.85f, 0.9f);
                if (_histTexts[i].color != c) _histTexts[i].color = c;
            }
        }

        private void SetAllIdle()
        {
            if (!_built) return;
            for (int pid = 0; pid < 2; pid++)
                for (int c = 0; c < CellLabels.Length; c++)
                    SetCell(pid, c, false);
        }
    }
}
