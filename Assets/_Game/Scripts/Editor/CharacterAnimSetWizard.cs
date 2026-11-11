#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// ============================================================
// CharacterAnimSetWizard — 角色专属战斗动画生成器
// 职责：
//   给 6 个角色各生成一套专属的普通攻击 / 必杀技动画，并落地成
//   每个角色独立的一份 AnimatorOverrideController。
//
// 【为什么必须重定时长】
//   判定框开/关完全由动画事件（Activate / Deactivate / AttackFinished）驱动，
//   见 HitboxEventRelay。若直接换成 Synty 的 2 秒长剪辑并且不补事件，
//   攻击会变成"只有动作、没有判定"的哑弹。
//   因此本工具把源剪辑的曲线时间轴整体缩放到该招式当前的总时长，
//   再把三个事件按 AttackData 的 startup / active 比例打回同样的相对位置，
//   从而做到"只换外观、不改手感"——帧数表一个数都不动。
//
// 架构位置：Editor 层
// 使用方式：菜单 Tools → SuperSmashLike → 角色专属战斗动画
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class CharacterAnimSetWizard
    {
        #region 1. 配置

        private const string BaseControllerPath = "Assets/_Game/Animations/Animator/FighterAnimator.controller";
        private const string ClipOutRoot = "Assets/_Game/Animations/Clips/CharSet";
        private const string OvOutDir = "Assets/_Game/Animations/Animator";
        private const string PrefabDir = "Assets/_Game/Prefabs/Fighters";
        private const string SyntyRoot = "Assets/Synty/AnimationSwordCombat/Animations/Polygon/Attack";
        /// <summary>外部补充动画库（Quaternius Universal Animation Library, CC0）</summary>
        private const string ExternalLibPath = "Assets/External/QuaterniusUAL/UAL1_Standard.fbx";

        /// <summary>Mixamo 单体动画库（弓术 / 法术专用），每个 FBX 一条动作，按文件名索引</summary>
        private const string MixamoDir = "Assets/External/Mixamo";

        // 事件名必须与 HitboxEventRelay 的方法名一致
        private const string EvActivate = "Activate";
        private const string EvDeactivate = "Deactivate";
        private const string EvFinished = "AttackFinished";

        // 曲线重采样的时间网格（秒）。1/30 = 两帧一点，足够表现动作又不至于让 .anim 膨胀
        private const float ResampleStep = 1f / 30f;
        // 常量曲线剔除阈值：人体骨骼大部分肌肉曲线在单招里是不动的，留着纯占体积
        private const float ConstantEps = 0.002f;
        /// <summary>共线抽稀容差：中间关键帧偏离左右邻点连线的允许误差</summary>
        private const float LinearEps = 0.010f;
        /// <summary>源剪辑最多允许被压缩的倍数；超过就把源裁到末尾窗口，避免出现残影级快放</summary>
        private const float MaxSpeedup = 3f;

        /// <summary>一个角色的动画档案</summary>
        private class Profile
        {
            public string Name;                       // 角色名（FD_ 之后的部分）
            public Dictionary<string, string> Slots;  // 招式槽位 → Synty 剪辑文件名（不含扩展名）
        }

        // ---- 槽位 → Animator 状态名 ----
        private static readonly Dictionary<string, string> SlotStates = new Dictionary<string, string>
        {
            { "jab1",         "Attack_Jab1" },
            { "jab2",         "Attack_Jab2" },
            { "jab3",         "Attack_Jab3" },
            { "tiltSide",     "Attack_TiltSide" },
            { "tiltUp",       "Attack_TiltUp" },
            { "tiltDown",     "Attack_TiltDown" },
            { "aerialNeutral","Attack_AirN" },
            { "aerialForward","Attack_AirF" },
            { "aerialBack",   "Attack_AirB" },
            { "aerialUp",     "Attack_AirU" },
            { "aerialDown",   "Attack_AirD" },
            { "smashSide",    "Attack_SmashSide" },
            { "smashUp",      "Attack_SmashUp" },
            { "smashDown",    "Attack_SmashDown" },
            { "specialNeutral","Attack_SpecialN" },
            { "specialSide",  "Attack_SpecialS" },
            { "specialUp",    "Attack_SpecialU" },
            { "specialDown",  "Attack_SpecialD" },

            // ---- M14 投技五槽 ----
            // 【注意】grab 走的是 Base 层的 `Grab` 状态（由 State=10 驱动），
            //   不在 Action 层，所以状态名不带 Attack_ 前缀，也不能靠 AttackType 触发。
            //   AttackData.grab 的 animIndex=60 是死字段（Controller 里没有对应状态），
            //   改 grab 动画只能改 Base 层的 Grab 状态 motion。
            { "grab",         "Grab" },
            { "throwForward", "Attack_ThrowF" },
            { "throwBack",    "Attack_ThrowB" },
            { "throwUp",      "Attack_ThrowU" },
            { "throwDown",    "Attack_ThrowD" },
        };

        // ---- 6 个角色的动画选型（按职业定型，不只换必杀，普通技也分开）----
        // 设计原则：四个"职业动作语言"必须一眼能分辨，而不是同一套剑术换个颜色。
        //   Knight    单手剑·均衡连段     —— Light 系连斩 + Heavy 系收尾
        //   Barbarian 重武器·大开大合     —— Quaternius 双手大挥 + Synty Heavy 系
        //   Rogue     拳匕快攻             —— Light 快刺 + 拳击（Punch_Jab/Cross）
        //   Paladin   盾反铁手             —— Synty Parry 全家桶（推、撞、砸、破防）
        //   Archer    持弓近战             —— 拳击推开 + 反手一箭（Mixamo 拉弓）
        //   Mage      法杖与法术           —— 拳杖敲击 + 法术弹/吟唱（Mixamo + UAL Spell）
        // ---- 投技五槽（M14 统一）----
        // 【为什么要单独给】此前五个槽位分别是 Base 层 `Grab` + 四个方向全是 `Throw.anim`，
        //   玩家完全看不出方向差异。M14 下载了 5 个专用 Mixamo 动作，这里统一挂上。
        // 【grab 特殊】走 Base 层 `Grab` 状态，不参与 AttackType 触发，但同样用 BuildClip
        //   压时间轴重打事件，保持一致。
        private static Dictionary<string, string> ThrowSlots()
        {
            return new Dictionary<string, string>
            {
                { "grab",         "MIX_Throw_ChokeLift" },      // 单手掐举
                { "throwForward", "MIX_Throw_Forward" },        // 标准前抛
                { "throwBack",    "MIX_Throw_OverShoulder" },   // 过肩摔
                { "throwUp",      "MIX_Throw_LiftUp" },         // 双手上举
                { "throwDown",    "MIX_Throw_GrabSlam" },       // 抓取砸地
            };
        }

        /// <summary>把投技五槽合并进角色档案（原地修改）</summary>
        private static Dictionary<string, string> WithThrows(Dictionary<string, string> slots)
        {
            foreach (var kv in ThrowSlots()) slots[kv.Key] = kv.Value;
            return slots;
        }

        private static List<Profile> BuildProfiles()
        {
            return new List<Profile>
            {
                new Profile { Name = "Knight", Slots = WithThrows(new Dictionary<string, string>
                {
                    { "jab1", "A_Attack_LightCombo01A_Sword" },
                    { "jab2", "A_Attack_LightCombo01B_Sword" },
                    { "jab3", "A_Attack_LightCombo01C_Sword" },
                    { "tiltSide", "A_Attack_LightFencing01_Sword" },
                    { "tiltUp", "A_Attack_LightLeaping01_Sword" },
                    { "tiltDown", "A_Attack_LightCombo01A_ReturnToIdle_Sword" },  // 下段斩：收势回身
                    { "smashSide", "A_Attack_HeavyCombo01A_Sword" },
                    { "smashUp", "A_Attack_HeavyFlourish01_Sword" },               // 上挑
                    { "smashDown", "A_Attack_HeavyCombo01C_Sword" },               // 下劈
                    { "aerialNeutral", "A_Attack_LightLeaping01_Sword" },
                    { "aerialForward", "A_Attack_LightCombo01B_Sword" },
                    { "aerialBack", "A_Attack_LightCombo01C_Sword" },
                    { "aerialUp", "A_Attack_HeavyCombo01B_Sword" },
                    { "aerialDown", "A_Attack_LightFencing01_Sword" },
                    // 【重要·槽位归属】4 个必杀槽由 SpecialAnimWizard.RemapSpecials() 独占管理，
                    //   这里刻意不写 —— 否则本向导跑一次就会把 24 必杀动画全部覆盖回 Synty 动作，
                    //   把 M14 的 Mixamo 必杀重排成果冲掉。
                })},

                new Profile { Name = "Barbarian", Slots = WithThrows(new Dictionary<string, string>
                {
                    { "jab1", "A_Attack_HeavyCombo01A_Sword" },
                    { "jab2", "A_Attack_HeavyCombo01B_Sword" },
                    { "jab3", "A_Attack_HeavyCombo01C_Sword" },
                    { "tiltSide", "A_Attack_HeavyFlourish01_Sword" },
                    { "tiltUp", "A_Attack_HeavyCombo01B_Sword" },
                    // 【M14】地裂踏用新下载的单脚重踏，替换原先的 HeavyStab（突刺语义不符）
                    { "tiltDown", "MIX_Barbarian_GroundStomp" },
                    { "smashSide", "Sword_Attack_RM" },
                    { "smashUp", "A_Attack_HeavyFlourish01_Sword" },
                    { "smashDown", "A_Attack_HeavyCombo01C_ReturnToIdle_Sword" },
                    { "aerialNeutral", "A_Attack_HeavyCombo01A_Sword" },
                    { "aerialForward", "Sword_Attack_RM" },
                    { "aerialBack", "A_Attack_HeavyCombo01B_Sword" },
                    { "aerialUp", "A_Attack_HeavyFlourish01_Sword" },
                    { "aerialDown", "A_Attack_HeavyStab01_Sword" },
                    // 4 个必杀槽由 SpecialAnimWizard 管理，这里不写（见 Knight 段说明）
                })},

                // 游侠：匕首专用动作（Mixamo 双匕突刺 + 翻滚 + 突进），不再借用剑术挥砍。
                new Profile { Name = "Rogue", Slots = WithThrows(new Dictionary<string, string>
                {
                    { "jab1", "MIX_Rogue_DaggerStab" },                          // 双匕突刺
                    { "jab2", "A_Attack_LightFencing01_Sword" },                 // 快刺追击
                    { "jab3", "A_Attack_LightCombo01B_Sword" },                  // 收手一抖（0.13s 极快）
                    { "tiltSide", "A_Attack_LightCombo01C_Sword" },              // 侧向横抹
                    { "tiltUp", "A_Attack_LightCombo01A_Sword" },                // 挑刺
                    // 毒匕：低身下压刺，用低攻动作替换原先与 jab1 重复的 DaggerStab
                    { "tiltDown", "MIX_Paladin_LowAttack" },
                    { "smashSide", "MIX_Rogue_LungingStab" },                    // 蓄力突刺
                    { "smashUp", "A_Attack_LightLeaping01_Sword" },
                    { "smashDown", "A_Attack_LightCombo01C_ReturnToIdle_Sword" },
                    { "aerialNeutral", "MIX_Rogue_Roll" },                       // 空中翻滚
                    { "aerialForward", "MIX_Rogue_LungingStab" },
                    { "aerialBack", "MIX_DiveRoll" },                            // 后跃翻
                    { "aerialUp", "A_Attack_LightLeaping01_ReturnToIdle_Sword" },
                    { "aerialDown", "MIX_Rogue_DaggerStab" },
                    { "specialNeutral", "MIX_Rogue_DaggerStab" },                // 影袭连刺
                    { "specialSide", "MIX_Rogue_LungingStab" },                  // 瞬影突进（新下载）
                    { "specialUp", "MIX_BigFrontFlip" },                         // 影步连闪（空翻位移）
                    { "specialDown", "MIX_DiveRoll" },                           // 毒刃落（俯冲下扎）
                })},

                // 圣骑士：剑盾一体的专用动作（Mixamo 剑盾套），举盾/挡击/重斩/剑柄近战各归其位。
                //   此前用的是 Synty 的 Parry 系列（偏"击剑竞技"），缺盾牌参与感；
                //   现在轻击=剑柄近战、强击=高位/低位斩、蓄力=重斩与连斩、必杀=举盾挡击。
                new Profile { Name = "Paladin", Slots = WithThrows(new Dictionary<string, string>
                {
                    { "jab1", "MIX_Paladin_HiltMelee" },         // 剑柄近战
                    { "jab2", "MIX_Paladin_HighAttack" },        // 高位斩
                    { "jab3", "MIX_Paladin_SlashCombo" },        // 连斩
                    { "tiltSide", "MIX_Paladin_HighAttack" },
                    { "tiltUp", "A_Parry_R_Sword" },
                    { "tiltDown", "MIX_Paladin_LowAttack" },     // 盾压
                    { "smashSide", "MIX_Paladin_PowerSlash" },   // 重斩
                    { "smashUp", "MIX_Paladin_SlashCombo" },
                    { "smashDown", "MIX_Paladin_LowAttack" },
                    { "aerialNeutral", "MIX_Paladin_HiltMelee" },
                    { "aerialForward", "MIX_Paladin_HighAttack" },
                    { "aerialBack", "A_Parry_L_Sword" },
                    { "aerialUp", "MIX_Paladin_SlashCombo" },
                    { "aerialDown", "MIX_Paladin_LowAttack" },
                    // 【M14】圣光裁决改用新下载的"双手上举引光"，替换原先的举盾待机
                    { "specialNeutral", "MIX_Paladin_HolyJudgment" },
                    // 【M14】盾反冲击改用新下载的剑盾高位攻击（带盾前冲），替换 BlockImpact（纯挡）
                    { "specialSide", "MIX_Paladin_ShieldBash" },
                    { "specialUp", "A_Parry_R_Sword" },
                    { "specialDown", "MIX_Paladin_ShieldBlockIdle" },  // 守护领域：举盾立领域
                })},

                // 射手：全部改用 Mixamo 的弓术专用动作（此前只有必杀是弓、普通技在用剑）。
                // 【M15】14 个槽位全部用不同源素材 —— 之前 jab1/jab3 同 Punch、jab2/tiltDown/aerialDown
                //   同 Kick、tiltSide/smashDown/aerialNeutral 同 DrawArrow，实机看起来"上下左右一模一样"。
                //   现在 14 槽 14 个不同源，并借用通用/其他角色动作补足。
                new Profile { Name = "Archer", Slots = WithThrows(new Dictionary<string, string>
                {
                    { "jab1", "MIX_Archer_BowMeleePunch" },      // 持弓拳击
                    { "jab2", "MIX_Bow_FireArrow" },             // 快速速射（0.70s 最贴快攻节奏）
                    { "jab3", "MIX_Archer_BowMeleeKick" },       // 持弓踢击收尾
                    { "tiltSide", "MIX_Archer_DrawArrow" },      // 拉弓
                    { "tiltUp", "MIX_Bow_AimIdle" },             // 举起瞄准
                    // 【M14】箭雨踏计划射程 4，动作要有"低身踩地"感 → 改为真正的踩地动作
                    { "tiltDown", "MIX_Barbarian_GroundStomp" },
                    { "smashSide", "MIX_Archer_Powershot" },     // 蓄力弓
                    { "smashUp", "MIX_Bow_Powershot" },          // 高位蓄力
                    { "smashDown", "MIX_Archer_ShootArrow" },    // 全力放箭（5s 源，自动裁中段）
                    { "aerialNeutral", "MIX_Archer_AimingIdle" },
                    { "aerialForward", "MIX_Bow_ShootArrow" },
                    { "aerialBack", "MIX_DiveRoll" },            // 后翻拉开距离
                    { "aerialUp", "MIX_Paladin_HighAttack" },    // 高举蓄势仰射
                    { "aerialDown", "MIX_Barbarian_HardLanding" },// 下砸落地
                    // 4 个必杀槽由 SpecialAnimWizard 管理，这里不写
                })},

                // 法师：普通技=持杖近战（杖击）与快速法术，必杀=Mixamo 双手施法全流程。
                // 【M15】14 槽全部不同源 —— 之前 VoidDevour 用了 3 次（tiltDown/smashDown/aerialDown）、
                //   OneHand/CastSweep/CastSustained/CastUpward 各 2 次，实机观感"每一招都一样"。
                new Profile { Name = "Mage", Slots = WithThrows(new Dictionary<string, string>
                {
                    { "jab1", "MIX_Mage_CastTwoHandFwd" },       // 抵近双手前推
                    { "jab2", "MIX_Spell_CastOneHand" },         // 单手快施
                    { "jab3", "MIX_Spell_CastForward" },         // 前推收势
                    { "tiltSide", "MIX_Spell_CastSweep" },       // 侧向横扫
                    { "tiltUp", "MIX_Mage_CastUpwardPull" },     // 上挑施法
                    { "tiltDown", "MIX_Mage_VoidDevour" },       // 朝地施法
                    { "smashSide", "MIX_Mage_CastSustained" },   // 持续引导
                    { "smashUp", "MIX_Spell_CastUpward" },       // 魔法上举
                    { "smashDown", "MIX_HardFloorStomp" },       // 震地重击
                    { "aerialNeutral", "MIX_BigFrontFlip" },     // 空中翻腾施法
                    { "aerialForward", "MIX_DiveRoll" },         // 前扑
                    { "aerialBack", "MIX_Rogue_Roll" },          // 后滚
                    { "aerialUp", "MIX_Paladin_HolyJudgment" },  // 举双手向上
                    { "aerialDown", "MIX_HellSlammer" },         // 重砸落地
                    // 4 个必杀槽由 SpecialAnimWizard 管理，这里不写
                })},
            };
        }

        #endregion

        #region 2. 菜单入口

        [MenuItem("Tools/SuperSmashLike/角色专属战斗动画/生成全部（写入）", false, 40)]
        private static void RunAll()
        {
            EnsureFolder("Assets/_Game/Animations/Clips", "CharSet");
            var baseCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(BaseControllerPath);
            if (baseCtrl == null)
            {
                Debug.LogError($"[CharacterAnimSetWizard] 找不到控制器：{BaseControllerPath}");
                return;
            }

            int clipCount = 0, ovCount = 0;
            foreach (var p in BuildProfiles())
            {
                var mapping = new Dictionary<string, AnimationClip>();
                foreach (var kv in p.Slots)
                {
                    var fd = LoadFighter(p.Name);
                    if (fd == null) continue;
                    var ad = GetAttackData(fd, kv.Key);
                    if (ad == null) continue;

                    float total = ad.startupTime + ad.activeTime + ad.recoveryTime;
                    if (total <= 0.01f) continue;

                    var clip = BuildClip(p.Name, kv.Key, kv.Value, ad, total);
                    if (clip == null) continue;

                    mapping[SlotStates[kv.Key]] = clip;
                    clipCount++;
                }

                var ov = BuildOverrideController(p.Name, baseCtrl, mapping);
                if (ov != null) ovCount++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[CharacterAnimSetWizard] 完成：生成剪辑 {clipCount} 个，覆盖控制器 {ovCount} 个。");
        }

        [MenuItem("Tools/SuperSmashLike/角色专属战斗动画/还原为共用动画（写入）", false, 41)]
        private static void RevertAll()
        {
            var baseCtrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(BaseControllerPath);
            int n = 0;
            foreach (var name in new[] { "Knight", "Paladin", "Barbarian", "Rogue", "Archer", "Mage" })
            {
                string path = $"{PrefabDir}/Fighter_{name}.prefab";
                var go = PrefabUtility.LoadPrefabContents(path);
                if (go == null) continue;
                var an = go.GetComponentInChildren<Animator>(true);
                if (an != null && an.runtimeAnimatorController != baseCtrl)
                {
                    an.runtimeAnimatorController = baseCtrl;
                    n++;
                }
                PrefabUtility.SaveAsPrefabAsset(go, path);
                PrefabUtility.UnloadPrefabContents(go);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[CharacterAnimSetWizard] 已还原 {n} 个角色为共用动画。");
        }

        #endregion

        #region 3. 剪辑生成

        // 【做什么】从 Synty 源剪辑复制一份，把时间轴压缩到 total 秒，再打上三个事件
        private static AnimationClip BuildClip(string charName, string slot, string srcName, AttackData ad, float total)
        {
            var src = LoadSourceClip(srcName);
            if (src == null)
            {
                Debug.LogWarning($"[CharacterAnimSetWizard] 源剪辑缺失：{srcName}");
                return null;
            }

            string dir = $"{ClipOutRoot}/{charName}";
            EnsureFolder(ClipOutRoot, charName);
            string path = $"{dir}/{slot}.anim";
            AssetDatabase.DeleteAsset(path);

            // 用 Instantiate 而非 new AnimationClip：前者会连同"人形动画"标记一起复制，
            // 新建的空 clip 丢了这个标记，播放时会退化成通用动画、动作全乱。
            var clip = Object.Instantiate(src);
            clip.name = slot;

            // 片源过长时裁一个窗口出来：
            //   优先取【结尾段】（收招/释放），因为 Synty 的挥砍动作重击在末段；
            //   但拉弓 / 施法 / 蓄力这类动作的"主体"在中前段，只取结尾会只剩收势——
            //   这类由 WindowAnchor 名单单独指到中段（见 PickSourceWindow）。
            float srcStart = 0f, srcEnd = src.length;
            PickSourceWindow(srcName, src, total, out srcStart, out srcEnd);

            RetimeCurves(clip, srcStart, srcEnd, total);

            // 【关键】每段剪辑都要重新对齐根位移：
            // 源素材（Synty / Quaternius / Mixamo）各自站在不同的根高度上，
            // 直接拿来播会让人物【下沉或悬空】（实测射手 jab1 的髋部从 0.79 掉到 -0.10），
            // 就是"动画播放时产生错误位移"的根因。详见 RebaseRoot。
            RebaseRoot(clip, total);

            ApplyEvents(clip, ad, total);

            AssetDatabase.CreateAsset(clip, path);
            return AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        }

        // ===== 片源窗口选择 =====

        /// <summary>
        /// 决定从源剪辑里裁哪一段参与重定时。
        ///  · 默认：只要源不超过目标时长的 MaxSpeedup 倍，就整段用；
        ///    超了才裁【结尾段】（Synty 的重击动作高潮在末段）。
        ///  · 例外：拉弓 / 放箭 / 施法 / 蓄力 / 举盾 / 翻滚这类动作，
        ///    主体在中前段，只取结尾会剩一堆收势空动作 —— 这些按 MidAnchor 名单
        ///    取【中段】（起点 20%，长度 = 目标×MaxSpeedup），保证动作主体完整。
        /// </summary>
        private static void PickSourceWindow(string srcName, AnimationClip src, float total,
                                             out float srcStart, out float srcEnd)
        {
            srcStart = 0f;
            srcEnd = src.length;

            float window = total * MaxSpeedup;
            if (src.length <= window) return;          // 源不长，整段用

            bool midAnchor = false;
            foreach (var key in MidAnchorKeys)
            {
                if (srcName.IndexOf(key, System.StringComparison.OrdinalIgnoreCase) >= 0) { midAnchor = true; break; }
            }

            if (midAnchor)
            {
                // 取中段：从 20% 处开始，长度取 window
                srcStart = src.length * 0.2f;
                srcEnd = Mathf.Min(src.length, srcStart + window);
                if (srcEnd - srcStart < window * 0.8f) srcStart = Mathf.Max(0f, srcEnd - window);
            }
            else
            {
                // 默认：结尾段
                srcStart = src.length - window;
                srcEnd = src.length;
            }
        }

        /// <summary>这些关键词命中的源动作，取"中段"而不是结尾段</summary>
        private static readonly string[] MidAnchorKeys =
        {
            "DrawArrow", "ShootArrow", "Aiming", "Powershot",   // 弓
            "Cast", "Spell",                                     // 法术
            "Block", "Shield",                                   // 举盾 / 挡击
            "DaggerStab",                                        // 匕首突刺
            "Roll",                                              // 翻滚
        };


        private static void RetimeCurves(AnimationClip clip, float srcStart, float srcEnd, float dstLen)
        {
            float srcLen = srcEnd - srcStart;
            if (srcLen <= 0f || dstLen <= 0f) return;
            float k = dstLen / srcLen;

            var bindings = AnimationUtility.GetCurveBindings(clip);
            foreach (var b in bindings)
            {
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null || curve.length == 0) continue;

                var keys = curve.keys;

                // 1) 常量曲线直接丢弃（省体积，播放效果不变）
                float min = float.MaxValue, max = float.MinValue;
                for (int i = 0; i < keys.Length; i++)
                {
                    if (keys[i].value < min) min = keys[i].value;
                    if (keys[i].value > max) max = keys[i].value;
                }
                if (max - min < ConstantEps)
                {
                    AnimationUtility.SetEditorCurve(clip, b, null);
                    continue;
                }

                // 2) 裁到源窗口内 + 缩放到目标时长，并按网格抽稀
                var newKeys = new List<Keyframe>(keys.Length);
                float lastTime = -1f;
                for (int i = 0; i < keys.Length; i++)
                {
                    if (keys[i].time < srcStart - 1e-4f || keys[i].time > srcEnd + 1e-4f) continue;
                    float t = (keys[i].time - srcStart) * k;
                    if (t < 0f) t = 0f;
                    if (i > 0 && i != keys.Length - 1 && t - lastTime < ResampleStep * 0.5f) continue;
                    newKeys.Add(new Keyframe(t, keys[i].value));
                    lastTime = t;
                }
                if (newKeys.Count == 0) { AnimationUtility.SetEditorCurve(clip, b, null); continue; }

                // 3) 共线抽稀：中间点若落在左右邻点连线上（误差 < LinearEps），说明这段是直线，可以删
                //    —— 人形肌肉曲线大多是平缓过渡，这一步能砍掉一大半关键帧
                if (newKeys.Count > 3)
                {
                    var slim = new List<Keyframe>(newKeys.Count) { newKeys[0] };
                    for (int i = 1; i < newKeys.Count - 1; i++)
                    {
                        var prev = slim[slim.Count - 1];
                        var next = newKeys[i + 1];
                        float span = next.time - prev.time;
                        float guess = span <= 0f ? prev.value
                                    : prev.value + (next.value - prev.value) * ((newKeys[i].time - prev.time) / span);
                        if (Mathf.Abs(newKeys[i].value - guess) > LinearEps) slim.Add(newKeys[i]);
                    }
                    slim.Add(newKeys[newKeys.Count - 1]);
                    newKeys = slim;
                }

                var nc = new AnimationCurve(newKeys.ToArray());
                AnimationUtility.SetEditorCurve(clip, b, nc);

                // 4) 切线改线性：Unity 会把切线数据标记为 Linear 而不再序列化
                //    —— 单条曲线体积直接砍掉约一半
                var back = AnimationUtility.GetEditorCurve(clip, b);
                if (back != null && back.length > 0)
                {
                    for (int i = 0; i < back.length; i++)
                    {
                        AnimationUtility.SetKeyLeftTangentMode(back, i, AnimationUtility.TangentMode.Linear);
                        AnimationUtility.SetKeyRightTangentMode(back, i, AnimationUtility.TangentMode.Linear);
                    }
                    AnimationUtility.SetEditorCurve(clip, b, back);
                }
            }
        }

        // ===== 根位移对齐（"播放时不产生错误位移"的核心修复）=====

        private const string BaselineStateName = "Idle";
        private const float MaxRootDriftXZ = 0.35f;   // 水平根位移上限（防突进/滑步）

        private static Vector3 _rootPosBaseline;
        private static Vector4 _rootRotBaseline;
        private static bool _rootBaselineReady;

        /// <summary>
        /// 取基础控制器 Idle 状态的"站立根位移"作为基准。
        /// 人形动画里髋部的高度几乎完全由 RootT.y 决定，Idle 的 RootT 就是"站直时该有的高度"。
        /// </summary>
        private static void EnsureRootBaseline()
        {
            if (_rootBaselineReady) return;
            _rootBaselineReady = true;

            var baseCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(BaseControllerPath);
            AnimationClip idle = null;
            if (baseCtrl != null)
            {
                foreach (var layer in baseCtrl.layers)
                {
                    if (layer.stateMachine == null) continue;
                    foreach (var cs in layer.stateMachine.states)
                    {
                        if (cs.state != null && cs.state.name == BaselineStateName && cs.state.motion is AnimationClip c)
                        {
                            idle = c;
                            break;
                        }
                    }
                    if (idle != null) break;
                }
            }

            if (idle == null)
            {
                // 兜底：0.9 是 Synty 人形角色站直时的经验根高度
                _rootPosBaseline = new Vector3(0f, 0.9f, 0f);
                _rootRotBaseline = new Vector4(0f, 0f, 0f, 1f);
                Debug.LogWarning("[CharacterAnimSetWizard] 找不到 Idle 剪辑，根位移基准回退为 y=0.9。");
                return;
            }

            _rootPosBaseline = new Vector3(
                SampleRoot(idle, "RootT.x", 0f),
                SampleRoot(idle, "RootT.y", 0f),
                SampleRoot(idle, "RootT.z", 0f));
            _rootRotBaseline = new Vector4(
                SampleRoot(idle, "RootQ.x", 0f),
                SampleRoot(idle, "RootQ.y", 0f),
                SampleRoot(idle, "RootQ.z", 0f),
                SampleRoot(idle, "RootQ.w", 0f));
        }

        private static float SampleRoot(AnimationClip clip, string prop, float t)
        {
            var b = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), prop);
            var c = AnimationUtility.GetEditorCurve(clip, b);
            return c == null ? 0f : c.Evaluate(t);
        }

        /// <summary>
        /// 把剪辑的根位移重新对齐到站立基准：
        ///  · RootT.y 整体平移，使全程均值 == Idle 的站立高度（消除"下沉/悬空"，保留天然的上下起伏）
        ///  · RootT.x / RootT.z 去掉起点偏移，并把水平位移夹到 ±MaxRootDriftXZ（消除滑步/突进）
        ///  · RootQ 统一为 Idle 的朝向（消除整个人被转歪）
        /// 这样每个角色、每个招式都站在同一个高度和位置上，不会再出现错误位移。
        /// </summary>
        private static void RebaseRoot(AnimationClip clip, float len)
        {
            EnsureRootBaseline();
            if (len <= 0.01f) len = clip.length;

            // 1) RootT.y：按均值平移
            var by = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), "RootT.y");
            var cy = AnimationUtility.GetEditorCurve(clip, by);
            if (cy != null && cy.length > 0)
            {
                float sum = 0f;
                var keys = cy.keys;
                for (int i = 0; i < keys.Length; i++) sum += keys[i].value;
                float mean = sum / keys.Length;
                float shift = _rootPosBaseline.y - mean;
                if (Mathf.Abs(shift) > 1e-4f)
                {
                    for (int i = 0; i < keys.Length; i++) keys[i].value += shift;
                    AnimationUtility.SetEditorCurve(clip, by, new AnimationCurve(keys));
                }
            }
            else
            {
                AnimationUtility.SetEditorCurve(clip, by, ConstantCurve(0f, len, _rootPosBaseline.y));
            }

            // 2) RootT.x / RootT.z：去起点偏移 + 限幅
            RebaseHorizontal(clip, "RootT.x", len);
            RebaseHorizontal(clip, "RootT.z", len);

            // 3) RootQ：统一朝向
            SetRootConstant(clip, "RootQ.x", _rootRotBaseline.x, len);
            SetRootConstant(clip, "RootQ.y", _rootRotBaseline.y, len);
            SetRootConstant(clip, "RootQ.z", _rootRotBaseline.z, len);
            SetRootConstant(clip, "RootQ.w", _rootRotBaseline.w, len);
        }

        /// <summary>
        /// 造一条显式的两关键帧常量曲线。
        /// 不能用 AnimationCurve.Constant(0,0,v)（长度为 0 时 Unity 保存剪辑会把这条曲线丢掉），
        /// 所以这里至少要给 0.02 秒的跨度。
        /// </summary>
        private static AnimationCurve ConstantCurve(float start, float end, float value)
        {
            float e = Mathf.Max(end, start + 0.02f);
            return new AnimationCurve(new Keyframe(start, value), new Keyframe(e, value));
        }

        private static void RebaseHorizontal(AnimationClip clip, string prop, float len)
        {
            var b = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), prop);
            var c = AnimationUtility.GetEditorCurve(clip, b);
            if (c == null || c.length == 0)
            {
                AnimationUtility.SetEditorCurve(clip, b, ConstantCurve(0f, len, 0f));
                return;
            }
            var keys = c.keys;
            float first = keys[0].value;
            for (int i = 0; i < keys.Length; i++)
            {
                float v = keys[i].value - first;                       // 去掉起点偏移
                keys[i].value = Mathf.Clamp(v, -MaxRootDriftXZ, MaxRootDriftXZ);   // 限幅
            }
            AnimationUtility.SetEditorCurve(clip, b, new AnimationCurve(keys));
        }

        private static void SetRootConstant(AnimationClip clip, string prop, float value, float len)
        {
            var b = EditorCurveBinding.FloatCurve(string.Empty, typeof(Animator), prop);
            var c = AnimationUtility.GetEditorCurve(clip, b);
            if (c == null) return;                       // 源剪辑没有这条曲线就不凭空造
            if (Mathf.Abs(c.Evaluate(0f) - value) < 1e-4f && c.length <= 2) return;
            AnimationUtility.SetEditorCurve(clip, b, ConstantCurve(0f, len, value));
        }

        /// <summary>按 AttackData 的三段时长打回判定框事件</summary>
        private static void ApplyEvents(AnimationClip clip, AttackData ad, float total)
        {
            float tOn = Mathf.Clamp(ad.startupTime, 0f, total);
            float tOff = Mathf.Clamp(ad.startupTime + ad.activeTime, 0f, total);

            var events = new[]
            {
                new AnimationEvent { functionName = EvActivate,   time = tOn,  floatParameter = 0f, intParameter = 0, messageOptions = SendMessageOptions.DontRequireReceiver },
                new AnimationEvent { functionName = EvDeactivate, time = tOff, floatParameter = 0f, intParameter = 0, messageOptions = SendMessageOptions.DontRequireReceiver },
                new AnimationEvent { functionName = EvFinished,   time = Mathf.Max(total - 0.001f, 0f), floatParameter = 0f, intParameter = 0, messageOptions = SendMessageOptions.DontRequireReceiver },
            };
            AnimationUtility.SetAnimationEvents(clip, events);
        }

        private static Dictionary<string, AnimationClip> _srcCache;

        /// <summary>
        /// 取 Synty FBX 里的主剪辑。
        /// 【为什么按文件名索引】Synty 的 FBX 文件名和里面的剪辑名并不一致
        /// （例：A_Attack_LightFencing01_Sword.fbx 里的剪辑叫 A_Attack_LightFencing01_Hit_Sword），
        /// 按剪辑名查会大面积查不到，必须按文件名建索引。
        /// </summary>
        private static AnimationClip LoadSourceClip(string fileName)
        {
            if (_srcCache == null)
            {
                _srcCache = new Dictionary<string, AnimationClip>();
                string animRoot = "Assets/Synty/AnimationSwordCombat/Animations/Polygon";
                if (AssetDatabase.IsValidFolder(animRoot))
                {
                    foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { animRoot }))
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        if (!path.EndsWith(".fbx")) continue;

                        string key = System.IO.Path.GetFileNameWithoutExtension(path);
                        AnimationClip best = null;
                        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                        {
                            if (!(o is AnimationClip c)) continue;
                            if (c.name.StartsWith("__preview__")) continue;
                            // 优先取与文件名同名的剪辑；否则取最长的那条（通常就是主动作）
                            if (c.name == key) { best = c; break; }
                            if (best == null || c.length > best.length) best = c;
                        }
                        if (best != null) _srcCache[key] = best;
                    }
                }

                // 外部补充库：Quaternius 通用动画库（CC0），按【take 名】索引。
                // 它的 FBX 里打包了几十条动作，剪辑名叫 "Armature|Spell_Simple_Shoot" 这种，
                // 所以这里把 "Armature|" 前缀去掉作为键，例如 "Spell_Simple_Shoot"。
                if (System.IO.File.Exists(ExternalLibPath))
                {
                    foreach (var o in AssetDatabase.LoadAllAssetsAtPath(ExternalLibPath))
                    {
                        if (!(o is AnimationClip c)) continue;
                        if (c.name.StartsWith("__preview__")) continue;
                        int bar = c.name.LastIndexOf('|');
                        string take = bar >= 0 ? c.name.Substring(bar + 1) : c.name;
                        // 只有人形剪辑才能重定向到本角色骨架
                        if (!c.isHumanMotion) continue;
                        if (!_srcCache.ContainsKey(take)) _srcCache[take] = c;
                    }
                }

                // Mixamo 单体动画库：每个 FBX 只含一条动作，但剪辑名统一叫 "mixamo.com"，
                // 所以只能按【文件名】索引（例：MIX_Bow_FireArrow.fbx → 键 "MIX_Bow_FireArrow"）。
                if (AssetDatabase.IsValidFolder(MixamoDir))
                {
                    foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { MixamoDir }))
                    {
                        string path = AssetDatabase.GUIDToAssetPath(guid);
                        if (!path.EndsWith(".fbx")) continue;

                        string key = System.IO.Path.GetFileNameWithoutExtension(path);
                        AnimationClip best = null;
                        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                        {
                            if (!(o is AnimationClip c)) continue;
                            if (c.name.StartsWith("__preview__")) continue;
                            if (!c.isHumanMotion) continue;
                            if (best == null || c.length > best.length) best = c;
                        }
                        if (best != null && !_srcCache.ContainsKey(key)) _srcCache[key] = best;
                    }
                }

                Debug.Log($"[CharacterAnimSetWizard] 源剪辑索引建立完成，共 {_srcCache.Count} 个条目。");
            }

            return _srcCache.TryGetValue(fileName, out var hit) ? hit : null;
        }

        #endregion

        #region 4. 控制器与预制体

        /// <summary>
        /// 复制基础控制器，逐状态替换动画剪辑。
        /// 【为什么不用 AnimatorOverrideController】
        ///   OVC 的覆盖表是按"原始剪辑名"索引的，而本工程里 SmashSide/SmashUp/SmashDown
        ///   三个状态复用的是 Tilt 的剪辑，也就意味着它们共用同一条覆盖项——
        ///   想给蓄力单独换动作，OVC 做不到，必须克隆出每个角色自己的控制器。
        /// </summary>
        private static AnimatorController BuildOverrideController(string charName, AnimatorController baseCtrl,
                                                                  Dictionary<string, AnimationClip> mapping)
        {
            string path = $"{OvOutDir}/AC_{charName}.controller";
            AssetDatabase.DeleteAsset(path);
            if (!AssetDatabase.CopyAsset(BaseControllerPath, path))
            {
                Debug.LogError($"[CharacterAnimSetWizard] 复制控制器失败：{path}");
                return null;
            }

            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            int replaced = 0;
            foreach (var layer in ctrl.layers)
            {
                if (layer.stateMachine == null) continue;
                foreach (var cs in layer.stateMachine.states)
                {
                    if (mapping.TryGetValue(cs.state.name, out var clip) && clip != null)
                    {
                        cs.state.motion = clip;
                        replaced++;
                    }
                }
                // 子状态机里的状态也要覆盖（当前工程没有，留着防御）
                foreach (var sub in layer.stateMachine.stateMachines)
                {
                    if (sub.stateMachine == null) continue;
                    foreach (var cs in sub.stateMachine.states)
                    {
                        if (mapping.TryGetValue(cs.state.name, out var clip) && clip != null)
                        {
                            cs.state.motion = clip;
                            replaced++;
                        }
                    }
                }
            }

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CharacterAnimSetWizard] {charName}：替换状态 {replaced}/{mapping.Count}");

            AssignToPrefab(charName, ctrl);
            return ctrl;
        }

        private static void AssignToPrefab(string charName, RuntimeAnimatorController ctrl)
        {
            string path = $"{PrefabDir}/Fighter_{charName}.prefab";
            var go = PrefabUtility.LoadPrefabContents(path);
            if (go == null)
            {
                Debug.LogWarning($"[CharacterAnimSetWizard] 预制体缺失：{path}");
                return;
            }
            var an = go.GetComponentInChildren<Animator>(true);
            if (an != null)
            {
                an.runtimeAnimatorController = ctrl;
                // 根位移一律由代码驱动（移动/击退），动画只负责姿势：
                // 打开它会让攻击动画把角色拖走，与"播放时不产生错误位移"的要求相冲。
                an.applyRootMotion = false;
            }
            PrefabUtility.SaveAsPrefabAsset(go, path);
            PrefabUtility.UnloadPrefabContents(go);
        }

        #endregion

        #region 5. 工具

        private static FighterData LoadFighter(string name)
        {
            return AssetDatabase.LoadAssetAtPath<FighterData>(
                $"Assets/_Game/ScriptableObjects/Characters/FD_{name}.asset");
        }

        /// <summary>按字段名取 AttackData（槽位名与 FighterData 的字段名一一对应）</summary>
        public static AttackData GetAttackData(FighterData fd, string slot)
        {
            var f = typeof(FighterData).GetField(slot);
            return f?.GetValue(fd) as AttackData;
        }

        private static void EnsureFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{child}"))
                AssetDatabase.CreateFolder(parent, child);
        }

        #endregion
    }
}
#endif
