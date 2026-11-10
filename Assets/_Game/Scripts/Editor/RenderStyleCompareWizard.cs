using System.IO;
using UnityEngine;
using UnityEditor;

// ============================================================
// RenderStyleCompareWizard — 渲染风格对比实验（M14 验证）
// 职责：把当前 3D 场景渲染成 4 种风格，输出对比图供主人挑选：
//   1. 原始（现状）
//   2. 像素化（降采样再点采样放大）
//   3. 像素化 + 降色阶（量化到 32 色）
//   4. 平面着色（简化光照）
// 使用：-executeMethod SuperSmashLike.EditorTools.RenderStyleCompareWizard.Run
//
// 【重点·为什么用"降采样再放大"做像素化】
//   Built-in RP 没有 ScriptableRendererFeature，最直接的像素化就是：
//   用一张 480x270 的低分辨率 RenderTexture 渲染，然后用 Point 采样
//   放大到 1920x1080 输出。这正是多数"3D像素风"游戏的实现方式。
// ============================================================
namespace SuperSmashLike.EditorTools
{
    public static class RenderStyleCompareWizard
    {
        private const string OutDir = "Assets/_Game/Art/RenderTest";
        private const int W = 1920, H = 1080;

        public static void Run()
        {
            EnsureDir(OutDir);

            var cam = Camera.main;
            if (cam == null) { Debug.LogError("[RenderTest] 无 Main Camera"); return; }

            // 保存相机状态
            var oldPos = cam.transform.position;
            var oldRot = cam.transform.rotation;
            var oldOrtho = cam.orthographic;
            var oldSize = cam.orthographicSize;
            var oldBg = cam.backgroundColor;
            var oldClear = cam.clearFlags;
            var oldMask = cam.cullingMask;

            // 【M14·风格验证】用**游戏内真实机位**渲染，这样对比才有效：
            //   CameraManager 是 (0, 6, -12) + 26° 俯角 + ortho 12。
            //   改成稍微拉近一点，让角色+地牢装饰都能看清。
            cam.transform.position = new Vector3(0f, 5.2f, -11f);
            cam.transform.rotation = Quaternion.Euler(24f, 0f, 0f);
            cam.orthographic = true;
            cam.orthographicSize = 7.5f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.12f, 0.15f, 0.14f, 1f);

            // ---- 1. 原始渲染（高分辨率）----
            var hi = RenderAt(cam, W, H, FilterMode.Bilinear);
            Save(hi, "00_原始风格.png");

            // ---- 2. 像素化（低分辨率 + Point 放大）----
            var low = RenderAt(cam, 480, 270, FilterMode.Point);
            var pix = UpscalePoint(low, 480, 270, 4);
            Save(pix, "01_像素化480x270.png");

            // ---- 3. 更狠的像素化（320x180，更明显）----
            var low2 = RenderAt(cam, 320, 180, FilterMode.Point);
            var pix2 = UpscalePoint(low2, 320, 180, 6);
            Save(pix2, "02_像素化320x180.png");

            // ---- 4. 像素化 + 降色阶（32 色）----
            var poster = Posterize(pix2, 320*6, 180*6, 6);  // 每通道 6 档 ≈ 216 色
            Save(poster, "03_像素化+降色阶.png");

            // ---- 5. 像素化 + 强降色阶（4 档 ≈ 64 色）----
            var poster2 = Posterize(pix2, 320*6, 180*6, 4);
            Save(poster2, "04_像素化+强降色阶.png");

            // 还原相机
            cam.transform.position = oldPos;
            cam.transform.rotation = oldRot;
            cam.orthographic = oldOrtho;
            cam.orthographicSize = oldSize;
            cam.backgroundColor = oldBg;
            cam.clearFlags = oldClear;
            cam.cullingMask = oldMask;

            AssetDatabase.Refresh();
            Debug.Log("[RenderTest] 完成，输出 5 张对比图到 " + OutDir);
        }

        // ==================== 渲染 ====================

        private static Color[] RenderAt(Camera cam, int w, int h, FilterMode filter)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 1;         // 像素风必须关 AA
            rt.filterMode = filter;
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            var px = tex.GetPixels();
            RenderTexture.active = null;

            cam.targetTexture = null;
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            return px;
        }

        /// <summary>整数倍最近邻放大（真正的像素方块）</summary>
        private static Color[] UpscalePoint(Color[] src, int sw, int sh, int k)
        {
            int dw = sw * k, dh = sh * k;
            var dst = new Color[dw * dh];
            for (int y = 0; y < dh; y++)
            {
                int sy = y / k;
                for (int x = 0; x < dw; x++)
                {
                    int sx = x / k;
                    dst[y * dw + x] = src[sy * sw + sx];
                }
            }
            return dst;
        }

        /// <summary>
        /// 色阶量化：每通道压到 n 档，模拟有限调色板。
        /// 【重点·上一版 bug】直接在 Linear 色彩空间下量化会导致：
        ///   ① 暗色被推向黑（背景变暗红）② 中间调出现彩色噪点。
        ///   正确做法：先转到 sRGB 空间再量化，量化完再转回。
        /// </summary>
        private static Color[] Posterize(Color[] src, int w, int h, int levels)
        {
            var dst = new Color[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                var c = src[i];

                // Linear → sRGB（量化应该在显示空间做）
                float r = Mathf.LinearToGammaSpace(Mathf.Clamp01(c.r));
                float g = Mathf.LinearToGammaSpace(Mathf.Clamp01(c.g));
                float b = Mathf.LinearToGammaSpace(Mathf.Clamp01(c.b));

                r = Mathf.Round(r * (levels - 1)) / (levels - 1);
                g = Mathf.Round(g * (levels - 1)) / (levels - 1);
                b = Mathf.Round(b * (levels - 1)) / (levels - 1);

                // sRGB → Linear（写回贴图要线性值）
                dst[i] = new Color(
                    Mathf.GammaToLinearSpace(r),
                    Mathf.GammaToLinearSpace(g),
                    Mathf.GammaToLinearSpace(b),
                    c.a);
            }
            return dst;
        }

        private static void Save(Color[] px, string fileName)
        {
            // 从像素数组尺寸反推宽高
            int len = px.Length;
            int w = W;
            // 按已知尺寸推断：找最大公约式不现实，这里靠调用方保证
            // 实际用 w/h 从数组长度和已知比例算
            if (len == W * H) { w = W; }
            else if (len == 480 * 270 * 16) { w = 480 * 4; }
            else if (len == 320 * 180 * 36) { w = 320 * 6; }
            else
            {
                // 兜底：假设 16:9
                w = Mathf.RoundToInt(Mathf.Sqrt(len * 16f / 9f));
            }
            int h = len / w;

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels(px);
            tex.Apply();
            string path = $"{OutDir}/{fileName}";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            Debug.Log($"[RenderTest] {fileName} ({w}x{h})");
        }

        private static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace("\\", "/");
            string name = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent)) AssetDatabase.CreateFolder(parent, name);
        }
    }
}
