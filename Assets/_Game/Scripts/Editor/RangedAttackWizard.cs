#if UNITY_EDITOR
// ============================================================
// RangedAttackWizard — 远程职业普通攻击向导
// 职责：把射手 / 法师的普通技（jab / tilt / smash / aerial 共 14 槽）改成远程：
//   ① rangedAttack = true（引擎侧由 HitboxEventRelay 在动画事件 Activate 时改走发射分支）
//   ② projectilePrefab = 箭 / 火球
//   ③ projectileSpawnOffset / projectileSpeed 按招式轻重分档
//
// 【为什么】这两个职业原本的普通技共用剑系近战挥砍，与"远程职业"定位完全不符。
//   引擎原本只有必杀会生成投射物（FighterController.TrySpecial），普通技没有远程通路，
//   所以这次同时补了引擎侧分支（SpawnNormalProjectile）。
//
// 【手感约定】不改任何帧数表：起手/持续/收招、动画事件位置全部沿用，
//   发射时机就是原本判定框亮起的瞬间 —— 只换判定形态，不改节奏。
//
// 菜单：Tools → SuperSmashLike → 远程普通技/应用到射手与法师（写入）
//                            /还原为近战（写入）
// ============================================================
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using SuperSmashLike.Core;   // FighterData / AttackData 都在 SuperSmashLike.Core 下

namespace SuperSmashLike.EditorTools
{
    public static class RangedAttackWizard
    {
        #region 1. 配置

        private const string DataDir = "Assets/_Game/ScriptableObjects/Characters";
        private const string ArrowPath = "Assets/_Game/Prefabs/Projectiles/Arrow_Projectile.prefab";
        private const string FireballPath = "Assets/_Game/Prefabs/Projectiles/Fireball.prefab";

        // 普通技 14 槽（必杀 / 投掷 / 抓取不在内）
        private static readonly string[] NormalSlots =
        {
            "jab1", "jab2", "jab3",
            "tiltSide", "tiltUp", "tiltDown",
            "smashSide", "smashUp", "smashDown",
            "aerialNeutral", "aerialForward", "aerialBack", "aerialUp", "aerialDown",
        };

        // 轻/中/重三档：出场位置（相对脚底）与弹速
        private struct Tier { public Vector2 offset; public float speed; }
        private static Tier TierOf(string slot)
        {
            if (slot.StartsWith("jab")) return new Tier { offset = new Vector2(0.55f, 1.00f), speed = 16f };
            if (slot.StartsWith("smash")) return new Tier { offset = new Vector2(0.70f, 1.05f), speed = 21f };
            if (slot.StartsWith("aerial")) return new Tier { offset = new Vector2(0.55f, 0.85f), speed = 15f };
            return new Tier { offset = new Vector2(0.60f, 1.00f), speed = 17f };   // tilt
        }

        private class Profile
        {
            public string assetName;
            public string projectilePath;
            public float speedScale = 1f;      // 法师的火球比箭慢，整体乘一个系数
        }

        private static readonly Profile[] Profiles =
        {
            new Profile { assetName = "FD_Archer", projectilePath = ArrowPath,  speedScale = 1.00f },
            new Profile { assetName = "FD_Mage",   projectilePath = FireballPath, speedScale = 0.62f },
        };

        #endregion

        #region 2. 菜单

        [MenuItem("Tools/SuperSmashLike/远程普通技/应用到射手与法师（写入）", false, 220)]
        private static void MenuApply() { Apply(true); }

        [MenuItem("Tools/SuperSmashLike/远程普通技/还原为近战（写入）", false, 221)]
        private static void MenuRevert() { Apply(false); }

        #endregion

        #region 3. 实现

        private static void Apply(bool ranged)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var p in Profiles)
            {
                var fd = FindFighterData(p.assetName);
                if (fd == null) { sb.Append(p.assetName).Append(": 资产未找到\n"); continue; }

                var proj = ranged ? AssetDatabase.LoadAssetAtPath<GameObject>(p.projectilePath) : null;
                if (ranged && proj == null)
                {
                    sb.Append(p.assetName).Append(": 弹种缺失 ").Append(p.projectilePath).Append('\n');
                    continue;
                }

                int n = 0;
                var type = fd.GetType();
                foreach (var slot in NormalSlots)
                {
                    var f = type.GetField(slot);
                    if (f == null) { sb.Append("  槽位缺失: ").Append(slot).Append('\n'); continue; }
                    var ad = f.GetValue(fd) as AttackData;
                    if (ad == null) continue;

                    ad.rangedAttack = ranged;
                    if (ranged)
                    {
                        var t = TierOf(slot);
                        ad.projectilePrefab = proj;
                        ad.projectileSpawnOffset = t.offset;
                        ad.projectileSpeed = t.speed * p.speedScale;
                    }
                    else
                    {
                        ad.projectilePrefab = null;
                        ad.projectileSpawnOffset = Vector2.zero;
                        ad.projectileSpeed = 12f;
                    }
                    n++;
                }
                EditorUtility.SetDirty(fd);
                sb.Append(p.assetName).Append(ranged ? " → 远程 " : " → 近战 ").Append(n).Append(" 槽\n");
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[RangedAttackWizard]\n" + sb);
        }

        private static FighterData FindFighterData(string assetName)
        {
            foreach (var g in AssetDatabase.FindAssets("t:FighterData", new[] { DataDir }))
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                if (System.IO.Path.GetFileNameWithoutExtension(path) == assetName)
                    return AssetDatabase.LoadAssetAtPath<FighterData>(path);
            }
            return null;
        }

        #endregion
    }
}
#endif
