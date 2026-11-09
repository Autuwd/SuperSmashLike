using System.Collections.Generic;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEngine;

// ============================================================
// SpecialKindWizard — M11-7 必杀技语义分配
// 职责：按角色定位把 23 招里的 4 个必杀槽分配 SpecialKind，
//       让"近战角色扔投射物"的矛盾消失，六个角色必杀体验分化。
// 使用：菜单 Tools → SuperSmashLike → 必杀技语义分配
//       或 -batchmode -executeMethod SpecialKindWizard.Run
//
// 【设计】六个角色的必杀分工：
//   Knight    剑士    → 近战判定（剑光斩），SN 突进斩 / SD 上挑 / SS 横扫
//   Paladin   圣骑士  → 反射盾反（SN 可弹投射物）+ 近战
//   Barbarian 野蛮人  → 蓄力重击（按住越久越痛）
//   Rogue     游侠    → 突进（向前冲刺 + 近战判定）
//   Archer    射手    → 投射物（唯一保持远程的）
//   Mage      法师    → 蓄力法术（蓄力后放飞行道具，没弹就走近战）
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class SpecialKindWizard
    {
        [MenuItem("Tools/SuperSmashLike/必杀技语义分配", priority = 201)]
        public static void Run()
        {
            Debug.Log("[SpecialKind] ===== 开始分配 =====");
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
                // ===== 剑士：纯近战判定，靠位移与判定范围体现"剑" =====
                case "FD_Knight":
                    Set(fd.specialNeutral, SpecialKind.MeleeHitbox);
                    Set(fd.specialSide, SpecialKind.Dash);        // 突进斩
                    Set(fd.specialDown, SpecialKind.MeleeHitbox); // 上挑/下劈
                    // 上B 保持位移，无需改
                    if (fd.specialSide != null) fd.specialSide.dashSpeed = 13f;
                    break;

                // ===== 圣骑士：反射盾反是它的核心特色 =====
                case "FD_Paladin":
                    Set(fd.specialNeutral, SpecialKind.Reflect);
                    Set(fd.specialSide, SpecialKind.MeleeHitbox);
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);
                    if (fd.specialNeutral != null)
                    {
                        fd.specialNeutral.canReflectProjectiles = true;
                        // 反射型也需要判定框，否则摆姿势没威胁
                        if (fd.specialNeutral.hitboxSize == Vector2.zero)
                            fd.specialNeutral.hitboxSize = new Vector2(1.3f, 1.0f);
                        if (fd.specialNeutral.hitboxOffset == Vector2.zero)
                            fd.specialNeutral.hitboxOffset = new Vector2(0.6f, 1.1f);
                    }
                    break;

                // ===== 野蛮人：蓄力重击，按住越痛 =====
                case "FD_Barbarian":
                    Set(fd.specialNeutral, SpecialKind.Charge);
                    Set(fd.specialSide, SpecialKind.Charge);
                    Set(fd.specialDown, SpecialKind.Charge);
                    if (fd.specialNeutral != null) fd.specialNeutral.chargeMaxMultiplier = 2.5f;
                    if (fd.specialSide != null) fd.specialSide.chargeMaxMultiplier = 2.5f;
                    if (fd.specialDown != null) fd.specialDown.chargeMaxMultiplier = 2.2f;
                    // 蓄力走近战判定（不投弹），需要判定框
                    EnsureHitbox(fd.specialNeutral, 1.6f, 0.95f, 0.85f, 1.15f);
                    EnsureHitbox(fd.specialSide, 1.7f, 0.95f, 0.9f, 1.15f);
                    EnsureHitbox(fd.specialDown, 1.5f, 1.0f, 0.7f, 1.1f);
                    break;

                // ===== 游侠：突进刺客，速度是特色 =====
                case "FD_Rogue":
                    Set(fd.specialNeutral, SpecialKind.Dash);
                    Set(fd.specialSide, SpecialKind.Dash);
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);
                    if (fd.specialNeutral != null) fd.specialNeutral.dashSpeed = 16f;
                    if (fd.specialSide != null) fd.specialSide.dashSpeed = 18f;
                    EnsureHitbox(fd.specialNeutral, 1.3f, 0.65f, 0.7f, 1.1f);
                    EnsureHitbox(fd.specialSide, 1.3f, 0.65f, 0.7f, 1.1f);
                    break;

                // ===== 射手：唯一保持纯投射物 =====
                case "FD_Archer":
                    Set(fd.specialNeutral, SpecialKind.Projectile);
                    Set(fd.specialSide, SpecialKind.Projectile);
                    Set(fd.specialDown, SpecialKind.Projectile);
                    break;

                // ===== 法师：蓄力法术（有弹就投弹，没弹走近战）=====
                case "FD_Mage":
                    Set(fd.specialNeutral, SpecialKind.Charge);
                    Set(fd.specialSide, SpecialKind.Charge);
                    Set(fd.specialDown, SpecialKind.MeleeHitbox);
                    if (fd.specialNeutral != null) fd.specialNeutral.chargeMaxMultiplier = 2.2f;
                    if (fd.specialSide != null) fd.specialSide.chargeMaxMultiplier = 2.2f;
                    EnsureHitbox(fd.specialDown, 1.1f, 0.85f, 0.6f, 0.9f);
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

        // 【做什么】保证近战类必杀一定有判定框（为 0 时补一个合理默认）
        private static void EnsureHitbox(AttackData a, float w, float h, float ox, float oy)
        {
            if (a == null) return;
            if (a.hitboxSize == Vector2.zero) a.hitboxSize = new Vector2(w, h);
            if (a.hitboxOffset == Vector2.zero) a.hitboxOffset = new Vector2(ox, oy);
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
