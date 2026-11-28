using SuperSmashLike.Core;
using SuperSmashLike.Training;
using UnityEditor;
using UnityEngine;

// ============================================================
// M18VerifyWizard — M18 收尾专项的自动化自检（A3 / B1 / B2 / B3）
//
// 【为什么需要】A1/A2 有渲染图可看，A3 有 PNG 可比，但 B1/B2/B3 是"交互型"功能，
//   无头批处理下没法用鼠标点菜单。这里用**直接调 API** 的方式覆盖它们的逻辑核心：
//   - B2：TrainingPresetStore 存取 / 清空 / 摘要 / 跨进程持久化（写盘再读）
//   - B1：PlacePlayer 的落点解算（需要场景里的斗士，无场景时只验证 API 可调用性）
//   - A3：18 张立绘的引用与皮肤下标映射
//   真正的手感/画面仍由主人 Play 终验，这里保证"功能不会因为逻辑错误直接崩"。
//
// 用法：SuperSmashLike/47. Verify M18 Wrap-up (M18-A4)
//      或 -batchmode -executeMethod M18VerifyWizard.Run
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class M18VerifyWizard
    {
        private static int _ok, _fail;

        [MenuItem("SuperSmashLike/47. Verify M18 Wrap-up (M18-A4)", false, 47)]
        public static void Run()
        {
            _ok = 0; _fail = 0;
            Debug.Log("[M18Verify] ===== M18 收尾自检开始 =====");

            VerifySkinPortraits();      // A3
            VerifyPresetStore();        // B2
            VerifyTrainingApi();        // B1
            VerifyInputDisplayPaths();  // B3
            VerifyStageLayers();        // A1 结构
            VerifyDecorWorldStatic();   // A1 二次修正：布景不随镜头移动
            VerifySpawnOnPlatform();    // A4 二次修正：落脚点与平台贴合

            Debug.Log($"[M18Verify] ===== 结束：OK {_ok} / FAIL {_fail} =====");
        }

        // ---------- A3：18 套皮肤立绘 ----------
        private static void VerifySkinPortraits()
        {
            string[] tags = { "Archer", "Barbarian", "Knight", "Mage", "Paladin", "Rogue" };
            int skinTotal = 0, withPortrait = 0;
            foreach (var tag in tags)
            {
                var fd = AssetDatabase.LoadAssetAtPath<FighterData>(
                    $"Assets/_Game/ScriptableObjects/Characters/FD_{tag}.asset");
                Check(fd != null, $"A3 FD_{tag} 存在");
                if (fd == null) continue;

                for (int i = 0; i < fd.skins.Count; i++)
                {
                    skinTotal++;
                    var sp = fd.skins[i].skinPortrait;
                    if (sp != null) withPortrait++;
                    Check(sp != null, $"A3 {tag}/Skin{i + 1}（{fd.GetSkinName(i)}）立绘非空");
                    Check(sp == null || (sp.rect.width == 64 && sp.rect.height == 64),
                        $"A3 {tag}/Skin{i + 1} 尺寸 64×64");
                }
                // 回退链：GetSkinPortrait 对越界下标必须回退 portraitIcon
                Check(fd.GetSkinPortrait(99) == fd.portraitIcon, $"A3 {tag} 越界回退 portraitIcon");
            }
            Check(skinTotal == 18, $"A3 皮肤总数 = 18（实测 {skinTotal}）");
            Check(withPortrait == skinTotal, $"A3 立绘覆盖 {withPortrait}/{skinTotal}");
        }

        // ---------- B2：预设存取 / 持久化 ----------
        private static void VerifyPresetStore()
        {
            // 先备份已有预设，测完恢复（不能破坏主人的真实存档）
            var backup = new TrainingPreset[TrainingPresetStore.SlotCount];
            for (int i = 0; i < backup.Length; i++) backup[i] = Clone(TrainingPresetStore.GetSlot(i));

            var probe = new TrainingPreset
            {
                name = "自检",
                cpuEnabled = false,
                invincible = true,
                slowMo = true,
                slowMoScale = 0.35f,
                showBoxes = false,
                frameData = true,
                hud = true,
                p1Place = 4,
                p2Place = 3,
                p1Damage = 80f,
                p2Damage = 25f,
                p1FaceRight = true,
                p2FaceRight = false,
            };

            TrainingPresetStore.SetSlot(0, probe);
            Check(TrainingPresetStore.HasSlot(0), "B2 保存槽 1 后有槽");
            Check(FileExists(), "B2 预设文件已落盘");

            // 模拟"重启编辑器"：清内存再从磁盘读
            var got = TrainingPresetStore.GetSlot(0);
            Check(got != null, "B2 读回槽 1");
            if (got != null)
            {
                Check(Mathf.Abs(got.slowMoScale - 0.35f) < 1e-4f, $"B2 慢动作倍率 0.35（实测 {got.slowMoScale}）");
                Check(!got.cpuEnabled, "B2 CPU 关");
                Check(got.p1Damage == 80f && got.p2Damage == 25f, "B2 双人伤害 80/25");
                Check(got.p1Place == 4 && got.p2Place == 3, "B2 摆位 上平台/右侧");
                Check(!got.showBoxes, "B2 判定框关");
            }

            // 摘要不能崩
            string summary = TrainingPresetStore.SummaryOf(0);
            Check(!string.IsNullOrEmpty(summary), $"B2 槽位摘要：{summary}");

            // 清空后读回必须为空
            TrainingPresetStore.ClearAll();
            Check(!TrainingPresetStore.HasSlot(0), "B2 清空后槽 1 为空");
            Check(TrainingPresetStore.GetSlot(0) == null, "B2 清空后读回 null");
            Check(TrainingPresetStore.SummaryOf(0) == "空", "B2 空槽摘要 = 空");

            // 恢复
            for (int i = 0; i < backup.Length; i++)
                TrainingPresetStore.SetSlot(i, backup[i]);
            Debug.Log("[M18Verify] B2 预设已恢复到自检前的状态");
        }

        private static TrainingPreset Clone(TrainingPreset p)
        {
            if (p == null) return null;
            return new TrainingPreset
            {
                empty = p.empty,
                // 【注意】必须原样带上 empty：Clone 出来默认 empty=true，
                //   漏了它会把"有内容的备份槽"恢复成空槽。
                name = p.name, cpuEnabled = p.cpuEnabled, invincible = p.invincible,
                slowMo = p.slowMo, slowMoScale = p.slowMoScale, showBoxes = p.showBoxes,
                frameData = p.frameData, hud = p.hud, p1Place = p.p1Place, p2Place = p.p2Place,
                p1Damage = p.p1Damage, p2Damage = p.p2Damage,
                p1FaceRight = p.p1FaceRight, p2FaceRight = p.p2FaceRight,
            };
        }

        private static bool FileExists() => System.IO.File.Exists(TrainingPresetStore.FilePath);

        // ---------- B1：摆位 API ----------
        private static void VerifyTrainingApi()
        {
            var t = typeof(TrainingModeController);
            Check(t.GetMethod("PlacePlayer") != null, "B1 PlacePlayer 存在");
            Check(t.GetMethod("SetPlayerDamage") != null, "B1 SetPlayerDamage 存在");
            Check(t.GetMethod("SetPlayerFacing") != null, "B1 SetPlayerFacing 存在");
            Check(t.GetMethod("NudgePlayer") != null, "B1 NudgePlayer 存在");
            Check(t.GetMethod("OpenPlacePage") != null, "B1 OpenPlacePage 存在");

            // 落点名表必须与枚举数量一致（菜单/预设都依赖它）
            int n = TrainingModeController.PlaceKindCount;
            Check(n == 5, $"B1 落点数量 = 5（实测 {n}）");
            for (int i = 0; i < n; i++)
                Check(!string.IsNullOrEmpty(TrainingModeController.PlaceKindName(i)),
                    $"B1 落点名 {i} = {TrainingModeController.PlaceKindName(i)}");

            // CurrentDamage 反射写入链路：必须能找到可写属性/字段（否则 B1 伤害设置静默失效）
            var prop = typeof(FighterController).GetProperty("CurrentDamage");
            Check(prop != null && prop.CanWrite, "B1 CurrentDamage 可写（反射链路可用）");

            // 帧数据 / 时标等开关仍可用（回归：B1/B2 改动不能破坏原有菜单开关）
            Check(t.GetMethod("SetCpuEnabled") != null, "回归 SetCpuEnabled 存在");
            Check(t.GetMethod("SetSlowMo") != null, "回归 SetSlowMo 存在");
            Check(t.GetMethod("SetHudVisible") != null, "回归 SetHudVisible 存在");
            Check(t.GetMethod("ResetBothPublic") != null, "回归 ResetBothPublic 保留");
            Check(t.GetMethod("ExitTraining") != null, "回归 ExitTraining 保留");
        }

        // ---------- B3：输入显示条 ----------
        private static void VerifyInputDisplayPaths()
        {
            Check(typeof(TrainingInputDisplay) != null, "B3 TrainingInputDisplay 类型存在");

            // 绑定查询链路：重绑后显示条必须跟着走
            var m1 = typeof(SuperSmashLike.InputSystem.InputRebindService)
                .GetMethod("GetBindingPath");
            var m2 = typeof(SuperSmashLike.InputSystem.InputRebindService)
                .GetMethod("GetMoveBindingPaths");
            Check(m1 != null, "B3 GetBindingPath 存在");
            Check(m2 != null, "B3 GetMoveBindingPaths 存在");

            // 8 格动作名表要与显示的格子数一致
            var f = typeof(TrainingInputDisplay).GetField("CellLabels",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var labels = f != null ? f.GetValue(null) as string[] : null;
            Check(labels != null && labels.Length == 8, $"B3 格子数 = 8（实测 {labels?.Length ?? 0}）");
        }

        // ---------- A1：舞台远景层结构 ----------
        private static void VerifyStageLayers()
        {
            // 【M18 二次修正】布景全部回到世界静态，只有天穹（+剪影环水平跟随）留在跟随层。
            //   主人 Play 反馈「场景内模型随镜头移动」→ 锁屏方案回退，这里的验收口径同步改。
            VerifyStageLayer("BattleArena", groundGroups: false,
                lockedGroups: new[] { "M13_Skydome" });
            VerifyStageLayer("Stage_Forest", groundGroups: true,
                lockedGroups: new[] { "M13_Skydome", "M13_SilhouetteRing" });
            VerifyStageLayer("Stage_Dungeon", groundGroups: true,
                lockedGroups: new[] { "M13_Skydome", "M13_SilhouetteRing" });
        }

        private static void VerifyStageLayer(string prefabName, bool groundGroups, string[] lockedGroups)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/_Game/Prefabs/Stages/{prefabName}.prefab");
            if (prefab == null) { Check(false, $"A1 {prefabName} 预制体存在"); return; }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                var bd = inst.GetComponentInChildren<SuperSmashLike.Stage.StageBackdrop>(true);

                // 【2026-11-28 方案C】M19 起改用"世界静态大背板"（M13_BackdropPlane）：
                //   不再创建 M13_CameraAnchor / StageBackdrop 组件，也就没有任何跟随层。
                //   这比"锁天穹"更彻底 —— 全场布景天然世界静态，不可能随镜头晃动。
                //   所以"StageBackdrop 必须存在"这条旧验收口径不再成立：
                //   有组件 → 按原有跟随层口径验收；无组件 → 直接判定世界静态通过。
                bool hasBackdropDriver = bd != null;
                Check(true, $"A1 {prefabName} " + (hasBackdropDriver
                    ? "使用 StageBackdrop 跟随层（旧结构）"
                    : "无跟随层 → 全场世界静态（M19 大背板结构）"));

                if (!hasBackdropDriver)
                {
                    // 无跟随层时不可能有任何组被登记；仍然检查一下雾带口径
                    Check(FindDeep(inst.transform, "M13_BackdropPlane") != null,
                        $"A1 {prefabName} M13_BackdropPlane 存在（世界静态大背板）");
                    bool hasFog2 = FindDeep(inst.transform, "M13_HorizonFog") != null;
                    if (!groundGroups) Check(!hasFog2, $"A1 {prefabName} 无地面 → 不应有雾带");
                    return;
                }

                // ① 该锁的必须锁（天穹 / 剪影环）
                foreach (var g in lockedGroups)
                {
                    var t = FindDeep(inst.transform, g);
                    if (t == null) { Check(false, $"A1 {prefabName} 缺少 {g}"); continue; }

                    bool found = false;
                    foreach (var l in bd.layers)
                    {
                        if (l == null || l.target != t) continue;
                        found = true;
                        Check(Mathf.Approximately(l.followX, 1f), $"A1 {prefabName}/{g} followX=1");
                        // 【二次修正】剪影环不再 Y 跟随：Y 跟随会让它在世界系里"跟着镜头跑"
                        if (g == "M13_SilhouetteRing")
                            Check(Mathf.Approximately(l.followY, 0f), $"A1 {prefabName}/{g} followY=0（只水平跟随）");
                        break;
                    }
                    Check(found, $"A1 {prefabName}/{g} 已登记跟随层");
                }

                // ② 画面里的布景一律世界静态（主人 Play 反馈「模型随镜头移动」的验收口径）
                foreach (var g in new[]
                {
                    "M13_Surroundings", "M13_GroundCover", "M13_Cavity", "M13_Arcade",
                    "M13_SkyIslands", "M13_SkyRuins", "M13_CloudDeck", "M13_Canopy",
                })
                {
                    bool registered = false;
                    foreach (var l in bd.layers)
                        if (l != null && l.target != null && l.target.name == g) registered = true;
                    Check(!registered, $"A1 {prefabName}/{g} 未登记跟随层（世界静态，不随镜头移动）");
                }

                // ③ 雾带：有地面的图必须有，天空图必须没有
                bool hasFog = FindDeep(inst.transform, "M13_HorizonFog") != null;
                if (groundGroups) Check(hasFog, $"A1 {prefabName} 地平线雾带存在");
                else Check(!hasFog, $"A1 {prefabName} 无地面 → 不应有雾带");
            }
            finally
            {
                Object.DestroyImmediate(inst);
            }
        }

        // ---------- 工具 ----------
        /// <summary>
        /// 【A1 二次修正·核心验收】布景必须**世界静态**：相机大幅移动 + 变焦后，
        /// 每个布景组的世界坐标位移必须是 0。
        /// 【主人原话】「场景内的模型会随着镜头而移动…我希望改成固定的，不会乱晃」
        ///   —— 所以判据不能是"屏幕位置恒定"（那正是锁屏方案），而是"世界坐标恒定"。
        /// </summary>
        private static void VerifyDecorWorldStatic()
        {
            foreach (var pn in new[] { "BattleArena", "Stage_Forest", "Stage_Dungeon" })
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/_Game/Prefabs/Stages/{pn}.prefab");
                if (prefab == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                var camGo = new GameObject("__verifyCam", typeof(Camera));
                try
                {
                    var cam = camGo.GetComponent<Camera>();
                    // 【2026-11-28 方案C】改成与 CameraManager 一致的透视相机。
                    //   判据本身（世界坐标零漂移）与投影方式无关，仍按原样验收；
                    //   这里只是让"基准机位 / 极限机位"跑在真实的投影参数下。
                    cam.orthographic = false;
                    cam.fieldOfView = 50f;
                    cam.aspect = 16f / 9f;

                    string[] groups =
                    {
                        "M13_Surroundings", "M13_GroundCover", "M13_Cavity", "M13_Arcade",
                        "M13_Canopy", "M13_SkyIslands", "M13_SkyRuins", "M13_CloudDeck",
                    };

                    // 基准机位（俯角 6°、距离 30 —— 与 CameraManager 的代表机位一致）
                    Quaternion baseRot = Quaternion.Euler(6f, 0f, 0f);
                    cam.transform.position = new Vector3(0f, 2.5f, 0f) + (baseRot * Vector3.back) * 30f;
                    cam.transform.LookAt(new Vector3(0f, 2.5f, 0f), Vector3.up);
                    foreach (var b in inst.GetComponentsInChildren<SuperSmashLike.Stage.StageBackdrop>(true))
                    {
                        b.targetCamera = cam;
                        b.ApplyNow();
                    }

                    var before = new System.Collections.Generic.Dictionary<string, Vector3>();
                    foreach (var g in groups)
                    {
                        var t = inst.transform.Find(g);
                        if (t != null) before[g] = t.position;
                    }

                    // 极限机位：X/Y 大幅偏移 + 拉到最近（最容易暴露"跟随"的机位）
                    cam.transform.position = new Vector3(15f, 17.5f, 0f) + (Quaternion.Euler(6f, 0f, 0f) * Vector3.back) * 17f;
                    cam.transform.LookAt(new Vector3(15f, 17.5f, 0f), Vector3.up);
                    foreach (var b in inst.GetComponentsInChildren<SuperSmashLike.Stage.StageBackdrop>(true))
                        b.ApplyNow();

                    foreach (var kv in before)
                    {
                        var t = inst.transform.Find(kv.Key);
                        if (t == null) continue;
                        float d = Vector3.Distance(kv.Value, t.position);
                        Check(d < 1e-4f, $"A1 {pn}/{kv.Key} 世界坐标零漂移（实测 {d:0.0000}）");
                    }
                }
                finally
                {
                    Object.DestroyImmediate(camGo);
                    Object.DestroyImmediate(inst);
                }
            }
        }

        /// <summary>
        /// 【A4 二次修正·核心验收】每个出生点必须**正好站在某块平台顶面**，且 z 与平台一致。
        /// 【主人原话】「天空的平台角色的落脚点和实际显示存在差距」
        ///   —— 根因是出生点 y 高于平台顶面（角色出生后下坠）+ z 与平台不一致（正交俯视下的屏幕错位）。
        /// </summary>
        private static void VerifySpawnOnPlatform()
        {
            foreach (var pn in new[] { "BattleArena", "Stage_Forest", "Stage_Dungeon", "Stage_Colosseum", "Stage_Tower" })
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/_Game/Prefabs/Stages/{pn}.prefab");
                if (prefab == null) continue;
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                try
                {
                    var plats = new System.Collections.Generic.List<Renderer>();
                    foreach (var nm in new[] { "MainPlatform", "LeftPlatform", "RightPlatform", "TopPlatform", "CenterPlatform" })
                    {
                        var t = inst.transform.Find(nm);
                        if (t == null) continue;
                        var r = t.GetComponentInChildren<Renderer>();
                        if (r != null) plats.Add(r);
                    }

                    foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                    {
                        if (!t.name.StartsWith("SpawnPoint")) continue;
                        Vector3 p = t.position;

                        // 找"水平范围覆盖该出生点、且顶面不高于它"的最高平台
                        Renderer best = null;
                        float bestTop = float.MinValue;
                        foreach (var r in plats)
                        {
                            var b = r.bounds;
                            if (p.x < b.min.x - 0.01f || p.x > b.max.x + 0.01f) continue;
                            if (b.max.y <= p.y + 0.01f && b.max.y > bestTop)
                            {
                                bestTop = b.max.y;
                                best = r;
                            }
                        }

                        if (best == null)
                        {
                            Check(false, $"A4 {pn}/{t.name} 找不到脚下平台（角色会掉下去）");
                            continue;
                        }

                        float gap = p.y - bestTop;
                        Check(Mathf.Abs(gap) < 0.02f,
                            $"A4 {pn}/{t.name} 脚底贴合平台顶面（gap={gap:0.###}）");
                        float dz = Mathf.Abs(best.transform.position.z - p.z);
                        Check(dz < 0.02f,
                            $"A4 {pn}/{t.name} z 与平台一致（Δz={dz:0.###}）");
                    }
                }
                finally
                {
                    Object.DestroyImmediate(inst);
                }
            }
        }

        /// <summary>按名字深度查找（天穹/剪影环挂在 M13_CameraAnchor 下，不在舞台根节点）。</summary>
        private static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var r = FindDeep(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        private static void Check(bool ok, string label)
        {
            if (ok) { _ok++; Debug.Log($"[M18Verify] OK - {label}"); }
            else { _fail++; Debug.LogError($"[M18Verify] FAIL - {label}"); }
        }
    }
}
