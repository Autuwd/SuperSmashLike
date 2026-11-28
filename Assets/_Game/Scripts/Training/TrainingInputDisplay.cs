using System.Collections.Generic;
using SuperSmashLike.Core;
using SuperSmashLike.InputSystem;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// TrainingInputDisplay — M18-B3：训练按键可视化（缺口 5）
//
// 【要解决什么】新手练连段时最费劲的是"我到底按到了没有、按早还是按晚"。
//   训练 HUD 只有一行静态提示字，没有任何实时输入反馈。
//
// 【做什么】屏幕底部居中的输入条：上排 P1、下排 P2，每排 8 格
//   （右 / 左 / 上 / 下 / 跳跃 / 轻击 / 重击 / 盾）。
//   按下时该格亮黄底白字，松开恢复暗底 —— 一眼看出输入是否被吃到。
//
// 【为什么读 Keyboard 而不是 FightersController 的私有状态】
//   FighterController 内部有攻击缓冲、输入锁、受击硬直等状态，
//   读它等于把"玩家按了什么"和"角色做了什么"混在一起 ——
//   训练要的恰恰是**原始输入**（角色没反应时也要能看出"我按了但没出"）。
//
// 【为什么键位从 InputRebindService 读】
//   设置页允许重绑。写死 KeyCode.J 会在玩家把攻击改成 Y 后显示错误，
//   那训练器就变成了误导工具。
//
// 【性能纪律】
//   标签文字在 Start 里建好，之后每帧只改颜色（不 new 字符串、不 Instantiate）；
//   所以是零 GC 的。这条在 4 人同屏 55fps 的验收里有意义。
// ============================================================
namespace SuperSmashLike.Training
{
    public class TrainingInputDisplay : MonoBehaviour
    {
        // 显示条的 8 个格子：顺序必须与 cellOrder 常量一致
        private static readonly string[] ActionKeys =
        {
            "MoveRight", "MoveLeft", "MoveUp", "MoveDown",   // Move 复合键的四向
            "Jump", "Attack", "Special", "Shield",
        };

        private static readonly string[] CellLabels =
        {
            "右", "左", "上", "下", "跳跃", "攻击", "必杀", "盾",
        };

        // [Header] 只放可调参数，格子对象运行时自建（场景里不需要手工摆 16 个）
        [Header("Layout")]
        [Tooltip("整条宽度（像素）")]
        public float width = 420f;
        [Tooltip("每排高度（像素）")]
        public float rowHeight = 30f;
        [Tooltip("距屏幕底边（像素）")]
        public float bottomMargin = 44f;

        [Header("Colors")]
        public Color idleFill = new Color(0.10f, 0.10f, 0.12f, 0.72f);
        public Color activeFill = new Color(1f, 0.85f, 0.2f, 0.95f);
        public Color idleText = new Color(0.85f, 0.85f, 0.88f, 0.9f);
        public Color activeText = Color.white;

        private Image[,] _cells;          // [playerId, cellIndex]
        private TextMeshProUGUI[,] _texts;
        private string[,] _leftPaths;     // [playerId, cell] 键盘路径（null = 无绑定）
        private string[,] _leftAction;    // [playerId, cell] 动作名（用于按键回退匹配）
        private string[,] _moveParts;     // [playerId, 0..3] Move 复合子键的 part 名

        private bool _built;

        private void Start()
        {
            _built = false;
            Build();
        }

        private void OnEnable()
        {
            // 每次激活重建一次绑定表：玩家可能在设置页改过键，且 TrainingHud 由 H 键反复开关
            RebuildBindings();
        }

        // ============================================================
        // 构建 UI（运行时生成，不依赖场景里手摆）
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

            // 整条：底部居中，宽 420、两排高
            rootRT.anchorMin = new Vector2(0.5f, 0f);
            rootRT.anchorMax = new Vector2(0.5f, 0f);
            rootRT.pivot = new Vector2(0.5f, 0f);
            rootRT.anchoredPosition = new Vector2(0f, bottomMargin);
            rootRT.sizeDelta = new Vector2(width, rowHeight * 2f + 6f);

            _cells = new Image[2, CellLabels.Length];
            _texts = new TextMeshProUGUI[2, CellLabels.Length];

            float cellW = width / CellLabels.Length;
            for (int pid = 0; pid < 2; pid++)
            {
                for (int c = 0; c < CellLabels.Length; c++)
                {
                    MakeCell(rootRT, pid, c, cellW);
                }
            }

            _built = true;
        }

        private void MakeCell(RectTransform parent, int pid, int cell, float cellW)
        {
            var go = new GameObject($"Cell_P{pid + 1}_{cell}", typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            // 上排 = P1（y 偏移到第二行），下排 = P2
            float y = pid == 0 ? rowHeight + 4f : 0f;
            rt.anchoredPosition = new Vector2(cell * cellW, y);
            rt.sizeDelta = new Vector2(cellW - 3f, rowHeight - 4f);

            var img = go.GetComponent<Image>();
            img.color = idleFill;
            img.raycastTarget = false;   // 训练 UI 绝不能吃掉鼠标事件

            var tgo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var trt = tgo.GetComponent<RectTransform>();
            trt.SetParent(rt, false);
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            var label = tgo.GetComponent<TextMeshProUGUI>();
            label.text = CellLabels[cell];
            label.fontSize = Mathf.RoundToInt(rowHeight * 0.55f);
            label.alignment = TextAlignmentOptions.Center;
            label.color = idleText;
            label.raycastTarget = false;
            label.enableWordWrapping = false;

            _cells[pid, cell] = img;
            _texts[pid, cell] = label;
        }

        // ============================================================
        // 绑定表：从 InputRebindService 读"当前实际键位"
        // ============================================================
        private void RebuildBindings()
        {
            if (_leftPaths == null || _leftPaths.GetLength(1) != CellLabels.Length)
            {
                _leftPaths = new string[2, CellLabels.Length];
                _leftAction = new string[2, CellLabels.Length];
                _moveParts = new string[2, 4];
            }

            for (int pid = 0; pid < 2; pid++)
            {
                string scheme = pid == 0
                    ? InputRebindService.SchemeKeyboardP1
                    : InputRebindService.SchemeKeyboardP2;

                // Move 的四个方向（复合绑定，单独读）
                string[] parts;
                var moves = InputRebindService.GetMoveBindingPaths(scheme, out parts);
                for (int i = 0; i < 4; i++)
                {
                    _leftPaths[pid, i] = moves != null && i < moves.Length ? moves[i] : null;
                    _leftAction[pid, i] = "Move";
                    _moveParts[pid, i] = parts != null && i < parts.Length ? parts[i] : null;
                }

                // 4 个按钮动作
                for (int i = 4; i < CellLabels.Length; i++)
                {
                    string action = ActionKeys[i];
                    _leftPaths[pid, i] = InputRebindService.GetBindingPath(scheme, action);
                    _leftAction[pid, i] = action;
                }
            }
        }

        // ============================================================
        // 每帧：只读 isPressed，只改颜色（零 GC）
        // ============================================================
        private void Update()
        {
            if (!_built) return;

            // HUD 关掉时整条隐藏（由 TrainingModeController.SetHudVisible 控制父节点，
            // 这里再兜一层：父节点还在但本组件被别处禁用时也不显示）
            var gm = GameManager.Instance;
            if (gm != null && gm.CurrentGameState != GameState.Training)
            {
                SetAllIdle();
                return;
            }

            var kb = Keyboard.current;
            var gp = Gamepad.current;

            for (int pid = 0; pid < 2; pid++)
            {
                for (int c = 0; c < CellLabels.Length; c++)
                {
                    bool pressed = KeyboardPressed(pid, c, kb) || GamepadPressed(c, gp);
                    SetCell(pid, c, pressed);
                }
            }
        }

        /// <summary>键盘：按当前绑定路径判断（玩家重绑后自动跟随）。</summary>
        private bool KeyboardPressed(int pid, int cell, Keyboard kb)
        {
            if (kb == null) return false;
            string path = _leftPaths[pid, cell];
            if (string.IsNullOrEmpty(path)) return false;

            // 路径形如 "<Keyboard>/j"
            int slash = path.LastIndexOf('/');
            if (slash < 0 || slash + 1 >= path.Length) return false;
            string keyName = path.Substring(slash + 1);

            Key key;
            if (!System.Enum.TryParse(keyName, true, out key)) return false;
            var ctrl = kb[key];
            if (ctrl == null) return false;

            // 方向键（Move 子键）用 isPressed：按住一直亮，符合"持续输入"的直觉
            if (cell < 4) return ctrl.isPressed;
            // 按钮类动作也用 isPressed：短按也一定覆盖至少一帧，
            // 而且连按时的连续亮灭比"只闪一帧"更容易看清
            return ctrl.isPressed;
        }

        /// <summary>手柄：任意手柄按下对应 button 都亮（训练时 P1/P2 共用一把也合理）。</summary>
        private bool GamepadPressed(int cell, Gamepad gp)
        {
            if (gp == null) return false;
            switch (cell)
            {
                case 0: return gp.dpad.right.isPressed || gp.leftStick.ReadValue().x > 0.5f;
                case 1: return gp.dpad.left.isPressed || gp.leftStick.ReadValue().x < -0.5f;
                case 2: return gp.dpad.up.isPressed || gp.leftStick.ReadValue().y > 0.5f;
                case 3: return gp.dpad.down.isPressed || gp.leftStick.ReadValue().y < -0.5f;
                case 4: return gp.buttonSouth.isPressed;   // 跳跃（A / ×）
                case 5: return gp.buttonWest.isPressed;    // 攻击（X / □）
                case 6: return gp.buttonNorth.isPressed;   // 必杀（Y / △）
                case 7: return gp.leftTrigger.isPressed || gp.rightTrigger.isPressed;  // 盾
            }
            return false;
        }

        private void SetCell(int pid, int cell, bool active)
        {
            var img = _cells[pid, cell];
            if (img == null) return;
            var txt = _texts[pid, cell];

            var want = active ? activeFill : idleFill;
            if (img.color != want) img.color = want;      // 颜色比较避免每帧写材质
            if (txt != null)
            {
                var wantT = active ? activeText : idleText;
                if (txt.color != wantT) txt.color = wantT;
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
