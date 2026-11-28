using System;
using System.Collections.Generic;
using System.IO;
using SuperSmashLike.Core;
using UnityEditor;
using UnityEngine;

// ============================================================
// SkinPortraitWizard — M18-A3：生成 18 套皮肤的卡片立绘
// 使用：菜单 SuperSmashLike → 46. Generate Skin Portraits (M18-A3)
//      或 -batchmode -executeMethod SkinPortraitWizard.Run
//
// 【要解决什么】选人页的卡片立绘一直用的是角色默认头像（FighterData.portraitIcon），
//   切皮肤（Q/E）时卡片图像不动，看不出"这套皮肤长什么样"。
//   FighterData.SkinEntry.skinPortrait 字段早就有，但从来没人填过 —— 一直是空的。
//
// 【做法】完全照 PortraitIconWizard（M6-D3）的取景/导入流程复制改造，不新写渲染管线：
//   ① 渲染：实例化每个皮肤 prefab → 挪到 (5000,-5000,0) 脱离场景 → 以 Head 骨骼为锚
//      做头肩特写 → 256×256(8xAA) → Blit 到 64×64 → PNG 写盘
//   ② 导入：Sprite / Single / PPU100 / Clamp / Bilinear / 无 Mipmap / Tight / alphaIsTransparency
//   ③ 回填：fd.skins[i].skinPortrait ← Sprite（只动 skinPortrait，**不动 portraitIcon**）
//   ④ 校验：文件存在 / 导入为 Sprite / 64×64 / 引用非空 四项逐条打印 OK/FAIL
//
// 【为什么默认皮肤也要渲染】18 套 = 6 角色 × 3 套，每角色第 1 套就是原模型。
//   它渲出来的图与 portraitIcon 内容相同，但独立成文件更省事：
//   卡片永远按 skins 下标取图，不需要在代码里写"第 0 套用 portraitIcon"的特例。
//
// 【安全边界】临时对象（实例/相机/灯/RT/贴图）全部 finally 清理；
//   渲染完立刻销毁实例，不进场景、不落进 any prefab。
// ============================================================
public static class SkinPortraitWizard
{
    private const string SkinDir = "Assets/_Game/Art/Icon/Skins";
    private const string FdDir = "Assets/_Game/ScriptableObjects/Characters/";
    private const string SkinPrefabDir = "Assets/_Game/Prefabs/Fighters/Skins";

    // 渲染参数（与 PortraitIconWizard 完全一致，保证两批图观感统一）
    private const int RenderSize = 256;
    private const int FinalSize = 64;
    private const float CamFov = 30f;
    private const float CamDistance = 1.2f;
    private const float CamUpOffset = 0.02f;
    private const float LookDownOffset = -0.05f;
    private static readonly Color BgColor = new Color(49f / 255f, 49f / 255f, 49f / 255f, 1f);

    /// <summary>一个待渲染目标：某个角色的某套皮肤。</summary>
    private struct Target
    {
        public string fdName;        // FighterData 资产名（FD_Knight）
        public string tag;           // 预制体名里的角色 tag（Knight）
        public int skinIndex;        // 0 基下标（与 fd.skins 对应）
        public string skinName;      // 皮肤中文名（日志用）
        public string prefabPath;    // 皮肤预制体路径（空 = 用角色默认 prefab）
        public string iconName;      // 输出 PNG 名（不含扩展名）
    }

    [MenuItem("SuperSmashLike/46. Generate Skin Portraits (M18-A3)", false, 46)]
    public static void Run()
    {
        Debug.Log("[SkinIcon] ===== 开始生成皮肤立绘（M18-A3，18 套）=====");
        EnsureDir(SkinDir);

        var targets = CollectTargets();
        if (targets.Count == 0)
        {
            Debug.LogError("[SkinIcon] 没找到任何皮肤目标，检查 FD_*.asset 的 skins 列表");
            return;
        }

        // ① 渲染 + 写盘
        foreach (var t in targets) Step1_Render(t);

        // ② 导入设置
        AssetDatabase.Refresh();
        foreach (var t in targets) Step2_ConfigureImporter(t);

        // ③ 回填 skinPortrait
        foreach (var t in targets) Step3_Assign(t);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // ④ 校验
        Step4_Verify(targets);

        Debug.Log("[SkinIcon] ===== 生成结束 =====");
    }

    /// <summary>
    /// 从 6 个 FD_*.asset 的 skins 列表收集目标。
    /// 【为什么要读 FD 而不是猜文件名】skins 的顺序就是选人页的显示顺序，
    ///   以它为唯一来源才能保证"第 n 套皮肤 ↔ Portrait_&lt;tag&gt;_Skin(n+1).png" 对应。
    /// </summary>
    private static List<Target> CollectTargets()
    {
        var list = new List<Target>();
        var guids = AssetDatabase.FindAssets("t:FighterData", new[] { "Assets/_Game/ScriptableObjects/Characters" });
        var fds = new List<FighterData>();
        foreach (var g in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            var fd = AssetDatabase.LoadAssetAtPath<FighterData>(path);
            if (fd != null) fds.Add(fd);
        }
        // 固定顺序，日志与产物可复现
        fds.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

        foreach (var fd in fds)
        {
            // FD_Knight → Knight
            string tag = fd.name.StartsWith("FD_") ? fd.name.Substring(3) : fd.name;
            int count = Mathf.Max(1, fd.SkinCount);
            for (int i = 0; i < count; i++)
            {
                string skinName = fd.GetSkinName(i);
                string prefabPath = null;
                if (fd.skins != null && i < fd.skins.Count && fd.skins[i] != null && fd.skins[i].skinPrefab != null)
                {
                    prefabPath = AssetDatabase.GetAssetPath(fd.skins[i].skinPrefab);
                }
                // 回退：没有 skinPrefab 时用该角色自己的预制体（Fighter_&lt;tag&gt;）
                if (string.IsNullOrEmpty(prefabPath))
                    prefabPath = $"Assets/_Game/Prefabs/Fighters/Fighter_{tag}.prefab";

                list.Add(new Target
                {
                    fdName = fd.name,
                    tag = tag,
                    skinIndex = i,
                    skinName = skinName,
                    prefabPath = prefabPath,
                    iconName = $"Portrait_{tag}_Skin{i + 1}",
                });
            }
        }
        return list;
    }

    // ============================================================
    // ① 渲染：头肩特写 → PNG（流程与 PortraitIconWizard.Step1_Render 一致）
    // ============================================================
    private static void Step1_Render(Target t)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(t.prefabPath);
        if (prefab == null)
        {
            Debug.LogError($"[SkinIcon] ① {t.tag}/Skin{t.skinIndex + 1} 预制体缺失：{t.prefabPath}");
            return;
        }

        string outPath = $"{SkinDir}/{t.iconName}.png";
        GameObject instance = null, camGO = null, lightGO = null;
        Camera cam = null;
        RenderTexture rt = null, rtSmall = null;
        Texture2D tex = null;

        try
        {
            // 挪到场景外：只有本物体落在相机裁剪范围内，场景杂物不会混进图
            instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.transform.SetPositionAndRotation(new Vector3(5000f, -5000f, 0f), Quaternion.identity);

            // 举盾表现层会在画面里出一块红盘，渲染前隐藏（与角色头像同一处理）
            Transform shield = instance.transform.Find("ShieldVisual");
            if (shield != null) shield.gameObject.SetActive(false);

            Transform head = FindBone(instance, "Head");
            if (head == null)
            {
                Debug.LogError($"[SkinIcon] ① {t.tag}/Skin{t.skinIndex + 1} 找不到 Head 骨骼，跳过");
                return;
            }
            Vector3 headPos = head.position;

            camGO = new GameObject("__SkinIconCam");
            cam = camGO.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = BgColor;
            cam.fieldOfView = CamFov;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 20f;
            camGO.transform.position = headPos + new Vector3(CamDistance, CamUpOffset, 0f);
            camGO.transform.LookAt(headPos + new Vector3(0f, LookDownOffset, 0f));

            lightGO = new GameObject("__SkinIconLight");
            Light li = lightGO.AddComponent<Light>();
            li.type = LightType.Directional;
            li.color = Color.white;
            li.intensity = 1.0f;
            lightGO.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            rt = new RenderTexture(RenderSize, RenderSize, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            rt.Create();
            rtSmall = new RenderTexture(FinalSize, FinalSize, 0, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Bilinear };
            rtSmall.Create();
            cam.targetTexture = rt;
            cam.Render();
            Graphics.Blit(rt, rtSmall);

            RenderTexture.active = rtSmall;
            tex = new Texture2D(FinalSize, FinalSize, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, FinalSize, FinalSize), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            File.WriteAllBytes(outPath, tex.EncodeToPNG());
            Debug.Log($"[SkinIcon] ① {t.tag}/Skin{t.skinIndex + 1}（{t.skinName}）渲染完成 → {outPath}");
        }
        catch (Exception e)
        {
            Debug.LogError($"[SkinIcon] ① {t.tag}/Skin{t.skinIndex + 1} 渲染异常：{e.Message}");
        }
        finally
        {
            RenderTexture.active = null;
            if (cam != null) cam.targetTexture = null;
            if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
            if (rtSmall != null) UnityEngine.Object.DestroyImmediate(rtSmall);
            if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            if (camGO != null) UnityEngine.Object.DestroyImmediate(camGO);
            if (lightGO != null) UnityEngine.Object.DestroyImmediate(lightGO);
            if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    // ============================================================
    // ② Sprite 导入设置（对齐 PortraitIconWizard）
    // ============================================================
    private static void Step2_ConfigureImporter(Target t)
    {
        string path = $"{SkinDir}/{t.iconName}.png";
        if (!File.Exists(path))
        {
            Debug.LogError($"[SkinIcon] ② 找不到 {path}");
            return;
        }

        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null)
        {
            Debug.LogError($"[SkinIcon] ② {path} 导入器获取失败");
            return;
        }

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = 100f;
        ti.mipmapEnabled = false;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.filterMode = FilterMode.Bilinear;
        ti.alphaIsTransparency = true;

        TextureImporterSettings settings = new TextureImporterSettings();
        ti.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.Tight;
        ti.SetTextureSettings(settings);

        ti.SaveAndReimport();
    }

    // ============================================================
    // ③ 回填 fd.skins[i].skinPortrait
    // ============================================================
    private static void Step3_Assign(Target t)
    {
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>($"{SkinDir}/{t.iconName}.png");
        FighterData fd = AssetDatabase.LoadAssetAtPath<FighterData>(FdDir + t.fdName + ".asset");
        if (sprite == null || fd == null || fd.skins == null || t.skinIndex >= fd.skins.Count)
        {
            Debug.LogError($"[SkinIcon] ③ {t.tag}/Skin{t.skinIndex + 1} 回填失败" +
                           $"（sprite={sprite != null} fd={fd != null} idx={t.skinIndex}/{fd?.skins?.Count ?? 0}）");
            return;
        }

        // 【红线】只动 skinPortrait，不碰 fd.portraitIcon：
        //   角色默认头像在卡牌之外（HUD 血条、结算排名、招式表）还在用，改了会连带动到别处。
        fd.skins[t.skinIndex].skinPortrait = sprite;
        EditorUtility.SetDirty(fd);
        Debug.Log($"[SkinIcon] ③ {t.fdName}.skins[{t.skinIndex}].skinPortrait ← {t.iconName}.png");
    }

    // ============================================================
    // ④ 校验
    // ============================================================
    private static void Step4_Verify(List<Target> targets)
    {
        int ok = 0, fail = 0;
        Debug.Log("[SkinIcon] ===== 校验 =====");
        foreach (var t in targets)
        {
            string path = $"{SkinDir}/{t.iconName}.png";
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            FighterData fd = AssetDatabase.LoadAssetAtPath<FighterData>(FdDir + t.fdName + ".asset");
            bool hasEntry = fd != null && fd.skins != null && t.skinIndex < fd.skins.Count;

            bool c1 = File.Exists(path);
            bool c2 = sprite != null;
            bool c3 = sprite != null && sprite.rect.width == FinalSize && sprite.rect.height == FinalSize;
            bool c4 = hasEntry && fd.skins[t.skinIndex].skinPortrait != null;

            string label = $"{t.tag}/Skin{t.skinIndex + 1}（{t.skinName}）";
            if (c1 && c2 && c3 && c4)
            {
                ok++;
                Debug.Log($"[SkinIcon] OK - {label}");
            }
            else
            {
                fail++;
                Debug.LogError($"[SkinIcon] FAIL - {label} file={c1} sprite={c2} size={c3} ref={c4}");
            }
        }
        Debug.Log($"[SkinIcon] ===== 汇总：OK {ok} / FAIL {fail}（共 {targets.Count} 套）=====");
    }

    // ---- 工具 ----
    private static void EnsureDir(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace("\\", "/");
        string name = Path.GetFileName(path);
        if (!string.IsNullOrEmpty(parent)) AssetDatabase.CreateFolder(parent, name);
    }

    // 优先在激活的蒙皮骨骼表里找（共享骨架会有重复骨骼），退回全树深度搜索
    private static Transform FindBone(GameObject root, string boneName)
    {
        foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr == null || !smr.gameObject.activeInHierarchy || smr.bones == null) continue;
            foreach (Transform b in smr.bones)
                if (b != null && b.name == boneName) return b;
        }
        return FindDeep(root.transform, boneName);
    }

    private static Transform FindDeep(Transform parent, string name)
    {
        if (parent.name == name) return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform r = FindDeep(parent.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
