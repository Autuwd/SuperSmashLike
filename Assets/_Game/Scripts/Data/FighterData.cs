using System.Collections.Generic;
using UnityEngine;

// ============================================================
// FighterData — 角色数据配置（ScriptableObject 资产）
// 职责：
//   1. 集中存储一个角色的所有属性（移动、攻击、视觉）
//   2. 通过 Unity Editor 创建资产文件，可配置不同角色
// 架构位置：Data 层（ScriptableObject 资产）
// 使用方式：
//   右键 → Create → SuperSmashLike → Fighter Data
//   创建后拖到 FighterController.fighterData 字段
//
// 【重点】AttackData 是 class（引用类型），不是 struct！
//   本资产里的 23 个 AttackData 槽位是"共享实例"，
//   任何要改数值的地方（如蓄力加成）必须先 CloneAttackData 深拷贝，
//   否则会永久污染本资产。
// ============================================================
namespace SuperSmashLike.Core
{
    [CreateAssetMenu(menuName = "SuperSmashLike/Fighter Data", fileName = "FD_NewFighter")]
    public class FighterData : ScriptableObject
    {
        #region 1. 身份

        [Header("Identity")]
        public string fighterName = "New Fighter";   // 角色显示名称
        public Sprite portraitIcon;                  // 角色头像（选人界面用）
        [Tooltip("开局按选人结果实例化的斗士预制体（Fighter_*）。null = 该角色无法生成")]
        public GameObject fighterPrefab;             // 【M6-D1】选人结果写入 GameSettings；开局由 FighterSpawnService 实例化

        #endregion

        #region 2. 移动参数

        [Header("Movement")]
        public float weight = 100f;          // 体重（越大越难被击飞，参与击飞公式）
        public float walkSpeed = 5f;         // 地面行走速度
        public float runSpeed = 8f;          // 地面冲刺速度（双击方向键触发）
        public float airSpeed = 6f;          // 空中水平速度
        public float jumpForce = 12f;        // 一段跳初速度
        // 【死字段】二段跳实际用 jumpForce * 0.85 硬编码（见 FighterController 起跳分支），此值不参与计算
        public float doubleJumpForce = 9f;
        public int jumpCount = 2;            // 可跳跃次数（大乱斗通常 2）
        // 【死字段·空中闪避未实现】工程内无 Dodge/Roll/Dash 任何实现，此值无读取点
        public int airDodgeCount = 1;
        public float fallSpeed = 8f;         // 下落速度上限
        public float fastFallSpeed = 15f;    // 速降速度（Fall 中按住 ↓ 时使用）

        #endregion

        #region 3. 视觉

        [Header("Visual")]
        public WeightClass weightClass = WeightClass.Medium;  // 体重分类（当前仅 Editor 显示用）
        public Color uiColor = Color.white;                   // UI 主题色

        // ============================================================
        // 【M17】皮肤与配色（选人界面 Q/E 切皮肤、确认后 ←/→ 切配色）
        // ------------------------------------------------------------
        // 【两级结构】
        //   皮肤 skin = **整套模型**级别的差异（如剑士默认是狗头造型，可换成兽人酋长）。
        //     每套皮肤有自己的斗士变体预制体（Visual 下挂不同 Synty 模型），
        //     各自的 Animator 仍共用同一份 avatar + 每角色控制器，动作语言一致。
        //   配色 palette = **同一模型换图集材质**。
        //     Synty PolygonFantasyRivals 官方提供 4 套调色板（FantasyRivals_01_A..D），
        //     六个角色的模型全部共用 01_A 这张图集 —— 换材质即换配色，
        //     是美术调过色的成品，比自己 tint 材质可靠得多。
        // 【为什么皮肤要"预制体"而不是"模型引用"】
        //   武器挂点、朝向、缩放在这些预制体里已经各自调好（见 PaladinSetupWizard 的做法：
        //   复制 Fighter_Knight 模板 → 换 Visual 下的模型 → 换武器 → 沿用 avatar）。
        //   若只存模型引用，运行时还要重算武器挂点，容易再次出现"弓横握"这类老问题。
        // ============================================================

        [System.Serializable]
        public class SkinEntry
        {
            [Tooltip("皮肤显示名，如「阿努比斯」")]
            public string skinName = "默认";

            [Tooltip("该皮肤的完整斗士变体预制体（Visual 下是该皮肤自己的模型）")]
            public GameObject skinPrefab;

            [Tooltip("该皮肤的卡片/信息框立绘（可选；留空则回退 portraitIcon）")]
            public Sprite skinPortrait;
        }

        [Header("Skins（[0] 应为默认皮肤）")]
        public List<SkinEntry> skins = new List<SkinEntry>();

        [Header("Palettes（换图集材质 = 换配色；留空则不换色）")]
        public List<Material> palettes = new List<Material>();

        /// <summary>
        /// 按索引取皮肤预制体；越界或该项为空时回退 <see cref="fighterPrefab"/>。
        /// 【为什么兜底】选人界面会按 skins.Count 循环，但赛事强制阵容、旧存档等
        ///   可能带着越界的 skinIndex 进来 —— 回退保证永远能生成出斗士。
        /// </summary>
        public GameObject GetSkinPrefab(int skinIndex)
        {
            if (skins != null && skinIndex >= 0 && skinIndex < skins.Count)
            {
                var e = skins[skinIndex];
                if (e != null && e.skinPrefab != null) return e.skinPrefab;
            }
            return fighterPrefab;
        }

        /// <summary>按索引取皮肤显示名（越界回退「默认」）。</summary>
        public string GetSkinName(int skinIndex)
        {
            if (skins != null && skinIndex >= 0 && skinIndex < skins.Count)
            {
                var e = skins[skinIndex];
                if (e != null && !string.IsNullOrEmpty(e.skinName)) return e.skinName;
            }
            return "默认";
        }

        /// <summary>按索引取立绘（越界回退 portraitIcon）。</summary>
        public Sprite GetSkinPortrait(int skinIndex)
        {
            if (skins != null && skinIndex >= 0 && skinIndex < skins.Count)
            {
                var e = skins[skinIndex];
                if (e != null && e.skinPortrait != null) return e.skinPortrait;
            }
            return portraitIcon;
        }

        /// <summary>皮肤套数（至少 1，保证界面不会除零）。</summary>
        public int SkinCount => (skins != null && skins.Count > 0) ? skins.Count : 1;

        /// <summary>配色套数（0 = 不换配色）。</summary>
        public int PaletteCount => palettes != null ? palettes.Count : 0;

        /// <summary>按索引取配色材质（越界回退 null = 不改材质）。</summary>
        public Material GetPalette(int paletteIndex)
        {
            if (palettes != null && paletteIndex >= 0 && paletteIndex < palettes.Count)
                return palettes[paletteIndex];
            return null;
        }

        #endregion

        #region 3.5 防御（护盾）

        // 【M6-D2】破盾额度是全局机制（GameSettings.shieldMaxHP），"盾有多耐打"则是角色属性：
        //   Paladin（圣骑士）盾耐略高 = 它的防御特色；其余角色保持 1.0 → 行为与本字段出现前完全一致。
        // 【注意】改这里必须同步 FighterController.ResolveMaxShieldHP 与 ShieldVisual 的比例基准，
        //   否则护盾 UI 的"满盾"基准会对不上（盾环永远填不满 / 提前耗尽）。
        [Header("Defense")]
        [Tooltip("护盾耐久倍率（× GameSettings.shieldMaxHP）。1=标准；圣骑士 1.35=盾耐略高")]
        public float shieldMaxHPMultiplier = 1f;

        #endregion

        #region 3.6 AI 定位（【M6-D5 补】）

        // 【M6-D5 补】AI 定位与"招式带不带弹道"【解耦】。
        // 【背景】此前 AI 用"specialNeutral/specialSide 带不带 projectilePrefab"反推远近，
        //   但 M6 六个角色的特殊技【全部】带弹道 → 六个角色【全被判为远程】，
        //   AI 一律在 4.5 距离放风筝、从不贴身 → D2-⑤ 的
        //   "Archer 远程 / Barbarian 近战"差异化整体失效（数据无法表达设计意图）。
        // 【约定】CPU 只认本字段；"哪一招是投射物"仍由 projectilePrefab 判定
        //   （必须与引擎的投射物分支同判据），但【仅对 Ranged 定位生效】。
        // 【注意】本字段只影响 CPU 行为，不影响玩家手动操作该角色。
        [Header("AI")]
        [Tooltip("AI 定位：Melee=CPU 主动贴身近战；Ranged=CPU 保持距离放风筝")]
        public AIArchetype aiArchetype = AIArchetype.Melee;

        #endregion

        #region 3.7 AI 调参档（【M6-D5 预留】按角色差异化）

        // 【M6-D5 预留】按角色的 AI 调参倍率：与难度档【相乘】叠加 = "角色性格 × 玩家难度"。
        // 【设计】难度档（CPUPlayer.Profiles）表达"玩家选多难"；本调参档表达"这个角色什么性格"。
        //   相乘后：简单档的 Barbarian 依然迟钝，但相对同档 Knight 更爱出手 —— 两条轴互不污染。
        // 【量级约定】1.0 = 不改动（默认）；0.5 = 减半；2.0 = 翻倍。
        //   chance 类字段乘后钳制 [0,1]；时间类字段钳制下限 0.05s（防填 0 变成每帧决策）。
        // 【注意】框架默认全 1.0 = 六角色零差异，行为与引入本字段前【完全一致】；
        //   差异化数值待角色设计定稿后逐角色填入（本字段只提供"可配置"能力）。
        [Header("AI Tuning（可选 · 留默认 = 无差异）")]
        public AITuning aiTuning = new AITuning();

        [System.Serializable]
        public class AITuning
        {
            [Tooltip("反应延迟倍率：<1 更敏锐 / >1 更迟钝")] public float decisionIntervalMul = 1f;
            [Tooltip("出招间隙倍率：<1 更激进 / >1 更克制")] public float attackCooldownMul = 1f;
            [Tooltip("攻击欲望倍率")] public float strikeChanceMul = 1f;
            [Tooltip("防御倾向倍率")] public float guardChanceMul = 1f;
            [Tooltip("闪避概率倍率")] public float evadeChanceMul = 1f;
            [Tooltip("追击概率倍率")] public float chaseChanceMul = 1f;
            [Tooltip("绕后概率倍率")] public float flankChanceMul = 1f;
            [Tooltip("压制概率倍率")] public float pressureChanceMul = 1f;
            [Tooltip("择时读招倍率")] public float punishChanceMul = 1f;
            [Tooltip("终结倾向倍率")] public float finisherBiasMul = 1f;
        }

        #endregion

        #region 4. 攻击配置

        // 大乱斗攻击体系：
        //   地面: Jab(轻击3段) / Tilt(强攻击3方向) / Smash(蓄力攻击3方向)
        //   空中: Neutral / Forward / Back / Up / Down Air
        //   必杀: Neutral / Side / Up / Down B
        //   抓投: Grab / Throw 4 Direction
        [Header("Attack Data")]
        public AttackData jab1;              // 地面轻击第1段
        public AttackData jab2;              // 地面轻击第2段（连段）
        public AttackData jab3;              // 地面轻击第3段（终结）
        public AttackData tiltSide;          // 横强攻击
        public AttackData tiltUp;            // 上强攻击
        public AttackData tiltDown;          // 下强攻击（地面时附带小跳）
        public AttackData smashSide;         // 横蓄力攻击
        public AttackData smashUp;           // 上蓄力攻击
        public AttackData smashDown;         // 下蓄力攻击
        public AttackData aerialNeutral;     // 空中普通攻击（空N）
        public AttackData aerialForward;     // 空中前向攻击（空前）
        public AttackData aerialBack;        // 空中后向攻击（空后）
        public AttackData aerialUp;          // 空中上向攻击（空上）
        public AttackData aerialDown;        // 空中下向攻击（空下）
        public AttackData specialNeutral;    // 必杀技（不推方向）
        public AttackData specialSide;       // 横必杀技
        public AttackData specialUp;         // 上必杀技
        public AttackData specialDown;       // 下必杀技
        public AttackData grab;              // 抓取
        public AttackData throwForward;      // 前投
        public AttackData throwBack;         // 后投
        public AttackData throwUp;           // 上投
        public AttackData throwDown;         // 下投

        #endregion

        [System.Serializable]
        public class MoveListEntry
        {
            public string name; 
            public string input; 
            public float damage;
            public int startupF, activeF, recoveryF;
            public string description;
            public Sprite icon;
            public MoveCategory category;   // 所属 Tab
        }

        public List<MoveListEntry> GetMoveEntries()
        {
            var list = new List<MoveListEntry>();
            AddEntry(list, jab1, MoveCategory.Jab); AddEntry(list, jab2, MoveCategory.Jab); AddEntry(list, jab3, MoveCategory.Jab);
            AddEntry(list, tiltSide, MoveCategory.Tilt); AddEntry(list, tiltUp, MoveCategory.Tilt); AddEntry(list, tiltDown, MoveCategory.Tilt);
            AddEntry(list, smashSide, MoveCategory.Smash); AddEntry(list, smashUp, MoveCategory.Smash); AddEntry(list, smashDown, MoveCategory.Smash);
            AddEntry(list, aerialNeutral, MoveCategory.Aerial); AddEntry(list, aerialForward, MoveCategory.Aerial);
            AddEntry(list, aerialBack, MoveCategory.Aerial); AddEntry(list, aerialUp, MoveCategory.Aerial); AddEntry(list, aerialDown, MoveCategory.Aerial);
            AddEntry(list, specialNeutral, MoveCategory.Special); AddEntry(list, specialSide, MoveCategory.Special);
            AddEntry(list, specialUp, MoveCategory.Special); AddEntry(list, specialDown, MoveCategory.Special);
            AddEntry(list, grab, MoveCategory.Grab);
            AddEntry(list, throwForward, MoveCategory.Grab); AddEntry(list, throwBack, MoveCategory.Grab);
            AddEntry(list, throwUp, MoveCategory.Grab); AddEntry(list, throwDown, MoveCategory.Grab);
            return list;
        }

        private void AddEntry(List<MoveListEntry> list, AttackData ad, MoveCategory cat)
        {
            if (ad == null) return;                    // 未配置槽位直接跳过
            list.Add(new MoveListEntry
            {
                name = string.IsNullOrEmpty(ad.attackName) ? "(未命名)" : ad.attackName,
                input = ad.inputCommand,
                damage = ad.damage,
                startupF = Mathf.RoundToInt(ad.startupTime * 60f),   // 秒→帧（1/60s）
                activeF = Mathf.RoundToInt(ad.activeTime * 60f),
                recoveryF = Mathf.RoundToInt(ad.recoveryTime * 60f),
                // 【注意】必须 Trim：资产里 description 偶尔带着制表符/空格（模板抄写残留），
                // 直接显示会让这一行比别的行多一点缩进，看起来像"凭空多了个空格"
                description = (ad.description ?? string.Empty).Trim(),
                icon = ad.moveIcon,                     // 招式图标（对应 AttackData.moveIcon）
                category = cat                          // 新增
            });
        }
    }

    // 出招表分类（决定条目显示在哪个 Tab）
    public enum MoveCategory
    {
        Jab,        // 轻击
        Tilt,       // 强击
        Smash,      // 蓄力
        Aerial,     // 空中
        Special,    // 必杀
        Grab,       // 抓投（含 4 方向投）
        Throw,      // 投（如需与抓分开；前 6 个已够用可不加）
    }

    // 体重分类（当前只用于 Editor 显示，未参与逻辑）
    public enum WeightClass
    {
        Light,       // 轻量级
        Medium,      // 中量级
        Heavy,       // 重量级
        SuperHeavy,  // 超重量级
    }

    // AI 定位（【M6-D5 补】决定 CPU 是贴身近战还是保持距离放风筝）
    // 【重点】必须与"招式带不带弹道"解耦：M6 六个角色的特殊技全都挂了弹道，
    //   若用弹道反推，六个角色会被【全部判成远程】，远近差异化直接失效。
    public enum AIArchetype
    {
        Melee,   // 近战：CPU 主动贴上去打
        Ranged,  // 远程：CPU 维持距离放风筝
    }

    // ============================================================
    // AttackData — 单个攻击动作的数据（内嵌可序列化类）
    // 职责：存储一次攻击的全部参数（伤害/击飞/时间/特效/判定框）
    // 【重点】是 class（引用类型），改数值前必须深拷贝（见 FighterController.CloneAttackData）
    // 【注意】新增字段时，FighterController.CloneAttackData 必须同步补充，否则克隆会丢字段
    // ============================================================
    [System.Serializable]
    public class AttackData
    {
        #region 动画

        [Header("Animation")]
        public int animIndex;                 // 动画索引 → 写进 Animator 的 AttackType 参数

        #endregion

        #region 伤害

        [Header("Damage")]
        public string attackName = "Attack";  // 攻击名称（根运动白名单按它匹配）
        public float damage = 5f;             // 伤害值（百分比）
        public float shieldDamage = 3f;       // 对护盾的伤害

        #endregion

        #region 击飞

        [Header("Knockback")]
        public float knockbackAngle = 45f;     // 击飞角度（0=水平, 90=垂直）
        // 【量级】这两个默认值已按 Smash 惯例缩放过（旧版 30/50 会让 kbSpeed 达 100+，
        //   硬直映射全线封顶）。改默认值前先看 DamageSystem.CalculateHitstun 的
        //   breakSpeed/maxSpeed，那两个常量是按当前量级标定的。
        public float knockbackBase = 8.4f;     // 基础击飞值
        public float knockbackGrowth = 5f;     // 击飞成长率（伤害越高影响越大）
        public float hitstunOverride = -1f;    // 手动指定硬直秒数（<0 = 按公式算）

        #endregion

        #region 时间（秒）

        [Header("Timing (seconds)")]
        public float startupTime = 0.1f;       // 前摇（按键到判定出现）
        public float activeTime = 0.1f;        // 判定持续时间
        public float recoveryTime = 0.2f;      // 后摇（判定结束到可行动）

        #endregion

        #region 打击感

        [Header("Hitstop")]
        public float hitstopDuration = 0.05f;  // 命中时的时间暂停时长（× GameSettings.hitstopScale）

        #endregion

        #region 取消窗口（AttackData 字段）

        // 【现状·2026-11-28 全量核对】
        //   canSpecialCancel  = 【已生效】：FighterController.IsInSpecialCancelWindow() 读取
        //                       （L2490），决定"攻击中能否被必杀技取消"（L1102 真判定路径）
        //   cancelIntoAttacks = 【死字段】：只在 CloneAttackData 被复制，全程无逻辑读取
        //   canJumpCancel     = 【死字段】：同上，"攻击中跳跃取消"从未实现
        // 【要做跳跃取消】在 FighterController 的 TryJump 入口加一道：
        //   若 isAttacking && attackData != null && attackData.canJumpCancel
        //   && IsInComboWindow() → 先清理攻击态（关判定框/清连段）再放行跳跃
        [Header("Cancel")]
        public string[] cancelIntoAttacks;     // 【死字段】可取消进入的下一个攻击
        public bool canJumpCancel;             // 【死字段】是否可跳跃取消
        public bool canSpecialCancel;          // 【已生效】是否可必杀技取消

        #endregion

        #region 表现

        [Header("Visual")]
        public GameObject hitEffectPrefab;     // 命中特效预制体
        [Tooltip("M14·像素特效 id（如 fire_fireball）。非空则优先播放像素特效，空则回退 3D 粒子")]
        public string pixelFxId = "";
        [Tooltip("M14·施法/起手时在角色位置播放的像素特效 id（可选）")]
        public string pixelFxCastId = "";
        // 【已生效】命中音：Hitbox L153 优先读它；未配则回落按伤害分级（重/中/轻）
        public AudioClip hitSound;

        #endregion

        #region 投射物（特殊攻击用）

        [Header("Projectile")]
        public GameObject projectilePrefab;      // 弹种预制体（null = 不是投射物招）
        public Vector2 projectileSpawnOffset;    // 出生点偏移（x 按朝向翻转；y 相对角色脚底）
        public float projectileSpeed = 12f;      // 弹速（覆盖预制体默认值）
        [Tooltip("M14·射程（世界单位）。> 0 时弹体飞到这个距离就消失；0 = 用预制体原 lifeTime（不限射程）")]
        public float projectileRange = 0f;       // 射程（0 = 不限）

        [Tooltip("M15·发射角度（度）。0=水平；+90=朝上；-90=朝下。上/下方向普攻靠它区分弹道")]
        public float projectileAngle = 0f;       // 发射角度（度，随朝向镜像）

        // 【做什么】把这一招的【普通攻击】也改成远程：动画事件 Activate 到的瞬间发射一发弹，
        //   而不是打开近战判定框（射手放箭、法师放法术）。
        // 【为什么】射手/法师的轻击原本共用剑系的近战挥砍，与职业完全不符；
        //   引擎侧只有必杀分支会生成投射物，普通技没有远程通路。
        // 【注意】必须同时配好 projectilePrefab，否则本字段无意义（回退为近战）。
        public bool rangedAttack;

        [Header("Special Up (瞬移位移)")]
        // 【做什么】上B瞬移的垂直位移，单位/秒无关，直接是位移量
        // 【为什么·M11-6】此前 FighterController.specialUpDistance 是【全局常量 12f】，
        //   六个角色的上B位移完全一致，角色差异化无从表达。
        //   移进 AttackData 后每角色可配自己的瞬移高度：
        //   法师机动型可 16f（高跳逃生）、圣骑士 10f（厚重）、盗贼 9f（低但快）。
        // 【注意】<= 0 时回退到 FighterController 的旧默认值 12f，保证老数据行为不变。
        public float specialUpDistance = 12f;

        [Header("Special Kind (必杀技语义分流)")]
        // 【做什么】决定这条必杀技走哪条执行分支
        // 【为什么·M11-7】此前 TrySpecial 只有两条路：投射物 OR 上B瞬移。
        //   结果 Knight/Paladin/Rogue 三个剑系近战角色也在扔投射物，
        //   与"近战"定位自相矛盾，六个角色的必杀体验几乎一样。
        // 【兼容】默认 LegacyAuto = 沿用旧判定（有 projectilePrefab 就投弹、specialUp 就瞬移），
        //   因此所有现有资产在不改写本字段前行为完全不变。
        public SpecialKind specialKind = SpecialKind.LegacyAuto;

        // 【做什么】蓄力型必杀的伤害/击飞上限倍率（按住越久越强，1.0 = 不增强）
        // 【仅当】specialKind == Charge 时读取
        public float chargeMaxMultiplier = 2f;

        // 【做什么】反射型必杀：能否把飞来的投射物弹回去
        // 【仅当】specialKind == Reflect 时读取（判定发生在 Projectile 命中自身时）
        public bool canReflectProjectiles;

        // 【做什么】突进型必杀的水平冲刺速度（0 = 不冲刺）
        // 【仅当】specialKind == Dash 时读取
        public float dashSpeed = 12f;

        #endregion

        #region 判定框

        [Header("Hitbox")]
        public Vector2 hitboxOffset;   // 判定框偏移（x 会按朝向翻转）
        public Vector2 hitboxSize;     // 判定框大小（为 0 时攻击无判定，工具会告警）

        // 【做什么】特效的播放锚点（相对角色根，x 会按朝向翻转）
        // 【为什么单独一个字段】hitboxOffset 是"打击范围"的中心，特效锚点是"视觉爆发点"，
        //   两者语义不同：判地技的判定框要压到地面（y 很小），但特效如果也按 y 落，
        //   就会整块特效埋在土里看不见。分开之后各自独立可调，不用互相迁就。
        // 【留空约定】默认 (0,0) 时回退用 hitboxOffset，保持旧行为，不需要批量改数据。
        [Tooltip("特效锚点（相对角色根，x 随朝向翻转）。留 (0,0) 则回退用 hitboxOffset")]
        public Vector2 fxAnchor;

        [Tooltip("特效锚点是否启用（关掉则用 hitboxOffset）")]
        public bool useFxAnchor = false;

        #endregion

        [Header("Move List")]
        public string inputCommand = "";   // 输入指令："A" / "←/→ + A" / "↑ + A（蓄力）"...
        public string description = "";    // 招式一句话说明（选填）
        public Sprite moveIcon;      // 招式图标（选填，null 则条目不显示图）

        // 总持续时间（前摇 + 判定 + 后摇）
        public float TotalDuration => startupTime + activeTime + recoveryTime;
    }

    // ============================================================
    // SpecialKind — 必杀技的语义类型（决定 FighterController.TrySpecial 走哪条分支）
    // 【设计】用"语义类型"而不是"角色名"分流：新增角色只需配字段，不用改引擎。
    // ============================================================
    public enum SpecialKind
    {
        LegacyAuto = 0,   // 旧行为：有 projectilePrefab 就投弹、specialUp 就瞬移（默认，保证兼容）
        Projectile = 1,   // 强制投射物（即使 projectilePrefab 判断意外失败也走投弹）
        MeleeHitbox = 2,  // 近战判定：不投弹，直接激活自身 Hitbox（剑士/骑士系）
        Charge = 3,       // 蓄力释放：按住越久伤害/击飞越高（野蛮人/法师）
        Reflect = 4,      // 反射型：可把投射物弹回（圣骑士盾反）
        Dash = 5,         // 突进型：向前冲刺 + 近战判定（游侠/刺客）
    }
}
