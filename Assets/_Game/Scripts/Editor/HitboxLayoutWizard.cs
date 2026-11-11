using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using SuperSmashLike.Core;

namespace SuperSmashLike.EditorTools
{
    // ============================================================
    // 【做什么】批量修正六角色 12 个普攻槽的判定框布局 + 特效锚点
    // 【为什么需要】旧数据有三类结构性问题（实测导出确认）：
    //   1) aerialDown 的 offset.y = 1.08 —— 在身体中段，所以「空下 A」打在身前而不是身下；
    //   2) smashSide/smashUp/smashDown 的 offset 与 size 与 tilt 系列完全相同 ——
    //      轻击与重击的打击范围一模一样，重击没有"更远更狠"的感觉；
    //   3) aerialBack 与 aerialForward 完全相同 —— 后空 A 打的是前面。
    //   另加：给近战招补 fxAnchor，把特效锚点从"判定框中心"独立出来，
    //   否则判地技的框压到地面时特效也一起埋进土里。
    // 【安全】只改这 12 个普攻槽，不碰必杀/投技（它们由各自的向导管理）。
    // ============================================================
    public static class HitboxLayoutWizard
    {
        private const string CharDir = "Assets/_Game/ScriptableObjects/Characters";

        private static readonly string[] Chars =
            { "Archer", "Barbarian", "Knight", "Mage", "Paladin", "Rogue" };

        // 【表】每个槽位的目标偏移（x 会被运行时按朝向翻转）
        // 未列出的槽保持不变。x 正值 = 面朝方向的前方。
        private static readonly Dictionary<string, Vector2> OffsetOverride =
            new Dictionary<string, Vector2>
        {
            // 空下：压到脚下（原来 y=1.08 在身体中段，所以打不到身下的人）
            { "aerialDown",   new Vector2(0.30f, 0.05f) },
            // 空后：翻到身后（原来与 aerialForward 同值，等于往后跳却往前打）
            { "aerialBack",   new Vector2(-0.55f, 1.42f) },
        };

        // 【表】每个槽位的目标尺寸。重击一律比对应的轻击更宽更高更远。
        private static readonly Dictionary<string, Vector2> SizeOverride =
            new Dictionary<string, Vector2>
        {
            { "aerialDown",   new Vector2(1.20f, 1.10f) },   // 纵向长条，覆盖身下
            { "smashSide",    new Vector2(1.55f, 0.85f) },
            { "smashUp",      new Vector2(1.15f, 1.30f) },
            { "smashDown",    new Vector2(1.45f, 0.95f) },
        };

        // 【表】重击相对轻击的前伸倍数 —— 只有 x 乘，y 保持在同一高度
        private static readonly Dictionary<string, string> SmashFromTilt =
            new Dictionary<string, string>
        {
            { "smashSide", "tiltSide" },
            { "smashUp",   "tiltUp"   },
            { "smashDown", "tiltDown" },
        };

        [MenuItem("SuperSmashLike/61. Fix Hitbox Layouts (+Fx Anchor)", false, 610)]
        public static void FixAll()
        {
            var sb = new StringBuilder();
            sb.AppendLine("[HitboxLayoutWizard] 开始修正判定框布局");

            int changed = 0, charsDone = 0;
            foreach (var cn in Chars)
            {
                string path = $"{CharDir}/FD_{cn}.asset";
                var fd = AssetDatabase.LoadAssetAtPath<FighterData>(path);
                if (fd == null) { sb.AppendLine($"  !! 找不到 {path}"); continue; }

                var t = typeof(FighterData);
                changed += FixSlot(fd, t, "aerialDown", sb, cn);
                changed += FixSlot(fd, t, "aerialBack", sb, cn);

                // 重击：先读对应轻击，再放大前伸
                foreach (var kv in SmashFromTilt)
                {
                    var tilt = Get(t, fd, kv.Value);
                    var smash = Get(t, fd, kv.Key);
                    if (tilt == null || smash == null) continue;

                    smash.hitboxOffset = new Vector2(tilt.hitboxOffset.x * 1.30f, tilt.hitboxOffset.y);
                    if (SizeOverride.TryGetValue(kv.Key, out var sz)) smash.hitboxSize = sz;

                    // 重击特效锚点比轻击再往前一点，视觉上"挥得更远"
                    smash.useFxAnchor = true;
                    smash.fxAnchor = new Vector2(smash.hitboxOffset.x * 0.85f,
                                                 Mathf.Max(smash.hitboxOffset.y, 0.90f));
                    changed++;
                    sb.AppendLine($"  [{cn}] {kv.Key,-12} off=({smash.hitboxOffset.x:F2},{smash.hitboxOffset.y:F2}) " +
                                  $"size=({smash.hitboxSize.x:F2},{smash.hitboxSize.y:F2})  ← 由 {kv.Value} 放大 1.30x");
                }

                // 其余近战招补 fxAnchor（不动判定框，只让特效锚点脱离判定框中心）
                foreach (var slot in new[] { "jab1", "jab2", "jab3", "tiltSide", "tiltUp", "tiltDown" })
                {
                    var ad = Get(t, fd, slot);
                    if (ad == null) continue;
                    ad.useFxAnchor = true;
                    // 判定框中心通常贴地/贴腰，特效抬高到胸口高度更自然；x 收 0.85 让爆发点靠近身体
                    ad.fxAnchor = new Vector2(ad.hitboxOffset.x * 0.85f,
                                              Mathf.Max(ad.hitboxOffset.y, 0.90f));
                    changed++;
                }

                EditorUtility.SetDirty(fd);
                charsDone++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            sb.AppendLine($"[HitboxLayoutWizard] 完成：{charsDone} 个角色，{changed} 处改动");
            Debug.Log(sb.ToString());
            // 【注意】不弹 DisplayDialog —— 被脚本/批处理调用时模态框会卡住调用方
        }

        private static int FixSlot(FighterData fd, System.Type t, string slot, StringBuilder sb, string cn)
        {
            var ad = Get(t, fd, slot);
            if (ad == null) return 0;

            Vector2 oldOff = ad.hitboxOffset;
            Vector2 oldSize = ad.hitboxSize;

            if (OffsetOverride.TryGetValue(slot, out var off)) ad.hitboxOffset = off;
            if (SizeOverride.TryGetValue(slot, out var size)) ad.hitboxSize = size;

            // 判地/判身的招：特效锚点跟随判定框（该在脚下就在脚下），不抬高
            ad.useFxAnchor = true;
            ad.fxAnchor = ad.hitboxOffset;

            sb.AppendLine($"  [{cn}] {slot,-12} off=({oldOff.x:F2},{oldOff.y:F2})→({ad.hitboxOffset.x:F2},{ad.hitboxOffset.y:F2}) " +
                          $"size=({oldSize.x:F2},{oldSize.y:F2})→({ad.hitboxSize.x:F2},{ad.hitboxSize.y:F2})");
            return 1;
        }

        private static AttackData Get(System.Type t, FighterData fd, string slot)
        {
            var f = t.GetField(slot, BindingFlags.Public | BindingFlags.Instance);
            return f != null ? f.GetValue(fd) as AttackData : null;
        }
    }
}
