using System.Collections.Generic;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEngine;

// ============================================================
// SpecialKindWizard — 必杀技语义分配
//
// 【M14 重写说明】此前（M11-7）这张表按"角色定位"粗略分配，
//   与《技能体系重构方案.md》§四 的 24 招设计意图冲突 11 处：
//   - 法师炎爆术/冰晶枪被配成 Charge（变成蓄力技），设计是"掷出弹体"
//   - 圣骑士圣光裁决被配成 Reflect（敌人不射弹就完全无效果），设计是"头顶落光柱"
//   - 野蛮人三招被配成 Charge + 冲击波弹体，设计是"大范围近战"
//   - 游侠影袭连刺/剑士十字斩配成 Dash（人往前冲），设计是"原地多段斩"
//   - 射手荆棘阱配成 Projectile（射一支箭），设计是"地面陷阱"
//   本版按计划表逐条改正，并清掉近战招上残留的无用 projectilePrefab
//   （MeleeHitbox 分支不读 prefab，但留着会在日后改 kind 时静默变 bug）。
//
// 使用：菜单 Tools → SuperSmashLike → 必杀技语义分配
//       或 -batchmode -executeMethod SuperSmashLike.EditorTools.SpecialKindWizard.Run
//
// 【注意】本向导只负责 specialKind 与 prefab 清理。
//   判定框的"大小"由 M14 的「特效即判定」机制统一决定（判定框 = 特效实际世界尺寸），
//   因此这里不写 hitboxSize，避免和特效尺寸反转互相覆盖。
//   只在"地面技"上调整 hitboxOffset，让判定落在脚下而不是身前。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class SpecialKindWizard
    {
        [MenuItem("Tools/SuperSmashLike/必杀技语义分配", priority = 201)]
        public static void Run()
        {
            Debug.Log("[SpecialKind] ===== 开始分配（M14 计划对齐版）=====");
            Apply("FD_Knight");
            Apply("FD_Paladin");
            Apply("FD_Barbarian");
            Apply("FD_Rogue");
            Apply("FD_Archer");
            Apply("FD_Mage");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[SpecialKind] ===== 完成 =====");
        }

        private static void Apply(string fdName)
        {
            var path = FindPath(fdName);
            if (path == null) { Debug.LogWarning("[SpecialKind] 找不到 " + fdName); return; }
            var fd = AssetDatabase.LoadAssetAtPath<FighterData>(path);
            if (fd == null) return;

            switch (fdName)
            {
                // ===== 剑士：纯近战 =====
                //   sN 圣剑连突  MeleeHitbox（已正确，保持）
                //   sS 十字斩    Dash → MeleeHitbox（原地交叉双斩，不该往前冲）
                //   sD 断空落    MeleeHitbox（已正确，保持）
                case "FD_Knight":
                    Set(fd.specialNeutral, SpecialKind.MeleeHitbox);
                    Set(fd.specialSide, SpecialKind.MeleeHitbox);   // 十字斩：原地双斩
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);
                    if (fd.specialSide != null) fd.specialSide.dashSpeed = 0f;
                    ClearPrefab(fd.specialNeutral);                 // 原 Fireball 无用
                    ClearPrefab(fd.specialSide);                    // 原 Shockwave 无用
                    ClearPrefab(fd.specialDown);                    // 原 Stone 无用
                    break;

                // ===== 圣骑士：光与盾 =====
                //   sN 圣光裁决  Reflect → MeleeHitbox（头顶落光柱，不是举盾反射）
                //   sS 盾反冲击  MeleeHitbox → Dash（举盾反冲撞飞）
                //   sD 守护领域  MeleeHitbox（保持，范围由特效决定）
                case "FD_Paladin":
                    Set(fd.specialNeutral, SpecialKind.MeleeHitbox); // 圣光裁决：主动光柱
                    if (fd.specialNeutral != null)
                    {
                        fd.specialNeutral.canReflectProjectiles = false;
                        // 光柱从头顶落下：判定偏上、居中
                        fd.specialNeutral.hitboxOffset = new Vector2(0f, 1.6f);
                    }
                    Set(fd.specialSide, SpecialKind.Dash);           // 盾反冲击：前冲撞击
                    if (fd.specialSide != null) fd.specialSide.dashSpeed = 11f;
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);
                    ClearPrefab(fd.specialNeutral);                  // 原 Fireball 无用
                    ClearPrefab(fd.specialSide);                     // 原 Shockwave 无用
                    ClearPrefab(fd.specialDown);                     // 原 Stone 无用
                    break;

                // ===== 野蛮人：巨力大范围近战 =====
                //   sN 山崩踏 / sS 破岳横扫 / sD 熔岩怒 全部 Charge → MeleeHitbox
                //   （设计是"砸地/横扫/火柱"的大范围近战，不是蓄力弹）
                case "FD_Barbarian":
                    Set(fd.specialNeutral, SpecialKind.MeleeHitbox);
                    Set(fd.specialSide, SpecialKind.MeleeHitbox);
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);
                    // 三招都是脚下/身前的范围技：判定居中偏下
                    if (fd.specialNeutral != null) fd.specialNeutral.hitboxOffset = new Vector2(0.6f, 0.6f);
                    if (fd.specialSide != null) fd.specialSide.hitboxOffset = new Vector2(0.7f, 0.7f);
                    if (fd.specialDown != null) fd.specialDown.hitboxOffset = new Vector2(0.4f, 0.4f);
                    ClearPrefab(fd.specialNeutral);                  // 原 Shockwave 无用
                    ClearPrefab(fd.specialSide);                     // 原 Shockwave 无用
                    ClearPrefab(fd.specialDown);                     // 原 Stone 无用
                    break;

                // ===== 游侠：刺客 =====
                //   sN 影袭连刺  Dash → MeleeHitbox（贴身五连快刺，不该往前冲）
                //   sS 瞬影突进  Dash（保持，冲刺斩是设计本意）
                //   sD 毒刃落    MeleeHitbox（保持，范围由特效决定）
                case "FD_Rogue":
                    Set(fd.specialNeutral, SpecialKind.MeleeHitbox); // 影袭连刺：原地连刺
                    if (fd.specialNeutral != null) fd.specialNeutral.dashSpeed = 0f;
                    Set(fd.specialSide, SpecialKind.Dash);           // 瞬影突进：保持冲刺
                    if (fd.specialSide != null) fd.specialSide.dashSpeed = 18f;
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);
                    ClearPrefab(fd.specialNeutral);                  // 原 Fireball 无用
                    ClearPrefab(fd.specialSide);                     // 原 Shockwave 无用（Dash 不读但保持干净）
                    ClearPrefab(fd.specialDown);                     // 原 Stone 无用
                    break;

                // ===== 射手：远程 + 地面陷阱 =====
                //   sN 穿云箭    Projectile（保持）
                //   sS 裂空连矢  Projectile（保持）
                //   sD 荆棘阱    Projectile → MeleeHitbox（地面布陷阱定身，不是射一箭）
                case "FD_Archer":
                    Set(fd.specialNeutral, SpecialKind.Projectile);
                    Set(fd.specialSide, SpecialKind.Projectile);
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);    // 荆棘阱：地面陷阱
                    if (fd.specialDown != null)
                    {
                        // 陷阱布在脚下偏前，不是身前空中
                        fd.specialDown.hitboxOffset = new Vector2(0.9f, 0.15f);
                    }
                    ClearPrefab(fd.specialDown);                     // 原 Arrow_Projectile 无用
                    break;

                // ===== 法师：法术投掷 =====
                //   sN 炎爆术    Charge → Projectile（掷出爆炸火球，不是蓄力）
                //   sS 冰晶枪    Charge → Projectile（掷出穿透冰枪，不是蓄力）
                //   sD 虚空吞噬  MeleeHitbox（保持，地面黑洞范围，大小由特效决定）
                case "FD_Mage":
                    Set(fd.specialNeutral, SpecialKind.Projectile);
                    Set(fd.specialSide, SpecialKind.Projectile);
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);
                    if (fd.specialDown != null)
                    {
                        // 黑洞压在地面：判定居中偏下
                        fd.specialDown.hitboxOffset = new Vector2(0.8f, 0.5f);
                    }
                    if (fd.specialNeutral != null) fd.specialNeutral.chargeMaxMultiplier = 1f;
                    if (fd.specialSide != null) fd.specialSide.chargeMaxMultiplier = 1f;
                    ClearPrefab(fd.specialDown);                     // 原 Fireball 无用
                    break;
            }

            EditorUtility.SetDirty(fd);
            Debug.Log($"[SpecialKind] {fdName} 已分配");
        }

        private static void Set(AttackData a, SpecialKind k)
        {
            if (a == null) return;
            a.specialKind = k;
        }

        // 【做什么】清掉近战招上残留的 projectilePrefab
        // 【为什么】MeleeHitbox/Charge(无弹)/Dash/Reflect 分支都不读这个字段，
        //   但留着会在日后把 kind 改回 LegacyAuto 或 Charge 时静默变成"扔弹"。
        private static void ClearPrefab(AttackData a)
        {
            if (a == null) return;
            a.projectilePrefab = null;
        }

        private static string FindPath(string fdName)
        {
            foreach (var g in AssetDatabase.FindAssets(fdName + " t:FighterData"))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (System.IO.Path.GetFileNameWithoutExtension(p) == fdName) return p;
            }
            return null;
        }
    }
}
