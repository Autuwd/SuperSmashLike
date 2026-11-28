using System.Collections.Generic;
using System.IO;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace SuperSmashLike.EditorTools
{
    // ============================================================
    // TestArenaWizard — 生成「角色与技能测试场」独立场景
    // ------------------------------------------------------------
    // 【做什么】
    //   创建一个不经过任何菜单的场景：打开即可直接对战，
    //   游戏内可用 F1~F8 热键实时切换角色 / 开关 AI / 开关判定框可视化。
    //
    // 【为什么需要】
    //   正常流程是 主菜单 → 选人 → 选图 → 开战，调一个招式要走完整条链路，
    //   而且没法在运行时看判定框。测试场把这条链路压缩成"打开就开打"。
    //
    // 【产出】
    //   Assets/_Game/Scenes/DevTestArena.unity
    //     + 两个角色（可热键切换）
    //     + 一块平台
    //     + TestArenaRuntime（运行时热键与 HUD）
    // ============================================================
    public static class TestArenaWizard
    {
        private const string ScenePath = "Assets/_Game/Scenes/DevTestArena.unity";
        private const string FighterDir = "Assets/_Game/Prefabs/Fighters";
        private const string StageDir = "Assets/_Game/Prefabs/Stages";

        // 【M15】角色往镜头方向挪 1 单位。
        // 【为什么】舞台平台块 z 跨度是 -0.5 ~ +0.5，而角色原先在 z=0，
        //   正好嵌在板厚中间 → 26° 俯角下板面前沿把角色下半身挡住，
        //   画面上只剩半截人站在一块大灰砖上。z=-1.0 站到板前就没这个问题。
        private const float CharZ = -1.0f;

        private static readonly string[] CharNames = { "Archer", "Barbarian", "Knight", "Mage", "Paladin", "Rogue" };

        [MenuItem("SuperSmashLike/60. Build Dev Test Arena")]
        public static void Build()
        {
            // 1) 新建空场景
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 2) 相机：与正式战斗一致的**透视**俯角（2026-11-28 方案C 由正交改为透视）
            var camGo = new GameObject("MainCamera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = false;
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 400f;
            cam.backgroundColor = new Color(0.18f, 0.14f, 0.105f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            // 俯角 6°、注视点 (0, 2.5, 0)、距离 30（与 CameraManager 的代表机位一致）
            camGo.transform.position = new Vector3(0f, 2.5f + 30f * Mathf.Sin(6f * Mathf.Deg2Rad),
                                                    -30f * Mathf.Cos(6f * Mathf.Deg2Rad));
            camGo.transform.rotation = Quaternion.Euler(6f, 0f, 0f);
            camGo.AddComponent<AudioListener>();

            // 3) 灯光
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.color = new Color(1f, 0.96f, 0.88f);
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            // 4) 平台：直接复用一个舞台预制体，省得手搭碰撞体
            string stagePath = PickStagePrefab();
            if (stagePath != null)
            {
                var stagePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(stagePath);
                if (stagePrefab != null)
                {
                    var stage = (GameObject)PrefabUtility.InstantiatePrefab(stagePrefab);
                    stage.name = "Stage";
                    stage.transform.position = Vector3.zero;
                }
            }
            if (GameObject.Find("Stage") == null)
            {
                // 兜底：手搭一块地面
                var ground = new GameObject("Stage");
                var box = ground.AddComponent<BoxCollider2D>();
                box.size = new Vector2(40f, 1f);
                ground.transform.position = new Vector3(0f, -0.5f, 0f);
                int groundLayer = LayerMask.NameToLayer("Ground");
                if (groundLayer >= 0) ground.layer = groundLayer;
            }

            // 5) 两个角色
            var p1 = SpawnFighter(CharNames[0], new Vector3(-3f, 1.5f, CharZ));
            var p2 = SpawnFighter(CharNames[2], new Vector3(3f, 1.5f, CharZ));

            // 6) GameManager（跳过菜单直接开战）
            var gmGo = new GameObject("GameManager");
            var gmType = System.Type.GetType("SuperSmashLike.Core.GameManager, Assembly-CSharp");
            if (gmType != null)
            {
                var gm = gmGo.AddComponent(gmType);
                var skip = gmType.GetField("skipToBattle");
                if (skip != null) skip.SetValue(gm, true);

                // 【重要】必须拖入 GameSettings 资产，否则 gameSettings 为 null，
                // 所有 GameManager.Instance.gameSettings.xxx 直接访问都会 NRE
                // （表现为打人没伤害、投技一放就崩）。
                var gsField = gmType.GetField("gameSettings");
                if (gsField != null && gsField.GetValue(gm) == null)
                {
                    var gsGuids = AssetDatabase.FindAssets("t:GameSettings");
                    if (gsGuids != null && gsGuids.Length > 0)
                    {
                        var gsPath = AssetDatabase.GUIDToAssetPath(gsGuids[0]);
                        var gs = AssetDatabase.LoadAssetAtPath<GameSettings>(gsPath);
                        if (gs != null) gsField.SetValue(gm, gs);
                    }
                    else Debug.LogWarning("[TestArenaWizard] 工程里没有 GameSettings 资产，测试场将用安全兜底值");
                }
            }

            // 7) EventSystem（UI 交互）
            if (Object.FindObjectOfType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var esGo = new GameObject("EventSystem");
                esGo.AddComponent<UnityEngine.EventSystems.EventSystem>();
                esGo.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
            }

            // 8) 运行时热键与 HUD
            var hudGo = new GameObject("TestArenaHUD");
            var runtime = hudGo.AddComponent<TestArenaRuntime>();
            runtime.playerOne = p1;
            runtime.playerTwo = p2;
            runtime.characterNames = CharNames;

            // 9) 保存
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();

            // 10) 加进 Build Settings，方便直接 Build & Run 测手感
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (!scenes.Exists(s => s.path == ScenePath))
            {
                scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }

            Debug.Log($"[TestArenaWizard] 已生成测试场：{ScenePath}");
            EditorSceneManager.OpenScene(ScenePath);
        }

        private static string PickStagePrefab()
        {
            if (!AssetDatabase.IsValidFolder(StageDir)) return null;
            // 【M15】优先用地牢舞台 —— BattleArena 只有 4 个 MeshRenderer（纯色板），
            //   Stage_Dungeon 有 35 个（柱子/墙/水），视觉上至少看得出这是个场景。
            string[] preferred = { "Stage_Dungeon", "Stage_Forest", "Stage_Colosseum", "BattleArena" };
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { StageDir });
            foreach (var want in preferred)
            {
                foreach (var g in guids)
                {
                    string p = AssetDatabase.GUIDToAssetPath(g);
                    if (p.Contains(want)) return p;
                }
            }
            return guids.Length > 0 ? AssetDatabase.GUIDToAssetPath(guids[0]) : null;
        }

        private static GameObject SpawnFighter(string charName, Vector3 pos)
        {
            string path = $"{FighterDir}/Fighter_{charName}.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogWarning($"[TestArenaWizard] 找不到角色预制体：{path}");
                return null;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = $"Test_{charName}";
            go.transform.position = pos;
            return go;
        }
    }
}
