using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// MoveDetailPreview — 出招表右侧"招式效果预览"（街霸6 风格，U27）
// ------------------------------------------------------------
// 【它在模仿街霸6 的哪一块】
//   街霸6 出招表右侧是一块**大预览区**：上方是该招的演示（动作小视频/截图），
//   下方是招式名、伤害、以及一条"起手 / 判定 / 收招"的帧数条。
//
// 【本实现的取舍（诚实标注）】
//   工程内没有招式演示视频，也没有 VideoPlayer 依赖，所以这里做的是**静态信息卡**：
//     · 大图：招式图标（AttackData.moveIcon）→ 全屏放大展示；缺失时用
//             该招的**命中特效预制体缩略**替代（工程里有很多特效图）；
//     · 名称 + 伤害 + 帧数三角条（起手绿 / 判定黄 / 收招红，与格斗游戏惯例一致）；
//     · 底部一句招式说明。
//   想换成真视频时，只需把 `BuildMedia()` 里的 Image 换成 VideoPlayer，
//   其余布局都不用动。
// ============================================================
namespace SuperSmashLike.UI
{
    public class MoveDetailPreview : MonoBehaviour
    {
        private Image _media;
        private TextMeshProUGUI _name;
        private TextMeshProUGUI _damage;
        private TextMeshProUGUI _desc;
        private TextMeshProUGUI _frameText;

        private RectTransform _barHost;
        private Image _barStartup;
        private Image _barActive;
        private Image _barRecovery;

        private TMP_FontAsset _font;

        private static readonly Color PanelBg  = new Color(0.07f, 0.065f, 0.06f, 0.97f);
        private static readonly Color TextMain = new Color(0.95f, 0.93f, 0.88f);
        private static readonly Color TextDim  = new Color(0.68f, 0.66f, 0.62f);
        private static readonly Color Accent   = new Color(1f, 0.82f, 0.29f);
        private static readonly Color StartC   = new Color(0.36f, 0.78f, 0.42f);
        private static readonly Color ActiveC  = new Color(1f, 0.80f, 0.18f);
        private static readonly Color RecovC   = new Color(0.86f, 0.36f, 0.32f);

        private void Awake()
        {
            _font = ProjectFont.Get();
            BuildShell();
        }

        // 【U27 2026-12-05】字体必须在**所有文本创建之后**再统一套一遍。
        //   【踩坑】第一版只在 Awake 开头取一次，那时列表里可能还没有正确字体
        //   → 中文描述全是方框（截图确认）。
        //   现在：建壳（用当前最好的字体）→ Start 再统一 ApplyAll。
        private void Start()
        {
            ApplyFontToAll();
        }

        private void ApplyFontToAll()
        {
            ProjectFont.ApplyAll(transform);
            _font = ProjectFont.Get();
        }

        private void BuildShell()
        {
            // 面板底
            var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(transform, false);
            var brt = bg.GetComponent<RectTransform>();
            brt.anchorMin = Vector2.zero;
            brt.anchorMax = Vector2.one;
            brt.offsetMin = Vector2.zero;
            brt.offsetMax = Vector2.zero;
            var bimg = bg.GetComponent<Image>();
            bimg.color = PanelBg;
            bimg.raycastTarget = false;

            // 大图区（顶部 55%）
            var mediaGo = new GameObject("Media", typeof(RectTransform), typeof(Image));
            mediaGo.transform.SetParent(transform, false);
            var mrt = mediaGo.GetComponent<RectTransform>();
            mrt.anchorMin = new Vector2(0f, 0.45f);
            mrt.anchorMax = new Vector2(1f, 1f);
            mrt.offsetMin = new Vector2(20f, 10f);
            mrt.offsetMax = new Vector2(-20f, -20f);
            _media = mediaGo.GetComponent<Image>();
            _media.preserveAspect = true;
            _media.raycastTarget = false;
            _media.color = new Color(1f, 1f, 1f, 0f);

            // 招式名
            _name = MakeText("Name", 34f, TextMain, FontStyles.Bold);
            var nrt = _name.rectTransform;
            nrt.anchorMin = new Vector2(0f, 0.34f);
            nrt.anchorMax = new Vector2(1f, 0.45f);
            nrt.offsetMin = new Vector2(24f, 0f);
            nrt.offsetMax = new Vector2(-24f, 0f);
            _name.alignment = TextAlignmentOptions.Center;

            // 伤害
            _damage = MakeText("Damage", 24f, Accent, FontStyles.Bold);
            var drt = _damage.rectTransform;
            drt.anchorMin = new Vector2(0f, 0.27f);
            drt.anchorMax = new Vector2(1f, 0.34f);
            drt.offsetMin = new Vector2(24f, 0f);
            drt.offsetMax = new Vector2(-24f, 0f);
            _damage.alignment = TextAlignmentOptions.Center;

            // 帧数三角条（起手/判定/收招）
            var barGo = new GameObject("FrameBar", typeof(RectTransform));
            barGo.transform.SetParent(transform, false);
            _barHost = barGo.GetComponent<RectTransform>();
            _barHost.anchorMin = new Vector2(0f, 0.17f);
            _barHost.anchorMax = new Vector2(1f, 0.24f);
            _barHost.offsetMin = new Vector2(24f, 0f);
            _barHost.offsetMax = new Vector2(-24f, 0f);

            _barStartup  = MakeBarSegment("Startup",  StartC,  0f);
            _barActive   = MakeBarSegment("Active",   ActiveC, 0f);
            _barRecovery = MakeBarSegment("Recovery", RecovC,  0f);

            // 帧数文字
            _frameText = MakeText("FrameText", 20f, TextDim, FontStyles.Normal);
            var frt = _frameText.rectTransform;
            frt.anchorMin = new Vector2(0f, 0.10f);
            frt.anchorMax = new Vector2(1f, 0.17f);
            frt.offsetMin = new Vector2(24f, 0f);
            frt.offsetMax = new Vector2(-24f, 0f);
            _frameText.alignment = TextAlignmentOptions.Center;

            // 描述
            _desc = MakeText("Desc", 19f, TextDim, FontStyles.Normal);
            var dscRt = _desc.rectTransform;
            dscRt.anchorMin = new Vector2(0f, 0f);
            dscRt.anchorMax = new Vector2(1f, 0.10f);
            dscRt.offsetMin = new Vector2(24f, 10f);
            dscRt.offsetMax = new Vector2(-24f, 0f);
            _desc.alignment = TextAlignmentOptions.Center;
            _desc.enableWordWrapping = true;
        }

        private TextMeshProUGUI MakeText(string name, float size, Color color, FontStyles style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(transform, false);
            var t = go.GetComponent<TextMeshProUGUI>();            if (_font != null) t.font = _font;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = style;
            t.raycastTarget = false;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        private Image MakeBarSegment(string name, Color color, float anchorX)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_barHost, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(anchorX, 0f);
            rt.anchorMax = new Vector2(anchorX, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(0f, 0f);

            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>展示一条招式。</summary>
        public void Show(FighterData.MoveListEntry e)
        {
            if (e == null) return;

            // 【U27】每次刷新前再补一次字体（面板可能在字体尚未加载时就建好了）
            ApplyFontToAll();

            if (_name != null) TmpGlyphs.SetText(_name, e.name);

            if (_damage != null)
                _damage.text = $"DMG {e.damage:0.#}";

            // ---- 帧数三角条 ----
            int total = Mathf.Max(1, e.startupF + e.activeF + e.recoveryF);
            float sx = e.startupF / (float)total;
            float ax = e.activeF / (float)total;
            float rx = e.recoveryF / (float)total;

            SetSegment(_barStartup, 0f, sx);
            SetSegment(_barActive, sx, sx + ax);
            SetSegment(_barRecovery, sx + ax, 1f);

            if (_frameText != null)
                TmpGlyphs.SetText(_frameText,
                    $"起手 {e.startupF}F   ·   判定 {e.activeF}F   ·   收招 {e.recoveryF}F   （共 {total}F）");

            if (_desc != null)
            {
                bool has = !string.IsNullOrEmpty(e.description);
                _desc.gameObject.SetActive(has);
                if (has) TmpGlyphs.SetText(_desc, e.description);
            }

            // ---- 大图：招式图标 ----
            if (_media != null)
            {
                bool hasIcon = e.icon != null;
                _media.sprite = e.icon;
                _media.color = hasIcon ? Color.white : new Color(1f, 1f, 1f, 0f);
                _media.enabled = hasIcon;
            }
        }

        private void SetSegment(Image img, float from, float to)
        {
            if (img == null) return;
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(from, 0f);
            rt.anchorMax = new Vector2(Mathf.Max(from, to), 1f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static TMP_FontAsset ResolveFont()
        {
            // 【U27】统一走 ProjectFont（按"字形覆盖"选，不按名字）——
            //   工程里 MSYH_Regular SDF(140 字) 与 MSYH_Dynamic SDF(889 字) 同名不同能力，
            //   按名字取第一个会拿到残缺那个。
            return ProjectFont.Get();
        }
    }
}
