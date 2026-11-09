using UnityEngine;
using UnityEngine.InputSystem;

namespace SuperSmashLike.UI
{
    // ============================================================
    // MenuInput — 菜单键读取的统一入口
    // 职责：同时兼容旧 Input Manager 与新 Input System，避免工程切到
    //       "Input System Package (New)" 后 J/K/Esc 等菜单键全部失效。
    // 约定：同一个按键只返回一次 true；调用方仍只执行一次动作。
    // ============================================================
    internal static class MenuInput
    {
        public static bool Down(KeyCode legacyKey, Key newKey)
        {
            if (LegacyDown(legacyKey)) return true;
            var keyboard = Keyboard.current;
            return keyboard != null && keyboard[newKey].wasPressedThisFrame;
        }

        // 局外菜单统一确认键：J / 小键盘1 / 手柄 A。
        // 不把回车算进来，避免和 EventSystem 的 Submit 同帧重复触发按钮。
        public static bool SubmitPressed()
        {
            if (KeyboardSubmitPressed()) return true;

            var gp = Gamepad.current;
            return gp != null && gp.buttonSouth.wasPressedThisFrame;
        }

        // 只返回键盘 J / 小键盘1。
        // 【为什么】EventSystem 的 Submit 已经覆盖 回车/空格/手柄A；
        //   选中 UGUI 控件的面板若再手写手柄A，会和 EventSystem 同帧各触发一次。
        public static bool KeyboardSubmitPressed()
        {
            return Down(KeyCode.J, Key.J) || Down(KeyCode.Keypad1, Key.Numpad1);
        }

        // 局外菜单统一返回键：K / 小键盘2 / Esc / 手柄 B。
        public static bool CancelPressed()
        {
            if (Down(KeyCode.K, Key.K) || Down(KeyCode.Keypad2, Key.Numpad2) ||
                Down(KeyCode.Escape, Key.Escape))
                return true;

            var gp = Gamepad.current;
            return gp != null && gp.buttonEast.wasPressedThisFrame;
        }

        // 【做什么】菜单四方向：键盘方向键 + WASD，语义与手柄十字键一致。
        // 【为什么】各面板只关心“上/下/左/右”，不直接写 Key，减少对 InputSystem 命名空间的耦合。
        public static bool UpPressed()
        {
            return Down(KeyCode.UpArrow, Key.UpArrow) || Down(KeyCode.W, Key.W);
        }

        public static bool DownPressed()
        {
            return Down(KeyCode.DownArrow, Key.DownArrow) || Down(KeyCode.S, Key.S);
        }

        public static bool LeftPressed()
        {
            return Down(KeyCode.LeftArrow, Key.LeftArrow) || Down(KeyCode.A, Key.A);
        }

        public static bool RightPressed()
        {
            return Down(KeyCode.RightArrow, Key.RightArrow) || Down(KeyCode.D, Key.D);
        }

        // 手柄左摇杆/十字键取绝对值更大的一个，供各菜单的方向导航复用。
        public static Vector2 GamepadNav()
        {
            var gp = Gamepad.current;
            if (gp == null) return Vector2.zero;

            Vector2 stick = gp.leftStick.ReadValue();
            Vector2 dpad = gp.dpad.ReadValue();
            return dpad.sqrMagnitude > stick.sqrMagnitude ? dpad : stick;
        }

        // 旧输入被工程禁用时，UnityEngine.Input 会抛 InvalidOperationException；
        // 这里静默降级到新 Input System，不影响鼠标/EventSystem。
        private static bool LegacyDown(KeyCode key)
        {
            try
            {
                return Input.GetKeyDown(key);
            }
            catch (System.InvalidOperationException)
            {
                return false;
            }
        }
    }
}
