using System.Collections.Generic;
using System.Linq;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEngine;

// ============================================================
// FighterBalanceWizard — M11-6 角色差异化数值落地
// 职责：按"角色定位"重写 6 个 FighterData 的 23 招数值、判定框、animIndex、AI 性格
// 使用：菜单 Tools → SuperSmashLike → 角色差异化数值落地
//       或 -batchmode -executeMethod FighterBalanceWizard.Run
//
// 【背景】实测现状的三大问题（本工具要修的）：
//   ① Archer / Mage / Barbarian 的 animIndex 全为 0
//      → 所有招式都在播 Jab1 动画（AttachType=0），完全看不出招式区别
//   ② Archer / Mage 的 hitboxSize 全为 0x0
//      → HitboxEventRelay 会把 collider 尺寸写成 0，攻击【完全打不到人】
//   ③ Paladin = Knight × 0.85、Rogue = Knight × 0.9
//      → 纯数值缩放克隆，帧数表与判定框一模一样，不是"设计"出来的差异
//
// 【设计原则】六个角色的差异化必须体现在 4 个可被玩家感知的维度：
//   1) 出招快慢（前摇/后摇）   2) 判定范围（hitbox 大小与偏移）
//   3) 威力（伤害 + 击飞）     4) 连段节奏（animIndex 决定播哪套动画）
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class FighterBalanceWizard
    {
        // animIndex 映射（与 FighterAnimator 的 AttackType 阈值一一对应）
        private const int AT_JAB1 = 0, AT_JAB2 = 1, AT_JAB3 = 2;
        private const int AT_TILTSIDE = 10, AT_TILTUP = 11, AT_TILTDOWN = 12;
        private const int AT_SMASHSIDE = 20, AT_SMASHUP = 21, AT_SMASHDOWN = 22;
        private const int AT_AIRN = 30, AT_AIRF = 31, AT_AIRB = 32, AT_AIRU = 33, AT_AIRD = 34;
        private const int AT_SPECN = 40, AT_SPECS = 41, AT_SPECU = 42, AT_SPECD = 43;
        private const int AT_THROWF = 50, AT_THROWB = 51, AT_THROWU = 52, AT_THROWD = 53;

        [MenuItem("Tools/SuperSmashLike/角色差异化数值落地", priority = 200)]
        public static void Run()
        {
            Debug.Log("[Balance] ===== 开始角色差异化落地 =====");
            Apply("FD_Knight");
            Apply("FD_Paladin");
            Apply("FD_Barbarian");
            Apply("FD_Rogue");
            Apply("FD_Archer");
            Apply("FD_Mage");
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Balance] ===== 完成（6 角色 × 23 招 + AI 性格）=====");
        }

        // 【做什么】把某个角色按其定位重算全部招式
        private static void Apply(string fdName)
        {
            var path = FindFighterDataPath(fdName);
            if (path == null) { Debug.LogWarning("[Balance] 找不到 " + fdName); return; }
            var fd = AssetDatabase.LoadAssetAtPath<FighterData>(path);
            if (fd == null) { Debug.LogWarning("[Balance] 加载失败 " + path); return; }

            var p = Profile(fdName);
            if (p == null) { Debug.LogWarning("[Balance] 未定义定位 " + fdName); return; }

            // ---- 普通攻击（jab/tilt/smash/aerial）统一按 profile 生成 ----
            WriteNormals(fd, p);
            // ---- 必杀技（保留各自投射物/位移特性，只调数值与判定）----
            WriteSpecials(fd, p);
            // ---- 投技 ----
            WriteThrows(fd, p);
            // ---- AI 性格 ----
            fd.aiTuning = p.aiTuning;

            EditorUtility.SetDirty(fd);
            Debug.Log($"[Balance] {fdName} ({fd.fighterName}) 已落地：{p.label}");
        }

        private static string FindFighterDataPath(string fdName)
        {
            foreach (var g in AssetDatabase.FindAssets(fdName + " t:FighterData"))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (System.IO.Path.GetFileNameWithoutExtension(p) == fdName) return p;
            }
            return null;
        }

        // ==========================================================
        // 六个角色的定位档案
        // ==========================================================
        private class Prof
        {
            public string label;
            // 普通技：伤害倍率 / 击飞倍率 / 前摇倍率 / 后摇倍率 / 判定框尺寸倍率
            public float dmgMul = 1f, kbMul = 1f, startupMul = 1f, recoveryMul = 1f, hitboxMul = 1f;
            // 标准判定框基准（剑系中距角色用这套）
            public Vector2 hitboxBase = new Vector2(1.25f, 0.62f);
            public Vector2 hitboxOffsetBase = new Vector2(0.70f, 1.12f);
            public AIArchetype archetype = AIArchetype.Melee;
            public FighterData.AITuning aiTuning = new FighterData.AITuning();
            // 单槽位覆盖（键 = 槽位名）：微调个别招式时不牵连同档案的其它招式
            public System.Collections.Generic.Dictionary<string, float> dmgOverride
                = new System.Collections.Generic.Dictionary<string, float>();
            public System.Collections.Generic.Dictionary<string, Vector2> sizeOverride
                = new System.Collections.Generic.Dictionary<string, Vector2>();
        }

        private static Prof Profile(string name)
        {
            switch (name)
            {
                // ---- 剑士：均衡基准，无短板 ----
                case "FD_Knight":
                    return new Prof
                    {
                        label = "均衡中距剑（基准）",
                        dmgMul = 1f, kbMul = 1f, startupMul = 1f, recoveryMul = 1f, hitboxMul = 1f,
                        hitboxBase = new Vector2(1.25f, 0.62f),
                        hitboxOffsetBase = new Vector2(0.70f, 1.12f),
                        archetype = AIArchetype.Melee,
                        aiTuning = new FighterData.AITuning(),   // 全部 1.0 = 标准性格
                        // 微调（主人拍板）：smash 8 → 9.5，让均衡剑士的重击有存在感
                        dmgOverride = new System.Collections.Generic.Dictionary<string, float>
                        {
                            { "smashSide", 9.5f },
                            { "smashUp",   9.5f }
                        }
                    };

                // ---- 圣骑士：坦克，慢但盾厚、判定大 ----
                case "FD_Paladin":
                    return new Prof
                    {
                        label = "坦克重盾（慢/大判定/高盾耐，招式威力偏低但极稳）",
                        dmgMul = 0.92f, kbMul = 1.05f, startupMul = 1.15f, recoveryMul = 1.10f, hitboxMul = 1.18f,
                        hitboxBase = new Vector2(1.25f, 0.62f),
                        hitboxOffsetBase = new Vector2(0.72f, 1.12f),
                        archetype = AIArchetype.Melee,
                        aiTuning = new FighterData.AITuning
                        {
                            // 保守、爱举盾、少追击
                            decisionIntervalMul = 1.15f,
                            attackCooldownMul = 1.25f,
                            strikeChanceMul = 0.80f,
                            guardChanceMul = 1.45f,
                            evadeChanceMul = 0.70f,
                            chaseChanceMul = 0.65f,
                            flankChanceMul = 0.55f,
                            pressureChanceMul = 0.80f,
                            punishChanceMul = 1.20f,
                            finisherBiasMul = 1.10f
                        }
                    };

                // ---- 野蛮人：重击，最慢最大伤害最大判定 ----
                case "FD_Barbarian":
                    return new Prof
                    {
                        label = "重击狂战（最慢/最大判定/最高伤害击飞）",
                        dmgMul = 1.38f, kbMul = 1.30f, startupMul = 1.30f, recoveryMul = 1.25f, hitboxMul = 1.35f,
                        hitboxBase = new Vector2(1.30f, 0.66f),
                        hitboxOffsetBase = new Vector2(0.80f, 1.16f),
                        archetype = AIArchetype.Melee,
                        aiTuning = new FighterData.AITuning
                        {
                            // 迟钝但极爱出手、死贴脸
                            decisionIntervalMul = 1.30f,
                            attackCooldownMul = 0.80f,
                            strikeChanceMul = 1.55f,
                            guardChanceMul = 0.55f,
                            evadeChanceMul = 0.60f,
                            chaseChanceMul = 1.45f,
                            flankChanceMul = 0.40f,
                            pressureChanceMul = 1.50f,
                            punishChanceMul = 0.85f,
                            finisherBiasMul = 1.40f
                        },
                        // 微调（主人拍板）：jab1 判定 1.76×0.80 → 1.60×0.75，收一点避免起手过强
                        sizeOverride = new System.Collections.Generic.Dictionary<string, Vector2>
                        {
                            { "jab1", new Vector2(1.60f, 0.75f) }
                        }
                    };

                // ---- 游侠：极速连段，最快出手最低伤害 ----
                case "FD_Rogue":
                    return new Prof
                    {
                        label = "极速连段（最快出手/最小判定/最低伤害，靠连段累积）",
                        dmgMul = 0.78f, kbMul = 0.78f, startupMul = 0.68f, recoveryMul = 0.72f, hitboxMul = 0.88f,
                        hitboxBase = new Vector2(1.25f, 0.62f),
                        hitboxOffsetBase = new Vector2(0.66f, 1.10f),
                        archetype = AIArchetype.Melee,
                        aiTuning = new FighterData.AITuning
                        {
                            // 神经过敏式高频骚扰、爱绕后
                            decisionIntervalMul = 0.70f,
                            attackCooldownMul = 0.62f,
                            strikeChanceMul = 1.35f,
                            guardChanceMul = 0.75f,
                            evadeChanceMul = 1.40f,
                            chaseChanceMul = 1.25f,
                            flankChanceMul = 1.60f,
                            pressureChanceMul = 0.95f,
                            punishChanceMul = 1.15f,
                            finisherBiasMul = 0.80f
                        }
                    };

                // ---- 射手：远程风筝，判定小、射速快 ----
                case "FD_Archer":
                    return new Prof
                    {
                        label = "远程弹幕（小判定/快出手/中低伤害，靠投射物拉扯）",
                        dmgMul = 0.86f, kbMul = 0.85f, startupMul = 0.80f, recoveryMul = 0.85f, hitboxMul = 0.90f,
                        hitboxBase = new Vector2(1.20f, 0.58f),
                        hitboxOffsetBase = new Vector2(0.68f, 1.10f),
                        archetype = AIArchetype.Ranged,
                        aiTuning = new FighterData.AITuning
                        {
                            // 保持距离、爱闪避、少贴脸
                            decisionIntervalMul = 0.85f,
                            attackCooldownMul = 0.85f,
                            strikeChanceMul = 1.05f,
                            guardChanceMul = 0.85f,
                            evadeChanceMul = 1.50f,
                            chaseChanceMul = 0.40f,
                            flankChanceMul = 0.75f,
                            pressureChanceMul = 0.50f,
                            punishChanceMul = 1.10f,
                            finisherBiasMul = 0.95f
                        }
                    };

                // ---- 法师：高机动爆发，瞬发快但后摇代价高 ----
                case "FD_Mage":
                    return new Prof
                    {
                        label = "高机动爆发（瞬发快/后摇代价高/判定最小，靠机动周旋）",
                        dmgMul = 1.15f, kbMul = 1.10f, startupMul = 0.75f, recoveryMul = 1.22f, hitboxMul = 0.82f,
                        hitboxBase = new Vector2(1.18f, 0.56f),
                        hitboxOffsetBase = new Vector2(0.64f, 1.12f),
                        archetype = AIArchetype.Ranged,
                        aiTuning = new FighterData.AITuning
                        {
                            // 喜欢中距放招、出招后有明显犹豫
                            decisionIntervalMul = 0.95f,
                            attackCooldownMul = 1.10f,
                            strikeChanceMul = 1.20f,
                            guardChanceMul = 0.70f,
                            evadeChanceMul = 1.10f,
                            chaseChanceMul = 0.60f,
                            flankChanceMul = 1.10f,
                            pressureChanceMul = 0.70f,
                            punishChanceMul = 1.25f,
                            finisherBiasMul = 1.15f
                        }
                    };
            }
            return null;
        }

        // ==========================================================
        // 写入：普通攻击
        // ==========================================================
        private static void WriteNormals(FighterData fd, Prof p)
        {
            // 每个槽的"基准值"（Knight 为标准基准），然后按 profile 倍率缩放
            // 基准：(name, animIdx, dmg, kbBase, kbGrow, kbAngle, startupF, activeF, recovF, offset, size)
            var defs = new (string slot, int animIdx, float dmg, float kb, float grow, float angle, float sf, float af, float rf, Vector2 off, Vector2 size)[]
            {
                ("jab1",  AT_JAB1,  3.0f,  2.8f,  2.0f,  80f,  8f, 12f,  4f, new(0.60f,1.16f), new(1.30f,0.59f)),
                ("jab2",  AT_JAB2,  3.0f,  4.2f,  2.5f,  80f, 16f, 12f,  2f, new(0.70f,1.10f), new(1.30f,0.50f)),
                ("jab3",  AT_JAB3,  5.0f,  8.4f,  4.0f,  50f, 12f, 20f,  8f, new(1.18f,1.10f), new(1.20f,0.60f)),
                ("tiltSide", AT_TILTSIDE, 6.0f, 8.4f, 5.0f, 40f, 26f, 6f, 20f, new(0.80f,1.00f), new(1.20f,0.60f)),
                ("tiltUp",   AT_TILTUP,   6.0f, 9.8f, 4.5f, 90f, 16f, 22f, 2f, new(0.45f,1.54f), new(1.11f,0.74f)),
                ("tiltDown", AT_TILTDOWN, 4.0f, 8.4f, 4.0f,  0f, 40f, 10f, 4f, new(0.61f,0.88f), new(1.20f,1.24f)),
                ("smashSide", AT_SMASHSIDE, 8.0f, 14.0f, 8.0f, 45f, 26f, 6f, 20f, new(0.80f,1.00f), new(1.20f,0.60f)),
                ("smashUp",   AT_SMASHUP,   8.0f, 15.4f, 7.5f, 90f, 16f, 22f, 2f, new(0.45f,1.54f), new(1.11f,0.74f)),
                ("smashDown", AT_SMASHDOWN, 4.0f, 14.0f, 7.0f,  0f, 40f, 10f, 4f, new(0.61f,0.88f), new(1.20f,1.24f)),
                ("aerialNeutral", AT_AIRN, 8.0f, 2.8f, 2.0f, 70f,  8f, 4f,  8f, new(0.46f,1.56f), new(0.83f,0.58f)),
                ("aerialForward", AT_AIRF, 10.0f, 2.8f, 2.0f, 50f, 20f, 6f, 18f, new(0.62f,1.42f), new(1.20f,0.85f)),
                ("aerialBack",    AT_AIRB, 10.0f, 2.8f, 2.0f, 60f, 20f, 6f, 18f, new(0.62f,1.42f), new(1.20f,0.85f)),
                ("aerialUp",      AT_AIRU,  8.0f, 2.8f, 2.0f, 90f, 14f, 8f, 12f, new(0.12f,1.60f), new(1.22f,1.20f)),
                ("aerialDown",    AT_AIRD,  9.0f, 2.8f, 2.0f,  0f, 22f, 12f, 6f, new(0.73f,1.08f), new(1.15f,0.60f)),
            };

            foreach (var d in defs)
            {
                var a = Get(fd, d.slot);
                if (a == null) { a = new AttackData(); Set(fd, d.slot, a); }
                a.attackName = d.slot;
                a.animIndex = d.animIdx;
                a.damage = Round1(d.dmg * p.dmgMul);
                a.knockbackBase = Round2(d.kb * p.kbMul);
                a.knockbackGrowth = Round2(d.grow * p.kbMul);
                a.knockbackAngle = d.angle;
                a.startupTime = Round3(d.sf / 60f * p.startupMul);
                a.activeTime = Round3(d.af / 60f);
                a.recoveryTime = Round3(d.rf / 60f * p.recoveryMul);
                a.hitboxOffset = new Vector2(
                    Round2(d.off.x * (p.hitboxMul * 0.35f + 0.65f)),
                    Round2(d.off.y));
                a.hitboxSize = new Vector2(
                    Round2(d.size.x * p.hitboxMul),
                    Round2(d.size.y * p.hitboxMul));

                // 单槽位覆盖：只改本槽，不影响同档案的其它招式
                float dmgOv;
                if (p.dmgOverride.TryGetValue(d.slot, out dmgOv)) a.damage = Round1(dmgOv);
                Vector2 sizeOv;
                if (p.sizeOverride.TryGetValue(d.slot, out sizeOv)) a.hitboxSize = sizeOv;

                a.shieldDamage = Round1(a.damage * 0.6f);
                a.hitstopDuration = (d.slot.StartsWith("smash")) ? 0.08f : 0.05f;
            }
        }

        // ==========================================================
        // 写入：必杀技（保留投射物/瞬移特性，只调数值与判定）
        // ==========================================================
        private static void WriteSpecials(FighterData fd, Prof p)
        {
            var sp = new (string slot, int animIdx, float dmg, float kb, float grow, Vector2 off, Vector2 size, float upDist)[]
            {
                ("specialNeutral", AT_SPECN,  8.0f, 7.0f,  4.0f,  new(1.05f,1.10f), new(1.20f,0.80f), 0f),
                ("specialSide",    AT_SPECS, 10.0f, 9.8f,  5.5f,  new(1.15f,1.05f), new(1.30f,0.70f), 0f),
                ("specialUp",      AT_SPECU,  5.0f, 8.4f,  5.0f,  new(0.55f,1.60f), new(0.90f,1.30f), 12f),
                ("specialDown",    AT_SPECD, 12.0f, 8.4f,  6.0f,  new(0.90f,0.95f), new(1.00f,0.80f), 0f),
            };

            // 上B位移按角色定位差异化（这是 1-a 参数化后真正发挥作用的地方）
            float upDistByRole = 12f;
            switch (fd.name)
            {
                case "FD_Mage":      upDistByRole = 16f; break;  // 高机动逃生
                case "FD_Rogue":     upDistByRole = 9f;  break;  // 低但快
                case "FD_Archer":    upDistByRole = 13f; break;  // 中等
                case "FD_Paladin":   upDistByRole = 10f; break;  // 厚重
                case "FD_Barbarian": upDistByRole = 8f;  break;  // 最低
                default:             upDistByRole = 12f; break;  // Knight 标准
            }

            foreach (var s in sp)
            {
                var a = Get(fd, s.slot);
                if (a == null) { a = new AttackData(); Set(fd, s.slot, a); }
                a.attackName = s.slot;
                a.animIndex = s.animIdx;
                a.damage = Round1(s.dmg * p.dmgMul);
                a.knockbackBase = Round2(s.kb * p.kbMul);
                a.knockbackGrowth = Round2(s.grow * p.kbMul);
                if (s.slot == "specialUp")
                {
                    // 上B通常无判定（走瞬移），但保留判定给"上升攻击"预留
                    a.hitboxOffset = new Vector2(0.55f, 1.60f);
                    a.hitboxSize = Vector2.zero;   // 瞬移型不判定，避免误伤
                    a.specialUpDistance = upDistByRole;
                }
                else
                {
                    a.hitboxOffset = s.off;
                    a.hitboxSize = new Vector2(Round2(s.size.x * p.hitboxMul), Round2(s.size.y * p.hitboxMul));
                    a.specialUpDistance = 12f;
                }
                a.shieldDamage = Round1(a.damage * 0.6f);
                a.hitstopDuration = 0.06f;
            }
        }

        // ==========================================================
        // 写入：投技
        // ==========================================================
        private static void WriteThrows(FighterData fd, Prof p)
        {
            var th = new (string slot, int animIdx, float dmg, float kb, float angle)[]
            {
                ("throwForward", AT_THROWF, 8f, 20f,   0f),
                ("throwBack",    AT_THROWB, 8f, 20f, 180f),
                ("throwUp",      AT_THROWU, 7f, 20f,  90f),
                ("throwDown",    AT_THROWD, 6f, 20f, -90f),
            };
            foreach (var t in th)
            {
                var a = Get(fd, t.slot);
                if (a == null) { a = new AttackData(); Set(fd, t.slot, a); }
                a.attackName = t.slot;
                a.animIndex = t.animIdx;
                a.damage = Round1(t.dmg * p.dmgMul);
                a.knockbackBase = Round2(t.kb * p.kbMul);
                a.knockbackGrowth = Round2(8f * p.kbMul);
                a.knockbackAngle = t.angle;
                a.hitboxOffset = Vector2.zero;
                a.hitboxSize = Vector2.zero;   // 投技判定走抓取逻辑，不用判定框
            }

            // 抓取槽本身
            var g = fd.grab;
            if (g == null) { g = new AttackData(); fd.grab = g; }
            g.attackName = "grab";
            g.animIndex = 60;
            g.damage = 0f;
            g.hitboxOffset = Vector2.zero;
            g.hitboxSize = Vector2.zero;
        }

        // ---- 按槽位名读/写（Switch 比反射更安全，改字段名时编译期就能发现）----

        private static AttackData Get(FighterData fd, string slot)
        {
            switch (slot)
            {
                case "jab1": return fd.jab1; case "jab2": return fd.jab2; case "jab3": return fd.jab3;
                case "tiltSide": return fd.tiltSide; case "tiltUp": return fd.tiltUp; case "tiltDown": return fd.tiltDown;
                case "smashSide": return fd.smashSide; case "smashUp": return fd.smashUp; case "smashDown": return fd.smashDown;
                case "aerialNeutral": return fd.aerialNeutral; case "aerialForward": return fd.aerialForward;
                case "aerialBack": return fd.aerialBack; case "aerialUp": return fd.aerialUp; case "aerialDown": return fd.aerialDown;
                case "specialNeutral": return fd.specialNeutral; case "specialSide": return fd.specialSide;
                case "specialUp": return fd.specialUp; case "specialDown": return fd.specialDown;
                case "grab": return fd.grab; case "throwForward": return fd.throwForward;
                case "throwBack": return fd.throwBack; case "throwUp": return fd.throwUp; case "throwDown": return fd.throwDown;
            }
            return null;
        }

        private static void Set(FighterData fd, string slot, AttackData v)
        {
            switch (slot)
            {
                case "jab1": fd.jab1 = v; break; case "jab2": fd.jab2 = v; break; case "jab3": fd.jab3 = v; break;
                case "tiltSide": fd.tiltSide = v; break; case "tiltUp": fd.tiltUp = v; break; case "tiltDown": fd.tiltDown = v; break;
                case "smashSide": fd.smashSide = v; break; case "smashUp": fd.smashUp = v; break; case "smashDown": fd.smashDown = v; break;
                case "aerialNeutral": fd.aerialNeutral = v; break; case "aerialForward": fd.aerialForward = v; break;
                case "aerialBack": fd.aerialBack = v; break; case "aerialUp": fd.aerialUp = v; break; case "aerialDown": fd.aerialDown = v; break;
                case "specialNeutral": fd.specialNeutral = v; break; case "specialSide": fd.specialSide = v; break;
                case "specialUp": fd.specialUp = v; break; case "specialDown": fd.specialDown = v; break;
                case "grab": fd.grab = v; break; case "throwForward": fd.throwForward = v; break;
                case "throwBack": fd.throwBack = v; break; case "throwUp": fd.throwUp = v; break; case "throwDown": fd.throwDown = v; break;
            }
        }

        private static float Round1(float v) => Mathf.Round(v * 10f) / 10f;
        private static float Round2(float v) => Mathf.Round(v * 100f) / 100f;
        private static float Round3(float v) => Mathf.Round(v * 1000f) / 1000f;
    }
}
