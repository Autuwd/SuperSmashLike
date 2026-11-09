using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// UINavigator — 全局 UI 导航（键盘 / 手柄统一语义）
// 职责：
//   1. 定义项目唯一的一套菜单输入语义
//   2. 提供 2D 位置导航（按视觉坐标找最近的上下左右邻居）
//   3. 提供"行级可调项"（同一行 -/+ 合成一个焦点，左右调值）
// 架构位置：UI 层基础设施
//
// 【按键约定】（全局唯一，任何面板不例外）
//   上下移动：↑↓ / W S       / 手柄左摇杆·十字键 Y
//   左右移动：←→ / A D       / 手柄左摇杆·十字键 X
//   Tab 切换：Q / E            / 手柄 LB / RB
//   Tab 顺序：Tab 键 / Shift+Tab
//   确认：    J / 小键盘1 / 回车 / 手柄 A
//   返回：    K / 小键盘2 / Esc / 手柄 B
//
// 【重点·2D 导航】早期实现用"一维列表索引 +1/-1"，
//   导致视觉上竖排的"人数/数量"行被上下键当成一维遍历（上下也横着走）。
//   现在按 RectTransform 的真实位置选邻居：上=找 y 更大且 x 接近的，左=找 x 更小且 y 接近的。
// ============================================================
namespace SuperSmashLike.UI
{
    public enum NavAction
    {
        None = 0,
        Up,
        Down,
        Left,
        Right,
        Submit,
        Cancel,
        TabPrev,     // Q / LB / Shift+Tab
        TabNext,     // E / RB / Tab
    }

    public static class UINavigator
    {
        public const float RepeatDelay = 0.18f;

        private static float _nextRepeatTime;

        // 【做什么】读取本帧导航动作
        // 【优先级】确认 > 返回 > Tab 切换 > 方向
        public static NavAction Poll(bool includeCancel = true)
        {
            // ---- 确认 ----
            if (MenuInput.KeyboardSubmitPressed()) return NavAction.Submit;
            var gp = Gamepad.current;
            if (gp != null && gp.buttonSouth.wasPressedThisFrame) return NavAction.Submit;

            // ---- 返回 ----
            if (includeCancel)
            {
                if (MenuInput.Down(KeyCode.K, Key.K) || MenuInput.Down(KeyCode.Keypad2, Key.Numpad2)
                    || MenuInput.Down(KeyCode.Escape, Key.Escape))
                    return NavAction.Cancel;
                if (gp != null && gp.buttonEast.wasPressedThisFrame) return NavAction.Cancel;
            }

            // ---- Tab 切换（Q/E / 手柄 LB/RB / Tab 键 / Shift+Tab）----
            bool shift = Keyboard.current != null
                         && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

            if (MenuInput.Down(KeyCode.Q, Key.Q) || MenuInput.Down(KeyCode.Tab, Key.Tab) && shift)
                return NavAction.TabPrev;
            if (MenuInput.Down(KeyCode.E, Key.E) || (MenuInput.Down(KeyCode.Tab, Key.Tab) && !shift))
                return NavAction.TabNext;

            if (gp != null)
            {
                if (gp.leftShoulder.wasPressedThisFrame) return NavAction.TabPrev;
                if (gp.rightShoulder.wasPressedThisFrame) return NavAction.TabNext;
            }

            // ---- 方向（键盘即时；手柄带重复延迟）----
            if (MenuInput.Down(KeyCode.UpArrow, Key.UpArrow) || MenuInput.Down(KeyCode.W, Key.W))
                return NavAction.Up;
            if (MenuInput.Down(KeyCode.DownArrow, Key.DownArrow) || MenuInput.Down(KeyCode.S, Key.S))
                return NavAction.Down;
            if (MenuInput.Down(KeyCode.LeftArrow, Key.LeftArrow) || MenuInput.Down(KeyCode.A, Key.A))
                return NavAction.Left;
            if (MenuInput.Down(KeyCode.RightArrow, Key.RightArrow) || MenuInput.Down(KeyCode.D, Key.D))
                return NavAction.Right;

            if (gp != null && Time.unscaledTime >= _nextRepeatTime)
            {
                Vector2 nav = gp.leftStick.ReadValue();
                Vector2 dpad = gp.dpad.ReadValue();
                if (dpad.sqrMagnitude > nav.sqrMagnitude) nav = dpad;

                if (Mathf.Abs(nav.y) > 0.5f)
                {
                    _nextRepeatTime = Time.unscaledTime + RepeatDelay;
                    return nav.y > 0f ? NavAction.Up : NavAction.Down;
                }
                if (Mathf.Abs(nav.x) > 0.5f)
                {
                    _nextRepeatTime = Time.unscaledTime + RepeatDelay;
                    return nav.x > 0f ? NavAction.Right : NavAction.Left;
                }
            }

            return NavAction.None;
        }

        public static int VerticalDir(NavAction a)
            => a == NavAction.Up ? -1 : a == NavAction.Down ? 1 : 0;

        public static int HorizontalDir(NavAction a)
            => a == NavAction.Left ? -1 : a == NavAction.Right ? 1 : 0;
    }

    // ============================================================
    // NavItem — 一个可导航项
    // 职责：
    //   1. 包一层"焦点对象"（可以是按钮，也可以是一整行）
    //   2. 行级可调项：J 确定后进入"调整态"，左右才改数值
    // ============================================================
    public class NavItem
    {
        public Selectable Focus;                        // 焦点载体（决定位置与高亮）
        public System.Func<int, bool> Adjust;           // 调整态下左右调值：返回 true 表示已消费
        public System.Action Submit;                     // 确认回调（空则走 Focus.onClick）
        public System.Action<int> OnFocusChanged;       // 高亮刷新（参数：0=失去 1=获得）

        // 【语义】该项是否"可调"：可调项必须先按 J 进入调整态，左右才改数值。
        //   未进入调整态时，左右只在选项之间移动焦点（与普通按钮一致）。
        public bool Adjustable => Adjust != null;
    }

    // ============================================================
    // NavList — 2D 位置导航
    // 【重点】用 RectTransform 真实坐标找邻居，而不是数组下标递增：
    //   - 上/下：在"垂直方向上相反的一侧"里，选水平距离最近的
    //   - 左/右：在"水平方向上相反的一侧"里，选垂直距离最近的
    //   这样竖排的「人数 / AI 数量」行不会因为上下键而横着跳。
    //
    // 【两种状态】
    //   浏览态：左右 = 在选项之间移动焦点
    //   调整态：在可调项上按 J 进入，左右 = 改数值，J/K 退出
    // ============================================================
    public class NavList
    {
        public readonly List<NavItem> Items = new();

        public int Index { get; private set; }
        public bool Wrap { get; set; } = true;

        // 【重点】调整态：只有可调项才能进入
        public bool IsAdjusting { get; private set; }

        public NavItem Current => (Index >= 0 && Index < Items.Count) ? Items[Index] : null;
        public Selectable CurrentFocus => Current?.Focus;

        public void Clear()
        {
            Items.Clear();
            Index = 0;
            IsAdjusting = false;
        }

        public NavItem Add(Selectable focus)
        {
            if (focus == null) return null;
            var item = new NavItem { Focus = focus };
            Items.Add(item);
            return item;
        }

        public NavItem Add(NavItem item)
        {
            if (item?.Focus == null) return null;
            Items.Add(item);
            return item;
        }

        public void SetIndex(int i, bool notify = true)
        {
            if (Items.Count == 0) { Index = 0; return; }

            // 换焦点即退出调整态（避免在 A 上调值、焦点却跑到 B）
            IsAdjusting = false;

            int old = Index;
            Index = Mathf.Clamp(i, 0, Items.Count - 1);
            if (!notify || old == Index) return;

            Items[old]?.OnFocusChanged?.Invoke(0);
            Items[Index]?.OnFocusChanged?.Invoke(1);
        }

        // 【做什么】每帧处理输入
        // 【返回】本轮动作（提交/取消由调用方处理）
        // 【语义·M11-5】
        //   浏览态：左右 = 在选项间移动焦点；上下 = 同左（按位置）
        //   调整态：在可调项上按 J 进入，左右 = 改数值，J/K 退出
        public NavAction Tick()
        {
            if (Items.Count == 0) return NavAction.None;

            var a = UINavigator.Poll();
            var cur = Current;

            // ---------- 调整态 ----------
            if (IsAdjusting)
            {
                switch (a)
                {
                    case NavAction.Left:
                    case NavAction.Right:
                    {
                        int d = UINavigator.HorizontalDir(a);
                        if (cur != null && cur.Adjust != null) cur.Adjust(d);
                        return a;
                    }

                    case NavAction.Submit:
                    case NavAction.Cancel:
                        IsAdjusting = false;
                        return NavAction.None;   // 退出调整态，本帧不再触发别的
                }

                // 调整态下不响应上下移动，避免误触
                return NavAction.None;
            }

            // ---------- 浏览态 ----------
            switch (a)
            {
                case NavAction.Up: MoveVertical(-1); return a;
                case NavAction.Down: MoveVertical(1); return a;
                case NavAction.Left: MoveHorizontal(-1); return a;
                case NavAction.Right: MoveHorizontal(1); return a;

                case NavAction.TabPrev:
                case NavAction.TabNext:
                    return a;   // 页签切换只走 Q/E，与方向键完全分离

                case NavAction.Submit:
                    // 【重点】可调项按 J 不是"执行"，而是"进入调整态"
                    if (cur != null && cur.Adjustable)
                    {
                        IsAdjusting = true;
                        return NavAction.None;
                    }
                    return NavAction.Submit;

                case NavAction.Cancel:
                    return NavAction.Cancel;
            }

            return NavAction.None;
        }

        // 【做什么】上下移动：按几何位置找垂直邻居
        // 【重点】屏幕坐标 y 向下增大，故 dir>0(下) 时要求 p.y < c.y。
        //   找不到目标方向的邻居时回绕到另一端，保证始终能走到"开始/返回"这类边缘按钮。
        private void MoveVertical(int dir)
        {
            var cur = Current;
            if (cur?.Focus == null) { SetIndex(0); return; }

            Vector2 c = Center(cur.Focus);

            int best = -1;
            float bestScore = float.MaxValue;

            for (int i = 0; i < Items.Count; i++)
            {
                if (i == Index) continue;
                var it = Items[i];
                if (it?.Focus == null) continue;

                Vector2 p = Center(it.Focus);
                float dy = (c.y - p.y) * dir;      // dir=+1(下) 时，p.y 更小 → dy>0
                if (dy <= 1f) continue;

                // 同列优先：水平偏移 1px ≈ 3px 垂直距离
                float score = dy + Mathf.Abs(p.x - c.x) * 3f;

                if (score < bestScore) { bestScore = score; best = i; }
            }

            if (best >= 0) { SetIndex(best); return; }

            if (Wrap) SetIndex(dir > 0 ? 0 : Items.Count - 1);
        }

        // 【做什么】左右移动：按几何位置找水平邻居
        // 【重点·容差放大】早期实现要求 dx > -1 才算候选，且用 dy 做重罚，
        //   导致"同一排左右按钮"在大跨度布局下找不到邻居（左右键无反应）。
        //   这里改为：优先同排（|dy| 小），其次才考虑跨行；找不到就原地不动。
        private void MoveHorizontal(int dir)
        {
            var cur = Current;
            if (cur?.Focus == null) { SetIndex(0); return; }

            Vector2 c = Center(cur.Focus);

            int best = -1;
            float bestScore = float.MaxValue;

            for (int i = 0; i < Items.Count; i++)
            {
                if (i == Index) continue;
                var it = Items[i];
                if (it?.Focus == null) continue;

                Vector2 p = Center(it.Focus);
                float dx = (p.x - c.x) * dir;
                if (dx <= 1f) continue;                  // 必须在目标方向

                // 同排优先：垂直偏移 1px 约等于 3px 水平距离的代价
                float score = dx + Mathf.Abs(p.y - c.y) * 3f;

                if (score < bestScore) { bestScore = score; best = i; }
            }

            if (best >= 0) { SetIndex(best); return; }
            // 找不到 → 原地不动（不环绕，避免"一按右就跳到首项"）
        }

        private static Vector2 Center(Selectable s)
        {
            var rt = s.transform as RectTransform;
            if (rt == null) return Vector2.zero;
            return rt.TransformPoint(rt.rect.center);
        }
    }
}
