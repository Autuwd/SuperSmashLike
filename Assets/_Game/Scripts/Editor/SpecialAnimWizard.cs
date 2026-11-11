using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// ============================================================
// SpecialAnimWizard — 必杀技动画重排（M14·任务②④）
//
// 【解决什么问题】
//   技能体系重构后，24 个必杀技的"语义"全变了（穿云箭 / 雷云降临 / 崩天摔 …），
//   但 AnimatorController 里 Attack_SpecialN/S/U/D 四个状态仍然指向重构前的旧 clip，
//   所以实机看起来"动作还是老样子"。
//   同时 Assets/External/Mixamo 里那批已经导入成 Humanoid 的素材（26+5 个）
//   从没被任何状态引用过 —— 白白躺着。
//
// 【本向导做两件事】
//   ① FixMixamoImport()：把新下载的 5 个 Mixamo FBX 从 Generic 改成 Human，
//      并锁掉根位移的水平分量（否则 DiveRoll / BigFrontFlip 这类带位移的动画
//      会让角色视觉上"滑出去再弹回来"，因为角色位移由 Rigidbody2D 控制）。
//   ② RemapSpecials()：给 6 个角色 × 4 个必杀槽位，各挑一个语义匹配的 Mixamo clip，
//      复制成工程内的 .anim（保留原 clip 不动，便于回滚），在副本上补
//      AttackFinished 动画事件，再把 Controller 里对应状态的 motion / speed 换掉。
//
// 【为什么必须补 AttackFinished】
//   FighterController 结束攻击靠动画事件 AttackFinished（见 Update 的"攻击兜底计时"注释）。
//   换 clip 后旧事件随旧 clip 一起消失 → isAttacking 永远为 true，
//   只能等 attackFallbackTimer 兜底收招，必杀会被提前掐断。
//
// 【为什么不加 Activate 事件】
//   远程必杀（射手/法师）的弹体在 TrySpecial 里已经发射，
//   再补 Activate 会让判定框在动画中段又开一次 → 一发必杀打两下。
//   近战必杀的开框由 FighterController.ActivateMeleeHitboxes 负责，同样不需要事件。
//
// 菜单：SuperSmashLike/55. Remap Special Anims (Mixamo)
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class SpecialAnimWizard
    {
        private const string MixamoDir      = "Assets/External/Mixamo";
        private const string ControllerDir  = "Assets/_Game/Animations/Animator";
        private const string OutDir         = "Assets/_Game/Animations/Clips/Specials";

        // 新下载的素材：导入时是 Generic + NoAvatar，必须改成 Human 才能重定向到角色骨架
        // 第一批 5 个（M14 必杀重排用）+ 第二批 11 个（M14 投技五槽 + 盘点清单 §三 缺失项）
        private static readonly string[] NewMixamoModels =
        {
            // 第一批：必杀技重排
            "MIX_BigFrontFlip", "MIX_DiveRoll", "MIX_HardFloorStomp",
            "MIX_HellSlammer", "MIX_JumpingUpFromIdle",

            // 第二批：投技五槽（grab + throwForward/Back/Up/Down）
            "MIX_Throw_GrabSlam",      // 抓取砸地      → throwDown
            "MIX_Throw_ChokeLift",     // 单手掐举      → grab
            "MIX_Throw_Forward",       // 标准前抛      → throwForward
            "MIX_Throw_OverShoulder",  // 过肩摔        → throwBack
            "MIX_Throw_LiftUp",        // 双手上举      → throwUp

            // 第二批：盘点清单 §三 缺失项
            "MIX_Paladin_HolyJudgment",   // 圣骑士 specialNeutral 圣光裁决
            "MIX_Mage_VoidDevour",        // 法师 specialDown 虚空吞噬
            "MIX_Barbarian_GroundStomp",  // 野蛮人 tiltDown 地裂踏
            "MIX_Rogue_LungingStab",      // 游侠 specialSide 瞬影突进
            "MIX_Paladin_ShieldBash",     // 圣骑士 specialSide 盾反冲击
            "MIX_Barbarian_HardLanding",  // 野蛮人 specialUp 崩天摔（撞车修复用）
        };

        // 角色 → 必杀槽位 → Mixamo 素材名
        // 选型原则：动作语义贴近该必杀技的职业表现，且素材时长与招式时长尽量接近
        private static readonly Dictionary<string, Dictionary<string, string>> Map =
            new Dictionary<string, Dictionary<string, string>>
            {
                ["Archer"] = new Dictionary<string, string>
                {
                    ["specialNeutral"] = "MIX_Archer_DrawArrow",     // 穿云箭：拉弓蓄力
                    ["specialSide"]    = "MIX_Bow_FireArrow",        // 裂空连矢：瞬发快射
                    // 【M14 撞车修复】逆风翔空是"乘风后跃上升"，用起跳动作最贴切；
                    //   其余角色已改用各自专属动作，这里保持 JumpingUpFromIdle 不再撞车
                    ["specialUp"]      = "MIX_JumpingUpFromIdle",    // 逆风翔空：起跳上升
                    ["specialDown"]    = "MIX_Archer_BowMeleeKick",  // 荆棘阱：蹬地布陷
                },
                ["Mage"] = new Dictionary<string, string>
                {
                    ["specialNeutral"] = "MIX_Spell_CastForward",    // 炎爆术：前推施法
                    ["specialSide"]    = "MIX_Spell_CastSweep",      // 冰晶枪：横扫掷枪
                    ["specialUp"]      = "MIX_Spell_CastUpward",     // 雷云降临：朝天引雷
                    // 【M14】虚空吞噬改成新下载的"朝地面双手施法"，原来是双手前推
                    ["specialDown"]    = "MIX_Mage_VoidDevour",      // 虚空吞噬：地面黑洞
                },
                ["Rogue"] = new Dictionary<string, string>
                {
                    ["specialNeutral"] = "MIX_Paladin_HiltMelee",    // 影袭连刺：贴身快刺
                    // 【M14】瞬影突进改成新下载的"持矛突进刺"，语义比前扑翻滚更准（瞬移向前突）
                    ["specialSide"]    = "MIX_Rogue_LungingStab",    // 瞬影突进：向前突刺
                    ["specialUp"]      = "MIX_BigFrontFlip",         // 影步连闪：空翻位移
                    ["specialDown"]    = "MIX_Rogue_Roll",           // 毒刃落：翻滚撒毒
                },
                ["Knight"] = new Dictionary<string, string>
                {
                    ["specialNeutral"] = "MIX_Paladin_HighAttack",   // 圣剑连突：上段突刺
                    ["specialSide"]    = "MIX_Paladin_PowerSlash",   // 十字斩：大力横斩
                    // 【M14 撞车修复】升龙剑是"由下向上挑斩"，改用起手上挑的收势动作，
                    //   不再与 Archer/Barbarian 共用 JumpingUpFromIdle
                    ["specialUp"]      = "MIX_Paladin_LowAttack",    // 升龙剑：低起上挑
                    ["specialDown"]    = "MIX_Paladin_HighAttack",   // 断空落：高位下劈
                },
                ["Paladin"] = new Dictionary<string, string>
                {
                    // 【M14】圣光裁决改成新下载的"双手上举引光"，原来是普通上段斩
                    ["specialNeutral"] = "MIX_Paladin_HolyJudgment", // 圣光裁决：举光裁决
                    // 【M14】盾反冲击改成新下载的"剑盾高位攻击"，带盾前冲
                    ["specialSide"]    = "MIX_Paladin_ShieldBash",   // 盾反冲击：盾撞突进
                    ["specialUp"]      = "MIX_Mage_CastUpwardPull",  // 天罚：举手引落天雷
                    ["specialDown"]    = "MIX_Paladin_ShieldBlockIdle", // 守护领域：举盾展开领域
                },
                ["Barbarian"] = new Dictionary<string, string>
                {
                    // 【M14】山崩踏与 tiltDown 用同一个 GroundStomp（普通技/必杀可以同源，投技才不允许）
                    ["specialNeutral"] = "MIX_HardFloorStomp",   // 山崩踏：重踩地面
                    ["specialSide"]    = "MIX_Paladin_PowerSlash", // 破岳横扫：巨力横扫
                    // 【M14 撞车修复】崩天摔改成新下载的"下落着地"，原来是起跳（与射手重复）
                    ["specialUp"]      = "MIX_Barbarian_HardLanding", // 崩天摔：凌空砸落
                    ["specialDown"]    = "MIX_HellSlammer",       // 熔岩怒：重砸（7.57s 取起手段）
                },
            };

        private static readonly string[] Slots =
        {
            "specialNeutral", "specialSide", "specialUp", "specialDown",
        };

        private static readonly string[] Characters =
        {
            "Archer", "Barbarian", "Knight", "Mage", "Paladin", "Rogue",
        };

        // ============================================================
        // ① 修 5 个新素材的导入设置
        // ============================================================
        [MenuItem("SuperSmashLike/55a. Fix New Mixamo Import (Humanoid)", false, 550)]
        public static void FixMixamoImport()
        {
            var sb = new StringBuilder();
            int changed = 0;

            foreach (var model in NewMixamoModels)
            {
                string path = $"{MixamoDir}/{model}.fbx";
                var imp = AssetImporter.GetAtPath(path) as ModelImporter;
                if (imp == null)
                {
                    sb.AppendLine($"  [跳过] 找不到 {path}");
                    continue;
                }

                string before = $"{imp.animationType}/{imp.avatarSetup}";
                imp.importAnimation = true;
                imp.animationType = ModelImporterAnimationType.Human;
                imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;

                // 锁根位移的水平分量：角色位移由 Rigidbody2D 全权控制，
                // 动画里的水平根位移只会造成"滑出去再弹回来"的视觉抖动
                var clips = imp.clipAnimations;
                if (clips == null || clips.Length == 0) clips = imp.defaultClipAnimations;
                if (clips != null)
                {
                    foreach (var c in clips)
                    {
                        c.lockRootPositionXZ = true;
                        c.lockRootRotation = true;
                    }
                    imp.clipAnimations = clips;
                }

                imp.SaveAndReimport();
                changed++;
                sb.AppendLine($"  [OK] {model}: {before} → {imp.animationType}/{imp.avatarSetup}, clips={clips?.Length ?? 0}");
            }

            AssetDatabase.Refresh();
            Debug.Log($"[SpecialAnimWizard] Mixamo 导入设置修复完成：{changed}/{NewMixamoModels.Length}\n{sb}");
        }

        // ============================================================
        // ② 重排 24 个必杀技动画
        // ============================================================
        [MenuItem("SuperSmashLike/55. Remap Special Anims (Mixamo)", false, 551)]
        public static void RemapSpecials()
        {
            if (!AssetDatabase.IsValidFolder(OutDir))
            {
                AssetDatabase.CreateFolder("Assets/_Game/Animations/Clips", "Specials");
            }

            var sb = new StringBuilder();
            int ok = 0, fail = 0;

            foreach (var charName in Characters)
            {
                string ctrlPath = $"{ControllerDir}/AC_{charName}.controller";
                var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath);
                if (ctrl == null)
                {
                    sb.AppendLine($"[失败] 找不到 Controller: {ctrlPath}");
                    fail += Slots.Length;
                    continue;
                }

                var fd = AssetDatabase.LoadAssetAtPath<SuperSmashLike.Core.FighterData>(
                    $"Assets/_Game/ScriptableObjects/Characters/FD_{charName}.asset");

                // 找 Action Layer（索引 1）；用状态名定位，不依赖层顺序
                AnimatorStateMachine actionSm = null;
                foreach (var layer in ctrl.layers)
                {
                    if (layer.stateMachine == null) continue;
                    if (layer.stateMachine.states.Any(s => s.state != null && s.state.name == "Attack_SpecialN"))
                    {
                        actionSm = layer.stateMachine;
                        break;
                    }
                }

                if (actionSm == null)
                {
                    sb.AppendLine($"[失败] {charName}: Action Layer 里找不到 Attack_Special* 状态");
                    fail += Slots.Length;
                    continue;
                }

                foreach (var slot in Slots)
                {
                    string stateName = "Attack_" + SlotToStateSuffix(slot);
                    // ChildAnimatorState 是 struct，不能用 FirstOrDefault(...) == null 判断，
                    // 必须靠 found 标志位（否则编译报 CS0019）
                    AnimatorState targetState = null;
                    foreach (var child in actionSm.states)
                    {
                        if (child.state != null && child.state.name == stateName)
                        {
                            targetState = child.state;
                            break;
                        }
                    }

                    if (targetState == null)
                    {
                        sb.AppendLine($"[失败] {charName}.{stateName}: 状态不存在");
                        fail++;
                        continue;
                    }

                    string model = Map[charName][slot];
                    var srcClip = LoadMixamoClip(model);
                    if (srcClip == null)
                    {
                        sb.AppendLine($"[失败] {charName}.{stateName}: 加载不到 {model} 的 AnimationClip");
                        fail++;
                        continue;
                    }

                    var data = GetAttackData(fd, slot);
                    if (data == null)
                    {
                        sb.AppendLine($"[失败] {charName}.{stateName}: FighterData 里没有 {slot}");
                        fail++;
                        continue;
                    }

                    float total = Mathf.Max(0.2f, data.startupTime + data.activeTime + data.recoveryTime);

                    // 播放速率：让整段素材刚好铺满招式时长；夹到 [0.6, 2.5] 避免鬼畜或慢动作
                    float rawSpeed = srcClip.length / total;
                    float speed = Mathf.Clamp(rawSpeed, 0.6f, 2.5f);

                    // AttackFinished 事件时间：换算到 clip 自身时间轴上，
                    // 使它在"真实时间 = 招式设计时长"处触发；再留 0.03s 余量防止事件落在末尾外
                    float evtTime = Mathf.Min(total * speed, srcClip.length - 0.03f);
                    if (evtTime < 0.02f) evtTime = 0.02f;

                    string outPath = $"{OutDir}/{charName}_{slot}.anim";
                    var clip = BuildClip(srcClip, $"{charName}_{slot}", evtTime, outPath);
                    if (clip == null)
                    {
                        sb.AppendLine($"[失败] {charName}.{stateName}: 生成 clip 失败");
                        fail++;
                        continue;
                    }

                    targetState.motion = clip;
                    targetState.speed = speed;
                    targetState.timeParameterActive = false;

                    sb.AppendLine($"[OK] {charName,-9} {stateName,-18} ← {model,-26} " +
                                  $"clip={srcClip.length:F2}s 招式={total:F2}s speed={speed:F2} " +
                                  $"事件@{evtTime:F2}s fx={data.pixelFxId}");
                    ok++;
                }

                EditorUtility.SetDirty(ctrl);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[SpecialAnimWizard] 必杀技动画重排完成：成功 {ok} / 失败 {fail}\n{sb}");
        }

        // ============================================================
        // 工具方法
        // ============================================================

        private static string SlotToStateSuffix(string slot)
        {
            switch (slot)
            {
                case "specialNeutral": return "SpecialN";
                case "specialSide":    return "SpecialS";
                case "specialUp":      return "SpecialU";
                case "specialDown":    return "SpecialD";
                default:               return slot;
            }
        }

        private static AnimationClip LoadMixamoClip(string model)
        {
            string path = $"{MixamoDir}/{model}.fbx";
            return AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview"));
        }

        // 通过反射取 FighterData 上的 AttackData 字段（23 个槽位都是同名字段）
        private static SuperSmashLike.Core.AttackData GetAttackData(object fd, string field)
        {
            if (fd == null) return null;
            var f = fd.GetType().GetField(field,
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            return f?.GetValue(fd) as SuperSmashLike.Core.AttackData;
        }

        // 【做什么】把 Mixamo 的 FBX 子 clip 复制成工程内的独立 .anim，并补 AttackFinished 事件
        // 【为什么复制】FBX 子资源不能挂动画事件；复制成 .anim 后既可编辑，
        //   又不影响原素材（其他角色/后续复用照旧）
        private static AnimationClip BuildClip(AnimationClip src, string name, float evtTime, string outPath)
        {
            var copy = Object.Instantiate(src);
            copy.name = name;

            // 攻击动画不循环：播完停在最后一帧，等状态机切走
            var settings = AnimationUtility.GetAnimationClipSettings(copy);
            settings.loopTime = false;
            settings.loopBlend = false;
            AnimationUtility.SetAnimationClipSettings(copy, settings);

            // 【M14·削平水平根运动】Mixamo 素材里 RootT.x / RootT.z 带很大位移
            //   （实测 Rogue.specialUp z 0.05~6.52、Rogue.specialSide z 0.02~4.51、
            //    Knight.specialNeutral z 0.12~2.79），
            //   而角色水平位移由引擎接管（dashSpeed / specialUpDistance / TeleportUp 协程 /
            //   Rigidbody2D）。两套位移叠在一起，角色会"自己飘出去又被引擎拽回来"。
            //   所以只保留竖直方向（y，起跳/落地的表现依赖它），把 x / z 压成常量。
            FlattenHorizontalRootMotion(copy);

            AnimationUtility.SetAnimationEvents(copy, new[]
            {
                new AnimationEvent
                {
                    functionName = "AttackFinished",   // → HitboxEventRelay.AttackFinished()
                    time = evtTime,
                    messageOptions = SendMessageOptions.DontRequireReceiver,
                },
            });

            // 覆盖写：重复运行向导时保持幂等
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
            if (existing != null) AssetDatabase.DeleteAsset(outPath);

            AssetDatabase.CreateAsset(copy, outPath);
            return AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
        }

        // 【做什么】把 RootT.x / RootT.z 两条曲线整体替换为"首帧常量"
        // 【注意】必须用 GetEditorCurve/SetEditorCurve 逐条改，muscle 曲线的
        //   propertyName 是 "RootT.x" 这种，不是普通骨骼路径
        private static void FlattenHorizontalRootMotion(AnimationClip clip)
        {
            foreach (var axis in new[] { "RootT.x", "RootT.z" })
            {
                var binding = new EditorCurveBinding
                {
                    path = "",                  // 空 path = 作用在 Animator 根上
                    type = typeof(Animator),
                    propertyName = axis,
                };

                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                if (curve == null || curve.keys == null || curve.keys.Length == 0) continue;

                float hold = curve.keys[0].value;   // 用首帧值当常量，保证起手姿势不突跳
                var flat = new AnimationCurve(
                    new Keyframe(curve.keys[0].time, hold),
                    new Keyframe(curve.keys[curve.keys.Length - 1].time, hold));

                AnimationUtility.SetEditorCurve(clip, binding, flat);
            }
        }
    }
}
