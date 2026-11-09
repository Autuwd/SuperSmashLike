#if UNITY_EDITOR
// ============================================================
// AnimBatchEntry — 批处理入口（编辑器未打开时用命令行跑）
// 用法：
//   Unity.exe -batchmode -quit -projectPath <工程> \
//     -executeMethod SuperSmashLike.EditorTools.AnimBatchEntry.RunAll -logFile <日志>
//
// 【为什么需要它】CharacterAnimSetWizard 的入口都是 private（菜单用），
//   命令行 -executeMethod 只能调 public static；这里做一层公开转发。
// ============================================================
using System;
using System.Reflection;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEngine;

namespace SuperSmashLike.EditorTools
{
    public static class AnimBatchEntry
    {
        /// <summary>① 把 External/Mixamo 下所有 FBX 导入为 Humanoid</        /// </summary>
        public static void ImportMixamo()
        {
            int human = 0, changed = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { "Assets/External/Mixamo" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var mi = AssetImporter.GetAtPath(path) as ModelImporter;
                if (mi == null) continue;
                if (mi.animationType == ModelImporterAnimationType.Human) { human++; continue; }
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.importAnimation = true;
                mi.SaveAndReimport();
                changed++;
            }
            Debug.Log($"[AnimBatch] Mixamo 导入完成：已是 Human {human} 个，新转换 {changed} 个。");
        }

        /// <summary>② 重新生成 6 角色的 18 槽剪辑并组装控制器</summary>
        public static void RunAll()
        {
            ImportMixamo();

            // 反射调用私有的 RunAll（菜单入口）
            var t = typeof(CharacterAnimSetWizard);
            var m = t.GetMethod("RunAll", BindingFlags.NonPublic | BindingFlags.Static);
            if (m == null)
            {
                Debug.LogError("[AnimBatch] 找不到 CharacterAnimSetWizard.RunAll");
                return;
            }
            m.Invoke(null, null);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AnimBatch] 角色动画生成完成。");
        }

        /// <summary>③ 只跑"职业武器修正"（弓 + 宝石法杖）</        /// </summary>
        public static void Weapons()
        {
            var t = typeof(WeaponWizard);
            var m = t.GetMethod("MenuAll", BindingFlags.NonPublic | BindingFlags.Static);
            if (m != null) m.Invoke(null, null);
            AssetDatabase.SaveAssets();
            Debug.Log("[AnimBatch] 武器修正完成。");
        }

        /// <summary>④ 远程普通技（射手放箭 / 法师放火球）</        /// </summary>
        public static void Ranged()
        {
            var t = typeof(RangedAttackWizard);
            var m = t.GetMethod("MenuApply", BindingFlags.NonPublic | BindingFlags.Static);
            if (m != null) m.Invoke(null, null);
            AssetDatabase.SaveAssets();
            Debug.Log("[AnimBatch] 远程普通技应用完成。");
        }

        /// <summary>⑤ 一次性全部跑完（推荐）</        /// </summary>
        public static void Everything()
        {
            ImportMixamo();
            Weapons();
            Ranged();
            RunAll();
            Debug.Log("[AnimBatch] ===== 全部完成 =====");
        }
    }
}
#endif
