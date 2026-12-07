using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// KeyHintBar — 全局底部按键提示条
// 职责：所有界面底部常显"当前可用按键"提示；键鼠/手柄自动切换两套文案；
//       角色选择 / 地图选择等特殊界面额外显示"随机"等专属提示。
// 架构位置：UI 层（挂 Canvas 下，常驻）
// 依赖：GameManager（读当前状态决定提示内容）
// ============================================================
namespace SuperSmashLike.UI
{
    public class KeyHintBar : MonoBehaviour
    {
        [Header("UI")]
        public TextMeshProUGUI hintText;
        [Tooltip("灰色条背景（游戏进行中会与提示一起隐藏）")]
        public Image background;

        [Header("Colors")]
        public Color normalColor = new Color(1f, 1f, 1f, 0.85f);

        [Header("图标化提示（M13，可选）")]
        [Tooltip("留空则运行时自动创建；创建后底部提示变成「键位图标 + 文字」")]
        public KeyHintBarIcons iconRenderer;

        private bool _usingGamepad;

        private void Awake()
        {
            FixThemeIfNeeded();
        }

        /// <summary>惰性创建图标渲染器（挂在背景条上，横排）</summary>
        private KeyHintBarIcons EnsureIconRenderer()
        {
            if (iconRenderer != null) return iconRenderer;
            if (background == null) return null;

            var row = background.rectTransform;
            var go = new GameObject("IconRow", typeof(RectTransform));
            go.transform.SetParent(row, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;

            iconRenderer = go.AddComponent<KeyHintBarIcons>();
            iconRenderer.iconRow = rt;
            iconRenderer.label = hintText;   // 退化纯文字时复用原文本
            return iconRenderer;
        }

        // 【Q02 修复 2026-12-02】底部提示条配色自愈
        // ------------------------------------------------------------
        // 现象：用手柄时底部仍显示键盘按键（Q02），且提示条本身几乎看不见。
        // 根因（实测场景数据）：BattleTest 里的 KeyHintBarRoot 被配成
        //   normalColor = 纯黑 (0,0,0,1)、底图 Image 不透明度 0.98（浅色底），
        //   于是黑字压在浅底上勉强可读，但**图标行 iconRenderer 是空的** ——
        //   Synty 的手柄图标从来没被创建过，无论如何都只能显示纯文字，
        //   玩家自然"看不到手柄按键"。
        // 做法：Awake 时把文字色校正为浅色（深底可读），并强制建出图标渲染器。
        private void FixThemeIfNeeded()
        {
            // 文字色：和主题的次要文字色对齐；主题缺失时用米白
            var theme = UISkin.Theme;
            Color want = theme != null ? theme.textMain : new Color(0.95f, 0.93f, 0.86f, 1f);
            // 只有明显"黑字"时才改，避免覆盖美术刻意调过的颜色
            if (normalColor.r < 0.25f && normalColor.g < 0.25f && normalColor.b < 0.25f)
                normalColor = want;

            // 底图：若被配成接近不透明的浅色，压暗到半透明深色，白字/彩色图标才可读
            if (background != null)
            {
                var c = background.color;
                if (c.r > 0.7f && c.g > 0.7f && c.b > 0.7f)
                    background.color = new Color(0.09f, 0.08f, 0.07f, 0.82f);
            }

            EnsureIconRenderer();
        }

        // 【做什么】外部强制显示（如训练菜单打开时，需要底部按键提示）
        public static bool ForceShow;

        // ============================================================
        // 【Q03/Q06 修复 2026-12-02】底部按键提示的显示条件
        // ------------------------------------------------------------
        // 现象：① 多人同屏还显示提示（Q03）；② 进战斗（含 Paused/Training HUD 上方）
        //       仍显示"选择 J 确认 K 返回"（Q06）。
        // 设计意图（主人）：提示只在**单人探索菜单**时出现，战斗与多人一律隐藏。
        // 判定顺序：
        //   1. 战斗/加载/结算 一律不显示（结算页有自己的按键说明）
        //   2. 多人（人类数 > 1）一律不显示 —— 多人时每个玩家的按键不同，
        //      统一提示必然误导
        //   3. 其余单人的菜单页正常显示
        // 【注意】ForceShow 只对训练模式有意义（训练 HUD 需要说明键位），
        //   它不能绕过"战斗态"这条硬规则，否则又会盖在战斗画面上。
        // ============================================================

        // 【做什么】本局是否多人（读 GameManager.playerCount，读不到时按单人处理）
        public static bool IsMultiplayer
        {
            get
            {
                var gm = GameManager.Instance;
                return gm != null && gm.playerCount > 1;
            }
        }

        private void Update()
        {
            NoteKeyboard();
            HandleEsc();
            DetectDevice();
            UpdateVisibility();
        }

        // 【做什么】刷新整条的显示/隐藏与文案（Update 调用；也可外部主动调）
        public void UpdateVisibility()
        {
            var s = GameManager.Instance != null ? GameManager.Instance.CurrentGameState : GameState.Boot;

            bool combat = s == GameState.Battle;
            // 【Q16 复修 2026-12-05】训练模式也必须排除。
            //   上一版只把 `ForceShow` 那条分支关掉了，但 menuLike 仍为 true
            //   （因为只排除了 Battle），于是训练态**照样显示**这条通栏提示，
            //   与训练 HUD 自己的快捷键行 + 输入条挤在同一片底部区域。
            //   现在：训练模式的键位说明完全由 TrainingHud 负责，本组件一律不显示。
            bool training = s == GameState.Training;
            bool menuLike = !combat && !training && s != GameState.Result;

            // 【Q06】战斗（含暂停叠加在战斗上）绝不显示
            bool show = !combat
                     && !training                   // 【Q16】训练态交给训练 HUD
                     && !IsMultiplayer               // 【Q03】多人一律隐藏
                     && menuLike;

            // 【保留 ForceShow 语义】其它面板（如暂停菜单）仍可用它临时强制显示；
            //   但训练态即使 ForceShow 也不打开（避免又叠回底部）。
            if (!show && ForceShow && !training) show = true;

            // 游戏进行中：连面板一起隐藏，不挡视野
            if (background != null) background.enabled = show;
            if (hintText != null) hintText.enabled = show;

            // ============================================================
            // 【U34/Q06 2026-12-06 真根因】图标行必须用 SetActive，不能用 enabled
            // ------------------------------------------------------------
            // 现象（12-06 11:23 训练态截图反证）：`hintText.enabled=False`、
            //   `background.enabled=False` 都成立，但底部**仍能看到「↑↓ 选择 J 确认」**。
            // 根因：`iconRenderer.enabled = show` 只停掉了 KeyHintBarIcons 这个 MonoBehaviour，
            //   它**已经生成了 HintIcon / HintLabel 子物体**，这些子物体各自带 Image/TextMeshProUGUI，
            //   组件被 disable 后依然正常渲染 → 图标行照样显示在战斗/训练画面上。
            //   而旧代码只判 hintText.enabled 就以为"已隐藏"，所以 Q06 一直"看起来修了又复发"。
            // 修法：图标行整条 GameObject 一起 SetActive —— 子物体随之不渲染，
            //   这是唯一能真正关掉已生成子物体的方式（enabled 只作用于组件自身）。
            // ============================================================
            if (iconRenderer != null)
            {
                iconRenderer.enabled = show;
                if (iconRenderer.gameObject.activeSelf != show)
                    iconRenderer.gameObject.SetActive(show);
            }

            if (!show || hintText == null) return;

            // 【Q15 2026-12-05】颜色/文本只在"值真的变了"时写。
            //   TMP 的 color/text 赋值都会 SetVerticesDirty → 每帧重排重绘，
            //   在 UI 上看起来就是"底部提示一直闪"。这里加脏检查后，
            //   静止状态下整条完全不碰 UI 顶点，闪烁消失。
            if (hintText.color != normalColor) hintText.color = normalColor;

            // 【Q02 修复】先决定"这一帧用图标 + 短文字，还是纯文字"：
            //   有图标渲染器时，逐条文字由 KeyHintBarIcons 生成，
            //   绝不能同时再把整段 BuildHint() 写进 hintText（会叠字）。
            if (iconRenderer != null)
            {
                iconRenderer.enabled = true;
                iconRenderer.SetHints(BuildHints());   // 内部已有签名去重（内容不变直接返回）

                // 若图标全部加载失败，SetHints 会退化并把整段文字写进 label(=hintText)，
                // 此时它自己已把 label.enabled 置 true，我们不能再覆盖文本。
                if (iconRenderer.HasAnyIcon)
                {
                    if (hintText.enabled) hintText.enabled = false;
                    // 【Q15】只在非空时才清，避免每帧对 TMP 做一次文本变更
                    if (!string.IsNullOrEmpty(hintText.text)) hintText.text = string.Empty;
                    return;
                }
                if (!hintText.enabled) hintText.enabled = true;
                return;   // 文字已由 iconRenderer 的退化路径写好
            }

            if (!hintText.enabled) hintText.enabled = true;
            string want = BuildHint();
            if (hintText.text != want) hintText.text = want;
        }

        /// <summary>
        /// 按状态构造「图标 + 文字」条目。
        /// 【注意】Synty 键盘包只有方向/Enter/Tab/Space 图标，**没有 J/K/L 等字母键**，
        ///   所以字母键只能写文字；方向/确认/取消这类能对上图标的才配图。
        /// </summary>
        private KeyHintBarIcons.HintEntry[] BuildHints()
        {
            var s = GameManager.Instance != null ? GameManager.Instance.CurrentGameState : GameState.Boot;

            if (_usingGamepad)
            {
                switch (s)
                {
                    case GameState.Title:
                        return new[]
                        {
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpStick, "选择"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpA, "确认"),
                        };
                    case GameState.CharacterSelect:
                        return new[]
                        {
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpStick, "选择"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpA, "确认"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpB, "取消"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpX, "出招表"),
                        };
                    case GameState.StageSelect:
                        return new[]
                        {
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpDpad, "切换"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpA, "确认"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpB, "返回"),
                        };
                    case GameState.RuleSelect:
                        return new[]
                        {
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpDpad, "选择"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpA, "确认"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpB, "返回"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpY, "高级"),
                        };
                    case GameState.Training:
                        return new[]
                        {
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpLB, "切页"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpStick, "选择"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpA, "确认"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpB, "关闭"),
                        };
                    default:
                        return new[]
                        {
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpStick, "选择"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpA, "确认"),
                            KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.GpB, "返回"),
                        };
                }
            }

            // ---- 键盘：一律「键帽 + 图内符号」----
            // 【Q15 2026-12-05】键位提示改为读 **玩家实际绑定**（InputRebindService），
            //   不再写死 "J 确认 / K 返回"。原来玩家在设置页把攻击改掉后，
            //   底部仍显示 J/K —— 这就是清单说的"提示的按键与实际不符"。
            // 【U34 2026-12-06】用户实测反馈的三条视觉不统一，在这里一次收口：
            //   ① 上下方向只画一个 → KeycapPair("↑↓")，成对出现；
            //   ② 「回车有图而 J 是字符」→ 全部走 Keycap()，键帽底 + 图内符号，
            //      方向/回车/字母键从此是同一套视觉语言，不再图字混用；
            //   ③ 选人页整排字符 → 同样改键帽。
            //   【为什么不再用 Synty 的箭头/回车图】那些是黄色裸三角/白色裸箭头，
            //   在暖褐色条上是"图形"，而字母键只能写字是"文字"，两者永远统一不了；
            //   现在统一用同一张键帽底（Space 宽键帽承载 ↑↓ / ←→，Button 窄键帽承载单键）。
            string confirmKey = KeyNameOf("KeyboardP1", "Attack", "J");
            string cancelKey = KeyNameOf("KeyboardP1", "Special", "K");
            string movesKey = KeyNameOf("KeyboardP1", "Jump", "空格");

            switch (s)
            {
                case GameState.Title:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.KeycapPair("↑", "↓", "选择"),
                        KeyHintBarIcons.HintEntry.Keycap(confirmKey, "确认"),
                    };
                case GameState.CharacterSelect:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.KeycapPair("↑", "↓", "选择"),
                        KeyHintBarIcons.HintEntry.Keycap(confirmKey, "确认"),
                        KeyHintBarIcons.HintEntry.Keycap(cancelKey, "取消"),
                        KeyHintBarIcons.HintEntry.Keycap(movesKey, "出招表"),
                    };
                case GameState.StageSelect:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.KeycapPair("←", "→", "切换"),
                        KeyHintBarIcons.HintEntry.Keycap(confirmKey, "确认"),
                        KeyHintBarIcons.HintEntry.Keycap(cancelKey, "返回"),
                    };
                case GameState.RuleSelect:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.KeycapPair("↑", "↓", "选择"),
                        KeyHintBarIcons.HintEntry.Keycap(confirmKey, "确认"),
                        KeyHintBarIcons.HintEntry.Keycap(cancelKey, "返回"),
                    };
                case GameState.Training:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.KeycapPair("Q", "E", "切页"),
                        KeyHintBarIcons.HintEntry.KeycapPair("↑", "↓", "选择"),
                        KeyHintBarIcons.HintEntry.Keycap(confirmKey, "确认"),
                        KeyHintBarIcons.HintEntry.Keycap(cancelKey, "关闭"),
                    };
                default:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.KeycapPair("↑", "↓", "选择"),
                        KeyHintBarIcons.HintEntry.Keycap(confirmKey, "确认"),
                        KeyHintBarIcons.HintEntry.Keycap(cancelKey, "返回"),
                    };
            }
        }

        /// <summary>
        /// 【Q15】取某方案某动作的实际按键名（用于底部提示）。
        /// 从 InputRebindService 读，玩家重绑后提示会跟着变；失败时回退默认文案。
        /// </summary>
        private static string KeyNameOf(string scheme, string action, string fallback)
        {
            try
            {
                string path = SuperSmashLike.InputSystem.InputRebindService.GetBindingPath(scheme, action);
                if (string.IsNullOrEmpty(path)) return fallback;

                int slash = path.LastIndexOf('/');
                if (slash < 0 || slash + 1 >= path.Length) return fallback;

                string key = path.Substring(slash + 1);
                // 新输入系统的小写键名 → 显示用大写（j → J、space → 空格）
                if (key == "space") return "空格";
                if (key == "escape") return "Esc";
                if (key == "enter" || key == "numpadEnter") return "回车";
                if (key.StartsWith("numpad"))
                    return "小键盘" + key.Substring(6);
                if (key.Length == 1) return key.ToUpperInvariant();
                return key;
            }
            catch
            {
                return fallback;
            }
        }

        // 【做什么】Esc 兜底：普通对战打开/关闭暂停菜单
        //   挂在常驻 Canvas 上（不依赖 GameManager 的 Update）
        // 【Q34 2026-12-05】整条通道**已停用**，改由 GameManager.TickPauseHotkey 轮询。
        //   【为什么撤掉】本类的 `_escWasDown` 是实例字段：组件被重建/禁用一次就会
        //   永久卡在 true（实测 `_escWasDown=True` 而 `escapeKey.isPressed=False`），
        //   之后边缘永远不再产生 → 玩家看到的就是"Esc 按了没反应"。
        //   而 GameManager 是常驻单例，它的 `_prevEscDown` 每帧都会被真实状态覆盖，不会卡死。
        //   保留方法体（置空）是为了让 Update 里的调用点保持编译，不改调用结构。
        private bool _escWasDown;

        private void HandleEsc()
        {
            // 停用：见上方注释。暂停热键统一由 GameManager 轮询处理。
        }

        private static bool _loggedNoKb;

        // 【做什么】按最近的输入设备切换 键鼠 / 手柄 两套提示
        // 【Q02 修复 2026-12-02】旧实现只认 Gamepad.current 单个手柄，
        //   且只扫描几个按钮 —— 用摇杆/十字键轻推（未过阈值）、
        //   或者用的是"非 current"的第二个手柄时，永远判不到手柄。
        //   现在遍历 Gamepad.all，任一有动作即切到手柄文案；
        //   并且**手柄存在本身就作为弱判据**（接了手柄就优先给手柄提示），
        //   只有明确按了键盘才切回键盘文案。
        // 【Q15 根治 2026-12-05】改用 MenuInput 的**全局唯一**设备状态
        // ------------------------------------------------------------
        // 旧实现自己判一遍（"手柄有动作 + 从没按过键盘"），与出招表/设置页
        // 各自判的结果经常不一致 → 玩家看到"手柄操作却提示键盘键"。
        // 现在推进只在 MenuInput.TickDeviceTracker 一处，本类只读结果。
        private void DetectDevice()
        {
            // 推进全局状态（本组件常驻，每帧都会跑到，适合当唯一驱动点）
            MenuInput.TickDeviceTracker();

            _usingGamepad = MenuInput.LastDeviceIsGamepad;

            // 【首次识别】还没有任何输入时：接了手柄就默认给手柄提示，
            //   否则（纯键盘机器）给键盘提示。这只影响"开机第一帧"的观感。
            if (!MenuInput.DeviceKnown)
            {
                bool anyPad = false;
                foreach (var gp in Gamepad.all)
                    if (gp != null && gp.added) { anyPad = true; break; }

                _usingGamepad = anyPad;
            }
        }

        // 本局是否见过键盘输入（保留字段：其它代码可能读取）
        private bool _neverSawKeyboard = true;

        private void NoteKeyboard()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.anyKey.wasPressedThisFrame) _neverSawKeyboard = false;
        }

        private string BuildHint()
        {
            var s = GameManager.Instance != null ? GameManager.Instance.CurrentGameState : GameState.Boot;

            switch (s)
            {
                case GameState.Title:
                    return _usingGamepad
                        ? "十字键/摇杆 选择       A 确认       Y 训练"
                        : "↑↓ 选择       J / 小键盘1 / 回车 确认       T 训练";

                case GameState.CharacterSelect:
                    // 【Q14】补上"手柄玩家也能用键盘"的说明：两者是并列的一一对应关系
                    return _usingGamepad
                        ? "摇杆/十字键 选择       A 确认       B 取消       X 出招表       LT 随机       LB/RB 皮肤"
                        : "单人 WASD/方向键 + J/K/L · 多人 P1 WASD+JKL / P2 方向键+小键盘";

                case GameState.StageSelect:
                    return _usingGamepad
                        ? "摇杆/十字键 切换       A 确认       B 返回"
                        : "←→ / A D 切换       J / 小键盘1 确认       K / 小键盘2 返回";

                case GameState.RuleSelect:
                    return _usingGamepad
                        ? "摇杆/十字键 选择       A 确认       B 返回       Y 高级"
                        : "↑↓←→ 选择       J / 小键盘1 确认       K / 小键盘2 返回       F 高级";

                case GameState.Paused:
                    return _usingGamepad
                        ? "十字键/摇杆 选择       A 确认       B 返回"
                        : "↑↓ 选择       J / 小键盘1 确认       K / 小键盘2 返回";

                case GameState.Training:
                    return _usingGamepad
                        ? "LB/RB 切换页      十字键/摇杆 选择      A 确认      B 关闭"
                        : "Q/E 切换页      ↑↓ 选择      J/小键盘1 确认      K/小键盘2 关闭";

                case GameState.Battle:
                    return "";   // 游戏开始后不再显示底部按键提示

                case GameState.Result:
                    return _usingGamepad
                        ? "十字键/摇杆 选择       A 确认       B 返回"
                        : "←→/↑↓ 选择       J/小键盘1 确认       K/小键盘2 返回";

                default:
                    return "";
            }
        }
    }
}
