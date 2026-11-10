using System.Collections.Generic;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEngine;

// ============================================================
// PixelFxBindWizard — 把 pixelfx 特效绑定到 6 角色的招式数据（M14）
// 职责：按《技能体系重构方案》把每个角色的 23 个槽位写入 pixelFxId
// 使用：SuperSmashLike → 53. Bind PixelFx to AttackData
//       或 -executeMethod SuperSmashLike.EditorTools.PixelFxBindWizard.Run
//
// 【幂等】可重复运行，每次都会按本表覆盖 pixelFxId
// 【注意】只改特效 id，不动伤害/帧数/位移（那是另一步）
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class PixelFxBindWizard
    {
        private const string CharDir = "Assets/_Game/ScriptableObjects/Characters";

        [MenuItem("SuperSmashLike/53. Bind PixelFx to AttackData", false, 53)]
        public static void Run() => BindAll();

        public static void BindAll()
        {
            int total = 0, touched = 0;

            foreach (var (name, table) in BindTables())
            {
                string path = $"{CharDir}/FD_{name}.asset";
                var fd = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (fd == null) { Debug.LogWarning($"[PixelFxBind] 缺失 {path}"); continue; }

                var so = new SerializedObject(fd);
                foreach (var (slot, fxId) in table)
                {
                    var prop = so.FindProperty(slot);
                    if (prop == null) { continue; }
                    var idProp = prop.FindPropertyRelative("pixelFxId");
                    if (idProp == null) { continue; }

                    total++;
                    if (idProp.stringValue != fxId)
                    {
                        idProp.stringValue = fxId;
                        touched++;
                    }
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(fd);
                Debug.Log($"[PixelFxBind] {name}: {table.Count} 个槽位已绑定");
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[PixelFxBind] 完成：共 {total} 个槽位，实际改写 {touched} 个");
        }

        // ==================== 绑定表 ====================

        private static IEnumerable<(string, List<(string, string)>)> BindTables()
        {
            // ---------- 射手 Archer ----------
            // 普攻=短程弹幕（挖改 thrust/sword→箭），必杀按方案表
            yield return ("Archer", new List<(string, string)>
            {
                ("jab1", PixelFxLibrary.ArrowShot),
                ("jab2", PixelFxLibrary.ArrowShot),
                ("jab3", PixelFxLibrary.ArrowShot),
                ("tiltSide", PixelFxLibrary.ArrowShot),
                ("tiltUp", PixelFxLibrary.ArrowShot),
                ("tiltDown", PixelFxLibrary.ArrowShot),
                ("smashSide", PixelFxLibrary.FlareBurst),
                ("smashUp", PixelFxLibrary.ArrowShot),
                ("smashDown", PixelFxLibrary.ArrowShot),
                ("aerialNeutral", PixelFxLibrary.ArrowShot),
                ("aerialForward", PixelFxLibrary.ArrowShot),
                ("aerialBack", PixelFxLibrary.ArrowShot),
                ("aerialUp", PixelFxLibrary.ArrowShot),
                ("aerialDown", PixelFxLibrary.ArrowShot),
                ("specialNeutral", PixelFxLibrary.ArrowShot),
                ("specialSide", PixelFxLibrary.FlareBurst),
                ("specialUp", PixelFxLibrary.SummonRise),
                ("specialDown", PixelFxLibrary.RootSnare),
                ("grab", PixelFxLibrary.BluntHit),
                ("throwForward", PixelFxLibrary.CritHit),
                ("throwBack", PixelFxLibrary.CritHit),
                ("throwUp", PixelFxLibrary.CritHit),
                ("throwDown", PixelFxLibrary.CritHit),
            });

            // ---------- 法师 Mage ----------
            yield return ("Mage", new List<(string, string)>
            {
                ("jab1", PixelFxLibrary.Fireball),
                ("jab2", PixelFxLibrary.Fireball),
                ("jab3", PixelFxLibrary.Fireball),
                ("tiltSide", PixelFxLibrary.FrostNova),
                ("tiltUp", PixelFxLibrary.Fireball),
                ("tiltDown", PixelFxLibrary.FrostNova),
                ("smashSide", PixelFxLibrary.Fireball),
                ("smashUp", PixelFxLibrary.Fireball),
                ("smashDown", PixelFxLibrary.FrostNova),
                ("aerialNeutral", PixelFxLibrary.FrostNova),
                ("aerialForward", PixelFxLibrary.Fireball),
                ("aerialBack", PixelFxLibrary.Fireball),
                ("aerialUp", PixelFxLibrary.Fireball),
                ("aerialDown", PixelFxLibrary.FrostNova),
                ("specialNeutral", PixelFxLibrary.Fireball),
                ("specialSide", PixelFxLibrary.IceLance),
                ("specialUp", PixelFxLibrary.LightningStrike),
                ("specialDown", PixelFxLibrary.VoidOrb),
                ("grab", PixelFxLibrary.BluntHit),
                ("throwForward", PixelFxLibrary.CritHit),
                ("throwBack", PixelFxLibrary.CritHit),
                ("throwUp", PixelFxLibrary.CritHit),
                ("throwDown", PixelFxLibrary.CritHit),
            });

            // ---------- 游侠 Rogue ----------
            yield return ("Rogue", new List<(string, string)>
            {
                ("jab1", PixelFxLibrary.DaggerFlurry),
                ("jab2", PixelFxLibrary.DaggerFlurry),
                ("jab3", PixelFxLibrary.Thrust),
                ("tiltSide", PixelFxLibrary.DoubleSlash),
                ("tiltUp", PixelFxLibrary.Uppercut),
                ("tiltDown", PixelFxLibrary.AcidSplash),
                ("smashSide", PixelFxLibrary.HeavyCleave),
                ("smashUp", PixelFxLibrary.Uppercut),
                ("smashDown", PixelFxLibrary.HeavyCleave),
                ("aerialNeutral", PixelFxLibrary.SpinSlash),
                ("aerialForward", PixelFxLibrary.SwordSlash),
                ("aerialBack", PixelFxLibrary.SwordSlash),
                ("aerialUp", PixelFxLibrary.Uppercut),
                ("aerialDown", PixelFxLibrary.BulletImpact),
                ("specialNeutral", PixelFxLibrary.DaggerFlurry),
                ("specialSide", PixelFxLibrary.BlinkIn),
                ("specialUp", PixelFxLibrary.ShadowTendrils),
                ("specialDown", PixelFxLibrary.PoisonCloud),
                ("grab", PixelFxLibrary.BluntHit),
                ("throwForward", PixelFxLibrary.CritHit),
                ("throwBack", PixelFxLibrary.CritHit),
                ("throwUp", PixelFxLibrary.CritHit),
                ("throwDown", PixelFxLibrary.CritHit),
            });

            // ---------- 剑士 Knight ----------
            yield return ("Knight", new List<(string, string)>
            {
                ("jab1", PixelFxLibrary.SwordSlash),
                ("jab2", PixelFxLibrary.SwordSlash),
                ("jab3", PixelFxLibrary.Thrust),
                ("tiltSide", PixelFxLibrary.DoubleSlash),
                ("tiltUp", PixelFxLibrary.Uppercut),
                ("tiltDown", PixelFxLibrary.SwordSlash),
                ("smashSide", PixelFxLibrary.HeavyCleave),
                ("smashUp", PixelFxLibrary.Uppercut),
                ("smashDown", PixelFxLibrary.HeavyCleave),
                ("aerialNeutral", PixelFxLibrary.SpinSlash),
                ("aerialForward", PixelFxLibrary.SwordSlash),
                ("aerialBack", PixelFxLibrary.SwordSlash),
                ("aerialUp", PixelFxLibrary.Uppercut),
                ("aerialDown", PixelFxLibrary.BulletImpact),
                ("specialNeutral", PixelFxLibrary.Thrust),
                ("specialSide", PixelFxLibrary.DoubleSlash),
                ("specialUp", PixelFxLibrary.Uppercut),
                ("specialDown", PixelFxLibrary.HeavyCleave),
                ("grab", PixelFxLibrary.BluntHit),
                ("throwForward", PixelFxLibrary.CritHit),
                ("throwBack", PixelFxLibrary.CritHit),
                ("throwUp", PixelFxLibrary.CritHit),
                ("throwDown", PixelFxLibrary.CritHit),
            });

            // ---------- 圣骑士 Paladin ----------
            yield return ("Paladin", new List<(string, string)>
            {
                ("jab1", PixelFxLibrary.Thrust),
                ("jab2", PixelFxLibrary.Thrust),
                ("jab3", PixelFxLibrary.Thrust),
                ("tiltSide", PixelFxLibrary.DoubleSlash),
                ("tiltUp", PixelFxLibrary.Uppercut),
                ("tiltDown", PixelFxLibrary.BluntHit),
                ("smashSide", PixelFxLibrary.Blessing),
                ("smashUp", PixelFxLibrary.Uppercut),
                ("smashDown", PixelFxLibrary.HeavyCleave),
                ("aerialNeutral", PixelFxLibrary.SpinSlash),
                ("aerialForward", PixelFxLibrary.SwordSlash),
                ("aerialBack", PixelFxLibrary.SwordSlash),
                ("aerialUp", PixelFxLibrary.Uppercut),
                ("aerialDown", PixelFxLibrary.BulletImpact),
                ("specialNeutral", PixelFxLibrary.DivineShield),
                ("specialSide", PixelFxLibrary.CritHit),
                ("specialUp", PixelFxLibrary.LightningStrike),
                ("specialDown", PixelFxLibrary.Blessing),
                ("grab", PixelFxLibrary.BluntHit),
                ("throwForward", PixelFxLibrary.CritHit),
                ("throwBack", PixelFxLibrary.CritHit),
                ("throwUp", PixelFxLibrary.CritHit),
                ("throwDown", PixelFxLibrary.CritHit),
            });

            // ---------- 野蛮人 Barbarian ----------
            yield return ("Barbarian", new List<(string, string)>
            {
                ("jab1", PixelFxLibrary.HammerSmash),
                ("jab2", PixelFxLibrary.HammerSmash),
                ("jab3", PixelFxLibrary.HammerSmash),
                ("tiltSide", PixelFxLibrary.HeavyCleave),
                ("tiltUp", PixelFxLibrary.Uppercut),
                ("tiltDown", PixelFxLibrary.Quake),
                ("smashSide", PixelFxLibrary.HeavyCleave),
                ("smashUp", PixelFxLibrary.Uppercut),
                ("smashDown", PixelFxLibrary.EarthSpike),
                ("aerialNeutral", PixelFxLibrary.HammerSmash),
                ("aerialForward", PixelFxLibrary.HammerSmash),
                ("aerialBack", PixelFxLibrary.HammerSmash),
                ("aerialUp", PixelFxLibrary.Uppercut),
                ("aerialDown", PixelFxLibrary.EarthSpike),
                ("specialNeutral", PixelFxLibrary.Quake),
                ("specialSide", PixelFxLibrary.HeavyCleave),
                ("specialUp", PixelFxLibrary.EarthSpike),
                ("specialDown", PixelFxLibrary.FlamePillar),
                ("grab", PixelFxLibrary.BluntHit),
                ("throwForward", PixelFxLibrary.CritHit),
                ("throwBack", PixelFxLibrary.CritHit),
                ("throwUp", PixelFxLibrary.CritHit),
                ("throwDown", PixelFxLibrary.CritHit),
            });
        }
    }
}
