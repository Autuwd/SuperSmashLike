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

            bool combat = s == GameState.Battle || s == GameState.BattleLoading;
            bool menuLike = !combat && s != GameState.Result;

            // 【Q06】战斗（含暂停叠加在战斗上）绝不显示
            bool show = !combat
                     && !IsMultiplayer               // 【Q03】多人一律隐藏
                     && menuLike;

            // 训练模式：HUD 上叠了训练菜单时需要键位说明，允许 ForceShow 打开
            if (!show && ForceShow && s == GameState.Training) show = true;

            // 游戏进行中：连面板一起隐藏，不挡视野
            if (background != null) background.enabled = show;
            if (hintText != null) hintText.enabled = show;

            if (iconRenderer != null) iconRenderer.enabled = show;

            if (!show || hintText == null) return;

            hintText.color = normalColor;

            // 【Q02 修复】先决定"这一帧用图标 + 短文字，还是纯文字"：
            //   有图标渲染器时，逐条文字由 KeyHintBarIcons 生成，
            //   绝不能同时再把整段 BuildHint() 写进 hintText（会叠字）。
            if (iconRenderer != null)
            {
                iconRenderer.enabled = true;
                iconRenderer.SetHints(BuildHints());

                // 若图标全部加载失败，SetHints 会退化并把整段文字写进 label(=hintText)，
                // 此时它自己已把 label.enabled 置 true，我们不能再覆盖文本。
                if (iconRenderer.HasAnyIcon)
                {
                    hintText.enabled = false;
                    hintText.text = string.Empty;
                    return;
                }
                hintText.enabled = true;
                return;   // 文字已由 iconRenderer 的退化路径写好
            }

            hintText.enabled = true;
            hintText.text = BuildHint();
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

            // ---- 键盘：方向键有图标，字母键只能写文字 ----
            switch (s)
            {
                case GameState.Title:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.KbUp, "选择"),
                        KeyHintBarIcons.HintEntry.TextOnly("J / 回车 确认"),
                    };
                case GameState.StageSelect:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.KbLeft, ""),
                        KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.KbRight, "切换"),
                        KeyHintBarIcons.HintEntry.TextOnly("J 确认"),
                        KeyHintBarIcons.HintEntry.TextOnly("K 返回"),
                    };
                case GameState.RuleSelect:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.KbUp, "选择"),
                        KeyHintBarIcons.HintEntry.TextOnly("J 确认"),
                        KeyHintBarIcons.HintEntry.TextOnly("K 返回"),
                    };
                case GameState.Training:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.KbTab, "切页"),
                        KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.KbUp, "选择"),
                        KeyHintBarIcons.HintEntry.TextOnly("J 确认"),
                        KeyHintBarIcons.HintEntry.TextOnly("K 关闭"),
                    };
                default:
                    return new[]
                    {
                        KeyHintBarIcons.HintEntry.Make(KeyHintBarIcons.KbUp, "选择"),
                        KeyHintBarIcons.HintEntry.TextOnly("J 确认"),
                        KeyHintBarIcons.HintEntry.TextOnly("K 返回"),
                    };
            }
        }

        // 【做什么】Esc 兜底：普通对战打开/关闭暂停菜单
        //   挂在常驻 Canvas 上（不依赖 GameManager 的 Update）
        // 【问题①修复 2026-10-17】切换与去重统一走 GameManager.TogglePause（唯一静态冷却）；
        //   本类不再自持 0.2s 冷却 —— 否则与输入系统 Pause 动作的通道互不知情、同帧互抵净零。
        private bool _escWasDown;

        private void HandleEsc()
        {
            // 主判据：旧版 Input 读 Esc（本项目 activeInputHandler=Both，旧的可用）；
            // 备用：新 Input System 的 escapeKey 边缘检测。二者任一触发即可。
            bool legacyEsc = false;
            try { legacyEsc = Input.GetKeyDown(KeyCode.Escape); } catch { /* 纯 InputSystem 工程时忽略 */ }

            bool newEsc = false, pauseKey = false;
            var kb = Keyboard.current;
            if (kb != null)
            {
                bool down = kb.escapeKey.isPressed;
                newEsc = down && !_escWasDown;
                _escWasDown = down;
                pauseKey = kb.pKey.wasPressedThisFrame;   // 备用暂停键 P（Esc 在本机被吞时的替代）
            }

            if (!legacyEsc && !newEsc && !pauseKey) return;

            GameManager.Instance?.TogglePause();
        }

        private static bool _loggedNoKb;

        // 【做什么】按最近的输入设备切换 键鼠 / 手柄 两套提示
        // 【Q02 修复 2026-12-02】旧实现只认 Gamepad.current 单个手柄，
        //   且只扫描几个按钮 —— 用摇杆/十字键轻推（未过阈值）、
        //   或者用的是"非 current"的第二个手柄时，永远判不到手柄。
        //   现在遍历 Gamepad.all，任一有动作即切到手柄文案；
        //   并且**手柄存在本身就作为弱判据**（接了手柄就优先给手柄提示），
        //   只有明确按了键盘才切回键盘文案。
        private void DetectDevice()
        {
            var pads = Gamepad.all;
            bool padActuated = false;

            for (int i = 0; i < pads.Count; i++)
            {
                var gp = pads[i];
                if (gp == null || !gp.added) continue;

                if (gp.buttonSouth.wasPressedThisFrame || gp.buttonEast.wasPressedThisFrame ||
                    gp.buttonWest.wasPressedThisFrame || gp.buttonNorth.wasPressedThisFrame ||
                    gp.leftShoulder.wasPressedThisFrame || gp.rightShoulder.wasPressedThisFrame ||
                    gp.startButton.wasPressedThisFrame || gp.selectButton.wasPressedThisFrame ||
                    gp.leftTrigger.wasPressedThisFrame || gp.rightTrigger.wasPressedThisFrame ||
                    gp.dpad.ReadValue().sqrMagnitude > 0.05f ||
                    gp.leftStick.ReadValue().sqrMagnitude > 0.05f)
                {
                    padActuated = true;
                    break;
                }
            }

            var kb = Keyboard.current;
            bool kbActuated = kb != null && kb.anyKey.wasPressedThisFrame;

            if (kbActuated) _usingGamepad = false;      // 键盘优先（玩家明确在敲键盘）
            else if (padActuated) _usingGamepad = true; // 手柄有动作 → 切手柄文案
            else if (pads.Count > 0 && !_usingGamepad && _neverSawKeyboard)
                _usingGamepad = true;                   // 只接了手柄、从没按过键盘 → 默认手柄
        }

        // 本局是否见过键盘输入（用于给"纯手柄玩家"一个合理默认值）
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
                        ? "十字键/摇杆 选择       A 确认"
                        : "↑↓ 选择       J / 小键盘1 / 回车 确认";

                case GameState.CharacterSelect:
                    return _usingGamepad
                        ? "摇杆/十字键 选择       A 确认       B 取消       X 出招表       LT 随机"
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
                case GameState.BattleLoading:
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
