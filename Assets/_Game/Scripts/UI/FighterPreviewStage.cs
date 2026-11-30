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

        /// <summary>姿态累计时间：用 unscaled 计，选人页即使 timeScale=0 也照常摆动。</summary>
        private float _spinTime;

        // ---- 可调参数（主人在 Inspector 里能改）----
        [Header("取景")]
        [Tooltip("相机距离（只影响裁剪，不影响模型大小；一般不用改）")]
        [Range(0.5f, 2.0f)] public float distanceScale = 1.0f;

        [Tooltip("放大系数：>1 模型更大（拉近），<1 更小（拉远）。主人可调")]
        [Range(0.5f, 4.0f)] public float focusZoom = 2.2f;

        [Tooltip("取景留白：1.0=刚好填满，>1 四周留边。建议 1.05~1.3")]
        [Range(1.0f, 2.5f)] public float padding = 1.1f;

        [Header("姿态")]
        [Tooltip("整圈模式的角速度（度/秒）。仅 fullTurntable 勾选时生效；0 = 静止")]
        public float spinDegPerSec = 12f;

        [Tooltip("整圈转台：勾上 = 从正面开始 360° 一直转（会周期性转到背面）；不勾 = 在正面左右往复摆动（默认）")]
        public bool fullTurntable = false;

        [Tooltip("摆动周期（秒）：仅 fullTurntable 未勾选时生效。默认 6 秒一个来回")]
        public float swingPeriodSec = 6f;

        [Tooltip("摆动幅度（度）：仅 fullTurntable 未勾选时生效，围绕正面左右各摆这么多度")]
        [Range(0f, 60f)] public float spinSwingDeg = 22f;

        [Tooltip("朝向偏角：让模型略微侧身，比正面死板好看")]
        public float yawOffset = 20f;

        // ============================================================
        // 【修复·11-29 选人页从背后起转】
        //   【症状】主人反馈「选择角色界面的模型旋转是从背后开始旋转的」。
        //   【根因】美术约定与代码里的常量不一致：
        //     ① 斗士模型的美术正面朝 **+X**（不是 +Z）——证据是 FighterController.SetFacing
        //        用 visual.localScale.x 取正负来镜像转身，说明"朝右"= +X。
        //     ② 预览相机在 -Z 一侧朝 +Z 看（FrameModel 里两行：position.z = center.z - dist，
        //        rotation = identity）。要让美术正面(+X)对准相机(-Z)，模型必须绕 Y 转 **+90°**。
        //     ③ 而旧代码写的是 180f + yawOffset = 200° ≈ 背面偏侧 —— 正是"从背后起转"。
        //   【实测】用 PreviewRenderUtility 对 Fighter_Knight 按 0/90/180/270 四个 yaw 各渲一张：
        //     90° = 正脸完整；270° = 纯背面；0°/180° = 左右侧脸。确证 BaseYaw 应为 90。
        //   【注意】以后换美术资源（Mixamo / Synty 其它包）朝向约定可能不同，
        //     验一张图就知道：正的 = 看得到脸和胸甲，歪的 = 只看到肩线。
        // ============================================================
        private const float BaseYaw = 90f;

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

            var go = Instantiate(prefab, ModelAnchor(pid), PoseRotation(0f));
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

            // ---- 姿态：面向相机 + 侧身 ----
            // 【修复·11-29】以前在这里什么都不做，姿态全靠 FrameModel 里补一次 ——
            //   结果实例化到第一帧渲染之间模型是 identity（正面朝 +X = 侧对/背对相机），
            //   这就是"从背后开始转"的第二半原因。现在实例化即给正确姿态。
            _owned.Add(go);
            ApplyPose(go, keepPose);
            return go;
        }

        /// <summary>
        /// 【做什么】把「美术正面 +X + 相机在 -Z」换算成模型需要的 Y 轴旋转，再叠侧身偏角。
        /// 【为什么单独抽出来】实例化、重建取景、每帧摆动三处都要用同一份角度，
        ///   散落三份 90f 迟早又对不上（这次 bug 就是常量写错）。
        /// </summary>
        private Quaternion PoseRotation(float extraYaw)
            => Quaternion.Euler(0f, BaseYaw + yawOffset + extraYaw, 0f);

        /// <summary>
        /// 【做什么】在整圈自转与正面左右摆动之间二选一，返回当前应叠加的 Y 轴偏角。
        /// 【为什么默认摆动】整圈 12°/秒 转一圈要 30 秒，其中约 1/3 时间必然露背面或侧面 ——
        ///   主人要的是"从正面开始"，整圈起步再准也还是会转过去。摆动则永远留在正面附近。
        /// </summary>
        private float YawAt(float t)
        {
            if (fullTurntable) return spinDegPerSec * t;
            if (spinSwingDeg <= 0.01f) return 0f;
            float period = Mathf.Max(0.5f, swingPeriodSec);
            return spinSwingDeg * Mathf.Sin(t / period * Mathf.PI * 2f);
        }

        /// <summary>立即把某个模型实例摆到当前姿态；keepPhase=true 时保留摆动相位。</summary>
        private void ApplyPose(GameObject model, bool keepPhase)
        {
            if (model == null) return;
            if (!keepPhase) _spinTime = 0f;
            model.transform.rotation = PoseRotation(YawAt(_spinTime));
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
            // 【修复·11-29】这里原来无条件写 rotation = 180+yawOffset，既写错常量又把
            //   摆动相位抹掉。姿态统一交给 ApplyPose；取景只需要位置确定。
            //   包围盒按"摆到正中的那一帧"算，避免取景随摆动忽大忽小。
            slot.model.transform.rotation = PoseRotation(0f);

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
            bool any = false;
            for (int i = 0; i < _slots.Count; i++) if (_slots[i].model != null) { any = true; break; }
            if (!any) return;

            _spinTime += Time.unscaledDeltaTime;

            // ============================================================
            // 【修复·11-29】原来是每帧 Rotate(Vector3.up, spin, Space.World) 无界累加，
            //   转一圈 30 秒，必然周期性转到背面 —— 这就是"从背后开始转"的另一半。
            //   改为按相位**绝对赋值**：误差不累积，也不会因为换配色重建而跳角。
            // ============================================================
            float yaw = YawAt(_spinTime);
            var rot = PoseRotation(yaw);
            for (int i = 0; i < _slots.Count; i++)
            {
                var s = _slots[i];
                if (s.model != null) s.model.transform.rotation = rot;
            }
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
