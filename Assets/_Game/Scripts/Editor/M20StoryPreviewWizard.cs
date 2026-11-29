// ============================================================================
// M20StoryPreviewWizard.cs —— 冒险模式剧情演出：离线实拍预览
// ----------------------------------------------------------------------------
// 【为什么需要】
//   剧情面板是"视觉结论"（CG 有没有出、对话框排版挤不挤、头像框是不是空的），
//   编译通过只能证明能跑，证明不了好看。本向导把三段剧情渲染成 PNG，
//   主人不用进 Play 就能先目视。
//
// 【做法】沿用 M16UIPreviewWizard 已验证的技法：
//   编辑期直接 new GameObject + AddComponent<StoryPanel>()（Awake 里会把整页建好）
//   → 用反射把阶段切到"对话"或停在"CG"
//   → Canvas 临时切 ScreenSpaceCamera，相机 cullingMask = UI 层 → RT 渲染 → 存 PNG
//   → 掉所有临时对象，不落进场景。
//
// 【注意】渲染相机 cullingMask 必须设 UI 层，否则拍出来全黑（M13/M16 都踩过）。
//
// 使用：菜单 SuperSmashLike/47. Render M20 Story Previews
//   或批处理 -executeMethod SuperSmashLike.EditorTools.M20StoryPreviewWizard.Run
// ============================================================================

using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using SuperSmashLike.Competition;
using SuperSmashLike.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace SuperSmashLike.EditorTools
{
    public static class M20StoryPreviewWizard
    {
        private const string OutDir = "Assets/_Game/Art/StoryPreview";

        [MenuItem("SuperSmashLike/47. Render M20 Story Previews", false, 47)]
        public static void Run()
        {
            if (!AssetDatabase.IsValidFolder(OutDir))
                AssetDatabase.CreateFolder("Assets/_Game/Art", "StoryPreview");

            var sb = new StringBuilder();
            sb.AppendLine("[M20Story] ===== 剧情演出预览 =====");

            // ① 序章 CG 阶段
            sb.AppendLine(Shot(StoryScript.IdPrologue, "M20_01_序章CG.png", toLines: false, fullText: false));
            // ② 序章 对话阶段（第一句旁白）
            sb.AppendLine(Shot(StoryScript.IdPrologue, "M20_02_序章旁白.png", toLines: true, fullText: true, lineIndex: 0));
            // ③ 序章 对话阶段（带说话人 + 头像）
            sb.AppendLine(Shot(StoryScript.IdPrologue, "M20_03_序章对话.png", toLines: true, fullText: true, lineIndex: 1));
            // ④ 终章 Boss（灼日基调）
            sb.AppendLine(Shot(StoryScript.IdBoss, "M20_04_终章CG.png", toLines: false, fullText: false));
            // ⑤ 终章 对话
            sb.AppendLine(Shot(StoryScript.IdBoss, "M20_05_终章对话.png", toLines: true, fullText: true, lineIndex: 1));
            // ⑥ 落败（黄昏基调）
            sb.AppendLine(Shot(StoryScript.IdDefeat, "M20_06_落败CG.png", toLines: false, fullText: false));

            AssetDatabase.Refresh();
            Debug.Log(sb.ToString());
        }

        /// <summary>渲染一段剧情的一个状态，返回一行结果说明。</summary>
        private static string Shot(string beatId, string file, bool toLines, bool fullText, int lineIndex = 0)
        {
            var beat = StoryScript.Find(beatId);
            if (beat == null) return $"{beatId}: 剧本缺失，跳过";

            var go = new GameObject("M20_StoryPreview");
            StoryPanel panel = null;
            try
            {
                // StoryPanel.Play 内部会 new GameObject + AddComponent，Awake 里建好整个页面
                panel = StoryPanel.Play(beat);
                if (panel == null) return $"{beatId}: 面板未创建";

                // 【关键】编辑期 AddComponent **不会**触发 Awake
                //   （没有 [ExecuteAlways] 的 MonoBehaviour 在 Edit 模式下不收生命周期回调），
                //   骨架/内容全在 Awake 里构建，因此这里必须反射手动调一次。
                Invoke(panel, "Awake");

                var canvas = panel.GetComponentInChildren<Canvas>(true);
                if (canvas == null) return $"{beatId}: 无 Canvas（Awake 未生效）";

                if (toLines)
                {
                    // 跳过 CG 阶段，直接进对话
                    Invoke(panel, "EnterLines");
                    // 定位到指定行
                    for (int i = 0; i < lineIndex; i++) Invoke(panel, "NextLine");
                    if (fullText) RevealAll(panel);
                }
                else
                {
                    // 【关键·编辑模式没有 Update】CG 的淡入是靠 TickVisual 每帧把
                    //   _cgImage.color 的 alpha 从 0 推到 1。编辑期不跑 Update，
                    //   alpha 会永远停在 0 → 拍出来是一张纯黑图（一开始就是这么误判的）。
                    //   这里直接把"淡入完成"的那一帧手工补上。
                    ForceCgVisible(panel);
                }

                Canvas.ForceUpdateCanvases();
                EditorApplication.QueuePlayerLoopUpdate();
                Canvas.ForceUpdateCanvases();

                string info = Describe(panel, beat, toLines, lineIndex);
                bool ok = Render(canvas, file);
                return $"{beatId} -> {file} : {(ok ? "已输出" : "失败")}\n    {info}";
            }
            finally
            {
                if (panel != null) Object.DestroyImmediate(panel.gameObject);
                else Object.DestroyImmediate(go);
            }
        }

        private static void Invoke(object target, string method, params object[] args)
        {
            var m = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null)
            {
                Debug.LogWarning($"[M20Story] 找不到方法 {method}");
                return;
            }
            m.Invoke(target, args);
        }

        // 把 CG 层的"淡入完成态"直接写上去（编辑期不跑 Update，见调用处注释）
        private static void ForceCgVisible(StoryPanel panel)
        {
            var cgF = typeof(StoryPanel).GetField("_cgImage", BindingFlags.Instance | BindingFlags.NonPublic);
            var img = cgF?.GetValue(panel) as Image;
            if (img != null) img.color = Color.white;

            var holderF = typeof(StoryPanel).GetField("_cgHolder", BindingFlags.Instance | BindingFlags.NonPublic);
            var holder = holderF?.GetValue(panel) as RectTransform;
            if (holder != null) holder.localScale = Vector3.one * 1.06f;   // 镜头缓推的中段

            var hintF = typeof(StoryPanel).GetField("_continueHint", BindingFlags.Instance | BindingFlags.NonPublic);
            var hint = hintF?.GetValue(panel) as TMPro.TMP_Text;
            if (hint != null) hint.color = new Color(0.945f, 0.769f, 0.353f, 1f);
        }

        // 把当前行的打字机效果直接拉满（否则截图只有前几个字）
        private static void RevealAll(StoryPanel panel)
        {
            var f = typeof(StoryPanel).GetField("_lineText", BindingFlags.Instance | BindingFlags.NonPublic);
            var lenF = typeof(StoryPanel).GetField("_lineLen", BindingFlags.Instance | BindingFlags.NonPublic);
            var text = f?.GetValue(panel) as TMPro.TMP_Text;
            int len = lenF != null ? (int)lenF.GetValue(panel) : 0;
            if (text != null) text.maxVisibleCharacters = len > 0 ? len : 999;
        }

        // 打印"代码真的生效了"的证据：CG 用的是哪张图、当前在哪一段、第几句
        private static string Describe(StoryPanel panel, StoryBeat beat, bool toLines, int lineIndex)
        {
            var cgF = typeof(StoryPanel).GetField("_cgImage", BindingFlags.Instance | BindingFlags.NonPublic);
            var img = cgF?.GetValue(panel) as Image;
            string cg = img == null ? "null"
                : (img.sprite == null ? "程序化(无 sprite)" : img.sprite.name);
            string line = toLines && beat.lines != null && lineIndex < beat.lines.Count
                ? $"「{beat.lines[lineIndex].speaker}」{Trim(beat.lines[lineIndex].text)}"
                : "（CG 阶段）";
            return $"章节={beat.chapter} 基调={beat.mood} CG={cg} 行={line}";
        }

        private static string Trim(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= 24 ? s : s.Substring(0, 24) + "…";
        }

        private static bool Render(Canvas canvas, string fileName)
        {
            const int W = 1920, H = 1080;
            const int UILayer = 5;

            var oldMode = canvas.renderMode;
            var oldCam = canvas.worldCamera;
            var oldOrder = canvas.sortingOrder;

            var camGo = new GameObject("M20_StoryCam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 5.4f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.015f, 0.01f, 1f);
            cam.transform.position = new Vector3(0f, 0f, -10f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 30f;
            cam.cullingMask = 1 << UILayer;   // 【注意】不设这个会拍成全黑

            SetLayerRecursive(canvas.gameObject, UILayer);

            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 5f;
            canvas.sortingOrder = 5100;

            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 2;
            cam.targetTexture = rt;

            Canvas.ForceUpdateCanvases();
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            string path = $"{OutDir}/{fileName}";
            File.WriteAllBytes(path, tex.EncodeToPNG());

            cam.targetTexture = null;
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);

            canvas.renderMode = oldMode;
            canvas.worldCamera = oldCam;
            canvas.sortingOrder = oldOrder;

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.maxTextureSize = 2048;
                imp.SaveAndReimport();
            }
            return true;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }
    }
}
