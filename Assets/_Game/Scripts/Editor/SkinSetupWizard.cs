using System.Collections.Generic;
using System.IO;
using System.Text;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEngine;

// ============================================================
// SkinSetupWizard — M17 皮肤与配色搭建器（编辑器向导）
// ------------------------------------------------------------
// 职责：
//   1. 把 Synty 官方 4 套调色板材质写进 6 个 FighterData.palettes
//   2. 按映射表为每个角色生成"皮肤变体斗士预制体"（Visual 下换成另一个 Synty 模型）
//   3. 回写 FighterData.skins（皮肤名 + 预制体 + 立绘）
//   4. 打印证据表：角色 | 皮肤 | prefab | 模型 | avatar | 武器
//
// 【做法来源】完全复用工程里已验证的换模型流程
//   （见 PaladinSetupWizard / ArcherMageSetupWizard / RogueSetupWizard）：
//   复制 Fighter_Knight 作模板 → 保留 root 上所有组件（FighterController / Rigidbody2D /
//   BoxCollider2D / Animator / InputManager / CPUPlayer / Hitbox…）→
//   只替换 Visual 下的模型实例 → 换武器 → Animator 的 avatar 沿用模板角色自己的。
//   【关键】不能整体 Instantiate 新模型替换 Visual，否则会连带丢掉 Visual 的朝向缩放，
//   必须记录旧模型的 localPosition/Rotation/Scale 再还原。
//
// 使用：菜单 SuperSmashLike → ★ 皮肤与配色搭建器
// 幂等：重跑会删掉旧皮肤预制体后重建，并重置 skins 列表。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class SkinSetupWizard
    {
        private const string FightersDir = "Assets/_Game/Prefabs/Fighters";
        private const string SkinsDir    = "Assets/_Game/Prefabs/Fighters/Skins";
        private const string FdDir       = "Assets/_Game/ScriptableObjects/Characters";
        private const string SyntyRivals = "Assets/Synty/PolygonFantasyRivals/Prefabs/Characters";
        private const string SyntyDungeon= "Assets/Synty/PolygonDungeon/Prefabs/Characters";
        private const string ArtCharDir  = "Assets/_Game/Art/Character";
        private const string PaletteDir  = "Assets/Synty/PolygonFantasyRivals/Materials/Alts";

        /// <summary>角色 tag（Fighter_Knight 的 tag 部分）→ 该角色原始模型与模板预制体。</summary>
        private class CharDef
        {
            public string tag;              // Knight / Barbarian / Rogue / Paladin / Archer / Mage
            public string displayName;      // 剑士 …
            public string basePrefab;       // Assets/_Game/Prefabs/Fighters/Fighter_<tag>.prefab
            public string baseModelPath;    // 该角色当前使用的模型 prefab（作为皮肤[0]）
            public string[] extraModels;    // 额外皮肤模型（Synty 路径，不含扩展）
            public string[] extraNames;     // 与 extraModels 一一对应的皮肤显示名
        }

        /// <summary>
        /// 皮肤映射表。
        /// 【皮肤[0] = 现用模型】—— 保证"默认皮肤"与改造前完全一致，老存档/赛事不受影响。
        /// extraModels 从 14 个未占用的 FantasyRivals/Dungeon 模型里挑，风格与现有六个角色同源。
        /// </summary>
        private static readonly CharDef[] Chars =
        {
            new CharDef {
                tag = "Knight", displayName = "剑士",
                basePrefab = $"{FightersDir}/Fighter_Knight.prefab",
                baseModelPath = $"{ArtCharDir}/SM_Chr_AncientWarrior_01.prefab",           // 狗头造型
                extraModels = new[] {
                    $"{SyntyRivals}/SM_Chr_BR_BigOrk_01.prefab",
                    $"{SyntyRivals}/SM_Chr_EvilGod_01.prefab",
                },
                extraNames = new[] { "兽人酋长", "魔神" },
            },
            new CharDef {
                tag = "Barbarian", displayName = "野蛮人",
                basePrefab = $"{FightersDir}/Fighter_Barbarian.prefab",
                baseModelPath = $"{ArtCharDir}/SM_Chr_BR_RedDemon_01.prefab",
                extraModels = new[] {
                    $"{SyntyRivals}/SM_Chr_BR_Troll_01.prefab",
                    $"{SyntyRivals}/SM_Chr_BR_PigButcher_01.prefab",
                },
                extraNames = new[] { "巨魔", "猪屠夫" },
            },
            new CharDef {
                tag = "Rogue", displayName = "游侠",
                basePrefab = $"{FightersDir}/Fighter_Rogue.prefab",
                baseModelPath = $"{ArtCharDir}/SM_Chr_DarkElf_01.prefab",
                extraModels = new[] {
                    $"{SyntyRivals}/SM_Chr_ForestWitch_01.prefab",
                    $"{SyntyRivals}/SM_Chr_Medusa_01.prefab",
                },
                extraNames = new[] { "森林女巫", "美杜莎" },
            },
            new CharDef {
                tag = "Mage", displayName = "法师",
                basePrefab = $"{FightersDir}/Fighter_Mage.prefab",
                baseModelPath = $"{ArtCharDir}/SM_Chr_Mystic_01.prefab",
                extraModels = new[] {
                    $"{SyntyRivals}/SM_Chr_BR_ElementalGolem_01.prefab",
                    $"{SyntyRivals}/SM_Chr_SpiritDemon_01.prefab",
                },
                extraNames = new[] { "元素傀儡", "灵魂恶魔" },
            },
            new CharDef {
                tag = "Paladin", displayName = "圣骑士",
                basePrefab = $"{FightersDir}/Fighter_Paladin.prefab",
                baseModelPath = $"{ArtCharDir}/SM_Chr_ForestGuardian_01.prefab",
                extraModels = new[] {
                    $"{SyntyRivals}/SM_Chr_BR_MechanicalGolem_01.prefab",
                    $"{SyntyRivals}/SM_Chr_BR_Dwarf_01.prefab",
                },
                extraNames = new[] { "机械傀儡", "矮人守卫" },
            },
            new CharDef {
                tag = "Archer", displayName = "射手",
                basePrefab = $"{FightersDir}/Fighter_Archer.prefab",
                baseModelPath = $"{ArtCharDir}/SM_Chrr_AncientQueen_01.prefab",
                extraModels = new[] {
                    $"{SyntyRivals}/SM_Chr_BR_BarbarianGiant_01.prefab",
                    $"{SyntyRivals}/SM_Chr_BR_Slayer_01.prefab",
                },
                extraNames = new[] { "女武神", "屠戮者" },
            },
        };

        [MenuItem("SuperSmashLike/★ 皮肤与配色搭建器", false, 5)]
        public static void Run()
        {
            EnsureDir(SkinsDir);
            var report = new StringBuilder();
            report.AppendLine("[SkinSetup] ===== M17 皮肤与配色搭建 =====");

            var palettes = LoadPalettes(report);
            int totalSkins = 0, failed = 0;

            foreach (var c in Chars)
            {
                var fd = AssetDatabase.LoadAssetAtPath<FighterData>($"{FdDir}/FD_{c.tag}.asset");
                if (fd == null)
                {
                    report.AppendLine($"[SkinSetup] ✗ FD_{c.tag}.asset 缺失，跳过");
                    failed++;
                    continue;
                }

                // ---- 1) 配色 ----
                fd.palettes = new List<Material>(palettes);

                // ---- 2) 皮肤 ----
                fd.skins = new List<FighterData.SkinEntry>();

                // [0] 默认皮肤 = 现用预制体（不复制，直接引用）
                fd.skins.Add(new FighterData.SkinEntry
                {
                    skinName = DefaultSkinName(c.tag),
                    skinPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(c.basePrefab),
                    skinPortrait = fd.portraitIcon,
                });

                // [1..n] 额外皮肤
                for (int i = 0; i < c.extraModels.Length; i++)
                {
                    string modelPath = c.extraModels[i];
                    if (AssetDatabase.LoadAssetAtPath<GameObject>(modelPath) == null)
                    {
                        report.AppendLine($"[SkinSetup] ✗ {c.tag} 皮肤{i + 1} 模型缺失：{modelPath}");
                        failed++;
                        continue;
                    }

                    string outPath = $"{SkinsDir}/Fighter_{c.tag}_Skin{i + 1}.prefab";
                    var built = BuildSkinPrefab(c, modelPath, outPath, report);
                    if (built == null) { failed++; continue; }

                    fd.skins.Add(new FighterData.SkinEntry
                    {
                        skinName = c.extraNames[i],
                        skinPrefab = built,
                        skinPortrait = fd.portraitIcon,   // 立绘共用（后续可单独出图）
                    });
                    totalSkins++;
                }

                EditorUtility.SetDirty(fd);
                report.AppendLine($"[SkinSetup] {c.displayName}（{c.tag}）：皮肤 {fd.skins.Count} 套，配色 {fd.palettes.Count} 套");
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // ---- 3) 证据表 ----
            report.AppendLine();
            report.AppendLine("[SkinSetup] ===== 证据表 =====");
            report.AppendLine("角色 | 皮肤idx | 皮肤名 | prefab | Visual模型 | avatar | 武器");
            foreach (var c in Chars)
            {
                var fd = AssetDatabase.LoadAssetAtPath<FighterData>($"{FdDir}/FD_{c.tag}.asset");
                if (fd == null || fd.skins == null) continue;
                for (int i = 0; i < fd.skins.Count; i++)
                {
                    var e = fd.skins[i];
                    string pf = e.skinPrefab != null ? e.skinPrefab.name : "null";
                    var go = e.skinPrefab;
                    string model = "?", avatar = "?";
                    int weapon = 0;
                    if (go != null)
                    {
                        var visual = go.transform.Find("Visual");
                        if (visual != null && visual.childCount > 0)
                        {
                            var m = visual.GetChild(0);
                            model = m.name;
                            weapon = CountWeapon(m);
                        }
                        // Animator 挂在 Visual 上，不是根上 —— 之前读 root 所以一直显示 null
                        var visualT = go.transform.Find("Visual");
                        var anim = visualT != null ? visualT.GetComponent<Animator>() : null;
                        avatar = anim != null && anim.avatar != null ? anim.avatar.name : "null";
                    }
                    report.AppendLine($"{c.displayName} | {i} | {e.skinName} | {pf} | {model} | {avatar} | {weapon}");
                }
            }
            report.AppendLine($"[SkinSetup] 合计新建皮肤变体 {totalSkins} 个，失败 {failed} 项");
            Debug.Log(report.ToString());
        }

        // ------------------------------------------------------------------
        // 配色：加载 Synty 4 套官方调色板
        // ------------------------------------------------------------------
        private static List<Material> LoadPalettes(StringBuilder report)
        {
            var list = new List<Material>();
            foreach (var suffix in new[] { "A", "B", "C", "D" })
            {
                string p = $"{PaletteDir}/FantasyRivals_01_{suffix}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (m == null) { report.AppendLine($"[SkinSetup] ✗ 配色缺失：{p}"); continue; }
                list.Add(m);
                report.AppendLine($"[SkinSetup] 配色[{list.Count - 1}] = {m.name}（{suffix}）");
            }
            return list;
        }

        private static string DefaultSkinName(string tag) => tag switch
        {
            // 主人指定：剑士默认那套狗头造型就是"阿努比斯"
            "Knight" => "阿努比斯",
            "Barbarian" => "赤魔",
            "Rogue" => "暗夜精灵",
            "Mage" => "秘术师",
            "Paladin" => "森林守护者",
            "Archer" => "远古女王",
            _ => "默认",
        };

        // ------------------------------------------------------------------
        // 生成皮肤变体预制体（复用 PaladinSetupWizard 的换模型手法）
        // ------------------------------------------------------------------
        private static GameObject BuildSkinPrefab(CharDef c, string modelPath, string outPath, StringBuilder report)
        {
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(c.basePrefab);
            var modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (template == null || modelPrefab == null)
            {
                report.AppendLine($"[SkinSetup] ✗ 模板或模型缺失：{c.tag} / {Path.GetFileName(modelPath)}");
                return null;
            }

            // 幂等：先删旧资产
            if (AssetDatabase.LoadAssetAtPath<GameObject>(outPath) != null)
                AssetDatabase.DeleteAsset(outPath);

            // 以模板为底就地编辑（不 Instantiate 进场景，避免污染当前场景）
            var root = PrefabUtility.LoadPrefabContents(c.basePrefab);
            if (root == null) { report.AppendLine($"[SkinSetup] ✗ 无法加载模板 {c.basePrefab}"); return null; }

            try
            {
                var visual = root.transform.Find("Visual");
                if (visual == null || visual.childCount == 0)
                {
                    report.AppendLine($"[SkinSetup] ✗ {c.tag} 模板没有 Visual 子模型");
                    return null;
                }

                // 记录旧模型的空间参数（【关键】不能丢，否则模型会歪/缩小/翻转错）
                var oldModel = visual.GetChild(0);
                Vector3 mPos = oldModel.localPosition;
                Quaternion mRot = oldModel.localRotation;
                Vector3 mScale = oldModel.localScale;

                // 旧模型里若有武器，先记下它的名字前缀（新模型用它找同款武器）
                string oldWeaponName = null;
                foreach (var t in oldModel.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.StartsWith("SM_Wep"))
                    {
                        oldWeaponName = t.name;
                        break;
                    }
                }

                Object.DestroyImmediate(oldModel.gameObject);

                // 实例化新模型并还原空间参数
                var newModel = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab, visual);
                newModel.name = modelPrefab.name;
                newModel.transform.SetSiblingIndex(0);
                newModel.transform.localPosition = mPos;
                newModel.transform.localRotation = mRot;
                newModel.transform.localScale = mScale;

                // 【重要·不要删 Visual 自身的 Animator】
                //   本工程的 Animator 挂在 **Visual** 上（不是 Fighter 根，也不是模型内部），
                //   它负责播放招式动画。而 Synty 模型预制体内部也可能自带一个 Animator
                //   （用于展示待机动作），那个才是多余、会与 Visual 上的抢控制的。
                //   → 只删"新模型内部"的 Animator，Visual 上那个必须保留。
                foreach (var a in newModel.GetComponentsInChildren<Animator>(true))
                    Object.DestroyImmediate(a);

                // Visual 上必须存在 Animator，且 avatar / controller 与模板一致（缺失则动画全废）
                var visualAnim = visual.GetComponent<Animator>();
                if (visualAnim == null)
                {
                    report.AppendLine($"[SkinSetup] ✗ {c.tag} Visual 上缺 Animator（模板异常），放弃该皮肤");
                    return null;
                }

                // 清掉模型可能带进来的碰撞体/刚体（战斗碰撞由 Fighter 根负责）
                foreach (var col in newModel.GetComponentsInChildren<Collider>(true))
                    Object.DestroyImmediate(col);
                foreach (var col in newModel.GetComponentsInChildren<Collider2D>(true))
                    Object.DestroyImmediate(col);
                foreach (var rb in newModel.GetComponentsInChildren<Rigidbody>(true))
                    Object.DestroyImmediate(rb);
                foreach (var rb in newModel.GetComponentsInChildren<Rigidbody2D>(true))
                    Object.DestroyImmediate(rb);

                // 保留新模型自带的武器（多数 Synty 角色预制体自带同风格武器）；
                // 若新模型没有武器而旧模型有，则尝试按旧武器名同款补挂。
                int newWeapon = CountWeapon(newModel.transform);
                if (newWeapon == 0 && !string.IsNullOrEmpty(oldWeaponName))
                {
                    TryAttachWeapon(newModel.transform, oldWeaponName, report);
                }

                // 检查这个皮肤的材质能否被 4 套配色覆盖（不属于 FantasyRivals_01_* 的换不上去）
                var atlasOk = false;
                var matSeen = new System.Collections.Generic.HashSet<string>();
                foreach (var r in newModel.GetComponentsInChildren<Renderer>(true))
                    foreach (var mm in r.sharedMaterials)
                        if (mm != null) matSeen.Add(mm.name);
                foreach (var mn in matSeen)
                    if (mn.StartsWith("FantasyRivals_01_")) { atlasOk = true; break; }

                if (!atlasOk)
                {
                    report.AppendLine($"[SkinSetup] ⚠ {c.tag} 皮肤 ← {modelPrefab.name} 的材质不属于角色图集"
                                      + $"（{string.Join("/", matSeen)}）→ 配色对这套皮肤**不生效**");
                }

                var saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
                report.AppendLine($"[SkinSetup] ✓ {c.tag} 皮肤 ← {modelPrefab.name} → {Path.GetFileName(outPath)}"
                                  + $"（武器 {CountWeapon(saved != null ? saved.transform.Find("Visual").GetChild(0) : null)}）");
                return saved;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>统计带 "SM_Wep" 前缀的武器节点数（0 = 这个模型没有武器）。</summary>
        private static int CountWeapon(Transform root)
        {
            if (root == null) return 0;
            int n = 0;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("SM_Wep")) n++;
            return n;
        }

        /// <summary>
        /// 新模型没有武器 → 从工程里已有的武器资产找同款补挂。
        /// 【为什么要做】不同 Synty 角色预制体带武器的情况不一致；
        ///   战斗里角色靠"手部节点 + 武器"表现攻击，没武器会显得空手挥砍。
        /// 找不到就只打日志，不强行造武器（避免挂错位置反而更难看）。
        /// </summary>
        private static void TryAttachWeapon(Transform modelRoot, string oldWeaponName, StringBuilder report)
        {
            // 在 _Game/Art/Weapon 里找同名或同系列
            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_Game/Art/Weapon" });
            GameObject best = null;
            foreach (var g in guids)
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go == null) continue;
                if (go.name == oldWeaponName) { best = go; break; }        // 同名优先
                if (best == null && go.name.StartsWith("SM_Wep")) best = go; // 兜底取第一个
            }

            // 找手部挂点（Synty 角色一般有 hand_r / RightHand 之类的骨骼）
            Transform hand = null;
            foreach (var t in modelRoot.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("hand_r") || n.Contains("righthand") || n.Contains("hand.r"))
                { hand = t; break; }
            }

            if (best == null || hand == null)
            {
                report.AppendLine($"       · 未补武器（资产={ (best != null ? best.name : "无") }，手部挂点={ (hand != null ? hand.name : "无") }）");
                return;
            }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(best, hand);
            inst.name = best.name;
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            report.AppendLine($"       · 补挂武器 {best.name} → {hand.name}");
        }

        private static void EnsureDir(string dir)
        {
            if (AssetDatabase.IsValidFolder(dir)) return;
            string parent = Path.GetDirectoryName(dir).Replace('\\', '/');
            string leaf = Path.GetFileName(dir);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureDir(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
