using System.IO;
using UnityEngine;
using UnityEditor;

// 生成并排对比图：把 5 张风格图拼成一张长图，便于一眼对比
public static class RenderCompareMontage
{
    public static void Run()
    {
        const string Dir = "Assets/_Game/Art/RenderTest";
        string[] names = {
            "00_原始风格", "01_像素化480x270", "02_像素化320x180",
            "03_像素化+降色阶", "04_像素化+强降色阶"
        };

        int cellW = 640, cellH = 360;          // 每格缩到 1/3
        int cols = 2, rows = 3;
        int W = cellW * cols, H = cellH * rows;
        var canvas = new Color[W * H];
        for (int i = 0; i < canvas.Length; i++) canvas[i] = new Color(0.06f, 0.05f, 0.04f, 1f);

        int placed = 0;
        foreach (var n in names)
        {
            string path = $"{Dir}/{n}.png";
            var src = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (src == null) { Debug.LogWarning("[Montage] 缺失: " + path); continue; }

            // 【关键】贴图默认不可读 → 临时开 readable 再读像素
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            if (imp != null && !imp.isReadable)
            {
                imp.isReadable = true;
                imp.SaveAndReimport();
                src = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }

            var px = src.GetPixels();
            int sw = src.width, sh = src.height;

            int ox = (placed % cols) * cellW;
            int oy = H - ((placed / cols) + 1) * cellH;   // 从上往下排

            for (int y = 0; y < cellH; y++)
            {
                for (int x = 0; x < cellW; x++)
                {
                    int sx = Mathf.Clamp(x * sw / cellW, 0, sw - 1);
                    int sy = Mathf.Clamp(y * sh / cellH, 0, sh - 1);
                    int di = (oy + y) * W + (ox + x);
                    if (di >= 0 && di < canvas.Length)
                        canvas[di] = px[sy * sw + sx];
                }
            }
            placed++;
        }

        var result = new Texture2D(W, H, TextureFormat.RGBA32, false);
        result.SetPixels(canvas);
        result.Apply();
        string outPath = $"{Dir}/99_风格对比总览.png";
        File.WriteAllBytes(outPath, result.EncodeToPNG());
        Object.DestroyImmediate(result);
        AssetDatabase.Refresh();
        Debug.Log($"[Montage] 已生成 {outPath} ({W}x{H})");
    }
}
