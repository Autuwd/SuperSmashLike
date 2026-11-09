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
        // 确认：J / 小键盘1 / 手柄 A
        public static bool SubmitPressed() => MenuInput.SubmitPressed();

        // 返回：K / 小键盘2 / Esc / 手柄 B
        public static bool CancelPressed() => MenuInput.CancelPressed();

        public static bool UpPressed() => MenuInput.UpPressed();
        public static bool DownPressed() => MenuInput.DownPressed();
        public static bool LeftPressed() => MenuInput.LeftPressed();
        public static bool RightPressed() => MenuInput.RightPressed();

        public static Vector2 GamepadNav() => MenuInput.GamepadNav();
    }
}
