using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// ============================================================
// PixelFxTuneWizard — 必杀技数值调整（M14）
// 职责：按《技能体系重构方案》，把 24 个必杀技的
//       动画时长加长、伤害提高、返场位移拉开梯度
// 使用：SuperSmashLike → 54. Tune Special Moves
//
// 【数值规范】
//   普通技：时长 0.2~0.5s，伤害 5~12
//   必杀技：时长 0.8~1.5s（≥2×），伤害 13~22（≥1.8×）
//   返场位移梯度：法师18 / 游侠18 / 射手12 / 剑士10 / 圣骑士7 / 野蛮人6
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class PixelFxTuneWizard
    {
        private const string CharDir = "Assets/_Game/ScriptableObjects/Characters";

        [MenuItem("SuperSmashLike/54. Tune Special Moves", false, 54)]
        public static void Run() => TuneAll();

        // 一条必杀技的调参：槽位 → (伤害, 起手, 持续, 收招, 击飞基础, 击飞成长, 位移距离)
        private class Tune
        {
            public string slot;
            public float damage, startup, active, recovery, kbBase, kbGrow, upDistance;
        }

        private static IEnumerable<(string, List<Tune>)> Tables()
        {
            // ---------- 射手（中远程，位移 12）----------
            yield return ("Archer", new List<Tune>
            {
                new() { slot="specialNeutral", damage=14, startup=0.28f, active=0.18f, recovery=0.44f, kbBase=8.5f, kbGrow=4.2f },
                new() { slot="specialSide",    damage=18, startup=0.32f, active=0.24f, recovery=0.54f, kbBase=9.8f, kbGrow=4.8f },
                new() { slot="specialUp",      damage=6,  startup=0.30f, active=0.20f, recovery=0.70f, kbBase=6.0f, kbGrow=3.0f, upDistance=12f },
                new() { slot="specialDown",    damage=9,  startup=0.40f, active=0.30f, recovery=0.70f, kbBase=7.0f, kbGrow=3.5f },
            });

            // ---------- 法师（返场最强，位移 18）----------
            yield return ("Mage", new List<Tune>
            {
                new() { slot="specialNeutral", damage=16, startup=0.30f, active=0.20f, recovery=0.50f, kbBase=9.0f, kbGrow=4.5f },
                new() { slot="specialSide",    damage=19, startup=0.32f, active=0.22f, recovery=0.56f, kbBase=10.0f, kbGrow=5.0f },
                new() { slot="specialUp",      damage=7,  startup=0.30f, active=0.22f, recovery=0.78f, kbBase=6.5f, kbGrow=3.2f, upDistance=18f },
                new() { slot="specialDown",    damage=11, startup=0.44f, active=0.34f, recovery=0.72f, kbBase=7.5f, kbGrow=3.8f },
            });

            // ---------- 游侠（返场最强，两段共 18）----------
            yield return ("Rogue", new List<Tune>
            {
                new() { slot="specialNeutral", damage=13, startup=0.22f, active=0.16f, recovery=0.42f, kbBase=8.0f, kbGrow=4.0f },
                new() { slot="specialSide",    damage=17, startup=0.24f, active=0.18f, recovery=0.48f, kbBase=9.2f, kbGrow=4.6f, upDistance=8f },
                new() { slot="specialUp",      damage=6,  startup=0.26f, active=0.20f, recovery=0.64f, kbBase=6.0f, kbGrow=3.0f, upDistance=18f },
                new() { slot="specialDown",    damage=10, startup=0.38f, active=0.28f, recovery=0.64f, kbBase=7.0f, kbGrow=3.5f },
            });

            // ---------- 剑士（均衡，位移 10+4）----------
            yield return ("Knight", new List<Tune>
            {
                new() { slot="specialNeutral", damage=15, startup=0.26f, active=0.18f, recovery=0.46f, kbBase=8.5f, kbGrow=4.2f },
                new() { slot="specialSide",    damage=18, startup=0.30f, active=0.22f, recovery=0.48f, kbBase=9.6f, kbGrow=4.8f },
                new() { slot="specialUp",      damage=8,  startup=0.30f, active=0.22f, recovery=0.68f, kbBase=7.0f, kbGrow=3.5f, upDistance=10f },
                new() { slot="specialDown",    damage=12, startup=0.42f, active=0.32f, recovery=0.66f, kbBase=8.0f, kbGrow=4.0f },
            });

            // ---------- 圣骑士（返场弱，位移 7 但全程无敌）----------
            yield return ("Paladin", new List<Tune>
            {
                new() { slot="specialNeutral", damage=16, startup=0.34f, active=0.24f, recovery=0.52f, kbBase=9.0f, kbGrow=4.5f },
                new() { slot="specialSide",    damage=17, startup=0.30f, active=0.20f, recovery=0.50f, kbBase=9.0f, kbGrow=4.5f },
                new() { slot="specialUp",      damage=7,  startup=0.34f, active=0.24f, recovery=0.72f, kbBase=6.5f, kbGrow=3.2f, upDistance=7f },
                new() { slot="specialDown",    damage=8,  startup=0.46f, active=0.36f, recovery=0.68f, kbBase=6.5f, kbGrow=3.2f },
            });

            // ---------- 野蛮人（返场最弱，位移 6）----------
            yield return ("Barbarian", new List<Tune>
            {
                new() { slot="specialNeutral", damage=20, startup=0.40f, active=0.30f, recovery=0.50f, kbBase=11.0f, kbGrow=5.5f },
                new() { slot="specialSide",    damage=22, startup=0.36f, active=0.28f, recovery=0.46f, kbBase=12.0f, kbGrow=6.0f },
                new() { slot="specialUp",      damage=9,  startup=0.38f, active=0.30f, recovery=0.72f, kbBase=7.5f, kbGrow=3.8f, upDistance=6f },
                new() { slot="specialDown",    damage=13, startup=0.48f, active=0.38f, recovery=0.64f, kbBase=8.5f, kbGrow=4.2f },
            });
        }

        public static void TuneAll()
        {
            int total = 0, touched = 0;
            foreach (var (name, tunes) in Tables())
            {
                string path = $"{CharDir}/FD_{name}.asset";
                var fd = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (fd == null) { Debug.LogWarning($"[Tune] 缺失 {path}"); continue; }

                var so = new SerializedObject(fd);
                foreach (var t in tunes)
                {
                    var slot = so.FindProperty(t.slot);
                    if (slot == null) continue;

                    SetFloat(slot, "damage", t.damage, ref touched);
                    SetFloat(slot, "startupTime", t.startup, ref touched);
                    SetFloat(slot, "activeTime", t.active, ref touched);
                    SetFloat(slot, "recoveryTime", t.recovery, ref touched);
                    SetFloat(slot, "knockbackBase", t.kbBase, ref touched);
                    SetFloat(slot, "knockbackGrowth", t.kbGrow, ref touched);
                    if (t.upDistance > 0f)
                        SetFloat(slot, "specialUpDistance", t.upDistance, ref touched);

                    total++;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(fd);
                Debug.Log($"[Tune] {name}: {tunes.Count} 个必杀技已调");
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Tune] 完成：共 {total} 个必杀技槽位，改写字段 {touched} 处");
        }

        private static void SetFloat(SerializedProperty parent, string field, float value, ref int touched)
        {
            var p = parent.FindPropertyRelative(field);
            if (p == null) return;
            if (!Mathf.Approximately(p.floatValue, value))
            {
                p.floatValue = value;
                touched++;
            }
        }
    }
}
