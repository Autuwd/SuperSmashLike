using System.Collections.Generic;
using System.Reflection;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEngine;

// ============================================================
// CharacterHitFxWizard — 第 4 期：角色专属命中特效
// 职责：
//   1. 以工程现有的 FX_Sparks_01 / FX_Sparkles 为底，派生 6 套角色专属命中特效
//   2. 每套 = 火花层（锐利、按角色色）+ 柔光层（扩散、同色）
//   3. 把特效写进该角色全部"有伤害的招式"的 AttackData.hitEffectPrefab
// 使用：菜单 Tools → SuperSmashLike → 角色专属命中特效
//
// 【为什么这么做】原实现里 6 个角色命中全部走 VfxManager 的"轻/中/重"三档通用特效，
//   打谁都一样，看不出是谁打的。用 AttackData.hitEffectPrefab 逐招覆盖是工程已有的
//   扩展点（VfxManager.SpawnHit 第 3 参数），不需要改战斗逻辑。
//
// 【角色配色】与 UI 主题色、招式图标底部色条保持一致，形成统一识别：
//   Knight 红 / Paladin 橙金 / Barbarian 绿 / Rogue 紫 / Archer 蓝 / Mage 黄
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class CharacterHitFxWizard
    {
        private const string SrcSpark = "Assets/_Game/Prefabs/Effects/FX_Sparks_01.prefab";
        private const string SrcGlow = "Assets/_Game/Prefabs/Effects/FX_Sparkles.prefab";
        private const string SrcHalo = "Assets/_Game/Prefabs/Effects/FX_Small_Energy_Soft_01.prefab";
        // 放在 Resources 下：运行时按角色名加载（入场/胜利特效需要），无需在场景里手工拖引用
        private const string OutDir = "Assets/_Game/Resources/CharacterFx";
        private const string LegacyDir = "Assets/_Game/Prefabs/Effects";

        // 一套特效的可调参数（数值差异 = 手感差异，不只是换色）
        private class FxProfile
        {
            public string tag;          // 角色 tag，同时决定 FD_ 文件名与预制体名
            public Color color;         // 主色
            public float sparkRate;     // 火花发射率（越大越炸）
            public float sparkSpeed;    // 火花速度（越大越"扎"）
            public float sparkSize;     // 火花尺寸
            public float sparkLife;     // 火花寿命
            public float glowRate;      // 柔光粒子数
            public float glowSize;      // 柔光尺寸（越大越"嘭"）
            public float glowLife;      // 柔光寿命
        }

        private static readonly FxProfile[] Profiles =
        {
            // 剑士：见血的红，火花密而快 —— "刀刀到肉"
            new FxProfile { tag = "Knight",    color = new Color(1f, 0.18f, 0.16f),
                            sparkRate = 240f, sparkSpeed = 11f, sparkSize = 0.45f, sparkLife = 0.26f,
                            glowRate = 12f,  glowSize = 1.15f, glowLife = 0.30f },

            // 圣骑士：深琥珀圣光，火花稀但光晕大 —— "沉稳厚重"
            new FxProfile { tag = "Paladin",   color = new Color(1f, 0.55f, 0.10f),
                            sparkRate = 150f, sparkSpeed = 7.5f, sparkSize = 0.55f, sparkLife = 0.34f,
                            glowRate = 16f,  glowSize = 1.85f, glowLife = 0.52f },

            // 野蛮人：绿色爆裂（沿用其主题色），火花最多最猛 —— "暴力"
            new FxProfile { tag = "Barbarian", color = new Color(0.35f, 1f, 0.22f),
                            sparkRate = 320f, sparkSpeed = 14f, sparkSize = 0.60f, sparkLife = 0.30f,
                            glowRate = 14f,  glowSize = 1.60f, glowLife = 0.36f },

            // 游侠：暗紫，火花细密快速、光晕克制 —— "轻快刺击"
            new FxProfile { tag = "Rogue",     color = new Color(0.68f, 0.42f, 0.95f),
                            sparkRate = 260f, sparkSpeed = 13f, sparkSize = 0.32f, sparkLife = 0.20f,
                            glowRate = 9f,  glowSize = 0.95f, glowLife = 0.24f },

            // 射手：青蓝，火花细长、拖一点尾 —— "穿刺"
            new FxProfile { tag = "Archer",    color = new Color(0.25f, 0.72f, 1f),
                            sparkRate = 190f, sparkSpeed = 15f, sparkSize = 0.34f, sparkLife = 0.28f,
                            glowRate = 10f,  glowSize = 1.05f, glowLife = 0.26f },

            // 法师：柠檬白，火花最少、光晕最大 —— "法术炸开"（与圣骑士的琥珀色拉开）
            new FxProfile { tag = "Mage",      color = new Color(1f, 0.96f, 0.52f),
                            sparkRate = 120f, sparkSpeed = 8f,  sparkSize = 0.50f, sparkLife = 0.40f,
                            glowRate = 18f,  glowSize = 2.15f, glowLife = 0.60f },
        };

        [MenuItem("Tools/SuperSmashLike/角色专属命中特效", priority = 202)]
        public static void Run()
        {
            Debug.Log("[HitFx] ===== 开始生成角色专属命中特效 =====");
            EnsureFolder(OutDir);
            MigrateLegacyPrefabs();
            foreach (var p in Profiles) BuildOne(p);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[HitFx] ===== 完成 =====");
        }

        // 【做什么】把早期生成在 Prefabs/Effects 下的 FX_Hit_* 搬到 Resources（MoveAsset 保留 GUID，
        //   已经写在 AttackData.hitEffectPrefab 上的引用不会断）
        private static void MigrateLegacyPrefabs()
        {
            foreach (var p in Profiles)
            {
                string oldPath = $"{LegacyDir}/FX_Hit_{p.tag}.prefab";
                string newPath = $"{OutDir}/FX_Hit_{p.tag}.prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(oldPath) == null) continue;
                if (AssetDatabase.LoadAssetAtPath<GameObject>(newPath) != null) continue;
                var err = AssetDatabase.MoveAsset(oldPath, newPath);
                if (!string.IsNullOrEmpty(err)) Debug.LogWarning("[HitFx] 迁移失败 " + oldPath + " → " + err);
            }
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        [MenuItem("Tools/SuperSmashLike/角色入场与胜利特效", priority = 203)]
        public static void RunPresentation()
        {
            Debug.Log("[HitFx] ===== 开始生成入场/胜利特效 =====");
            foreach (var p in Profiles) BuildEntrance(p);
            foreach (var p in Profiles) BuildAura(p);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[HitFx] ===== 入场/胜利特效完成 =====");
        }

        // 【做什么】入场特效：脚下炸开一圈角色色光环（单次，环形扩散）
        // 【做什么】入场特效：脚下炸开一圈角色色光环（单次，环形扩散）
        // 【为什么用 FX_Sparkles 打底】FX_Sparks_01 是 Stretch 渲染模式（拉成光条），
        //   侧视角下看起来是一堆竖线；FX_Sparkles 是 Billboard 柔点，环状分布才读得出"光环"
        // 【为什么 shape.rotation 不转】本作是侧视 2D 镜头（相机朝 -Z），
        //   Circle 形状默认躺在 XY 平面正好正对镜头；绕 X 转 90 度会变成侧对镜头的"一条线"
        private static void BuildEntrance(FxProfile p)
        {
            string path = $"{OutDir}/FX_Entrance_{p.tag}.prefab";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(SrcGlow);
            if (src == null) { Debug.LogError("[HitFx] 缺少 " + SrcGlow); return; }

            var root = new GameObject("FX_Entrance_" + p.tag);
            try
            {
                var psGo = Object.Instantiate(src, root.transform);
                psGo.name = "Ring";
                var ps = psGo.GetComponent<ParticleSystem>();
                if (ps != null)
                {
                    var main = ps.main;
                    main.startColor = p.color;
                    main.startSpeed = 6f;          // 快速向外铺开 → 读起来是"光环炸开"
                    main.startSize = 0.85f;
                    main.startLifetime = 0.55f;
                    main.loop = false;
                    main.playOnAwake = false;

                    var em = ps.emission;
                    em.rateOverTime = 0f;
                    em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)110) });

                    var shape = ps.shape;
                    shape.shapeType = ParticleSystemShapeType.Circle;
                    shape.radius = 0.15f;
                    shape.rotation = Vector3.zero;   // 正对侧视镜头
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // 【做什么】胜利光环：贴在胜者身上的柔和持续光（loop，跟随角色）
        // 【为什么用 FX_Small_Energy_Soft_01 打底】它是纯柔光球（无星形硬核），叠在角色身上不抢主体
        private static void BuildAura(FxProfile p)
        {
            string path = $"{OutDir}/FX_Aura_{p.tag}.prefab";
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(SrcHalo);
            if (src == null) { Debug.LogError("[HitFx] 缺少 " + SrcHalo); return; }

            var root = new GameObject("FX_Aura_" + p.tag);
            try
            {
                var psGo = Object.Instantiate(src, root.transform);
                psGo.name = "Aura";
                var ps = psGo.GetComponent<ParticleSystem>();
                if (ps != null)
                {
                    var main = ps.main;
                    main.startColor = new Color(p.color.r, p.color.g, p.color.b, 0.7f);
                    main.startSpeed = 0.25f;
                    main.startSize = 2.4f;         // 覆盖角色半个身位
                    main.startLifetime = 1.2f;
                    main.loop = true;              // 持续光，随角色存在
                    main.playOnAwake = false;

                    var em = ps.emission;
                    em.rateOverTime = 10f;
                    em.SetBursts(new ParticleSystem.Burst[0]);

                    var shape = ps.shape;
                    shape.radius = 0.35f;
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // 【做什么】为一个角色：生成预制体 → 写进它所有有伤害的招式
        private static void BuildOne(FxProfile p)
        {
            string fxPath = $"{OutDir}/FX_Hit_{p.tag}.prefab";
            GameObject fx = BuildPrefab(p, fxPath);
            if (fx == null) { Debug.LogError($"[HitFx] {p.tag} 预制体生成失败"); return; }

            var fd = LoadFd("FD_" + p.tag);
            if (fd == null) { Debug.LogWarning($"[HitFx] 找不到 FD_{p.tag}"); return; }

            int count = AssignToAllAttacks(fd, fx);
            EditorUtility.SetDirty(fd);
            Debug.Log($"[HitFx] {p.tag}：预制体 ok，已写入 {count} 个招式槽");
        }

        // 【做什么】用两张底图复制出"火花 + 柔光"两层的预制体
        private static GameObject BuildPrefab(FxProfile p, string assetPath)
        {
            var sparkSrc = AssetDatabase.LoadAssetAtPath<GameObject>(SrcSpark);
            var glowSrc = AssetDatabase.LoadAssetAtPath<GameObject>(SrcGlow);
            if (sparkSrc == null || glowSrc == null)
            {
                Debug.LogError("[HitFx] 底图预制体缺失，检查 " + SrcSpark + " / " + SrcGlow);
                return null;
            }

            var root = new GameObject("FX_Hit_" + p.tag);
            try
            {
                // --- 火花层：锐利、密集 ---
                var spark = Object.Instantiate(sparkSrc, root.transform);
                spark.name = "Spark";
                Tune(spark, p.color, p.sparkRate, p.sparkSpeed, p.sparkSize, p.sparkLife, loop: false);

                // --- 柔光层：扩散、短暂（alpha 压到 0.55，避免叠加发光把角色色洗成白色）---
                var glow = Object.Instantiate(glowSrc, root.transform);
                glow.name = "Glow";
                Tune(glow, new Color(p.color.r, p.color.g, p.color.b, 0.45f),
                     p.glowRate, 0f, p.glowSize, p.glowLife, loop: false);

                var saved = PrefabUtility.SaveAsPrefabAsset(root, assetPath);
                if (saved == null) { Debug.LogError("[HitFx] 保存失败 " + assetPath); return null; }
                return saved;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // 【做什么】统一调参：颜色、发射率、速度、尺寸、寿命、单次播放
        private static void Tune(GameObject go, Color color, float rate, float speed, float size, float life, bool loop)
        {
            var ps = go.GetComponent<ParticleSystem>();
            if (ps == null) ps = go.GetComponentInChildren<ParticleSystem>(true);
            if (ps == null) return;

            var main = ps.main;
            main.startColor = color;
            main.startSpeed = speed;
            main.startSize = size;
            main.startLifetime = life;
            main.loop = loop;
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = rate;
            // 单次播放：用 Burst 保证"点一下就有"，不依赖时长累积
            if (!loop)
            {
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(rate * 0.15f, 6f, 120f)) });
            }
        }

        // 【做什么】把特效写进该角色所有"有伤害"的招式槽（反射遍历，新增槽位自动覆盖）
        private static int AssignToAllAttacks(FighterData fd, GameObject fx)
        {
            int n = 0;
            var fields = typeof(FighterData).GetFields(BindingFlags.Public | BindingFlags.Instance);
            foreach (var f in fields)
            {
                if (f.FieldType != typeof(AttackData)) continue;
                var a = f.GetValue(fd) as AttackData;
                if (a == null) continue;
                if (a.damage <= 0f) continue;          // 纯位移 / 无伤害的槽不挂
                a.hitEffectPrefab = fx;
                n++;
            }
            return n;
        }

        private static FighterData LoadFd(string fdName)
        {
            foreach (var g in AssetDatabase.FindAssets(fdName + " t:FighterData"))
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                if (System.IO.Path.GetFileNameWithoutExtension(path) == fdName)
                    return AssetDatabase.LoadAssetAtPath<FighterData>(path);
            }
            return null;
        }
    }
}
