using System.IO;
using System.Reflection;
using System.Text;
using SuperSmashLike.Competition;
using SuperSmashLike.UI;
using UnityEditor;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================================
// M23StoryPlayerPreviewWizard.cs —— 玩家说话人（R3）的离线实拍
// ----------------------------------------------------------------------------
// 【为什么还要单独拍】
//   M23 的自动验证只能证明"isPlayer 标记存在、解析函数返回了对的名字"，
//   证明不了"头像真的跑到右边去了、名牌真的换了色"。
//   这两件事是纯视觉结论，必须看图。
//
// 【做法】沿用 M20StoryPreviewWizard 的离线技法（已在 M20 验证过）：
//   编辑期 new StoryPanel → 反射调 Awake 建页 → 反射 EnterLines/NextLine 走到目标行
//   → 反射 RevealAll 把打字机拉满 → Canvas 切 ScreenSpaceCamera → RT 渲染 → PNG。
//
// 【M23 新增的两张图】
//   图1 NPC 说话（头像在左、金色名牌）—— 对照组
//   图2 玩家说话（头像在右、蓝青名牌）—— 本次修改的结论
//   两张必须来自**同一段剧情**，否则看不出"左右"这一维度的差别。
//
// 使用：菜单 SuperSmashLike/53. Render M23 Player Speaker
//   输出：Assets/_Game/Art/StoryPreview/M23_01_NPC左侧.png / M23_02_玩家右侧.png
// ============================================================================
namespace SuperSmashLike.EditorTools
{
    public static class M23StoryPlayerPreviewWizard
    {
        private const string OutDir = "Assets/_Game/Art/StoryPreview";

        [MenuItem("SuperSmashLike/53. Render M23 Player Speaker", false, 53)]
        public static void Run()
        {
            if (!AssetDatabase.IsValidFolder(OutDir))
                AssetDatabase.CreateFolder("Assets/_Game/Art", "StoryPreview");

            var sb = new StringBuilder();
            sb.AppendLine("[M23Story] ===== 玩家说话人实拍 =====");

            // 用冒险第一关的入场演出：它有 NPC（铁匠）也有玩家台词
            const string beatId = "arcade_r1a";

            // 【关键·编辑模式没有 GameManager】PlayerFighter() 会返回 null，
            //   玩家头像退化成"首字占位"、名字退化成「你」—— 那不是真实运行效果。
            //   这里临时装一个"玩家已选剑士"的上下文，拍完再还原。
            var restore = InstallFakeSelection("FD_Knight");

            try
            {
                sb.AppendLine(Shot(beatId, "M23_01_NPC左侧.png", wantPlayer: false));
                sb.AppendLine(Shot(beatId, "M23_02_玩家右侧.png", wantPlayer: true));
            }
            finally
            {
                restore?.Invoke();
            }

            AssetDatabase.Refresh();
            Debug.Log(sb.ToString());
        }

        /// <summary>
        /// 编辑期伪造"P1 已选某个角色"，让 StoryCatalog.PlayerFighter() 能取到真角色。
        /// 【为什么不用反射写 _selections 数组】GameSettings 的选人存在私有数组里，
        ///   而它本身就是 ScriptableObject —— 直接对资产调公开 setter 会**污染资产**。
        ///   所以这里改为：临时挂一个 GameManager 场景对象（Instance 才有值），
        ///   拍完销毁；选人通过公开 API SetSelection 写进内存实例，不写盘。
        /// 【返回】还原动作。
        /// </summary>
        private static System.Action InstallFakeSelection(string assetName)
        {
            // 工程里没有 GameManager 实例时，Instance 为 null，PlayerFighter() 直接返回 null。
            var gmType = typeof(SuperSmashLike.Core.GameManager);
            var existing = SuperSmashLike.Core.GameManager.Instance;

            GameObject host = null;
            SuperSmashLike.Core.GameManager gm = existing;

            if (gm == null)
            {
                host = new GameObject("M23_FakeGameManager");
                gm = host.AddComponent(gmType) as SuperSmashLike.Core.GameManager;

                // AddComponent 在编辑期不跑 Awake → Instance 仍是 null，手工写一次
                var prop = gmType.GetProperty("Instance",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop != null && prop.CanWrite)
                    prop.SetValue(null, gm);

                // 没有 gameSettings 资产时，光有 GameManager 也解析不出角色
                if (gm.gameSettings == null)
                {
                    var gsPath = "Assets/_Game/ScriptableObjects/GameSettings.asset";
                    var gs = AssetDatabase.LoadAssetAtPath<SuperSmashLike.Core.GameSettings>(gsPath);
                    if (gs == null)
                    {
                        // 兜底：找任意一个 GameSettings 资产
                        foreach (var g in AssetDatabase.FindAssets("t:GameSettings"))
                        {
                            gs = AssetDatabase.LoadAssetAtPath<SuperSmashLike.Core.GameSettings>(
                                AssetDatabase.GUIDToAssetPath(g));
                            if (gs != null) break;
                        }
                    }
                    if (gs != null)
                    {
                        var f = gmType.GetField("gameSettings",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        f?.SetValue(gm, gs);
                    }
                }
            }

            var gsRef = gm != null ? gm.gameSettings : null;
            var fdAsset = FindFighter(assetName);

            if (gsRef != null && fdAsset != null)
            {
                gsRef.SetSelection(0, fdAsset);
                Debug.Log($"[M23Story] 已伪装 P1 选人 = {fdAsset.fighterName}");
            }
            else
            {
                Debug.LogWarning($"[M23Story] 伪装选人失败：gameSettings={gsRef != null} fighter={fdAsset != null}");
            }

            return () =>
            {
                if (gsRef != null) gsRef.SetSelection(0, null);

                if (host != null)
                {
                    var prop = gmType.GetProperty("Instance",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (prop != null && prop.CanWrite) prop.SetValue(null, null);
                    Object.DestroyImmediate(host);
                }
            };
        }

        private static SuperSmashLike.Core.FighterData FindFighter(string assetName)
        {
            foreach (var g in AssetDatabase.FindAssets("t:FighterData"))
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                if (Path.GetFileNameWithoutExtension(p) == assetName)
                    return AssetDatabase.LoadAssetAtPath<SuperSmashLike.Core.FighterData>(p);
            }
            return null;
        }

        /// <summary>织入玩家台词后渲染"第一条 NPC 行"或"第一条玩家行"。</summary>
        private static string Shot(string beatId, string file, bool wantPlayer)
        {
            var raw = StoryScript.Find(beatId);
            if (raw == null) return $"{beatId}: 剧本缺失";

            // 【必须走织入】玩家台词是播放期加的，直接取 StoryScript.Find 拿不到
            var beat = ArcadePlayerVoice.Weave(raw, HeroArchetype.Knight, 4);

            // 找出目标行的下标
            int idx = -1;
            for (int i = 0; i < beat.lines.Count; i++)
            {
                var l = beat.lines[i];
                if (l == null) continue;
                bool isPlayer = l.isPlayer;
                bool isNpc = !l.isPlayer && !StoryScript.IsNarration(l.speaker);
                if (wantPlayer && isPlayer) { idx = i; break; }
                if (!wantPlayer && isNpc) { idx = i; break; }
            }
            if (idx < 0) return $"{beatId}: 找不到{(wantPlayer ? "玩家" : "NPC")}行";

            var panel = StoryPanel.Play(beat);
            if (panel == null) return $"{beatId}: 面板未创建";

            try
            {
                // 编辑期 AddComponent 不触发 Awake（没有 [ExecuteAlways]）
                Invoke(panel, "Awake");
                Invoke(panel, "EnterLines");
                for (int i = 0; i < idx; i++) Invoke(panel, "NextLine");
                RevealAll(panel);

                Canvas.ForceUpdateCanvases();
                EditorApplication.QueuePlayerLoopUpdate();
                Canvas.ForceUpdateCanvases();

                var canvas = panel.GetComponentInChildren<Canvas>(true);
                if (canvas == null) return $"{beatId}: 无 Canvas";

                string info = Describe(panel, beat, idx);
                bool ok = Render(canvas, file);
                return $"{beatId}[{idx}] -> {file} : {(ok ? "已输出" : "失败")}\n    {info}";
            }
            finally
            {
                if (panel != null) Object.DestroyImmediate(panel.gameObject);
            }
        }

        // 打印"右/左"这件事在运行时到底是什么值（截图之外的第二重证据）
        private static string Describe(StoryPanel panel, StoryBeat beat, int idx)
        {
            var line = beat.lines[idx];

            var pf = typeof(StoryPanel).GetField("_portraitFrame", BindingFlags.Instance | BindingFlags.NonPublic);
            var frame = pf?.GetValue(panel) as RectTransform;
            var np = typeof(StoryPanel).GetField("_namePlate", BindingFlags.Instance | BindingFlags.NonPublic);
            var plate = np?.GetValue(panel) as RectTransform;
            var st = typeof(StoryPanel).GetField("_speakerText", BindingFlags.Instance | BindingFlags.NonPublic);
            var speaker = st?.GetValue(panel) as TMP_Text;
            var pi = typeof(StoryPanel).GetField("_portraitImage", BindingFlags.Instance | BindingFlags.NonPublic);
            var portrait = pi?.GetValue(panel) as Image;
            var plateImg = plate != null ? plate.GetComponent<Image>() : null;

            string side = frame != null ? (frame.anchoredPosition.x > 0 ? "右" : "左") : "?";
            string plateSide = plate != null ? (plate.anchoredPosition.x > 0 ? "右" : "左") : "?";
            string spName = portrait != null && portrait.sprite != null ? portrait.sprite.name : "无立绘(首字占位)";
            string color = plateImg != null ? ColorUtility.ToHtmlStringRGB(plateImg.color) : "?";

            return $"isPlayer={line.isPlayer} 显示名=「{speaker?.text}」 " +
                   $"头像框={side}(x={(frame != null ? frame.anchoredPosition.x : 0):0}) " +
                   $"名牌={plateSide}(x={(plate != null ? plate.anchoredPosition.x : 0):0}) " +
                   $"名牌色=#{color} 头像={spName}";
        }

        private static void RevealAll(StoryPanel panel)
        {
            var f = typeof(StoryPanel).GetField("_lineText", BindingFlags.Instance | BindingFlags.NonPublic);
            var lenF = typeof(StoryPanel).GetField("_lineLen", BindingFlags.Instance | BindingFlags.NonPublic);
            var text = f?.GetValue(panel) as TMP_Text;
            int len = lenF != null ? (int)lenF.GetValue(panel) : 0;
            if (text != null) text.maxVisibleCharacters = len > 0 ? len : 999;
        }

        private static void Invoke(object target, string method, params object[] args)
        {
            var m = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null) { Debug.LogWarning($"[M23Story] 找不到方法 {method}"); return; }
            m.Invoke(target, args);
        }

        private static bool Render(Canvas canvas, string fileName)
        {
            const int W = 1920, H = 1080;
            const int UILayer = 5;

            var oldMode = canvas.renderMode;
            var oldCam = canvas.worldCamera;
            var oldOrder = canvas.sortingOrder;

            var camGo = new GameObject("M23_StoryCam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 5.4f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.015f, 0.01f, 1f);
            cam.transform.position = new Vector3(0f, 0f, -10f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 30f;
            cam.cullingMask = 1 << UILayer;

            try
            {
                SetLayerRecursive(canvas.gameObject, UILayer);
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 5f;
                canvas.sortingOrder = 5100;

                var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                Canvas.ForceUpdateCanvases();
                cam.Render();

                RenderTexture.active = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = null;

                var root = Directory.GetParent(Application.dataPath)?.FullName;
                string dir = Path.Combine(root ?? ".", OutDir);
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, fileName), tex.EncodeToPNG());

                Object.DestroyImmediate(tex);
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[M23Story] 渲染失败：" + e.Message);
                return false;
            }
            finally
            {
                canvas.renderMode = oldMode;
                canvas.worldCamera = oldCam;
                canvas.sortingOrder = oldOrder;
                Object.DestroyImmediate(camGo);
            }
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }
    }
}
