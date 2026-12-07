using System;
using System.Collections.Generic;
using System.Text;
using SuperSmashLike.Core;
using SuperSmashLike.InputSystem;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

// ============================================================
// 【踩坑·必读】命名空间遮蔽
// ------------------------------------------------------------
// 本项目有自己的 `SuperSmashLike.InputSystem` 命名空间，
// 与本工程同时 using 了 `UnityEngine.InputSystem` 时，
// 单独写 `InputSystem.AddDevice(...)` 会被解析成**本项目命名空间**，
// 于是报 CS0234 "类型或命名空间名 AddDevice 不存在"。
// 修法：给 Unity 的那个静态类起别名（下面的 using 语句），
// 全文件改用别名调用，不做全限定名长串。
// ============================================================
using IsDevice = UnityEngine.InputSystem.InputSystem;

// ============================================================
// M31VerifyWizard — 终验问题清单（Q11~Q30）修复的结构化验证台
// ------------------------------------------------------------
// 【为什么单独写一个】
//   清单里的问题大多是"真机/时序"问题，编辑器里靠人眼看代码证明不了。
//   本向导把可自动判定的部分收敛成纯函数 / 反射断言：
//   · Q11 双手柄分配：用虚拟手柄驱动 PlayerInputBinding.Resolve，
//     断言"N 个手柄玩家 → 各自独占第 N 台、互不重复"。
//   · 其余项各自有 Verify 方法，随修复进度逐步补齐。
// 【纪律】只读代码状态 + 造临时虚拟设备，跑完必定清理（不污染编辑器）。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class M31VerifyWizard
    {
        private static readonly StringBuilder Report = new StringBuilder();
        private static int _ok, _fail;

        [MenuItem("Tools/SuperSmashLike/61. Verify Final Issues (Q11-Q30)", priority = 610)]
        public static void Run()
        {
            Report.Clear(); _ok = 0; _fail = 0;
            Report.AppendLine("=== M31 终验问题清单验证 ===");
            Report.AppendLine($"时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Report.AppendLine();

            VerifyQ11TwoGamepads();

            Report.AppendLine();
            Report.AppendLine($"=== 结果: OK {_ok} / FAIL {_fail} ===");

            string path = System.IO.Path.Combine(Application.dataPath, "..", "M31_verify_report.txt");
            System.IO.File.WriteAllText(path, Report.ToString(), new UTF8Encoding(false));
            Debug.Log(Report.ToString());
            Debug.Log($"[M31Verify] 报告已写入 {System.IO.Path.GetFullPath(path)}");
        }

        // ============================================================
        // Q11：双手柄分配——核心断言是"一人一柄、序号不重复、不退化"
        // ============================================================
        private static void VerifyQ11TwoGamepads()
        {
            Report.AppendLine("--- Q11 双手柄分配 ---");

            var created = new List<Gamepad>();
            try
            {
                // 造两把虚拟手柄（编辑器无真柄时也能验证分配算法）
                var p0 = IsDevice.AddDevice<Gamepad>("TestPad0");
                var p1 = IsDevice.AddDevice<Gamepad>("TestPad1");
                created.Add(p0); created.Add(p1);

                // 场景：两个人类槽（pid 0、1）都选手柄；另有一个键盘槽（pid 2）
                var ids = new List<int> { 0, 1, 2 };
                var devices = new Dictionary<int, int> { { 0, 2 }, { 1, 2 }, { 2, 0 } };

                var pads = InputManager.CollectGamepads();
                Report.AppendLine($"  可用手柄数 = {pads.Count}（期望 >= 2）");
                Check("Q11-1 设备池至少 2 台", pads.Count >= 2);

                var res = PlayerInputBinding.Resolve(ids, pid => devices[pid], pads, false);

                bool has0 = res.TryGetValue(0, out var b0);
                bool has1 = res.TryGetValue(1, out var b1);
                Check("Q11-2 两个手柄玩家都解析出绑定", has0 && has1);

                if (has0 && has1)
                {
                    Report.AppendLine($"  P0: pad={b0.gamepadIndex} device={Name(b0.exclusiveDevice)} degraded={b0.degraded}");
                    Report.AppendLine($"  P1: pad={b1.gamepadIndex} device={Name(b1.exclusiveDevice)} degraded={b1.degraded}");

                    Check("Q11-3 两人分到不同手柄序号", b0.gamepadIndex != b1.gamepadIndex);
                    Check("Q11-4 两人独占不同物理设备",
                        b0.exclusiveDevice != null && b1.exclusiveDevice != null &&
                        b0.exclusiveDevice != b1.exclusiveDevice);
                    Check("Q11-5 两人均未退化（手柄足够）", !b0.degraded && !b1.degraded);
                    Check("Q11-6 分组均为 Gamepad",
                        Contains(b0.groups, "Gamepad") && Contains(b1.groups, "Gamepad"));
                }

                bool has2 = res.TryGetValue(2, out var b2);
                if (has2)
                {
                    Report.AppendLine($"  P2(键盘): groups=[{string.Join("|", b2.groups)}] 独占={Name(b2.exclusiveDevice)}");
                    Check("Q11-7 键盘玩家不独占手柄", b2.exclusiveDevice == null);
                }

                // 只有 1 台手柄时的退化行为应明确（不能静默抢键）
                var onePad = new List<Gamepad> { pads[0] };
                var res1 = PlayerInputBinding.Resolve(new List<int> { 0, 1 },
                    pid => pid == 0 ? 2 : 2, onePad, false);
                bool d0 = res1.TryGetValue(0, out var c0) && c0.degraded;
                bool d1 = res1.TryGetValue(1, out var c1) && c1.degraded;
                Report.AppendLine($"  单柄兜底: P0.degraded={d0} P1.degraded={d1}（期望后者为 true）");
                Check("Q11-8 手柄不足时第 2 人标记退化", d1);
            }
            catch (Exception e)
            {
                Check("Q11 异常", false, e.Message);
            }
            finally
            {
                foreach (var gp in created)
                    if (gp != null && gp.added) IsDevice.RemoveDevice(gp);
            }
        }

        // ============================================================
        // 工具
        // ============================================================
        private static string Name(InputDevice d) => d == null ? "无" : d.name;

        private static bool Contains(string[] arr, string v)
        {
            if (arr == null) return false;
            foreach (var s in arr) if (s == v) return true;
            return false;
        }

        private static void Check(string label, bool pass, string detail = null)
        {
            if (pass) { _ok++; Report.AppendLine($"  [OK] {label}"); }
            else { _fail++; Report.AppendLine($"  [FAIL] {label}" + (detail != null ? $" | {detail}" : "")); }
        }
    }
}
