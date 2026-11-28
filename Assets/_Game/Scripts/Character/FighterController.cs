using SuperSmashLike.Combat;
using SuperSmashLike.InputSystem;
using SuperSmashLike.Managers;
using SuperSmashLike.Stage;
using System.Collections.Generic;
using UnityEngine;

// ============================================================
// FighterController — 斗士角色主控制器（整个项目的核心类）
// 职责（8 大块，全部在本类内）：
//   1. 计时器   蓄力 / 攻击兜底 / 连段 / 无敌 / 护盾 / 眩晕 / 抓取超时
//   2. 重力     重力加速度 / 快速下落 / 落地处理 / 受身窗口
//   3. 移动     水平速度（走/跑/空）与状态切换
//   4. 动画     参数同步 / 播放速率 / Action Layer 权重
//   5. 攻击     起手 / 连段推进 / 蓄力 / 特殊攻击 / 取消窗口守卫
//   6. 防御     举盾 / 盾反 / 破盾
//   7. 抓投     抓取 / 挣扎 / 四向投掷
//   8. 受击重生 伤害 / 击飞 / 硬直 / 受身 / 死亡 / 重生
// 架构位置：Character 层核心
// 依赖：GameManager（规则与玩家列表）、DamageSystem（击飞公式）、Projectile（投射物）、
//       FighterData（角色数据）、CameraManager（盾反/受身闪白）
// 关系图：
//   InputManager      → 读输入 → 调用 TryJump / TryAttack / TrySpecial / TryGrab / SetShielding / StartCharge / ReleaseCharge
//   Hitbox            → 命中检测 → 调用 ApplyDamage
//   FighterStateMachine → 管理状态转换 → 本类驱动它
//   MatchManager      → 订阅 OnDamaged / OnKilled
//
// 【重点】本类是全项目唯一的"上帝类"，没有任何 Handler/Manager 拆分。
//   阅读顺序建议：Awake/Start → Update → FixedUpdate → Update* 系列 →
//   Try* 系列 → Apply* 系列 → Perform*/Release* 系列。
// ============================================================
namespace SuperSmashLike.Core
{
    public class FighterController : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Header("Configuration")]
        public bool isFacingRight = true;    // 面朝向（true=朝右），由 SetFacing 镜像 Visual 实现
        public FighterData fighterData;      // 角色数据资产（ScriptableObject）
        public int playerID;                 // 玩家ID（0=P1, 1=P2, …），UI 用它当数组下标

        [Header("References")]
        public Animator animator;            // Animator 引用 → 驱动动画
        public Rigidbody2D rb;               // 刚体 → 物理运动
        public Collider2D mainCollider;      // 主碰撞体（抓取时 IgnoreCollision 用它）
        public Hurtbox hurtbox;              // 受击判定框（子物体）
        public Transform visual;             // 模型父级（Visual），用于镜像翻转
        public GameObject projectilePrefab;  // 特殊攻击投射物预制体（Inspector 拖入）

        [Header("Ground Detection")]
        public Transform groundCheck;            // 脚底检测点（空子物体）
        public float groundCheckRadius = 0.2f;   // 检测半径
        public LayerMask groundLayer;            // 哪些层算"地面"
        private const int GroundLayerIndex = 6;   // Ground 层索引（Inspector 里 Ground=6）
        private static readonly int GroundMaskAll = (1 << 6) | (1 << 0);   // Ground + Default（踩对手也算地面）

        [Header("Jump")]
        public int remainingJumps;   // 剩余跳跃次数（大乱斗通常可跳 2 次）
        public bool isJumping;       // 是否正在跳跃
        public bool jumpHeld;        // 跳跃键是否按住
        private bool specialUpUsed;   // 上B空中只能一次，落地后才恢复
        private bool specialUpInStartup;    // SU 起手缓冲期内禁止落地刷新
        private bool isDroppingThrough;   // 落穿中：强制非地面，让重力/状态机正常走 Fall

        [Header("Attack")]
        public AttackData attackData;       // 当前攻击数据（起手/连段推进/缓冲消费共用）
        public bool isAttacking;            // 是否正在攻击动画中
        public float attackTimer;           // 【死字段】当前 4 处只写不读；帧面板用 FrameMeter 自建计时
                                            //   保留原因：FrameMeter 未来若要读真值可直接接管，不必改写入点
        public float attackFallbackTimer;   // 攻击兜底计时（独立于 attackTimer，防事件链路断卡死）
        public float specialUpDistance = 12f;  // 上B瞬移高度
        public float farSpecialRange = 2.5f;  // 长按对应远距离位置

        [Header("Charge")]
        public bool isCharging;              // 是否蓄力中
        public float chargeTimer;            // 蓄力进度（秒）
        public float maxChargeTime = 0.8f;   // 满蓄时间
        public float chargeDamageMultiplier = 1.25f;     // 满蓄伤害倍率
        public float chargeKnockbackMultiplier = 1.15f;  // 满蓄击退倍率
        public AttackData chargeBaseData;    // 蓄力基值（smashSide/Up/Down）

        [Header("Combo")]
        public InputBuffer inputBuffer = new InputBuffer();   // 帧号输入缓冲（5 帧窗口）
        public int comboStep;            // 当前连招段（0=Jab1, 1=Jab2, 2=Jab3）
        public float comboWindowStart = 0.3f;   // 连招窗口起点（normalizedTime）
        public float comboWindowEnd = 1.0f;     // 连招窗口终点

        [Header("Special Cancel")]
        public float specialCancelStart = 0.2f;   // 触发判定后开窗
        public float specialCancelEnd = 0.6f;     // 关窗（必须 < 1.0f）

        [Header("Knockback")]
        public Vector2 knockbackVelocity;  // 击飞速度向量（由 DamageSystem 计算）
        public bool isInKnockback;         // 是否处于击飞飞行中

        [Header("Hit")]
        public float hitReactKnockSpeedThreshold = 3f;  // 低于 = 轻击 → Hit（初值待实测）
        public int lastAttackerPlayerId = -1;           // 最后攻击者 playerID（-1 = 环境/无攻击者）

        // ===== M10-D1 受击表现 =====
        [Header("M10-D1 受击表现")]
        [Tooltip("命中闪白持续时间（秒，走 unscaledTime，Hitstop 期间也能正常计时）")]
        public float hitFlashDuration = 0.07f;
        [Tooltip("击飞速度达到该值才开拖尾，避免轻推也拖一条线")]
        public float knockbackTrailMinSpeed = 6f;
        private TrailRenderer _knockbackTrail;             // 击飞拖尾（运行时挂在角色根节点）
        private Material[][] _flashSavedMaterials;         // 闪白前的原始材质
        private Coroutine _flashRoutine;
        private bool _flashActive;
        private float _flashEndTime;

        [Header("Feel")]
        public float gravityScale = 2.2f;         // 角色专属重力倍率（默认×1=标准重力）
        private float _probeTimer;
        private float _fallDiagTimer;
        private int _fallStuckFrames;
        private int _lastDiagState = -1;
        public float fastFallMultiplier = 1.6f;   // 快速下落速度倍率
        public float jumpBufferTime = 0.1f;       // 跳跃缓冲时间（秒）
        public float coyoteTime = 0.1f;           // 土狼时间（秒）：离地后仍可起跳的宽限
        public float doubleTapWindow = 0.25f;     // 双击判定窗口（秒），双击方向键 = 跑步

        [Header("Shield")]
        public float currentShieldHP;  // 护盾当前耐久
        public bool isShielding;       // 是否在举盾
        public GameObject shieldVisual;   // 护盾贴图（Prefab 里的 ShieldVisual），只在举盾时显示

        // 【M6-D2】护盾耐久上限 = 全局 shieldMaxHP × 角色盾耐倍率（圣骑士 1.35，其余 1.0）。
        //   只做"读"的封装：不做缓存，避免 fighterData / GameSettings 变化后上限失真。
        // 【注意】ShieldVisual 用它当"满盾"基准，改公式时两处要一起改。
        public float MaxShieldHP => ResolveMaxShieldHP();

        private float ResolveMaxShieldHP()
        {
            float baseHp = (GameManager.Instance != null && GameManager.Instance.gameSettings != null)
                ? GameManager.Instance.gameSettings.shieldMaxHP
                : 50f;                                                 // 与既有兜底值一致
            float mult = (fighterData != null && fighterData.shieldMaxHPMultiplier > 0f)
                ? fighterData.shieldMaxHPMultiplier
                : 1f;
            return baseHp * mult;
        }

        [Header("Parry")]
        public int parryWindowFrames = 10;           // 盾反窗口：举盾后 10 帧内被命中算盾反
        public float parryStunDuration = 1.2f;       // 攻击者被盾反后的眩晕时长(≥1s)
        public float shieldBreakStunDuration = 3f; // 破盾眩晕时长

        [Header("Tech")]
        public float techBounceSpeed = 6f;    // 受身成功小反弹速度
        public float techInvincibleTime = 0.5f;  // 受身无敌时长（秒）

        [Header("Training/Debug")]
        [Tooltip("调试无敌（训练用，独立于重生无敌计时，不随 Respawn 结束自动关闭）")]
        public bool debugInvincible;

        [Header("投掷调参")]
        [Tooltip("投掷击飞缩放。投掷是高伤害 / 低击飞的交换：伤害给足，但不该把人打飞 —— 否则一次投掷等于一次击飞。1=退回与攻击同值")]
        public float throwKnockbackScale = 0.35f;

        [Tooltip("前后投/上投的脱离距离（把对手挪出身体范围）")]
        public float throwClearDist = 0.75f;

        [Tooltip("下投的挑起高度。必须先把人挑离地面，砸才有过程可看")]
        public float throwSlamLift = 0.6f;

        [Tooltip("左右投的向上分量。0=退回纯水平推人。0.8≈38° 上斜（水平分量仅 78%）；0.35≈19°（水平分量 94%），侧投走得更平更远")]
        public float throwLaunchRise = 0.35f;

        [Tooltip("下投专用硬直，保证挑起→砸下→反弹三段演完")]
        public float throwSlamHitstun = 0.7f;

        [Tooltip("下投砸地后的反弹速度")]
        public float groundSlamBounceSpeed = 12f;

        [Tooltip("下投下砸速度（独立算，不走 CalculateKnockbackVelocity）")]
        public float throwSlamDownSpeed = 14f;

        [Tooltip("击飞开始后多少秒内不触发反弹（见 FixedUpdate 里的说明）")]
        public float slamBounceArmDelay = 0.08f;

        [Header("Grab")]
        public Vector2 grabBoxSize = new Vector2(1.8f, 1.2f);   // 尺寸：x=前伸长，y=高
        public Vector2 grabBoxOffset = new Vector2(0.9f, 0.6f); // 位置：方框中心相对角色的偏移（x=前后，y=高低）
        public float grabHoldDistance = 1.0f;  // 被抓方锁在面前的间距
        public int escapeMashThreshold = 8;    // 连按攻击 8 次挣脱

        [Header("Respawn")]
        public bool isInvincible;   // 重生后是否无敌
        public float respawnTimer;  // 无敌剩余时间
        public float respawnLockTime = 1.6f;          // 重生"可见但不能动"的预告时长（秒）
        private float respawnLockTimer;               // 运行时倒计时
        private Renderer[] _visualRenderers;          // 闪烁用的渲染器缓存

        // 对外只读：是否处于重生锁定（InputManager 用它挡输入）
        public bool IsRespawnLocked => respawnLockTimer > 0f;

        [Header("Stock")]
        public int remainingStocks = 3;   // 剩余命数

        // ---- M9-D1 本场统计（ResetForMatch 清零，MatchManager 结算时读取）----
        [Header("Match Statistics")]
        public int matchKills;
        public int matchDeaths;
        public float matchDamageDealt;
        public float matchDamageTaken;
        public int matchMaxCombo;
        public int matchParryCount;
        public int matchTechCount;
        private int matchCurrentCombo;
        private float matchCurrentComboDamage;   // 【M11-D8】本连段累计伤害（挑战「百伤连段」判定用）
        private float matchLastHitTime = -999f;

        #endregion

        #region 2. 运行时状态

        // ---- 公开只读状态 ----
        public bool IsGrounded { get; private set; }               // 是否在地面（每帧更新）
        private bool _wasGrounded = true;                          // 上一帧是否贴地（【M8-D2】落地音边沿检测；初值 true = 出生帧不误播）
        public FighterStateMachine StateMachine { get; private set; } = new();
        public float CurrentDamage { get; private set; }           // 当前伤害百分比（0~999%）

        // 【做什么】安全取全局伤害倍率
        // 【为什么需要】伤害路径（ApplyDamage / PerformThrow）直接点
        //   GameManager.Instance.gameSettings.damageRatio，而测试场（DevTestArena）的
        //   GameManager 是运行时反射挂上的、没拖 gameSettings 资产 → 一出手就 NRE，
        //   表现为"测试场里打人没伤害、投技直接崩"。
        // 【默认值】取 1.0f 而不是 0 —— 缺配置时按标准伤害走，别把玩法打空。
        private static float DamageRatio =>
            (GameManager.Instance != null && GameManager.Instance.gameSettings != null)
                ? GameManager.Instance.gameSettings.damageRatio
                : 1f;

        // 【做什么】其余全局规则的安全取用（同一原因：测试场 GameManager 没有 gameSettings 资产）
        private static int StockCount =>
            (GameManager.Instance != null && GameManager.Instance.gameSettings != null)
                ? GameManager.Instance.gameSettings.stockCount
                : 3;
        private static float ShieldRegenPerSecond =>
            (GameManager.Instance != null && GameManager.Instance.gameSettings != null)
                ? GameManager.Instance.gameSettings.shieldRegenPerSecond
                : 0f;
        private static float RespawnTime =>
            (GameManager.Instance != null && GameManager.Instance.gameSettings != null)
                ? GameManager.Instance.gameSettings.respawnTime
                : 2f;
        public float CurrentKnockbackSpeed { get; set; }           // 当前击飞速度
        public Vector2 velocity;                                   // 速度向量（x=水平, y=垂直）
        public Vector2 MoveInput { get; set; }                     // 输入方向（由 InputManager 每帧写入）
        public bool TechInputHeld { get; set; }                    // 受身输入（复用护盾键，由 InputManager 写入）

        // 抓取双向引用（必须成对设置、对称清理）
        public FighterController grabTarget;   // 我抓着谁（null = 没抓）
        public FighterController grabber;      // 谁抓着我（null = 没被抓）

        private bool hasSlamBounced;             // 本次击飞是否已砸地反弹（防无限弹）
        private float knockbackElapsedTime;      // 本次击飞已持续时间
        private float knockbackStartupGrace;     // 击飞启动宽限期剩余时间（见 FixedUpdate 注释）
        [SerializeField] private float knockbackStartupGraceSeconds = 0.12f;  // 击飞启动宽限期时长（秒）

        // 连段守卫：本次攻击的判定框是否已打开过（防连段提前取消吞掉判定）
        public bool hitboxActivatedThisAttack;
        public float heavyStunDuration = 1.1f;   // 重击硬直，对齐 Stun.anim

        // ===== M14·特效即判定 =====
        // 【设计】招式配了 pixelFxId 时，出手会在判定位置播一个像素特效；
        //   特效实际占据的世界范围直接当成判定框大小 —— 看到多大就打多远。
        private GameObject attackFxInstance;              // 本次攻击的特效实例（下一招前销毁）
        private Vector2 attackFxWorldSize = Vector2.zero; // 该特效实际世界尺寸 = 判定框尺寸
        public Vector2 AttackFxWorldSize => attackFxWorldSize;
        public bool HasAttackFx => attackFxInstance != null;

        // 投掷方向枚举
        public enum ThrowDir { Forward, Back, Up, Down }

        // ---- 私有运行时状态 ----
        private FighterState lastAnimState = (FighterState)(-1);  // 上次同步给 Animator 的状态
        private float jumpBufferTimer;      // 跳跃缓冲剩余时间
        private float coyoteTimer;          // 土狼时间剩余
        private bool isRunning;             // 是否处于跑步状态（双击方向键触发）
        private float lastTapTime = -1f;    // 上次按下方向的时间
        private int lastTapDirection;       // 上次按下的方向（-1/1）
        private int lastTapDir;             // 当前是否在按住方向（0=松开）
        private int shieldStartFrame = -999;// 举盾启动帧号（盾反窗口起点，用帧号不用秒）
        private float stunTimer;            // Stun 剩余时间
        private float hitstunTimer;         // Hit 硬直剩余时间
        private int escapeMashCount;        // 挣扎连按计数
        private float grabTimer;            // 抓取超时计时器（兜底，防异常断链）
        private bool grabWhiff;             // 本次 Grab 是抓空（没抓到人）
        private bool hasLeftGroundInKnockback;  // 击飞中是否离开过地面（受身窗口判据）
        private bool slamBounceArmed;      // 下投砸地反弹是否已武装（防一次击飞多次弹）
        private bool isSlamSlamming;        // 当前处于"下投砸下"阶段
        private int knockbackToken;             // 击飞令牌：连续被击飞时旧协程作废
        private bool stunTechable;              // 摔地硬直是否可被护盾提前起身
        private bool _isKilling;                // Kill 防重入

        private readonly List<Platform> droppedPlatforms = new();  //正穿过的平台

        #endregion

        #region 3. 事件

        public System.Action<FighterState, FighterState> OnStateChanged;   // 状态变化（转发自状态机）
        public System.Action<float, FighterController> OnDamaged;          // 受伤（伤害值, 攻击者）
        public System.Action<FighterController, int> OnKilled;              // 被击杀（victim, killerPlayerId）
        public System.Action<FighterController> OnParrySuccess;            // 盾反成功（参数=被反的攻击者）

        #endregion

        #region 4. Unity 生命周期

        // 【做什么】组件引用兜底 + 建立从属关系 + 转发状态机事件
        // 【注意】所有组件引用都要 GetComponent 兜底 —— 漏拖一个就 NRE，
        //   而 NRE 冒泡会让上层逻辑错乱（历史踩坑：mainCollider 为空导致"不能抓取直接击退"）
        private void Awake()
        {
            if (rb == null) rb = GetComponent<Rigidbody2D>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (hurtbox == null) hurtbox = GetComponentInChildren<Hurtbox>();
            if (mainCollider == null) mainCollider = GetComponent<Collider2D>();

            _visualRenderers = GetComponentsInChildren<Renderer>(true);

            if (shieldVisual == null)
            {
                var sv = transform.Find("ShieldVisual");
                if (sv != null) shieldVisual = sv.gameObject;
            }
            if (shieldVisual != null) shieldVisual.SetActive(false);   // 初始不显示

            // hurtbox 需要知道属于哪个角色
            if (hurtbox != null) hurtbox.owner = this;

            // 给所有 Hitbox 指定所有者，防止自伤
            var hitboxes = GetComponentsInChildren<Hitbox>(true);
            foreach (var hb in hitboxes) hb.owner = this;

            // 转发状态机事件到外部
            StateMachine.OnStateChanged += (prev, next) => OnStateChanged?.Invoke(prev, next);

            SetupKnockbackTrail();   // M10-D1：击飞拖尾
        }

        private void Start()
        {
            StateMachine.Initialize(FighterState.Idle);                        // 初始状态 = 待机
            currentShieldHP = ResolveMaxShieldHP();                            // 满盾（含角色盾耐倍率）
            remainingJumps = fighterData.jumpCount;                            // 满跳跃次数
            specialUpUsed = false;                                             // 恢复上B
            remainingStocks = StockCount;                                      // 同步剩余命数（安全取用）
            lastAttackerPlayerId = -1;
            GameManager.Instance.RegisterFighter(this);                        // 向 GameManager 注册
        }

        // 【做什么】每帧主循环：地面检测 → 特殊状态早退 → 计时器 → 重力 → 移动 → 动画 → 朝向
        private void Update()
        {
            // ===== 0. 可玩性检测：非战斗状态或 Match 未激活 → 清输入缓冲 + 早退 =====
            bool playable = GameManager.Instance != null
                         && GameManager.Instance.IsCombatState(true)   // Battle 或 Training
                         && MatchManager.Instance != null
                         && MatchManager.Instance.IsMatchActive;

            if (!playable)
            {
                inputBuffer.Clear();
                return;
            }

            // ===== 1. 地面检测与缓冲计时 =====
            // 【为什么不能直接用 OverlapCircle】自己也在 Default 层，脚底圆必然命中自己的
            //   collider 和 hurtbox → IsGrounded 恒为 true，空中判定全废。必须先排自己。
            // 【为什么放宽到 Default】fighter 在 layer 0，而 groundLayer 只认 Ground(6)。
            //   站到对手身上是 Smash 核心机制，旧写法会让角色踩着对手时永久卡 Fall。
            // 【为什么要认 mainCollider】场景里 BlastZone / SpawnPoint 也在 Default 层，
            //   只靠 isTrigger 过滤挡不住非触发器版本的白嫖，必须认准"角色主碰撞体"。
            var groundHits = Physics2D.OverlapCircleAll(
                groundCheck.position, groundCheckRadius, GroundMaskAll);
            bool groundHit = false;
            for (int i = 0; i < groundHits.Length; i++)
            {
                var col = groundHits[i];
                if (col.isTrigger) continue;                       // hurtbox / 出生点
                if (col.transform.IsChildOf(transform)) continue;   // 排除自己
                if (col.gameObject.layer == GroundLayerIndex) { groundHit = true; break; }

                var other = col.GetComponentInParent<FighterController>();
                if (other != null && other != this && col == other.mainCollider)
                { groundHit = true; break; }
            }
            IsGrounded = groundHit && !isDroppingThrough;   // 落穿中强制非地面

            DiagnoseFallState(groundHit);
            ProbeUnderfoot();

            // ===== 1.5 下投砸地反弹 =====
            // 【为什么必须在 Update 而不是 FixedUpdate】：
            //   FixedUpdate 读到的 IsGrounded 是 Update 上一帧算的值，而 rb.position
            //   要到物理步执行完才同步 —— 落地那一帧两者不同步，条件可能永远不成立。
            //   Update 里的 groundHit 是当帧 OverlapCircle 实测，能抓到"刚碰到地面"这一帧。
            // 【为什么用独立字段而不是改 knockbackVelocity】：
            //   knockbackVelocity 每帧被 *= 0.98 衰减，12f 起步一秒就剩 43%，
            //   弹不起来。反弹是一次性脉冲，不该走这条衰减路径。
            if (isSlamSlamming && slamBounceArmed && groundHit)
            {
                isSlamSlamming = false;
                slamBounceArmed = false;
                velocity = new Vector2(knockbackVelocity.x * 0.3f, groundSlamBounceSpeed);
                knockbackVelocity = Vector2.zero;
                isInKnockback = false;
                hasLeftGroundInKnockback = true;   // 砸地也算离地 → 落地可受身
                StateMachine.TransitionTo(FighterState.Fall);
                if (SmashDebug.IsOn(DebugChannel.Combat))
                    SmashDebug.Log(DebugChannel.Combat,
                        $"{name} 砸地反弹 y={groundSlamBounceSpeed}");
            }

            // ===== 2. 死亡：只关渲染和碰撞，不关 GameObject =====
            if (StateMachine.CurrentState == FighterState.Dead)
            {
                if (visual != null) visual.gameObject.SetActive(false);
                if (mainCollider != null) mainCollider.enabled = false;
                if (hurtbox != null) hurtbox.gameObject.SetActive(false);
                if (shieldVisual != null) shieldVisual.SetActive(false);
                return;
            }

            // ===== 3. 被抓：锁在抓取者正前方 + 清速度，跳过所有移动/跳跃/转向逻辑 =====
            if (StateMachine.CurrentState == FighterState.Grabbed)
            {
                if (grabber != null)
                {
                    Vector3 anchor = grabber.transform.position
                        + new Vector3(grabber.isFacingRight ? 1f : -1f, 0.5f, 0f) * grabHoldDistance;
                    transform.position = Vector3.Lerp(transform.position, anchor, 15f * Time.deltaTime);
                }
                velocity = Vector2.zero;            // 清惯性
                knockbackVelocity = Vector2.zero;

                // 被抓方也必须把状态写给 Animator，否则 Grabbed 动画永远播不出来
                if (StateMachine.CurrentState != lastAnimState)
                {
                    animator.SetInteger("State", (int)StateMachine.CurrentState);
                    lastAnimState = StateMachine.CurrentState;
                }
                return;
            }

            // ===== 4. 计时器与重力 =====
            UpdateTimers();
            UpdateGravity();

            // ===== 4.5 落穿恢复：完全穿过平台后恢复碰撞 =====
            // 脚下实体探测不受 IgnoreCollision 影响：能同时看到被忽略平台与真实地面/下层平台
            Collider2D groundCol = Physics2D.OverlapCircle(groundCheck.position, groundCheckRadius, groundLayer);

            for (int i = droppedPlatforms.Count - 1; i >= 0; i--)
            {
                var plat = droppedPlatforms[i];
                if (plat == null) { droppedPlatforms.RemoveAt(i); continue; }

                // 角色碰撞体完全离开平台碰撞体（上或下）才恢复，避免恢复瞬间重叠被顶回
                bool fullyBelow = mainCollider.bounds.max.y < plat.Collider.bounds.min.y - 0.05f;
                bool fullyAbove = mainCollider.bounds.min.y > plat.Collider.bounds.max.y + 0.05f;

                // 【预防】着地"在别处"也算恢复：双层平台间距 < 角色身高时，头顶还压在上层
                //   平台内无法 fullyBelow；但脚下已踩到别的实体（下层平台/地面）→ 应恢复。
                //   必须排除"探测到的是当前平台本身"（IgnoreCollision 不影响 OverlapCircle）
                bool standingOnOther = groundCol != null
                    && groundCol.GetComponentInParent<Platform>() != plat;

                if (fullyBelow || fullyAbove || standingOnOther)
                {
                    Physics2D.IgnoreCollision(mainCollider, plat.Collider, false);
                    droppedPlatforms.RemoveAt(i);
                    if (droppedPlatforms.Count == 0) isDroppingThrough = false;
                }
            }

            // ===== 5. 双击方向键检测 → 进入跑步 =====
            int currentDir = MoveInput.x > 0.1f ? 1 : (MoveInput.x < -0.1f ? -1 : 0);

            // 刚按下方向（从"松开"到"按下"的边沿）→ 检测双击
            if (currentDir != 0 && lastTapDir == 0)
            {
                if (currentDir == lastTapDirection && Time.time - lastTapTime < doubleTapWindow)
                    isRunning = true;   // 同方向快速按两次 → 跑
                lastTapTime = Time.time;
                lastTapDirection = currentDir;
            }

            // 反方向 → 退出跑步
            if (currentDir != 0 && lastTapDir != 0 && currentDir != lastTapDirection)
                isRunning = false;

            // 松开方向 → 退出跑步 + 重置双击记忆
            if (currentDir == 0)
            {
                isRunning = false;
                lastTapDir = 0;
            }
            else
            {
                lastTapDir = currentDir;
            }

            // ===== 6. 移动与动画 =====
            UpdateMovement();
            UpdateAnimation();

            // ===== 7. 朝向：移动时按移动方向转向；静止时自动面向对手 =====
            bool canTurn = StateMachine.CurrentState == FighterState.Idle
                || StateMachine.CurrentState == FighterState.Run
                || StateMachine.CurrentState == FighterState.Jump
                || StateMachine.CurrentState == FighterState.Fall;

            if (!canTurn) return;

            if (Mathf.Abs(MoveInput.x) > 0.1f)
            {
                SetFacing(MoveInput.x > 0f);   // 有移动输入 → 按移动方向转向
            }
            else
            {
                // 无移动输入 → 面向最近的对手（对战时保持"锁定对手"的手感）
                Transform target = null;
                var players = GameManager.Instance.ActivePlayers;
                if (players != null)
                {
                    foreach (var p in players)
                        if (p != this) { target = p.transform; break; }
                }
                if (target != null)
                    SetFacing(target.position.x > transform.position.x);
            }
        }

        // 【做什么】物理步：把 velocity / knockbackVelocity 写进刚体
        // 【注意】物理赋值必须放 FixedUpdate —— 固定步长保证稳定性，
        //   放 Update 会因帧率波动导致物理抖动
        private void FixedUpdate()
        {
            if (StateMachine.CurrentState == FighterState.Dead)
                return;
            
            //角色是否可操作
            bool playable = GameManager.Instance != null
                         && GameManager.Instance.IsCombatState(true)   // Battle 或 Training
                         && MatchManager.Instance != null
                         && MatchManager.Instance.IsMatchActive;

            if (!playable)
            {
                rb.velocity = Vector2.zero;
                return;
            }

            if (isInKnockback)
            {
                knockbackElapsedTime += Time.fixedDeltaTime;
                knockbackStartupGrace -= Time.fixedDeltaTime;

                // 击飞中离开过地面 → 标记（否则落地受身永不触发）
                // 【注意】启动宽限期内绝不标记：投掷/受身瞬间，探测圆可能仍与对手 mainCollider 重叠，
                // 此时 IsGrounded=true 的含义是"正踩在对手身上"而不是"击飞升空后落回地面"。
                // 若在此误置 true，会被 UpdateGravity 的贴地取消分支当场击杀击飞。
                if (knockbackStartupGrace <= 0f && !IsGrounded) hasLeftGroundInKnockback = true;

                rb.velocity = knockbackVelocity;
                // 水平/垂直衰减模拟空气阻力
                knockbackVelocity.x *= 0.98f;
                knockbackVelocity.y *= 0.98f;
            }
            else
            {
                rb.velocity = velocity;
            }
        }

        private void OnDestroy()
        {
            StateMachine.OnStateChanged -= (prev, next) => OnStateChanged?.Invoke(prev, next);
        }

        #endregion

        #region 5. 核心私有逻辑（按 Update 调用顺序）

        // 【做什么】统一处理所有计时器：蓄力 / 攻击兜底 / 连段 / 无敌 / 护盾 / 眩晕 / 抓取超时
        private void UpdateTimers()
        {
            // ===== 1. 蓄力计时 =====
            if (isCharging)
            {
                chargeTimer += Time.deltaTime;
                if (chargeTimer >= maxChargeTime)
                {
                    chargeTimer = maxChargeTime;   // 钳住
                    ReleaseCharge();               // 满蓄自动释放
                }
                else
                {
                    chargeTimer = Mathf.Min(chargeTimer, maxChargeTime);
                }
            }

            // 被打断清理：被击飞/眩晕/抓取等打断 → 蓄力作废
            if (isCharging && StateMachine.CurrentState != FighterState.Attack)
            {
                isCharging = false;
                chargeTimer = 0f;
                chargeBaseData = null;
                isAttacking = false;                 // 防"被打断后还以基值出招"
                attackFallbackTimer = 0f;
                animator.SetInteger("AttackType", 0);
            }

            // ===== 2. 攻击兜底计时 =====
            // 正常攻击结束靠动画事件 AttackFinished（动画播到末尾 → HitboxEventRelay → Hitbox → isAttacking=false）。
            // 若事件链路断（状态机重组/转换未配好、动画被中断、relay target 为空）
            // → isAttacking 永远 true → 状态机卡死在 Attack（CanAct()==false 不能移动）。
            // 兜底：attackFallbackTimer 超时（1.2s，覆盖所有攻击动画时长）强制结束攻击。
            // 蓄力期间不跑兜底：蓄力时长由"松手"决定，不是固定时长。
            if (isAttacking && !isCharging)
            {
                attackFallbackTimer -= Time.deltaTime;
                if (attackFallbackTimer <= 0f)
                {
                    // 【M15·安全网】兜底收招时也必须关判定框。
                    //   正常路径靠 Deactivate 动画事件，必杀 clip 没有这个事件，
                    //   一旦 AttackFinished 也没触发（被状态机提前切走），框就会永久亮着。
                    ForceDeactivateHitboxes();
                    comboStep = 0;
                    animator.SetInteger("ComboStep", 0);
                    isAttacking = false;
                    if (StateMachine.CurrentState == FighterState.Attack)
                        StateMachine.TransitionTo(IsGrounded ? FighterState.Idle : FighterState.Fall);
                }
            }

            // ===== 3. 连段推进（缓冲消费路径）=====
            bool isJabChain = attackData == fighterData.jab1
                            || attackData == fighterData.jab2
                            || attackData == fighterData.jab3;

            if (isAttacking && isJabChain && inputBuffer.ConsumeAttack() && comboStep < 2
                && IsInComboWindow() && hitboxActivatedThisAttack)
            {
                AdvanceCombo();
            }

            // ===== 4. 重生无敌计时 =====
            if (respawnLockTimer > 0f) respawnLockTimer -= Time.deltaTime;   // 锁定递减

            if (respawnTimer > 0f)
            {
                respawnTimer -= Time.deltaTime;
                if (respawnTimer <= 0f)
                    isInvincible = false;
            }
            UpdateInvincibilityBlink();

            // ===== 5. 护盾耐久：举盾消耗，松盾恢复 =====
            if (isShielding)
            {
                currentShieldHP -= ShieldRegenPerSecond * Time.deltaTime;
                if (currentShieldHP <= 0f)
                    BreakShield();
            }
            else if (currentShieldHP < ResolveMaxShieldHP())
            {
                currentShieldHP += ShieldRegenPerSecond * Time.deltaTime;
            }

            // ===== 5.5 受击小硬直倒计时 =====
            if (StateMachine.CurrentState == FighterState.Hit && hitstunTimer > 0f)
            {
                hitstunTimer -= Time.deltaTime;
                if (hitstunTimer <= 0f)
                    StateMachine.TransitionTo(IsGrounded ? FighterState.Idle : FighterState.Fall);
            }

            // ===== 6. 眩晕倒计时（含护盾起身）=====
            if (StateMachine.CurrentState == FighterState.Stun && stunTimer > 0f)
            {
                stunTimer -= Time.deltaTime;

                if (stunTechable && TechInputHeld)
                {
                    // 摔地硬直中按护盾 → 提前起身
                    stunTechable = false;
                    stunTimer = 0f;
                    StateMachine.TransitionTo(IsGrounded ? FighterState.Idle : FighterState.Fall);
                }
                else if (stunTimer <= 0f)
                {
                    StateMachine.TransitionTo(IsGrounded ? FighterState.Idle : FighterState.Fall);
                }
            }

            // ===== 7. 抓取超时 =====
            if (StateMachine.CurrentState == FighterState.Grab)
            {
                grabTimer += Time.deltaTime;

                if (grabWhiff)
                {
                    // 抓空：播完挥空动作就回 Idle（不锁 5 秒）
                    if (grabTimer > 0.3f)
                    {
                        grabWhiff = false;
                        grabTimer = 0f;
                        StateMachine.TransitionTo(FighterState.Idle);
                    }
                }
                else if (grabTarget != null && grabTimer > 5f)
                {
                    grabTimer = 0f;
                    var timeoutVictim = grabTarget;   // 先保存引用（ReleaseGrab 会清空）
                    ReleaseGrab();

                    // 恢复物理碰撞（抓取期间是 Ignore 的）
                    if (timeoutVictim != null && mainCollider != null && timeoutVictim.mainCollider != null)
                        Physics2D.IgnoreCollision(mainCollider, timeoutVictim.mainCollider, false);

                    if (SmashDebug.IsOn(DebugChannel.Grab))
                        SmashDebug.Log(DebugChannel.Grab, "抓取超时自动松开");
                }
            }
            else
            {
                grabWhiff = false;
                grabTimer = 0f;
            }
        }

        // 【做什么】重力 / 快速下落 / 落地处理 / 受身窗口判定
        private void UpdateGravity()
        {
            // 【M8-D2】先读后写：wasGrounded = 上一帧贴地状态，用于"离地→贴地"转换帧检测（落地音）
            bool wasGrounded = _wasGrounded;
            _wasGrounded = IsGrounded;

            // 空中且不在击飞中 → 累加重力
            if (!IsGrounded && !isInKnockback)
                velocity.y += Physics2D.gravity.y * gravityScale * Time.deltaTime;

            if (isInKnockback && IsGrounded)
            {
                // 受身窗口：击飞落回地面 / 贴地滑行中，按住护盾 → 受身
                if (TechInputHeld)
                {
                    PerformTech();
                    return;
                }

                // 【注意】启动宽限期内不判定"贴地落地"：投掷瞬间受害者可能仍与投掷者碰撞体重叠，
                // IsGrounded=true 来自"站在对手身上"而非"击飞后落回地面"。
                // 若在此取消击飞，上投会退化成"只位移到对手头顶、不抛飞"（历史 bug 根因）。
                if (hasLeftGroundInKnockback && knockbackStartupGrace <= 0f)
                {
                    // 真击飞落回地面 → 进入可受身硬直
                    if (SmashDebug.IsOn(DebugChannel.Movement))
                        SmashDebug.Log(DebugChannel.Movement,
                            $"受身窗口：落地瞬间 | TechInputHeld={TechInputHeld} | 速度={knockbackVelocity.magnitude:F1}");

                    isInKnockback = false;
                    velocity.y = 0f;
                    StateMachine.TransitionTo(FighterState.Idle);
                    stunTechable = true;      // 标记这次硬直可被护盾起身
                    EnterStun(0.3f);
                }
            }
            // 落地 → 重置垂直速度 + 恢复跳跃次数
            else if (IsGrounded && velocity.y <= 0f)
            {
                // 【M8-D2】落地音：只在"离地→贴地"转换的那一帧播一次（站立时本分支每帧都会进入）
                if (!wasGrounded)
                    AudioManager.Sfx(SfxId.Land, 0.5f);

                if (StateMachine.CurrentState == FighterState.Jump
                    || StateMachine.CurrentState == FighterState.Fall)
                {
                    StateMachine.TransitionTo(FighterState.Idle);
                }

                velocity.y = 0f;
                remainingJumps = fighterData.jumpCount;   // 落地重置跳跃次数
                if (!specialUpInStartup) specialUpUsed = false;  // 落地恢复上B，起手期内不恢复

                // 落地时有缓冲的跳跃意图 → 自动起跳
                if (jumpBufferTimer > 0f)
                    TryPerformJump();
            }

            // 下落速度（大乱斗手感：按住 ↓ 立即速降，不是等重力慢慢爬）
            bool fastFall = MoveInput.y < -0.5f && StateMachine.CurrentState == FighterState.Fall;
            float maxFallSpeed = fastFall
                ? fighterData.fastFallSpeed * fastFallMultiplier   // 速降档：15×1.6 = -24
                : fighterData.fallSpeed;                           // 普通档：-8

            if (fastFall)
            {
                velocity.y = -maxFallSpeed;
            }
            else if (velocity.y < -maxFallSpeed)
            {
                velocity.y = -maxFallSpeed;
            }
        }

        // 【做什么】水平移动与地面/空中状态切换
        // 【注意】非可操作状态下：地面清水平速度（防"攻击中按住方向滑动"），
        //   空中保留惯性（大乱斗风格的空中攻击动量手感）
        private void UpdateMovement()
        {
            if (isInKnockback) return;   // 击飞中不能移动（速度由 FixedUpdate 控制）

            if (!StateMachine.CanAct())
            {
                if (IsGrounded) velocity.x = 0f;
                return;
            }

            // 按地面/空中选择速度档位
            float speed = IsGrounded
                ? (isRunning ? fighterData.runSpeed : fighterData.walkSpeed)
                : fighterData.airSpeed;
            velocity.x = MoveInput.x * speed;

            // 按地面/空中与垂直速度切换状态
            if (IsGrounded)
            {
                StateMachine.TransitionTo(Mathf.Abs(MoveInput.x) > 0.1f
                    ? FighterState.Run : FighterState.Idle);
            }
            else
            {
                StateMachine.TransitionTo(velocity.y > 0f
                    ? FighterState.Jump : FighterState.Fall);
            }
        }

        // 【做什么】把运行时参数同步给 Animator（动画 Blend Tree / 状态转换读这些参数）
        private void UpdateAnimation()
        {
            if (animator == null) return;

            // ===== 1. 播放速率 =====
            // 移动越慢动画越慢；但攻击/举盾/抓取必须锁 1.0 倍速！
            // 原因：animator.speed 是全局缩放（影响所有层），空中攻击时若水平速度低，
            //   动画被压到 0.4 倍速 → "跳起翻转+劈砍"被慢放成"奔跑翻转再攻击"，观感异常。
            bool lockAnimSpeed = isAttacking || isShielding
                  || StateMachine.CurrentState == FighterState.Grab
                  || StateMachine.CurrentState == FighterState.Grabbed;

            animator.speed = lockAnimSpeed
                ? 1f
                : Mathf.Lerp(0.4f, 0.8f, Mathf.Abs(velocity.x) / fighterData.runSpeed);

            // ===== 2. 状态参数（只在变化时写）=====
            // 每帧写会触发 AnyState 重入循环
            if (StateMachine.CurrentState != lastAnimState)
            {
                animator.SetInteger("State", (int)StateMachine.CurrentState);
                lastAnimState = StateMachine.CurrentState;
            }

            // ===== 3. 运动参数 =====
            animator.SetFloat("Speed", Mathf.Abs(velocity.x));      // 速度 → 移动动画 blend
            animator.SetBool("IsGrounded", IsGrounded);
            animator.SetFloat("AirFactor", IsGrounded ? 0f : 1f);   // 0=地面攻击，1=空中攻击
            animator.SetFloat("VerticalSpeed", velocity.y);         // 垂直速度 → 跳跃/下落动画
            animator.SetFloat("Damage", CurrentDamage);             // 伤害值 → 受击表现

            // ===== 4. Action Layer 权重（总开关）=====
            // 该层 m_DefaultWeight = 0，不主动点亮就完全不显示。
            // 进攻击立即抬到 1（消灭起手混合）；退出攻击平滑回落（保留收招过渡）。
            float targetWeight = (isAttacking || isShielding) ? 1f : 0f;
            float cur = animator.GetLayerWeight(1);
            animator.SetLayerWeight(1, targetWeight > cur ? targetWeight : Mathf.Lerp(cur, targetWeight, 10f * Time.deltaTime));
        }

        // 【做什么】实际执行跳跃（按键触发与落地缓冲共用）
        // 【注意】一段跳要求着地或土狼时间内；二段跳空中可跳；二段跳力用 0.85 倍（手感）
        private void TryPerformJump()
        {
            bool isFirstJump = remainingJumps == fighterData.jumpCount;
            bool groundOk = isFirstJump ? (IsGrounded || coyoteTimer > 0f) : true;

            if (!groundOk || remainingJumps <= 0) return;

            velocity.y = fighterData.jumpForce * (isFirstJump ? 1f : 0.85f);
            remainingJumps--;
            StateMachine.TransitionTo(FighterState.Jump);
            isJumping = true;
            jumpBufferTimer = 0f;   // 消耗缓冲

            // 【M8-D2】起跳音：放在守卫之后 —— 只有真正起跳（含二段跳/落地缓冲跳）才播，失败尝试不播
            AudioManager.Sfx(SfxId.Jump);
        }

        // 【做什么】硬直结束协程：把击飞惯性交接给正常操控
        // 【注意】用 knockbackToken 作废旧协程 —— 连续被击飞时，上一次的协程必须失效，
        //   否则硬直会被提前结束
        private System.Collections.IEnumerator EndHitstunAfter(float duration)
        {
            int token = knockbackToken;
            yield return new WaitForSeconds(duration);

            if (token != knockbackToken) yield break;   // 期间又被击飞 → 旧协程作废

            if (!isInKnockback) yield break;

            StopKnockbackTrail();   // 【M10-D1】硬直结束 = 拖尾收尾

            if (!IsGrounded)
            {
                // 空中：惯性交接给 velocity，恢复操控
                velocity = knockbackVelocity;
                knockbackVelocity = Vector2.zero;
                isInKnockback = false;

                // 大乱斗规则：硬直结束 = 恢复空中操控，必给一跳回场。
                // 不能给 jumpCount（"第一跳"要求贴地/土狼，空中会被卡死）
                remainingJumps = Mathf.Max(1, fighterData.jumpCount - 1);
                StateMachine.TransitionTo(FighterState.Fall);
            }
            else
            {
                // 贴地击飞：硬直结束直接回 Idle（没有被推离地面）
                knockbackVelocity = Vector2.zero;
                isInKnockback = false;
                StateMachine.TransitionTo(FighterState.Idle);
            }
        }

        // 【做什么】投掷后延迟恢复物理碰撞（0.6s 足够 victim 飞出身体范围）
        private System.Collections.IEnumerator RestoreCollisionAfterThrow(FighterController victim, float delay = 0.6f)
        {
            yield return new WaitForSeconds(delay);

            if (victim != null && mainCollider != null && victim.mainCollider != null)
                Physics2D.IgnoreCollision(mainCollider, victim.mainCollider, false);
        }

        // 【做什么】脱离抓取 —— 任何路径（投完/挣脱/超时）都走这里
        // 【重点】对称清理：既要处理"我是抓取方"，也要处理"我是被抓方"
        // 【注意】调用方若需要用到对方引用，必须【先存一份】——本方法会清空 grabTarget/grabber
        private void ReleaseGrab()
        {
            // 我是抓取方 → 先清我的目标
            if (grabTarget != null)
            {
                var victim = grabTarget;
                grabTarget = null;
                victim.grabber = null;                  // 清对方反向引用
                victim.escapeMashCount = 0;             // 顺手重置挣扎计数

                if (victim.StateMachine.CurrentState == FighterState.Grabbed)
                    victim.StateMachine.TransitionTo(FighterState.Idle);
                if (StateMachine.CurrentState == FighterState.Grab)
                    StateMachine.TransitionTo(FighterState.Idle);   // 抓取方也要回 Idle
            }

            // 我是被抓方 → 再清抓我的人
            if (grabber != null)
            {
                var holder = grabber;
                grabber = null;
                holder.grabTarget = null;

                if (holder.StateMachine.CurrentState == FighterState.Grab)
                    holder.StateMachine.TransitionTo(FighterState.Idle);
                if (StateMachine.CurrentState == FighterState.Grabbed)
                    StateMachine.TransitionTo(FighterState.Idle);
            }
        }

        #endregion

        #region 6. 公开 API — 输入层调用

        // 【做什么】设置防御状态（由 InputManager 每帧调用，内部判边沿）
        // 【守卫】击飞中/死亡/眩晕/盾硬直/抓取中/被抓中 → 不能举盾
        public void SetShielding(bool active)
        {
            if (StateMachine.CurrentState == FighterState.Knockback
                || StateMachine.CurrentState == FighterState.Dead
                || StateMachine.CurrentState == FighterState.Stun
                || StateMachine.CurrentState == FighterState.ShieldStun
                || StateMachine.CurrentState == FighterState.Grab      // 抓取中不能举盾
                || StateMachine.CurrentState == FighterState.Grabbed)  // 被抓中不能举盾
                return;

            // 只有"盾状态真实变化"才切换 —— 不干扰其他状态
            if (active && StateMachine.CurrentState != FighterState.Shield)
            {
                shieldStartFrame = Time.frameCount;   // 盾启动瞬间才是盾反窗口起点
                isShielding = true;
                StateMachine.TransitionTo(FighterState.Shield);

                if (shieldVisual != null) shieldVisual.SetActive(true);

                if (SmashDebug.IsOn(DebugChannel.Combat))
                    SmashDebug.Log(DebugChannel.Combat, $"举盾 | shieldStartFrame={shieldStartFrame} 帧={Time.frameCount}");
            }
            else if (!active && StateMachine.CurrentState == FighterState.Shield)
            {
                isShielding = false;
                StateMachine.TransitionTo(FighterState.Idle);

                // 【修正 10-16】松盾必须【隐藏】护盾贴图；原为 true，导致松盾后贴图常驻。
                if (shieldVisual != null) shieldVisual.SetActive(false);
            }
        }

        // 【做什么】跳跃入口（由 InputManager 调用）
        // 【注意】即使当前不能跳，也先记下"跳跃意图"（jumpBufferTimer），
        //   落地瞬间会自动补跳 —— 这是格斗游戏的跳跃缓冲手感
        public void TryJump()
        {
            if (!StateMachine.CanAct() || isInKnockback) return;

            jumpBufferTimer = jumpBufferTime;
            TryPerformJump();
        }

        // 【做什么】攻击入口（由 InputManager 调用，传入选好的攻击数据）
        // 【特殊拦截】若正抓着人 → 转成投掷（方向由当前摇杆决定）
        // 【分支】正在攻击中 → 走连段推进 / 缓冲；否则正常起手
        public void TryAttack(AttackData data)
        {
            // 抓取中按攻击 = 投掷
            if (grabTarget != null && StateMachine.CurrentState == FighterState.Grab)
            {
                PerformThrow(GetThrowDirection());
                return;
            }

            if (isInKnockback || isShielding || StateMachine.CurrentState == FighterState.Dead)
                return;

            // ===== 连招：正在攻击中 → 判断能否推进到下一段 =====
            if (isAttacking)
            {
                bool isJabChainNow = attackData == fighterData.jab1
                      || attackData == fighterData.jab2
                      || attackData == fighterData.jab3;

                if (isJabChainNow && comboStep < 2)
                {
                    if (IsInComboWindow() && hitboxActivatedThisAttack)
                    {
                        AdvanceCombo();
                    }
                    else
                    {
                        inputBuffer.BufferAttack();   // 按太早 → 缓冲，窗口到了自动消费
                    }
                }
                return;
            }

            // ===== 正常起手 =====
            inputBuffer.Clear();
            comboStep = 0;
            SetAttackAnim(data);
            animator.SetInteger("ComboStep", 0);
            attackData = data;

            // 把攻击数据广播给所有判定框（引用传递，改一处全改）
            foreach (var hb in GetComponentsInChildren<Hitbox>(true))
                hb.attackData = attackData;

            isAttacking = true;
            hitboxActivatedThisAttack = false;
            attackTimer = attackData.startupTime + attackData.activeTime + attackData.recoveryTime;
            attackFallbackTimer = 1.2f;   // 兜底：动画事件断时 1.2s 后强制结束攻击

            // 下强攻击（TiltDown）在地面时附带小跳，做出"下劈"手感
            if (data == fighterData.tiltDown && IsGrounded)
            {
                velocity.y = fighterData.jumpForce * 0.7f;
                remainingJumps = 0;         // 防止空中二段跳
                IsGrounded = false;         // 立即离地，防止落地后被 Idle 覆盖
            }

            StateMachine.TransitionTo(FighterState.Attack);
        }

        // 【做什么】特殊攻击（投射物型：Archer 箭 / Mage 火球）
        // 【注意】复用 Attack 状态播动画，用 0.5s 快速兜底结束
        public void TrySpecial(AttackData data, bool held = false)
        {
            if (data == null || isInKnockback || StateMachine.CurrentState == FighterState.Dead)
                return;
            if (isShielding) return;

            // 攻击中：只有"该招标记可必杀取消 + 当前在取消窗口内"才放行
            if (isAttacking && !IsInSpecialCancelWindow()) return;

            // ===== 取消路径清理（防 Jab 漏判定式事故：残留激活判定框）=====
            if (isAttacking)
            {
                // 1. 关掉所有还开着的判定框（否则取消后残留激活框 → 错误命中）
                foreach (var hb in GetComponentsInChildren<Hitbox>(true))
                    hb.Deactivate();

                // 2. 清连段状态（对齐 UpdateTimers 兜底的清理）
                comboStep = 0;
                animator.SetInteger("ComboStep", 0);
                inputBuffer.Clear();
            }

            // 3. 攻击数据切换为必杀数据（替换当前攻击）取消路径和直发路径都要执行
            attackData = data;
            foreach (var hb in GetComponentsInChildren<Hitbox>(true))
                hb.attackData = attackData;

            // ===== 分支 1：SU 位移闪现（无投射物） =====
            // 【M11-7】上B优先于 specialKind —— 上B语义就是"位移"，六个角色都走这条，
            //   差异靠 AttackData.specialUpDistance 表达，不需要额外分支。
            if (data == fighterData.specialUp)
            {
                if (specialUpUsed) return;  //空中不能二段瞬移
                DoSpecialUp(data);
                return;
            }

            // ===== 分支 1.5：按 specialKind 语义分流（M11-7 新增）=====
            // 【设计】LegacyAuto = 沿用旧行为，保证未配置的老资产零回归
            SpecialKind kind = data.specialKind;
            if (kind == SpecialKind.LegacyAuto)
                kind = (data.projectilePrefab != null) ? SpecialKind.Projectile : SpecialKind.MeleeHitbox;

            // ---- 近战判定型：不投弹，直接激活自身 Hitbox（剑士/骑士系）----
            if (kind == SpecialKind.MeleeHitbox)
            {
                if (data.hitboxSize == Vector2.zero)
                {
                    if (SmashDebug.IsOn(DebugChannel.Combat))
                        SmashDebug.Log(DebugChannel.Combat, $"近战必杀 {data.attackName} 的 hitboxSize 为 0，将无判定");
                    return;
                }
                isAttacking = true;
                hitboxActivatedThisAttack = false;
                SetAttackAnim(data);
                StateMachine.TransitionTo(FighterState.Attack);
                // 【M14】兜底时长必须 ≥ 招式设计时长，否则 0.5s 的旧值会把
                //   0.9~1.5s 的新必杀动画提前掐断（AttackFinished 还没到就被强制收招）
                attackFallbackTimer = SpecialFallbackSeconds(data);
                // 判定框由动画事件激活；无动画事件时由下面兜底补激活
                ActivateMeleeHitboxes(data);
                return;
            }

            // ---- 蓄力释放型：按按住时长提升伤害/击飞（野蛮人/法师）----
            if (kind == SpecialKind.Charge)
            {
                isAttacking = true;
                hitboxActivatedThisAttack = false;
                // 深拷贝后按蓄力倍率放大，避免污染共享的 AttackData 资产实例
                var boosted = CloneAttackData(data);
                float mul = held ? Mathf.Max(1f, data.chargeMaxMultiplier) : 1f;
                boosted.damage = data.damage * mul;
                boosted.knockbackBase = data.knockbackBase * mul;
                boosted.knockbackGrowth = data.knockbackGrowth * mul;
                attackData = boosted;
                foreach (var hb in GetComponentsInChildren<Hitbox>(true))
                    hb.attackData = boosted;

                SetAttackAnim(data);
                StateMachine.TransitionTo(FighterState.Attack);
                attackFallbackTimer = SpecialFallbackSeconds(data);

                // 有弹就投弹，没弹就走近战判定
                if (data.projectilePrefab != null)
                    SpawnSpecialProjectile(data, held);
                else
                    ActivateMeleeHitboxes(boosted);
                return;
            }

            // ---- 突进型：向前冲刺 + 近战判定（游侠/刺客）----
            if (kind == SpecialKind.Dash)
            {
                isAttacking = true;
                hitboxActivatedThisAttack = false;
                float dashV = data.dashSpeed > 0f ? data.dashSpeed : 12f;
                velocity.x = (isFacingRight ? 1f : -1f) * dashV;
                SetAttackAnim(data);
                StateMachine.TransitionTo(FighterState.Attack);
                attackFallbackTimer = SpecialFallbackSeconds(data);
                ActivateMeleeHitboxes(data);
                return;
            }

            // ---- 反射型：本质是近战判定 + 自带 canReflectProjectiles 标记 ----
            //   反射判定本身在 Projectile.OnTriggerEnter2D 侧读取，这里只负责摆出防御姿态
            if (kind == SpecialKind.Reflect)
            {
                isAttacking = true;
                hitboxActivatedThisAttack = false;
                SetAttackAnim(data);
                StateMachine.TransitionTo(FighterState.Attack);
                attackFallbackTimer = SpecialFallbackSeconds(data);
                ActivateMeleeHitboxes(data);
                return;
            }

            // ===== 分支 2：投射物型（SN 火球 / SF 气波 / SD 石头） =====
            if (data.projectilePrefab == null)
            {
                if (SmashDebug.IsOn(DebugChannel.Combat))
                    SmashDebug.Log(DebugChannel.Combat, $"特殊攻击 {data.attackName} 缺 projectilePrefab");
                return;
            }
            
            //先校验资源再占用攻击态，避免 return 后占用着攻击态却没兜底计时
            isAttacking = true;
            hitboxActivatedThisAttack = false;
            SpawnSpecialProjectile(data, held);
        }

        // 【做什么】激活自身所有近战判定框（近战必杀用）
        // 【为什么】正常攻击靠动画事件的 HitboxEventRelay 激活；但必杀技动画相对短，
        //   有些角色还没有对应动画事件，所以这里直接补一次激活，保证一定有判定。
        private void ActivateMeleeHitboxes(AttackData data)
        {
            var relays = GetComponentsInChildren<HitboxEventRelay>(true);
            if (relays.Length > 0)
            {
                foreach (var r in relays) r.Activate();
                return;
            }
            // 兜底：没有 relay 就直接操作 Hitbox
            Vector2 fxSize = PlayAttackFx(data, data != null ? data.hitboxOffset : Vector2.zero);
            foreach (var hb in GetComponentsInChildren<Hitbox>(true))
            {
                hb.owner = this;
                hb.attackData = data;
                if (data != null && fxSize.x > 0.01f)
                {
                    // 特效即判定：判定框直接取特效的实际世界范围
                    float dir = isFacingRight ? 1f : -1f;
                    hb.transform.localPosition = new Vector3(data.hitboxOffset.x * dir, data.hitboxOffset.y, 0f);
                    if (hb.GetComponent<Collider2D>() is BoxCollider2D box) box.size = fxSize;
                }
                hb.Activate();
            }
        }

        // ============================================================
        // 【M14·特效即判定】在判定位置播放本招的像素特效
        // 【参数】localOffset = 未按朝向翻转的判定偏移（内部按 isFacingRight 翻 x）
        // 【返回】特效实际占据的世界尺寸（= 建议的判定框大小）；
        //         返回 Vector2.zero 表示这招没配特效，调用方应回退用 attackData.hitboxSize
        // 【为什么放在这里】出手特效必须独立于"是否命中"—— 只要挥出去就该看到特效，
        //   原来的实现只在 Hitbox 命中回调里播，所以打空气什么都没有。
        // ============================================================
        public Vector2 PlayAttackFx(AttackData data, Vector2 localOffset,
                                    float fallbackW = 1.4f, float fallbackH = 1.0f)
        {
            attackFxWorldSize = Vector2.zero;
            if (data == null) return Vector2.zero;

            string id = !string.IsNullOrEmpty(data.pixelFxId) ? data.pixelFxId : data.pixelFxCastId;
            if (string.IsNullOrEmpty(id)) return Vector2.zero;

            var sp = PixelFxSpawner.Instance;
            if (sp == null) return Vector2.zero;

            // 【M14·尺寸反转】判定框跟着特效走，而不是把特效压到判定框里。
            // 【为什么改】旧实现拿 hitboxSize 当目标尺寸，等于把 6.24 单位宽的重斩特效
            //   压成 1.14 单位（18%），玩家看到的是"一小撮火花"，观感上像没换素材。
            //   现在反过来：以素材自然尺寸为准，最多按招式强度微调，判定框 = 特效实际尺寸。
            // 【系数】必杀给足全尺寸（0.90），普通技留一点收敛（0.55）避免满屏糊住角色。
            float scale = IsSpecialAttack(data) ? FxScaleSpecial : FxScaleNormal;
            Vector2 natural = sp.MeasureWorldSize(id, 0f);
            float targetW = natural.x * scale;
            float targetH = natural.y * scale;
            // 素材缺失尺寸（理论上不会发生）时回退到判定框尺寸
            if (targetW < 0.01f) targetW = data.hitboxSize.x > 0.01f ? data.hitboxSize.x : fallbackW;
            if (targetH < 0.01f) targetH = data.hitboxSize.y > 0.01f ? data.hitboxSize.y : fallbackH;

            float dir = isFacingRight ? 1f : -1f;
            // 【M15·特效锚点】优先用独立的 fxAnchor，避免"判定框压到地面 → 特效也埋进土里"
            Vector2 anchor = (data.useFxAnchor && (data.fxAnchor.x != 0f || data.fxAnchor.y != 0f))
                             ? data.fxAnchor : localOffset;
            Vector3 worldPos = transform.position + new Vector3(anchor.x * dir, anchor.y, 0f);

            // 把整段特效压缩进本次攻击的总时长，避免 58 帧的重斩比招式本身还长
            float life = data.startupTime + data.activeTime + data.recoveryTime;
            if (life < 0.12f) life = 0.12f;

            if (attackFxInstance != null) Destroy(attackFxInstance);

            attackFxInstance = sp.PlaySized(id, worldPos, targetW, targetH,
                                            !isFacingRight, life, transform, out attackFxWorldSize);
            return attackFxWorldSize;
        }

        // 【做什么】在任意世界点播本招特效（投射物出膛 / 瞬移落点）
        public void PlayAttackFxAt(AttackData data, Vector3 worldPos, float fallbackW = 1.6f, float fallbackH = 1.2f)
        {
            if (data == null) return;
            string id = !string.IsNullOrEmpty(data.pixelFxId) ? data.pixelFxId : data.pixelFxCastId;
            if (string.IsNullOrEmpty(id)) return;

            var sp = PixelFxSpawner.Instance;
            if (sp == null) return;

            // 【M14·尺寸反转】与 PlayAttackFx 同一套规则：以素材自然尺寸为准
            float scale = IsSpecialAttack(data) ? FxScaleSpecial : FxScaleNormal;
            Vector2 natural = sp.MeasureWorldSize(id, 0f);
            float targetW = natural.x * scale;
            float targetH = natural.y * scale;
            if (targetW < 0.01f) targetW = data.hitboxSize.x > 0.01f ? data.hitboxSize.x : fallbackW;
            if (targetH < 0.01f) targetH = data.hitboxSize.y > 0.01f ? data.hitboxSize.y : fallbackH;
            float life = data.startupTime + data.activeTime + data.recoveryTime;
            if (life < 0.12f) life = 0.12f;

            sp.PlaySized(id, worldPos, targetW, targetH, !isFacingRight, life, null, out _);
        }

        // ---- M14·特效尺寸系数 ----
        // 普通技 0.55：pixelfx 的挥砍素材按原尺寸铺开会盖住整个角色（6 单位 vs 角色 1.8 单位），
        //   收到 55% 后约 3.4 单位，视觉上"挥出去有分量"又不糊住人。
        // 必杀 0.90：必杀本来就该铺满视野，接近原尺寸才能有冲击力。
        private const float FxScaleNormal  = 0.55f;
        private const float FxScaleSpecial = 0.90f;

        // 【做什么】判断这条攻击是不是必杀槽（用于选择特效尺寸系数）
        // 【为什么不用 attackName 判断】中英文名会变，按引用比对更稳
        private bool IsSpecialAttack(AttackData data)
        {
            if (data == null || fighterData == null) return false;
            return data == fighterData.specialNeutral
                || data == fighterData.specialSide
                || data == fighterData.specialUp
                || data == fighterData.specialDown;
        }

        // ============================================================
        // 【做什么】无条件关闭自身所有判定框（安全网）
        // 【为什么需要】判定框的开关本来由动画事件驱动（Activate/Deactivate），
        //   但存在三条会漏关的路径：
        //     1) 必杀技 clip 只带 AttackFinished，没有 Deactivate 事件；
        //     2) 攻击被状态机提前切走（受击/落地/被抓），Deactivate 事件不会再来；
        //     3) relay 的 target 在运行时被换掉。
        //   漏关的后果是「判定框永久亮着、站在旁边就一直掉血」。
        //   因此攻击态结束的每条路径都要调用本方法兜底。
        // 【幂等】重复调用只是把 IsActive 再置一次 false，无副作用。
        // ============================================================
        public void ForceDeactivateHitboxes()
        {
            foreach (var hb in GetComponentsInChildren<Hitbox>(true))
                if (hb != null) hb.Deactivate();
            foreach (var r in GetComponentsInChildren<HitboxEventRelay>(true))
                if (r != null) r.Deactivate();
        }

        // ============================================================
        // 【做什么】判断这条攻击属于「抓取 / 投技」家族
        // 【为什么需要】CharacterAnimSetWizard 给全部 23 个槽位统一打了
        //   Activate / Deactivate / AttackFinished 三件套事件，
        //   于是 Grab 与 Attack_Throw* 也带上了 Activate。
        //   但这些招不靠近战 Hitbox 打伤害：
        //     grab 走 TryGrab 的 OverlapBox 找 Hurtbox，throw 走 PerformThrow 直接结算。
        //   结果就是「一按抓取，AttackHitbox 打开 → 立刻把对面撞飞」，
        //   而且这个框没有任何 Deactivate 时机（投技没有第二个 Activate 阶段）。
        //   HitboxEventRelay.Activate() 会先问这里，命中就直接不开框。
        // 【判据】按引用比对 grab 五槽，不用 attackName（名字会变，且可能重名）。
        // ============================================================
        public bool IsGrabOrThrowAttack(AttackData data)
        {
            if (data == null || fighterData == null) return false;
            return data == fighterData.grab
                || data == fighterData.throwForward
                || data == fighterData.throwBack
                || data == fighterData.throwUp
                || data == fighterData.throwDown;
        }

        // 【做什么】生成特殊技投射物（把原分支 2 的投弹逻辑抽出来复用）
        // 【做什么】给必杀技算一个"够用的"收招兜底时长
        // 【为什么】原来所有必杀都写死 0.5s。新必杀设计时长 0.9~1.5s，
        //   一旦动画事件链（AttackFinished）没接上，0.5s 就会把招式提前掐断，
        //   表现为"必杀放到一半突然能动"。改成设计时长 + 0.3s 余量，
        //   既保证不会被提前打断，又仍然能在事件链真断掉时兜底收招。
        private float SpecialFallbackSeconds(AttackData data)
        {
            if (data == null) return 1.2f;
            float total = data.startupTime + data.activeTime + data.recoveryTime;
            return Mathf.Max(0.5f, total + 0.3f);
        }

        private void SpawnSpecialProjectile(AttackData data, bool held)
        {
            // 出生点：偏移 x 按朝向翻转；只有石头用远近分档
            float reach = (data == fighterData.specialDown && held) ? farSpecialRange : 1f;
            Vector3 spawnPos = transform.position
                    + new Vector3((isFacingRight ? 1f : -1f) * data.projectileSpawnOffset.x
                    * reach,
                    data.projectileSpawnOffset.y, 0f);

            var proj = Projectile.Spawn(data.projectilePrefab, spawnPos, isFacingRight ? 1 : -1, data, this,
                                        data.projectileSpeed);
            if (proj != null)
            {
                proj.ApplyRange(data.projectileRange);   // 【M14】射程限制：飞到射程尽头自动回收

                // 【M14】弹体挂像素特效：跟随弹一起飞，命中时随弹一起销毁
                AttachProjectileFx(data, proj);

                // 【M14·特效即判定】弹的命中盒 = 特效的实际世界尺寸
                //   为什么放在 AttachProjectileFx 之后：那里才知道特效 id 与实际缩放
                Vector2 fxSize = MeasureFxWorldSize(data);
                if (fxSize != Vector2.zero) proj.SetHitSize(fxSize);
            }
            else
            {
                AttachProjectileFx(data, null);
            }

            // 播出场动作（火球投掷手 / 踢腿 / 扔石）→ 由 AttackFinished 或兜底收尾
            SetAttackAnim(data);
            StateMachine.TransitionTo(FighterState.Attack);
            attackFallbackTimer = SpecialFallbackSeconds(data);
        }

        // 【做什么】把招式的像素特效挂到弹体上（弹飞多远，特效就飞多远）
        // 【为什么不用 PlaySized】弹道类特效（箭/火球/冰枪）在素材里本来就是循环动画，
        //   用循环播放挂在弹上最自然；PlaySized 是给"一次性挥砍"用的。
        private void AttachProjectileFx(AttackData data, Projectile proj)
        {
            if (data == null) return;
            string id = !string.IsNullOrEmpty(data.pixelFxId) ? data.pixelFxId : data.pixelFxCastId;
            if (string.IsNullOrEmpty(id)) return;

            var sp = PixelFxSpawner.Instance;
            if (sp == null) return;

            Transform follow = proj != null ? proj.transform : null;
            Vector3 pos = follow != null ? follow.position
                       : transform.position + new Vector3((isFacingRight ? 1f : -1f) * data.projectileSpawnOffset.x,
                                                          data.projectileSpawnOffset.y, 0f);

            // duration 给足：弹没消失前特效一直在（随弹销毁时一并消失）
            sp.Play(id, pos, 1f, 6f, !isFacingRight, follow);
        }

        // 【做什么】普通攻击的远程化：由 HitboxEventRelay 在动画事件 Activate 时调用，
        //   把这一击变成"发射一发弹"（射手放箭 / 法师施法），不打开近战判定框。
        // 【为什么】引擎原本只有 TrySpecial 会生成投射物，普通技没有远程通路，
        //   射手/法师只能拿剑砍，与职业不符。
        // 【注意】不改攻击状态机：攻击动画、isAttacking、帧数表全部沿用原有流程，
        //   所以"只换表现、不改手感"。
        public void SpawnNormalProjectile(AttackData data)
        {
            if (data == null || data.projectilePrefab == null) return;

            Vector3 spawnPos = transform.position
                    + new Vector3((isFacingRight ? 1f : -1f) * data.projectileSpawnOffset.x,
                                  data.projectileSpawnOffset.y, 0f);

            // 【M15】上/下方向普攻：出生点跟着挪到对应身位，否则弹从腰眼射出却奔头顶，视觉会错位
            // 【为什么用 0.35 系数】只在 45° 以上明显位移，横向普攻（angle=0）不受影响
            float angRad = data.projectileAngle * Mathf.Deg2Rad;
            if (Mathf.Abs(angRad) > 0.01f)
            {
                float up = Mathf.Sin(angRad);
                spawnPos.y += up * 0.9f;                       // 仰射抬高、俯射压低
                spawnPos.x += up * 0.35f * (isFacingRight ? 1f : -1f);   // 往身前一点，别从身体里穿出
            }

            var proj = Projectile.Spawn(data.projectilePrefab, spawnPos, isFacingRight ? 1 : -1, data, this,
                                        data.projectileSpeed, data.projectileAngle);
            if (proj != null)
            {
                proj.ApplyRange(data.projectileRange);   // 【M14】普通技也按射程限制（射手 7 / 法师 6）
                AttachProjectileFx(data, proj);

                Vector2 fxSize = MeasureFxWorldSize(data);
                if (fxSize != Vector2.zero) proj.SetHitSize(fxSize);
            }
            else
            {
                AttachProjectileFx(data, null);
            }

            if (VfxManager.Instance != null)
                VfxManager.Instance.SpawnMoveFx(data.hitEffectPrefab, spawnPos);
        }

        // 【做什么】按特效的宽高比 + 目标高度，算出该特效在场景里的实际世界尺寸
        // 【为什么单独抽出来】弹体要先知道"特效多大"才能把命中盒设成一样大；
        //   这条规则与近战技共用（近战直接取 PlaySized 的返回值，弹体只能在飞行前先算）
        private Vector2 MeasureFxWorldSize(AttackData data)
        {
            if (data == null) return Vector2.zero;
            string id = !string.IsNullOrEmpty(data.pixelFxId) ? data.pixelFxId : data.pixelFxCastId;
            if (string.IsNullOrEmpty(id)) return Vector2.zero;

            var sp = PixelFxSpawner.Instance;
            if (sp == null) return Vector2.zero;

            // 【为什么传 0】弹体特效按素材原始尺寸播放（不缩放），
            //   所以命中盒也取原始尺寸 —— 视觉与判定严格一致
            return sp.MeasureWorldSize(id, 0f);
        }

        // 【做什么】上B：起始闪光 → 垂直瞬移 → 终点闪光，全程短暂无敌
        private void DoSpecialUp(AttackData data)
        {
            //SU 无判定框，但 FrameMeter / VisualRootMotion 仍读 attackData
            attackData = data;
            isAttacking = true;
            hitboxActivatedThisAttack = false;
            specialUpUsed = true;
            specialUpInStartup = true;  //起手缓冲

            // 1. 起始位置闪光（场景级对象，不跟随角色）—— M10-D1 起统一走 VfxManager 池化
            VfxManager.Instance.SpawnMoveFx(data.hitEffectPrefab, transform.position);
            // 【M14】上B的像素特效：起手在脚下，落点在头顶（特效即表现，本招无判定框）
            PlayAttackFxAt(data, transform.position, 1.8f, 2.6f);

            StartCoroutine(TeleportUp(data));

            // 5. 占攻击态（无动画，特效即表现）
            SetAttackAnim(data);
            StateMachine.TransitionTo(FighterState.Attack);
            attackFallbackTimer = SpecialFallbackSeconds(data);
        }

        private System.Collections.IEnumerator TeleportUp(AttackData data)
        {
            yield return new WaitForSeconds(0.15f);   // 闪光先亮，角色原地

            // 2. 位移：直接改位置（teleport）+ 清残留速度
            // 【M11-6】高度改为读招式自己的 specialUpDistance（<=0 回退旧的全局 12f），
            //   这样六个角色的上B不再完全一致
            float upDist = (data != null && data.specialUpDistance > 0f)
                ? data.specialUpDistance : specialUpDistance;
            Vector3 targetPos = transform.position + new Vector3(0f, upDist, 0f);
            transform.position = targetPos;
            velocity.x = 0f;
            velocity.y = fighterData.jumpForce * 0.4f;      // // 上升缓冲，约 5.6 的向上速度
            IsGrounded = false;   // 瞬移到空中，防 Idle 覆盖
            specialUpInStartup = false;   // 已离地，起手期结束

            // 3. 终点闪光
            VfxManager.Instance.SpawnMoveFx(data.hitEffectPrefab, targetPos);
            // 【M14】落点像素特效
            PlayAttackFxAt(data, targetPos, 1.8f, 2.6f);

            // 4. 短暂无敌（复用重生无敌计时：respawnTimer 递减，归零自动关 isInvincible）
            isInvincible = true;
            respawnTimer = 0.2f;
        }

        // 【做什么】抓取入口（由 InputManager 调用）
        // 【流程】前方圆检测 → 筛选可抓目标 → 双向引用 + 双状态转换 + 忽略双方碰撞
        // 【可抓条件】能操作(CanAct) 或 举盾(盾可被抓)；排除击飞/硬直/已被抓/无敌/死亡
        // 【抓空】照样进 Grab 播挥空动作，0.3s 后自动回 Idle
        public void TryGrab()
        {
            // ===== 守卫：抓取方条件 =====
            if (isInKnockback || StateMachine.CurrentState == FighterState.Dead) return;
            if (StateMachine.CurrentState == FighterState.Attack) return;    // 攻击中不能抓
            if (grabTarget != null) return;                                  // 已在抓，别重复
            if (StateMachine.CurrentState == FighterState.Grab) return;      // 已在抓取状态

            // 【M14】抓取特效：出手即播（抓空也播 —— 动作确实挥出去了）
            PlayAttackFx(fighterData.grab, new Vector2(grabBoxOffset.x, grabBoxOffset.y), 1.4f, 1.2f);

            // ===== 前方检测：角色面前一个方框 =====
            // 方框中心 = 角色位置 + (朝向×grabBoxOffset.x, grabBoxOffset.y)
            Vector2 center = (Vector2)transform.position
                            + new Vector2(isFacingRight ? grabBoxOffset.x : -grabBoxOffset.x, grabBoxOffset.y);
            Collider2D[] hits = Physics2D.OverlapBoxAll(center, grabBoxSize, 0f);

            // ===== 找可抓目标 =====
            FighterController victim = null;
            foreach (var hit in hits)
            {
                var hb = hit.GetComponent<Hurtbox>();
                if (hb == null || hb.owner == this) continue;   // 只要对手的受击框

                bool grabbable = hb.owner.StateMachine.CanAct()
                    || hb.owner.StateMachine.CurrentState == FighterState.Shield;   // 盾可以被抓
                if (!grabbable) continue;
                if (hb.owner.isInvincible || hb.owner.StateMachine.CurrentState == FighterState.Grabbed) continue;

                victim = hb.owner;
                break;
            }

            if (victim == null)
            {
                // 抓空：照样进 Grab 播抓取动作（挥空），稍后自动回 Idle
                grabWhiff = true;
                grabTimer = 0f;
                StateMachine.TransitionTo(FighterState.Grab);
                return;
            }

            // ===== 双向引用 + 双状态转换 =====
            isShielding = false;          // 自己（可能从盾抓）收盾
            victim.isShielding = false;   // 对方（举盾被抓）收盾
            grabTarget = victim;
            victim.grabber = this;
            StateMachine.TransitionTo(FighterState.Grab);
            victim.StateMachine.TransitionTo(FighterState.Grabbed);

            // 抓取期间双方物理碰撞忽略（大乱斗规则：被抓者穿过抓取者，不推挤）
            Physics2D.IgnoreCollision(mainCollider, victim.mainCollider, true);

            if (SmashDebug.IsOn(DebugChannel.Grab))
                SmashDebug.Log(DebugChannel.Grab, $"{name} 抓住 {victim.name}");
        }

        // 【做什么】落穿平台：找到脚下最近的 Platform 并让它临时翻转单向
        public void DropThroughPlatform()
        {
            Collider2D[] hits = Physics2D.OverlapCircleAll(
                groundCheck.position, groundCheckRadius + 0.05f, groundLayer);

            foreach (var c in hits)
            {
                var plat = c.GetComponentInParent<Platform>();
                if (plat != null && plat.isPassThrough) // 【修复】只穿"可穿越"平台，实心地面不穿
                {
                    Physics2D.IgnoreCollision(mainCollider, plat.Collider, true);
                    droppedPlatforms.Add(plat);
                    isDroppingThrough = true;                        // 落穿期间不信 groundCheck
                    velocity.y = -fighterData.fastFallSpeed * 0.5f;  // 立即给下坠初速，避免"悬在半空"的顿挫
                    break;
                }
            }
        }

        // 【做什么】蓄力开始（长按确认时由 InputManager 调用）
        // 【注意】复用 Attack 状态来锁移动；用 200/210/220 作为 AttackType
        public void StartCharge(AttackData baseData)
        {
            if (baseData == null || isInKnockback
                || StateMachine.CurrentState == FighterState.Dead
                || StateMachine.CurrentState == FighterState.Grab) return;

            isCharging = true;
            chargeTimer = 0f;
            chargeBaseData = baseData;
            attackData = baseData;
            comboStep = 0;

            isAttacking = true;             // 进入攻击态（锁移动）—— 同时也是 Action Layer 权重开关
            hitboxActivatedThisAttack = false;
            attackFallbackTimer = 1.2f;     // 兜底：动画事件断时 1.2s 后强制结束攻击

            StateMachine.TransitionTo(FighterState.Attack);
            animator.SetInteger("AttackType", GetChargeIndex(baseData));
        }

        // 【做什么】蓄力释放（松手时由 InputManager 调用）
        // 【重点】必须 CloneAttackData 深拷贝再改数值 —— AttackData 是引用类型，
        //   直接改会永久污染 ScriptableObject 资产（下次进游戏伤害就变了）
        public void ReleaseCharge()
        {
            if (!isCharging) return;   // 幂等：被打断后松手不误触发

            // 1. 按蓄力等级算加权伤害/击退
            float lvl = Mathf.Clamp01(chargeTimer / maxChargeTime);
            AttackData final = CloneAttackData(chargeBaseData);
            final.damage = chargeBaseData.damage * Mathf.Lerp(1f, chargeDamageMultiplier, lvl);
            final.knockbackBase = chargeBaseData.knockbackBase
                                * Mathf.Lerp(1f, chargeKnockbackMultiplier, lvl);

            // 2. 正常起手（复刻 TryAttack 后半段）
            isCharging = false;
            comboStep = 0;
            SetAttackAnim(final);
            attackData = final;

            foreach (var hb in GetComponentsInChildren<Hitbox>(true))
                hb.attackData = final;

            isAttacking = true;
            hitboxActivatedThisAttack = false;
            attackTimer = final.startupTime + final.activeTime + final.recoveryTime;
            attackFallbackTimer = 1.2f;
            StateMachine.TransitionTo(FighterState.Attack);
        }

        #endregion

        #region 7. 公开 API — 战斗 / 系统调用

        // 【做什么】受击入口（由 Hitbox.OnTriggerEnter2D 调用）
        // 【流程】无敌/死亡早退 → 盾分支（盾反 / 扣盾 / 破盾）→ 累加伤害 → 计算击飞 → 应用击飞
        public void ApplyDamage(AttackData attack, FighterController attacker)
        {
            if (isInvincible || StateMachine.CurrentState == FighterState.Dead)
                return;
            if (debugInvincible) return;   // 训练/调试无敌

            // 记录最后攻击者（环境攻击为 null 时保持原值？但环境不通过此入口）
            if (attacker != null)
                lastAttackerPlayerId = attacker.playerID;

            if (SmashDebug.IsOn(DebugChannel.Combat))
                SmashDebug.Log(DebugChannel.Combat, $"命中！防御方={name} isShielding={isShielding} 帧={Time.frameCount}");

            // ===== 举盾防御：伤害全部由护盾承受，不掉血、不击飞 =====
            if (isShielding)
            {
                if (SmashDebug.IsOn(DebugChannel.Combat))
                    SmashDebug.Log(DebugChannel.Combat, $"进盾分支 帧差={Time.frameCount - shieldStartFrame}");

                // 盾反：举盾后 parryWindowFrames 帧内被命中
                if (Time.frameCount - shieldStartFrame <= parryWindowFrames)
                {
                    if (SmashDebug.IsOn(DebugChannel.Combat))
                        SmashDebug.Log(DebugChannel.Combat, "盾反触发！");
                    AudioManager.Sfx(SfxId.Parry);   // 【M8-D2】盾反音效
                    VfxManager.Instance.SpawnParry(transform.position);   // 【M10-D1】盾反特效
                    PerformParry(attacker);
                    return;    // 不掉血、不掉盾
                }

                currentShieldHP -= DamageSystem.CalculateShieldDamage(attack, currentShieldHP);
                if (currentShieldHP <= 0f)
                {
                    BreakShield();                              // 破盾 → 进 Stun 大眩晕
                    AudioManager.Sfx(SfxId.ShieldBreak);        // 【M8-D2】破盾音效（不叠普通盾音）
                    VfxManager.Instance.SpawnShieldBreak(transform.position);   // 【M10-D1】破盾特效
                }
                else
                {
                    AudioManager.Sfx(SfxId.ShieldHit);          // 【M8-D2】普通盾格挡音效
                    VfxManager.Instance.SpawnShieldHit(transform.position);     // 【M10-D1】格挡特效
                }
                return;              // 关键：盾防走完直接返回，不再掉血/击飞
            }

            // ===== 累加伤害 =====
            // 【重点】这一步曾【完全缺失】：方法头注释 :1146 写了"累加伤害"，
            //   但代码从盾分支直接跳到计算击飞。后果是普通命中只出击退不掉血，
            //   CurrentDamage 恒为 0 → CalculateKnockbackVelocity 拿到的 targetDamage
            //   永远是 0 → 击退也永远不随伤害成长，整局表现得像伤害是 0。
            //   投掷路径 PerformThrow:1286 是全工程唯一累加过的地方（所以只有投掷能打伤害）。
            // 【M15】damageRatio 走安全取用 —— 测试场（DevTestArena）的 GameManager 是运行时
            //   反射挂的，没拖 gameSettings 资产，直接点会 NRE，导致测试场里所有伤害路径崩掉。
            float finalDamage = DamageSystem.CalculateFinalDamage(attack, DamageRatio);
            CurrentDamage += finalDamage;
            matchDamageTaken += finalDamage;
            attacker?.RegisterHitLanded(finalDamage);
            OnDamaged?.Invoke(finalDamage, attacker);

            // 【M11-D8】挑战「无伤通关」：人类槽受到的伤害上报
            if (playerID == 0) CompetitionManager.Instance?.NoteChallengeDamage(finalDamage);

            // 【M11-D8】被击中即打断"连续盾反"计数
            if (playerID == 0) CompetitionManager.Instance?.NoteChallengeParry(false);

            // 【M10-D1】命中闪白（走 unscaledTime，Hitstop 冻结期间也能正常结束）
            FlashHit();

            // ===== 计算击飞 =====
            float knockSpeed = DamageSystem.CalculateKnockbackVelocity(
                attack, CurrentDamage, fighterData.weight);
            Vector2 knockDir = DamageSystem.CalculateKnockbackDirection(
                attack, transform.position - attacker.transform.position);

            // ===== 受击分级 =====
            if (isInKnockback)
            {
                ApplyKnockback(knockDir, knockSpeed);   // 已在击飞中不打断
            }
            else if (knockSpeed < hitReactKnockSpeedThreshold)   // < 3f
            {
                EnterHitstun(DamageSystem.CalculateHitstun(knockSpeed));   // 轻击 → Hit
            }
            else
            {
                ApplyKnockback(knockDir, knockSpeed);   // 重击/Smash → 击飞
            }
        }

        // 【做什么】把击飞速度和方向应用到角色上
        // 【参数】direction = 击飞方向；speed = 速度标量；hitstunOverride = 手动指定硬直（<0 表示按公式算）
        public void ApplyKnockback(Vector2 direction, float speed, float hitstunOverride = -1f)
        {
            if (SmashDebug.IsOn(DebugChannel.Combat))
                SmashDebug.Log(DebugChannel.Combat,
                    $"击飞 speed={speed} state={StateMachine.CurrentState} grounded={IsGrounded}");

            knockbackToken++;                  // 作废上一次的硬直协程
            CurrentKnockbackSpeed = speed;
            knockbackVelocity = direction.normalized * speed;
            isInKnockback = true;
            hasLeftGroundInKnockback = false;
            hasSlamBounced = false;
            knockbackElapsedTime = 0f;
            knockbackStartupGrace = knockbackStartupGraceSeconds;

            // 【M10-D1】击飞拖尾：只有够快的击飞才拖，轻推不拖
            if (speed >= knockbackTrailMinSpeed) StartKnockbackTrail();

            float hitstunDuration = hitstunOverride >= 0f
                ? hitstunOverride
                : DamageSystem.CalculateHitstun(speed);

            StateMachine.TransitionTo(FighterState.Knockback);
            StartCoroutine(EndHitstunAfter(hitstunDuration));
        }

        // 【做什么】执行盾反：攻击方进眩晕，自己无伤且不掉盾（无伤由 ApplyDamage 的 return 保证）
        public void PerformParry(FighterController attacker)
        {
            matchParryCount++;

            // 【M11-D8】挑战「盾反之王」：连续完美盾反计数
            if (playerID == 0) CompetitionManager.Instance?.NoteChallengeParry(true);

            attacker?.EnterStun(parryStunDuration);

            // 闪白反馈
            var cam = FindObjectOfType<CameraManager>();
            if (cam != null) cam.FlashWhite(0.15f);

            // 【M8-D2】盾反音效已在 ApplyDamage 的盾反分支播放（本方法只由该分支调用，不在此重复播）

            OnParrySuccess?.Invoke(attacker);
        }

        // 【做什么】受身（Tech）：清击飞 + 小反弹 + 短暂无敌 + 回可操作状态
        // 【注意】无敌是复用重生无敌计时器（respawnTimer），UpdateTimers 会自动解除
        public void PerformTech()
        {
            matchTechCount++;
            if (SmashDebug.IsOn(DebugChannel.Movement))
                SmashDebug.Log(DebugChannel.Movement,
                    $"{name} 受身成功！反弹 y={techBounceSpeed}，无敌 {techInvincibleTime}s");

            var cam = FindObjectOfType<CameraManager>();
            if (cam != null) cam.FlashWhite(0.2f);

            knockbackVelocity = Vector2.zero;
            isInKnockback = false;
            velocity.y = techBounceSpeed;       // 小反弹
            isInvincible = true;
            respawnTimer = techInvincibleTime;
            StopKnockbackTrail();               // 【M10-D1】受身成功 = 不再拖尾
            StateMachine.TransitionTo(IsGrounded ? FighterState.Idle : FighterState.Fall);
        }

        // ============================================================
        // M9-D1 本场统计：采集入口
        // 【重点】连击判定 = 同一攻击者 1 秒内连续命中；
        //   只在"真实结算伤害"处调用，重生/重置的 UI 刷新不计数。
        // ============================================================

        // 【做什么】攻击命中后由攻击方调用：累计伤害 + 更新最大连击
        public void RegisterHitLanded(float damage)
        {
            matchDamageDealt += damage;

            if (Time.time - matchLastHitTime <= 1f)
            {
                matchCurrentCombo++;
                matchCurrentComboDamage += damage;
            }
            else
            {
                matchCurrentCombo = 1;
                matchCurrentComboDamage = damage;
            }

            matchLastHitTime = Time.time;
            if (matchCurrentCombo > matchMaxCombo)
                matchMaxCombo = matchCurrentCombo;

            // 【M11-D8】挑战「百伤连段」：上报本连段的累计伤害（伤害值，非段数）
            if (playerID == 0) CompetitionManager.Instance?.NoteChallengeComboDamage(matchCurrentComboDamage);
        }

        // 【做什么】被击杀时由 Kill() 调用，累计死亡数
        public void RegisterKill() => matchKills++;

        // 【做什么】新对局开始前清空本场统计
        public void ResetMatchStats()
        {
            matchKills = 0;
            matchDeaths = 0;
            matchDamageDealt = 0f;
            matchDamageTaken = 0f;
            matchMaxCombo = 0;
            matchParryCount = 0;
            matchTechCount = 0;
            matchCurrentCombo = 0;
            matchCurrentComboDamage = 0f;
            matchLastHitTime = -999f;
        }

        // 【做什么】四向投掷
        // 【流程】选数据 → 解除抓取 → 播动画 → 结算伤害 → 按朝向构造方向 → 瞬移受害人 → 应用击飞 → 延迟恢复碰撞
        // 【注意】方向不能复用 CalculateKnockbackDirection（那是"被打过来的方向"），
        //   投掷方向必须按自身朝向构造
        // 【注意】瞬移必须用 rb.position 而非 transform.position（物理系统会把 transform 值拉回校正）
        public void PerformThrow(ThrowDir dir)
        {
            if (grabTarget == null) return;
            FighterController victim = grabTarget;

            // 投技前：受害者若处于无敌（含 debugInvincible）→ 不生效，直接脱离抓取并返回
            if (victim.isInvincible || victim.StateMachine.CurrentState == FighterState.Dead || victim.debugInvincible)
            {
                ReleaseGrab();
                return;
            }

            AttackData data = dir switch
            {
                ThrowDir.Forward => fighterData.throwForward,
                ThrowDir.Back    => fighterData.throwBack,
                ThrowDir.Up      => fighterData.throwUp,
                ThrowDir.Down    => fighterData.throwDown,
                _                => fighterData.throwForward,   // 兜底：未命名值 → 默认前投
            };
            if (data == null) return;

            // 1) 先解除抓取，让对方状态干净
            ReleaseGrab();

            // 2) 播放投掷动画
            SetAttackAnim(data);
            // 【M14】投技特效：砸在受害者身上，出手即播
            PlayAttackFxAt(data, victim.transform.position, 1.6f, 1.4f);
            attackData = data;
            isAttacking = true;
            hitboxActivatedThisAttack = false;
            attackTimer = data.startupTime + data.activeTime + data.recoveryTime;
            attackFallbackTimer = 1.2f;
            StateMachine.TransitionTo(FighterState.Attack);

            // 3) 伤害照常累加
            float finalDamage = data.damage * DamageRatio;
            victim.CurrentDamage += finalDamage;
            victim.matchDamageTaken += finalDamage;
            RegisterHitLanded(finalDamage);
            victim.OnDamaged?.Invoke(finalDamage, this);

            // 后投先转身，让"投掷方向"与朝向一致
            if (dir == ThrowDir.Back) SetFacing(!isFacingRight);

            Vector2 clearDir = dir switch
            {
                // 【注意】下投也用【水平】朝向，不要用 Vector2.up。
                //   clearOffset 会拼在投掷者位置后面（victim.rb.position = 投掷者 + clearOffset），
                //   填 up 会把对手放到投掷者头顶。挑起只由 ApplySlamThrow 从【对手自己位置】做。
                ThrowDir.Forward or ThrowDir.Back or ThrowDir.Down
                                 => isFacingRight ? Vector2.right : Vector2.left,
                ThrowDir.Up => Vector2.up,
                _ => Vector2.zero,   // 兜底：防御性归零
            };

            // 4) 把受害者挪出身体范围
            //    【重点】位移方向 ≠ 击飞方向，两个用途要的物理效果不一样：
            //      · 位移 = clearDir  → 只为脱离投掷者身体
            //      · 击飞 = knockDir  → 只为把人打飞
            //    下投的位移是【向上挑】：贴在地板上的人没有"向下砸"的余量，
            //    不先挑离地面就只会原地弹，看不到砸的过程。
            Vector2 clearOffset = clearDir * throwClearDist;
            victim.rb.position = (Vector2)rb.position + clearOffset;

            // 5) 计算击飞并应用
            //    【重点】投掷不吃攻击的击飞值，走独立缩放。
            //      攻击追求"打飞"，投掷追求"高伤害但别飞太远"。
            float knockSpeed = DamageSystem.CalculateKnockbackVelocity(
                data, victim.CurrentDamage, victim.fighterData.weight) * throwKnockbackScale;

            Vector2 knockDir;
            float hitstunOverride = -1f;
            if (dir == ThrowDir.Down)
            {
                victim.ApplySlamThrow(
                    clearDir, throwSlamDownSpeed, throwSlamLift, throwSlamHitstun);
                StartCoroutine(RestoreCollisionAfterThrow(victim));
                return;
            }
            else
            {
                // 【重点】左右投必须带【向上分量】。
                //   纯水平推人 → 对手贴地滑行、全程不离地 → 观感是"被推了一下"，
                //   不是"被投出去"。这就是"左右没有抛出效果"的根因。
                //   throwLaunchRise 调到 0 可退回纯水平。
                //
                // 【补充 09-30】上投保持【纯垂直】Vector2.up，不加前向分量。
                //   【为什么不要前向分量】试过 1.6（仰角 32°）—— 对手被抛到投掷者【前方】，
                //   落地后可能落在投掷者身后，彻底脱离控制范围，与"上投"语义相反。
                //   上投"飞得高不高"由 knockbackBase 决定，不由方向决定：
                //     D2 缩放前 base=20 → 垂直速度 ≈ 21.6，能抛很高
                //     D2 缩放后 base=5.6 → 垂直速度 ≈ 9.0，抛不起来（这才是真正的病根）
                //   base 已修复回 20，所以纯垂直就能正常抛飞。
                if (dir == ThrowDir.Up)
                {
                    knockDir = Vector2.up;
                }
                else
                {
                    knockDir = (clearDir + Vector2.up * throwLaunchRise).normalized;
                }
            }

            victim.ApplyKnockback(knockDir, knockSpeed, hitstunOverride);

            // 6) 投掷后 0.6s 再恢复碰撞（等 victim 飞出身体范围）
            StartCoroutine(RestoreCollisionAfterThrow(victim));
        }

        // 【做什么】被下投砸地：下砸 → 触地反弹
        // 【由谁调用】对方（投掷方）的 PerformThrow
        // 【为什么单独开方法】下投的位移/速度/反弹三段逻辑与普通击飞完全不同，
        //   塞进 ApplyKnockback 会让那套"方向+速度+成长率"的模型出现特例分支
        public void ApplySlamThrow(Vector2 horizontalDir, float downSpeed, float liftHeight, float hitstun)
        {
            knockbackToken++;
            CurrentKnockbackSpeed = downSpeed;

            // 挑起：给"砸下"留出下落空间
            rb.position += Vector2.up * liftHeight;

            // 下砸
            isSlamSlamming = true;
            slamBounceArmed = true;
            knockbackVelocity = new Vector2(horizontalDir.x * 2f, -downSpeed);
            isInKnockback = true;
            hasLeftGroundInKnockback = false;
            knockbackStartupGrace = knockbackStartupGraceSeconds;   // 与 ApplyKnockback 一致：屏蔽启动瞬间的陈旧 IsGrounded

            StateMachine.TransitionTo(FighterState.Knockback);
            StartCoroutine(EndHitstunAfter(hitstun));
        }

        // 【做什么】进入眩晕（破盾 / 被盾反时调用）
        public void EnterStun(float duration)
        {
            stunTimer = duration;
            StopKnockbackTrail();   // 【M10-D1】眩晕不是击飞，收掉拖尾
            StateMachine.TransitionTo(FighterState.Stun);
        }

        // 【做什么】进入受击小硬直（Hit 态，播 HitReact 动画）
        // 【注意】不设 isInKnockback —— 轻击不禁移动/重力，只是短暂僵直
        public void EnterHitstun(float duration)
        {
            hitstunTimer = duration;
            StopKnockbackTrail();   // 【M10-D1】轻击硬直不拖尾
            StateMachine.TransitionTo(FighterState.Hit);
        }

        // 【做什么】破盾：护盾耐久归零时触发，进大眩晕
        public void BreakShield()
        {
            isShielding = false;
            currentShieldHP = 0f;
            EnterStun(shieldBreakStunDuration);
        }

        // 【做什么】新对局开始前把斗士完全恢复到初始状态
        public void ResetForMatch(Vector3 position)
        {
            transform.position = position;
            if (rb != null)
            {
                rb.velocity = Vector2.zero;
                rb.angularVelocity = 0f;
            }
            velocity = Vector2.zero;
            knockbackVelocity = Vector2.zero;
            CurrentKnockbackSpeed = 0f;
            isInKnockback = false;
            CurrentDamage = 0f;
            lastAttackerPlayerId = -1;
            ResetMatchStats();
            if (GameManager.Instance != null && GameManager.Instance.gameSettings != null)
                remainingStocks = GameManager.Instance.gameSettings.stockCount;   // 命数复位 ← 关键
            currentShieldHP = ResolveMaxShieldHP();
            isShielding = false;
            isInvincible = false;        // 不给重生无敌
            respawnTimer = 0f;
            respawnLockTimer = 0f;
            attackFallbackTimer = 0f;
            comboStep = 0;
            remainingJumps = fighterData != null ? fighterData.jumpCount : 2;
            inputBuffer.Clear();
            ReleaseGrab();
            StopKnockbackTrail();   // 【M10-D1】重开对局：收拖尾
            StopHitFlash();         // 【M10-D1】重开对局：防闪白残留
            StateMachine.Initialize(FighterState.Idle);

            // 【修复】同步 Animator —— 否则它会一直播上一局的 Run/Fall
            if (animator != null)
            {
                animator.SetInteger("State", (int)FighterState.Idle);
                animator.SetInteger("AttackType", 0);
                animator.SetInteger("ComboStep", 0);
            }
            lastAnimState = FighterState.Idle;

            if (_visualRenderers != null)
                foreach (var r in _visualRenderers) if (r != null) r.enabled = true;

            if (visual != null) visual.gameObject.SetActive(true);
            if (mainCollider != null) mainCollider.enabled = true;
            if (hurtbox != null) hurtbox.gameObject.SetActive(true);
            if (shieldVisual != null) shieldVisual.SetActive(false);

            OnDamaged?.Invoke(CurrentDamage, null);
        }

        // 【做什么】训练/调试用重置：回到指定出生点，清伤害/速度/状态
        public void ResetToSpawn(Vector3 spawnPos, bool zeroDamage = true)
        {
            transform.position = spawnPos;
            if (visual != null)
            {
                Vector3 s = visual.localScale;
                s.x = Mathf.Abs(s.x) * (isFacingRight ? 1f : -1f);
                visual.localScale = s;
            }

            if (rb != null)
            {
                rb.velocity = Vector2.zero;
                rb.angularVelocity = 0f;
            }

            velocity = Vector2.zero;
            knockbackVelocity = Vector2.zero;
            CurrentKnockbackSpeed = 0f;
            isInKnockback = false;

            if (zeroDamage)
            {
                CurrentDamage = 0f;
                lastAttackerPlayerId = -1;
            }

            isCharging = false;
            chargeTimer = 0f;
            chargeBaseData = null;
            isAttacking = false;
            attackFallbackTimer = 0f;
            comboStep = 0;
            hitstunTimer = 0f;
            stunTimer = 0f;

            ReleaseGrab();

            respawnTimer = 0f;
            respawnLockTimer = 0f;
            isInvincible = false;

            isShielding = false;
            currentShieldHP = ResolveMaxShieldHP();
            if (shieldVisual != null) shieldVisual.SetActive(false);

            remainingJumps = fighterData != null ? fighterData.jumpCount : 2;
            inputBuffer.Clear();
            StopKnockbackTrail();   // 【M10-D1】重置回出生点：收拖尾
            StopHitFlash();         // 【M10-D1】并清掉可能的闪白残留

            if (StateMachine != null)
            {
                StateMachine.TransitionTo(IsGrounded ? FighterState.Idle : FighterState.Fall);
            }

            if (animator != null)
            {
                animator.SetInteger("State", (int)FighterState.Idle);
                animator.SetInteger("AttackType", 0);
                animator.SetInteger("ComboStep", 0);
            }
            lastAnimState = IsGrounded ? FighterState.Idle : FighterState.Fall;

            if (_visualRenderers != null)
                foreach (var r in _visualRenderers) if (r != null) r.enabled = true;

            if (visual != null) visual.gameObject.SetActive(true);
            if (mainCollider != null) mainCollider.enabled = true;
            if (hurtbox != null) hurtbox.gameObject.SetActive(true);

            OnDamaged?.Invoke(CurrentDamage, null);
        }

        // 【做什么】无敌期间以 ~10Hz 闪烁；非无敌时确保可见
        private void UpdateInvincibilityBlink()
        {
            if (visual == null) return;

            bool visible = !isInvincible || (Mathf.Repeat(Time.time, 0.1f) < 0.05f);

            if (_visualRenderers == null || _visualRenderers.Length == 0)
                visual.gameObject.SetActive(visible);          // 兜底：整体开关
            else
                for (int i = 0; i < _visualRenderers.Length; i++)
                    if (_visualRenderers[i] != null) _visualRenderers[i].enabled = visible;
        }

        // 【做什么】重生：位置复位 + 清状态 + 短时间无敌 + 恢复渲染与碰撞
        // 【注意】必须用 StateMachine.Initialize(Idle) 而不是 TransitionTo ——
        //   Dead 状态无法 TransitionTo(Idle)，会被转换规则拒绝
        public void Respawn(Vector3 position)
        {
            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match, $"{name} 开始重生，位置: {position}");

            transform.position = position;
            CurrentDamage = 0f;
            CurrentKnockbackSpeed = 0f;
            knockbackVelocity = Vector2.zero;
            velocity = Vector2.zero;
            isInKnockback = false;
            lastAttackerPlayerId = -1;
            respawnLockTimer = respawnLockTime;        // 前段：可见但锁定
            respawnTimer = respawnLockTime + RespawnTime;  // 无敌 = 锁定段 + 行动后延长段
            isInvincible = true;
            // 顺便确保渲染器可见（防止上次闪烁残留 enabled=false）
            if (_visualRenderers != null)
                foreach (var r in _visualRenderers) if (r != null) r.enabled = true;
            currentShieldHP = ResolveMaxShieldHP();
            isShielding = false;
            remainingJumps = fighterData.jumpCount;
            StopKnockbackTrail();   // 【M10-D1】重生：收拖尾
            StopHitFlash();         // 【M10-D1】重生：清闪白残留（否则会白模复活）

            // 强制重置状态机到 Idle（Dead 无法 TransitionTo Idle）
            StateMachine.Initialize(FighterState.Idle);

            if (rb != null) rb.velocity = Vector2.zero;

            // 恢复渲染和碰撞
            if (visual != null) visual.gameObject.SetActive(true);
            if (mainCollider != null) mainCollider.enabled = true;
            if (hurtbox != null) hurtbox.gameObject.SetActive(true);
            if (shieldVisual != null) shieldVisual.SetActive(false);

            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match,
                    $"{name} 重生完成 状态={StateMachine.CurrentState} visual.active={visual?.gameObject.activeSelf}");

            SmashDebug.Log(DebugChannel.Match,
                    $"[重生] lock={respawnLockTime} respawnTimer={respawnTimer} renderers={(_visualRenderers == null ? -1 : _visualRenderers.Length)} visual={(visual != null)}");
        }

        // 【做什么】击杀：扣命 + 进 Dead 状态 + 广播 OnKilled
        // 【注意】_isKilling 防重入 —— 出界可能被多个 BlastZone 同时触发
        public void Kill()
        {
            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match,
                    $"{name} 被击杀 状态={StateMachine.CurrentState} 剩余命数={remainingStocks}");

            if (StateMachine.CurrentState == FighterState.Dead) return;
            if (_isKilling) return;
            _isKilling = true;

            remainingStocks = Mathf.Max(0, remainingStocks - 1);
            matchDeaths++;

            if (SmashDebug.IsOn(DebugChannel.Match))
                SmashDebug.Log(DebugChannel.Match, $"扣命后剩余: {remainingStocks}");

            // 【M8-D2】KO 音效：放在两个防重入守卫（Dead / _isKilling）之后 ——
            //   EndMatch 等路径的重复调用不会二次播，每次真实击杀只播一次
            AudioManager.Sfx(SfxId.KO);

            // 【M10-D1】KO 特效 + 相机白闪（与音效同位置：只播一次）
            StopKnockbackTrail();
            VfxManager.Instance.SpawnKO(transform.position);
            if (Camera.main != null && Camera.main.TryGetComponent<CameraManager>(out var koCam))
                koCam.FlashWhite(0.1f);

            StateMachine.TransitionTo(FighterState.Dead);
            OnKilled?.Invoke(this, lastAttackerPlayerId);

            _isKilling = false;
        }

        // ===== M10-D1 受击表现（闪白 / 击飞拖尾）=====

        // 【做什么】命中闪白：把角色所有渲染器的材质整体换成纯白 Unlit 材质，短时间内恢复
        // 【参数】duration = 持续时间（<0 用 Inspector 的 hitFlashDuration）
        // 【副作用】直接改 sharedMaterials —— 共享材质的其它对象不受影响（改的是引用，不是材质本体）
        // 【注意】走 unscaledTime：Hitstop（Time.timeScale=0）期间仍然能正常计时恢复
        public void FlashHit(float duration = -1f)
        {
            var vfx = VfxManager.Instance;
            if (vfx == null || vfx.hitFlashMaterial == null) return;
            if (_visualRenderers == null || _visualRenderers.Length == 0) return;

            if (duration < 0f) duration = hitFlashDuration;
            _flashEndTime = Time.unscaledTime + Mathf.Max(0.01f, duration);

            // 连击时只延长结束时间，不再启动第二条协程（否则会重复保存材质）
            if (!_flashActive) _flashRoutine = StartCoroutine(HitFlashRoutine(vfx.hitFlashMaterial));
        }

        // 【做什么】建击飞拖尾：挂在角色根节点、位置略高于脚底，默认不发射
        private void SetupKnockbackTrail()
        {
            if (_knockbackTrail != null) return;

            var vfx = VfxManager.Instance;
            if (vfx == null || vfx.trailMaterial == null) return;

            var go = new GameObject("KnockbackTrail");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 1.0f, 0f);

            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.3f;
            trail.startWidth = 0.22f;
            trail.endWidth = 0f;
            trail.minVertexDistance = 0.06f;
            trail.numCapVertices = 2;
            trail.material = vfx.trailMaterial;
            trail.emitting = false;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;

            _knockbackTrail = trail;
        }

        private void StartKnockbackTrail()
        {
            if (_knockbackTrail == null) return;
            _knockbackTrail.Clear();          // 清掉上一次残留的顶点
            _knockbackTrail.emitting = true;
        }

        private void StopKnockbackTrail()
        {
            if (_knockbackTrail != null) _knockbackTrail.emitting = false;
        }

        private System.Collections.IEnumerator HitFlashRoutine(Material flashMat)
        {
            _flashActive = true;
            _flashSavedMaterials = new Material[_visualRenderers.Length][];

            for (int i = 0; i < _visualRenderers.Length; i++)
            {
                var r = _visualRenderers[i];
                if (r == null) continue;

                Material[] originals = r.sharedMaterials;
                _flashSavedMaterials[i] = originals;
                if (originals.Length == 0) continue;

                var swap = new Material[originals.Length];
                for (int m = 0; m < swap.Length; m++) swap[m] = flashMat;
                r.sharedMaterials = swap;
            }

            while (Time.unscaledTime < _flashEndTime) yield return null;

            RestoreFlashMaterials();
            _flashActive = false;
            _flashRoutine = null;
        }

        // 【做什么】强制结束闪白并恢复原材质（重生 / 重开对局时用，避免残留白模）
        private void StopHitFlash()
        {
            if (_flashRoutine != null)
            {
                StopCoroutine(_flashRoutine);
                _flashRoutine = null;
            }
            if (_flashActive) RestoreFlashMaterials();
            _flashActive = false;
        }

        private void RestoreFlashMaterials()
        {
            if (_flashSavedMaterials == null || _visualRenderers == null) return;

            int count = Mathf.Min(_visualRenderers.Length, _flashSavedMaterials.Length);
            for (int i = 0; i < count; i++)
            {
                var r = _visualRenderers[i];
                if (r == null || _flashSavedMaterials[i] == null) continue;
                r.sharedMaterials = _flashSavedMaterials[i];
            }
            _flashSavedMaterials = null;
        }


        // 【做什么】挣扎逃脱（被抓时连按攻击键，由 InputManager 调用）
        // 【注意】先保存抓取者引用再 ReleaseGrab —— ReleaseGrab 会清空 grabber
        public void OnMashGrabEscape()
        {
            if (StateMachine.CurrentState != FighterState.Grabbed) return;

            escapeMashCount++;

            if (SmashDebug.IsOn(DebugChannel.Grab))
                SmashDebug.Log(DebugChannel.Grab, $"挣扎 {escapeMashCount}/{escapeMashThreshold}");

            if (escapeMashCount < escapeMashThreshold) return;

            var escapeHolder = grabber;   // 先保存抓取者引用（ReleaseGrab 会清空）
            ReleaseGrab();

            // 恢复物理碰撞
            if (escapeHolder != null && escapeHolder.mainCollider != null && mainCollider != null)
                Physics2D.IgnoreCollision(escapeHolder.mainCollider, mainCollider, false);
        }

        #endregion

        #region 8. 私有工具方法

        // 【做什么】连段推进到下一段（TryAttack 与 UpdateTimers 两条路径共用）
        // 【副作用】改 comboStep / attackData / 重新广播给所有 Hitbox / 状态机重入 Attack
        private void AdvanceCombo()
        {
            comboStep++;
            hitboxActivatedThisAttack = false;
            animator.SetInteger("ComboStep", comboStep);

            attackData = GetComboAttack(comboStep);
            SetAttackAnim(attackData);

            foreach (var hb in GetComponentsInChildren<Hitbox>(true))
                hb.attackData = attackData;

            attackTimer = attackData.startupTime + attackData.activeTime + attackData.recoveryTime;
            attackFallbackTimer = 1.2f;
            StateMachine.TransitionTo(FighterState.Attack);

            if (SmashDebug.IsOn(DebugChannel.Combat))
                SmashDebug.Log(DebugChannel.Combat, $"Jab{comboStep + 1} 伤害={attackData.damage}");
        }

        // 【做什么】朝向翻转：镜像 Visual 的 X 缩放
        // 【为什么不用旋转】3D 模型旋转会背面朝镜头，必须用负缩放镜像
        // 【注意】只翻符号、保留原有缩放大小
        // 【M15】改 public —— 测试场换角色后需要外部恢复朝向往，不能只靠内部调用
        public void SetFacing(bool faceRight)
        {
            if (faceRight == isFacingRight) return;

            isFacingRight = faceRight;
            if (visual == null) return;

            Vector3 s = visual.localScale;
            s.x = Mathf.Abs(s.x) * (faceRight ? 1f : -1f);
            visual.localScale = s;
        }

        // 【做什么】告诉 Animator 播哪个攻击动画（用 AttackData.animIndex 作为 AttackType）
        // 【副作用】同时清掉上一招的特效记录 —— 每招开始时重置「特效即判定」窗口
        private void SetAttackAnim(AttackData data)
        {
            if (attackFxInstance != null) { Destroy(attackFxInstance); attackFxInstance = null; }
            attackFxWorldSize = Vector2.zero;
            animator.SetInteger("AttackType", data != null ? data.animIndex : 0);
        }

        // 【做什么】判断当前是否在连招窗口内
        // 【为什么用 normalizedTime】对动画帧精确，且自动兼容 Animator 倍速
        private bool IsInComboWindow()
        {
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(1);   // 层 1 = Action Layer
            float t = info.normalizedTime % 1f;
            return t >= comboWindowStart && t <= comboWindowEnd;
        }

        // 【做什么】判断当前攻击是否处于"可必杀取消"窗口内
        // 【为什么和 IsInComboWindow 同构】都读层 1 Action Layer 的动画进度，
        //   自动兼容 Animator 倍速；只是窗口字段不同
        private bool IsInSpecialCancelWindow()
        {
            if(attackData == null || !attackData.canSpecialCancel) return false;
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(1);   // 层 1 = Action Layer
            float t = info.normalizedTime % 1f;
            return t >= specialCancelStart && t <= specialCancelEnd;
        }

        // 【做什么】把蓄力基值映射到 Animator 的 AttackType
        // 【编号规约】挥击 xx → 蓄力 xx×10（SmashSide=20→200, SmashUp=21→210, SmashDown=22→220）
        private int GetChargeIndex(AttackData baseData)
        {
            if (baseData == fighterData.smashUp) return 210;
            if (baseData == fighterData.smashDown) return 220;
            return 200;   // 兜底：侧蓄力（前/后同招）
        }

        // 【做什么】按连段段数取对应的攻击数据
        private AttackData GetComboAttack(int step)
        {
            return step switch
            {
                1 => fighterData.jab2,
                2 => fighterData.jab3,
                _ => fighterData.jab1,
            };
        }

        // 【做什么】按当前摇杆输入决定投掷方向
        // 【优先级】垂直优先（上/下）→ 水平（按与朝向的关系分前/后）→ 无方向默认前投
        // 【注意】相对朝向判定：推的方向与面朝方向同向 = 前投，反向 = 后投
        private ThrowDir GetThrowDirection()
        {
            Vector2 input = MoveInput;            // InputManager 每帧无条件写入，Grab 状态下也有值
            float ax = Mathf.Abs(input.x);
            float ay = Mathf.Abs(input.y);
            const float deadzone = 0.5f;

            // 1. 垂直优先：上下推得明显 → 上投/下投
            if (ay > ax && ay > deadzone)
                return input.y > 0f ? ThrowDir.Up : ThrowDir.Down;

            // 2. 水平：判断推的是"前"还是"后"（相对面朝方向）
            if (ax > deadzone)
            {
                bool pushingForward = (input.x > 0f) == isFacingRight;
                return pushingForward ? ThrowDir.Forward : ThrowDir.Back;
            }

            // 3. 没推方向 → 默认前投（防御性兜底）
            return ThrowDir.Forward;
        }

        private void DiagnoseFallState(bool groundHit)
        {
            var st = StateMachine.CurrentState;

            bool stateChanged = (int)st != _lastDiagState;
            _lastDiagState = (int)st;

            // 卡死判定：脚下有地面却仍处于 Fall
            if (st == FighterState.Fall && groundHit) _fallStuckFrames++;
            else _fallStuckFrames = 0;

            // 节流：状态切换那一帧必打，之后每 0.25s 一条；卡死则每帧打
            _fallDiagTimer -= Time.deltaTime;
            bool shouldLog = stateChanged
                          || (st == FighterState.Fall && _fallDiagTimer <= 0f)
                          || _fallStuckFrames == 1;
            if (!shouldLog) return;
            _fallDiagTimer = 0.25f;

            if (!SmashDebug.IsOn(DebugChannel.Movement)) return;

            string flag = _fallStuckFrames > 30 ? "【卡死】"
                        : _fallStuckFrames > 0 ? "(已落地未迁移)" : "";

            SmashDebug.Log(DebugChannel.Movement,
                $"[Fall诊断]{flag} {name} st={st} canAct={StateMachine.CanAct()} " +
                $"groundHit={groundHit} grounded={IsGrounded} drop={isDroppingThrough}/{droppedPlatforms.Count} " +
                $"vel=({velocity.x:F2},{velocity.y:F2}) kb=({knockbackVelocity.x:F1},{knockbackVelocity.y:F1}) " +
                $"isKB={isInKnockback} leftGround={hasLeftGroundInKnockback} " +
                $"gcY={groundCheck.position.y:F3} minY={mainCollider.bounds.min.y:F3} " +
                $"stuck={_fallStuckFrames}");
        }

        // B2 决定性探针：只查"声称在空中且正在下落"这一 bug 条件，打印脚下真实有什么
        private void ProbeUnderfoot()
        {
            if (StateMachine.CurrentState != FighterState.Fall) return;
            if (IsGrounded) return;
            if (velocity.y > -0.1f) return;

            _probeTimer -= Time.deltaTime;
            if (_probeTimer > 0f) return;
            _probeTimer = 1f;

            var all = Physics2D.OverlapCircleAll(
                groundCheck.position, groundCheckRadius, Physics2D.AllLayers);

            var sb = new System.Text.StringBuilder();
            sb.Append($"[探针] {name} gcPos={groundCheck.position} r={groundCheckRadius} ");
            sb.Append($"colMin={mainCollider.bounds.min} colMax={mainCollider.bounds.max} | ");
            sb.Append($"全层命中 {all.Length} 个: ");
            for (int i = 0; i < all.Length; i++)
            {
                var c = all[i];
                sb.Append($"<{c.name} layer={c.gameObject.layer}" +
                          $"({LayerMask.LayerToName(c.gameObject.layer)})" +
                          $" trig={c.isTrigger} min={c.bounds.min} max={c.bounds.max}> ");
            }

            var masked = Physics2D.OverlapCircle(
                groundCheck.position, groundCheckRadius, groundLayer);
            sb.Append($"|| groundLayer.value={groundLayer.value}(0x{groundLayer.value:X}) " +
                      $"带掩码命中={(masked == null ? "null" : masked.name)}");

            SmashDebug.Log(DebugChannel.Movement, sb.ToString());
        }

        // 【做什么】深拷贝一份 AttackData
        // 【为什么必须拷贝】AttackData 是 class（引用类型），蓄力改数值会直接写进
        //   ScriptableObject 资产，导致资产被永久污染。改攻击数值前一律先克隆。
        // 【注意】新增 AttackData 字段时，这里必须同步补充，否则克隆会丢字段
        private AttackData CloneAttackData(AttackData src)
        {
            return new AttackData
            {
                attackName = src.attackName,
                damage = src.damage,
                shieldDamage = src.shieldDamage,
                knockbackAngle = src.knockbackAngle,
                knockbackBase = src.knockbackBase,
                knockbackGrowth = src.knockbackGrowth,
                hitstunOverride = src.hitstunOverride,
                startupTime = src.startupTime,
                activeTime = src.activeTime,
                recoveryTime = src.recoveryTime,
                hitstopDuration = src.hitstopDuration,
                cancelIntoAttacks = src.cancelIntoAttacks,
                canJumpCancel = src.canJumpCancel,
                canSpecialCancel = src.canSpecialCancel,
                projectilePrefab = src.projectilePrefab,
                projectileSpawnOffset = src.projectileSpawnOffset,
                projectileSpeed = src.projectileSpeed,
                hitEffectPrefab = src.hitEffectPrefab,
                hitSound = src.hitSound,
                hitboxOffset = src.hitboxOffset,
                hitboxSize = src.hitboxSize,
                specialUpDistance = src.specialUpDistance,
                specialKind = src.specialKind,
                chargeMaxMultiplier = src.chargeMaxMultiplier,
                canReflectProjectiles = src.canReflectProjectiles,
                dashSpeed = src.dashSpeed,
                animIndex = src.animIndex,
            };
        }

        #endregion

        #region 9. 调试可视化

        // 【做什么】在 Scene 视图画出地面检测范围（绿=着地 / 红=离地）
        private void OnDrawGizmosSelected()
        {
            // 地面检测范围（绿=着地 / 红=离地）
            if (groundCheck != null)
            {
                Gizmos.color = IsGrounded ? Color.green : Color.red;
                Gizmos.DrawWireSphere(groundCheck.position, groundCheckRadius);
            }

            // 抓取检测范围方框中心 = 角色位置 + (朝向×grabBoxOffset.x, grabBoxOffset.y)
            Vector3 grabCenter = transform.position
                + new Vector3(isFacingRight ? grabBoxOffset.x : -grabBoxOffset.x, grabBoxOffset.y, 0f);
            Gizmos.color = new Color(0.3f, 0.8f, 0.3f, 0.8f);
            Gizmos.DrawWireCube(grabCenter, grabBoxSize);
        }

        #endregion
    }
}
