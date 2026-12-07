using UnityEngine;

// ============================================================
// MenuInputBridge — 把 internal 的 MenuInput 暴露给 Core 层
// 职责：CompetitionManager 位于 Core 命名空间，无法直接调用
//       SuperSmashLike.UI.MenuInput（internal）。这里提供极薄的公开转发。
// 架构位置：UI 层
// ============================================================
namespace SuperSmashLike.UI
{
    public static class MenuInputBridge
    {
        // 确认：J / 小键盘1 / 手柄 A（任意一柄）
        public static bool SubmitPressed() => MenuInput.SubmitPressed();

        // 返回：K / 小键盘2 / Esc / 手柄 B（任意一柄）
        public static bool CancelPressed() => MenuInput.CancelPressed();

        public static bool UpPressed() => MenuInput.UpPressed();
        public static bool DownPressed() => MenuInput.DownPressed();
        public static bool LeftPressed() => MenuInput.LeftPressed();
        public static bool RightPressed() => MenuInput.RightPressed();

        public static Vector2 GamepadNav() => MenuInput.GamepadNav();

        // 【多手柄 2026-12-02】按需暴露各手柄键位与带每柄独立冷却的方向导航，
        //   供 Training 层（TrainingMenuPanel 等）直接使用，不再依赖 Gamepad.current。
        public static bool GamepadButtonSouthPressed() => MenuInput.GamepadButtonSouthPressed();
        public static bool GamepadButtonEastPressed() => MenuInput.GamepadButtonEastPressed();
        public static bool GamepadLeftShoulderPressed() => MenuInput.GamepadLeftShoulderPressed();
        public static bool GamepadRightShoulderPressed() => MenuInput.GamepadRightShoulderPressed();
        public static bool GamepadLeftTriggerPressed() => MenuInput.GamepadLeftTriggerPressed();
        public static bool GamepadRightTriggerPressed() => MenuInput.GamepadRightTriggerPressed();
        /// <summary>边沿触发后开始连发所需的按住时长（0.45s），面板可直接用于初始化。</summary>
        public const float NavInitialDelay = MenuInput.NavInitialDelay;
        public const float NavRepeatInterval = MenuInput.NavRepeatInterval;

        public static Vector2 GamepadNavRepeat(float initialDelay, string channel = null,
                                               float repeatInterval = MenuInput.NavRepeatInterval)
            => MenuInput.GamepadNavRepeat(initialDelay, channel, repeatInterval);
    }
}
