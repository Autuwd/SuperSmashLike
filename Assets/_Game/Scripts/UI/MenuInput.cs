using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuperSmashLike.UI
{
    // ============================================================
    // MenuInput — 菜单键读取的统一入口
    // 职责：同时兼容旧 Input Manager 与新 Input System，避免工程切到
    //       "Input System Package (New)" 后 J/K/Esc 等菜单键全部失效。
    // 约定：同一个按键只返回一次 true；调用方仍只执行一次动作。
    //
    // 【多手柄统一 2026-12-02】旧实现手柄一律只认 Gamepad.current（最近用过的一柄），
    //   导致菜单/暂停/规则/舞台/设置/训练/出招表/结算里第 2/3/4 柄手柄全部失灵，
    //   与战斗层已收敛的 Gamepad.all[i] 语义不一致。
    //   这里把手柄读取统一收敛为「遍历全部已连接手柄」，任何一柄都能驱动 UI。
    // ============================================================
    internal static class MenuInput
    {
        #region 键盘

        public static bool Down(KeyCode legacyKey, Key newKey)
        {
            if (LegacyDown(legacyKey)) return true;
            if (newKey == Key.None) return false;     // 未映射的键不走新系统（避免无效索引）
            var keyboard = Keyboard.current;
            return keyboard != null && keyboard[newKey].wasPressedThisFrame;
        }

        // 键盘确认：J / 小键盘1 / 回车（含小键盘回车）。
        // 【历史】旧版刻意排除回车，理由是"EventSystem 的 Submit 已覆盖 回车/空格/手柄A，
        //   面板再手写回车会同帧各触发一次"。
        // 【Q13 2026-12-03】EventSystem 的自动导航/提交已被全局关闭
        //   （MobileTouchControls.FixEventSystem → sendNavigationEvents = false），
        //   回车不再由 EventSystem 派发 → 旧理由失效，而底部提示条一直写着"回车 确认"。
        //   这里补回回车，键盘确认键集合才和手柄 A 完全对齐（一一对应）。
        //   【注意】空格仍不加入：战斗中空格=跳跃、选人页空格=出招表，语义冲突。
        public static bool KeyboardSubmitPressed()
        {
            return Down(KeyCode.J, Key.J) || Down(KeyCode.Keypad1, Key.Numpad1)
                || Down(KeyCode.Return, Key.Enter) || Down(KeyCode.KeypadEnter, Key.NumpadEnter);
        }

        // 局外菜单统一确认键：J / 小键盘1 / 回车 / 手柄 A（任意一柄）。
        public static bool SubmitPressed()
        {
            return KeyboardSubmitPressed() || GamepadButtonSouthPressed();
        }

        // 局外菜单统一返回键：K / 小键盘2 / Esc / 手柄 B（任意一柄）。
        public static bool CancelPressed()
        {
            if (Down(KeyCode.K, Key.K) || Down(KeyCode.Keypad2, Key.Numpad2) ||
                Down(KeyCode.Escape, Key.Escape))
                return true;
            return GamepadButtonEastPressed();
        }

        // 【做什么】把"旧 Input Manager 的 KeyCode"直接升级成"新旧双通道"读取。
        // 【为什么】工程里还有一批面板（选人 / 暂停 / 出招表 / 训练 / 规则 / 舞台）
        //   只写了 Input.GetKeyDown(KeyCode.xxx) 一套旧方案。工程切到
        //   "Input System Package (New)" 后这套会抛 InvalidOperationException → 键盘直接失效，
        //   与手柄的兼容性完全不对等。
        //   统一走这里以后：每个旧写法同时具备"旧 Input Manager + 新 Input System"两条通道，
        //   且与 MenuInput.Down(legacyKey, newKey) 是同一套语义（只返回一次 true）。
        public static bool Down(KeyCode key)
        {
            return Down(key, MapLegacy(key));
        }

        // 【做什么】KeyCode → 新 Input System 的 Key 映射（只覆盖菜单用到的键）
        // 【注意】没列出的键退回 None：Down() 里 Keyboard.current[Key.None] 不会误命中。
        private static Key MapLegacy(KeyCode k)
        {
            switch (k)
            {
                case KeyCode.W: return Key.W;
                case KeyCode.A: return Key.A;
                case KeyCode.S: return Key.S;
                case KeyCode.D: return Key.D;
                case KeyCode.Q: return Key.Q;
                case KeyCode.E: return Key.E;
                case KeyCode.J: return Key.J;
                case KeyCode.K: return Key.K;
                case KeyCode.L: return Key.L;
                case KeyCode.U: return Key.U;
                case KeyCode.T: return Key.T;
                case KeyCode.F: return Key.F;
                case KeyCode.P: return Key.P;
                case KeyCode.Space: return Key.Space;
                case KeyCode.Return: return Key.Enter;
                case KeyCode.KeypadEnter: return Key.NumpadEnter;
                case KeyCode.Escape: return Key.Escape;
                case KeyCode.Tab: return Key.Tab;
                case KeyCode.UpArrow: return Key.UpArrow;
                case KeyCode.DownArrow: return Key.DownArrow;
                case KeyCode.LeftArrow: return Key.LeftArrow;
                case KeyCode.RightArrow: return Key.RightArrow;
                case KeyCode.Keypad0: return Key.Numpad0;
                case KeyCode.Keypad1: return Key.Numpad1;
                case KeyCode.Keypad2: return Key.Numpad2;
                case KeyCode.Keypad3: return Key.Numpad3;
                case KeyCode.Keypad4: return Key.Numpad4;
                case KeyCode.Keypad5: return Key.Numpad5;
                case KeyCode.Keypad7: return Key.Numpad7;
                case KeyCode.Keypad8: return Key.Numpad8;
                case KeyCode.Keypad9: return Key.Numpad9;
                default: return Key.None;
            }
        }

        // 【做什么】菜单四方向：键盘方向键 + WASD，语义与手柄十字键一致。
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

        // ============================================================
        // 【Q16 2026-12-03】单一方向裁决：一帧只允许一个方向生效
        // ------------------------------------------------------------
        // 【为什么需要】各面板普遍写成
        //     int vertical = 0, horizontal = 0;
        //     if (nav.y > 0.5f) vertical = -1;
        //     if (nav.x < -0.5f) horizontal = -1;   // ← 两个都可能被赋值
        //   于是「摇杆有一点斜」时上下和左右同时成立；而左右分支排在前面并 return，
        //   玩家看到的就是「按上下却顺手把选项改了」。
        //   UINavigator.Poll 里是 if/else if，问题变成「一帧只吃一个轴，斜向量要两帧才走完」
        //   → 体感是「十字键隔一个跳一个」。
        // 【做法】把「键盘四向」与「手柄方向」合并后，只保留优先级最高的一个方向返回。
        //   优先级与键盘的物理直觉一致：上下（换行/换项）优先于左右（调值）。
        // 【参数】keyboard* 传各面板自己算好的键盘布尔（保留它们原有的键位差异）。
        // 【返回】只有其中一个非零：(-1/0/1, 0) 或 (0, -1/1)。
        // ============================================================
        public static Vector2 ResolveAxis(
            bool up, bool down, bool left, bool right,
            float repeatDelay = NavInitialDelay, string channel = null,
            Gamepad only = null)
        {
            // ① 键盘优先（wasPressedThisFrame：一次物理按键只在此帧为真，天然"一下一格"）
            if (up)    return new Vector2(0f, -1f);   // -1 = 屏幕上移
            if (down)  return new Vector2(0f,  1f);
            if (left)  return new Vector2(-1f, 0f);
            if (right) return new Vector2( 1f, 0f);

            // ② 手柄：GamepadNavRepeat 内部已是「边沿触发 + 长按连发」，
            //    与键盘语义对齐（一下 = 一格），这里再按同一优先级取一个轴。
            //    【Q11 2026-12-07】only 非空时只看这一柄：
            //    选人页是「每柄各调一次 ResolveAxis」，原先每柄都会扫到全表最强者，
            //    结果一柄推方向 → 四个槽位一起动。
            Vector2 nav = GamepadNavRepeat(repeatDelay, channel, NavRepeatInterval, only);
            if (nav.y > 0.5f)  return new Vector2(0f, -1f);
            if (nav.y < -0.5f) return new Vector2(0f,  1f);
            if (nav.x < -0.5f) return new Vector2(-1f, 0f);
            if (nav.x > 0.5f)  return new Vector2( 1f, 0f);

            return Vector2.zero;
        }

        #endregion

        #region 多手柄按钮扫描

        // 遍历所有已连接手柄，任一柄在「本帧按下」即 true。
        // 这是 UI 层（共享菜单焦点）与战斗层（一柄一人）语义区别所在：
        // 菜单里任何一柄手柄都该能确认/返回，不能只认最近用过的那一柄。
        public static bool GamepadButtonSouthPressed() => AnyGamepadPressed(g => g.buttonSouth.wasPressedThisFrame);
        public static bool GamepadButtonEastPressed()  => AnyGamepadPressed(g => g.buttonEast.wasPressedThisFrame);
        public static bool GamepadButtonWestPressed()  => AnyGamepadPressed(g => g.buttonWest.wasPressedThisFrame);
        public static bool GamepadButtonNorthPressed() => AnyGamepadPressed(g => g.buttonNorth.wasPressedThisFrame);
        public static bool GamepadLeftShoulderPressed() => AnyGamepadPressed(g => g.leftShoulder.wasPressedThisFrame);
        public static bool GamepadRightShoulderPressed() => AnyGamepadPressed(g => g.rightShoulder.wasPressedThisFrame);
        public static bool GamepadLeftTriggerPressed() => AnyGamepadPressed(g => g.leftTrigger.wasPressedThisFrame);
        public static bool GamepadRightTriggerPressed() => AnyGamepadPressed(g => g.rightTrigger.wasPressedThisFrame);
        // 【Q24】Start / 菜单键（训练模式里唯一能唤出菜单的手柄键）
        public static bool GamepadStartPressed() => AnyGamepadPressed(g => g.startButton.wasPressedThisFrame);

        // 任一柄本帧按下面键/肩键/扳机（用于「按面键时忽略摇杆」的防串扰判定）。
        public static bool GamepadAnyFaceOrShoulderPressed()
            => AnyGamepadPressed(g =>
                g.buttonSouth.wasPressedThisFrame || g.buttonEast.wasPressedThisFrame ||
                g.buttonWest.wasPressedThisFrame  || g.buttonNorth.wasPressedThisFrame ||
                g.leftShoulder.wasPressedThisFrame || g.rightShoulder.wasPressedThisFrame ||
                g.leftTrigger.wasPressedThisFrame  || g.rightTrigger.wasPressedThisFrame);

        // 任一柄本帧有任意活动（用于「最近设备」提示切换），含 start/select 与摇杆/十字键。
        public static bool GamepadAnyActivity()
            => AnyGamepadPressed(g =>
                g.buttonSouth.wasPressedThisFrame  || g.buttonEast.wasPressedThisFrame  ||
                g.buttonWest.wasPressedThisFrame   || g.buttonNorth.wasPressedThisFrame ||
                g.leftShoulder.wasPressedThisFrame || g.rightShoulder.wasPressedThisFrame ||
                g.leftTrigger.wasPressedThisFrame  || g.rightTrigger.wasPressedThisFrame ||
                g.startButton.wasPressedThisFrame  || g.selectButton.wasPressedThisFrame ||
                g.leftStick.ReadValue().sqrMagnitude > 0.25f ||
                g.dpad.ReadValue().sqrMagnitude > 0.25f);

        private static bool AnyGamepadPressed(System.Func<Gamepad, bool> test)
        {
            foreach (var gp in Gamepad.all)
                if (gp != null && gp.added && test(gp)) return true;
            return false;
        }

        // ============================================================
        // 【Q15 根治 2026-12-05】全局「最近使用设备」
        // ------------------------------------------------------------
        // 现象（主人实测）：用手柄操作时，底部提示/面板内提示仍显示键盘按键。
        // 根因：每个面板（KeyHintBar / MoveListUI / SettingsPanel / …）**各自**
        //   维护一份"最近设备"判断，判据还不统一：
        //     · KeyHintBar 用"手柄有动作 + 从没按过键盘"的弱判据；
        //     · MoveListUI 用 3 帧迟滞；
        //     · 其它面板大多只认键盘。
        //   于是同一个时刻，底部条认为"键盘"、出招表认为"手柄"，玩家看到的就是
        //   "明明是手柄却在教键盘键"。
        // 修法：把"最近设备"收敛成**唯一一处**静态状态（下面这两个字段），
        //   任何面板都只能读 `LastDeviceIsGamepad`，不允许再自己判一遍。
        //   推进规则：任一帧手柄有活动 → 手柄；键盘有按键 → 键盘。
        //   两者同帧都有（极少见）→ 以手柄为准（手柄是更明确的意图）。
        // ============================================================
        private static bool s_lastDeviceIsGamepad;
        private static bool s_deviceKnown;

        /// <summary>最近一次输入是否来自手柄（全局唯一权威，所有 UI 提示都读它）。</summary>
        public static bool LastDeviceIsGamepad => s_lastDeviceIsGamepad;

        /// <summary>是否已经识别过设备（第一次按键前为 false，UI 可据此给默认值）。</summary>
        public static bool DeviceKnown => s_deviceKnown;

        /// <summary>
        /// 每帧推进一次"最近设备"。由 KeyHintBar 在其 Update 里调用一次即可
        /// （它是常驻组件，生命周期覆盖所有面板）。
        /// </summary>
        public static void TickDeviceTracker()
        {
            bool padActuated = GamepadAnyActivity();

            var kb = Keyboard.current;
            bool kbActuated = kb != null && kb.anyKey.wasPressedThisFrame;

            if (padActuated)
            {
                s_lastDeviceIsGamepad = true;
                s_deviceKnown = true;
            }
            else if (kbActuated)
            {
                s_lastDeviceIsGamepad = false;
                s_deviceKnown = true;
            }
        }

        /// <summary>兼容旧调用：返回与全局状态一致的判断。</summary>
        public static bool UsingGamepad() => s_lastDeviceIsGamepad;

        // ============================================================
        // 【Q15 根治】按键名统一查询表
        // ------------------------------------------------------------
        // 面板里那些 "J / 回车 确定" "K / Esc 返回" 是**写死的键盘文案**，
        // 手柄玩家看到的永远是键盘键（主人反复反馈的那条）。
        // 这里提供一组语义化按键名：按当前设备返回键盘或手柄的写法，
        // 各面板只需拼文案，不再关心设备。
        //
        // 用法：$"{MenuInput.KeySubmit} 确定   {MenuInput.KeyCancel} 返回"
        // ============================================================
        public static string KeySubmit => UsingGamepad() ? "A" : "J";
        public static string KeyCancel => UsingGamepad() ? "B" : "K";
        public static string KeyMenu => UsingGamepad() ? "Start" : "Esc";
        public static string KeyPrevTab => UsingGamepad() ? "LB" : "Q";
        public static string KeyNextTab => UsingGamepad() ? "RB" : "E";
        public static string KeyNav => UsingGamepad() ? "摇杆/十字键" : "↑↓←→";

        /// <summary>整条"导航/确定/返回"提示（各面板底栏通用）。</summary>
        public static string NavHint =>
            $"{KeyNav} 选择     {KeySubmit} 确定     {KeyCancel} 返回";

        #endregion

        #region 多手柄方向导航

        // 手柄左摇杆/十字键取绝对值更大的一个，供各菜单的方向导航复用。
        // 【多手柄】遍历所有手柄，返回「强度最大」的那柄的方向；
        //   不再只认 Gamepad.current。
        public static Vector2 GamepadNav()
        {
            Vector2 best = Vector2.zero;
            float bestMag = 0f;

            foreach (var gp in Gamepad.all)
            {
                if (gp == null || !gp.added) continue;
                Vector2 v = MaxAxis(gp);
                float m = v.sqrMagnitude;
                if (m > bestMag) { bestMag = m; best = v; }
            }

            return best;
        }

        // 【Q20 2026-12-03 根因修复】边沿触发 + 长按连发
        // ------------------------------------------------------------
        // 【为什么会「隔一个跳一个」】
        //   keyboard 走 wasPressedThisFrame：一次物理按键 = **永远只有 1 帧**为真，
        //   所以键盘无论按多久，焦点都只走 1 格 —— 这就是主人说"键盘是对的"的原因。
        //   而 gamepad 旧实现是「每帧直接读模拟量 + 时间冷却闸门」：
        //       t=0.00 按下 → 触发一次，next = 0.18
        //       t=0.18 还按着 → 又触发一次，next = 0.36
        //   人手点一下十字键普遍是 120~250ms，**超过 180ms 的那一下就会触发两次**，
        //   焦点索引变成 0 → 2 → 4，玩家看到的就是"隔一个跳一个"。
        //   同一个 bug 也解释"按一下却动了两个"。
        // 【修法】放弃"冷却闸门"，改成和键盘同构的状态机：
        //   · 方向从「无」变「有」→ 立即触发 1 次（等价于键盘的 wasPressedThisFrame）
        //   · 保持同一方向 → 只有按住超过 NavInitialDelay 才开始连发，间隔 NavRepeatInterval
        //   · 方向变化（含从有变无）→ 复位，下次按下立刻响应
        //   这样"点一下 = 一格"与键盘完全一致；连发仍然保留，方便长列表快速移动。
        // ------------------------------------------------------------
        // 【为什么 NavInitialDelay 取 0.45s】人类点按的上限约 250ms，
        //   留 200ms 余量保证任何"点一下"都不会误触发第二次。
        public const float NavInitialDelay = 0.45f;
        public const float NavRepeatInterval = 0.12f;

        private sealed class NavHold
        {
            public Vector2 Dir;       // 上一次看到的轴向（zero = 已松开）
            public float NextTime;    // 下次允许触发的时间（连发用）
        }

        private static readonly Dictionary<string, NavHold> _navHolds = new();

        private static string NavKey(string channel, int deviceId)
            => (string.IsNullOrEmpty(channel) ? "menu" : channel) + "#" + deviceId;

        /// <summary>
        /// 多手柄方向导航（边沿触发 + 长按连发）。
        /// 【返回】本帧应生效的方向向量（已主轴化）；不需要动作时返回 zero。
        /// 【initialDelay】首次按下后需要按住多久才开始连发；小于 NavInitialDelay 时
        ///   一律按 NavInitialDelay 处理（防止旧序列化值 0.18 让"点一下"变成"走两格"）。
        /// 【channel】方向通道名：不同面板用不同通道，状态互不干扰（见 NavKey 注释）。
        /// </summary>
        public static Vector2 GamepadNavRepeat(
            float initialDelay = NavInitialDelay,
            string channel = null,
            float repeatInterval = NavRepeatInterval,
            Gamepad only = null)
        {
            float now = Time.unscaledTime;
            if (initialDelay < NavInitialDelay) initialDelay = NavInitialDelay;
            if (repeatInterval <= 0f) repeatInterval = NavRepeatInterval;

            Vector2 best = Vector2.zero;
            float bestMag = 0f;

            // 【Q11 2026-12-07】only 非空 → 只处理这一柄（选人页按槽位隔离方向输入）。
            //   为 null 时保持原语义：任意一柄都能操作共享菜单焦点。
            var pads = only != null ? null : Gamepad.all;
            int padCount = only != null ? 1 : pads.Count;
            for (int pi = 0; pi < padCount; pi++)
            {
                var gp = only != null ? only : pads[pi];
                if (gp == null || !gp.added) continue;

                Vector2 v = MaxAxis(gp);            // 已做死区 + 主轴化，要么 zero 要么正交单位向
                bool live = v.sqrMagnitude >= 0.25f;
                int id = gp.deviceId;
                string key = NavKey(channel, id);
                _navHolds.TryGetValue(key, out var h);

                if (!live)
                {
                    // 松开：立刻复位，保证下一次按下能马上响应（不受连发节流影响）
                    if (h != null) { h.Dir = Vector2.zero; h.NextTime = 0f; }
                    continue;
                }

                if (h == null) { h = new NavHold(); _navHolds[key] = h; }

                bool isNewDir = h.Dir != v;         // 首次按下 / 换方向 都算"新"
                bool fire;

                if (isNewDir)
                {
                    fire = true;                    // 边沿立即触发一次（= 键盘 wasPressedThisFrame）
                    h.Dir = v;
                    h.NextTime = now + initialDelay;
                }
                else if (now >= h.NextTime)
                {
                    fire = true;                    // 长按连发
                    h.NextTime = now + repeatInterval;
                }
                else
                {
                    fire = false;
                }

                if (!fire) continue;

                float m = v.sqrMagnitude;
                if (m > bestMag) { bestMag = m; best = v; }
            }

            // 轻量清理：手柄全拔掉后清掉残留状态，避免字典无限增长
            if (_navHolds.Count > 0 && only == null && Gamepad.all.Count == 0) _navHolds.Clear();
            return best;
        }

        // 一柄手柄的「摇杆 vs 十字键」取绝对值更大者
        // 【Q16 2026-12-03】必须做「主轴化」：把斜向/漂移的模拟向量压成正交的十字方向。
        //   起因（主人实测）：手柄摇杆只要有一点漂移，ReadValue() 就会返回类似 (-0.53, 0.53) 的斜向量。
        //   旧实现在这里直接把斜向量原样返回，下游各面板普遍写成
        //     if (nav.y > 0.5f) vertical = -1;
        //     if (nav.x < -0.5f) horizontal = -1;   // 两个都被赋值！
        //   而左右键分支排在前面并 return → 表现为「按上下却顺手改了选项」。
        //   另一个后果：UINavigator.Poll 里是 if/else if 先判 y 再判 x，
        //   斜向量每帧只被消费一个轴，下一帧才轮到另一个轴 →
        //   体感就是「十字键按一下跳两格 / 隔一个跳一个」。
        //   现在：只保留绝对值更大的那个轴，另一个轴清零 → 方向严格正交，
        //   一次输入只产生一个动作，与键盘的「一次按键一个方向」完全一致。
        private static Vector2 MaxAxis(Gamepad gp)
        {
            Vector2 stick = gp.leftStick.ReadValue();
            Vector2 dpad = gp.dpad.ReadValue();
            Vector2 v = dpad.sqrMagnitude > stick.sqrMagnitude ? dpad : stick;

            // 死区：阈值以下视为无输入（摇杆常见的 0.1~0.3 静态漂移）
            if (Mathf.Abs(v.x) < NavDeadZone && Mathf.Abs(v.y) < NavDeadZone)
                return Vector2.zero;

            // 主轴化：只留主轴，副轴清零
            return Mathf.Abs(v.x) >= Mathf.Abs(v.y)
                ? new Vector2(Mathf.Sign(v.x), 0f)
                : new Vector2(0f, Mathf.Sign(v.y));
        }

        // 方向死区：低于此值视为没有输入。
        // 【为什么是 0.5】与各面板既有的 `> 0.5f` 判据一致；十字键本身是 ±1，摇杆推到边缘也接近 1。
        private const float NavDeadZone = 0.5f;

        #endregion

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
