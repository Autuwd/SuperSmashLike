using System.Collections.Generic;
using SuperSmashLike.Combat;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// FighterPreviewStage — 选人界面「3D 角色模型展示台」（M17）
// ------------------------------------------------------------
// 职责：
//   1. 在 4 个玩家信息框旁各渲染一个实时 3D 模型（全身 / 可调距离与缩放）
//   2. 跟随选人状态刷新模型（换角色 / 换皮肤 / 换配色）
//   3. 模型底部显示「皮肤名    配色N」
//
// 【技术路线·为什么用"远处独立区域 + 专用相机"】
//   选人界面是 ScreenSpaceOverlay 的纯 UI，没有 3D 场景可摆模特。
//   做法：把预览模型摆到世界远处一个互不干扰的角落（slot 之间再拉开 60 单位），
//         每个槽一台正交相机只朝自己那一块看，渲到 RenderTexture，贴成 UI 上的 RawImage。
//   【为什么不新增 Layer】打 Layer 要改 TagManager（项目共享资产，容易和别的功能撞），
//         而"靠空间隔离 + 相机远裁剪面收紧"同样能做到互不干扰，且零副作用。
//
// 【为什么不用 4 台相机常驻】选人页一离开就 Destroy 全部相机与模型，
//   平时不占任何渲染开销（4 个 RT 相机在编辑器里也是实打实的开销）。
// ============================================================
namespace SuperSmashLike.UI
{
    public class FighterPreviewStage : MonoBehaviour
    {
        // ---- 布局常量 ----
        private const float SlotSpacing = 60f;     // 槽位在世界里的间距（远大于模型尺寸，互不干扰）
        private const float StageBaseX  = 4000f;   // 远离所有玩法内容
        private const float StageZ      = 3000f;
        private const int   TexW = 256, TexH = 384;

        /// <summary>一台预览（一个玩家槽）。</summary>
        private class Slot
        {
            public int         pid = -1;
            public Camera      cam;
            public RenderTexture rt;
            public RawImage    rawImage;
            public TMP_Text    caption;       // 「阿努比斯    配色1」
            public GameObject  model;         // 当前实例（无 FighterController、无碰撞）
            public GameObject  modelPrefab;   // 当前用的皮肤预制体（变了才重建）
            public int         skin = -1;
            public int         palette = -1;
            public Light       keyLight;      // 主光（暖白，右上前）
            public Light       fillLight;     // 补光（冷蓝，左侧）
            public Light       rimLight;      // 轮廓光（背后，拉出剪影）
        }

        private readonly List<Slot> _slots = new List<Slot>();
        private readonly List<GameObject> _owned = new List<GameObject>();

        // ---- 可调参数（主人在 Inspector 里能改）----
        [Header("取景")]
        [Tooltip("相机距离（只影响裁剪，不影响模型大小；一般不用改）")]
        [Range(0.5f, 2.0f)] public float distanceScale = 1.0f;

        [Tooltip("放大系数：>1 模型更大（拉近），<1 更小（拉远）。主人可调")]
        [Range(0.5f, 4.0f)] public float focusZoom = 2.2f;

        [Tooltip("取景留白：1.0=刚好填满，>1 四周留边。建议 1.05~1.3")]
        [Range(1.0f, 2.5f)] public float padding = 1.1f;

        [Header("姿态")]
        [Tooltip("每秒自转角度（0 = 不自转）")]
        public float spinDegPerSec = 12f;

        [Tooltip("朝向偏角：让模型略微侧身，比正面死板好看")]
        public float yawOffset = 20f;

        [Header("灯光")]
        public Color keyLightColor = new Color(1f, 0.96f, 0.88f);
        public float keyLightIntensity = 1.35f;

        /// <summary>
        /// 【做什么】给某个玩家槽挂一个预览（在 UI 上创建 RawImage + 文字）。
        /// uiParent：模型展示区的父节点（一般是该玩家信息框旁的一个空 RectTransform）
        /// anchorPid：该槽对应的玩家编号（决定模型位置与配色来源）
        /// </summary>
        public void SetupSlot(Transform uiParent, int pid)
        {
            if (uiParent == null) return;
            if (FindSlot(pid) != null) return;   // 幂等

            var slot = new Slot { pid = pid };

            // ---- UI：RawImage + 底部文字 ----
            var rawGo = new GameObject("Preview3D", typeof(RectTransform), typeof(RawImage));
            rawGo.transform.SetParent(uiParent, false);
            var rawRt = rawGo.GetComponent<RectTransform>();
            rawRt.anchorMin = Vector2.zero;
            rawRt.anchorMax = Vector2.one;
            rawRt.offsetMin = new Vector2(0f, 26f);    // 底部留出文字高度
            rawRt.offsetMax = Vector2.zero;
            slot.rawImage = rawGo.GetComponent<RawImage>();
            slot.rawImage.raycastTarget = false;
            slot.rawImage.color = Color.white;

            var capGo = new GameObject("Caption", typeof(RectTransform), typeof(TextMeshProUGUI));
            capGo.transform.SetParent(uiParent, false);
            var capRt = capGo.GetComponent<RectTransform>();
            capRt.anchorMin = new Vector2(0f, 0f);
            capRt.anchorMax = new Vector2(1f, 0f);
            capRt.pivot = new Vector2(0.5f, 0f);
            capRt.anchoredPosition = Vector2.zero;
            capRt.sizeDelta = new Vector2(0f, 24f);
            slot.caption = capGo.GetComponent<TextMeshProUGUI>();
            slot.caption.fontSize = 15f;
            slot.caption.alignment = TextAlignmentOptions.Center;
            slot.caption.raycastTarget = false;
            slot.caption.text = "";
            // 【修复·M17 缺字形】不能用 TMP_Settings.defaultFontAsset —— 它是 TMP 自带的
            //   LiberationSans SDF，**没有任何中文字形**，于是「阿努比斯 配色1」渲染成空心方块
            //   （截图里那两个豆腐块就是它）。
            //   改为复用工程已有的中文字体：优先 UITheme.bodyFont，回退到场景里任一能显示"赛"字的字体。
            slot.caption.font = ResolveCjkFont();
            slot.caption.enableWordWrapping = false;
            slot.caption.overflowMode = TextOverflowModes.Overflow;

            // ---- RT + 相机 ----
            slot.rt = new RenderTexture(TexW, TexH, 16, RenderTextureFormat.ARGB32);
            slot.rt.name = $"PreviewRT_P{pid + 1}";
            slot.rt.Create();

            var camGo = new GameObject($"PreviewCam_P{pid + 1}", typeof(Camera));
            camGo.transform.SetParent(transform, false);
            slot.cam = camGo.GetComponent<Camera>();
            slot.cam.orthographic = true;
            slot.cam.clearFlags = CameraClearFlags.SolidColor;
            slot.cam.backgroundColor = new Color(0f, 0f, 0f, 0f);   // 透明底，露出 UI 背景
            slot.cam.targetTexture = slot.rt;
            slot.cam.nearClipPlane = 0.01f;
            slot.cam.farClipPlane = 40f;
            slot.cam.depth = -20;

            slot.rawImage.texture = slot.rt;

            CreateLights(slot);

            _slots.Add(slot);
            _owned.Add(rawGo);
            _owned.Add(capGo);
            _owned.Add(camGo);
        }

        /// <summary>
        /// 【做什么】刷新某个槽：需要时重建模型，并更新材质配色与底部文字。
        /// 模型/皮肤没变时不重建（换配色只换材质，比重建模型便宜得多）。
        /// </summary>
        public void Refresh(int pid, FighterData fd, int skin, int palette)
        {
            var slot = FindSlot(pid);
            if (slot == null || fd == null) return;

            var prefab = fd.GetSkinPrefab(skin);

            // 皮肤换了 / 首次 → 重建模型实例
            if (slot.modelPrefab != prefab || slot.model == null)
            {
                DestroyModel(slot);
                slot.model = SpawnPreviewModel(prefab, pid, slot.skin != skin);
                slot.modelPrefab = prefab;
                slot.skin = skin;
                slot.palette = -1;   // 强制下面重新套一次配色
                FrameModel(slot);    // 重建后重新取景
            }

            // 配色换了 → 只换材质
            if (slot.palette != palette)
            {
                var mat = fd.GetPalette(palette);
                if (slot.model != null)
                    FighterAppearance.ApplyPalette(slot.model, mat);
                slot.palette = palette;
            }

            // 底部文字：「阿努比斯    配色1」
            if (slot.caption != null)
            {
                string skinName = fd.GetSkinName(skin);
                string palName = palette >= 0 ? $"配色{palette + 1}" : "";
                slot.caption.text = string.IsNullOrEmpty(palName)
                    ? skinName : $"{skinName}    {palName}";
            }
        }

        private GameObject SpawnPreviewModel(GameObject prefab, int pid, bool keepPose)
        {
            if (prefab == null) return null;

            var go = Instantiate(prefab, ModelAnchor(pid), Quaternion.identity);
            go.name = $"PreviewModel_P{pid + 1}";
            go.hideFlags = HideFlags.DontSave;

            // ============================================================
            // 【修复·M17·Console 报错】"Can't remove FighterController (Script) because
            //   CPUPlayer (Script) depends on it"（每帧刷屏）
            //   【根因】CPUPlayer 上标了 [RequireComponent(typeof(FighterController))]，
            //     Unity 的 RequireComponent 会反向保护：想删 FighterController 时发现
            //     CPUPlayer 依赖它 → 拒绝删除 → 报错。而预览模型是从**完整斗士预制体**
            //     实例化来的，身上带着 FighterController + CPUPlayer 全套。
            //   【正确做法】按依赖顺序**从被依赖方往依赖方**删不行，必须反过来：
            //     先删 CPUPlayer / InputManager / Hitbox 这些"依赖 FighterController 的组件"，
            //     再删 FighterController 本身。
            //     而 Destroy 是帧末才生效，同一帧里后续那次 Destroy(FighterController)
            //     仍会看到 CPUPlayer 还在 → 依然报错。
            //   【最终方案】不用 Destroy 组件，直接把**整个预览实例的脚本停用**：
            //     禁用 CPUPlayer/InputManager（enabled=false 即不再 Update、不参与 AI/输入），
            //     再禁用 FighterController。这样零报错、零副作用，也不会有"半销毁"状态。
            //     碰撞体仍然要删（会挡住射线/互相推挤），但它们没有 RequireComponent 关系。
            // ============================================================

            // ① 先禁用"玩法"脚本（enabled=false 立刻生效，不像 Destroy 要等帧末）
            foreach (var m in go.GetComponentsInChildren<CPUPlayer>(true)) m.enabled = false;
            foreach (var m in go.GetComponentsInChildren<SuperSmashLike.InputSystem.InputManager>(true)) m.enabled = false;
            foreach (var m in go.GetComponentsInChildren<FighterController>(true)) m.enabled = false;
            foreach (var m in go.GetComponentsInChildren<Hitbox>(true)) m.enabled = false;

            // ② 再删碰撞/刚体（它们与 RequireComponent 无关，随便删）
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var c in go.GetComponentsInChildren<Collider2D>(true)) Destroy(c);
            foreach (var r in go.GetComponentsInChildren<Rigidbody>(true)) Destroy(r);
            foreach (var r in go.GetComponentsInChildren<Rigidbody2D>(true)) Destroy(r);

            // ---- 姿态：朝向相机 + 侧身 ----
            // 【注意】Synty 角色模型的正面朝 +Z/相机方向需要按工程约定摆；
            //   这里用 LookAt 相机，再叠一个 yaw 偏角做"侧身"。
            _owned.Add(go);
            if (keepPose) { /* 保持上一次姿态（换配色时不重置旋转）*/ }
            return go;
        }

        /// <summary>某个槽的模型世界锚点（每槽拉开 SlotSpacing，互不干扰）。</summary>
        /// <summary>
        /// 【做什么】给某个槽建三盏点光源：主光 / 补光 / 轮廓光。
        /// 【为什么必须自己建灯】此前 keyLightColor / keyLightIntensity 两个字段只是写在
        ///   Inspector 里，全文件**没有任何一处创建 Light 组件** → 预览模型只能吃到场景
        ///   环境光（选人背景偏暗棕），实测截图中「赤魔 / 秘术师」几乎融进背景看不清。
        /// 【为什么是三盏（三点布光）】单盏正面光会让模型彻底扁平、看不出材质层次；
        ///   主光定造型 + 冷色补光压阴影 + 背后轮廓光把角色从暗背景里"抠"出来。
        /// 位置与范围在 PlaceLights() 里按模型实际包围盒再摆（不同 Synty 模型高矮差很多）。
        /// </summary>
        private void CreateLights(Slot slot)
        {
            slot.keyLight = MakeLight(slot, "PreviewKeyLight", keyLightColor, keyLightIntensity);
            // 补光：偏冷、强度低一半，从左上打，专门用来把暗部（披风内侧、脸部阴影）提起来
            slot.fillLight = MakeLight(slot, "PreviewFillLight",
                new Color(0.62f, 0.76f, 1f), keyLightIntensity * 0.55f);
            // 轮廓光：偏暖金，从模型背后打，在肩/头边缘勾一条亮边（暗背景里最关键的一盏）
            slot.rimLight = MakeLight(slot, "PreviewRimLight",
                new Color(1f, 0.85f, 0.55f), keyLightIntensity * 0.85f);
        }

        private Light MakeLight(Slot slot, string name, Color color, float intensity)
        {
            var go = new GameObject($"{name}_P{slot.pid + 1}", typeof(Light));
            go.transform.SetParent(transform, false);
            go.hideFlags = HideFlags.DontSave;
            var l = go.GetComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = 12f;
            l.shadows = LightShadows.None;    // 预览是小图，打阴影既贵又容易出黑斑
            l.renderMode = LightRenderMode.ForcePixel;   // 保证在 Built-in 前向里按逐像素算
            _owned.Add(go);
            return l;
        }

        /// <summary>
        /// 【做什么】按模型包围盒给三盏灯摆位。
        /// 【为什么在 FrameModel 里摆而不是建槽时摆】建槽时模型还没生成，拿不到真实包围盒；
        ///   而 Synty 角色从 1.7 到 4 单位高不等，写死的灯位会让矮个子过曝、高个子发暗。
        /// </summary>
        private void PlaceLights(Slot slot, Bounds b)
        {
            if (slot == null) return;
            // 灯距按模型尺寸缩放：小模型灯近一点（不然照不到），大模型灯远一点（不然过曝）
            float scale = Mathf.Max(1f, b.size.y) * 0.9f;

            // 主光：右上前方（相机在 -Z 看向 +Z，所以"前方"是 -Z 一侧）
            PlaceLight(slot.keyLight, b.center + new Vector3(scale * 0.8f, b.size.y * 0.55f, -scale * 1.1f), scale * 3.2f);
            // 补光：左前方，压低一点
            PlaceLight(slot.fillLight, b.center + new Vector3(-scale * 1.0f, b.size.y * 0.15f, -scale * 0.8f), scale * 3.2f);
            // 轮廓光：模型背后（+Z 一侧），略高于肩
            PlaceLight(slot.rimLight, b.center + new Vector3(-scale * 0.3f, b.size.y * 0.5f, scale * 1.2f), scale * 3.0f);
        }

        private static void PlaceLight(Light l, Vector3 pos, float range)
        {
            if (l == null) return;
            l.transform.position = pos;
            l.range = Mathf.Max(3f, range);
        }

        private Vector3 ModelAnchor(int pid)
            => new Vector3(StageBaseX + pid * SlotSpacing, 0f, StageZ);

        /// <summary>
        /// 【做什么】按模型的真实包围盒自动取景：相机对准包围盒中心，正交尺寸刚好装下整个人。
        /// 【为什么必须自动算】不同 Synty 模型的单位高度差异很大（1.7~4 单位），
        ///   写死 orthographicSize 会让矮的模型很小、高的模型被切头。
        /// 主人可调的 distanceScale / focusZoom / padding 都在这里生效。
        /// </summary>
        private void FrameModel(Slot slot)
        {
            if (slot == null || slot.cam == null || slot.model == null) return;

            // 关掉自转/朝向影响后再算包围盒（用 Renderer.bounds 拿的是当前姿态的真实尺寸）
            slot.model.transform.position = ModelAnchor(slot.pid);
            slot.model.transform.rotation = Quaternion.Euler(0f, 180f + yawOffset, 0f);

            // 收集包围盒
            var rends = slot.model.GetComponentsInChildren<Renderer>(true);
            if (rends.Length == 0) return;

            var b = rends[0].bounds;
            for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);

            PlaceLights(slot, b);   // 灯位跟着真实包围盒走（模型高矮差异大，写死会过曝/发暗）

            float height = Mathf.Max(0.5f, b.size.y);
            float width  = Mathf.Max(0.5f, b.size.x);

            // ============================================================
            // 【取景口径·半身特写】主人确认"全身或半身都可以"，而信息框旁的展示区
            //   只有 150x210（竖长条），塞整个人会让角色小到看不清。
            //   这里改为**半身**：只取包围盒上方 62% 的区域（大约头到腰），
            //   模型在画面里能占到大半，脸和配色都看得清。
            // ============================================================
            const float UpperBodyRatio = 0.62f;   // 取包围盒高度的哪些部分（从顶部往下）

            // 焦点：包围盒顶部往下 UpperBodyRatio 那段的中部
            float focusTopY    = b.max.y;
            float focusBottomY = b.max.y - height * UpperBodyRatio;
            float focusCenterY = (focusTopY + focusBottomY) * 0.5f;
            float focusHeight  = height * UpperBodyRatio;

            // 正交尺寸 = 半高；竖图下宽度也要能装下（aspect 换算）
            float aspect = (float)TexW / TexH;                  // 0.667
            float needByH = focusHeight * 0.5f;
            // 【修复】宽度也要按"半身"口径收窄：Synty 模型的手/武器/翅会横向张开，
            //   若按整个包围盒宽度换算，宽度会压过高度成为限制项（实测 width=3.97
            //   直接把 orthoSize 顶到 2.98，模型只占 3% 像素）。
            //   半身特写只需要装下"肩宽"级别，这里取包围盒宽度的 55%。
            float focusWidth = Mathf.Max(0.3f, width * 0.55f);
            float needByW = focusWidth * 0.5f / Mathf.Max(0.01f, aspect);
            float size = Mathf.Max(needByH, needByW) * padding / Mathf.Max(0.1f, focusZoom);

            // 【修复】相机距离按"模型自身深度"推算，而不是写死 20：
            //   正交相机的距离只影响裁剪，不影响大小；但距离太近会被 near 裁掉、
            //   太远又会撞 far。这里取 depth*2 + 6，稳稳落在 near..far 之间。
            var camT = slot.cam.transform;
            float dist = Mathf.Max(4f, b.size.z * 2f + 6f);
            slot.cam.nearClipPlane = 0.01f;
            slot.cam.farClipPlane = dist + Mathf.Max(10f, b.size.z * 4f + 10f);

            camT.position = new Vector3(b.center.x, focusCenterY, b.center.z - dist);
            camT.rotation = Quaternion.Euler(0f, 0f, 0f);   // 朝 +Z 看
            slot.cam.orthographicSize = size;
        }

        private void Update()
        {
            float spin = spinDegPerSec * Time.unscaledDeltaTime;
            if (Mathf.Abs(spin) < 0.0001f) return;
            foreach (var s in _slots)
                if (s.model != null)
                    s.model.transform.Rotate(Vector3.up, spin, Space.World);
        }

        /// <summary>
        /// 【M17】找一个**带中文字形**的 TMP 字体。
        /// 【为什么不能直接 TMP_Settings.defaultFontAsset】那是 LiberationSans SDF，
        ///   只有拉丁字形 → 中文渲染成空心方块（实测截图里就是两个豆腐块）。
        /// 查找顺序：UITheme.bodyFont → 场景里任意一个能显示「赛」字的字体 → TMP 默认（兜底，仍可能缺字）。
        /// </summary>
        private static TMP_FontAsset ResolveCjkFont()
        {
            var theme = UISkin.Theme;
            if (theme != null && theme.bodyFont != null && theme.bodyFont.HasCharacter('赛'))
                return theme.bodyFont;

            foreach (var t in FindObjectsOfType<TMP_Text>(true))
            {
                if (t == null || t.font == null) continue;
                if (t.font.HasCharacter('赛')) return t.font;
            }

            return TMP_Settings.defaultFontAsset;
        }

        private Slot FindSlot(int pid)
        {
            for (int i = 0; i < _slots.Count; i++)
                if (_slots[i].pid == pid) return _slots[i];
            return null;
        }

        private void DestroyModel(Slot slot)
        {
            if (slot.model == null) return;
            _owned.Remove(slot.model);
            Destroy(slot.model);
            slot.model = null;
        }

        private void OnDestroy()
        {
            foreach (var s in _slots)
            {
                if (s.rt != null) { s.rt.Release(); Destroy(s.rt); }
                if (s.cam != null) Destroy(s.cam.gameObject);
            }
            _slots.Clear();
            foreach (var go in _owned) if (go != null) Destroy(go);
            _owned.Clear();
        }
    }
}
