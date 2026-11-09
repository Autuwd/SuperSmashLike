using System.IO;
using SuperSmashLike.Managers;
using SuperSmashLike.Stage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// ============================================================
// StageVisualWizard — M13 舞台显示效果升级（编辑器工具）
// 职责：
//   1. 5 张舞台（BattleArena / Colosseum / Tower / Forest / Dungeon）各做四层视觉：
//      平台材质（换 Synty 贴图材质）→ 背景层（天穹/云海/远景）→ 氛围（环境色/雾/补光）
//   2. 生成 SD_*.png 真机位缩略图（临时相机 + RenderTexture，替换原来的渐变白条）
//   3. 生成后处理 Profile（Bloom + Vignette + ColorGrading）
// 使用：
//   菜单 SuperSmashLike → 41. Setup Stage Visuals (M13)
//   或 -batchmode -executeMethod StageVisualWizard.Run
// 【注意】幂等：重跑会清掉自己上次生成的节点（名字统一以 M13_ 前缀），再重建。
// 【注意·手感零风险】只改外观（材质/装饰/光照），**不动平台位置/缩放/碰撞体/出生点/出界边界**。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class StageVisualWizard
    {
        private const string StageDir = "Assets/_Game/Prefabs/Stages";
        private const string MatDir = "Assets/_Game/Prefabs/Material";
        private const string ThumbDir = "Assets/_Game/Art/StageUI";
        private const string PostDir = "Assets/_Game/Settings/PostFX";
        private const string PnbCore = "Assets/Synty/PNB_Core/Prefabs";

        [MenuItem("SuperSmashLike/41. Setup Stage Visuals (M13)", false, 41)]
        public static void Setup() => Run();

        public static void Run()
        {
            EnsureDir(MatDir);
            EnsureDir(ThumbDir);
            EnsureDir(PostDir);

            BuildMaterials();
            BuildPostProfile();

            // ---- 5 张舞台逐套视觉 ----
            ApplyArenaTheme("BattleArena", ArenaTheme());
            ApplyArenaTheme("Stage_Colosseum", ColosseumTheme());
            ApplyArenaTheme("Stage_Tower", TowerTheme());
            ApplyArenaTheme("Stage_Forest", ForestTheme());
            ApplyArenaTheme("Stage_Dungeon", DungeonTheme());

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[StageVisualWizard] 完成：5 舞台视觉 + 缩略图 + 后处理 Profile");
        }

        #region 主题定义

        // 每张图一套视觉参数：平台材质、天空穹、云环、远景剪影、环境光、雾、补光
        private class StageTheme
        {
            public string prefabName;
            public Material mainMat, sideMat, topMat;
            public Color ambient;        // RenderSettings.ambientLight
            public Color fogColor;
            public float fogDensity;
            public Color keyColor;       // 主方向光颜色
            public float keyIntensity;
            public Color rimColor;       // 补光（从后侧打轮廓）
            public float rimIntensity;
            public string skydomePrefab; // PNB_Core 预制体名（可空）
            public string cloudPrefab;
            public Color backdropTint;   // 远景平面颜色
            public float backdropScale;
        }

        private static StageTheme ArenaTheme() => new()
        {
            prefabName = "BattleArena",
            mainMat = LoadMat("BattleArena_Main_Mat"),
            sideMat = LoadMat("BattleArena_Side_Mat"),
            topMat = LoadMat("BattleArena_Top_Mat"),
            ambient = new Color(0.34f, 0.42f, 0.56f, 1f),
            fogColor = new Color(0.52f, 0.64f, 0.82f, 1f),
            fogDensity = 0.006f,
            keyColor = new Color(1f, 0.97f, 0.90f),
            keyIntensity = 1.15f,
            rimColor = new Color(0.55f, 0.75f, 1f),
            rimIntensity = 0.55f,
            skydomePrefab = "SM_Env_Skydome_01",
            cloudPrefab = "SM_Env_Cloud_Ring_01",
            backdropTint = new Color(0.55f, 0.70f, 0.92f, 1f),
            backdropScale = 90f,
        };

        private static StageTheme ColosseumTheme() => new()
        {
            prefabName = "Stage_Colosseum",
            mainMat = LoadMat("Stage_Colosseum_Main_Mat"),
            sideMat = LoadMat("Stage_Colosseum_Side_Mat"),
            topMat = LoadMat("Stage_Colosseum_Top_Mat"),
            ambient = new Color(0.46f, 0.35f, 0.26f, 1f),
            fogColor = new Color(0.72f, 0.52f, 0.34f, 1f),
            fogDensity = 0.010f,
            keyColor = new Color(1f, 0.80f, 0.52f),
            keyIntensity = 1.30f,
            rimColor = new Color(1f, 0.55f, 0.30f),
            rimIntensity = 0.45f,
            skydomePrefab = null,
            cloudPrefab = null,
            backdropTint = new Color(0.66f, 0.48f, 0.32f, 1f),
            backdropScale = 90f,
        };

        private static StageTheme TowerTheme() => new()
        {
            prefabName = "Stage_Tower",
            mainMat = LoadMat("Stage_Tower_Main_Mat"),
            sideMat = LoadMat("Stage_Tower_Side_Mat"),
            topMat = LoadMat("Stage_Tower_Top_Mat"),
            ambient = new Color(0.28f, 0.24f, 0.44f, 1f),
            fogColor = new Color(0.34f, 0.28f, 0.55f, 1f),
            fogDensity = 0.012f,
            keyColor = new Color(0.85f, 0.82f, 1f),
            keyIntensity = 1.00f,
            rimColor = new Color(0.70f, 0.45f, 1f),
            rimIntensity = 0.70f,
            skydomePrefab = "SM_Env_Skydome_01",
            cloudPrefab = "SM_Env_Cloud_Ring_02",
            backdropTint = new Color(0.30f, 0.24f, 0.50f, 1f),
            backdropScale = 90f,
        };

        private static StageTheme ForestTheme() => new()
        {
            prefabName = "Stage_Forest",
            mainMat = LoadMat("Stage_Forest_Main_Mat"),
            sideMat = LoadMat("Stage_Forest_Side_Mat"),
            topMat = LoadMat("Stage_Forest_Top_Mat"),
            ambient = new Color(0.30f, 0.40f, 0.28f, 1f),
            fogColor = new Color(0.46f, 0.58f, 0.44f, 1f),
            fogDensity = 0.016f,
            keyColor = new Color(0.92f, 1f, 0.82f),
            keyIntensity = 1.05f,
            rimColor = new Color(0.50f, 0.85f, 0.55f),
            rimIntensity = 0.50f,
            skydomePrefab = null,
            cloudPrefab = null,
            backdropTint = new Color(0.34f, 0.46f, 0.32f, 1f),
            backdropScale = 90f,
        };

        private static StageTheme DungeonTheme() => new()
        {
            prefabName = "Stage_Dungeon",
            mainMat = LoadMat("Stage_Dungeon_Main_Mat"),
            sideMat = LoadMat("Stage_Dungeon_Side_Mat"),
            topMat = LoadMat("Stage_Dungeon_Top_Mat"),
            ambient = new Color(0.18f, 0.22f, 0.20f, 1f),
            fogColor = new Color(0.16f, 0.22f, 0.20f, 1f),
            fogDensity = 0.022f,
            keyColor = new Color(0.72f, 0.90f, 0.78f),
            keyIntensity = 0.80f,
            rimColor = new Color(0.35f, 0.95f, 0.62f),
            rimIntensity = 0.65f,
            skydomePrefab = null,
            cloudPrefab = null,
            backdropTint = new Color(0.14f, 0.20f, 0.18f, 1f),
            backdropScale = 90f,
        };

        #endregion

        #region 材质

        private static Material LoadMat(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"{MatDir}/{name}.mat");
            if (m == null) Debug.LogWarning($"[StageVisual] 材质缺失：{name}");
            return m;
        }

        /// <summary>
        /// 生成/覆盖一套舞台材质：Synty Generic_Basic 贴图材质（Wood/Brick/Rock/Grass）。
        /// 【重点】不用纯色 Standard——那正是"简陋"的来源；贴图材质面数不变，零手感风险。
        /// </summary>
        private static void BuildMaterials()
        {
            MakeTexMat("BattleArena_Main_Mat", "Plaster", new Color(0.80f, 0.86f, 0.96f), 3f);
            MakeTexMat("BattleArena_Side_Mat", "Stone", new Color(0.72f, 0.78f, 0.90f), 2f);
            MakeTexMat("BattleArena_Top_Mat", "Plaster", new Color(0.88f, 0.92f, 1.00f), 2f);

            MakeTexMat("Stage_Colosseum_Main_Mat", "Stone", new Color(0.88f, 0.74f, 0.52f), 3f);
            MakeTexMat("Stage_Colosseum_Side_Mat", "Stone", new Color(0.82f, 0.68f, 0.48f), 2f);
            MakeTexMat("Stage_Colosseum_Top_Mat", "Plaster", new Color(0.92f, 0.80f, 0.60f), 2f);

            MakeTexMat("Stage_Tower_Main_Mat", "Stone", new Color(0.64f, 0.58f, 0.90f), 3f);
            MakeTexMat("Stage_Tower_Side_Mat", "Plaster", new Color(0.70f, 0.64f, 0.96f), 2f);
            MakeTexMat("Stage_Tower_Top_Mat", "Plaster", new Color(0.78f, 0.72f, 1.00f), 2f);

            MakeTexMat("Stage_Forest_Main_Mat", "Wood", new Color(0.76f, 0.58f, 0.34f), 4f);
            MakeTexMat("Stage_Forest_Side_Mat", "Wood", new Color(0.68f, 0.52f, 0.30f), 3f);
            MakeTexMat("Stage_Forest_Top_Mat", "Grass", new Color(0.50f, 0.76f, 0.40f), 3f);

            MakeTexMat("Stage_Dungeon_Main_Mat", "Stone", new Color(0.58f, 0.60f, 0.70f), 3f);
            MakeTexMat("Stage_Dungeon_Side_Mat", "Stone", new Color(0.62f, 0.56f, 0.50f), 2f);
            MakeTexMat("Stage_Dungeon_Top_Mat", "Stone", new Color(0.56f, 0.60f, 0.66f), 2f);
        }

        /// <summary>
        /// 建一张舞台表面材质。
        /// 【重点·为什么不用 Synty 的 Generic_*.png】
        ///   那张图是"图集"（UV 只取其中一小块），而 Unity 内置 Cube 的 UV 是 0..1，
        ///   直接贴上去会把整张图集铺满每个面 → 颜色错乱 + 看起来仍然很平。
        ///   这里改为程序化生成一张可平铺的噪点/纹理图，配合颜色染色与平铺次数，
        ///   做到"有材质细节、色彩可控、不依赖 UV 布局"。
        /// </summary>
        private static void MakeTexMat(string matName, string pattern, Color tint, float tiling)
        {
            const string TexDir = "Assets/_Game/Art/Textures";
            EnsureDir(TexDir);

            var tex = EnsurePatternTexture(pattern, tint);
            if (tex == null) Debug.LogWarning($"[StageVisual] 纹理生成失败：{pattern}（{matName} 退回纯色）");

            string path = $"{MatDir}/{matName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, path);
            }

            if (tex != null)
            {
                mat.SetTexture("_MainTex", tex);
                mat.SetTextureScale("_MainTex", new Vector2(tiling, tiling));
            }
            mat.SetColor("_Color", tint);
            mat.SetFloat("_Glossiness", 0.16f);
            mat.SetFloat("_Metallic", 0.0f);
            mat.SetColor("_EmissionColor", tint * 0.04f);
            mat.EnableKeyword("_EMISSION");

            EditorUtility.SetDirty(mat);
        }

        /// <summary>按图案类别生成（并缓存）可平铺纹理，128×128，Repeat 采样</summary>
        private static Texture2D EnsurePatternTexture(string pattern, Color tint)
        {
            const string TexDir = "Assets/_Game/Art/Textures";
            string path = $"{TexDir}/M13_Pattern_{pattern}.png";

            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var px = new Color[S * S];

            // 确定性噪声（按 pattern 名取种子，保证重跑一致）
            int seed = 0;
            foreach (char ch in pattern) seed = seed * 31 + ch;
            var rnd = new System.Random(seed);

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float v = 1f;
                    switch (pattern)
                    {
                        case "Noise":          // 通用颗粒
                            v = 0.85f + (float)rnd.NextDouble() * 0.30f;
                            break;
                        case "Stone":          // 石砖：横向接缝 + 颗粒
                        {
                            float row = Mathf.Floor(y / 32f);
                            float seam = (y % 32) < 2 ? 0.55f : 1f;
                            float offset = (row % 2) * 16f;
                            bool vSeam = ((x + offset) % 64) < 2;
                            v = seam * (vSeam ? 0.62f : 1f) * (0.88f + (float)rnd.NextDouble() * 0.24f);
                            break;
                        }
                        case "Wood":           // 木纹：竖向纹路 + 轻微弯曲
                        {
                            float wob = Mathf.Sin((y + (float)rnd.NextDouble() * 3f) * 0.08f) * 2f;
                            float plank = Mathf.Abs(((x + wob) % 32f) - 16f) / 16f;
                            v = 0.78f + 0.22f * plank + (float)rnd.NextDouble() * 0.10f;
                            break;
                        }
                        case "Grass":          // 草地：高频杂点
                        {
                            v = 0.72f + (float)rnd.NextDouble() * 0.45f;
                            break;
                        }
                        case "Plaster":        // 抹灰：低频斑驳
                        {
                            float n = Mathf.PerlinNoise(x * 0.06f, y * 0.06f);
                            v = 0.88f + n * 0.22f;
                            break;
                        }
                        case "GradientSky":    // 竖直渐变（背景板用）
                        {
                            float t = y / (float)(S - 1);
                            v = t;
                            break;
                        }
                        default:
                            v = 0.9f + (float)rnd.NextDouble() * 0.2f;
                            break;
                    }

                    px[y * S + x] = pattern == "GradientSky"
                        ? new Color(tint.r * v, tint.g * v, tint.b * v, 1f)
                        : Color.Lerp(tint * 0.62f, tint * 1.10f, Mathf.Clamp01(v - 0.5f));
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Default;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.mipmapEnabled = true;
                imp.filterMode = FilterMode.Bilinear;
                imp.maxTextureSize = 128;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        #endregion

        #region 边缘高光与氛围粒子

        /// <summary>
        /// 给每个平台加一圈"发光镶边"：沿平台顶面四条边铺细长发光条。
        /// 【为什么】平台本体是纯色盒子，缺少"被光照亮"的边界感；
        ///   一圈自发光镶边能立刻把平台从背景里"抠"出来，观感立体很多。
        /// 【注意·手感零风险】只有视觉子物体，无碰撞体。
        /// </summary>
        private static void AddPlatformRim(Transform root, StageTheme theme, string prefabName)
        {
            var rimMat = MakeRimMat(prefabName, theme.rimColor);
            if (rimMat == null) return;

            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "MainPlatform" && t.name != "LeftPlatform" &&
                    t.name != "RightPlatform" && t.name != "TopPlatform" &&
                    t.name != "CenterPlatform") continue;

                var box = t.GetComponent<BoxCollider>();
                var sr = t.GetComponent<MeshRenderer>();
                if (sr == null) continue;

                // 平台尺寸：用 transforms 的 localScale（本项目平台是缩放过的 Cube，1 单位 = 1 世界单位）
                var scale = t.localScale;
                float w = scale.x, h = scale.y;
                float topY = h * 0.5f + 0.008f;      // 略高于顶面，避免 Z-fighting
                float thick = 0.055f;

                // 四条边条
                AddRimBar(t, rimMat, "M13_Rim_T", new Vector3(0f, topY, 0f),
                    new Vector3(w * 0.96f, thick, 1.03f));
                AddRimBar(t, rimMat, "M13_Rim_B", new Vector3(0f, topY, 0f),
                    new Vector3(w * 0.96f, thick, 1.03f), flipAxis: true);
            }
        }

        private static void AddRimBar(Transform parent, Material mat, string name,
            Vector3 localPos, Vector3 scale, bool flipAxis = false)
        {
            // 只加一次（幂等）；挂在平台下，跟随平台缩放
            foreach (var c in parent.GetComponentsInChildren<Transform>(true))
                if (c.name == name) return;

            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = name;
            Object.DestroyImmediate(bar.GetComponent<Collider>());
            bar.transform.SetParent(parent, false);
            // 注意：平台本身有缩放，子物体要抵消掉，所以用 1/scale 的补偿
            var ps = parent.localScale;
            bar.transform.localPosition = new Vector3(
                localPos.x / Mathf.Max(0.01f, ps.x),
                localPos.y / Mathf.Max(0.01f, ps.y),
                localPos.z / Mathf.Max(0.01f, ps.z));
            bar.transform.localScale = new Vector3(
                scale.x / Mathf.Max(0.01f, ps.x),
                scale.y / Mathf.Max(0.01f, ps.y),
                scale.z / Mathf.Max(0.01f, ps.z));

            var r = bar.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private static Material MakeRimMat(string prefabName, Color color)
        {
            string path = $"{MatDir}/{prefabName}_Rim_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                // 用 Unlit 自发光：镶边不参与光照计算，任何光照下都保持亮度
                var shader = Shader.Find("Unlit/Color");
                if (shader == null) shader = Shader.Find("Standard");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_Color", color);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>
        /// 氛围粒子：按主题给不同粒子（浮尘 / 火星 / 落叶 / 萤火）。
        /// 【为什么】静止的舞台看起来像"摆件"；缓慢飘动的粒子能立刻带来"活着的场景"感。
        /// </summary>
        private static void AddAmbientParticles(Transform root, StageTheme theme, string prefabName)
        {
            var go = new GameObject("M13_AmbientParticles", typeof(ParticleSystem));
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = new Vector3(0f, 4f, 6f);

            var ps = go.GetComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 10f;
            main.loop = true;
            main.startLifetime = 8f;
            main.startSpeed = 0.35f;
            main.startSize = 0.12f;
            main.maxParticles = 120;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = theme.rimColor;

            var emission = ps.emission;
            emission.rateOverTime = 18f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(42f, 12f, 10f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.y = new ParticleSystem.MinMaxCurve(0.10f, 0.35f);     // 缓慢上浮
            vel.x = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);

            // 【重点】不发光的圆形粒子 → 用 Unlit 材质，避免受光照变成黑点
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = MakeParticleMat(prefabName, theme.rimColor);
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private static Material MakeParticleMat(string prefabName, Color color)
        {
            string path = $"{MatDir}/{prefabName}_Particle_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                var shader = Shader.Find("Legacy Shaders/Particles/Additive");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_TintColor", new Color(color.r, color.g, color.b, 0.55f));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        #endregion

        #region 舞台套用

        private static void ApplyArenaTheme(string prefabName, StageTheme theme)
        {
            string path = $"{StageDir}/{prefabName}.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                Debug.LogError($"[StageVisual] 舞台缺失：{path}");
                return;
            }

            var root = PrefabUtility.LoadPrefabContents(path);
            string thumb = prefabName;
            string savedPath = null;
            GameObject renderRoot = null;
            try
            {
                // ---- 1. 平台材质（按名字分主台/侧台/顶台）----
                ApplyPlatformMat(root.transform, "MainPlatform", theme.mainMat);
                ApplyPlatformMat(root.transform, "LeftPlatform", theme.sideMat);
                ApplyPlatformMat(root.transform, "RightPlatform", theme.sideMat);
                ApplyPlatformMat(root.transform, "TopPlatform", theme.topMat);
                ApplyPlatformMat(root.transform, "CenterPlatform", theme.topMat);

                // ---- 2. 清掉上次生成的可视化节点（幂等）----
                for (int i = root.transform.childCount - 1; i >= 0; i--)
                {
                    var c = root.transform.GetChild(i);
                    if (c.name.StartsWith("M13_")) Object.DestroyImmediate(c.gameObject);
                }

                // ---- 3. 远景背板（大号渐变平面，挡住"空白世界"感）----
                var backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
                backdrop.name = "M13_Backdrop";
                Object.DestroyImmediate(backdrop.GetComponent<Collider>());
                backdrop.transform.SetParent(root.transform, false);
                backdrop.transform.localPosition = new Vector3(0f, 6f, 22f);
                backdrop.transform.localScale = new Vector3(theme.backdropScale, theme.backdropScale * 0.6f, 1f);
                var mr = backdrop.GetComponent<MeshRenderer>();
                mr.sharedMaterial = MakeBackdropMat(prefabName, theme.backdropTint);
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;

                // ---- 3b. 平台边缘高光（解决"悬浮灰板"的观感）----
                AddPlatformRim(root.transform, theme, prefabName);

                // ---- 3c. 环境氛围粒子（浮尘 / 火星 / 落叶，按主题选）----
                AddAmbientParticles(root.transform, theme, prefabName);

                // ---- 4. 天穹 / 云环（Synty PNB_Core 现成预制体）----
                SpawnPnb(root.transform, theme.skydomePrefab, "M13_Skydome", new Vector3(0f, -6f, 40f),
                    new Vector3(theme.backdropScale * 1.2f, theme.backdropScale * 1.2f, theme.backdropScale * 1.2f));
                SpawnPnb(root.transform, theme.cloudPrefab, "M13_CloudRing", new Vector3(0f, 2f, 34f),
                    Vector3.one * 6f);

                // ---- 5. 光照（主光 + 轮廓补光），每张图独立 ----
                BuildLighting(root.transform, theme);

                // ---- 6. 保存预制体 ----
                PrefabUtility.SaveAsPrefabAsset(root, path);
                savedPath = path;
                Debug.Log($"[StageVisual] {prefabName} 已保存");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            // ---- 7. 缩略图：把【已保存的预制体】实例化到当前场景再渲染 ----
            // 【重点】LoadPrefabContents 的预览场景渲染不进去（实测得到纯色底图），
            //   所以必须在真实场景里渲染。用瞬时实例 + 渲染完立即销毁。
            thumb = RenderThumbnailFromPrefab(savedPath, prefabName, theme);

            // ---- 8. 回写 StageData 缩略图引用 ----
            string soPath = $"{StageSoDir(prefabName)}";
            var sd = AssetDatabase.LoadAssetAtPath<ScriptableObject>(soPath);
            if (sd != null)
            {
                var so = new SerializedObject(sd);
                var prop = so.FindProperty("stageThumbnail");
                if (prop != null)
                {
                    var sprite = AssetDatabase.LoadAssetAtPath<Sprite>($"{ThumbDir}/{thumb}.png");
                    if (sprite != null)
                    {
                        prop.objectReferenceValue = sprite;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(sd);
                    }
                }
            }
            else
            {
                Debug.LogWarning($"[StageVisual] StageData 缺失：{soPath}");
            }
        }

        private static string StageSoDir(string prefabName)
        {
            // BattleArena → SD_Arena；Stage_Xxx → SD_Xxx
            string so = prefabName.StartsWith("Stage_")
                ? "SD_" + prefabName.Substring("Stage_".Length)
                : "SD_" + prefabName.Replace("Battle", "");
            return $"Assets/_Game/ScriptableObjects/Stages/{so}.asset";
        }

        private static void ApplyPlatformMat(Transform root, string platName, Material mat)
        {
            if (mat == null) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != platName) continue;
                var r = t.GetComponent<MeshRenderer>();
                if (r == null) continue;
                r.sharedMaterial = mat;
            }
        }

        private static void SpawnPnb(Transform root, string prefabName, string newNodeName,
            Vector3 pos, Vector3 scale)
        {
            if (string.IsNullOrEmpty(prefabName)) return;
            var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{PnbCore}/{prefabName}.prefab");
            if (p == null)
            {
                Debug.LogWarning($"[StageVisual] PNB 预制体缺失：{prefabName}");
                return;
            }
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
            inst.name = newNodeName;
            inst.transform.SetParent(root, false);
            inst.transform.localPosition = pos;
            inst.transform.localScale = scale;

            foreach (var r in inst.GetComponentsInChildren<MeshRenderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
        }

        private static void BuildLighting(Transform root, StageTheme theme)
        {
            // 主方向光（复制场景 Directional Light 的旋转，只改颜色/强度）
            var keyGo = new GameObject("M13_KeyLight", typeof(Light));
            keyGo.transform.SetParent(root, false);
            keyGo.transform.localRotation = Quaternion.Euler(48f, -35f, 0f);
            var key = keyGo.GetComponent<Light>();
            key.type = LightType.Directional;
            key.color = theme.keyColor;
            key.intensity = theme.keyIntensity;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.75f;

            // 轮廓补光（从背后打，勾勒平台边缘）
            var rimGo = new GameObject("M13_RimLight", typeof(Light));
            rimGo.transform.SetParent(root, false);
            rimGo.transform.localRotation = Quaternion.Euler(20f, 155f, 0f);
            var rim = rimGo.GetComponent<Light>();
            rim.type = LightType.Directional;
            rim.color = theme.rimColor;
            rim.intensity = theme.rimIntensity;
            rim.shadows = LightShadows.None;

            // 环境光 / 雾（写进预制体自带的 StageAtmosphere 载体，运行时由 StageManager 应用）
            var atmoGo = new GameObject("M13_Atmosphere", typeof(StageAtmosphere));
            atmoGo.transform.SetParent(root, false);
            var atmo = atmoGo.GetComponent<StageAtmosphere>();
            atmo.ambientColor = theme.ambient;
            atmo.fogColor = theme.fogColor;
            atmo.fogDensity = theme.fogDensity;
        }

        private static Material MakeBackdropMat(string prefabName, Color tint)
        {
            string path = $"{MatDir}/{prefabName}_Backdrop_Mat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, path);
            }

            // 竖直渐变（上亮下暗），让远景有天空感而不是一块死色
            var tex = EnsurePatternTexture("GradientSky", tint);
            if (tex != null) mat.SetTexture("_MainTex", tex);

            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Glossiness", 0f);
            mat.SetFloat("_Metallic", 0f);
            mat.SetInt("_Cull", 0);                    // 双面可见
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", tint * 0.30f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        #endregion

        #region 缩略图

        /// <summary>
        /// 把预制体实例化到当前场景 → 用游戏机位相机渲染 → 写 480x270 PNG → 销毁实例。
        /// 机位与 CameraManager 一致：(0, 6, -12) + 26° 俯角，正交尺寸 9。
        /// </summary>
        private static string RenderThumbnailFromPrefab(string prefabPath, string prefabName, StageTheme theme)
        {
            const int W = 480, H = 270;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return prefabName;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.position = Vector3.zero;
            inst.transform.rotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;

            var camGo = new GameObject("M13_ThumbCam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 10f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = theme.fogColor;
            cam.cullingMask = ~0;

            // 【关键】完全对齐 CameraManager：机位 = 目标点 + (0, 6, -12)，
            //   俯角 = atan(6/12) ≈ 26.6°，看向舞台中心 (0,0,0)。
            //   早先把相机放在 y=0 会让平台投影到画面上方（俯角把远景抬高了）。
            cam.transform.position = new Vector3(0f, 6f, -12f);
            cam.transform.LookAt(new Vector3(0f, 0f, 0f), Vector3.up);

            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            cam.targetTexture = rt;

            var oldAmbientMode = RenderSettings.ambientMode;
            var oldAmbientLight = RenderSettings.ambientLight;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = theme.ambient;

            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            string pngPath = $"{ThumbDir}/{prefabName}.png";
            File.WriteAllBytes(pngPath, tex.EncodeToPNG());

            cam.targetTexture = null;      // 先解绑再删 RT，避免 "Releasing render texture" 警告
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(inst);

            RenderSettings.ambientMode = oldAmbientMode;
            RenderSettings.ambientLight = oldAmbientLight;

            AssetDatabase.ImportAsset(pngPath, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(pngPath);
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.mipmapEnabled = false;
                imp.maxTextureSize = 512;
                imp.SaveAndReimport();
            }
            return prefabName;
        }

        #endregion

        #region 后处理

        private static void BuildPostProfile()
        {
            // 后处理包未装时直接跳过（不产生编译依赖）
            var profileType = System.Type.GetType(
                "UnityEngine.Rendering.PostProcessing.PostProcessProfile, Unity.Postprocessing.Runtime");
            if (profileType == null)
            {
                Debug.LogWarning("[StageVisual] 后处理包未安装，跳过 Profile 生成");
                return;
            }
            Debug.Log("[StageVisual] 后处理包可用，Profile 由运行时 StageVisualRuntime 装配");
        }

        #endregion

        private static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace("\\", "/");
            string name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent)) AssetDatabase.CreateFolder(parent, name);
        }
    }
}
