using SuperSmashLike.Core;
using TMPro;
using UnityEngine;

namespace SuperSmashLike.Training
{
    public class TrainingHud : MonoBehaviour
    {
        [Header("UI")]
        public TextMeshProUGUI p1DamageText;
        public TextMeshProUGUI p2DamageText;
        public TextMeshProUGUI comboText;
        public TextMeshProUGUI hintText;

        private FighterController p1;
        private FighterController p2;

        [Header("Damage Popup")]
        [Tooltip("伤害飘字颜色")]
        public Color popupColor = new Color(1f, 0.85f, 0.2f, 1f);

        private Canvas _canvas;
        private TMP_FontAsset _popupFont;

        private void Start()
        {
            _canvas = GetComponentInParent<Canvas>();
            _popupFont = hintText != null ? hintText.font : null;

            if (comboText != null)
                comboText.text = "Combo: 0";
            if (hintText != null)
                hintText.text = "Esc 菜单   R 重置   T CPU   I 无敌   H HUD   F 摆位";

            // ============================================================
            // 【Q16 复修 2026-12-05】底部三块 UI 必须分层，不能都压在屏幕最底
            // ------------------------------------------------------------
            // 现象（主人截图）：`Esc 菜单 R 重置 T CPU…` 与下面那行
            //   `切页 选择 确认 关闭` 完全重叠，糊成一团。
            // 根因：三条 UI 各自按自己的锚点贴底：
            //   · TrainingHud.hintText  anchorY = 0.02（几乎贴底）
            //   · TrainingInputDisplay  bottomMargin = 96
            //   · KeyHintBar            也贴底（已在 KeyHintBar 里对训练态关闭）
            //   而 hintText 的 size 用的是**比例** (0.9, 0.08) 配**点锚点**，
            //   实际高度会随分辨率浮动，落点正好压住输入条。
            // 修法：改成**像素级**布局并显式分层（自下而上）：
            //   输入条  y=110 .. 186（高 76）
            //   快捷键行 y=64  高 34        ← 在输入条下方，不再重叠
            //   帧数据/其它保持原位
            // ============================================================
            // 【Q17 复修 2026-12-05】训练 HUD 的信息块必须避开三处既有 UI
            // ------------------------------------------------------------
            // 已存在的占位：
            //   · 左下角输入罗盘 + 输入条：x≈24..560、y≈64..200
            //   · 左下角 P1FrameMeter/P2FrameMeter：x≈60、y≈100..340（帧数据面板）
            //   · 左上角 DamageDisplay 菱形：x≈120..320、y≈900..1050
            // 旧实现把 P1/P2/Combo 放在 (24,300)/(24,250)/(24,200)，
            //   正好压住帧数据面板与输入条 —— 所以会看到文字互相叠。
            //
            // 【关键坑】不能用"屏幕中心"锚点：
            //   TrainingHudRoot 的 sizeDelta 是 **0×0**（场景里是个空 RectTransform），
            //   以它为父做 (0.5,0.5) 锚点 + anchoredPosition，世界坐标会被算到
            //   y≈1396（远超 1080 屏幕高度）→ 文字渲染到屏幕外，看起来"消失了"。
            //   所以这里改用**父节点的比例锚点**（0..1 之间），
            //   与父节点尺寸无关，换分辨率也稳定。
            // 布局：左侧 12% 宽处，纵向 82% / 76% / 70%（屏幕中上部空白带）。
            FixInfoBlock(p1DamageText, new Vector2(0.14f, 0.82f), TextAlignmentOptions.Left);
            FixInfoBlock(p2DamageText, new Vector2(0.14f, 0.76f), TextAlignmentOptions.Left);
            FixInfoBlock(comboText,     new Vector2(0.14f, 0.70f), TextAlignmentOptions.Left);

            // 【Q17 复修】帧数据面板（FrameMeter）也占着左下角：
            //   实测两块都是 world x=10..1010、y=110..300 —— 宽 1000 直接横跨半个屏幕，
            //   把输入罗盘与输入条整片盖住（截图里那片半透明灰色带就是它）。
            //   这里把它们缩到 560 宽，并靠右侧竖排（x 从 0.56 起），
            //   与左侧的输入区彻底分开。
            FixFrameMeters();

            if (hintText != null)
            {
                var rt = hintText.rectTransform;
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 0f);
                rt.pivot = new Vector2(0.5f, 0f);
                rt.anchoredPosition = new Vector2(0f, HintBarY);
                rt.sizeDelta = new Vector2(-80f, HintBarH);

                hintText.alignment = TextAlignmentOptions.Center;
                hintText.fontSize = 22f;
                hintText.enableWordWrapping = false;
            }

            // 【M18-B3】按键显示条：挂在同一 Canvas 下，由 HUD 开关一起隐藏。
            EnsureInputDisplay();
        }

        // 底部像素级分层常量（改这里就能整体上下挪）
        private const float HintBarY = 64f;    // 快捷键行：距底 64px
        private const float HintBarH = 34f;    // 快捷键行高度

        /// <summary>【Q17】重排两个帧数据面板，避免与左下角输入区重叠。</summary>
        private static void FixFrameMeters()
        {
            // 【Q17 复修 2026-12-05】这两块面板实测宽度 1000、横跨半个屏幕，
            //   无论挪到哪里都会压住别的东西（先压输入条、挪走后压底部按钮行）。
            //   它们本身是"训练帧数据"，属于**按需开启的诊断面板**，
            //   默认就该关着（TrainingModeController 的「帧数据」开关会再打开它）。
            //   所以这里统一：默认隐藏 + 缩到 560 宽并靠右下，
            //   由 TrainingModeController 的 FrameDataOn 决定何时显示。
            var meters = UnityEngine.Object.FindObjectsOfType<FrameMeter>(true);
            for (int i = 0; i < meters.Length; i++)
            {
                var fm = meters[i];
                if (fm == null) continue;

                var rt = fm.transform as RectTransform;
                if (rt == null) continue;

                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.sizeDelta = new Vector2(560f, 110f);

                // P1 在上、P2 在下，贴右下（不与底部按钮行/提示行相交）
                int pid = fm.playerIndex;
                rt.anchoredPosition = new Vector2(120f, pid == 0 ? -180f : -300f);

                // 默认隐藏：交给「帧数据」开关显式打开
                if (fm.gameObject.activeSelf) fm.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// 【Q17】把 HUD 信息块固定到指定的**比例锚点**位置。
        /// 零尺寸的 TMP 会溢出渲染、与相邻文字重叠，必须先给定尺寸；
        /// 用比例锚点（0..1）可避免父节点 0×0 尺寸导致的世界坐标错乱。
        /// </summary>
        private static void FixInfoBlock(TMPro.TextMeshProUGUI t, Vector2 anchorNorm,
            TextAlignmentOptions align = TextAlignmentOptions.Left)
        {
            if (t == null) return;

            var rt = t.rectTransform;
            rt.anchorMin = anchorNorm;
            rt.anchorMax = anchorNorm;
            rt.pivot = new Vector2(0f, 0.5f);      // 左对齐：文字向右生长
            rt.anchoredPosition = Vector2.zero;    // 锚点已表达位置
            rt.sizeDelta = new Vector2(320f, 34f);

            t.alignment = align;
            t.fontSize = 22f;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Overflow;
        }

        /// <summary>【M18-B3】确保输入显示条存在（幂等）。</summary>
        private void EnsureInputDisplay()
        {
            if (GetComponentInChildren<TrainingInputDisplay>(true) != null) return;

            var parent = transform as RectTransform;
            if (parent == null) return;

            var go = new GameObject("TrainingInputDisplay", typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            // 【Q16】放在快捷键行**上方**：HintBarY(64) + HintBarH(34) + 间距 12 = 110
            rt.anchoredPosition = new Vector2(0f, HintBarY + HintBarH + 12f);
            rt.sizeDelta = new Vector2(420f, 76f);

            go.AddComponent<TrainingInputDisplay>();
        }

        // 【做什么】每次激活时重新绑定斗士引用与受击事件
        // 【为什么用 OnEnable 而不是 Start】训练重进（退出→再进）时斗士会销毁重建，
        //   Start 只跑一次会留下死引用；HUD 根每次激活都重新绑定，
        //   H 键开关 HUD 也走同一路径，订阅/解绑成对，不会重复订阅
        private void OnEnable()
        {
            UnbindFighters();   // 防御：先清旧订阅，避免重复订阅导致伤害飘字/文本异常
            BindFighters();
        }

        private void OnDisable()
        {
            UnbindFighters();
        }

        private void BindFighters()
        {
            foreach (var f in FindObjectsOfType<FighterController>())
            {
                if (f.playerID == 0) p1 = f;
                if (f.playerID == 1) p2 = f;
            }

            if (p1 != null)
                p1.OnDamaged += OnP1Damaged;
            if (p2 != null)
                p2.OnDamaged += OnP2Damaged;
        }

        private void UnbindFighters()
        {
            if (p1 != null)
                p1.OnDamaged -= OnP1Damaged;
            if (p2 != null)
                p2.OnDamaged -= OnP2Damaged;
            p1 = null;
            p2 = null;
        }

        private void OnP1Damaged(float dmg, FighterController attacker)
        {
            if (p1 != null && p1DamageText != null)
                p1DamageText.text = $"P1: {p1.CurrentDamage:F1}%";
            SpawnPopup(p1, dmg, attacker);
            UpdateCombo();
        }

        private void OnP2Damaged(float dmg, FighterController attacker)
        {
            if (p2 != null && p2DamageText != null)
                p2DamageText.text = $"P2: {p2.CurrentDamage:F1}%";
            SpawnPopup(p2, dmg, attacker);
            UpdateCombo();
        }

        // 【做什么】在受击者头顶生成伤害飘字
        // 【注意】仅真实命中才飘字：attacker 非空（排除 ResetToSpawn 时 attacker=null 的自伤广播）
        private void SpawnPopup(FighterController victim, float dmg, FighterController attacker)
        {
            if (attacker == null || dmg <= 0f) return;
            if (_canvas == null) _canvas = GetComponentInParent<Canvas>();
            if (_canvas == null) return;
            DamagePopup.Spawn(_canvas, victim, dmg, _popupFont, popupColor);
        }

        private void UpdateCombo()
        {
            if (comboText == null) return;
            int c = 0;
            if (p1 != null) c = Mathf.Max(c, p1.comboStep);
            if (p2 != null) c = Mathf.Max(c, p2.comboStep);
            comboText.text = $"Combo: {c}";
        }

        private void Update()
        {
            // 【自愈】引用失效（斗士被未经根激活切换的重建替换）→ 重新绑定
            if (p1 == null || p2 == null)
            {
                UnbindFighters();
                BindFighters();
            }

            if (p1 != null && p1DamageText != null)
                p1DamageText.text = $"P1: {p1.CurrentDamage:F1}%";
            if (p2 != null && p2DamageText != null)
                p2DamageText.text = $"P2: {p2.CurrentDamage:F1}%";
            UpdateCombo();
        }
    }
}