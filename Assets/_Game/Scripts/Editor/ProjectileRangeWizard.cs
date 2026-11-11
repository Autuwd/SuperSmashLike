using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

// ============================================================
// ProjectileRangeWizard — 远程普攻/必杀的射程落地（M14·任务③）
//
// 【解决什么问题】
//   射手/法师的普通技改成发射弹体后，弹体沿用了预制体的 lifeTime = 2 秒，
//   配 15~16 的弹速 ⇒ 射程 30 单位，等于横穿整个舞台，
//   "短程弹幕"的定位完全没体现出来。
//   另外 Arrow_Projectile 的碰撞盒是 11.24 x 1.28（约 11 单位长），
//   一支箭能扫掉半张地图。
//
// 【怎么解】
//   给 AttackData 补 projectileRange 字段（世界单位，0 = 不限），
//   引擎侧 Projectile.ApplyRange() 按 range / speed 反算 lifeTime，
//   于是"射程"变成可以直接配的数字，弹速怎么调射程都不会漂。
//
// 【数值来源】技能体系重构方案.md：射手普攻射程 7、法师 6；
//   射手必杀射程 18 / 14，法师必杀射程 15 / 16。
//
// 菜单：SuperSmashLike/56. Set Projectile Ranges
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class ProjectileRangeWizard
    {
        // 14 个普通技槽位
        private static readonly string[] NormalSlots =
        {
            "jab1", "jab2", "jab3",
            "tiltSide", "tiltUp", "tiltDown",
            "smashSide", "smashUp", "smashDown",
            "aerialNeutral", "aerialForward", "aerialBack", "aerialUp", "aerialDown",
        };

        // 角色 → 普攻射程
        private static readonly Dictionary<string, float> NormalRange = new Dictionary<string, float>
        {
            ["Archer"] = 7f,
            ["Mage"]   = 6f,
        };

        // ============================================================
        // 【M14·tiltDown 专属技】方案 §3.3 六个 tiltDown 里，射手与法师还没对上：
        //   射手「箭雨踏」= 低身向地面射扇形短箭，**射程只要 4**（不是普攻通用的 7）
        //   法师「霜绽」  = 脚下霜花炸开，**根本不是弹道技**，要清掉弹体改近战判定
        // 其它四角色（剑士下段斩/圣骑士盾压/游侠毒匕/野蛮人地裂踏）本来就是近战，无需处理。
        // ============================================================
        private static readonly Dictionary<string, float> SlotRangeOverride = new Dictionary<string, float>
        {
            ["Archer.tiltDown"] = 4f,   // 箭雨踏：贴地短射
        };

        // 需要从"远程弹道"改回"近战地面判定"的普通技槽
        private static readonly HashSet<string> MakeMelee = new HashSet<string>
        {
            "Mage.tiltDown",            // 霜绽：脚下霜花，无弹道
        };

        // ============================================================
        // 【M15·按方向区分弹道】此前射手/法师的 12 个普攻槽共用同一支弹、launchAngle 恒为 0，
        //   于是「上 A / 下 A / 左 A / 右 A」打出来一模一样 —— 玩家看不出这是四个不同的招。
        // 【做法】给每个槽位配发射角度，值以"面朝右"为基准（-1 朝向时由 Init 镜像）：
        //   上方向系 → 大角度仰射，落地成弧；下方向系 → 俯射；左右 → 略微上/下压。
        // 【为什么 aerialForward 给 +12】空中前 A 略向上挑，和地面 tiltSide 区分开。
        // ============================================================
        private static readonly Dictionary<string, float> SlotAngle = new Dictionary<string, float>
        {
            ["jab1"]          = 0f,
            ["jab2"]          = 0f,
            ["jab3"]          = 4f,
            ["tiltSide"]      = 0f,
            ["tiltUp"]        = 60f,
            ["tiltDown"]      = -55f,
            ["smashSide"]     = 0f,
            ["smashUp"]       = 72f,
            ["smashDown"]     = -65f,
            ["aerialNeutral"] = 25f,
            ["aerialForward"] = 12f,
            ["aerialBack"]    = -12f,
            ["aerialUp"]      = 80f,
            ["aerialDown"]    = -85f,
        };

        // 角色 → 必杀槽位 → 射程（只列真正发射弹体的必杀）
        private static readonly Dictionary<string, Dictionary<string, float>> SpecialRange =
            new Dictionary<string, Dictionary<string, float>>
            {
                ["Archer"] = new Dictionary<string, float>
                {
                    ["specialNeutral"] = 18f,   // 穿云箭
                    ["specialSide"]    = 14f,   // 裂空连矢
                },
                ["Mage"] = new Dictionary<string, float>
                {
                    ["specialNeutral"] = 15f,   // 炎爆术
                    ["specialSide"]    = 16f,   // 冰晶枪
                },
            };

        private static readonly string[] Characters =
        {
            "Archer", "Barbarian", "Knight", "Mage", "Paladin", "Rogue",
        };

        [MenuItem("SuperSmashLike/56. Set Projectile Ranges", false, 560)]
        public static void ApplyRanges()
        {
            var sb = new StringBuilder();
            int ok = 0, skipped = 0;

            foreach (var charName in Characters)
            {
                string fdPath = $"Assets/_Game/ScriptableObjects/Characters/FD_{charName}.asset";
                var fd = AssetDatabase.LoadAssetAtPath<SuperSmashLike.Core.FighterData>(fdPath);
                if (fd == null)
                {
                    sb.AppendLine($"[失败] 找不到 {fdPath}");
                    continue;
                }

                var so = new SerializedObject(fd);
                bool dirty = false;

                // ---- 普通技 ----
                if (NormalRange.TryGetValue(charName, out float nr))
                {
                    foreach (var slot in NormalSlots)
                    {
                        var ad = GetAttackData(fd, slot);
                        if (ad == null) continue;

                        string key = $"{charName}.{slot}";

                        // ① 改回近战地面判定（法师霜绽）
                        if (MakeMelee.Contains(key))
                        {
                            SetBool(so, slot, "rangedAttack", false);
                            SetObject(so, slot, "projectilePrefab", null);
                            SetFloat(so, slot, "projectileRange", 0f);
                            ok++;
                            sb.AppendLine($"  [改近战] {key,-22} 清弹体 → 脚下范围判定");
                            continue;
                        }

                        if (ad.projectilePrefab == null)
                        {
                            sb.AppendLine($"  [跳过] {charName}.{slot}: 没配 projectilePrefab");
                            skipped++;
                            continue;
                        }

                        // ② 按槽位覆盖射程（射手箭雨踏 7 → 4）
                        float range = SlotRangeOverride.TryGetValue(key, out float ov) ? ov : nr;
                        SetFloat(so, slot, "projectileRange", range);

                        // 【M15】按方向写发射角 —— 上下左右不再打同一发平射弹
                        float angle = SlotAngle.TryGetValue(slot, out float a) ? a : 0f;
                        SetFloat(so, slot, "projectileAngle", angle);
                        SetFloat(so, slot, "launchAngle", angle);   // 兼容弹体预制体上的旧字段

                        ok++;
                        sb.AppendLine($"  [普攻] {key,-22} prefab={ad.projectilePrefab.name,-18} " +
                                      $"speed={ad.projectileSpeed,-5} 射程={range,-4} 角度={angle}" +
                                      (ov > 0f ? "  ← 槽位覆盖" : ""));
                    }
                }

                // ---- 必杀 ----
                if (SpecialRange.TryGetValue(charName, out var table))
                {
                    foreach (var kv in table)
                    {
                        var ad = GetAttackData(fd, kv.Key);
                        if (ad == null)
                        {
                            sb.AppendLine($"  [失败] {charName}.{kv.Key}: 字段不存在");
                            continue;
                        }
                        if (ad.projectilePrefab == null)
                        {
                            sb.AppendLine($"  [跳过] {charName}.{kv.Key}: 没配 projectilePrefab");
                            skipped++;
                            continue;
                        }

                        SetFloat(so, kv.Key, "projectileRange", kv.Value);
                        ok++;
                        sb.AppendLine($"  [必杀] {charName}.{kv.Key,-14} prefab={ad.projectilePrefab.name,-18} " +
                                      $"speed={ad.projectileSpeed,-5} 射程={kv.Value}");
                    }
                }

                if (dirty) EditorUtility.SetDirty(fd);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(fd);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ProjectileRangeWizard] 射程落地完成：写入 {ok} 项 / 跳过 {skipped} 项\n{sb}");
        }

        // ============================================================
        // 工具：按槽位名找到 AttackData 字段并写它下面的 float 子字段
        // 【为什么用 SerializedObject】直接改 AttackData 上的 float 不会标脏资产，
        //   必须走 SerializedObject 才能正确持久化（AttackData 是普通 class，不是 UnityEngine.Object）
        // ============================================================
        private static void SetFloat(SerializedObject so, string slot, string field, float value)
        {
            var prop = so.FindProperty(slot);
            if (prop == null) return;
            var sub = prop.FindPropertyRelative(field);
            if (sub == null) return;
            sub.floatValue = value;
        }

        private static void SetBool(SerializedObject so, string slot, string field, bool value)
        {
            var prop = so.FindProperty(slot);
            if (prop == null) return;
            var sub = prop.FindPropertyRelative(field);
            if (sub == null) return;
            sub.boolValue = value;
        }

        private static void SetObject(SerializedObject so, string slot, string field, UnityEngine.Object value)
        {
            var prop = so.FindProperty(slot);
            if (prop == null) return;
            var sub = prop.FindPropertyRelative(field);
            if (sub == null) return;
            sub.objectReferenceValue = value;
        }

        private static SuperSmashLike.Core.AttackData GetAttackData(object fd, string field)
        {
            if (fd == null) return null;
            var f = fd.GetType().GetField(field,
                BindingFlags.Public | BindingFlags.Instance);
            return f?.GetValue(fd) as SuperSmashLike.Core.AttackData;
        }

        // ============================================================
        // 附带：把两支弹的预制体碰撞盒对齐视觉（清掉 11 单位长的历史遗留 Collider 尺寸）
        // 引擎侧现在会用 SetHitSize 按特效实际尺寸覆盖，这里只是把"预制体原样"这个退路也修好，
        // 免得将来有别的调用方直接用预制体而不经过 SetHitSize。
        // ============================================================
        [MenuItem("SuperSmashLike/56b. Reset Projectile Prefab Colliders", false, 561)]
        public static void ResetPrefabColliders()
        {
            var sb = new StringBuilder();
            // 每支弹按像素素材原始尺寸（帧宽 * 0.03 世界单位/像素）
            var targets = new Dictionary<string, Vector2>
            {
                ["Arrow_Projectile"] = new Vector2(112 * 0.03f, 32 * 0.03f),   // 3.36 x 0.96
                ["Fireball"]         = new Vector2(136 * 0.03f, 56 * 0.03f),   // 4.08 x 1.68
            };

            foreach (var kv in targets)
            {
                var guids = AssetDatabase.FindAssets(kv.Key + " t:Prefab",
                    new[] { "Assets/_Game/Prefabs/Projectiles" });
                foreach (var g in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(g);
                    var root = PrefabUtility.LoadPrefabContents(path);
                    var col = root.GetComponent<BoxCollider2D>();
                    if (col == null)
                    {
                        PrefabUtility.UnloadPrefabContents(root);
                        sb.AppendLine($"  [跳过] {path}: 没有 BoxCollider2D");
                        continue;
                    }

                    Vector2 old = col.size;
                    col.size = kv.Value;
                    col.offset = Vector2.zero;

                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    PrefabUtility.UnloadPrefabContents(root);
                    sb.AppendLine($"  [OK] {path}: collider {old} → {kv.Value}");
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ProjectileRangeWizard] 弹体碰撞盒对齐完成\n{sb}");
        }
    }
}
