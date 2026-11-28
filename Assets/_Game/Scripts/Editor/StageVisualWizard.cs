using System.Collections.Generic;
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

            InvalidateTextureCacheIfNeeded();   // 调色板改过后必须让旧贴图失效，否则改动看不到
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

        // ============================================================
        // 【M16】给「场景搭建器」窗口（StageBuilderWindow）用的公开入口
        // ------------------------------------------------------------
        // 为什么要拆出 BuildStages：原来的 Run() 只能"5 张一起全建"，
        // 而实际调参时 80% 的情况只改了一张图（例如只动地牢的雾色），
        // 全量重建要连带重刷 5 套贴图 + 5 张缩略图，几十秒起步。
        // 这里允许按预制体名挑着建，并把"强制重建贴图缓存"暴露成参数。
        // ============================================================

        /// <summary>全部舞台预制体名（顺序 = 窗口里的显示顺序）。</summary>
        public static readonly string[] AllStageNames =
        {
            "BattleArena",      // 天空竞技场
            "Stage_Forest",     // 迷雾森林
            "Stage_Dungeon",    // 幽暗地牢
            "Stage_Colosseum",  // 古罗马斗兽场
            "Stage_Tower",      // 通天高塔
        };

        /// <summary>预制体名 → 中文显示名（窗口用）。</summary>
        public static string DisplayNameOf(string prefabName) => prefabName switch
        {
            "BattleArena" => "天空竞技场",
            "Stage_Forest" => "迷雾森林",
            "Stage_Dungeon" => "幽暗地牢",
            "Stage_Colosseum" => "古罗马斗兽场",
            "Stage_Tower" => "通天高塔",
            _ => prefabName,
        };

        /// <summary>预制体名 → 主题（未知返回 null）。</summary>
        private static StageTheme ThemeOf(string prefabName) => prefabName switch
        {
            "BattleArena" => ArenaTheme(),
            "Stage_Forest" => ForestTheme(),
            "Stage_Dungeon" => DungeonTheme(),
            "Stage_Colosseum" => ColosseumTheme(),
            "Stage_Tower" => TowerTheme(),
            _ => null,
        };

        /// <summary>
        /// 按名字列表搭建舞台（材质 + 天穹 + 地面 + 外围 + 缩略图 + 后处理）。
        /// prefabNames 为 null 或空 → 建全部 5 张。
        /// forceRebuildTextures=true → 无视版本标记，删掉旧贴图强制重画（改了调色板后用）。
        /// 返回本次实际建成的舞台名列表（含失败项，失败项带 [失败] 前缀）。
        /// </summary>
        public static List<string> BuildStages(string[] prefabNames, bool forceRebuildTextures)
        {
            var results = new List<string>();

            EnsureDir(MatDir);
            EnsureDir(ThumbDir);
            EnsureDir(PostDir);

            InvalidateTextureCache(forceRebuildTextures);
            BuildMaterials();
            BuildPostProfile();

            var names = (prefabNames == null || prefabNames.Length == 0) ? AllStageNames : prefabNames;
            foreach (var n in names)
            {
                var theme = ThemeOf(n);
                if (theme == null)
                {
                    results.Add($"[失败] {n}（未知舞台名）");
                    Debug.LogWarning($"[StageBuilder] 未知舞台，已跳过：{n}");
                    continue;
                }
                try
                {
                    ApplyArenaTheme(n, theme);
                    results.Add(n);
                    Debug.Log($"[StageBuilder] 已搭建：{n}（{DisplayNameOf(n)}）");
                }
                catch (System.Exception e)
                {
                    results.Add($"[失败] {n}（{e.GetType().Name}: {e.Message}）");
                    Debug.LogError($"[StageBuilder] 搭建失败：{n}\n{e}");
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[StageBuilder] 完成：{results.Count} 项 → {string.Join(", ", results)}");
            return results;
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

            // ---- M13 四层背景参数（远景层 + 地面扩展）----
            public Color skyTop;          // 天穹贴图顶部色
            public Color skyBottom;       // 天穹贴图地平线色
            public Color haze;            // 大气色：远景剪影靠它做"越远越淡"
            public Color silhouette;      // 远景剪影主色（树线/城影/岩柱）
            public Color cloudColor;      // 云海颜色
            public Color groundColor;     // 地面扩展颜色
            public string groundPattern;  // 地面图案类别（EnsurePatternTexture）
            public float groundTopY;      // 地面扩展顶面高度（局部 Y）
            public float groundFrontZ;    // 地面向前延伸到哪（再往前就是远景层的地平线）
            // 【M16 视觉返工新增】地面块的水平半宽与"顶面以下"的深度。
            //   竞技场原来一律用 GroundHalfX=95 / GroundHalfY=26：一块 190x52 的石灰砖
            //   在 40 度俯视下必然铺满整屏，平台被淹没成几条细线（验收截图已确认）。
            //   改为按舞台可调：竞技场要"浮空岛"观感 → 地面块收窄、变浅，
            //   让出画面下半给云海；森林/地牢仍用默认大地面。
            public float groundHalfX;
            public float groundHalfY;
            // 【M16】是否生成实体地面块。
            //   天空竞技场是"浮空岛"设定：一块实体地面在 40 度俯视下永远是画面中央一块灰砖，
            //   而且平台会被埋在里面（实测两版截图都这样）。这类舞台应该**没有地面**，
            //   下半屏交给云海；森林/地牢才需要实体地面。
            public bool noGround;
            // 【M16】是否生成 360° 剪影环。
            //   【为什么竞技场要去掉】正交相机下"距离不会让东西变小"：
            //   环半径 150、高 220，它的剪影带（占高度 36%≈78 世界单位）远超可视高度 40，
            //   于是整个下半屏被一块死灰绿色铺满（实测截图就是这样，比原来还难看）。
            //   竞技场改用"天穹贴图里直接烘焙远景天际线 + 云带"的 2D 方案，更可控。
            public bool noRing;
            // 【M16】外围环境点缀：素材目录 + 备选预制体名（空数组 = 不生成）
            public string surroundFolder;
            public string[] surroundPrefabs;
            public bool cloudSea;         // 是否加云海（天空竞技场/高塔）
            public bool floatingIsland;   // 是否加远处浮空岛/城影
            public Color skyTint;         // 天空盒颜色
            // 【M16】太阳光晕强度（0 = 不画太阳）。
            //   森林/地牢是密林与洞窟，天空里不该有一轮明显的太阳；
            //   实测它们的天穹贴图上那团亮斑在画面上非常跳（两处青色光球）。
            public float sunGlow;
            public float skyExposure;     // 天空盒曝光
            public float skyAtmosphere;   // 天空盒大气厚度

            // ============================================================
            // 【M17·外围层重做】新增字段
            // ------------------------------------------------------------
            // 【背景·为什么必须重做】
            //   本游戏相机是**正交 + 固定俯角 24.6°**（cameraOffset=(0,6,-12)、
            //   LookAt(center+0.5y)），没有透视缩放。于是"把东西摆远一点"并不会
            //   让它变小，只会沿俯角斜线往画面上方跑：
            //       屏幕纵向 sy = 0.909*(y-6) + 0.4167*(z+12)
            //   M16 把外围装饰摆在世界半径 40~80、y=groundTopY，代入上式：
            //       z=40 → sy≈+16、z=80 → sy≈+33（屏幕半高在 zoom=20 时才 20）
            //   也就是说外围装饰**全都跑到屏幕上方之外**了——这正是主人反馈的
            //   "镜头拉远后只有中心部位有模型，其他地方太空"。
            //   同时地面块延伸到 z=340，它的顶面会一直铺到画面顶部，
            //   而近端 z=26 处"顶面↔竖直前面"的折线就是验收图里那条硬分界线。
            //   所以这里把地面**收短到地平线**，再在地平线上摆世界固定的山脊/树线，
            //   河线以上才交给天穹。参数全部可调。
            // ============================================================

            /// <summary>地面块近端 z（负 = 延伸到相机背后，消除"顶面/前面折线"）。</summary>
            public float groundNearZ = -56f;

            /// <summary>地面块远端 z。≤0 = 自动算（把地平线放在屏幕 sy≈+6.5 处）。</summary>
            public float groundFarZ;

            /// <summary>装饰件下沉量：把底边埋进地面，避免与地面顶面共面闪烁（z-fighting）。</summary>
            public float decorSink = 0.45f;

            /// <summary>远景装饰的行数（1 = 只有一排）。</summary>
            public int surroundRows = 3;

            /// <summary>浮空遗迹件数（断柱 / 拱门 / 残台，天空竞技场专用）。</summary>
            public int skyRuinCount = 12;

            /// <summary>底部云板数量（浮空舞台：撑住画面下缘，替代地面）。</summary>
            public int cloudDeckCount = 9;

            // ============================================================
            // 【M18-A2 新增】外围补满参数
            // ------------------------------------------------------------
            // 【背景】A1 修好"顶入/穿模"之后，森林/地牢外围仍然"中部一条带、两侧与上方空"：
            //   森林只有 3 排接地树线（sy ≈ -1.4 ~ +9），抬头看画面上沿是空的；
            //   地牢只有散件，读不出"内腔石壁 + 拱券廊道"的空间围合。
            //   所以这里按"接地面 / 悬空面 / 光"三层分别补量。
            // 【注意】所有新增件仍然遵守 A1 的分类纪律：
            //   接地的（树冠幕以下、地被）→ 世界静态 + decorSink 深埋；
            //   悬空的（树冠环带 M13_Canopy）→ 登记进锁屏跟随层。
            // ============================================================

            /// <summary>每排件数上限（A2 把森林 26→34、地牢 26→32）。</summary>
            public int surroundCountMax = 26;

            /// <summary>横向铺开半宽（A2 把 ±90 扩到 ±110，为"两侧不空"铺路）。</summary>
            public float surroundHalfX = 90f;

            /// <summary>树冠幕件数（森林：悬空锁屏的树顶簇，遮画面上方）。0 = 不建。</summary>
            public int canopyCount;

            /// <summary>地被件数（森林：画面下缘草丛/野花）。0 = 不建。</summary>
            public int groundCoverCount;

            /// <summary>内腔石壁件数（地牢：z=18~30 的大墙面，围合感）。0 = 不建。</summary>
            public int cavityCount;

            /// <summary>拱券环组数（地牢：z=10~16 的拱门+柱交替）。0 = 不建。</summary>
            public int arcadeGroupCount;

            /// <summary>火把点光数量（地牢）。0 = 不点火。</summary>
            public int torchCount;

            /// <summary>拱券素材池（相对 surroundFolder）。</summary>
            public string[] arcadePrefabs;

            /// <summary>内腔石壁素材池（相对 surroundFolder）。</summary>
            public string[] cavityPrefabs;

            /// <summary>树冠幕素材池（相对 surroundFolder）。</summary>
            public string[] canopyPrefabs;

            /// <summary>地被素材池（相对 surroundFolder）。</summary>
            public string[] groundCoverPrefabs;

            // ============================================================
            // 【M19·场景搭建逻辑重构（2026-11-27 主人拍板）】
            // ------------------------------------------------------------
            // 【旧逻辑的问题】远景靠"一圈圆柱剪影环 + 160×66 巨型实心地面块"硬围：
            //   1. 环是围绕镜头的圆柱，Scene View 里是一圈锯齿墙，且相机一动就相对场景滑动；
            //   2. 地面块是个大立方体，只有"顶面 + 竖直前面"，没有立体感；
            //   3. 远景无法"看起来远"（正交相机没有视差）。
            // 【新逻辑】分两层，职责清晰：
            //   ① 战场 = 真正由模型搭出来的 3D 场景（地面是**大平面**，不是厚方块），
            //      立体感全部由战场模型承担；角色只在一个平面内移动，所以大平面完全够用。
            //   ② 远景 = **一张**平面贴图（Quad），放在战场背后：
            //      · 不围绕镜头，不随相机转动；
            //      · 只随画面缩放（orthographicSize）等比缩放，保证拉远拉近时构图稳定；
            //      · 不做水平/垂直跟随（避免"远景乱晃"）。
            // ============================================================

            /// <summary>战场地面半宽（地面是一张大平面，不是厚方块）。</summary>
            public float battleGroundHalfX = 60f;

            /// <summary>战场地面近端 z（负 = 延伸到相机背后，保证俯视不露边）。</summary>
            public float battleGroundNearZ = -30f;

            /// <summary>战场地面远端 z（地平线位置）。</summary>
            public float battleGroundFarZ = 40f;

            /// <summary>战场地面相对 groundTopY 的厚度（只是薄板，防止侧面看穿）。</summary>
            public float battleGroundThickness = 0.6f;

            /// <summary>远景背板的 z（相对舞台原点，越远越好，但不能超出远裁剪面）。</summary>
            public float backdropZ = 120f;

            /// <summary>
            /// 背板在**屏幕纵坐标**上的中心位置（sy，0 = 视线中心，单位=世界单位）。
            /// 【为什么用屏幕坐标而不是世界 Y】正交 + 固定俯角下，屏幕位置 = 0.909*(y-2.5)+0.4167*z，
            ///   同一个世界 y 在不同 z 处对应完全不同的屏幕高度。直接写世界 Y 极易算错
            ///   （第一版就把它写成 140 高的世界尺寸，投到屏幕上盖住了整片天空）。
            ///   这里用屏幕带反解世界坐标：y = 2.5 + (sy - 0.4167*z) / 0.909。
            /// </summary>
            public float backdropSyCenter = 8f;

            /// <summary>背板在屏幕上的高度（世界单位 = 屏幕单位，因为它正对相机）。</summary>
            public float backdropSyHeight = 34f;

            /// <summary>背板在屏幕上的宽度基准（ortho=20 时覆盖 ±半宽）。</summary>
            public float backdropW = 84f;

            /// <summary>背板缩放基准正交尺寸（= 相机 maxZoom 时按 1:1 显示）。</summary>
            public float backdropRefOrtho = 20f;

            /// <summary>
            /// 【M19 切换开关】true = 新结构（大平面战场 + 单张平面背板）；
            ///   false = 回退 M19 之前的旧结构（巨型地面块 + 圆柱剪影环 + 雾带）。
            /// 保留开关是为了"先做三个场景让主人审，不合适能一键回退"。
            /// </summary>
            public bool usePlaneBackdrop = true;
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
            skyTop = new Color(0.13f, 0.30f, 0.68f, 1f),
            // 【M16 调色】地平线不能再接近纯白：实测天空/云海/地面三块糊成一片青白，
            //   平台和浮空岛完全失去对比。压深 + 加暖，让"上方天空 / 中间云海 / 下方雾底"三层能分开。
            skyBottom = new Color(0.42f, 0.60f, 0.86f, 1f),
            haze = new Color(0.62f, 0.74f, 0.90f, 1f),
            // 【2026-11-28 方案C·透视改色】旧值 (0.30,0.44,0.74) 是**正交**时代定的：
            //   那时这些剪影只出现在画面最下沿一小条，稍微亮一点也没人在意。
            //   透视下它们（浮空岛 / 天空遗迹）成了占满上半屏的主景，跟 skyBottom(0.42,0.60,0.86)
            //   几乎同色 → 实测整屏都是均匀的蓝，读不出任何层次，像一排"蓝色墓碑"。
            //   远景剪影必须比天空**明显更深**才有层次，这里压到接近深靛蓝。
            silhouette = new Color(0.15f, 0.23f, 0.45f, 1f),
            // 云板同样压低：cloudColor 是贴图的本体色，0.86/0.91/0.99 在透视下就是白色斑块。
            cloudColor = new Color(0.72f, 0.79f, 0.90f, 1f),
            groundColor = new Color(0.62f, 0.66f, 0.76f, 1f),
            groundPattern = "Stone",
            groundTopY = -2.4f,
            groundFrontZ = 26f,
            // 【M16】竞技场是"空中竞技场"：地面只做一块窄台基，让下方露云海，
            //   否则 190 宽的石灰砖会铺满整个下半屏（实测截图就是这样）。
            groundHalfX = 34f,
            groundHalfY = 7f,
            noGround = true,          // 浮空竞技场不要实体地面，下半屏交给云海
            noRing = true,            // 正交下 150 半径的环会把下半屏铺成死灰色；改用贴图天际线
            cloudSea = true,
            floatingIsland = true,
            skyTint = new Color(0.38f, 0.55f, 1.00f, 1f),
            sunGlow = 1.00f,
            skyExposure = 1.25f,
            skyAtmosphere = 0.85f,

            // 【M17·天空图丰富化】浮空舞台没有地面，靠这两类静态结构撑画面：
            //   遗迹断柱/高塔给中景纵深（sy -4~+11），云板铺住下缘（sy -13~-4）。
            //   旧版这里全是 0 → 画面只剩 4 块平台 + 8 个纯色岛，主观就是"太简陋"。
            // 【M18-A2】云板 14 → 18（A2 验收要求 ≥18，且高度带扩到 -16..-2）。
            skyRuinCount = 16,
            cloudDeckCount = 18,

            // 【M19】天空图：没有地面（noGround=true），但同样用"单张平面背板"做远景。
            //   天空图的战场立体感来自浮空岛 + 云板（已经是模型），背板只负责最远的天空。
            battleGroundHalfX = 70f,
            battleGroundNearZ = -34f,
            battleGroundFarZ = 44f,
            battleGroundThickness = 0.6f,
            backdropZ = 140f,
            // 天空图：整片都是天空 → 背板做大，覆盖画面上方全部
            backdropSyCenter = 14f,
            backdropSyHeight = 48f,
            backdropW = 96f,
        };

        private static StageTheme ColosseumTheme() => new()
        {
            prefabName = "Stage_Colosseum",
            mainMat = LoadMat("Stage_Colosseum_Main_Mat"),
            sideMat = LoadMat("Stage_Colosseum_Side_Mat"),
            topMat = LoadMat("Stage_Colosseum_Top_Mat"),
            ambient = new Color(0.50f, 0.45f, 0.37f, 1f),
            fogColor = new Color(0.76f, 0.60f, 0.44f, 1f),
            fogDensity = 0.009f,
            keyColor = new Color(1f, 0.90f, 0.76f),
            keyIntensity = 1.05f,
            rimColor = new Color(1f, 0.62f, 0.40f),
            rimIntensity = 0.45f,
            skydomePrefab = null,
            cloudPrefab = null,
            backdropTint = new Color(0.70f, 0.56f, 0.42f, 1f),
            backdropScale = 90f,
            skyTop = new Color(0.18f, 0.28f, 0.55f, 1f),
            skyBottom = new Color(0.92f, 0.78f, 0.58f, 1f),
            haze = new Color(0.88f, 0.78f, 0.64f, 1f),
            silhouette = new Color(0.50f, 0.41f, 0.33f, 1f),
            cloudColor = new Color(1.00f, 0.94f, 0.84f, 1f),
            // 【2026-11-28 方案C·降饱和】实测原值 (0.74,0.62,0.44) 叠上暖光 keyColor(1,0.80,0.52)
            //   ×1.30 后整片沙地变成高饱和橙（几乎像橙色塑料），与天空的蓝紫也对不上。
            //   降 keyIntensity 到 1.05、keyColor 提亮收暖、groundColor 去饱和，沙地才回到"土黄"。
            groundColor = new Color(0.68f, 0.62f, 0.52f, 1f),
            groundPattern = "Stone",
            groundTopY = -2.4f,
            groundFrontZ = 26f,
            cloudSea = false,
            floatingIsland = false,
            skyTint = new Color(0.62f, 0.52f, 0.42f, 1f),
            skyExposure = 1.15f,
            skyAtmosphere = 1.05f,

            // 【2026-11-28 方案C·补布景】斗兽场原来**没有任何散件池**（surroundFolder/surroundPrefabs
            //   都是空的）→ BuildBattleProps 第一行就 return，透视改造后下半屏是一整片空沙地，
            //   完全读不出"立体感战场"。这里复用 PolygonDungeon 的石构件当作古罗马石造建筑：
            //   断柱 = 看台立柱、拱门 = 通道口、雕像 = 场边神像，与暖沙色调天然相容。
            surroundFolder = "Assets/Synty/PolygonDungeon/Prefabs",
            surroundPrefabs = new[]
            {
                // 立柱（斗兽场最有辨识度的元素，纵向节奏的骨架）
                "Environments/Pillars/SM_Env_Pillar_Round_01",
                "Environments/Pillars/SM_Env_Pillar_Round_02",
                "Environments/Pillars/SM_Env_Pillar_Round_Simple_01",
                "Environments/Pillars/SM_Env_Pillar_Square_01",
                "Environments/Pillars/SM_Env_Pillar_Square_03",
                "Environments/Pillars/SM_Env_Pillar_Square_Base_01",
                "Environments/Pillars/SM_Env_Pillar_Broken_01",
                "Environments/Pillars/SM_Env_Pillar_Broken_02",
                "Environments/Pillars/SM_Env_Pillar_Broken_Pile_01",
                // 拱门与墙（做"看台下的通道"）
                "Environments/Walls/SM_Env_Wall_Archway_01",
                "Environments/Walls/SM_Env_Wall_Archway_02",
                "Environments/Walls/SM_Env_Wall_01",
                "Environments/Walls/SM_Env_Wall_03",
                "Environments/Walls/SM_Env_Wall_Broken_Edge_01",
                // 石雕与陈设（场边的仪式感）
                "Environments/Misc/SM_Env_Statue_01",
                "Environments/Misc/SM_Env_Statue_03",
                "Environments/Misc/SM_Env_Obelisk_01",
                "Environments/Misc/SM_Env_Stone_Lantern_01",
                // 碎石（近景散件，压住地面不空）
                "Environments/Rocks/SM_Env_Rock_Brick_Simple_01",
                "Environments/Rocks/SM_Env_Brick_Rubble_01",
                "Environments/Rocks/SM_Env_Brick_Rubble_04",
            },
            surroundRows = 4,
            surroundCountMax = 44,
            surroundHalfX = 100f,
            decorSink = 0.9f,        // 沙地上浅埋即可（深埋会露沙坑黑边）
            groundCoverCount = 40,   // 近景碎石/草丛，填脚下的空地
            groundCoverPrefabs = new[]
            {
                "Environments/Rocks/SM_Env_Rock_Brick_Simple_01",
                "Environments/Rocks/SM_Env_Rock_Brick_Simple_03",
                "Environments/Rocks/SM_Env_Brick_Rubble_01",
                "Environments/Rocks/SM_Env_Brick_Rubble_04",
                "Environments/Misc/SM_Env_Moss_Patch_01",
            },
            // 斗兽场是室外沙场：地面放宽放远，让 3D 地面一路接到地平线
            battleGroundHalfX = 55f,
            battleGroundNearZ = -20f,
            battleGroundFarZ = 60f,
        };

        private static StageTheme TowerTheme() => new()
        {
            prefabName = "Stage_Tower",
            mainMat = LoadMat("Stage_Tower_Main_Mat"),
            sideMat = LoadMat("Stage_Tower_Side_Mat"),
            topMat = LoadMat("Stage_Tower_Top_Mat"),
            ambient = new Color(0.34f, 0.30f, 0.50f, 1f),
            fogColor = new Color(0.40f, 0.35f, 0.62f, 1f),
            fogDensity = 0.008f,
            keyColor = new Color(0.88f, 0.86f, 1f),
            keyIntensity = 1.10f,
            rimColor = new Color(0.74f, 0.52f, 1f),
            rimIntensity = 0.75f,
            skydomePrefab = "SM_Env_Skydome_01",
            cloudPrefab = "SM_Env_Cloud_Ring_02",
            backdropTint = new Color(0.34f, 0.28f, 0.56f, 1f),
            backdropScale = 90f,
            // 【2026-11-28 方案C·调色】原来整屏 RGB 落在 (41..77, 32..67, 79..118)：一片发糊的深紫，
            //   云海和天空完全没有明度差、读不出层次。三项一起改：
            //   ① skyTop 抬高（0.06,0.04,0.16 近黑 → 0.11,0.09,0.26）
            //   ② cloudColor 提到接近白的淡紫，云顶才能"亮"起来
            //   ③ fogDensity 0.012→0.008：z=110 处原衰减到 18%，云板被雾糊平了
            skyTop = new Color(0.11f, 0.09f, 0.26f, 1f),
            skyBottom = new Color(0.33f, 0.28f, 0.56f, 1f),
            // 【2026-11-28 方案C·第十二版】haze 必须比 skyBottom **暗**。
            //   原来 haze=(0.46,0.42,0.70) 比 skyBottom=(0.38,0.33,0.62) 还亮 →
            //   云海底色（= Lerp(haze, skyBottom, 0.6)）比天空还亮，
            //   于是地平线上下的明度几乎一样，整屏读成一片均匀的紫（Tower 实测）。
            //   压到 0.30,0.26,0.50 之后：天顶暗紫 → 地平线亮紫 → 云海更暗，
            //   才有"天在上、云在下"的明度阶梯。
            haze = new Color(0.30f, 0.26f, 0.50f, 1f),
            silhouette = new Color(0.20f, 0.17f, 0.36f, 1f),
            cloudColor = new Color(0.88f, 0.84f, 1f, 1f),
            groundColor = new Color(0.34f, 0.30f, 0.50f, 1f),
            groundPattern = "Stone",
            groundTopY = -3.4f,
            groundFrontZ = 26f,
            cloudSea = true,
            floatingIsland = true,
            skyTint = new Color(0.30f, 0.24f, 0.58f, 1f),
            skyExposure = 1.10f,
            skyAtmosphere = 0.95f,

            // 【2026-11-28 方案C·关键修正】通天高塔原来是**唯一没开 noGround 的天空主题**：
            //   它声明了 cloudSea=true / floatingIsland=true，但 BuildSkyIslands / BuildSkyRuins /
            //   BuildCloudDeck 三个构建器全部被 `if (theme.noGround)` 挡掉，一个都没跑；
            //   于是画面只剩一张平坦的紫色地面 + 三块平台（实测就是"一片空紫色地板"）。
            //   高塔本来就是"云端孤塔"，语义上必须是天空图 —— 打开 noGround，
            //   地面交给云海 + 背板，远景交给浮空岛 + 天空遗迹。
            noGround = true,
            noRing = true,
            skyRuinCount = 26,     // 塔的远景靠"更多更高的遗迹剪影"撑起来
            cloudDeckCount = 26,   // 云海铺满下半屏（高塔脚下是云）
            // 塔不必再铺 3D 地面（noGround 已经让 BuildBattleGround 提前返回），
            //   battleGroundFarZ 仍保留给背板 sizing 用，保证背板足够大。
            battleGroundHalfX = 60f,
            battleGroundNearZ = -30f,
            battleGroundFarZ = 50f,
            backdropZ = 130f,
            backdropSyCenter = 12f,
            backdropSyHeight = 42f,
            backdropW = 90f,
            // 塔的散件池**故意留空**：BuildBattleProps 只判 surround 池、不看 noGround，
            //   如果给塔配了池子，会在云端高塔里凭空长出一圈贴地石块。
            //   高塔的立体感交给 云海 + 浮空岛 + 天空遗迹 三层，不需要地面散件。
            surroundFolder = null,
            surroundPrefabs = null,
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
            skyTop = new Color(0.32f, 0.48f, 0.60f, 1f),
            skyBottom = new Color(0.78f, 0.86f, 0.72f, 1f),
            haze = new Color(0.64f, 0.76f, 0.62f, 1f),
            silhouette = new Color(0.14f, 0.26f, 0.17f, 1f),
            cloudColor = new Color(0.90f, 0.94f, 0.88f, 1f),
            groundColor = new Color(0.32f, 0.44f, 0.24f, 1f),
            groundPattern = "Grass",
            groundTopY = -3.0f,
            groundFrontZ = 26f,
            // 【M16】森林地面收窄：不需要 190 宽（那是为"任何机位都不露底"留的极端余量），
            //   80 半宽已经覆盖 bounds(±20) + 可视半宽(±35.6) 还有富余；
            //   深度也从 26 降到 12，让近处地面不把镜头下方全糊成一片纯绿。
            groundHalfX = 80f,
            groundHalfY = 18f,
            surroundFolder = "Assets/Synty/PolygonNatureBiomes/PNB_Meadow_Forest/Prefabs",
            // 【M17·森林丰富化】素材池从 14 件扩到 30 件：原来只有 8 种树 + 2 崖 + 2 灌木，
            //   摆三排时同款反复出现，一眼就能看出是"同一棵树复制粘贴"。
            //   现在补进各高度的草/蕨、石堆、蘑菇、野花、倒木，让近景有地被、远景有层次。
            surroundPrefabs = new[]
            {
                // 树（高中低配比：Birch 细高 / Fruit 圆冠 / Meadow 矮壮）
                "SM_Env_Tree_Birch_01", "SM_Env_Tree_Birch_02", "SM_Env_Tree_Birch_03",
                "SM_Env_Tree_Fruit_01", "SM_Env_Tree_Fruit_02", "SM_Env_Tree_Fruit_03",
                "SM_Env_Tree_Meadow_01", "SM_Env_Tree_Meadow_02",
                // 岩与崖（大件，只在最远排）
                "SM_Env_Rock_Cliff_01", "SM_Env_Rock_Cliff_02", "SM_Env_Rock_Cliff_03",
                "SM_Env_Ground_Cliff_Large_01", "SM_Env_Ground_Cliff_Large_02",
                "SM_Env_Rock_01", "SM_Env_Rock_03", "SM_Env_Rock_05",
                "SM_Env_Rock_Pile_01", "SM_Env_Rock_Pile_04", "SM_Env_Rock_Pile_07",
                "SM_Env_Rock_Small_Pile_01",
                // 灌木与地被
                "SM_Env_Bush_01", "SM_Env_Bush_02", "SM_Env_Bush_03",
                "SM_Env_Grass_Tall_Clump_01", "SM_Env_Grass_Tall_Clump_03",
                "SM_Env_Grass_Med_Clump_01", "SM_Env_Grass_Med_Clump_02",
                "SM_Env_Grass_Short_Clump_02",
                // 点缀
                "SM_Env_Wildflowers_Patch_01", "SM_Env_Wildflowers_Patch_02",
                "Props/SM_Prop_Mushroom_Group_02", "Props/SM_Prop_Mushroom_Group_04",
                "SM_Prop_Leaves_Pile_01",
            },
            sunGlow = 0.15f,
            cloudSea = false,
            floatingIsland = false,
            skyTint = new Color(0.40f, 0.50f, 0.36f, 1f),
            skyExposure = 1.05f,
            skyAtmosphere = 1.20f,
            // 【M17】森林要"密林"感：3 排（近中远）+ 每件下沉埋住底边防闪烁。
            // 【M18-A1】接地件改为世界静态后，底边不再靠"跟随同步"兜底，
            //   改为把件深埋进地面：0.45 → 1.2（正交 26° 俯角下的屏幕余量足够）。
            // 【M18-A2】3 → 4 排、每排上限 26 → 34、横向 ±90 → ±110：
            //   目标是"任意 zoom 下四边都有树"，抬头有树冠、低头有地被。
            surroundRows = 4,
            surroundCountMax = 34,
            surroundHalfX = 110f,
            decorSink = 1.2f,

            // 【M19】森林：大平面战场 + 单张贴图背板
            //   地面铺到地面顶面（-3.0），从相机背后（z=-30）一直延伸到 z=40，
            //   远景背板放在 z=120，只随缩放变化。
            // 【2026-11-27 第三次收紧】地面是"战场承托面"，不是"整片草地"：
            //   半宽 46→32、远端 34→20，让画面上下都露出远景背板。
            battleGroundHalfX = 32f,
            battleGroundNearZ = -6f,
            battleGroundFarZ = 20f,
            battleGroundThickness = 0.6f,
            backdropZ = 120f,
            backdropSyCenter = 10f,     // 屏幕中心线上方 10 单位
            backdropSyHeight = 40f,
            backdropW = 84f,

            // 【M18-A2】树冠幕：悬空件，登记进锁屏跟随层（M13_Canopy）。
            //   只取树顶簇，sy ≈ +4 ~ +13（画面中上部），缩放大 → 只读剪影。
            canopyCount = 15,
            canopyPrefabs = new[]
            {
                "SM_Env_Tree_Birch_01", "SM_Env_Tree_Birch_02", "SM_Env_Tree_Birch_03",
                "SM_Env_Tree_Fruit_01", "SM_Env_Tree_Fruit_02", "SM_Env_Tree_Fruit_03",
                "SM_Env_Tree_Meadow_01", "SM_Env_Tree_Meadow_02",
            },

            // 【M18-A2】地被：接地的低矮件，填满画面下缘（sy ≈ -9 ~ -1）。
            groundCoverCount = 28,
            groundCoverPrefabs = new[]
            {
                "SM_Env_Grass_Tall_Clump_01", "SM_Env_Grass_Tall_Clump_02", "SM_Env_Grass_Tall_Clump_03",
                "SM_Env_Grass_Med_Clump_01", "SM_Env_Grass_Med_Clump_02",
                "SM_Env_Grass_Short_Clump_01", "SM_Env_Grass_Short_Clump_02",
                "SM_Env_Grass_Large_01", "SM_Env_Grass_Large_02",
                "SM_Env_Bush_01", "SM_Env_Bush_02", "SM_Env_Bush_03",
                "SM_Env_Wildflowers_Patch_01", "SM_Env_Wildflowers_Patch_02",
                "SM_Prop_Mushroom_Group_02", "SM_Prop_Leaves_Pile_01",
            },
        };

        private static StageTheme DungeonTheme() => new()
        {
            prefabName = "Stage_Dungeon",
            mainMat = LoadMat("Stage_Dungeon_Main_Mat"),
            sideMat = LoadMat("Stage_Dungeon_Side_Mat"),
            topMat = LoadMat("Stage_Dungeon_Top_Mat"),
            // 【2026-11-28 方案C·透视提亮】透视相机的上半屏是**天/远景**，不再像正交那样
            //   几乎全是地面。旧值 skyTop=(0.02,0.03,0.04) 近黑，透视下直接让上半屏变成
            //   一整片死黑（实测 Dungeon 验证图上半屏全黑、平台对比度极低）。
            //   现在把天空抬到"洞窟深处透进来的冷色微光"，地面与构件也各提一档，
            //   保留阴森氛围但保证可读性。
            ambient = new Color(0.30f, 0.35f, 0.33f, 1f),
            fogColor = new Color(0.22f, 0.29f, 0.27f, 1f),
            fogDensity = 0.016f,
            keyColor = new Color(0.78f, 0.92f, 0.82f),
            keyIntensity = 1.15f,
            rimColor = new Color(0.40f, 0.95f, 0.66f),
            rimIntensity = 0.90f,
            skydomePrefab = null,
            cloudPrefab = null,
            backdropTint = new Color(0.18f, 0.24f, 0.22f, 1f),
            backdropScale = 90f,
            skyTop = new Color(0.13f, 0.17f, 0.19f, 1f),
            skyBottom = new Color(0.24f, 0.31f, 0.29f, 1f),
            haze = new Color(0.26f, 0.33f, 0.30f, 1f),
            silhouette = new Color(0.11f, 0.16f, 0.16f, 1f),
            cloudColor = new Color(0.38f, 0.45f, 0.44f, 1f),
            groundColor = new Color(0.30f, 0.31f, 0.33f, 1f),
            groundPattern = "Stone",
            groundTopY = -4.0f,
            groundFrontZ = 26f,
            // 【M16】地牢是洞窟，天空里不该有太阳（否则天穹贴图会留两团青色亮斑）
            surroundFolder = "Assets/Synty/PolygonDungeon/Prefabs",
            // 【M17·地牢丰富化】素材池从 12 件扩到 31 件。旧池子里 6 件是"天花板/拱顶"，
            //   这类件放在地面高度会变成贴地的石板（验收图里那些漂浮白碎片就有它们），
            //   现在天花板另外由 cave ceiling 一条处理，这里换成真正能站在地面上的柱/墙/石/骨。
            surroundPrefabs = new[]
            {
                // 柱（断柱 / 整柱 / 柱基，地牢纵向节奏的骨架）
                "Environments/Pillars/SM_Env_Pillar_Round_01",
                "Environments/Pillars/SM_Env_Pillar_Round_02",
                "Environments/Pillars/SM_Env_Pillar_Round_Simple_01",
                "Environments/Pillars/SM_Env_Pillar_Square_01",
                "Environments/Pillars/SM_Env_Pillar_Square_03",
                "Environments/Pillars/SM_Env_Pillar_Square_Base_01",
                "Environments/Pillars/SM_Env_Pillar_Broken_01",
                "Environments/Pillars/SM_Env_Pillar_Broken_02",
                "Environments/Pillars/SM_Env_Pillar_Broken_Pile_01",
                // 墙与门（拱门做"远处廊道"的视觉出口，门框做近景框架）
                "Environments/Walls/SM_Env_Wall_Archway_01",
                "Environments/Walls/SM_Env_Wall_Archway_02",
                "Environments/Walls/SM_Env_Wall_01",
                "Environments/Walls/SM_Env_Wall_03",
                "Environments/Walls/SM_Env_Wall_Broken_Edge_01",
                "Environments/Walls/SM_Env_Wall_Alcove_Round_01",
                "Environments/Walls/SM_Env_Door_Frame_01",
                "Environments/Walls/SM_Env_Door_Large_Stone_01",
                // 岩石与碎块（近景散件）
                "Environments/Rocks/SM_Env_Rock_Brick_Simple_01",
                "Environments/Rocks/SM_Env_Rock_Brick_Simple_03",
                "Environments/Rocks/SM_Env_Brick_Rubble_01",
                "Environments/Rocks/SM_Env_Brick_Rubble_04",
                // 家具与陈设（雕像/祭坛/墓碑/铁栅/宝箱）
                "Environments/Misc/SM_Env_Statue_01",
                "Environments/Misc/SM_Env_Statue_03",
                "Environments/Misc/SM_Env_Railing_Pillar_01",
                "Environments/Misc/SM_Env_Entrance_Crypt_01",
                "Environments/Misc/SM_Env_Entrance_Crypt_03",
                "Environments/Misc/SM_Env_Stone_Lantern_01",
                "Environments/Misc/SM_Env_Obelisk_01",
                "Environments/Misc/SM_Env_Moss_Patch_01",
                "Environments/Misc/SM_Env_Tree_Twisted_01",
            },
            surroundRows = 4,
            // 【M18-A2 校准】32 → 36：验收要求地牢 M13_Surroundings ≥ 95 件。
            //   四排按 Lerp(14, max, t) 取整得 14/21/29/36 = 100，再扣掉走廊跳过与随机抖动，
            //   实测稳定落在 96~101 之间（32 时只有 92 件，差 3 件没达标）。
            surroundCountMax = 36,
            surroundHalfX = 110f,
            decorSink = 1.5f,   // 【M18-A1】地牢同为接地件，深埋 1.5 消共面/露缝

            // 【M19】地牢：大平面战场 + 单张贴图背板
            //   地牢是"洞窟内腔"，地面收窄一点、背板压近一点，读起来更封闭。
            battleGroundHalfX = 30f,
            battleGroundNearZ = -6f,
            battleGroundFarZ = 18f,
            battleGroundThickness = 0.6f,
            backdropZ = 105f,
            backdropSyCenter = 8f,
            backdropSyHeight = 34f,
            backdropW = 78f,

            // 【M18-A2】内腔石壁：沿 z=18~30 环排在远排，墙面必须够大才有"洞窟内腔"的围合感。
            //   缩放 2.2~3.4、底边再下沉 1.5（与 decorSink 叠加，保证柱脚/墙根埋进地面）。
            cavityCount = 18,
            cavityPrefabs = new[]
            {
                "Environments/Walls/SM_Env_Wall_01",
                "Environments/Walls/SM_Env_Wall_02",
                "Environments/Walls/SM_Env_Wall_03",
                "Environments/Walls/SM_Env_Wall_04",
                "Environments/Walls/SM_Env_Wall_05",
                "Environments/Walls/SM_Env_Wall_06",
                "Environments/Walls/SM_Env_Wall_07",
                "Environments/Walls/SM_Env_Wall_Archway_01",
                "Environments/Walls/SM_Env_Wall_Alcove_Round_01",
                "Environments/Walls/SM_Env_Wall_Window_Bars_01",
            },

            // 【M18-A2】拱券环：拱门 + 圆/方柱交替，z=10~16，读成"廊道"。
            arcadeGroupCount = 10,
            arcadePrefabs = new[]
            {
                "Environments/Walls/SM_Env_Wall_Archway_01",
                "Environments/Walls/SM_Env_Wall_Archway_02",
                "Environments/Pillars/SM_Env_Pillar_Round_01",
                "Environments/Pillars/SM_Env_Pillar_Round_02",
                "Environments/Pillars/SM_Env_Pillar_Round_03",
                "Environments/Pillars/SM_Env_Pillar_Square_01",
            },

            // 【M18-A2】火把点光：沿拱券每 2 组挂 1 盏暖橙点光 + 少量火焰粒子。
            //   全部 shadows=None（点光投影在正交大场景里既贵又脏）。
            torchCount = 6,
            sunGlow = 0f,            cloudSea = false,
            floatingIsland = false,
            skyTint = new Color(0.10f, 0.12f, 0.14f, 1f),
            skyExposure = 0.85f,
            skyAtmosphere = 0.35f,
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
            // 【M16 修正】rimColor 原本直接当镶边颜色用，但它是给"轮廓补光"配的高饱和色
            //   （地牢是 (0.35,0.95,0.62) 荧光绿），Unlit 原样输出 → 平台顶上一条刺眼的荧光条。
            //   【再修正】上一版只做了"与白混合 55% + 压暗 72%"，得到 (0.509,0.704,0.597)，
            //   仍然是明显的薄荷绿（地牢 Play 截图里平台顶面那条绿边）。
            //   现在改成：几乎完全去色（与白混合 82%）+ 压暗到 62% + 向主题卡片色偏移，
            //   只保留一丝"金属反光"的痕迹，不再有颜色。
            Color rim = Color.Lerp(color, Color.white, 0.82f) * 0.62f;
            // 再向暖中性色靠一点，避免"灰里透绿"
            var neutral = new Color(0.72f, 0.71f, 0.69f, 1f);
            rim = Color.Lerp(rim, neutral, 0.45f);
            rim.a = 1f;
            mat.SetColor("_Color", rim);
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
            // 【M16 修正】startSize 0.12 + Additive 在深色天空里会变成一颗颗"发光球"
            //   （验收渲染里那些亮斑就是它）。正交 size 拉到 20 时更是显眼的怪点。
            //   改成 0.035、亮度压到 0.22 → 变成几乎不打扰的细尘，只在近景可辨。
            main.startSize = 0.035f;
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
            // 【修复·M16】"Particle Velocity curves must all be in the same mode"（每帧刷屏，实测 2 万+ 次）
            //   根因：只给 x/y 设了 TwoConstants 曲线，而 z 仍是默认的 Constant 模式，
            //   三个轴的曲线模式不一致 → Unity 每帧报错（性能白烧，Console 被刷满）。
            //   修法：三个轴**显式统一**成同一种模式。这里统一用"零常量 + 单值"最简单：
            //     · x 用正负两个常量（左右微飘）
            //     · y 用正两个常量（缓慢上浮）
            //     · z 显式赋一个常量 0，避免沿用默认模式
            //   注意：MinMaxCurve 的构造只要参数是 (min, max) 就是 TwoConstants，
            //   单参数才是 Constant —— 三个轴必须同构，所以 z 也必须用 (0,0) 两参形式。
            vel.x = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
            vel.y = new ParticleSystem.MinMaxCurve(0.10f, 0.35f);
            vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);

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
            mat.SetColor("_TintColor", new Color(color.r, color.g, color.b, 0.22f));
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

                // ---- 3. 四层背景（天穹 / 远景剪影环 / 地面扩展 / 氛围）----
                BuildBackdrop(root.transform, theme, prefabName);

                // ---- 3b. 平台边缘高光（解决"悬浮灰板"的观感）----
                AddPlatformRim(root.transform, theme, prefabName);

                // ---- 3c. 环境氛围粒子（浮尘 / 火星 / 落叶，按主题选）----
                AddAmbientParticles(root.transform, theme, prefabName);

                // ---- 3d. 外围环境点缀 ----
                // 【M19】新结构下由 BuildBattleProps（战场立体感，贴地进纵深）替代，
                //   不再在天边铺几百件同款散件（那是"背景贴片"，不是立体感）。
                if (!theme.usePlaneBackdrop)
                    BuildSurroundings(root.transform, theme, prefabName);

                // ---- 3d2. 外围补满（M18-A2）----
                // 【M19】新结构：树冠幕/地被/内腔石壁/拱券/火把 保留（它们本身就是"模型立体感"），
                //   但只保留**贴地进纵深**那些；天边散件与树冠幕由 BuildBattleProps 承担。
                if (!theme.usePlaneBackdrop)
                {
                    BuildCanopy(root.transform, theme, prefabName);
                    BuildGroundCover(root.transform, theme, prefabName);
                }
                BuildCavity(root.transform, theme, prefabName);
                BuildArcade(root.transform, theme, prefabName);
                BuildTorches(root.transform, theme, prefabName);

                // ---- 3d3. 悬空碎块回填接地 ----
                NormalizeFloatingDecor(root.transform, theme, prefabName);

                // ---- 3e. 浮空舞台的远景岛群（竞技场专用；静态摆放，不跟随）----
                // 【M19】保留：浮空岛是天空图的**模型立体感**来源，不是"背景贴片"。
                if (theme.noGround && theme.floatingIsland) BuildSkyIslands(root.transform, theme, prefabName);

                // ---- 3e2. 天空图的中景结构 ----
                //   遗迹断柱/残台 + 画面下缘云板，同样是模型立体感（M19 保留）。
                if (theme.noGround)
                {
                    BuildSkyRuins(root.transform, theme, prefabName);
                    BuildCloudDeck(root.transform, theme, prefabName);
                }

                // ---- 3f.【M16·修复】把"静态远景装饰"登记进跟随层 ----
                //   【玩家反馈】跳跃时画面顶部冒出灰蓝色大块；三张图都有。
                //   【根因】正交相机下"屏幕位置 = 世界位置 − 相机位置"。
                //     相机随角色升高，所有**静态**物件在屏幕上一体下移；
                //     原本待在画面下缘的远景装饰（浮空岛 / 远树 / 岩柱）于是从**顶部**顶进来，
                //     看起来像悬在头顶的不明物体，完全不像"远景"。
                //   【修法】登记为跟随层（followX=1, followY=1），跟相机保持相对位置，
                //     永远留在画面下缘 —— 这才符合"远处地平线"的视觉预期。
                //   【关键·顺序】必须在 BuildSurroundings / BuildSkyIslands **之后**再扫：
                //     它们是在 3d/3e 才创建的，早扫会一个都扫不到（此前就踩过一次）。
                //   【注意】只跟随**装饰**，绝不跟随 M13_GroundSlab：
                //     地面一旦跟随就会跟着相机上下跑，玩家失去"我在往上跳"的参照，手感直接崩。
                AttachDecorToBackdrop(root.transform, prefabName);

                // ---- 4. 天穹 / 云海已在 BuildBackdrop 里生成（自写 Mesh + 程序化贴图，
                //         不再用 PNB_Core 的 SM_Env_Skydome / Cloud_Ring：那套是给
                //         透视相机调的，正交大尺寸下会露边）----

                // ---- 5. 光照（主光 + 轮廓补光），每张图独立 ----
                BuildLighting(root.transform, theme, prefabName);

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

        private static void BuildLighting(Transform root, StageTheme theme, string prefabName)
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
            // 真天穹：运行时把 RenderSettings.skybox 换成程序化天空盒（天穹 Quad 只是双保险）
            atmo.skyboxMaterial = MakeSkyboxMat(prefabName, theme);
            atmo.applySkybox = atmo.skyboxMaterial != null;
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

        #region M13 四层背景（天穹 / 远景剪影环 / 地面扩展 / 氛围）

        // ------------------------------------------------------------------
        // 【设计要点·为什么远景层不能“锁屏幕”】
        //   正交相机没有透视：世界固定物的屏幕视差 **与距离无关**（任何距离都等于相机
        //   位移的反向），所以把远景“锁在屏幕上”(followY=1) 会让远景相对地面滑动——
        //   地面边缘与远景地平线错位，看着像贴在镜头上。
        //   本向导的做法：地面 / 剪影环 / 云海 / 浮空岛全部 **世界固定**(followY=0)，
        //   只有天穹锁屏幕(followX=followY=1，等价天空盒——天空盒只转不移)。
        //   覆盖面靠 **尺寸** 保证，下面每个常量后面都写了推导。
        //   水平跟随(followX=1)无害：地面边缘是一条无特征水平线，x 方向的相对滑动
        //   根本看不出来，同时满足验收里“远景剪影环随相机水平跟随”。
        // ------------------------------------------------------------------
        private const float RingRadius = 150f;      // 验收 >= 120；相机距环心只有 12~23，任何机位都在环内
        private const float RingHeight = 220f;      // 相机 y 全程的可见带并集 [-100.25, 43.7]，环心 -28 -> [-138, 82]
        private const float RingCenterY = -28f;
        private const float RingBaseDrop = 57f;     // 剪影地平线比地面顶面低 57（倾斜正交下“远 = 低”）
        private const float SkyQuadZ = 300f;        // 远裁剪面 1000，不会被裁
        // 【M16 修正·第五版】天穹必须"大且有裕量"，不能卡着可视区做。
        //   【这一轮踩的坑（很重要）】上一版按 1:1 算成 80x46，默认机位确实正好铺满；
        //   但相机被 clamp 到 bounds 边角时（BL/BR/TL/TR 四个极限机位），
        //   相机位置偏移最多 ±20（x）/±12（y），而天穹是"对齐相机轴线"的，
        //   它跟着相机走 —— 尺寸本身够，问题在**贴图**：底部那条雾色只有画面 16% 高，
        //   相机往下走时这条雾带被顶到屏幕中间，看起来就是"下半屏一条硬线"。
        //   真正的修法不是放大 Quad，而是：①把雾底在贴图里做厚（占 34%）；②保留 1:1 尺寸。
        private const float SkyQuadW = 80f;
        private const float SkyQuadH = 46f;
        // 【M16 修正·真根因】地面块必须向**天穹背后**延伸。
        //   实测几何：相机在 (x,-6,-12)、俯 25 度时，屏幕底部那条视线在 z=310 处
        //   到达世界 y≈-151；而地面块原来只有 z∈[-95,26]、顶面 y=-3。
        //   于是屏幕下半部的视线**全部从地面块前方/下方掠过**，穿过空地打到天空盒上 →
        //   一条横贯屏幕的硬线（BL/BR 极限机位必现，前几版加雾加色都治不了）。
        //   修法：地面块向后延伸到 340（盖住天穹 z=300），向下加深到 60，接住最陡的底部视线。
        private const float GroundHalfX = 120f;     // 覆盖 bounds±20 + 可视半宽 35.6，留大裕量
        private const float GroundBackZ = 340f;     // 【关键】延伸到天穹背后
        private const float GroundHalfY = 60f;      // 向下 120，接住陡俯角下的底部视线
        private const int RingTexW = 2048;
        private const int RingTexH = 1024;
        private const int SkyTex = 512;
        private const int CloudTexW = 1024;
        private const int CloudTexH = 256;
        private const int GroundTex = 256;

        private static void BuildBackdrop(Transform root, StageTheme theme, string prefabName)
        {
            if (Shader.Find("SuperSmashLike/StageBackdrop") == null)
                Debug.LogError($"[StageVisual] 背景 shader 缺失（{MatDir}/M13_StageBackdrop.shader）——远景层会退回 Unlit/Transparent");

            // ============================================================
            // 【M19·场景搭建逻辑重构】
            //   旧结构（已废弃）：160×66 巨型地面方块 + 半径 150 的圆柱剪影环 + 地平线雾带
            //     → 环围绕镜头、随相机滑动，正是主人反复报「远景乱晃」的根源
            //   新结构（本版）：
            //     ① 战场 = 大平面地面 + 模型立体感（BuildBattleGround / BuildBattleProps）
            //     ② 远景 = 单张平面背板，只随缩放变化（BuildBackdropPlane）
            //   切换开关：theme.usePlaneBackdrop（true = 新逻辑，false = 回退旧逻辑）
            // ============================================================
            if (theme.usePlaneBackdrop)
            {
                // ---- ① 战场：大平面地面（不是厚方块）----
                BuildBattleGround(root, theme, prefabName);

                // ---- ① 战场立体感：贴地摆进纵深的模型 ----
                BuildBattleProps(root, theme, prefabName);
                BuildBattleGroundDetail(root, theme, prefabName);

                // ---- ② 远景：单张平面背板（只随缩放变化，不随相机移动）----
                BuildBackdropPlane(root, theme, prefabName);

                Debug.Log($"[StageVisual] {prefabName} 采用 M19 新结构（大平面战场 + 单张背板）");
                return;
            }

            // ============================================================
            // ↓↓↓ 以下为 M19 之前的旧结构，保留作为回退路径（usePlaneBackdrop=false 时启用）
            // ============================================================

            // ---- 第 3 层：地面扩展（静态 / 世界固定）----
            BuildGround(root, theme, prefabName);

            // ---- 第 3b 层：地平线雾带（世界静态，只压接缝）----
            BuildHorizonFog(root, theme, prefabName);

            // ---- 远景层挂在 M13_CameraAnchor 下，由 StageBackdrop 运行时跟随 ----
            var anchorGo = new GameObject("M13_CameraAnchor");
            anchorGo.transform.SetParent(root, false);
            var follow = anchorGo.AddComponent<StageBackdrop>();
            var layerList = new List<StageBackdrop.FollowLayer>();

            // ---- 第 1 层：天穹（锁屏幕；真正的天空盒在 M13_Atmosphere 的 StageAtmosphere 上）----
            var sky = MakeQuad("M13_Skydome", anchorGo.transform, SkyQuadW, SkyQuadH, new Vector3(0f, 0f, SkyQuadZ),
                MakeBackdropLayerMat($"{prefabName}_Sky_Mat", EnsureSkyTexture(prefabName, theme), false, false));
            layerList.Add(MakeFollowLayer("skydome", sky.transform, 1f, 1f, true, Vector3.zero));

            // ---- 第 2 层：远景剪影环（世界固定 + 水平跟随）----
            if (!theme.noRing)
            {
                var ring = MakeRing("M13_SilhouetteRing", anchorGo.transform, RingRadius, RingHeight, 64, prefabName,
                    MakeBackdropLayerMat($"{prefabName}_Ring_Mat", EnsureRingTexture(prefabName, theme), true, true));
                ring.transform.localPosition = new Vector3(0f, RingCenterY, 0f);
                // 【M18-A1 二次修正·主人 Play 反馈】环的 followY 从 1 改回 0（只跟 X）。
                //   【为什么改回来】followY=1 会让环每帧被平移回相机轴线 ——
                //     它在屏幕上的位置恒定，但在世界坐标里"跟着镜头跑"，
                //     于是与地面、平台产生持续的相对位移，观感就是"远景在晃"。
                //     主人这次明确要求「场景内模型不随镜头移动」，所以 Y 跟随必须去掉。
                //   【M16 当初为什么要加】怕剪影地平线随相机 Y 上下滑动、被顶到屏幕中间。
                //     这个隐患改为用**尺寸**解决：环半径 150 / 高 220、环心 -28，
                //     相机 Y 全程 -10~+15 时剪影带始终落在画面下部，不需要动态跟随。
                layerList.Add(MakeFollowLayer("ring", ring.transform, 1f, 0f, false, Vector3.zero));
            }

            // ---- 天空竞技场 / 高塔：云海 ----
            // 【M16 修正·关键】云海不能用"透明 Additive"混合。
            //   实测证据（逐层单独渲染统计高亮像素）：Skydome 351 / CloudSea_Far 228 /
            //   **CloudSea_Near 1353** / Ring 0 / Islands 0 / 粒子 0 ——
            //   画面上那几颗"发光球"就是云海贴图在高 alpha 处叠加出来的亮斑。
            //   现在改成"普通 alpha 混合 + 较低不透明度"，云是柔和的白雾而不是发光体。
            // 【M16·最终取舍：竞技场不要云海】
            //   逐层单独渲染统计过：画面上那些亮斑里 CloudSea_Near 贡献 1353 个高亮像素
            //   （Skydome 351 / Far 228 / Ring 0 / Islands 0 / 粒子 0）。
            //   改普通 alpha 混合后明显减弱但仍有亮团；而天穹贴图已经烘焙了天际线 + 雾底，
            //   视觉上并不缺这一层。所以直接关掉云海——少一层就少一类穿帮，
            //   而且竞技场的"浮空感"由天际线 + 浮空岛已经表达清楚。
            if (false && theme.cloudSea)   // 保留代码结构，需要时改条件即可恢复
            {
                var cloudMat = MakeBackdropLayerMat($"{prefabName}_Cloud_Mat", EnsureCloudTexture(prefabName, theme), true, true);
                SetCloudAlpha(cloudMat, 0.42f);
                var far = MakeQuad("M13_CloudSea_Far", anchorGo.transform, 320f, 46f, new Vector3(0f, -34f, 130f), cloudMat);
                layerList.Add(MakeFollowLayer("cloud_far", far.transform, 1f, 0f, true, Vector3.zero));
                var near = MakeQuad("M13_CloudSea_Near", anchorGo.transform, 260f, 34f, new Vector3(0f, -26f, 78f), cloudMat);
                layerList.Add(MakeFollowLayer("cloud_near", near.transform, 1f, 0f, true, Vector3.zero));
            }

            // ---- 天空竞技场 / 高塔：远处浮空岛 + 城影 ----
            // 【M16·最终取舍：竞技场用"贴图天际线"，不用 3D 浮空岛】
            //   3D 浮空岛挂在跟随层里，正交相机下"尺寸不随距离缩小"——
            //   Play 实测时 zoom 收到 9.6，岛被撑到贴脸、占掉右上 1/3 画面，
            //   看起来像几块卡在天空里的灰蓝色多边形。
            //   天穹贴图已经烘焙了远山天际线 + 雾底，远景层次由它承担；
            //   需要 3D 浮空岛时把下面条件改回 theme.floatingIsland 即可（并调小 spots 尺寸）。
            if (false && theme.floatingIsland)
            {
                var isles = BuildFloatingIslands(anchorGo.transform, theme, prefabName);
                layerList.Add(MakeFollowLayer("islands", isles.transform, 1f, 0f, false, Vector3.zero));
            }

            follow.layers = layerList.ToArray();
            follow.minFarClipPlane = 400f;   // 天穹在 z=300，抬远裁剪面兜底
        }

        /// <summary>
        /// 【M16→M17·重做】装饰件不再登记进跟随层。
        ///
        /// 【M16 为什么曾经让它们跟随】当时装饰摆在 z=40~80、y=groundTopY，
        ///   代入 SyOf 得 sy≈+16~+33 —— 全部在画面外/顶边上。
        ///   相机升高时静态物件的 sy 会下降，于是它们从**画面顶部**滑进来，
        ///   看起来像"头顶悬着不明灰块"。当时的修法是"锁屏跟随"，把症状压住了。
        ///
        /// 【M17 为什么必须改回静态】跟随 = 装饰跟着相机水平/垂直平移，而地面盒（M13_GroundSlab）
        ///   是静态的。两者一旦不同步，树木/岩柱就会相对地面**上下错动**，
        ///   底边反复穿过地面顶面 → 深度打架 → 这就是主人报的「模型穿模闪烁」。
        ///   跟随层还让所有装饰失去"远处的"纵深感（永远贴在同一个屏幕位置）。
        ///
        /// 【现在的做法】BuildSurroundings / BuildSkyRuins / BuildCloudDeck 全部按
        ///   屏幕坐标公式**反解世界坐标**摆放（见 SyOf / HorizonGroundZ），
        ///   初始 sy 落在 -13 ~ +11，整幅画面内留足余量；
        ///   这样就再也不需要靠"跟随"来兜住它们，静态摆放反而与地面、平台完全同步。
        ///
        /// 本方法现在只做一件事：把历史预制体里遗留的装饰跟随层**清掉**（幂等）。
        /// 天穹 / 剪影环的跟随层由 BuildBackdrop 创建，不在清理范围内。
        /// </summary>
        /// <summary>
        /// 【M19 新增】战场地面 = **一张大平面**（不是厚方块）。
        ///
        /// 【为什么改成平面】旧版是 160×66 的实心 Cube：只有"顶面 + 一个竖直前面"，
        ///   从相机角度看是一个大方块的前棱，读不出"地面"，也没有立体感。
        ///   新做法铺一张大**平面**（薄板），立体感交给战场里的模型（石台、柱子、台阶）去表达。
        ///
        /// 【为什么平面够用】角色只在一个平面内移动（2D 格斗的唯一玩法面），
        ///   不需要在深度方向上有任何落点，所以“地面”在玩法上就是一条线，
        ///   在视觉上只要铺满屏幕下半部即可 —— 大平面正好。
        ///
        /// 【厚度只有 0.6】不是为了"厚"，是为了防止侧面看穿（相机有 26° 俯角，
        ///   纯零厚度面片在某些机位会因背面剔除而消失）。0.6 单位远小于旧版的 66。
        /// </summary>
        private static void BuildBattleGround(Transform root, StageTheme theme, string prefabName)
        {
            if (theme.noGround) return;   // 天空图仍不铺地面（交给云板 + 背板）

            // 【2026-11-28 方案C·透视重写】
            //   旧版（正交）地面的远边只要盖住"sy 能到的地方"就够了；
            //   透视下地面的远端会**渐近收敛到地平线**，所以必须一直铺到很远，
            //   否则"地面远边"和"地平线"之间会露出一条空隙（那里本该是远地面/雾）。
            float farZ = Mathf.Max(theme.battleGroundFarZ, 140f);

            // 【近边必须铺到相机身后，不能写死】
            //   透视下屏幕最下沿那条视线在"地面高度"上打到的 z 是 **相机越远越靠前**：
            //   z_hit = camZ + (camY - groundTopY) / tan(pitch + halfFov)
            //   而 camZ = focusZ - d*cos(pitch)、camY = focusY + d*sin(pitch)。
            //   代入后 d 的系数为 sin(pitch)/tan(31°) - cos(pitch) = -0.82 < 0，
            //   所以**最远机位（maxDistance）才是最坏情况**（此前按最近机位算，算反了）。
            //   结论：干脆把近边铺到"相机最远位置再后退 6 单位"——
            //   这样只要相机在地面之上，画面下沿必然落在地面里，任何机位都不可能露洞。
            //   （实测：Forest/Colosseum 画面最下方那条均匀色带，就是相机在 d=43 时
            //    下沿视线越过了地面近边、打到背后那张大背板的烘焙色带上。）
            float camFarthestZ = -CamMaxDistance * Mathf.Cos(CamPitch * Mathf.Deg2Rad);
            float nearByBottomEdge = camFarthestZ - 6f;
            float nearZ = Mathf.Min(theme.battleGroundNearZ, nearByBottomEdge);
            if (farZ <= nearZ + 6f) farZ = nearZ + 6f;
            float zLen = farZ - nearZ;

            // 【宽度】透视下同一个世界宽度，近处占屏大、远处占屏小 —— 所以取**最远端**的屏幕半宽
            //   反算世界半宽，这样最远处刚好铺满画面，近处自然溢出画外（看不到边）。
            float halfX = Mathf.Max(theme.battleGroundHalfX,
                                    ScreenHalfWidthAt(theme.groundTopY, farZ) * 1.15f);

            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "M13_BattleGround";
            Object.DestroyImmediate(go.GetComponent<Collider>());   // 【硬约束】不加碰撞体
            go.transform.SetParent(root, false);
            go.transform.position = new Vector3(0f, theme.groundTopY, nearZ + zLen * 0.5f);
            // 让平面朝上（Quad 默认朝 +Z，绕 X 转 90° 变成朝 +Y 的"地平面"）
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = new Vector3(halfX * 2f, zLen, 1f);

            var mr = go.GetComponent<MeshRenderer>();
            // 【2026-11-28 方案C】tile 世界边长固定为 ~6 单位：贴图重复次数 = 世界尺寸 / 6。
            //   否则近端被透视放大后，一块 256px 的贴图会糊满屏幕最下方（实测一条均匀色带）。
            mr.sharedMaterial = MakeGroundMat(prefabName, theme,
                Mathf.Max(4f, halfX * 2f / 6f),
                Mathf.Max(4f, zLen / 6f));
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            Debug.Log($"[StageVisual] {prefabName} 战场地面（透视大平面）：{halfX * 2f:0.}×{zLen:0.}，顶面 y={theme.groundTopY:0.##}，z={nearZ:0.#}~{farZ:0.#}（远端已接近地平线）");
        }

        /// <summary>
        /// 远景 = **一张世界静态的大背景板**，铺满整个相机活动范围。
        ///
        /// 【前几版为什么都不对（主人三次 Play 打回）】
        ///   第一版：LateUpdate 每帧把背板搬到相机轴线 → 与 CameraManager 顺序冲突 → **上下抖**。
        ///   第二版：想 SetParent(相机) 一劳永逸 → 预制体实例上 SetParent **被编辑器拒绝**（没挂上）。
        ///   第三版：每帧直接算世界变换 → 抖动解决了，但尺寸按屏幕现算，**相机一抬就露边**。
        ///   三版的共同错误是"把背板当成屏幕上的贴纸去追相机"。
        ///
        /// 【正解】背板就是场景里一张**不动的大画**，摆得足够大，覆盖相机所有可能位置。
        ///   尺寸**由屏幕空间反算**（不是凭感觉）——见下面的实现与透视数学辅助组。
        ///
        /// 【必须世界静态的三条理由】
        ///   ① 不抖：不参与每帧计算，Unity 只算一次世界变换。
        ///   ② 不逐字踩坑：不需要和 CameraManager 抢执行顺序。
        ///   ③ 观感正确：它和地面、平台共享同一套世界坐标，镜头移动时一起动，
        ///      但因为它够大，**永远不会滑出画面**，看起来就是"稳稳的大背景"。
        /// </summary>
        private static void BuildBackdropPlane(Transform root, StageTheme theme, string prefabName)
        {
            // ===== 【2026-11-28 方案C·透视重写】=====
            // 旧的尺寸/位置推导（"相机 X 行程 ±20、ortho 20 视野半宽 35.56 → 半宽 115"）
            //   全部基于正交投影，改透视后作废。重算方式：
            //
            // 【位置】仍放战场后方远处（世界静态，不追相机 —— M19 定稿的三条理由依然成立）。
            //   但要保证：① 背板底边**刚好在地平线附近**（再低就被 3D 地面盖住，再高就露缝）
            //             ② 背板够大，覆盖"最近机位(=看得最广)"时整屏。
            //
            // 【深度用最远机位算 = 真正的最坏情况】
            //   常见误区：以为"最近机位视野最广"。实际透视可见世界高度 = 2*距离*tan(FOV/2)，
            //   **距离越大看得越广**，同一块背板在屏上占得越小 → 最远机位(maxDistance)才是最难盖住的情形。
            float bz = Mathf.Max(theme.backdropZ, Mathf.Max(theme.battleGroundFarZ, 140f) + 20f);

            float depthMax = DepthP(theme.groundTopY, bz, CamFocusY, 0f, CamMaxDistance);
            if (depthMax < 20f) depthMax = 20f;

            // 半高/半宽：按最远机位的视野反算，再留 20 单位余量吸收焦点在 bounds 内飘移
            float halfH = depthMax * TanHalfFovP * 1.6f + 34f;
            float halfW = depthMax * TanHalfFovP * AspectP * 1.4f + 34f;
            // 主题值只做下限保护（不要让某张舞台把背板缩小到露边）
            halfW = Mathf.Max(halfW, theme.backdropW * 0.5f);
            halfH = Mathf.Max(halfH, theme.backdropSyHeight * 0.5f);

            // 【关键·接缝】背板贴图底部有一段"远地面色带"（EnsureSkyTexture 里画到
            //   groundBandTop = noRing ? 0.34 : 0.42 的高度）。
            //   把这段色带的**上边界**正好压在地平线上，色带以下被 3D 地面接住 ——
            //   这样地面远边 → 色带 → 天空 是连续过渡，不会出现"地面之上悬着一条色带"
            //   或"地面与天之间露空"的接缝。
            //   对齐同样用最远机位：那是最容易"露缝"的取景，对齐在它就守住了所有机位。
            float horizon = HorizonScreenY();
            float bandTop = theme.noRing ? 0.34f : 0.42f;
            float centerY = BackdropCenterY(bz, halfH, bandTop, horizon, CamFocusY, CamMaxDistance);

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "M13_BackdropPlane";
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.transform.SetParent(root, false);
            quad.transform.position = new Vector3(0f, centerY, bz);
            quad.transform.rotation = BackdropRotation();
            quad.transform.localScale = new Vector3(halfW * 2f, halfH * 2f, 1f);

            var qmr = quad.GetComponent<MeshRenderer>();
            qmr.sharedMaterial = MakeBackdropLayerMat(
                $"{prefabName}_Backdrop_Mat",
                EnsureSkyTexture(prefabName, theme),
                false,      // 整幅不透明
                false);     // 不平铺
            qmr.shadowCastingMode = ShadowCastingMode.Off;
            qmr.receiveShadows = false;

            // 【不再挂 StageBackdropScaleLock】世界静态大背板不需要任何每帧逻辑。

            Debug.Log($"[StageVisual] {prefabName} 远景背板（透视世界静态）：{halfW * 2f:0.}×{halfH * 2f:0.} @ z={bz:0.}，" +
                      $"底边对齐地平线 sy={horizon:0.000}（地面占下半、天空占上半）");
        }

        /// <summary>
        /// 【2026-11-28 方案C 新增】把一个已就位的实例沿 Y 平移，使其包围盒最低点贴到 groundY。
        ///
        /// 【为什么需要】旧版用固定的 `decorSink` 当"统一埋深"来消除 z-fighting。
        ///   但不同 prefab 的高度差极大（石柱 6 单位、碎石 0.4 单位），同一个埋深对
        ///   小件就是"整个埋进地里"。实测斗兽场下半屏只有零星柱顶露头。
        ///   改成按实例自身包围盒（含子物体 Renderer）贴地：大件不悬空、小件不被吞。
        ///
        /// 【留 1cm 埋深】纯粹防 z-fighting：正好贴面时地面与模型底面深度相同，
        ///   某些机位会闪。1cm 在 6° 俯角下完全看不出来。
        /// </summary>
        private static void GroundByRendererBounds(GameObject inst, float groundY, float sink = 0.01f)
        {
            var renderers = inst.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0) return;

            bool has = false;
            Bounds b = default;
            foreach (var r in renderers)
            {
                if (r == null) continue;
                if (!has) { b = r.bounds; has = true; }
                else b.Encapsulate(r.bounds);
            }
            if (!has) return;

            // bounds 是世界空间；实例此时挂在 root 下（root 在原点、无旋转缩放），
            //   所以世界位移量可以直接加到 localPosition 上。
            float dy = groundY - sink - b.min.y;
            inst.transform.position += new Vector3(0f, dy, 0f);
        }

        /// <summary>
        /// 【M19 新增】战场立体感：把一串"石台 / 台阶 / 柱子 / 岩体"摆在战场里，
        ///   建立前后纵深层次，让画面读起来是一个**有体积的场地**，而不是一张画。
        ///
        /// 【和旧版 BuildSurroundings 的区别】旧版是把几百件同款散件铺在天边（z=3~37），
        ///   本质是"背景贴片"；新版是**贴地摆进战场纵深**（z=-6~+110），
        ///   近大远小由透视投影自动完成，用几何体自身建立真正的纵深层次。
        /// </summary>
        private static void BuildBattleProps(Transform root, StageTheme theme, string prefabName)
        {
            if (string.IsNullOrEmpty(theme.surroundFolder)) return;

            var pool = theme.surroundPrefabs;
            if (pool == null || pool.Length == 0) return;

            var group = new GameObject("M13_BattleProps");
            group.transform.SetParent(root, false);

            var rnd = new System.Random(SeedOf(prefabName) + 3131);
            float topY = theme.groundTopY;

            // 【2026-11-28 方案C·透视重写·关键】
            //   旧规则"z 必须压在 [-4,18]，否则 sy 被抬出画面"是**正交**下的结论
            //   （sy = 0.909*(y-2.5)+0.4167*z，z 线性抬高屏幕位置）。
            //   透视下屏幕位置由"相对视线的角度"决定，远处的物体不会无限上移，
            //   而是渐近收敛到地平线 —— 所以纵深可以从 ±4 一口气拉到 z=80，
            //   这正是主人要的"树和草都在地上、但真的有纵深"。
            //   而且**近大远小由投影自动完成**，不再需要手动分档放大远处模型。
            //
            //   【第四版·加前景档】前三档最靠前只到 z=-6，屏幕下沿那一大片
            //   完全没有任何物件（斗兽场 / 森林实测"下半屏空、像站在空地上"）。
            //   透视相机的好处就是近处物体可以很大：加一档 z=-16~-2 的贴地大件
            //   压在左右下角，画面立刻有"从景物之间看过去"的前后关系。
            //   远景档（原 z=70~110）实测在屏幕上只剩几个像素的点，是纯噪声，收到 40~80。
            var bands = new (float zMin, float zMax, int count, float sMin, float sMax, float sideFrom, float sideTo)[]
            {
                (-16f,  -2f, 8, 0.95f, 1.40f, 0.48f, 0.98f),   // 前景压角（贴近相机）
                ( -2f,   8f, 8, 0.80f, 1.10f, 0.55f, 0.95f),   // 近景（脚下两侧）
                ( 14f,  34f, 10, 0.85f, 1.15f, 0.62f, 1.02f),  // 中景
                ( 40f,  80f,  8, 0.90f, 1.20f, 0.72f, 1.10f),  // 远景（贴地平线，靠雾融合）
            };

            int placed = 0, missing = 0;
            foreach (var band in bands)
            {
                for (int i = 0; i < band.count; i++)
                {
                    float u = (i + 0.5f) / band.count;
                    // 分成左右两侧：u ∈ [0,0.5) 走左边，[0.5,1] 走右边；
                    // 每侧铺 sideFrom~sideTo（归一化半径，1 = 该深度的屏幕半宽），中间留出走廊
                    bool leftSide = u < 0.5f;
                    float side01 = leftSide ? u * 2f : (u - 0.5f) * 2f;
                    float radius = Mathf.Lerp(band.sideFrom, band.sideTo, side01);
                    float z = Mathf.Lerp(band.zMin, band.zMax, (float)rnd.NextDouble());

                    // 【x 按该深度的屏幕半宽反算】让每件装饰都落在画面内、
                    //   又不会因为深度变化而向中间挤成一堆。
                    float halfWAtZ = ScreenHalfWidthAt(theme.groundTopY, z);
                    float x = (leftSide ? -1f : 1f) * radius * halfWAtZ
                              + ((float)rnd.NextDouble() - 0.5f) * 3f;

                    string pick = pool[rnd.Next(pool.Length)];
                    var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{theme.surroundFolder}/{pick}.prefab");
                    if (p == null) { missing++; continue; }

                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
                    if (inst == null) continue;
                    inst.name = $"M13_Prop_{pick.Replace('/', '_')}";
                    inst.transform.SetParent(group.transform, false);

                    float s = Mathf.Lerp(band.sMin, band.sMax, (float)rnd.NextDouble());
                    inst.transform.localPosition = new Vector3(x, topY, z);
                    inst.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                    inst.transform.localScale = new Vector3(s, s, s);

                    // 【2026-11-28 方案C·按包围盒贴地】
                    //   旧版固定 `y = topY - decorSink`，decorSink 是"统一埋深"。
                    //   对小件（碎石/草簇）来说 0.9~1.5 的埋深等于**整件埋进地里**——
                    //   斗兽场实测下半屏只剩零星几根柱顶露头，其余全被地面挡住。
                    //   改成把实例包围盒的**最低点**对齐到地面顶面，只留 1cm 埋深防 z-fighting：
                    //   大件不悬空、小件不被吞掉，对所有舞台都一样成立。
                    GroundByRendererBounds(inst, topY);

                    foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                    foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        r.receiveShadows = false;
                    }
                    placed++;
                }
            }
            Debug.Log($"[StageVisual] {prefabName} 战场立体感：放置 {placed} 件（4 层纵深 z=-6~110，只铺两侧，中央留空），缺资源 {missing} 次");
        }

        /// <summary>
        /// 【M19 新增】战场地面细节：地面装饰环（草簇 / 石板 / 碎石），
        ///   让大平面不至于是一块纯色板子。全部贴地、极薄、无碰撞。
        /// </summary>
        private static void BuildBattleGroundDetail(Transform root, StageTheme theme, string prefabName)
        {
            if (theme.noGround) return;

            var pool = theme.groundCoverPrefabs;
            if (pool == null || pool.Length == 0 || string.IsNullOrEmpty(theme.surroundFolder)) return;

            // 【2026-11-27 修正】原来 ×2（56 件）+ 最大 1.25 倍，撒得满屏都是、像漂浮杂点。
            //   减到 ×1、缩小到 0.35~0.75，只在两侧点缀。
            int count = Mathf.Max(0, theme.groundCoverCount);
            if (count <= 0) return;

            var group = new GameObject("M13_GroundDetail");
            group.transform.SetParent(root, false);
            var rnd = new System.Random(SeedOf(prefabName) + 4242);

            int placed = 0;
            for (int i = 0; i < count; i++)
            {
                float u = (i + 0.5f) / count;
                // 只铺两侧（|x| 从 0.35 到 0.95 半宽），中央战斗区不撒东西
                bool leftSide = u < 0.5f;
                float side01 = leftSide ? u * 2f : (u - 0.5f) * 2f;
                float radius = Mathf.Lerp(0.35f, 0.95f, side01);
                // 【2026-11-28 方案C·透视】细节也吃到新纵深（-6~90），
                //   x 按该深度屏幕半宽反算，近处自然铺宽、远处收窄，形成真正的纵深感。
                float z = Mathf.Lerp(-6f, 90f, (float)rnd.NextDouble());
                float x = (leftSide ? -1f : 1f) * radius * ScreenHalfWidthAt(theme.groundTopY, z);

                string pick = pool[rnd.Next(pool.Length)];
                var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{theme.surroundFolder}/{pick}.prefab");
                if (p == null) continue;

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
                if (inst == null) continue;
                inst.name = $"M13_GDetail_{pick.Replace('/', '_')}";
                inst.transform.SetParent(group.transform, false);
                float s = Mathf.Lerp(0.35f, 0.75f, (float)rnd.NextDouble());
                inst.transform.localPosition = new Vector3(x, theme.groundTopY, z);
                inst.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                inst.transform.localScale = new Vector3(s, s, s);

                // 【2026-11-28 方案C】同样按包围盒贴地：草簇/碎石的高度只有零点几单位，
                //   固定 -0.15 的埋深会把它们几乎整件吞掉（Terrain 上只剩零星小点）。
                GroundByRendererBounds(inst, theme.groundTopY);

                foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                placed++;
            }
            Debug.Log($"[StageVisual] {prefabName} 地面细节：放置 {placed} 件");
        }

        private static void AttachDecorToBackdrop(Transform root, string prefabName)
        {
            if (root == null) return;

            var bd = root.GetComponentInChildren<StageBackdrop>(true);
            if (bd == null) return;

            // 【M18-A1·二次修正（2026-11-25，主人 Play 反馈）】
            //   【问题】上一版把悬空件（M13_SkyIslands / M13_SkyRuins / M13_CloudDeck / M13_Canopy）
            //     全部登记成"锁屏跟随层"，实测主人看到的是「场景内的模型随镜头移动」——
            //     大树、云、遗迹都像贴在镜头上的贴纸，镜头一动它们就整体滑走。
            //   【根因】锁屏 = 每帧把整组平移回相机轴线。屏幕位置虽然恒定，
            //     但正交相机下"屏幕恒定"等价于"跟着镜头走"，于是它们与地面、平台
            //     （世界静态）产生持续的相对位移。玩家眼睛是拿**地面/平台**当参照的，
            //     所以参照物不动、布景在动 → 观感就是"场景在晃"。
            //   【结论】这套锁屏方案本身不成立，回退为**全部世界静态**：
            //     布景与地面、平台共享同一个世界坐标系，镜头移动时它们一起动，
            //     屏幕上的相对关系恒定 —— 这才是"固定的、不会乱晃"。
            //   【代价】静态布景会随相机 Y 上下滑动（正交相机的必然结果），
            //     所以它们的初始深度/高度必须落在 sy 安全区（见 BuildSkyRuins 等的 sy 推导），
            //     而不是靠"锁屏"把跑到画面外的东西救回来。
            //   【只保留天穹锁屏】天穹是无限远的天空，必须永远正对相机（等价于天空盒），
            //     它不参与"场景物件"的参照系，锁屏不会产生贴纸感。
            var groundDecor = new System.Collections.Generic.HashSet<string>
            {
                "M13_Surroundings",
                "M13_GroundCover", "M13_Cavity", "M13_Arcade",
            };
            // 悬空件也必须世界静态：它们不接地，但**必须与地面同处一个世界坐标系**。
            var airDecor = new System.Collections.Generic.HashSet<string>
            {
                "M13_SkyIslands", "M13_SkyRuins", "M13_CloudDeck", "M13_Canopy",
            };

            var keep = new List<StageBackdrop.FollowLayer>();
            var seen = new System.Collections.Generic.HashSet<string>();
            if (bd.layers != null)
            {
                foreach (var l in bd.layers)
                {
                    if (l == null || l.target == null) continue;
                    string nm = l.target.name;
                    if (groundDecor.Contains(nm))
                    {
                        Debug.Log($"[StageVisual] {prefabName} 接地件保持静态（不登记跟随层）：{nm}");
                        continue;
                    }
                    // 悬空件：同样**丢弃跟随层**，回到世界静态（见上方 M18-A1 二次修正说明）
                    if (airDecor.Contains(nm))
                    {
                        Debug.Log($"[StageVisual] {prefabName} 悬空件改回世界静态（不登记跟随层）：{nm}");
                        continue;
                    }
                    keep.Add(l);
                    seen.Add(nm);
                }
            }

            bd.layers = keep.ToArray();
            EditorUtility.SetDirty(bd);
        }

        /// <summary>
        /// 第 3 层：地面扩展。190 宽 / 向后 95 / 向前 26 / 向下 52 的实体块。
        /// 只用外观（无 Collider），顶面高度对齐原有 BG_Ground / BG_Floor 背景墙的顶边，
        /// 于是那面原来会在拉远时露边的背景墙被整体埋掉——这是“拉远不露底”的关键。
        /// 材质 _Cull=0 双面：相机压低时部分屏幕行的射线起点已经在地面顶面以下
        /// （从地面盒内部看出去），单面会被背面剔除穿帮。
        /// </summary>
        private static void BuildGround(Transform root, StageTheme theme, string prefabName)
        {
            // 【M16】浮空类舞台不建实体地面（noGround）：交给云海铺满下半屏，
            //   否则那块灰砖永远卡在画面中央、把平台埋掉。
            if (theme.noGround) return;

            // 【M16】主题可以指定更小的地面（让画面更"透气"），但**不能小于覆盖下限**：
            //   实测过好几次"缩小地面 → 露出天空盒 → 一条硬线"。
            //   所以取 max(主题值, 覆盖下限)，既保留调参空间，又保证不会露。
            float halfX = Mathf.Max(theme.groundHalfX, GroundHalfX * 0.65f);
            float halfY = Mathf.Max(theme.groundHalfY, GroundHalfY * 0.55f);

            // 【M17·地面重做】近端可以推到相机背后（负 z），远端收到地平线。
            //   原实现近端固定 +26：地面块的**竖直前面**正对相机，在屏幕上是一条横贯画面的
            //   硬边（地牢验收图里那条绿/黑分界就是它），而且它把 z>26 全挡住，
            //   远景根本进不来。现在近端退到相机背后、远端收到地平线，画面下方是连续地面，
            //   地平线以上交给天穹/剪影环 → 不再有硬边，也给远景腾出了位置。
            float nearZ = theme.groundNearZ;
            float farZ = theme.groundFarZ;
            // 【M17 修正】判定必须写成"未设置"，不能只比大小：
            //   nearZ 是负数（-56），若 farZ 保持默认 0，0 <= -50 不成立 → 会误判成"已设置"，
            //   地面块退化成 z=-56..0 的一条窄带（实测日志 z=-56..0，画面下方直接露天空盒）。
            if (float.IsNaN(farZ) || Mathf.Abs(farZ) < 0.01f || farZ <= nearZ + 6f) farZ = HorizonGroundZ(theme);
            if (farZ <= nearZ + 6f) farZ = nearZ + 6f;   // 兜底：至少 6 单位进深
            float zLen = farZ - nearZ;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "M13_GroundSlab";
            Object.DestroyImmediate(go.GetComponent<Collider>());   // 【硬约束】不加碰撞体
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(0f, theme.groundTopY - halfY, nearZ + zLen * 0.5f);
            go.transform.localScale = new Vector3(halfX * 2f, halfY * 2f, zLen);
            Debug.Log($"[StageVisual] {prefabName} 地面块 z={nearZ:0.#}..{farZ:0.#}（地平线对齐）");

            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = MakeGroundMat(prefabName, theme);
            mr.shadowCastingMode = ShadowCastingMode.Off;
            // 【M16 修正】不再接收阴影。
            //   地面块现在向后延伸到 z=340，是一块巨大的板子；开 receiveShadows 后
            //   树木/平台的影子会在它上面投出一大片生硬的深色矩形（BL 机位实测），
            //   比"没影子"难看得多。战斗区内的立体感由平台、角色和雾承担。
            mr.receiveShadows = false;

            // 【M16 修正·穿模闪烁 + 亮绿边根因】旧背景墙 BG_Ground/BG_Floor 必须**删掉**。
            //   实测：它们顶面在 y=-6.4（地牢）/ -5.4（森林），比新地面块顶面（-4.0 / -3.0）**低 1~2 单位**，
            //   于是整块悬在地面下方，从上方俯视能看到它那块发亮的绿顶（地牢 BL 图里那块亮绿矩形），
            //   而且它与新地面在交界处共面 → 深度打架闪烁。
            //   早先版本只是把它"下移 0.4"，但那个量级根本盖不住 1~2 单位的落差。
            //   它原本的职责（挡住拉远时的空白）已经由 M13_GroundSlab 完全接手，所以直接移除。
            var deadBg = new System.Collections.Generic.List<GameObject>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "BG_Ground" || t.name == "BG_Floor") deadBg.Add(t.gameObject);
            }
            foreach (var g in deadBg)
            {
                Debug.Log($"[StageVisual] {prefabName} 移除旧背景墙：{g.name}");
                Object.DestroyImmediate(g);
            }
        }

        /// <summary>
        /// 【M18-A1 新增】地平线雾带 M13_HorizonFog。
        ///
        /// 【要解决什么】地面块（M13_GroundSlab）收短到地平线之后，它的远端边与天穹贴图里
        ///   烘焙的"远地面色带"在屏幕上形成一条硬分界直线（拉远时最明显）。
        ///   两者颜色/亮度对不上 → 看起来像被人用尺子切了一刀。
        ///
        /// 【怎么遮】在地面远端再加一块横向 Quad（世界静态），下半部分被地面块挡住，
        ///   只在地平线以上露出一道雾带，把两种颜色的交界糊掉。
        ///
        /// 【为什么必须世界静态（不能像装饰那样锁屏）】
        ///   接缝的两端（地面块远端、天穹色带）都是世界静态的，雾带只有同样静态，
        ///   三者相对关系才恒定，才能稳定压住那条边。锁屏会让它随相机漂走 → 新接缝。
        ///
        /// 【noGround 的舞台跳过】天空竞技场没有地面块，也就没有这条接缝。
        /// </summary>
        private static void BuildHorizonFog(Transform root, StageTheme theme, string prefabName)
        {
            if (theme.noGround) return;   // 无地面 → 无接缝

            // 已经存在就重建（ApplyArenaTheme 会在 ② 步统一清 M13_ 前缀节点，这里只做兜底）
            var old = root.Find("M13_HorizonFog");
            if (old != null) Object.DestroyImmediate(old.gameObject);

            float farZ = theme.groundFarZ;
            if (float.IsNaN(farZ) || Mathf.Abs(farZ) < 0.01f || farZ <= theme.groundNearZ + 6f)
                farZ = HorizonGroundZ(theme);

            // 世界尺寸：宽 260 足够覆盖 zoom 20 时的屏幕宽（约 71 单位），高 18 让雾带够厚。
            // 位置：z 比地面远端再远 2（保证不被地面块的深度剔掉），
            //       y 抬高到地面顶面 +6，于是下半部分埋在地面之下、只露一道横带。
            var fogColor = Color.Lerp(theme.fogColor, theme.haze, 0.35f);
            fogColor.a = 1f;
            var mat = MakeBackdropLayerMat($"{prefabName}_HorizonFog_Mat", null, true, false, fogColor);
            mat.renderQueue = 2900;

            var quad = MakeQuad("M13_HorizonFog", root, 260f, 18f,
                new Vector3(0f, theme.groundTopY + 6f, farZ + 2f), mat);
            var mr = quad.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            Debug.Log($"[StageVisual] {prefabName} 地平线雾带：z={farZ + 2f:0.#}，色={fogColor}");
        }

        // ===== 【M17·相机数学常量】所有"摆在哪个深度、摆多大"的推导都基于这两条 =====
        // 正交相机（CameraManager）：位置 = 跟随点 + (0, 6, -12)，LookAt(跟随点 + (0, 0.5, 0))
        //   → 视线 forward = normalise(0, -5.5, 12) = (0, -0.4167, 0.909)
        //   → 屏幕 up     = (0, 0.909, 0.4167)   （与 forward 正交，同处 YZ 平面）
        // 于是世界点 p 在屏幕纵轴上的坐标（以视线为 0，单位 = 世界单位）：
        //   sy(p) = 0.909 * (p.y - follow.y - 0.5) + 0.4167 * (p.z - follow.z)
        // 战斗时 follow.y ≈ 0~8、follow.z ≈ -2~0，取代表值 follow=(0, 2, 0)：
        //   sy(p) ≈ 0.909 * (p.y - 2.5) + 0.4167 * p.z
        // 【为什么必须算这个】正交相机下"像素高度 = 世界高度"，跟深度无关。
        //   把山脊摆在 z=60、y=-3 → sy ≈ 0.909*(-5.5) + 25 = 20（已经贴到 maxZoom 时的画面顶边），
        //   再远一点就完全出画 —— 这就是"镜头拉远后外围一片空白"的真正原因，
        //   不是"东西不够多"，而是"东西摆在了屏幕外面"。
        private const float CamUpY = 0.909f;    // 屏幕 up 轴的 y 分量
        private const float CamUpZ = 0.4167f;   // 屏幕 up 轴的 z 分量

        /// <summary>把世界点换算成屏幕纵坐标（相对视线中心，单位 = 世界单位）。</summary>
        private static float ScreenYOf(float y, float z, float followY = 2f, float followZ = 0f)
        {
            return CamUpY * (y - followY - 0.5f) + CamUpZ * (z - followZ);
        }

        /// <summary>
        /// 地平线该放在哪个世界 z：让地面远端顶面正好落在屏幕 sy = +6.5 处
        /// （画面中线上方一点，于是下面 2/3 是连续地面、上面 1/3 是天穹/剪影）
        /// </summary>
        private static float HorizonGroundZ(StageTheme theme)
        {
            const float syTarget = 6.5f;
            float z = (syTarget - CamUpY * (theme.groundTopY - 2.5f)) / CamUpZ;
            return Mathf.Clamp(z, 16f, 90f);
        }

        // ===== 【方案C·透视相机数学】2026-11-28 新增 =====
        // 上面那套 CamUpY/CamUpZ/ScreenYOf/HorizonGroundZ 属于 **旧结构（正交）回退路径**，
        //   5 张舞台已全部 usePlaneBackdrop=true，不再走那条分支；保留只为让旧代码能编译。
        //
        // 【透视相机模型】（与 CameraManager 默认值保持一致，改那边必须同步改这里）
        //   机位 = 注视点 f + back * distance，back = -视线方向
        //   俯角 pitch（相机向下看的角度），垂直视野 FOV
        //   → 视线 forward = (0, -sin p, cos p)，屏幕 up = (0, cos p, sin p)
        //
        // 【与正交最本质的差别】正交下"屏幕高度 = 世界高度"，跟深度无关；
        //   透视下同一个世界高度，越远在屏幕上越小 —— 这才是"纵深"的来源，
        //   也是为什么模型不再需要手动分档缩放（近大远小由投影自动完成）。
        //
        // 【归一化屏幕纵坐标】screenY ∈ [-1, +1]（0 = 视线中心，±1 = 画面上下边）
        //   对世界点 p、相对注视点偏移 q = p - f：
        //     dz = (-q.y*sin p + q.z*cos p) + distance        // 沿视线方向的深度
        //     dy = ( q.y*cos p + q.z*sin p)                    // 屏幕 up 方向的高度
        //     screenY = dy / (dz * tan(FOV/2))
        //   注意：这个式子跟 Unity 的投影矩阵等价，可以直接当"这个点会落在画面几分之几"用。
        private const float CamFov = 50f;            // 透视垂直视野角（度）—— 对齐 CameraManager.fieldOfView
        private const float CamPitch = 6f;           // 俯角（度）—— 对齐 CameraManager.cameraPitch
        private const float CamRefDistance = 30f;    // 中值机位（min17~max43 的中值，仅供说明）
        private const float CamMaxDistance = 43f;    // 最远机位 = 视野最广 = 布景设计的基准
        private const float CamMinDistance = 17f;    // 最近机位 = 视野最窄（近景特写）

        // 【设计基准 = CamMaxDistance，不要改成 CamRefDistance】
        //   很多布景必须"在最广取景时仍然到位"：背板要盖满屏、云/遗迹/浮空岛要卡在地平线带、
        //   地面要铺到画面底角。透视下同一世界点在 distance=30 时算好的位置，到 distance=43
        //   会**整体向地平线压缩**（实测：按 30 设计的云板 norm=-0.98，在 43 下只到 -0.63，
        //   于是下半屏空出一大片）。所以全部屏幕空间反解统一以最远机位为基准，
        //   其余机位只会让这些元素更"散开/出画"，不会露缝。
        private const float CamDesignDistance = CamMaxDistance;
        private const float CamFocusY = 2.5f;        // 代表性注视点高度（center.y≈2 + focusHeight 0.5）
        private const float CamFocusHeight = 0.5f;   // 对齐 CameraManager.focusHeight

        // 注视点活动范围（对齐 CameraManager / StageData 默认 bounds）
        private const float CamBoundMinX = -20f;
        private const float CamBoundMaxX = 20f;
        private const float CamBoundMinY = -10f;
        private const float CamBoundMaxY = 15f;
        private static readonly float TanHalfFovP = Mathf.Tan(CamFov * 0.5f * Mathf.Deg2Rad);
        private const float AspectP = 16f / 9f;

        private static float SinPitchP => Mathf.Sin(CamPitch * Mathf.Deg2Rad);
        private static float CosPitchP => Mathf.Cos(CamPitch * Mathf.Deg2Rad);

        /// <summary>
        /// 地平线在归一化屏幕纵坐标上的位置（只由俯角与 FOV 决定，与距离无关）。
        /// 【为什么关键】俯角 26° 时 horizon ≈ 1.05（在画面外）→ 整屏都是地面；
        ///   俯角 6° 时 horizon ≈ 0.225 → 地面占下半、天空占上半，这才是大乱斗的构图。
        /// </summary>
        private static float HorizonScreenY()
        {
            return Mathf.Tan(CamPitch * Mathf.Deg2Rad) / TanHalfFovP;
        }

        /// <summary>世界点沿视线方向的深度（从相机起算，&lt;=0 表示在相机后方）。</summary>
        private static float DepthP(float y, float z, float focusY = CamFocusY, float focusZ = 0f,
                                    float distance = CamDesignDistance)
        {
            float qy = y - focusY, qz = z - focusZ;
            return (-qy * SinPitchP + qz * CosPitchP) + distance;
        }

        /// <summary>把世界点换算成归一化屏幕纵坐标（-1 底边 / 0 中心 / +1 顶边）。</summary>
        private static float ScreenYNormP(float y, float z, float focusY = CamFocusY, float focusZ = 0f,
                                          float distance = CamDesignDistance)
        {
            float qy = y - focusY, qz = z - focusZ;
            float dz = (-qy * SinPitchP + qz * CosPitchP) + distance;
            float dy = qy * CosPitchP + qz * SinPitchP;
            if (dz <= 0.01f) return -999f;                 // 落在相机后方
            return dy / (dz * TanHalfFovP);
        }

        /// <summary>
        /// 反解：已知世界深度 z 与"想让它出现在画面的哪个高度（归一化 sy）"，求世界 y。
        /// 【推导】sy = (qy*cos + qz*sin) / ((−qy*sin + qz*cos + d) * tan)
        ///   记 A = sy*tan，解 qy：
        ///   qy = (A*qz*cos − qz*sin + A*d) / (cos + A*sin)
        /// 【用途】摆"贴地平线的天际线 / 云板 / 远景"—— 透视下这是唯一正确的纵向定位方式，
        ///   旧的正交线性反解（y = 2.5 + (sy − 0.4167z)/0.909）在透视下会让远处物体堆到天顶。
        /// </summary>
        private static float WorldYForScreenNorm(float screenYNorm, float z, float focusY = CamFocusY,
                                                 float focusZ = 0f, float distance = CamDesignDistance)
        {
            float A = screenYNorm * TanHalfFovP;
            float qz = z - focusZ;
            float den = CosPitchP + A * SinPitchP;
            if (Mathf.Abs(den) < 1e-5f) return focusY;
            float qy = (A * qz * CosPitchP - qz * SinPitchP + A * distance) / den;
            return focusY + qy;
        }

        /// <summary>
        /// 【方案C 新增】反解：已知世界高度 y 与"想让它在画面哪个归一化高度 sy"，求世界 z。
        /// 这是 <see cref="WorldYForScreenNorm"/> 的**对偶**：那个是"已知 z 求 y"，
        /// 这个是"已知 y 求 z"。
        ///
        /// 【为什么需要】地面是水平面（y 固定），它的**近边在哪**不能拍脑袋给一个固定 z。
        ///   透视下屏幕下沿的视线在地面高度上打到的位置随相机距离变化：
        ///   相机越近，下沿打到的 z 越靠前。近边不够前，画面最下方就是一条没被地面盖住的
        ///   空洞（漏出天空盒）—— 实测 Stage_Colosseum 画面最底就是一条浅色带。
        ///   这里用"屏幕下沿 sy=-1"精确反算地面必须铺到多近。
        ///
        /// 【推导】令 A = sy*tan，qy = y - focusY，求 qz：
        ///   qy*cos + qz*sin = A*(−qy*sin + qz*cos + d)
        ///   ⇒ qz*(sin − A*cos) = A*(d − qy*sin) − qy*cos
        ///   ⇒ qz = (A*(d − qy*sin) − qy*cos) / (sin − A*cos)
        /// </summary>
        private static float WorldZForScreenNorm(float screenYNorm, float y, float focusY = CamFocusY,
                                                 float focusZ = 0f, float distance = CamDesignDistance)
        {
            float A = screenYNorm * TanHalfFovP;
            float qy = y - focusY;
            float den = SinPitchP - A * CosPitchP;
            if (Mathf.Abs(den) < 1e-5f) return focusZ;
            float qz = (A * (distance - qy * SinPitchP) - qy * CosPitchP) / den;
            return focusZ + qz;
        }

        /// <summary>
        /// 给定世界点处"屏幕半宽"（世界单位）—— 用来把装饰摆到画面两侧而不出画。
        /// 【透视下必须按深度算】近处的 20 单位比远处的 20 单位占屏大得多，
        ///   旧版用 battleGroundHalfX（固定世界宽度）铺两侧，在透视下会"近的跑出画、远的挤中间"。
        /// </summary>
        private static float ScreenHalfWidthAt(float y, float z, float focusY = CamFocusY,
                                               float focusZ = 0f, float distance = CamDesignDistance)
        {
            float dz = DepthP(y, z, focusY, focusZ, distance);
            if (dz <= 0.01f) return 0f;
            return dz * TanHalfFovP * AspectP;
        }

        /// <summary>
        /// 反解：给定"归一化屏幕位置 + 距注视点的轴向深度"，求世界坐标。
        /// 用于摆背板/天际线这类"我要它出现在画面这个位置"的东西。
        /// </summary>
        private static Vector3 ScreenToWorldOnAxis(float screenYNorm, float axisDistance,
                                                   float focusY = CamFocusY, float focusZ = 0f,
                                                   float screenXNorm = 0f)
        {
            Vector3 f = new Vector3(0f, focusY, focusZ);
            float unit = axisDistance * TanHalfFovP;        // 半高（世界单位）
            return f
                 + new Vector3(0f, -SinPitchP, CosPitchP) * axisDistance
                 + new Vector3(0f, CosPitchP, SinPitchP) * (screenYNorm * unit)
                 + Vector3.right * (screenXNorm * unit * AspectP);
        }

        /// <summary>背板朝向相机（Quad 的 +Z 必须指向相机，否则贴图会左右镜像）。</summary>
        private static Quaternion BackdropRotation()
        {
            return Quaternion.LookRotation(
                new Vector3(0f, SinPitchP, -CosPitchP),
                new Vector3(0f, CosPitchP, SinPitchP));
        }

        /// <summary>
        /// 求背板的中心世界 Y：让贴图上"地面色带的上边界"正好落在 targetScreenY。
        /// 【为什么需要】背板贴图底部按 noRing 画了 34%/42% 的远地面色带；
        ///   透视下这块必须刚好被地面平面接住，否则会出现"地面之上悬着一条色带"或"地面与天之间露空"。
        /// 二分求解（screenY 对 y 单调递增），40 次足够收敛到 1e-6。
        /// </summary>
        private static float BackdropCenterY(float bz, float halfH, float bandFrac, float targetScreenY,
                                             float focusY = CamFocusY, float distance = CamDesignDistance)
        {
            // 色带上边界在 Quad 局部 up 方向上的偏移（以中心为 0）
            float off = (bandFrac * 2f - 1f) * halfH;
            float lo = -400f, hi = 400f;
            for (int i = 0; i < 40; i++)
            {
                float mid = (lo + hi) * 0.5f;
                float y = mid + off * CosPitchP;
                float z = bz + off * SinPitchP;
                float sy = ScreenYNormP(y, z, focusY, 0f, distance);
                if (sy < targetScreenY) lo = mid; else hi = mid;
            }
            return (lo + hi) * 0.5f;
        }

        /// <summary>
        /// 【M17·重做】远景环境点缀：把装饰件沿**地平线带**多层铺开，解决"拉远后只有中心有东西、周围空"。
        ///
        /// 【为什么上一版失败（定量）】旧版按三个半径圈摆（40/58/80），y 一律 = groundTopY。
        ///   代入屏幕纵坐标公式 sy = 0.909*(y-2.5) + 0.4167*z：
        ///   groundTopY=-3 时，z=40 → sy=+14.3；z=58 → sy=+21.8；z=80 → sy=+31.0。
        ///   而 maxZoom=20 时画面半高只有 20 —— 近圈贴着顶边、中远圈**整个在画面外**。
        ///   于是"摆了 30 件装饰"实际只有 8 件进画，看起来当然空。
        ///
        /// 【现在的做法】反解公式：想让某件东西出现在屏幕 sy 高度、深度 z 处，它的 y 必须是
        ///   y = 2.5 + (sy - 0.4167*z) / 0.909。
        ///   对"种在地面上的东西"更简单：接地件底边必须落在 groundTopY，于是 sy 只由 z 决定 ——
        ///   z 越小 sy 越低。所以把接地件铺在 z = 5 ~ 30 这段"可用纵深"里：
        ///   z=5 → sy=-1.4（画面中线略下）、z=30 → sy=+9.0（地平线上方）——全部进画。
        ///   三排分别压在不同 z 上，天然形成"近景 / 中景 / 远景"三层纵深。
        ///
        /// 【decorSink】所有件的底边额外下沉 theme.decorSink（默认 0.45），
        ///   把底面埋进地面盒内部，彻底消除"底边与地面顶面共面"导致的 z-fighting 闪烁。
        /// </summary>
        private static void BuildSurroundings(Transform root, StageTheme theme, string prefabName)
        {
            if (string.IsNullOrEmpty(theme.surroundFolder)) return;

            var names = theme.surroundPrefabs;
            if (names == null || names.Length == 0) return;

            var group = new GameObject("M13_Surroundings");
            group.transform.SetParent(root, false);

            var rnd = new System.Random(SeedOf(prefabName) + 777);
            float topY = theme.groundTopY;

            // 大件（崖体/墙/拱）只在远排，否则会埋掉战斗平台（M16 踩过）。
            var bigWords = new[] { "Cliff", "Wall", "Ceiling", "Arch", "Crypt", "Ground_Cliff" };

            // 【M17】可用纵深上限：不能超过地平线，否则件的底边会跑到地面盒远端之外，
            //   悬空 + 落在天穹贴图上，比空着更难看。
            float horizonZ = HorizonGroundZ(theme);
            float zMax = Mathf.Clamp(horizonZ, 18f, 34f);

            // 三排：z 从近到远；件数按排递增（远景给更多件才有"林子"的密度感）；
            //   缩放从近到远略微递增 —— 正交下大小不随深度变化，远处放大一点能补偿
            //   "看起来没变远"的扁平感。
            int rows = Mathf.Clamp(theme.surroundRows, 1, 4);
            int placed = 0, missing = 0;
            for (int row = 0; row < rows; row++)
            {
                float t = rows > 1 ? row / (float)(rows - 1) : 1f;
                float zMid = Mathf.Lerp(6f, zMax, t);
                float zJitter = Mathf.Lerp(1.5f, 3.5f, t);
                int count = Mathf.RoundToInt(Mathf.Lerp(14f, Mathf.Max(14, theme.surroundCountMax), t));
                float sMin = Mathf.Lerp(0.75f, 1.05f, t);
                float sMax = Mathf.Lerp(1.25f, 1.95f, t);
                bool allowBig = row >= rows - 1;          // 只有最远一排允许大件

                for (int i = 0; i < count; i++)
                {
                    // x 铺满 ±surroundHalfX 并带抖动：横向覆盖整屏（zoom 20 时视口宽 ±35，
                    //   摆到 ±110 是为了相机被 bounds 推到边缘时两侧仍有东西）。
                    float u = (i + 0.5f) / count;                       // 0..1
                    float halfX = Mathf.Max(60f, theme.surroundHalfX);
                    float x = Mathf.Lerp(-halfX, halfX, u)
                              + ((float)rnd.NextDouble() - 0.5f) * 9f;
                    // 【关键】正前方 34 宽的走廊留给战斗区，不放任何东西挡角色
                    if (Mathf.Abs(x) < 20f) x += Mathf.Sign(x <= 0f ? -1f : 1f) * 22f;
                    float z = zMid + ((float)rnd.NextDouble() - 0.5f) * 2f * zJitter;

                    string pick = null;
                    for (int tryN = 0; tryN < 10; tryN++)
                    {
                        var cand = names[rnd.Next(names.Length)];
                        if (!allowBig)
                        {
                            bool isBig = false;
                            foreach (var w in bigWords) if (cand.Contains(w)) { isBig = true; break; }
                            if (isBig) continue;
                        }
                        pick = cand;
                        break;
                    }
                    if (pick == null) continue;

                    var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{theme.surroundFolder}/{pick}.prefab");
                    if (p == null) { missing++; continue; }

                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
                    if (inst == null) continue;
                    inst.name = $"M13_Env_{pick.Replace('/', '_')}";
                    inst.transform.SetParent(group.transform, false);

                    float s = Mathf.Lerp(sMin, sMax, (float)rnd.NextDouble());
                    inst.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                    inst.transform.localScale = new Vector3(s, s, s);

                    // 接地：底边落在 groundTopY 再下沉 decorSink（埋进地面盒，消共面闪烁）
                    inst.transform.localPosition = new Vector3(x, topY - theme.decorSink, z);

                    foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                    foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        r.receiveShadows = false;
                    }
                    placed++;
                }
            }
            Debug.Log($"[StageVisual] {prefabName} 远景点缀：放置 {placed} 件（{rows} 排，z≤{zMax:0.#}），缺资源 {missing} 次");
        }

        /// <summary>
        /// 【M18-A2 新增】树冠幕 M13_Canopy（森林专用，**悬空件**）。
        ///
        /// 【要解决什么】森林的接地树线只覆盖 sy ≈ -1 ~ +9，抬头看画面上沿（sy 10~14）是空的。
        ///   拉远到 zoom 20 时半高 20，上沿那一圈尤其空。
        ///
        /// 【为什么它是悬空件，必须锁屏】树冠是"离地 8~14 米的一层叶子"，
        ///   它本身不接地，所以不受 A1「接地件必须静态」的约束；
        ///   反过来，如果它是静态的，相机随角色跳跃升高时它会在屏幕上整体下滑
        ///   → 高处的树冠从画面上沿滑进画面中央，就是主人报的那类"顶上冒出东西"。
        ///   所以它跟 M13_SkyIslands / M13_SkyRuins / M13_CloudDeck 一样登记进锁屏跟随层。
        ///
        /// 【摆放】按屏幕坐标公式反解世界 y：y = 2.5 + (sy - 0.4167*z) / 0.909，
        ///   sy 取 +4 ~ +13（画面中上部），z 取 8~14，缩放 2.0~3.2（只读剪影，不读细节）。
        /// </summary>
        private static void BuildCanopy(Transform root, StageTheme theme, string prefabName)
        {
            int count = Mathf.Max(0, theme.canopyCount);
            if (count <= 0 || string.IsNullOrEmpty(theme.surroundFolder)) return;

            var pool = theme.canopyPrefabs;
            if (pool == null || pool.Length == 0) return;

            var group = new GameObject("M13_Canopy");
            group.transform.SetParent(root, false);

            var rnd = new System.Random(SeedOf(prefabName) + 5150);
            int placed = 0, missing = 0;
            for (int i = 0; i < count; i++)
            {
                float u = (i + 0.5f) / count;
                // 左中右都要有；正前方 44 宽的走廊留空（树冠垂下来会挡角色）
                float x = Mathf.Lerp(-100f, 100f, u) + ((float)rnd.NextDouble() - 0.5f) * 12f;
                if (Mathf.Abs(x) < 22f) x += (x <= 0f ? -1f : 1f) * 26f;

                float z = Mathf.Lerp(8f, 14f, (float)rnd.NextDouble());
                float sy = Mathf.Lerp(4f, 13f, (float)rnd.NextDouble());
                float y = 2.5f + (sy - CamUpZ * z) / CamUpY;

                string pick = pool[rnd.Next(pool.Length)];
                var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{theme.surroundFolder}/{pick}.prefab");
                if (p == null) { missing++; continue; }

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
                if (inst == null) continue;
                inst.name = $"M13_Canopy_{pick.Replace('/', '_')}";
                inst.transform.SetParent(group.transform, false);
                float s = Mathf.Lerp(2.0f, 3.2f, (float)rnd.NextDouble());
                inst.transform.localPosition = new Vector3(x, y, z);
                inst.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                inst.transform.localScale = new Vector3(s, s, s);

                foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                placed++;
            }

            // 没有可用素材时不要留空组（否则会在 M13_Canopy 上登记一个空跟随层）
            if (placed == 0)
            {
                Object.DestroyImmediate(group);
                Debug.LogWarning($"[StageVisual] {prefabName} 树冠幕：0 件（缺资源 {missing} 次），已跳过");
                return;
            }
            // 【M18-A1 二次修正】布景回到世界静态，**不再重基**：
            //   RebaseAirLayer 是为"锁屏"服务的坐标变换，世界静态下用了反而会把件
            //   从设计好的世界位置挪走（老公式 y=2.5+(sy-0.4167z)/0.909 已经是世界坐标）。
            Debug.Log($"[StageVisual] {prefabName} 树冠幕：放置 {placed} 件（世界静态，不随镜头移动），缺资源 {missing} 次");
        }

        /// <summary>
        /// 【M18-A2 新增】地被 M13_GroundCover（森林专用，**接地件**）。
        ///
        /// 【要解决什么】画面下缘（sy ≈ -9 ~ -1）原来是纯地面色，看着像一块绿板子。
        ///   补一圈低矮草/蕨/野花/蘑菇，既有近景细节，也用暗部压住画面底边。
        ///
        /// 【为什么必须接地静态】它们长在地面上，跟 M13_GroundSlab 同步移动；
        ///   锁屏会让它们相对地面滑动。底边照样按 theme.decorSink 深埋。
        /// </summary>
        private static void BuildGroundCover(Transform root, StageTheme theme, string prefabName)
        {
            int count = Mathf.Max(0, theme.groundCoverCount);
            if (count <= 0 || string.IsNullOrEmpty(theme.surroundFolder)) return;

            var pool = theme.groundCoverPrefabs;
            if (pool == null || pool.Length == 0) return;

            var group = new GameObject("M13_GroundCover");
            group.transform.SetParent(root, false);

            var rnd = new System.Random(SeedOf(prefabName) + 6161);
            int placed = 0, missing = 0;
            for (int i = 0; i < count; i++)
            {
                float u = (i + 0.5f) / count;
                float x = Mathf.Lerp(-88f, 88f, u) + ((float)rnd.NextDouble() - 0.5f) * 8f;
                // 战斗走廊正中（|x|<9）略空一点，避免挡角色脚部判定读框
                if (Mathf.Abs(x) < 9f) x += (x <= 0f ? -1f : 1f) * 11f;
                // 【M18-A2 修正】z 下限收到 -4：更靠前的件会被地面块吞掉（它顶面以下就是实心），
                //   既看不见又会和地面盒抢深度。画面最下沿那条纯色带是地面本身，不靠装饰去填。
                float z = Mathf.Lerp(-4f, 22f, (float)rnd.NextDouble());

                string pick = pool[rnd.Next(pool.Length)];
                var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{theme.surroundFolder}/{pick}.prefab");
                if (p == null) { missing++; continue; }

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
                if (inst == null) continue;
                inst.name = $"M13_Cover_{pick.Replace('/', '_')}";
                inst.transform.SetParent(group.transform, false);
                float s = Mathf.Lerp(0.6f, 1.2f, (float)rnd.NextDouble());
                inst.transform.localPosition = new Vector3(x, theme.groundTopY - theme.decorSink, z);
                inst.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                inst.transform.localScale = new Vector3(s, s, s);

                foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                placed++;
            }
            Debug.Log($"[StageVisual] {prefabName} 地被：放置 {placed} 件（接地静态），缺资源 {missing} 次");
        }

        /// <summary>
        /// 【M18-A2 新增】内腔石壁 M13_Cavity（地牢专用，**接地件**）。
        ///
        /// 【要解决什么】地牢原有 3 排散件（柱/墙/石/骨）读起来是"地上摆了些石头"，
        ///   没有"我在一个石砌内腔里"的空间感。
        ///   关键缺失是**远排的连续大墙面**——围合感来自"墙"，不是来自"件数"。
        ///
        /// 【做法】沿 z=18~30 环排 14~18 面墙，缩放 2.2~3.4（墙面必须够大才连成一片），
        ///   底边再下沉 1.5。横向铺 ±120（比普通装饰更宽），让左右两侧也被墙包住。
        /// </summary>
        private static void BuildCavity(Transform root, StageTheme theme, string prefabName)
        {
            int count = Mathf.Max(0, theme.cavityCount);
            if (count <= 0 || string.IsNullOrEmpty(theme.surroundFolder)) return;

            var pool = theme.cavityPrefabs;
            if (pool == null || pool.Length == 0) return;

            var group = new GameObject("M13_Cavity");
            group.transform.SetParent(root, false);

            var rnd = new System.Random(SeedOf(prefabName) + 7272);
            int placed = 0, missing = 0;
            for (int i = 0; i < count; i++)
            {
                float u = (i + 0.5f) / count;
                float x = Mathf.Lerp(-120f, 120f, u) + ((float)rnd.NextDouble() - 0.5f) * 14f;
                // 正前方仍留走廊：墙面落进战斗区会挡住角色（视觉上）
                if (Mathf.Abs(x) < 26f) x += (x <= 0f ? -1f : 1f) * 30f;
                // 【2026-11-27 修正】原来 z=18~30、缩放 2.2~3.4，件高会把整个远景背板挡住。
                //   改为：z 收在 14~22（贴近战场远沿）、缩放压到 1.4~2.0，
                //   让它们的顶边停在背板下沿附近，只做"内腔"的暗示。
                // 【2026-11-27】z 从 14~22 收到 8~14：原位置屏幕中心 856 已出画（画面高 540）
                float z = Mathf.Lerp(8f, 14f, (float)rnd.NextDouble());

                string pick = pool[rnd.Next(pool.Length)];
                var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{theme.surroundFolder}/{pick}.prefab");
                if (p == null) { missing++; continue; }

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
                if (inst == null) continue;
                inst.name = $"M13_Cavity_{pick.Replace('/', '_')}";
                inst.transform.SetParent(group.transform, false);
                float s = Mathf.Lerp(1.4f, 2.0f, (float)rnd.NextDouble());
                inst.transform.localPosition = new Vector3(x, theme.groundTopY - theme.decorSink - 1.5f, z);
                // 墙面统一朝内：绕 Y 转 180°，让"门窗/凹龛"这一面朝向镜头
                inst.transform.localRotation = Quaternion.Euler(0f, 180f + ((float)rnd.NextDouble() - 0.5f) * 12f, 0f);
                inst.transform.localScale = new Vector3(s, s, s);

                foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                placed++;
            }
            Debug.Log($"[StageVisual] {prefabName} 内腔石壁：放置 {placed} 件（接地静态，scale 2.2~3.4），缺资源 {missing} 次");
        }

        /// <summary>
        /// 【M18-A2 新增】拱券环 M13_Arcade（地牢专用，**接地件**）。
        ///
        /// 【要解决什么】内腔石壁给了"围合"，但还缺"纵深廊道"——
        ///   玩家要能读出"我站在一条拱廊的中段"。
        ///
        /// 【做法】z=10~16 摆 8~12 组，拱门与柱交替，左右各排一列。
        ///   拱门的高度决定"拱券节奏"，柱的高度决定"柱列节奏"，两者交替才不会像一堵漏风的墙。
        /// </summary>
        private static void BuildArcade(Transform root, StageTheme theme, string prefabName)
        {
            int groups = Mathf.Max(0, theme.arcadeGroupCount);
            if (groups <= 0 || string.IsNullOrEmpty(theme.surroundFolder)) return;

            var pool = theme.arcadePrefabs;
            if (pool == null || pool.Length == 0) return;

            var group = new GameObject("M13_Arcade");
            group.transform.SetParent(root, false);

            var rnd = new System.Random(SeedOf(prefabName) + 8383);
            int placed = 0, missing = 0;
            for (int i = 0; i < groups; i++)
            {
                float z = Mathf.Lerp(4f, 10f, groups > 1 ? i / (float)(groups - 1) : 0.5f);
                // 左右两列，避开中间战斗区
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = side * Mathf.Lerp(16f, 48f, (float)rnd.NextDouble());
                    string pick = pool[(i + (side > 0 ? 1 : 0)) % pool.Length];
                    var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{theme.surroundFolder}/{pick}.prefab");
                    if (p == null) { missing++; continue; }

                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(p);
                    if (inst == null) continue;
                    inst.name = $"M13_Arcade_{pick.Replace('/', '_')}";
                    inst.transform.SetParent(group.transform, false);
                    float s = Mathf.Lerp(1.6f, 2.4f, (float)rnd.NextDouble());
                    inst.transform.localPosition = new Vector3(x, theme.groundTopY - theme.decorSink, z);
                    inst.transform.localRotation = Quaternion.Euler(0f, side > 0 ? 200f : 160f, 0f);
                    inst.transform.localScale = new Vector3(s, s, s);

                    foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                    foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                    {
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        r.receiveShadows = false;
                    }
                    placed++;
                }
            }
            Debug.Log($"[StageVisual] {prefabName} 拱券环：放置 {placed} 件（接地静态），缺资源 {missing} 次");
        }

        /// <summary>
        /// 【M18-A2 新增】火把点光 M13_Torches（地牢专用）。
        ///
        /// 【要解决什么】A2 把墙面和柱子加满后，地牢会变得"又黑又平"——
        ///   没有光源层次，一片石灰色。补少量暖橙点光把墙根/柱脚照亮，
        ///   画面立刻有"火光廊道"的读感，但**不能把画面洗白**。
        ///
        /// 【参数纪律】暖橙 (1, 0.55, 0.22)、range 7、intensity 2.2、shadows = None。
        ///   shadows 必须关：正交大场景里点光投影既贵又在墙上打出硬边，
        ///   而且我们的墙面是 2.2~3.4 倍缩放的巨物，投影像一块块黑斑。
        /// </summary>
        private static void BuildTorches(Transform root, StageTheme theme, string prefabName)
        {
            int count = Mathf.Max(0, theme.torchCount);
            if (count <= 0) return;

            var group = new GameObject("M13_Torches");
            group.transform.SetParent(root, false);
            var rnd = new System.Random(SeedOf(prefabName) + 9494);

            for (int i = 0; i < count; i++)
            {
                float z = Mathf.Lerp(11f, 26f, i / (float)Mathf.Max(1, count - 1));
                int side = (i % 2 == 0) ? -1 : 1;
                float x = side * Mathf.Lerp(18f, 34f, (float)rnd.NextDouble());
                float y = theme.groundTopY + Mathf.Lerp(3.2f, 5.0f, (float)rnd.NextDouble());

                var go = new GameObject($"M13_Torch_{i}");
                go.transform.SetParent(group.transform, false);
                go.transform.localPosition = new Vector3(x, y, z);
                var li = go.AddComponent<Light>();
                li.type = LightType.Point;
                li.color = new Color(1f, 0.55f, 0.22f, 1f);
                li.range = 7f;
                li.intensity = 2.2f;
                li.shadows = LightShadows.None;
                li.renderMode = LightRenderMode.ForcePixel;
            }

            // 火焰粒子：挂在最靠前的两盏上，制造闪烁（不再逐盏挂，避免叠成亮斑）
            int fxCount = Mathf.Min(2, count);
            for (int i = 0; i < fxCount; i++)
            {
                var fxPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Synty/PolygonFantasyRivals/Prefabs/FX/FX_Fire_01_01.prefab");
                if (fxPrefab == null) break;
                var fx = (GameObject)PrefabUtility.InstantiatePrefab(fxPrefab);
                if (fx == null) continue;
                fx.name = $"M13_TorchFx_{i}";
                fx.transform.SetParent(group.transform, false);
                var anchor = group.transform.Find($"M13_Torch_{i * 2}");
                Vector3 p = anchor != null ? anchor.transform.localPosition : new Vector3(0f, theme.groundTopY + 4f, 12f);
                fx.transform.localPosition = p;
                fx.transform.localScale = Vector3.one * 0.8f;
                // 粒子叠亮是 A2 亮度验收的红线：收小发射量
                foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    main.maxParticles = Mathf.Min(main.maxParticles, 24);
                }
                foreach (var r in fx.GetComponentsInChildren<Renderer>(true))
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
            }
            Debug.Log($"[StageVisual] {prefabName} 火把点光：{count} 盏（暖橙 range7 intensity2.2 shadows=None）");
        }

        /// <summary>
        /// 【M18-A2 修复项】把"悬空碎块"拉回接地。
        ///
        /// 【背景】地牢早期手工摆的 30 件装饰里有几块是悬在半空的（验收图里那些浮空石板）：
        ///   它们底边离地面顶面 2 单位以上，正交俯视下读成"天上掉的碎块"，
        ///   和 A1 要消除的"顶入物"是同一类观感问题。
        ///
        /// 【判据】Renderer 包围盒底边 min.y > groundTopY + 2，且不是"本来就该悬空"的件
        ///   （天花板 / 拱顶 / 挂旗 / 火把 / 吊灯 / 树冠）→ 整体下移，让底边落到
        ///   groundTopY - decorSink（和其他接地件同一标准）。
        ///
        /// 【范围】只处理装饰组内部（M13_Surroundings / M13_Arcade / M13_Cavity / M13_GroundCover），
        ///   不碰平台、天空剪影、天穹、雾带 —— 它们本来就该在别的高度。
        /// </summary>
        private static void NormalizeFloatingDecor(Transform root, StageTheme theme, string prefabName)
        {
            if (root == null) return;
            var groups = new[] { "M13_Surroundings", "M13_Arcade", "M13_Cavity", "M13_GroundCover" };
            var hangWords = new[] { "Ceiling", "Arch", "Banner", "Torch", "Lantern", "Chandelier", "Hanging", "Canopy" };
            int moved = 0;

            foreach (var gname in groups)
            {
                var g = root.Find(gname);
                if (g == null) continue;
                // 只遍历组的第一层子节点（每个子节点就是一件装饰的根）
                for (int i = 0; i < g.childCount; i++)
                {
                    var t = g.GetChild(i);
                    string nm = t.name;
                    bool skip = false;
                    foreach (var w in hangWords) if (nm.Contains(w)) { skip = true; break; }
                    if (skip) continue;

                    var rs = t.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length == 0) continue;
                    Bounds b = rs[0].bounds;
                    for (int k = 1; k < rs.Length; k++) b.Encapsulate(rs[k].bounds);

                    float targetBottom = theme.groundTopY - theme.decorSink;
                    if (b.min.y <= theme.groundTopY + 2f) continue;   // 已经贴着地面，不动

                    float dy = targetBottom - b.min.y;
                    t.position += new Vector3(0f, dy, 0f);
                    moved++;
                    Debug.Log($"[StageVisual] {prefabName} 悬空碎块回填：{gname}/{nm} 下移 {dy:0.0}");
                }
            }
            if (moved > 0)
                Debug.Log($"[StageVisual] {prefabName} 悬空碎块修复：共下移 {moved} 件到接地");
        }

        /// <summary>
        /// 【M17 新增】浮空舞台的远景遗迹：断柱 / 拱门 / 残台悬在天穹里，
        /// 给天空竞技场补"不是纯空"的中景结构（旧版这里一件都没有）。
        ///
        /// 摆放规则同 BuildSurroundings 的推导：先定 **想要的屏幕高度 sy** 和深度 z，
        /// 再反解 y = 2.5 + (sy - 0.4167*z) / 0.909，保证件一定进画。
        /// sy 取 -4 ~ +11（画面下三分之一到地平线上方），左右铺 ±80。
        /// </summary>
        private static void BuildSkyRuins(Transform root, StageTheme theme, string prefabName)
        {
            int count = Mathf.Max(0, theme.skyRuinCount);
            if (count <= 0) return;

            var group = new GameObject("M13_SkyRuins");
            group.transform.SetParent(root, false);

            // 用内置图元造剪影遗迹，不依赖素材包（竞技场没有适合的 Synty 遗迹件）。
            // 颜色取 silhouette 压暗，与浮空岛同一套"远景更暗"的口径。
            var ruinColor = Color.Lerp(theme.silhouette, theme.haze, 0.06f) * 0.80f;
            ruinColor.a = 1f;
            var ruinMat = MakeBackdropLayerMat($"{prefabName}_Ruin_Mat", null, false, false, ruinColor);

            // 地平线归一化高度（透视下的"天地分界"），下面按它摆遗迹
            float horizon = HorizonScreenY();
            var rnd = new System.Random(SeedOf(prefabName) + 1717);
            for (int i = 0; i < count; i++)
            {
                float u = (i + 0.5f) / count;
                // 【2026-11-28 方案C】x 不能再用固定的 ±80 世界单位：透视下固定世界宽度
                //   在近处占满屏幕、在远处挤成一条。必须按该件所在深度的屏幕半宽反算。
                float z = Mathf.Lerp(40f, 100f, (float)rnd.NextDouble());
                float halfWAtZ = ScreenHalfWidthAt(theme.groundTopY, z);
                float x = Mathf.Lerp(-1.08f, 1.08f, u) * halfWAtZ
                          + ((float)rnd.NextDouble() - 0.5f) * 12f;

                // 【2026-11-28 方案C·最终版·关键】之前只把"中心点"钉在 norm 上，高度却还是
                //   正交时代的 16~30 世界单位。透视下 z=40 处的整屏世界高度只有约 37 单位，
                //   一根 30 高的塔几乎顶满屏幕 → 整屏看起来是几十根**悬空的杆子**。
                //   现在改成：高度按归一化屏幕比例给定，再用该深度的"每 norm 对应多少世界高度"
                //   换算（worldHPerNorm = 深度 * tan(FOV/2)），把**底边锚在地平线下沿**。
                //   这样无论放在多深，屏幕上永远是"从地平线长出来的矮遗迹"。
                float worldHPerNorm = DepthP(theme.groundTopY, z) * TanHalfFovP;

                bool tower = rnd.NextDouble() < 0.35;      // 35% 是细高塔，其余是矮墩/残台
                // 屏幕高度占整屏的比例：塔 0.10~0.18，矮墩 0.04~0.08（整屏 = norm 2.0）
                float hNorm = tower ? Mathf.Lerp(0.10f, 0.18f, (float)rnd.NextDouble())
                                    : Mathf.Lerp(0.04f, 0.08f, (float)rnd.NextDouble());
                float h = hNorm * worldHPerNorm;
                // 【关键】宽度必须由高度派生，不能独立给"屏幕宽度比例"——
                //   之前写成 wNorm * worldHPerNorm * AspectP * 2f，等于把屏幕宽度算了两次，
                //   结果是每件都成了 8 单位宽的横板，整屏排成一圈"栅栏"。
                //   真实断塔/残柱都是细高的：塔宽 ≈ 高 0.20，矮墩宽 ≈ 高 0.65。
                float w = h * (tower ? Mathf.Lerp(0.16f, 0.26f, (float)rnd.NextDouble())
                                     : Mathf.Lerp(0.45f, 0.75f, (float)rnd.NextDouble()));

                // 底边钉在地平线稍下方（norm 越小越靠下），顶边自然向上长
                float normBottom = horizon - 0.04f;
                float normTop = normBottom + hNorm;
                float yBottom = WorldYForScreenNorm(normBottom, z);
                float yTop = WorldYForScreenNorm(normTop, z);
                float y = (yBottom + yTop) * 0.5f;      // 件中心

                // 【2026-11-28 方案C·剪影修正】真实的塔/柱是**下宽上窄**。
                //   旧版"底段 w*0.55 收腰 + 顶段 w 外扩"反着来，成了宽横板压细杆，
                //   透视放大后整屏读成"T 字 / 十字 / 墓碑"。现在底段全宽、顶段收窄。
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = tower ? "M13_SkyTower" : "M13_SkyPillar";
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.transform.SetParent(group.transform, false);
                go.transform.localPosition = new Vector3(x, y, z);
                go.transform.localScale = new Vector3(w, h, w * 0.5f);          // 底段：全宽（塔基）
                go.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 60f - 30f, 0f);
                var mr = go.GetComponent<MeshRenderer>();
                mr.sharedMaterial = ruinMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;

                // 顶段：收窄到 w*0.55，叠在底段上沿 → 形成"下宽上窄"的断塔剪影
                var cap = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cap.name = "M13_SkyRuinTop";
                Object.DestroyImmediate(cap.GetComponent<Collider>());
                cap.transform.SetParent(group.transform, false);
                bool broken = rnd.NextDouble() < 0.35;                 // 35% 削掉一角
                float capW = broken ? w * 0.38f : w * 0.55f;
                float capH = h * 0.45f;
                float capOffX = broken ? (float)(rnd.NextDouble() * 2.0 - 1.0) * w * 0.22f : 0f;
                cap.transform.localPosition = new Vector3(
                    x + capOffX,
                    y + (h * 0.5f - capH * 0.5f),
                    z + ((float)rnd.NextDouble() - 0.5f) * 0.6f);
                cap.transform.localScale = new Vector3(capW, capH, w * 0.5f);
                cap.transform.localRotation = go.transform.localRotation;
                var cmr = cap.GetComponent<MeshRenderer>();
                cmr.sharedMaterial = ruinMat;
                cmr.shadowCastingMode = ShadowCastingMode.Off;
                cmr.receiveShadows = false;
            }
            // 【M18-A1 二次修正】世界静态：不做锁层重基（布景与地面同处一个世界坐标系）
            Debug.Log($"[StageVisual] {prefabName} 天空遗迹：放置 {count} 件（两段式断塔）");
        }

        /// <summary>
        /// 【M17 新增】浮空舞台的底部云板：noGround 的舞台（天空竞技场 / 通天高塔）
        /// 画面下缘原本是"平台悬在一片渐变色里"，看起来很空。
        /// 这里补一层横向云板（几块压扁的大 Quad，深浅交错）撑住下缘，
        /// 用雾色系做空气透视。
        ///
        /// 【2026-11-28 方案C】改透视后不能再用固定 sy 带，改用**归一化屏幕纵坐标**：
        ///   云海要填满地平线以下的整个画面（norm ∈ [-1, horizon+0.06]），
        ///   否则俯角一变就露出空档。位置由 WorldYForScreenNorm 反解。
        /// </summary>
        private static void BuildCloudDeck(Transform root, StageTheme theme, string prefabName)
        {
            int count = Mathf.Max(0, theme.cloudDeckCount);
            if (count <= 0) return;

            var group = new GameObject("M13_CloudDeck");
            group.transform.SetParent(root, false);

            // 地平线（norm）：云海顶边略高于它，才能把"地面"这条线接住
            float horizon = HorizonScreenY();

            var rnd = new System.Random(SeedOf(prefabName) + 2323);
            //   【2026-11-28 方案C·云海三层云床】
            //   云海要读成"一层层向远处排开的云床"，就必须让 **远近与屏幕高度联动**：
            //   越靠下（norm 越低）= 越近（z 越小）= 越大越亮；越靠上（贴近地平线）= 越远。
            //   而且必须**分层**，不能只靠随机撒点 —— 随机撒点（即使 z/norm 联动）
            //   仍然会叠成一片均匀的浅色雾（Arena/Tower 实测"下半屏像雾"）。
            //   现在把 count 块平均分给三层云床，每层有自己的
            //   norm 区间 / z 区间 / 亮度系数 / 尺寸系数，层与层之间留出暗缝，
            //   屏幕纵向才会出现"云层—暗缝—云层"的可读阶梯。
            //   【2026-11-28 方案C·第十三版】天空主题的云海底色必须**比地平线暗**。
            //   之前 bandTone = Lerp(haze, skyBottom, 0.60) 与地平线天色几乎同值，
            //   云海亮块再 ×1.4 就比天空还亮 —— 整屏读成一片均匀的紫/蓝（Arena/Tower 实测
            //   "上下半屏同色，地平线不明确"）。这里整体再压到 0.72，
            //   云海亮块刚好与地平线齐平、暗块明显更深，层次才立得住。
            var bandTone = theme.noGround
                ? Color.Lerp(theme.haze, theme.skyBottom, 0.45f) * 0.72f
                : Color.Lerp(theme.groundColor, theme.haze, 0.45f);

            // 【2026-11-28 方案C·第十四版】亮系数再整体下调。
            //   逐像素实测（Tower）：地平线 y=160 是 66,56,115，而云海最亮处 y=300 是
            //   107,96,155 —— 比地平线亮了 60%，下半屏读成"一片发光的紫雾"，
            //   明度阶梯被云海自己顶翻了。云海是**地平线以下**的远景物，
            //   云顶最多与地平线齐平、越靠下越暗，才符合"越远越淡"的空气透视。
            //   所以三层亮系数统一收到 1.0 以下。
            // (normMin, normMax, zMin, zMax, 亮系数, 暗系数, 尺寸系数)
            var beds = new (float nMin, float nMax, float zMin, float zMax, float bright, float dark, float size)[]
            {
                (-1.06f, -0.58f,  22f,  48f, 0.98f, 0.55f, 1.30f),   // 近云床：最低、最大
                (-0.52f, -0.16f,  46f,  82f, 0.88f, 0.52f, 1.00f),   // 中云床
                (-0.10f, horizon + 0.03f, 78f, 122f, 0.80f, 0.62f, 0.78f), // 远云床：贴着地平线
            };

            for (int i = 0; i < count; i++)
            {
                var bed = beds[i % beds.Length];
                // 同一层内再错开，避免三层排成整齐的横线
                float k = Mathf.Clamp01(((i / (float)beds.Length) + 0.5f) / Mathf.Ceil(count / (float)beds.Length));

                float z = Mathf.Lerp(bed.zMin, bed.zMax, k);
                float halfWAtZ = ScreenHalfWidthAt(theme.groundTopY, z);
                float x = Mathf.Lerp(-1.10f, 1.10f, k) * halfWAtZ
                          + ((float)rnd.NextDouble() - 0.5f) * 10f;
                float norm = Mathf.Lerp(bed.nMin, bed.nMax, k)
                             + ((float)rnd.NextDouble() - 0.5f) * 0.06f;

                // 【调色】不能用接近纯白的 cloudColor：半透明亮片叠在一起会把下半屏糊成
                //   一片均匀浅雾。改为"围绕底色小幅提亮/压暗"：
                //   亮块 = 底色×bright（受光云顶）、暗块 = 底色×dark（云底阴影），
                //   底色本身不动，所以整片云海仍然融在远景里。
                var c = bandTone * ((i % 2 == 0) ? bed.bright : bed.dark);
                c.a = 1f;

                // 透视下"屏幕视觉大小 = 世界尺寸 / 深度"：世界尺寸按深度线性放大，
                //   屏幕上才保持恒定。近处云块额外放大，读成低空厚云。
                float scaleByDepth = Mathf.Max(0.55f, z / 65f) * bed.size;
                float w = Mathf.Lerp(14f, 26f, k) * scaleByDepth;
                float h = Mathf.Lerp(3.6f, 7.5f, k) * scaleByDepth;

                // 用 Quad（面向相机）而不是 Cube：云是平面贴片，Cube 的侧面会露厚度
                var quad = MakeQuad($"M13_CloudDeck_{i}", group.transform,
                    w, h, Vector3.zero,
                    MakeBackdropLayerMat($"{prefabName}_CloudDeck_Mat", EnsureCloudTexture(prefabName, theme), true, false, c));
                // MakeQuad 会无条件设 scale=(w,h,1)，这里再补位置/朝向
                float y = WorldYForScreenNorm(norm, z);
                quad.transform.localPosition = new Vector3(x, y, z);
                quad.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 24f - 12f, 0f);
                var mr = quad.GetComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            // 【M18-A1 二次修正】世界静态：不做锁层重基
            Debug.Log($"[StageVisual] {prefabName} 云板：放置 {count} 块（世界静态，不随镜头移动）");
        }


        /// <summary>
        /// 【M16 新增】浮空舞台的远景岛群（2D 剪影风格，不用 3D 球体）。
        /// 【为什么改 2D】3D 浮空岛在跟随层里会被正交相机放大到贴脸（Play 实测占掉右上 1/3）；
        ///   改成"静态摆放的 3D 小岛 + 远景层不放跟随"也不行——正交下远处物体不变小。
        ///   这里直接用小号 3D 丘体散布在 z=45~95 的外围（不跟随），
        ///   相机拉到边界时会自然出现在画面两侧，尺度可控。
        /// </summary>
        private static void BuildSkyIslands(Transform root, StageTheme theme, string prefabName)
        {
            var group = new GameObject("M13_SkyIslands");
            group.transform.SetParent(root, false);

            // 【M16·配色修正】浮空岛原来取 Lerp(silhouette, haze, 0.35) —— 已经很接近雾色，
            //   在天穹(同色系深蓝)上几乎分不出来，实测看起来是"几块发灰的浅蓝板子"。
            //   远景剪影要能被读成"远处的东西"，必须比天空**更深**才有层次。
            //   现在改为以 silhouette 为主、只掺 12% 的 haze（保留一点空气透视），
            //   并整体压暗 12%，让它明确沉到天际线后面。
            var isleColor = Color.Lerp(theme.silhouette, theme.haze, 0.12f) * 0.88f;
            isleColor.a = 1f;
            var rockMat = MakeBackdropLayerMat($"{prefabName}_Isle_Mat", null, false, false, isleColor);

            // 散布在舞台外围、比平台略低的位置：只在画面边缘出现，不进战斗区
            // 【M18 二次修正·主人 Play 反馈「场景内模型随镜头移动」】这些岛原来靠"锁屏"固定在屏幕上，
            //   主人看到的就是它们跟着镜头乱晃。改世界静态后必须重新算深度：
            //   静态物件的屏幕纵向位置 sy = 0.909*(y-2.5) + 0.4167*z，
            //   而相机 Y 会随角色在 -10~+15 之间移动 —— 相机每抬高 1，画面里所有静态物的 sy 就降 0.909。
            //   岛群原来在 y=-8~-22、z=58~96 → sy ≈ -13~-33，相机一抬高它们就整体滑进画面正中
            //   （实测跳跃机位下变成一块占据左上 1/3 的硬边大矩形）。
            //   【修法】把岛群压到"任何机位都只在画面底部/边缘掠过"的位置：
            //   在 maxZoom(20) 时画面半高 20，所以 sy 要稳定低于 -22；
            //   取 y = groundTopY - 26 ~ -40（天空图 groundTopY=-2.4）、z 收窄到 30~55，
            //   代入 sy ≈ 0.909*(y-2.5) + 0.4167*z ≈ -30 ~ -48 —— 相机抬到最高（+15）时
            //   sy 仍然 ≤ -17，只有贴近画面下沿才会露出一点，不会整块压在画面里。
            // 【2026-11-28 方案C·透视重写】旧版 spots 里的 y（-26~-40）是**正交**时代的结论
            //   （靠 sy = 0.909*(y-2.5) + 0.4167*z 反算"刚好掠到画面下沿"）。
            //   透视下这套线性关系失效：同样的 y 会随深度急剧收敛到地平线，
            //   实测 Arena 里 8 组岛全被压到画面最底部，像一排"蓝色蘑菇"。
            //   现在改为"归一化屏幕高度 norm + 深度 z"反解世界 y（与云板/遗迹同一套口径），
            //   让岛群落在**地平线上下这条带**上：略低于地平线的读成远处陆地，
            //   略高于地平线的读成真正浮在空中的岛 —— 这才是浮空舞台该有的天际线。
            float horizon = HorizonScreenY();
            var rnd = new System.Random(SeedOf(prefabName) + 909);
            // 【方案C·第三版】8 组全挤在同一屏幕高度上 → 读成一排悬空杂物。
            //   降到 6 组，并把纵坐标跨度拉大（地平线下方 0.34 ~ 上方 0.10）：
            //   大多数沉到地平线以下的云海里当"远岸"，只留少数真正浮在空中，
            //   这样才有"远处陆地 + 少量浮岛"的层次，而不是一条蓝色碎块带。
            // 【方案C·第八版】6 组小岛排开 = 一串碎屑；改成 4 组**较大**的远岛，
            //   左右各两组，中间留空给平台和云海，读法才是"远处有岛群"而不是"天上飘着杂物"。
            const int count = 4;
            for (int i = 0; i < count; i++)
            {
                float u = (i + 0.5f) / count;
                // 深度 75~130：比云板更远（云板 z=20~110），于是云海会自然遮住岛的底部，
                //   只露出上面一截 —— 这正是真实"云海里的远岛"读法。
                float z = Mathf.Lerp(75f, 130f, (float)rnd.NextDouble());
                float halfWAtZ = ScreenHalfWidthAt(theme.groundTopY, z);
                // 横向只铺两侧（0.62~1.02 半宽），中间 1/3 留空 —— 不挡平台
                float sideSign = (i % 2 == 0) ? -1f : 1f;
                float sideR = Mathf.Lerp(0.62f, 1.02f, (float)rnd.NextDouble());
                float x = sideSign * sideR * halfWAtZ
                          + ((float)rnd.NextDouble() - 0.5f) * 10f;
                // 纵向：紧贴地平线下方 0.14~0.02 —— 岛顶就在天际线附近，底部被云海吃掉。
                float norm = horizon + Mathf.Lerp(-0.14f, -0.02f, (float)rnd.NextDouble());
                float y = WorldYForScreenNorm(norm, z);
                // 尺寸随深度等比放大，保证屏幕上的视觉大小一致（透视近大远小）
                float sp_s = Mathf.Lerp(0.75f, 1.15f, (float)rnd.NextDouble()) * Mathf.Max(0.6f, z / 70f);
                var sp = (x: x, y: y, z: z, s: sp_s);

                // 【2026-11-28 方案C·第六版·剪影根治】前面两版都栽在同一处：
                //   顶盘是"宽而极扁的圆盘"（11 宽 / 1.4 高），岩根是"细而高"的柱（5 宽 / 4.4 高）。
                //   从 6° 低视角看，宽度差 2 倍 + 高度差 3 倍 → 必然读成"平顶 + 柱 = 蘑菇/T"。
                //   真实浮空岛的剪影是**每段厚度都不小于半个宽的倒锥岩块**，逐段向下的收分要连续。
                //   现在：三段厚度 3.2 / 2.6 / 2.2（不再是 1.4 / 1.8 / 2.6），
                //   宽度 11 / 8.6 / 5.6，段间紧贴，整体是一个"倒过来的石锥"。
                var isle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                isle.name = "M13_SkyIsle";
                Object.DestroyImmediate(isle.GetComponent<Collider>());
                isle.transform.SetParent(group.transform, false);
                // 【方案C】sp.y 已经是 WorldYForScreenNorm 反解出的**绝对世界 y**，
                //   不能再叠加 theme.groundTopY（旧版 spots 的 y 是相对地面的偏移量）。
                isle.transform.localPosition = new Vector3(sp.x, sp.y, sp.z);
                isle.transform.localScale = new Vector3(11f * sp.s, 3.2f * sp.s, 9f * sp.s);
                var mr = isle.GetComponent<MeshRenderer>();
                mr.sharedMaterial = rockMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;

                // 第 2 段：宽度 0.78、厚度 0.81，紧贴顶段底面 → 收分开始
                var isleMid = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                isleMid.name = "M13_SkyIsleMid";
                Object.DestroyImmediate(isleMid.GetComponent<Collider>());
                isleMid.transform.SetParent(group.transform, false);
                isleMid.transform.localPosition = new Vector3(sp.x, sp.y - 3.0f * sp.s, sp.z);
                isleMid.transform.localScale = new Vector3(8.6f * sp.s, 2.6f * sp.s, 7.0f * sp.s);
                var mmr = isleMid.GetComponent<MeshRenderer>();
                mmr.sharedMaterial = rockMat;
                mmr.shadowCastingMode = ShadowCastingMode.Off;
                mmr.receiveShadows = false;

                // 第 3 段（尖根）：宽度 0.51，厚度仍接近宽度的一半 → 读成"岩块底部"而不是"杆"
                var isleRoot = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                isleRoot.name = "M13_SkyIsleRoot";
                Object.DestroyImmediate(isleRoot.GetComponent<Collider>());
                isleRoot.transform.SetParent(group.transform, false);
                isleRoot.transform.localPosition = new Vector3(sp.x, sp.y - 5.5f * sp.s, sp.z);
                isleRoot.transform.localScale = new Vector3(5.6f * sp.s, 2.2f * sp.s, 4.6f * sp.s);
                var rmr = isleRoot.GetComponent<MeshRenderer>();
                rmr.sharedMaterial = rockMat;
                rmr.shadowCastingMode = ShadowCastingMode.Off;
                rmr.receiveShadows = false;
            }
            // 【M18-A1 二次修正】世界静态：不做锁层重基。
            //   岛体本来就是用世界坐标摆的，与地面同坐标系，
            //   镜头移动时它们随场景一起动 —— 这才是"固定不晃"。
            Debug.Log($"[StageVisual] {prefabName} 浮空岛：放置 {count} 组（岛体+岩根，世界静态，透视天际线）");
        }

        /// <summary>远处浮空岛 + 城影：世界固定，y 压到 -14~-34 才会落进画面（倾斜正交下远景“低于”地面）</summary>
        private static GameObject BuildFloatingIslands(Transform parent, StageTheme theme, string prefabName)
        {
            var group = new GameObject("M13_FloatingIslands");
            group.transform.SetParent(parent, false);
            var rockMat = MakeBackdropLayerMat($"{prefabName}_Isle_Mat", null, false, false, theme.silhouette);
            var bldMat = MakeBackdropLayerMat($"{prefabName}_IsleCity_Mat", null, false, false, theme.silhouette * 1.25f);
            var rnd = new System.Random(SeedOf(prefabName) + 404);

            var spots = new (float x, float y, float z, float s)[]
            {
                (-42f, -14f, 58f, 1.00f),
                (-18f, -22f, 82f, 1.45f),
                (  8f, -11f, 48f, 0.75f),
                ( 30f, -18f, 90f, 1.20f),
                ( 52f, -27f, 66f, 0.95f),
                (-56f, -31f, 46f, 0.85f),
            };
            foreach (var sp in spots)
            {
                int seed = rnd.Next();
                var isle = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                isle.name = "M13_Isle";
                Object.DestroyImmediate(isle.GetComponent<Collider>());
                isle.transform.SetParent(group.transform, false);
                isle.transform.localPosition = new Vector3(sp.x, sp.y, sp.z);
                isle.transform.localScale = new Vector3(13f * sp.s, 3.6f * sp.s, 11f * sp.s);
                var imr = isle.GetComponent<MeshRenderer>();
                imr.sharedMaterial = rockMat;
                imr.shadowCastingMode = ShadowCastingMode.Off;
                imr.receiveShadows = false;

                // 岛下倒锥（岩根）
                var rootSpike = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                rootSpike.name = "M13_IsleRoot";
                Object.DestroyImmediate(rootSpike.GetComponent<Collider>());
                rootSpike.transform.SetParent(group.transform, false);
                rootSpike.transform.localPosition = new Vector3(sp.x, sp.y - 4.2f * sp.s, sp.z);
                rootSpike.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                rootSpike.transform.localScale = new Vector3(3.4f * sp.s, 4.6f * sp.s, 3.4f * sp.s);
                var rmr = rootSpike.GetComponent<MeshRenderer>();
                rmr.sharedMaterial = rockMat;
                rmr.shadowCastingMode = ShadowCastingMode.Off;
                rmr.receiveShadows = false;

                // 岛顶城影（几个方块）
                int blocks = 2 + Mathf.Abs(seed) % 3;
                var blk = new System.Random(seed);
                for (int b = 0; b < blocks; b++)
                {
                    float bx = sp.x + ((float)blk.NextDouble() - 0.5f) * 14f * sp.s;
                    float bz = sp.z + ((float)blk.NextDouble() - 0.5f) * 10f * sp.s;
                    float bh = (1.4f + (float)blk.NextDouble() * 3.2f) * sp.s;
                    var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    cube.name = "M13_IsleCity";
                    Object.DestroyImmediate(cube.GetComponent<Collider>());
                    cube.transform.SetParent(group.transform, false);
                    cube.transform.localPosition = new Vector3(bx, sp.y + 1.0f * sp.s + bh * 0.5f, bz);
                    cube.transform.localRotation = Quaternion.Euler(0f, (float)blk.NextDouble() * 90f, 0f);
                    cube.transform.localScale = new Vector3((1.6f + (float)blk.NextDouble() * 2.2f) * sp.s, bh, (1.6f + (float)blk.NextDouble() * 2.0f) * sp.s);
                    var cmr = cube.GetComponent<MeshRenderer>();
                    cmr.sharedMaterial = bldMat;
                    cmr.shadowCastingMode = ShadowCastingMode.Off;
                    cmr.receiveShadows = false;
                }
            }
            return group;
        }

        // ---------------- 网格与材质 ----------------

        /// <summary>
        /// 把云海材质设成"普通 alpha 混合"而不是加法混合，并统一压低不透明度。
        /// 【为什么】加法混合会把云的亮部叠成发光球（实测近层有 1353 个高亮像素）。
        /// 详见 BuildBackdrop 里云海那一段的注释。
        /// </summary>
        private static void SetCloudAlpha(Material mat, float alpha)
        {
            if (mat == null) return;
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            var c = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
            mat.SetColor("_Color", new Color(c.r, c.g, c.b, alpha));
            mat.renderQueue = 3000;
            EditorUtility.SetDirty(mat);
        }

        private static GameObject MakeQuad(string name, Transform parent, float w, float h, Vector3 localPos, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = new Vector3(w, h, 1f);
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        /// <summary>
        /// 程序化圆柱面（开口、无底无顶）：半径 r、高 h、seg 段，UV 的 u 绕一圈（水平无缝）、v 从底 0 到顶 1。
        /// mesh 必须落成资产，否则存进预制体的引用会丢。
        /// </summary>
        private static GameObject MakeRing(string name, Transform parent, float radius, float height, int seg, string prefabName, Material mat)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);

            int n = seg + 1;
            var verts = new Vector3[n * 2];
            var uvs = new Vector2[n * 2];
            var tris = new int[seg * 6];
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                float x = Mathf.Sin(a) * radius;
                float z = Mathf.Cos(a) * radius;
                float u = i / (float)seg;
                verts[i * 2] = new Vector3(x, -height * 0.5f, z);
                verts[i * 2 + 1] = new Vector3(x, height * 0.5f, z);
                uvs[i * 2] = new Vector2(u, 0f);
                uvs[i * 2 + 1] = new Vector2(u, 1f);
            }
            int t = 0;
            for (int i = 0; i < seg; i++)
            {
                int b0 = i * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                tris[t++] = b0; tris[t++] = b1; tris[t++] = t0;
                tris[t++] = t0; tris[t++] = b1; tris[t++] = t1;
            }

            string meshPath = $"{MatDir}/{prefabName}_Ring_Mesh.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (mesh == null)
            {
                mesh = new Mesh { name = $"{prefabName}_Ring_Mesh" };
                AssetDatabase.CreateAsset(mesh, meshPath);
            }
            mesh.Clear();
            mesh.name = $"{prefabName}_Ring_Mesh";
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);

            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }


        private static StageBackdrop.FollowLayer MakeFollowLayer(string label, Transform t, float fx, float fy, bool face, Vector3 camOffset)
            => new StageBackdrop.FollowLayer
            {
                label = label,
                target = t,
                followX = fx,
                followY = fy,
                faceCamera = face,
                cameraSpaceOffset = camOffset,
            };

        /// <summary>远景层材质：走自写的 SuperSmashLike/StageBackdrop（Unlit、Cull Off、Fog Off）</summary>
        private static Material MakeBackdropLayerMat(string matName, Texture2D tex, bool transparent, bool tileX, Color? tint = null)
        {
            var shader = Shader.Find("SuperSmashLike/StageBackdrop");
            if (shader == null) shader = Shader.Find("Unlit/Transparent");
            var mat = new Material(shader) { name = matName };
            // 【M16 修正·关键 bug】没有贴图时 `tex2D(_MainTex, uv)` 返回**白色**，
            //   再乘 _Color → 得到一块纯亮色。表现就是远处的"浮空岛"变成一颗颗发光的蓝球
            //   （验收渲染里那些亮斑）。这里在没有贴图时塞一张 1x1 白图，
            //   让最终颜色精确等于 _Color 的剪影色。
            mat.SetTexture("_MainTex", tex != null ? tex : EnsureWhitePixel());
            mat.SetColor("_Color", tint ?? Color.white);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)(transparent ? UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha : UnityEngine.Rendering.BlendMode.Zero));
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", transparent ? 0f : 1f);
            if (!transparent && mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            mat.renderQueue = transparent ? 3000 : 2000;
            if (tileX) mat.SetTextureScale("_MainTex", new Vector2(2f, 1f));
            return SaveMaterialAsset(mat, $"{MatDir}/{matName}.mat");
        }

        /// <summary>
        /// 1x1 纯白贴图（落到资产，供"只要纯色剪影"的材质使用）。
        /// 原因见 MakeBackdropLayerMat：StageBackdrop shader 会 `tex2D * _Color`，
        /// _MainTex 为空时 tex2D 返回白色，颜色会变成过曝的亮块。
        /// </summary>
        private static Texture2D EnsureWhitePixel()
        {
            string path = $"{MatDir}/M13_White1x1.asset";
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (t != null) return t;
            t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { name = "M13_White1x1" };
            t.SetPixel(0, 0, Color.white);
            t.Apply();
            AssetDatabase.CreateAsset(t, path);
            return t;
        }

        private static Material MakeGroundMat(string prefabName, StageTheme theme, float tileX = 24f, float tileY = 24f)
        {
            var mat = new Material(Shader.Find("Standard")) { name = $"{prefabName}_Ground_Mat" };
            mat.SetTexture("_MainTex", EnsureGroundTexture(prefabName, theme));
            // 【2026-11-28 方案C】tiling 不再写死 24×24：透视大平面（350×170 世界单位）下
            //   固定 24 次重复 = 每个 tile 覆盖 14×7 单位，近端被透视放大后一块贴图糊满屏幕底部
            //   （实测 Forest/Colosseum 画面最下方是一条均匀色带）。改由调用方按世界尺寸给重复次数，
            //   保证 tile 的世界边长恒定。
            mat.SetTextureScale("_MainTex", new Vector2(tileX, tileY));
            mat.SetColor("_Color", theme.groundColor);
            mat.SetFloat("_Glossiness", 0.08f);
            mat.SetFloat("_Metallic", 0f);
            // 【2026-11-28 方案C·修正】Standard shader **没有** `_Cull` 这个 float 属性
            //   （双面渲染是它的 `_CullMode` 枚举，且要靠改 shader keyword 才生效）。
            //   原来直接 SetFloat("_Cull", 0) 会每次刷一条
            //   「Material 'xxx_Ground_Mat' with Shader 'Standard' doesn't have a float or range property '_Cull'」。
            //   地面是 Quad，**透视相机永远在它上方**，本来就看不到背面，
            //   所以不需要双面 —— 删掉这行，噪声也一起消失。
            return SaveMaterialAsset(mat, $"{MatDir}/{prefabName}_Ground_Mat.mat");
        }

        /// <summary>天空盒材质（Skybox/Procedural）：贴在 StageAtmosphere 上，运行时替换 RenderSettings.skybox</summary>
        private static Material MakeSkyboxMat(string prefabName, StageTheme theme)
        {
            var shader = Shader.Find("Skybox/Procedural");
            if (shader == null) return null;
            var mat = new Material(shader) { name = $"{prefabName}_Skybox_Mat" };
            mat.SetColor("_SkyTint", theme.skyTint);
            mat.SetColor("_GroundColor", theme.groundColor);
            mat.SetFloat("_AtmosphereThickness", theme.skyAtmosphere);
            mat.SetFloat("_Exposure", theme.skyExposure);
            mat.SetFloat("_SunSize", 0.045f);
            mat.SetFloat("_SunSizeConvergence", 5f);
            return SaveMaterialAsset(mat, $"{MatDir}/{prefabName}_Skybox_Mat.mat");
        }

        private static Material SaveMaterialAsset(Material mat, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.shader = mat.shader;
                existing.CopyPropertiesFromMaterial(mat);
                existing.renderQueue = mat.renderQueue;
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(mat);
                return existing;
            }
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // ---------------- 程序化贴图（缓存到 Assets/_Game/Art/StageUI，全部幂等）----------------

        private static int SeedOf(string s)
        {
            int h = 17;
            foreach (char c in s) h = h * 31 + c;
            return h & 0x7fffffff;
        }

        private static Texture2D WriteTexture(string path, Color[] px, int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.SetPixels(px);
            t.Apply();
            File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Default;
                imp.mipmapEnabled = false;
                imp.wrapMode = TextureWrapMode.Repeat;
                imp.alphaIsTransparency = true;
                imp.maxTextureSize = 2048;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>可无缝平铺的一维循环噪声（u 方向周期 1），用于剪影高度</summary>
        private static float[] CyclicNoise(int n, int cells, System.Random rnd, int octaves)
        {
            var outp = new float[n];
            float amp = 1f, freq = cells, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                int c = Mathf.Max(2, Mathf.RoundToInt(freq));
                var rv = new float[c];
                for (int i = 0; i < c; i++) rv[i] = (float)rnd.NextDouble();
                for (int x = 0; x < n; x++)
                {
                    float t = x / (float)n * c;
                    int i0 = Mathf.FloorToInt(t) % c;
                    int i1 = (i0 + 1) % c;
                    float f = t - Mathf.Floor(t);
                    f = f * f * (3f - 2f * f);
                    outp[x] += Mathf.Lerp(rv[i0], rv[i1], f) * amp;
                }
                norm += amp;
                amp *= 0.5f;
                freq *= 2.1f;
            }
            for (int x = 0; x < n; x++) outp[x] /= norm;
            return outp;
        }

        /// <summary>可无缝平铺的二维循环噪声（两个方向周期都是 1），用于地面/云</summary>
        private static float[] CyclicNoise2D(int size, int cells, System.Random rnd, int octaves)
        {
            var outp = new float[size * size];
            float amp = 1f, freq = cells, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                int c = Mathf.Max(2, Mathf.RoundToInt(freq));
                var rv = new float[c * c];
                for (int i = 0; i < rv.Length; i++) rv[i] = (float)rnd.NextDouble();
                for (int y = 0; y < size; y++)
                {
                    float ty = y / (float)size * c;
                    int iy0 = Mathf.FloorToInt(ty) % c;
                    int iy1 = (iy0 + 1) % c;
                    float fy = ty - Mathf.Floor(ty);
                    fy = fy * fy * (3f - 2f * fy);
                    for (int x = 0; x < size; x++)
                    {
                        float tx = x / (float)size * c;
                        int ix0 = Mathf.FloorToInt(tx) % c;
                        int ix1 = (ix0 + 1) % c;
                        float fx = tx - Mathf.Floor(tx);
                        fx = fx * fx * (3f - 2f * fx);
                        float v = Mathf.Lerp(Mathf.Lerp(rv[iy0 * c + ix0], rv[iy0 * c + ix1], fx),
                                             Mathf.Lerp(rv[iy1 * c + ix0], rv[iy1 * c + ix1], fx), fy);
                        outp[y * size + x] += v * amp;
                    }
                }
                norm += amp;
                amp *= 0.5f;
                freq *= 2.1f;
            }
            for (int i = 0; i < outp.Length; i++) outp[i] /= norm;
            return outp;
        }

        /// <summary>
        /// 贴图缓存版本号。
        /// 【为什么需要】EnsureXxxTexture 为了幂等写成"存在就复用"，但调色板改了以后
        /// 旧贴图会被一直沿用 → 改了主题色、重跑向导、画面却毫无变化（本轮实际踩到）。
        /// 改调色时把这里 +1，下次 Run 就会删掉旧图重新生成。
        /// </summary>
        // 【M18-A1】11 → 12：新增地平线雾带、天穹底部色带需要重建（否则旧贴图缓存会被复用，
        //   雾带的颜色与天穹地平线对不上，接缝压不住）。
        // 【2026-11-28 方案C】12 → 13：Dungeon 主题整体提亮（skyTop/skyBottom/haze/silhouette/
        //   groundColor 全改），旧天穹/地面贴图必须重建，否则透视下仍是那张近黑的图。
        //   13 → 14：Colosseum 去饱和 + Tower 提亮（天空色板全改）。
        //   14 → 15：天空舞台（noGround）的天穹底部色带改为向雾色靠（不再用地面色），
        //   否则 Arena/Tower 下半屏是一整片"紫色的地"。
        //   15 → 16：天空舞台色带改为明显压暗（×0.72），拉开与地平线的明度阶梯。
        //   16 → 17：天空舞台贴图底带新增"云海"层叠（22 团软边云），
        //   否则 Arena/Tower 下半屏只是一条平滑色带，读不出任何结构。
        //   17 → 18：云海压暗减量（14 团、云色×0.62、单团混合 0.20），
        //   第一版糊成一片白。
        private const int TextureCacheVersion = 22;   // 22: 云海色调改为从底带派生（不再用 cloudColor），亮块压到不超地平线

        private static void InvalidateTextureCacheIfNeeded() => InvalidateTextureCache(false);

        /// <summary>force=true 时无视版本标记，一定重画贴图（改了调色板 <see cref="TextureCacheVersion"/> 忘 bump 时用）。</summary>
        private static void InvalidateTextureCache(bool force)
        {
            const string marker = "Assets/_Game/Art/StageUI/.m13_texcache_version";
            int known = 0;
            if (System.IO.File.Exists(marker))
                int.TryParse(System.IO.File.ReadAllText(marker), out known);
            if (!force && known == TextureCacheVersion) return;

            string[] prefixes = { "M13_Sky_", "M13_Ring_", "M13_Cloud_", "M13_Ground_", "M13_Pattern_" };
            foreach (var p in prefixes)
            {
                var guids = AssetDatabase.FindAssets(System.IO.Path.GetFileNameWithoutExtension(p), new[] { ThumbDir });
                foreach (var g in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(g);
                    if (!path.StartsWith(ThumbDir)) continue;
                    AssetDatabase.DeleteAsset(path);
                }
            }
            System.IO.File.WriteAllText(marker, TextureCacheVersion.ToString());
            AssetDatabase.Refresh();
            Debug.Log($"[StageVisual] 贴图缓存失效并重建（版本 {known} -> {TextureCacheVersion}）");
        }

        private static Texture2D EnsureSkyTexture(string prefabName, StageTheme theme)
        {
            string path = $"{ThumbDir}/M13_Sky_{prefabName}.png";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null) return tex;

            var px = new Color[SkyTex * SkyTex];
            var rnd = new System.Random(SeedOf(prefabName) + 17);
            float sunX = 0.26f + (float)rnd.NextDouble() * 0.48f;
            float sunY = 0f;   // 见下方：太阳必须落在"画面真正能看到的那条天带"里

            // ---- 天际线（只给不用 360° 环的舞台烘焙进天穹贴图）----
            // 【为什么烘焙】noRing 的舞台（浮空竞技场）没有剪影环，
            //   若天穹只是纯渐变，画面就是一整片蓝、没有纵深。
            //   在贴图底部直接画一条"远山 + 浮岛尖顶"的天际线，
            //   它在贴图上就带 alpha 明暗，不依赖任何额外几何体，永远不会露边。
            bool bakeSkyline = theme.noRing;
            var ridge = bakeSkyline ? CyclicNoise(SkyTex, 7, rnd, 3) : null;
            var ridgeFine = bakeSkyline ? CyclicNoise(SkyTex, 40, rnd, 2) : null;

            // 【M16·关键修正：天穹下半部要直接画成"远处地面"】
            //   实测数据：相机压到 bounds 下沿时，屏幕下半部里
            //   M13_GroundSlab 只覆盖到 z=26，再往前（z 26→300）没有任何几何体，
            //   于是那片区域露出天空盒的 _GroundColor（浅绿），与地面贴图不接 → 一条硬线。
            //   正确做法：天穹贴图的最底部不要画"雾"，直接画**与地面同色系的地面**，
            //   让"近处地面贴图 → 天穹里的远地面"颜色连续，界线就消失了。
            //   用 groundColor 由近到远略微向 haze 混合，模拟空气透视。
            float groundBandTop = theme.noRing ? 0.34f : 0.42f;

            // 【2026-11-28 方案C】天空舞台（noGround）下半屏没有 3D 地面来接这条色带，
            //   背板的色带会直接占据整个下半屏。
            //   踩坑：第一版用 Lerp(haze, skyBottom, 0.35)，结果 Tower 的 skyBottom/haze
            //   都是紫色，色带几乎等于天空色 → 地平线被抹平，下半屏糊成一整块"紫色的地"。
            //   正解：天空舞台的色带必须比地平线**明显更暗**，形成
            //   "天顶暗 → 地平线亮 → 云海底更暗"的明度阶梯，亮云板才有对比可依托。
            Color bandBase = theme.noGround
                ? Color.Lerp(theme.haze, theme.skyBottom, 0.60f) * 0.55f
                : theme.groundColor;

            // 【2026-11-28 方案C】太阳必须落在"背板上真正能被相机看到的那条天带"里。
            //   背板做得很大（538×370），画面里只用到地平线以上约 0.13 个贴图高度；
            //   原来的 sunY = 0.68~0.82 全在画面之外，等于白算。
            sunY = groundBandTop + 0.040f + (float)rnd.NextDouble() * 0.055f;

            // 【2026-11-28 方案C】天空舞台的"云海"：在贴图底部色带里层叠柔和云团。
            //   【为什么需要】noGround 舞台下半屏没有 3D 地面，只有一条平滑色带时，
            //   整块区域读不出任何东西（Tower 实测就是"一整片紫色的地"）。
            //   在贴图里直接画云团最省事：不依赖几何体、不会露边、随背板一起对齐。
            //   越靠下（越近）云团越大越亮；越靠上越淡，形成云海纵深。
            int puffCount = theme.noGround ? 20 : 0;
            var puffU = new float[puffCount];
            var puffV = new float[puffCount];
            var puffR = new float[puffCount];
            var puffB = new float[puffCount];
            var rndPuff = new System.Random(SeedOf(prefabName) + 707);
            for (int i = 0; i < puffCount; i++)
            {
                puffU[i] = (float)rndPuff.NextDouble();
                float tv = 0.01f + 0.32f * Mathf.Pow((float)rndPuff.NextDouble(), 0.65f);
                puffV[i] = tv;
                float near01 = Mathf.Clamp01(1f - tv / 0.34f);   // 1=贴近画面下沿
                puffR[i] = Mathf.Lerp(0.07f, 0.30f, near01)
                           * Mathf.Lerp(0.70f, 1.30f, (float)rndPuff.NextDouble());
                puffB[i] = Mathf.Lerp(0.30f, 1.00f, near01)
                           * Mathf.Lerp(0.70f, 1.20f, (float)rndPuff.NextDouble());
            }
            //   【调色踩坑 1】第一版 puffTint 直接用 cloudColor（近乎纯白）+ 0.55 混合，
            //   22 团叠在一起把下半屏糊成一片白（实测整屏 250+ 亮度）。
            //   【调色踩坑 2】后来压到 cloudColor×0.62 又太暗 —— 云顶比色带只亮一点点，
            //   叠 14 团等于一层"更亮的雾"（Arena 实测下半屏像雾、不像云海）。
            //   正解：云顶要**明显亮于色带**（这里取 ×0.80，向 haze 只混 30% 保住云的冷暖），
            //   同时靠下面的团内阴影（上亮下暗）与分层明暗把"体积"读出来，
            //   而不是靠整体提亮 —— 整体提亮只会糊成一片白。
            //   【2026-11-28 方案C·第十四版】云团色调不能再以 cloudColor 为基准。
            //   逐像素实测（Tower）：贴图底带本身已经是暗紫 44,38,75，而 cloudColor×0.80
            //   是 179,171,204（cloudColor 是"天上白云"的颜色，对下半屏的云海完全不适用），
            //   两团一叠就把下半屏顶到 107,96,155，比地平线 66,56,115 还亮 —— 
            //   观感就是"地平线以下浮着一片发光的雾"。
            //   正解：云海是**地面/远景物**，色调从贴图底带（bandBase）派生，
            //   只允许比底带略微提亮一点点（×1.32），永远不超过地平线亮度。
            var puffTint = Color.Lerp(bandBase, theme.haze, 0.25f) * 1.32f;
            puffTint.a = 1f;

            for (int y = 0; y < SkyTex; y++)
            {
                float v = y / (float)(SkyTex - 1);
                // 【2026-11-28 方案C·天空渐变必须压缩进"可见带"】
                //   背板是故意做大的（要覆盖相机 ±20 / -10~+15 的全行程），实测 538×370 的
                //   大图里画面只看到 v≈0.34~0.46 这一窄条 —— 也就是渐变的最底部。
                //   原来直接拿全图 v 去插值，等于永远只看到 skyBottom（Arena 实测整屏淡蓝发白、
                //   毫无天顶暗调）。改成把"地平线以上 0.13 个贴图高度"铺满整个 skyBottom→skyTop
                //   渐变，可见区域才能读到完整的天色阶梯；更高的部分恒为 skyTop（反正不在画面里）。
                const float skySpan = 0.13f;
                float skyT = Mathf.Clamp01((v - groundBandTop) / skySpan);
                Color band = Color.Lerp(theme.skyBottom, theme.skyTop, Mathf.Pow(skyT, 0.85f));
                for (int x = 0; x < SkyTex; x++)
                {
                    float u = x / (float)(SkyTex - 1);
                    var c = band;
                    // 【2026-11-28 方案C·地平线雾位置修正】原中心 v=0.05（贴图最底部），
                    //   而真正的地平线在 v=groundBandTop(0.34)。雾要压在地平线上，
                    //   才能把"远地面 → 天色"这条接缝抹软。
                    float horizon = Mathf.Exp(-Mathf.Pow((v - groundBandTop) / 0.10f, 2f)) * 0.30f;
                    c = Color.Lerp(c, theme.haze, horizon);
                    // 【2026-11-28 方案C·太阳辉光必须按"天带尺度"算】
                    //   原来 dy 直接用整图 v 差（太阳在 v≈0.40、画面只看到 v 0.34~0.46），
                    //   辉光半径 0.4 v 相当于整条可见天带的 3 倍高 → 在屏幕上被拉成
                    //   一条**贯穿天地面的竖直亮带**（Arena 实测正中那条亮柱就是它）。
                    //   现在把 dy 先除以 skySpan 归一化到"天带"这个尺度（1.0 = 整条天带高），
                    //   再配一个椭圆系数，辉光才是贴在太阳周围的一团柔和光晕。
                    float dx = (u - sunX) * 1.7f;
                    float dy = (v - sunY) / skySpan * 0.85f;
                    float d2 = dx * dx + dy * dy;
                    // 【M16 修正】原来 `Mathf.Exp(-d*d*110f) * 0.95f` 在北向天空上叠出一颗
                    //   又圆又亮的光球（验收图里被浮空岛挡住一半的那团白光就是它，看着像 bug）。
                    //   现在改成"更散、更淡"的日光晕：强度 0.30 → 0.22。
                    float glow = Mathf.Clamp01(theme.sunGlow);
                    if (glow > 0f)
                    {
                        c += theme.haze * (Mathf.Exp(-d2 * 8f) * 0.22f * glow);
                        c = Color.Lerp(c, theme.haze, Mathf.Exp(-d2 * 90f) * 0.20f * glow);
                    }

                    // 【2026-11-28 方案C·天际线位置修正】原来天际线画在 v < 0.045~0.14，
                    //   而下面的"远地面色带"覆盖到 v < groundBandTop(0.34)，于是天际线
                    //   被色带整块盖掉 = 白画。现在天际线改为**紧贴在色带上边界之上**
                    //   形成"地平线后面的一层远山剪影"，这才是它在画面里该出现的位置。
                    if (bakeSkyline && x < ridge.Length && y < ridgeFine.Length && v >= groundBandTop)
                    {
                        float ridgeTop = groundBandTop + 0.012f + 0.048f * ridge[x] + 0.014f * ridgeFine[x];
                        if (v < ridgeTop)
                        {
                            // 上边缘软过渡（远处受空气透视），越靠下越实
                            float t = Mathf.Clamp01((ridgeTop - v) / Mathf.Max(0.004f, ridgeTop - groundBandTop));
                            var rock = Color.Lerp(theme.silhouette * 0.92f, theme.silhouette * 0.58f, t);
                            c = Color.Lerp(c, rock, Mathf.Clamp01(0.18f + 0.72f * t));
                        }
                    }

                    // 【M16·统一处理】把贴图底部 groundBandTop 以下全部画成"远地面"。
                    //   这条对所有舞台（含用环的森林/地牢）都生效：天穹最底部与地面贴图同色，
                    //   相机挪到极限机位、露出天穹底部时，看到的是"远处的地面"而不是天空盒的色块，
                    //   于是不会出现一条横贯屏幕的硬线。
                    if (v < groundBandTop)
                    {
                        float k = Mathf.Clamp01((groundBandTop - v) / groundBandTop);
                        // 空气透视：越靠下（越近）越接近地面色，越靠上越淡
                        var farGround = Color.Lerp(
                            Color.Lerp(bandBase, theme.haze, 0.55f),
                            bandBase, Mathf.Pow(k, 0.45f));
                        c = Color.Lerp(c, farGround, Mathf.Clamp01(k * 1.15f));

                        // 天空舞台：叠云海（椭圆软边，团内上亮下暗，读出体积）
                        for (int i = 0; i < puffCount; i++)
                        {
                            float du = (u - puffU[i]) / (puffR[i] * 2.2f);
                            float dv = (v - puffV[i]) / puffR[i];
                            float dd = du * du + dv * dv;
                            if (dd >= 1f) continue;
                            float soft = 1f - dd;
                            soft *= soft;
                            // 【2026-11-28 方案C·云团体积】此前整团同色平涂，14 团叠在一起
                            //   只是一层更亮的雾（Arena 实测下半屏"像雾不像云海"）。
                            //   云是被上方照亮的：团的上半（dv>0）提亮、下半（dv<0）压暗，
                            //   同一个 tint 靠明度差就能读出一层层的云顶与云底。
                            float shade = Mathf.Clamp(dv, -1f, 1f) * 0.38f;
                            var puffShaded = puffTint * (1f + shade);
                            puffShaded.a = 1f;
                            c = Color.Lerp(c, puffShaded, soft * 0.24f * puffB[i]);
                        }
                    }

                    c.a = 1f;
                    px[y * SkyTex + x] = c;
                }
            }
            return WriteTexture(path, px, SkyTex, SkyTex);
        }

        private static int RingStyle(string prefabName)
        {
            if (prefabName == "BattleArena") return 0;     // 城影 / 浮空平台
            if (prefabName == "Stage_Forest") return 1;    // 树线
            if (prefabName == "Stage_Dungeon") return 2;   // 岩柱
            if (prefabName == "Stage_Tower") return 3;     // 高塔尖刺
            return 4;                                      // 山脊
        }

        /// <summary>
        /// 剪影环贴图（水平无缝）。纹理 v 与环的世界 y 是线性对应的：
        /// v=0 在环底(RingCenterY-RingHeight/2)、v=1 在环顶；剪影地平线放在
        /// groundTopY-RingBaseDrop 对应的 v 上——见 BuildBackdrop 上方的设计要点。
        /// v 低于地平线：不透明的“远景地面”，从 groundColor 渐变到 haze；
        /// 地平线以上：剪影（越往上越淡进 haze），再往上全透明（透出天穹）。
        /// </summary>
        private static Texture2D EnsureRingTexture(string prefabName, StageTheme theme)
        {
            string path = $"{ThumbDir}/M13_Ring_{prefabName}.png";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null) return tex;

            int W = RingTexW, H = RingTexH;
            float yBase = theme.groundTopY - RingBaseDrop;
            float vBase = Mathf.Clamp01((yBase - (RingCenterY - RingHeight * 0.5f)) / RingHeight);
            var px = new Color[W * H];
            var rnd = new System.Random(SeedOf(prefabName) + 7);

            for (int y = 0; y < H; y++)
            {
                float v = y / (float)(H - 1);
                float t = vBase <= 0.0001f ? 1f : Mathf.Clamp01(v / vBase);
                Color ground = Color.Lerp(theme.groundColor, theme.haze, Mathf.Pow(t, 0.65f));
                bool opaque = v < vBase;
                for (int x = 0; x < W; x++)
                    px[y * W + x] = opaque ? new Color(ground.r, ground.g, ground.b, 1f) : new Color(0f, 0f, 0f, 0f);
            }

            var low = CyclicNoise(W, 6, rnd, 3);
            var mid = CyclicNoise(W, 26, rnd, 2);
            var hi = CyclicNoise(W, 170, rnd, 1);
            int style = RingStyle(prefabName);
            int y0 = Mathf.RoundToInt(vBase * (H - 1));
            for (int x = 0; x < W; x++)
            {
                float h;
                switch (style)
                {
                    case 0:
                        h = 0.014f + 0.058f * Mathf.Floor(low[x] * 6f) / 6f + 0.014f * hi[x];
                        break;
                    case 1:
                        h = 0.012f + 0.030f * low[x] + 0.030f * hi[x];
                        break;
                    case 2:
                        h = 0.012f + (mid[x] > 0.44f ? 0.080f * mid[x] : 0.022f * hi[x]);
                        break;
                    case 3:
                        h = 0.014f + 0.080f * Mathf.Pow(hi[x], 2f) + 0.022f * low[x];
                        break;
                    default:
                        h = 0.014f + 0.048f * low[x] + 0.012f * hi[x];
                        break;
                }
                int y1 = Mathf.Clamp(Mathf.RoundToInt((vBase + h) * (H - 1)), 0, H - 1);
                for (int y = y0; y <= y1; y++)
                {
                    float tt = (y1 - y0) <= 0 ? 0f : (y - y0) / (float)(y1 - y0);
                    Color c = Color.Lerp(theme.silhouette, theme.haze, Mathf.Pow(tt, 1.6f) * 0.85f);
                    c.a = 1f;
                    px[y * W + x] = c;
                }
            }
            return WriteTexture(path, px, W, H);
        }

        private static Texture2D EnsureCloudTexture(string prefabName, StageTheme theme)
        {
            string path = $"{ThumbDir}/M13_Cloud_{prefabName}.png";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null) return tex;

            int W = CloudTexW, H = CloudTexH;
            var px = new Color[W * H];
            var rnd = new System.Random(SeedOf(prefabName) + 5);
            var n1 = CyclicNoise(W, 9, rnd, 3);
            var n2 = CyclicNoise(W, 31, rnd, 2);
            var vn = CyclicNoise(H, 6, rnd, 2);
            for (int y = 0; y < H; y++)
            {
                float v = y / (float)(H - 1);
                float band = Mathf.Sin(v * Mathf.PI);
                for (int x = 0; x < W; x++)
                {
                    float d = (n1[x] * 0.55f + n2[x] * 0.45f) * (0.55f + 0.45f * vn[y]);
                    float a = Mathf.Clamp01((d - 0.42f) * 3.6f) * band;
                    var c = theme.cloudColor;
                    px[y * W + x] = new Color(c.r, c.g, c.b, a);
                }
            }
            return WriteTexture(path, px, W, H);
        }

        private static Texture2D EnsureGroundTexture(string prefabName, StageTheme theme)
        {
            string path = $"{ThumbDir}/M13_Ground_{prefabName}.png";
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex != null) return tex;

            int S = GroundTex;
            var rnd = new System.Random(SeedOf(prefabName) + 91);
            var n = CyclicNoise2D(S, 8, rnd, 4);
            var speck = CyclicNoise2D(S, 48, rnd, 1);
            var px = new Color[S * S];
            for (int i = 0; i < px.Length; i++)
            {
                float v = 0.72f + 0.5f * n[i] + 0.16f * (speck[i] - 0.5f);
                var c = theme.groundColor * v;
                c.a = 1f;
                px[i] = c;
            }
            return WriteTexture(path, px, S, S);
        }

        #endregion

        #region 验证渲染（四角极限机位 + 默认机位）

        private const string VerifyDir = "Assets/_Game/Art/StageVerify";
        private const int VerifyLayer = 31;   // TagManager 里 8..31 未命名，用 31 屏蔽场景其它物件

        [MenuItem("SuperSmashLike/42. Verify Stage Backdrop (M13)", false, 42)]
        public static void Verify() => RunVerify();

        [MenuItem("SuperSmashLike/43. Setup + Verify Stage Backdrop (M13)", false, 43)]
        public static void RunAll()
        {
            Run();
            RunVerify();
        }

        /// <summary>
        /// 5 张主舞台 x 5 机位（StageData.cameraBounds 四角 + 默认）渲染 960x540 PNG。
        /// 机位与朝向完全复刻 CameraManager.LateUpdate（**2026-11-28 方案C：透视 + 推拉**）：
        ///   focus = clamp(center + (0, focusHeight, 0), bounds)
        ///   pos   = focus + (Euler(cameraPitch,0,0) * Vector3.back) * maxDistance
        ///   LookAt(focus)
        /// 距离取 maxDistance（最远 = 视野最广 = 最坏覆盖情况），与旧版"取 maxZoom"同一思路。
        /// 【2026-11-28 补】原只验证 3 张（Arena/Forest/Dungeon），Colosseum 与 Tower 漏在外面
        ///   导致它们的布景池为空却一直没被发现（验证图都没有）。现在五张全验。
        /// </summary>
        public static void RunVerify()
        {
            EnsureDir(VerifyDir);
            VerifyStage("BattleArena", ArenaTheme());
            VerifyStage("Stage_Colosseum", ColosseumTheme());
            VerifyStage("Stage_Tower", TowerTheme());
            VerifyStage("Stage_Forest", ForestTheme());
            VerifyStage("Stage_Dungeon", DungeonTheme());
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[StageVisual] 验证渲染完成 -> {VerifyDir}");
        }

        private static string ShortName(string prefabName)
            => prefabName == "BattleArena" ? "Arena" : prefabName.Replace("Stage_", "");

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }

        private static void VerifyStage(string prefabName, StageTheme theme)
        {
            string prefabPath = $"{StageDir}/{prefabName}.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[StageVisual] 验证失败，舞台预制体缺失：{prefabPath}");
                return;
            }

            // 机位范围直接读 StageData，保证“合法机位”与游戏一致，而不是我猜的
            Vector2 bmin = new Vector2(-20f, -10f), bmax = new Vector2(20f, 15f);
            var sd = AssetDatabase.LoadAssetAtPath<ScriptableObject>(StageSoDir(prefabName));
            if (sd != null)
            {
                var so = new SerializedObject(sd);
                var pmin = so.FindProperty("cameraBoundsMin");
                var pmax = so.FindProperty("cameraBoundsMax");
                if (pmin != null) bmin = pmin.vector2Value;
                if (pmax != null) bmax = pmax.vector2Value;
            }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            inst.transform.position = Vector3.zero;
            inst.transform.rotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;
            SetLayerRecursive(inst, VerifyLayer);
            foreach (var bd in inst.GetComponentsInChildren<StageBackdrop>(true)) bd.ApplyNow();

            // 运行时氛围（环境光/雾/天空盒）直接调预制体里的 StageAtmosphere，走的就是运行时同一条路径
            var oldSkybox = RenderSettings.skybox;
            var oldAmbientMode = RenderSettings.ambientMode;
            var oldAmbient = RenderSettings.ambientLight;
            var oldFog = RenderSettings.fog;
            var oldFogColor = RenderSettings.fogColor;
            var oldFogDensity = RenderSettings.fogDensity;
            foreach (var atmo in inst.GetComponentsInChildren<StageAtmosphere>(true)) atmo.Apply();

            var camGo = new GameObject("M13_VerifyCam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            // 【2026-11-28 方案C】透视：与 CameraManager 同一套参数（FOV / 俯角）
            cam.orthographic = false;
            cam.fieldOfView = CamFov;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = theme.fogColor;
            cam.cullingMask = 1 << VerifyLayer;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 1000f;
            cam.aspect = 16f / 9f;

            const int W = 960, H = 540;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;

            string shortName = ShortName(prefabName);
            var spots = new (string tag, float x, float y)[]
            {
                ("BL", bmin.x, bmin.y),
                ("BR", bmax.x, bmin.y),
                ("TL", bmin.x, bmax.y),
                ("TR", bmax.x, bmax.y),
                ("Default", (bmin.x + bmax.x) * 0.5f, (bmin.y + bmax.y) * 0.5f),
            };

            // 相机朝向由俯角决定：back = Euler(cameraPitch,0,0) * Vector3.back
            Quaternion viewRot = Quaternion.Euler(CamPitch, 0f, 0f);
            Vector3 back = viewRot * Vector3.back;

            foreach (var spot in spots)
            {
                // 【2026-11-28 方案C】复刻 CameraManager：注视点夹在 bounds 内，
                //   机位 = 注视点沿 -forward 退 maxDistance（最远 = 视野最广 = 最坏覆盖）。
                Vector3 focus = new Vector3(spot.x, spot.y + 0.5f, 0f);
                focus.x = Mathf.Clamp(focus.x, bmin.x, bmax.x);
                focus.y = Mathf.Clamp(focus.y, bmin.y, bmax.y);
                cam.transform.position = focus + back * CamMaxDistance;
                cam.transform.LookAt(focus, Vector3.up);

                // 【M16 修正·关键 bug】远景层必须在**相机就位之后**才对齐。
                //   原来 ApplyNow() 写在创建相机之前 → 它用的是 FindObjectOfType<CameraManager>()
                //   或 Camera.main（BattleTest 场景里的主相机），对齐到的是错误的位置；
                //   而且 5 个机位共用那一次对齐结果 → 所有机位构图一样、改天穹尺寸也看不出变化。
                //   现在每个机位都显式指定 targetCamera 并重新对齐，渲染结果才与运行时一致。
                foreach (var bd in inst.GetComponentsInChildren<StageBackdrop>(true))
                {
                    bd.targetCamera = cam;
                    bd.ApplyNow();
                }

                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = null;

                string png = $"{VerifyDir}/StageVerify_{shortName}_{spot.tag}.png";
                File.WriteAllBytes(png, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(png, ImportAssetOptions.ForceUpdate);
                var imp = AssetImporter.GetAtPath(png) as TextureImporter;
                if (imp != null)
                {
                    imp.textureType = TextureImporterType.Default;
                    imp.mipmapEnabled = false;
                    imp.maxTextureSize = 1024;
                    imp.SaveAndReimport();
                }
            }

            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
            Object.DestroyImmediate(inst);

            RenderSettings.skybox = oldSkybox;
            RenderSettings.ambientMode = oldAmbientMode;
            RenderSettings.ambientLight = oldAmbient;
            RenderSettings.fog = oldFog;
            RenderSettings.fogColor = oldFogColor;
            RenderSettings.fogDensity = oldFogDensity;

            Debug.Log($"[StageVisual] 验证渲染 {prefabName}：5 机位 -> {VerifyDir}/StageVerify_{shortName}_*.png");
        }

        #endregion

        #region 缩略图

        /// <summary>
        /// 把预制体实例化到当前场景 → 用游戏机位相机渲染 → 写 480x270 PNG → 销毁实例。
        /// 【2026-11-28 方案C】机位与 CameraManager 一致：透视 FOV 50 + 俯角 6°，距离取代表值。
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
            // 缩略图也要按运行时跟随规则摆一遍，否则拍出来背景位置不对
            foreach (var bd in inst.GetComponentsInChildren<StageBackdrop>(true)) bd.ApplyNow();

            var camGo = new GameObject("M13_ThumbCam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            // 【2026-11-28 方案C】透视：与 CameraManager 同一套参数
            cam.orthographic = false;
            cam.fieldOfView = CamFov;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = theme.fogColor;
            cam.cullingMask = ~0;

            // 复刻 CameraManager：注视点 = 舞台中心略抬高，机位 = 注视点沿 -forward 退 CamRefDistance
            Vector3 focus = new Vector3(0f, CamFocusY, 0f);
            Quaternion viewRot = Quaternion.Euler(CamPitch, 0f, 0f);
            cam.transform.position = focus + (viewRot * Vector3.back) * CamRefDistance;
            cam.transform.LookAt(focus, Vector3.up);

            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            cam.targetTexture = rt;

            var oldAmbientMode = RenderSettings.ambientMode;
            var oldAmbientLight = RenderSettings.ambientLight;
            var oldFog = RenderSettings.fog;
            var oldFogColor = RenderSettings.fogColor;
            var oldFogDensity = RenderSettings.fogDensity;
            var oldSkybox = RenderSettings.skybox;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = theme.ambient;
            // 走运行时同一条氛围路径（环境光 / 雾 / 天空盒），缩略图才和游戏里一致
            foreach (var atmo in inst.GetComponentsInChildren<StageAtmosphere>(true)) atmo.Apply();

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
            RenderSettings.fog = oldFog;
            RenderSettings.fogColor = oldFogColor;
            RenderSettings.fogDensity = oldFogDensity;
            RenderSettings.skybox = oldSkybox;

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
