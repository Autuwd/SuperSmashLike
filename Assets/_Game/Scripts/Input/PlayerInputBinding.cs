using System.Collections.Generic;
using UnityEngine.InputSystem;

// ============================================================
// PlayerInputBinding — 玩家槽位 → 输入设备 的权威解析层（2026-12-02 新增）
// ------------------------------------------------------------
// 【为什么新增这个文件】
//   旧实现把"设备绑定"硬编码成「第 1 个人类 = 键盘P1区，第 2 个人类 = 键盘P2区 + 手柄」，
//   于是一局里**最多只有一个人能用手柄**：两个人都选手柄时，两个 InputManager
//   都拿 Gamepad 组掩码 → 同一个手柄同时驱动两个角色（B2 不通过项 Q05）；
//   第 3/4 个人类直接没有输入（Q01 里 P3/P4 被当成自动槽自动确认）。
//
// 【本层的职责（单一事实来源）】
//   1. 把"每个玩家选了什么操作方式"（GameManager.playerDevice）翻译成
//      「要匹配的绑定分组集合」+「要独占的 InputDevice」。
//   2. 键盘区（KeyboardP1 / KeyboardP2）天然互不重叠，不做设备独占。
//   3. 手柄是**共享设备池**：按"选手柄的玩家顺序"逐个分配 Gamepad.all[0], [1], ...
//      第 N 个手柄玩家独占第 N 个物理手柄；没有第 2 个手柄时，第 2 个手柄玩家
//      退化为「与第 1 个手柄玩家同设备」（保持旧可用行为），并在日志里告警。
//   4. 手机端只有一个虚拟 Gamepad，逻辑同上，但上限固定为 1。
//
// 【为什么用"独占设备"而不是"按设备过滤绑定"】
//   Input System 的 bindingMask（分组）只能做"按键级"过滤，
//   两个玩家都设 Gamepad 组时必然会同时响应同一手柄。
//   InputActionMap.devices / InputActionAsset.devices 能真正把资产限制到具体设备，
//   这是唯一能做到"一个手柄只驱动一个角色"的官方机制。
// ============================================================
namespace SuperSmashLike.InputSystem
{
    /// <summary>一次设备绑定的解析结果（供 InputManager 应用 + 供 UI/日志展示）。</summary>
    public struct PlayerBinding
    {
        public int playerID;          // 槽位下标（== playerID）
        public int device;            // 0=键盘P1区 1=键盘P2区 2=手柄
        public int gamepadIndex;      // 手柄序号（0 基）；非手柄或没有可用手柄时为 -1
        public string[] groups;       // 要匹配的绑定分组（交给 InputBinding.MaskByGroups）
        public InputDevice exclusiveDevice;  // 要独占的物理设备（null = 不独占）
        public bool degraded;         // true = 想要独占手柄但没分到（共享第 1 个手柄）

        public bool UsesGamepad => device == 2;
    }

    public static class PlayerInputBinding
    {
        public const string GroupKeyboardP1 = "KeyboardP1";
        public const string GroupKeyboardP2 = "KeyboardP2";
        public const string GroupGamepad = "Gamepad";

        /// <summary>把操作方式编号翻译成绑定分组（不含手柄独占逻辑）。</summary>
        /// <param name="device">0=键盘P1区 1=键盘P2区 2=手柄</param>
        /// <param name="mobile">手机端：键盘区也要并上手柄组（虚拟按键就是 Gamepad）</param>
        public static string[] GroupsForDevice(int device, bool mobile)
        {
            string kb = device == 1 ? GroupKeyboardP2 : GroupKeyboardP1;
            if (device == 2) return new[] { GroupGamepad };
            return mobile ? new[] { kb, GroupGamepad } : new[] { kb };
        }

        /// <summary>
        /// 【做什么】为一局里的全部玩家解析设备绑定。
        /// 【入参】playerIds：本局人类槽的 pid（按升序）；deviceOf：pid → 操作方式（0/1/2）。
        /// 【出参】pid → PlayerBinding。
        /// 【手柄池规则】按 playerIds 顺序扫描，遇到 device==2 的玩家依次领取第 0/1/2… 个手柄。
        ///   领取数量超过实际手柄数时，多出来的玩家共享最后一个手柄（degraded=true）。
        /// 【注意】纯函数，不读 MonoBehaviour 状态，便于无场景单测。
        /// </summary>
        public static Dictionary<int, PlayerBinding> Resolve(
            IList<int> playerIds,
            System.Func<int, int> deviceOf,
            IList<Gamepad> gamepads,
            bool mobile)
        {
            var result = new Dictionary<int, PlayerBinding>();
            int padCount = gamepads != null ? gamepads.Count : 0;
            int padCursor = 0;
            // 【无手柄兜底】记录键盘两区是否已被占用，避免退化时与他人抢同一套键
            bool kbP1Taken = false, kbP2Taken = false;

            if (playerIds == null) return result;

            for (int i = 0; i < playerIds.Count; i++)
            {
                int pid = playerIds[i];
                int device = deviceOf != null ? deviceOf(pid) : 0;

                var pb = new PlayerBinding
                {
                    playerID = pid,
                    device = device,
                    gamepadIndex = -1,
                    groups = GroupsForDevice(device, mobile),
                    exclusiveDevice = null,
                    degraded = false,
                };

                if (device == 1) kbP2Taken = true;
                else if (device == 0) kbP1Taken = true;

                if (device == 2 && padCount > 0)
                {
                    // 第 N 个手柄玩家领第 N 个手柄；超出池子时退化共享最后一个
                    int idx = padCursor < padCount ? padCursor : padCount - 1;
                    pb.gamepadIndex = idx;
                    pb.exclusiveDevice = gamepads[idx];
                    pb.degraded = padCursor >= padCount;
                    padCursor++;
                }
                else if (device == 2)
                {
                    // 【无手柄兜底】选了手柄但系统里一台都没有（打包到纯键盘机器 / 手柄掉线）。
                    //   优先分给他一个"还没人用"的键盘区；两区都被占了就只能与 P1 区共用。
                    string kb;
                    if (!kbP1Taken) { kb = GroupKeyboardP1; kbP1Taken = true; }
                    else if (!kbP2Taken) { kb = GroupKeyboardP2; kbP2Taken = true; }
                    else kb = GroupKeyboardP1;

                    pb.groups = new[] { kb };
                    pb.degraded = true;
                }

                result[pid] = pb;
            }

            return result;
        }
    }
}
