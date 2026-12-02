using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.OnScreen;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// ============================================================
// MobileTouchControls — 手机触屏虚拟按键（M26）
// 职责：仅在移动平台运行时自举；在屏幕上生成「虚拟摇杆 + 动作按钮」，
//       通过 InputSystem 的 OnScreen 控件驱动一个**虚拟 Gamepad 设备**，
//       从而复用现有 Controls.inputactions 的全部绑定，不改任何战斗代码。
// 架构位置：UI 层（自举常驻，DontDestroyOnLoad）
// 依赖：GameManager（仅用于状态判断，可选）
//
// 【为什么用 OnScreen 控件而不是自己读触摸坐标】
//   OnScreenStick / OnScreenButton 会自己 InputSystem.AddDevice("Gamepad") 造一个
//   带 "OnScreen" usage 的虚拟手柄，把屏幕输入写进 leftStick / buttonSouth 等控件。
//   于是 InputManager 里那套 bindingMask 分组的逻辑一行不用改 —— 触屏在数据层面
//   就是一个手柄。这是 Input System 官方推荐的"可替换输入设备"做法。
//
// 【为什么非移动平台完全不创建】
//   编辑器/PC 上多一个虚拟手柄会让 Gamepad.current 被抢走（MenuInput 靠它判设备），
//   所以在 PC 上直接 return，连 GameObject 都不建。调试用 ForceShowInEditor 开关。
// ============================================================
namespace SuperSmashLike.UI
{
    public class MobileTouchControls : MonoBehaviour
    {
        /// <summary>本组件实例（null = 当前平台没有虚拟按键）</summary>
        public static MobileTouchControls Instance { get; private set; }

        /// <summary>运行时是否有虚拟按键在生效（InputManager 用它决定要不要把手柄并进掩码）</summary>
        public static bool Active => Instance != null;

        /// <summary>【调试】编辑器里也强制显示，用于目视检查布局；正常构建恒为 false</summary>
        public static bool ForceShowInEditor = false;

        [Header("外观")]
        [Tooltip("按键底色的不透明度。手游按键要半透明，否则挡住画面")]
        [Range(0.1f, 1f)] public float buttonAlpha = 0.55f;
        [Tooltip("摇杆直径（参考分辨率 1920x1080 下的像素）")]
        public float stickSize = 340f;
        [Tooltip("摇杆内圈（能推动的圆点）直径")]
        public float stickKnobSize = 150f;
        [Tooltip("摇杆推到底所需位移 = 半径 * 该比例")]
        [Range(0.3f, 1f)] public float stickTravelRatio = 0.62f;

        private Canvas _canvas;
        private GameObject _root;
        private GameObject _combatRoot;
        private bool _built;

        // ---- 自举：不需要改任何场景 ----
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;
            if (!Application.isMobilePlatform && !ForceShowInEditor) return;

            var go = new GameObject("[MobileTouchControls]");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<MobileTouchControls>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            EnsureEventSystem();
            BuildRoot();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ------------------------------------------------------------
        // EventSystem：把旧的 StandaloneInputModule 换成 InputSystemUIInputModule
        // ------------------------------------------------------------
        // 【为什么必须换】StandaloneInputModule 走的是旧 Input Manager（Input.mousePosition
        //   之类），在移动端既不能把 Touch 正确映射成指针，又会在纯新输入系统配置下报错。
        //   InputSystemUIInputModule.AssignDefaultActions() 会一次性绑定好
        //   Point/Click 到 <Touchscreen>/touch*/position|press，触屏点 UI 立刻可用。
        // 【为什么运行时换而不是改场景】两个场景 + 两个编辑器向导都要改，容易漏；
        //   这里一处收口，任何场景启动都自动修正（幂等）。
        //
        // 【Q10 修复 2026-12-02】旧代码只在手机端（Application.isMobilePlatform）才走
        //   自举流程，PC 上从未执行 → 场景里一直是 StandaloneInputModule。
        //   它在 PC 上会把"方向键 / 手柄左摇杆·十字键"当作 UGUI Navigation 来读，
        //   与项目自己的 UINavigator / SettingsPanel 轮询**同时**生效：
        //     · 一边跳 1 格，一边又跳 1 格 → 表现为"隔一个按钮跳转"；
        //     · 调滑块时 UGUI 把焦点弹回顶部 Tab → 表现为"只能调一次"。
        //   修法：PC 上也会执行本方法（见 RegisterUiNavigationFix），
        //   并且统一关掉 EventSystem 的自动导航（sendNavigationEvents = false）。
        private void EnsureEventSystem()
        {
            var es = EventSystem.current;
            if (es == null)
            {
                var esGo = new GameObject("EventSystem", typeof(EventSystem));
                es = esGo.GetComponent<EventSystem>();
                DontDestroyOnLoad(esGo);
            }

            FixEventSystem(es);
        }

        /// <summary>
        /// 【Q10】EventSystem 整形（不依赖移动端状态，PC 也能调用，幂等）。
        /// 【关键】`EventSystem.sendNavigationEvents = false`
        ///   —— 这是关闭 UGUI "自动方向键导航"的唯一开关。
        ///   关掉之后：方向键/摇杆只由项目自己的 UINavigator / MenuInput 读取，
        ///   不再出现两套导航各跳一格、或调滑块时焦点被弹回顶部。
        /// 指针（鼠标/触屏点击）不受影响，仍然正常。
        /// </summary>
        public static void FixEventSystem(EventSystem es)
        {
            if (es == null) return;

            // ① 关掉 UGUI 自动导航 —— 这条是 Q10 的根治点
            es.sendNavigationEvents = false;

            // ② 移动端才需要把旧输入模块换成新输入模块（触屏映射）
            if (Application.isMobilePlatform || ForceShowInEditor)
            {
                var legacy = es.GetComponent<StandaloneInputModule>();
                if (legacy != null) Destroy(legacy);

                var uiModule = es.GetComponent<InputSystemUIInputModule>();
                if (uiModule == null)
                {
                    uiModule = es.gameObject.AddComponent<InputSystemUIInputModule>();
                    uiModule.AssignDefaultActions();
                }
                else if (uiModule.actionsAsset == null)
                {
                    uiModule.AssignDefaultActions();
                }

                // 新模块默认会把 Navigate/Submit/Cancel 绑到 Gamepad，
                // 即使 sendNavigationEvents=false 也建议摘掉，避免它抢按键事件
                uiModule.move = null;
                uiModule.submit = null;
                uiModule.cancel = null;
            }
        }

        /// <summary>
        /// 【Q10】任何平台都要跑一次的 EventSystem 整形入口。
        /// 用 RuntimeInitializeOnLoadMethod 而不是挂在本脚本上 ——
        /// 因为本脚本在 PC 上会自己 Destroy，挂在它身上就永远跑不到。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void RegisterUiNavigationFix()
        {
            var es = EventSystem.current;
            if (es != null) FixEventSystem(es);
        }

        // ------------------------------------------------------------
        // 构建 UI
        // ------------------------------------------------------------
        private void BuildRoot()
        {
            if (_built) return;
            _built = true;

            var canvasGo = new GameObject("MobileTouchCanvas",
                typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            DontDestroyOnLoad(canvasGo);

            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // 比所有面板（最高 5100）都高，否则被赛事/花名册面板盖住
            _canvas.sortingOrder = 6000;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            _root = canvasGo;
            // 战斗操作区（摇杆 + 6 个动作键）：只在 Battle/Paused 时显示，菜单里藏起来
            _combatRoot = new GameObject("CombatControls", typeof(RectTransform));
            _combatRoot.transform.SetParent(canvasGo.transform, false);
            var crt = (RectTransform)_combatRoot.transform;
            crt.anchorMin = Vector2.zero;
            crt.anchorMax = Vector2.one;
            crt.offsetMin = Vector2.zero;
            crt.offsetMax = Vector2.zero;

            BuildStick(_combatRoot.transform);
            BuildButtons(_combatRoot.transform);
            BuildGlobalButtons(canvasGo.transform);

            _combatRoot.SetActive(false);   // 首帧先藏，Update 里按状态决定
        }

        /// <summary>菜单里也需要的键（暂停 / 返回），常驻显示</summary>
        private void BuildGlobalButtons(Transform parent)
        {
            // 暂停：手机没有 Esc，必须给一个。锚点=右上角
            AddTopRightButton(parent, "BtnPause", "<Gamepad>/start", "Ⅱ",
                new Vector2(-90f, -90f), 120f, new Color(0.35f, 0.35f, 0.38f));

            // 返回/取消：手机没有 B 键。EventSystem 的 Cancel 绑 buttonEast，
            //   能撤销当前选中的 UGUI 控件；但"面板级返回"仍由各面板自己读 K/Esc，
            //   手机上没有这些键 —— 见 M26 待主人项。
            AddTopRightButton(parent, "BtnBack", "<Gamepad>/buttonEast", "返",
                new Vector2(-90f, -230f), 120f, new Color(0.45f, 0.40f, 0.40f));
        }

        private void Update()
        {
            // 只有真正在战斗中（含暂停）才显示战斗键，避免菜单被摇杆挡住
            bool inBattle = false;
            var gm = GameManager.Instance;
            if (gm != null)
            {
                var st = gm.CurrentGameState;
                inBattle = st == GameState.Battle || st == GameState.Paused;
            }

            if (_combatRoot != null && _combatRoot.activeSelf != inBattle)
                _combatRoot.SetActive(inBattle);
        }

        /// <summary>左下角摇杆：外层圆底盘 + 内层可推的圆点（OnScreenStick 挂在圆点上）</summary>
        private void BuildStick(Transform parent)
        {
            var area = NewRect("StickArea", parent);
            var art = area.gameObject.AddComponent<Image>();
            art.sprite = MakeCircleSprite();
            art.color = new Color(1f, 1f, 1f, buttonAlpha * 0.55f);
            art.raycastTarget = false;
            area.anchorMin = area.anchorMax = Vector2.zero;
            area.pivot = new Vector2(0.5f, 0.5f);
            area.anchoredPosition = new Vector2(120f + stickSize * 0.5f, 120f + stickSize * 0.5f);
            area.sizeDelta = new Vector2(stickSize, stickSize);

            var knob = NewRect("StickKnob", area);
            var knobArt = knob.gameObject.AddComponent<Image>();
            knobArt.sprite = MakeCircleSprite();
            knobArt.color = new Color(1f, 1f, 1f, buttonAlpha + 0.25f);
            knobArt.raycastTarget = true;   // 必须能接收指针，否则推不动
            knob.anchorMin = knob.anchorMax = new Vector2(0.5f, 0.5f);
            knob.pivot = new Vector2(0.5f, 0.5f);
            knob.anchoredPosition = Vector2.zero;
            knob.sizeDelta = new Vector2(stickKnobSize, stickKnobSize);

            var stick = knob.gameObject.AddComponent<OnScreenStick>();
            stick.controlPath = "<Gamepad>/leftStick";
            stick.movementRange = stickSize * 0.5f * stickTravelRatio;
        }

        /// <summary>右下角动作键 + 右上角暂停键</summary>
        private void BuildButtons(Transform parent)
        {
            // 右侧键位：菱形排布（锚点=右下角，pivot=中心，x 为负离右边缘的距离）
            // 【布局约束】x 必须 <= -(半径 + 边距)，否则按键会溢出屏幕右侧（首版就这么翻车过）
            AddButton(parent, "BtnJump", "<Gamepad>/buttonSouth", "跳", new Vector2(-260f, 155f), 175f,
                new Color(0.30f, 0.72f, 0.42f));
            AddButton(parent, "BtnAttack", "<Gamepad>/buttonWest", "攻", new Vector2(-420f, 300f), 175f,
                new Color(0.85f, 0.35f, 0.32f));
            AddButton(parent, "BtnSpecial", "<Gamepad>/buttonNorth", "杀", new Vector2(-265f, 445f), 175f,
                new Color(0.62f, 0.42f, 0.86f));
            AddButton(parent, "BtnShield", "<Gamepad>/leftTrigger", "盾", new Vector2(-120f, 310f), 140f,
                new Color(0.35f, 0.60f, 0.88f));
            AddButton(parent, "BtnGrab", "<Gamepad>/rightShoulder", "抓", new Vector2(-480f, 140f), 140f,
                new Color(0.88f, 0.66f, 0.28f));
            AddButton(parent, "BtnTaunt", "<Gamepad>/dpad/up", "嘲", new Vector2(-120f, 480f), 130f,
                new Color(0.55f, 0.55f, 0.60f));
        }

        private GameObject AddButton(Transform parent, string name, string controlPath, string label,
            Vector2 anchoredPos, float size, Color color)
        {
            var rt = NewRect(name, parent);
            // 默认锚点=右下角；右上角的键由 AddTopRightButton 覆写
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
            return BuildButtonBody(rt, controlPath, label, anchoredPos, size, color);
        }

        private GameObject AddTopRightButton(Transform parent, string name, string controlPath, string label,
            Vector2 anchoredPos, float size, Color color)
        {
            var rt = NewRect(name, parent);
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
            return BuildButtonBody(rt, controlPath, label, anchoredPos, size, color);
        }

        private GameObject BuildButtonBody(RectTransform rt, string controlPath, string label,
            Vector2 anchoredPos, float size, Color color)
        {
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(size, size);

            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = MakeCircleSprite();
            var c = color;
            c.a = buttonAlpha;
            img.color = c;
            img.raycastTarget = true;

            var btn = rt.gameObject.AddComponent<OnScreenButton>();
            btn.controlPath = controlPath;

            // 文字标签
            var tgo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            tgo.transform.SetParent(rt, false);
            var trt = tgo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            var tmp = tgo.GetComponent<TextMeshProUGUI>();
            // 必须显式指定中文字体：TMP 默认 LiberationSans SDF 不含 CJK，会显示方块
            tmp.font = UISkin.BodyFont(null);
            tmp.text = label;
            tmp.fontSize = size * 0.42f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = new Color(1f, 1f, 1f, 0.92f);
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            return rt.gameObject;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>生成一张圆形贴图（不依赖任何美术资源，保证空工程也能跑）</summary>
        private static Sprite _circle;
        private static Sprite MakeCircleSprite()
        {
            if (_circle != null) return _circle;

            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float r = S * 0.5f;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - r;
                    float dy = y + 0.5f - r;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    // 1.5px 边缘柔化，避免锯齿
                    float a = Mathf.Clamp01((r - d) / 1.5f);
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);

            _circle = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f);
            _circle.name = "MobileTouchCircle";
            return _circle;
        }

        // ------------------------------------------------------------
        // 对外：手动开关（调试 / 未来做"仅在战斗中显示"的开关）
        // ------------------------------------------------------------
        public void SetVisible(bool on)
        {
            if (_root != null) _root.SetActive(on);
        }

        /// <summary>【调试】编辑器里手动拉起，配合 ForceShowInEditor</summary>
        public static MobileTouchControls EnsureForDebug()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("[MobileTouchControls]");
            Instance = go.AddComponent<MobileTouchControls>();
            return Instance;
        }
    }
}
