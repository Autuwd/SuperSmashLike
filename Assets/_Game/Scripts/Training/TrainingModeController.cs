using SuperSmashLike.Core;
using SuperSmashLike.Managers;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SuperSmashLike.Training
{
    public class TrainingModeController : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("P1 斗士（训练时操作方）")]
        public FighterController player1;
        [Tooltip("P2 斗士（通常设为 CPU）")]
        public FighterController player2;

        [Header("Slow Motion")]
        [Tooltip("按住 LeftShift 时的基础时间缩放")]
        [Range(0.05f, 1f)] public float slowMoScale = 0.5f;

        [Header("HUD")]
        [Tooltip("训练用 HUD 根节点（可选，用于 H 键开关）")]
        public GameObject trainingHudRoot;

        [Header("Menu")]
        [Tooltip("训练菜单面板（Esc 开关）")]
        public GameObject menuPanel;

        private bool _slowMoActive;
        private bool _cpuEnabled = true;
        private bool _hudVisible = true;
        private bool _inputSoloApplied;
        private bool _menuOpen;
        private FrameMeter[] _frameMeters;   // 场景中的帧数表（仅训练显示）
        // 【Q17 复修 2026-12-05】默认改为**关闭**。
        //   这两块帧数据面板宽度 1000、横跨半个屏幕，开机就显示会压住输入条与底部按钮行
        //   （主人截图里的重叠就有它一份）。它是诊断面板，应该由玩家在训练菜单里
        //   显式打开，而不是默认铺在屏幕上。
        [System.NonSerialized] public bool FrameDataOn = false;   // 帧数表/帧数据 统一开关

        // ---- 菜单 / 外部读取的状态 ----
        public bool MenuOpen => _menuOpen;
        public bool CpuEnabled => _cpuEnabled;
        public bool HudVisible => _hudVisible;
        public bool SlowMoActive => _slowMoActive;
        public bool Invincible
        {
            get => player1 != null && player1.debugInvincible;
            set { if (player1 != null) player1.debugInvincible = value; }
        }

        private void Awake()
        {
            // 默认隐藏：只有进入训练模式才显示（否则训练 HUD 会在任意状态常驻）
            if (trainingHudRoot != null)
                trainingHudRoot.SetActive(false);
            if (menuPanel != null)
                menuPanel.SetActive(false);
            _menuOpen = false;
        }

        private void Update()
        {
            if (GameManager.Instance == null) return;

            bool inTraining = GameManager.Instance.CurrentGameState == GameState.Training;
            if (trainingHudRoot != null)
                trainingHudRoot.SetActive(inTraining && _hudVisible);

            // 帧数表：仅训练模式显示，且受"帧数据"统一开关控制
            if (_frameMeters == null) _frameMeters = FindObjectsOfType<FrameMeter>(true);
            bool showFrame = inTraining && FrameDataOn;
            for (int i = 0; i < _frameMeters.Length; i++)
            {
                var fm = _frameMeters[i];
                if (fm == null) continue;
                if (fm.gameObject.activeSelf != showFrame) fm.gameObject.SetActive(showFrame);
            }

            // 训练时让玩家接管全部设备（手柄/方向键/小键盘/键盘都操作 P1）；P2 是 CPU 不抢输入
            if (inTraining != _inputSoloApplied)
            {
                _inputSoloApplied = inTraining;
                ApplySoloInput(inTraining);
            }
            if (!inTraining)
            {
                if (_menuOpen) SetMenu(false);   // 离开训练 → 收起菜单
                return;
            }

            var kb = Keyboard.current;

            // ============================================================
            // 【Q24 修复 2026-12-05】训练模式手柄无法打开菜单
            // ------------------------------------------------------------
            // 现象：训练里按手柄 Start / 菜单键没反应，键盘 Esc 却可以。
            // 根因：这里只有 `kb.escapeKey.wasPressedThisFrame` 一条键盘通道，
            //       **完全没有手柄分支**；而 InputManager 的 Pause 动作在训练里
            //       被 GameManager 判成"战斗暂停"（训练态不走 Battle），一按就被吞。
            // 修法：Esc 与手柄 Start / B 走同一个入口（MenuInput 的取消/暂停语义），
            //       并且在 kb 为空（纯手柄环境）时也能进。
            // ============================================================
            bool escPressed = kb != null && kb.escapeKey.wasPressedThisFrame;
            bool padMenuPressed =
                SuperSmashLike.UI.MenuInput.GamepadStartPressed() ||   // Start / 菜单键
                SuperSmashLike.UI.MenuInput.GamepadButtonEastPressed(); // B（与其它面板一致）

            // Esc / 手柄菜单键：开关训练菜单（不再直接返回标题）
            if (escPressed || padMenuPressed)
            {
                ToggleMenu();
                return;
            }

            if (kb == null) return;   // 纯手柄环境：热键（R/T/I/H/F）仍需键盘，故到此为止

            // 菜单打开时：热键交给菜单处理，避免误触发
            if (_menuOpen) return;

            // R：重置双方位置+伤害
            if (kb.rKey.wasPressedThisFrame)
                ResetBoth();

            // T：CPU 开关（P2）
            if (kb.tKey.wasPressedThisFrame)
                SetCpuEnabled(!_cpuEnabled);

            // I：调试无敌（P1）
            if (kb.iKey.wasPressedThisFrame)
                Invincible = !Invincible;

            // 慢动作：只由菜单开关控制（不再用 Shift 热键，避免与开关状态冲突）
            // 帧数表开关（菜单"帧数据"行会改它）
            // H：HUD 开关
            if (kb.hKey.wasPressedThisFrame)
                SetHudVisible(!_hudVisible);

            // F：【M18-B1】直接打开摆位子页（省掉"Esc → 第 7 行 → 确认"三步）
            if (kb.fKey.wasPressedThisFrame)
                OpenPlacePage();
        }

        /// <summary>【M18-B1】打开训练菜单并直接跳到"摆位 / 状态"页。</summary>
        public void OpenPlacePage()
        {
            SetMenu(true);
            if (menuPanel == null) return;
            var panel = menuPanel.GetComponent<TrainingMenuPanel>();
            if (panel != null) panel.SelectTab(2);
        }

        // 【做什么】训练模式让 P1 同时接受 键盘P1 + 键盘P2(方向键/小键盘) + 手柄
        private void ApplySoloInput(bool solo)
        {
            if (player1 == null) return;
            var im = player1.GetComponent<SuperSmashLike.InputSystem.InputManager>();
            if (im != null) im.SetOwnAllSchemes(solo);
        }

        // ---- 菜单 / 外部调用 API ----

        public void SetCpuEnabled(bool enabled)
        {
            _cpuEnabled = enabled;
            ToggleCpu(enabled);
            RefreshMenu();
        }

        // ============================================================
        // 【U29-A2 2026-12-05】对手行为模式（对齐大乱斗训练模式）
        // ------------------------------------------------------------
        // 【与"CPU 木桩开关"的关系】
        //   旧开关只有"CPU 开/关"两态：关 = 完全冻结（不决策），开 = 按难度自由打。
        //   但练习真正需要的是**中间态**：会动、会防、但不会主动打你（或只打不防）。
        //   所以新增本组 API，直接写到 CPUPlayer.behaviorMode。
        // 【为什么写进所有 CPUPlayer】训练模式固定 1v1，但用 FindObjectsOfType 更稳
        //   （P2 生成时机晚于菜单构建，缓存会漏）。
        // ============================================================
        public BehaviorMode CpuBehavior
        {
            get { return _cpuBehavior; }
        }

        private BehaviorMode _cpuBehavior
            = BehaviorMode.Normal;

        public void SetCpuBehavior(BehaviorMode mode)
        {
            _cpuBehavior = mode;
            ApplyCpuBehaviorToFighters();
            RefreshMenu();
        }

        // 【做什么】把当前行为模式写到场上所有 CPUPlayer
        public void ApplyCpuBehaviorToFighters()
        {
            var cpus = UnityEngine.Object.FindObjectsOfType<CPUPlayer>(true);
            for (int i = 0; i < cpus.Length; i++)
            {
                if (cpus[i] == null) continue;
                cpus[i].behaviorMode = _cpuBehavior;
            }
        }

        // 【做什么】行为模式的中文名（菜单显示用）
        public static string CpuBehaviorName(BehaviorMode m)
        {
            switch (m)
            {
                case BehaviorMode.Stand: return "站立不动";
                case BehaviorMode.Guard: return "只防御";
                case BehaviorMode.Attack: return "只攻击";
                case BehaviorMode.Evade: return "只回避";
                case BehaviorMode.Jump: return "只跳跃";
                default: return "正常对战";
            }
        }

        public void SetHudVisible(bool visible)
        {
            _hudVisible = visible;
            if (trainingHudRoot != null)
                trainingHudRoot.SetActive(visible);
            RefreshMenu();
        }

        public void SetSlowMo(bool active)
        {
            if (active == _slowMoActive) return;
            _slowMoActive = active;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.BaseTimeScale = active ? slowMoScale : 1f;
                GameManager.Instance.ApplyTimeScale();
            }
            RefreshMenu();
        }

        public void ResetBothPublic()
        {
            ResetBoth();
            RefreshMenu();
        }

        // ============================================================
        // 【M18-B1】训练摆位 / 状态 API（缺口 3）
        // ------------------------------------------------------------
        // 【背景】以前训练只能"重置到出生点"（ResetBothPublic → ResetToSpawn），
        //   练特定场景（比如"上平台被打到 120% 能不能活"）没法复现，
        //   每次都要手动跳过去再挨打。
        // 【原则】落点一律从真实几何推导，不写死坐标：
        //   中/左/右 取 MatchManager.spawnPoints；
        //   上平台取 MainPlatform/TopPlatform 等平台的 Renderer.bounds 顶面。
        //   这样换图/改平台后摆位仍然正确，不会掉到空中。
        // ============================================================

        /// <summary>摆位预设种类（B1 的 4 个落点 + 出生点）。</summary>
        public enum PlaceKind { Spawn = 0, Left = 1, Center = 2, Right = 3, Top = 4 }

        /// <summary>预设数量（菜单生成按钮时用）。</summary>
        public const int PlaceKindCount = 5;

        private static readonly string[] PlaceKindNames = { "出生点", "左侧", "中央", "右侧", "上平台" };

        public static string PlaceKindName(int idx)
        {
            if (idx < 0 || idx >= PlaceKindNames.Length) return "未知";
            return PlaceKindNames[idx];
        }

        public FighterController GetPlayer(int pid)
            => pid == 0 ? player1 : (pid == 1 ? player2 : null);

        /// <summary>
        /// 把某个玩家摆到指定预设落点。
        /// 【实现】落点全部现算（读舞台真实对象），不缓存 —— 换图后旧坐标就失效了。
        /// </summary>
        public bool PlacePlayer(int pid, PlaceKind kind, bool? faceRight = null, float damage = -1f)
        {
            var f = GetPlayer(pid);
            if (f == null) return false;

            Vector3 pos = ResolvePlacePosition(kind, pid, f);
            f.ResetToSpawn(pos, zeroDamage: false);

            // 【顺序】ResetToSpawn 会按 isFacingRight 重建视觉镜像，
            //   所以朝向必须在它之后设，否则会被旧朝向覆盖。
            if (faceRight.HasValue) f.SetFacing(faceRight.Value);
            if (damage >= 0f) SetPlayerDamage(pid, damage);

            RefreshMenu();
            return true;
        }

        /// <summary>按预设种类算世界坐标。算不出来时回退到出生点，绝不让角色掉到虚空。</summary>
        private Vector3 ResolvePlacePosition(PlaceKind kind, int pid, FighterController f)
        {
            var mm = FindObjectOfType<MatchManager>();
            Vector3 spawn = mm != null ? mm.GetSpawnPositionFor(f) : new Vector3(pid == 0 ? -1.5f : 1.5f, 0f, 0f);

            switch (kind)
            {
                case PlaceKind.Spawn:
                    return spawn;

                case PlaceKind.Left:
                case PlaceKind.Right:
                {
                    // 舞台对称：以出生点 z 为基准，左右各偏一个"半个主平台宽"
                    Vector3 c = PlatformTopCenter("MainPlatform", spawn);
                    float halfW = PlatformHalfWidth("MainPlatform", 6f) * 0.55f;
                    return new Vector3(kind == PlaceKind.Left ? c.x - halfW : c.x + halfW, c.y, c.z);
                }

                case PlaceKind.Center:
                {
                    Vector3 c = PlatformTopCenter("MainPlatform", spawn);
                    return c;
                }

                case PlaceKind.Top:
                {
                    // 优先 TopPlatform；没有就挑场景里最高的一块平台
                    Vector3 c = PlatformTopCenter("TopPlatform", Vector3.zero);
                    if (c == Vector3.zero) c = HighestPlatformTop(spawn);
                    return c;
                }
            }
            return spawn;
        }

        /// <summary>取某平台"顶面中心"（= 站上去的位置）。找不到返回 fallback。</summary>
        private Vector3 PlatformTopCenter(string platformName, Vector3 fallback)
        {
            foreach (var t in FindObjectsOfType<Transform>(true))
            {
                if (t == null || t.name != platformName) continue;
                var r = t.GetComponentInChildren<Renderer>();
                if (r == null) continue;
                var b = r.bounds;
                return new Vector3(b.center.x, b.max.y, b.center.z);
            }
            return fallback;
        }

        private float PlatformHalfWidth(string platformName, float fallback)
        {
            foreach (var t in FindObjectsOfType<Transform>(true))
            {
                if (t == null || t.name != platformName) continue;
                var r = t.GetComponentInChildren<Renderer>();
                if (r == null) continue;
                return r.bounds.extents.x;
            }
            return fallback;
        }

        /// <summary>场景里最高平台的顶面（用名字前缀 Platform 兜底，避免硬编码图名）。</summary>
        private Vector3 HighestPlatformTop(Vector3 fallback)
        {
            float bestY = float.MinValue;
            Vector3 best = fallback;
            foreach (var r in FindObjectsOfType<Renderer>(true))
            {
                if (r == null || !r.enabled) continue;
                if (!r.gameObject.name.Contains("Platform")) continue;
                if (r.bounds.max.y > bestY)
                {
                    bestY = r.bounds.max.y;
                    best = new Vector3(r.bounds.center.x, r.bounds.max.y, r.bounds.center.z);
                }
            }
            return best;
        }

        /// <summary>
        /// 直接设伤害百分比。
        /// 【实现取舍】CurrentDamage 是 private set 的只读属性，没有公开 setter；
        ///   这里走反射写入，避免为了训练功能去改战斗核心的封装
        ///   （CurrentDamage 在 ApplyDamage 里有连段/击飞相关的不变式，开个公共 setter 会留下误用风险）。
        /// 【副作用】写完后必须让 HUD 重读：TrainingHud.Update 每帧读 CurrentDamage，无需额外通知。
        /// </summary>
        public bool SetPlayerDamage(int pid, float percent)
        {
            var f = GetPlayer(pid);
            if (f == null) return false;

            float v = Mathf.Clamp(percent, 0f, 999f);
            var prop = typeof(FighterController).GetProperty(
                "CurrentDamage",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            if (prop != null && prop.CanWrite)
            {
                prop.SetValue(f, v);
            }
            else
            {
                // 回退：读字段（自动属性背后的 <CurrentDamage>k__BackingField）
                var fld = typeof(FighterController).GetField(
                    "<CurrentDamage>k__BackingField",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (fld == null)
                {
                    Debug.LogWarning("[Training] 无法写 CurrentDamage，摆位伤害未生效");
                    return false;
                }
                fld.SetValue(f, v);
            }

            // 让 Animator 的受击参数也跟着走（否则模型还是满血姿态）
            var anim = f.GetComponent<Animator>();
            if (anim != null && anim.runtimeAnimatorController != null)
                anim.SetFloat("Damage", v);

            RefreshMenu();
            return true;
        }

        public bool SetPlayerFacing(int pid, bool faceRight)
        {
            var f = GetPlayer(pid);
            if (f == null) return false;
            f.SetFacing(faceRight);
            RefreshMenu();
            return true;
        }

        /// <summary>X / Y 微调（每步 0.5，B1 验收要求）。</summary>
        public bool NudgePlayer(int pid, float dx, float dy)
        {
            var f = GetPlayer(pid);
            if (f == null) return false;
            Vector3 p = f.transform.position + new Vector3(dx, dy, 0f);
            // 【注意】不能直接用 ResetToSpawn：那会把速度和攻击状态全部清掉，
            //   微调时玩家往往想保留当前状态。这里只挪位置。
            f.transform.position = p;
            if (f.rb != null) f.rb.velocity = Vector2.zero;
            RefreshMenu();
            return true;
        }

        // 【做什么】退出训练：恢复时标 + 停训练协程 + 回标题
        public void ExitTraining()
        {
            if (GameManager.Instance == null) return;
            SetMenu(false);
            // 恢复 CPU（避免训练时把 P2 冻成木桩后影响到后续正常对战）
            _cpuEnabled = true;
            ToggleCpu(true);
            GameManager.Instance.BaseTimeScale = 1f;
            Time.timeScale = 1f;
            GameManager.Instance.ApplyTimeScale();
            if (MatchManager.Instance != null)
                MatchManager.Instance.StopTrainingMatch();
            GameManager.Instance.SwitchState(GameState.Title);
        }

        // 【做什么】开关训练菜单；打开时冻结（timeScale=0），关闭时恢复 BaseTimeScale
        public void ToggleMenu() => SetMenu(!_menuOpen);

        public void SetMenu(bool open)
        {
            _menuOpen = open;
            SuperSmashLike.UI.KeyHintBar.ForceShow = open;   // 菜单打开时显示底部按键提示
            if (menuPanel != null) menuPanel.SetActive(open);

            // 菜单打开时禁用 P1 输入，防止菜单按键被战斗输入一起消费
            var im = player1 != null ? player1.GetComponent<SuperSmashLike.InputSystem.InputManager>() : null;
            if (im != null) im.enabled = !open;

            // 打开菜单 = 置外部冻结标记 + 走统一时标入口（时标单一所有权）：
            // 慢动作 / Hitstop 结束等非 Paused 就写 BaseTimeScale 的路径都不得覆盖菜单的 0
            if (GameManager.Instance != null)
            {
                GameManager.Instance.externalFreeze = open;
                GameManager.Instance.ApplyTimeScale();
            }

            RefreshMenu();
        }

        private void RefreshMenu()
        {
            if (menuPanel == null) return;
            var panel = menuPanel.GetComponent<TrainingMenuPanel>();
            if (panel != null) panel.Refresh();
        }

        private void ResetBoth()
        {
            if (GameManager.Instance == null) return;
            var mm = FindObjectOfType<MatchManager>();
            if (mm != null)
            {
                if (player1 != null)
                    player1.ResetToSpawn(mm.GetSpawnPositionFor(player1), zeroDamage: true);
                if (player2 != null)
                    player2.ResetToSpawn(mm.GetSpawnPositionFor(player2), zeroDamage: true);
                return;
            }

            if (player1 != null) player1.ResetToSpawn(new Vector3(-1.5f, 0f, 0f), true);
            if (player2 != null) player2.ResetToSpawn(new Vector3(1.5f, 0f, 0f), true);
        }

        private void ToggleCpu(bool enabled)
        {
            if (player2 == null) return;
            var cpu = player2.GetComponent<CPUPlayer>();
            if (cpu != null)
            {
                // 【关键】组件保持启用：冻结交给 SetAiFrozen（冻结分支每帧写零 MoveInput）。
                // 直接禁用组件会让清输入逻辑停跑，残留方向持续驱动斗士移动（木桩不静止）
                cpu.enabled = true;
                cpu.SetAiFrozen(!enabled);
                cpu.SetAttackEnabled(enabled);
                if (!enabled)
                    cpu.ForceIdle();
            }
            else
            {
                player2.enabled = enabled;
            }
        }

        private void OnEnable()
        {
            if (GameManager.Instance != null)
            {
                GameManager.Instance.externalFreeze = false;   // 防御：残留外部冻结标记随组件重新启用清除
                if (GameManager.Instance.CurrentGameState == GameState.Training)
                {
                    GameManager.Instance.BaseTimeScale = 1f;
                    GameManager.Instance.ApplyTimeScale();
                }
            }
            _slowMoActive = false;
            _menuOpen = false;
            if (menuPanel != null) menuPanel.SetActive(false);
        }
    }
}