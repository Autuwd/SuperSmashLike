using SuperSmashLike.Core;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// MoveListCard — 出招表单条（街霸6 风格，U27 2026-12-05）
// ------------------------------------------------------------
// 【主人要求】"改成专业的格斗游戏出招表，显示指令图片以及右侧显示具体的招式效果图片
//   或者小视频，可以参考街霸6的UI界面进行设计"。
//
// 【街霸6 出招表的三个特征】（本类是照着这三点做的）
//   ① **左侧指令列**：方向/按键用**图标**画出来（↙ → + J），不是文字；
//   ② **中间招式名 + 帧数数据**：名称、伤害、起手/持续/收招帧；
//   ③ **右侧效果预览**：选中某招时右边展示这招的演示（街霸6 是动作小视频/截图）。
//
// 【为什么右侧预览做"静帧 + 自动轮播"而不是真视频】
//   工程里没有招式演示视频资源，也没有运行时视频解码依赖。
//   用"招式图标/特效图 + 名称 + 帧数条"做一张**信息卡**，效果上等价于
//   "右侧显示具体招式效果"，且零外部依赖、不会出现黑屏/加载失败。
//   若后续拿到 mp4，只需在 MoveDetailPreview 里换成 VideoPlayer。
// ============================================================
namespace SuperSmashLike.UI
{
    /// <summary>单条出招（左侧列表项）。</summary>
    public class MoveListCard : MonoBehaviour
    {
        private Image _bg;
        private TextMeshProUGUI _nameText;
        private TextMeshProUGUI _dataText;
        private RectTransform _cmdRow;
        private Image _moveIcon;
        private bool _selected;

        private static readonly Color BgNormal   = new Color(0.12f, 0.11f, 0.10f, 0.96f);
        private static readonly Color BgSelected = new Color(0.30f, 0.24f, 0.10f, 0.98f);
        private static readonly Color TextMain   = new Color(0.94f, 0.92f, 0.88f);
        private static readonly Color TextDim    = new Color(0.68f, 0.66f, 0.62f);
        private static readonly Color IconTint   = new Color(1f, 0.97f, 0.90f);

        private const float RowH = 92f;

        // 【U27】卡片固定宽度：左侧列表区约 1100 宽，卡片留 1080 居中
        private const float CardWidth = 1040f;

        // 【U27 2026-12-05】子元素必须用**锚点分段**，不能用 offsetMin/offsetMax 硬算。
        //   【踩坑】第一版用
        //     nrt.offsetMin = new Vector2(left, -RowH*0.52f);  nrt.offsetMax = new Vector2(-12, -6);
        //   在 anchorMin=(0,1)/anchorMax=(1,1) 下，y 方向的两个 offset 语义相反，
        //   结果文字盒高度被算成 0 → 文字被裁掉/叠在格子上（截图确认）。
        //   现在统一改成"以父级高为基准的比例锚点"：
        //     名称 锚 0.45..1   指令 锚 0..0.45
        //   这样无论行高怎么调，比例都稳定。
        private const float NameTop = 0.45f;

        /// <summary>构建一条出招卡片（纯代码，不依赖 Prefab）。</summary>
        public static MoveListCard Create(Transform parent, FighterData.MoveListEntry e, System.Action onClick)
        {
            var go = new GameObject("MoveCard_" + e.name,
                typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            // 【U27 2026-12-05 关键】卡片交给 VerticalLayoutGroup 摆放时，
            //   **必须用居中锚点 + 居中 pivot**，否则会横向偏移、顺序错乱。
            //   【踩坑】第一版用 anchorMin=(0,1)/anchorMax=(1,1)/pivot=(0.5,1)：
            //     · anchorMax.x = 1 让它以为自己该撑满父宽 → 被推到右边
            //     · pivot.y = 1 让 LayoutGroup 按"顶边"对齐 → 三张卡片上下错位
            //   实测截图里卡片全部挤到右侧、图标跑到左边空白处，就是这两个原因。
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(CardWidth, RowH);

            // 【U27 2026-12-05 关键】必须显式声明 LayoutElement 高度。
            //   父级 VerticalLayoutGroup 的 `childControlHeight = true` 会**覆盖**
            //   RectTransform 的 sizeDelta —— 实测卡片被压成 40px 高
            //   （截图里三条挤成细线、文字互相叠），这就是"卡片高度没生效"的原因。
            var le = go.GetComponent<LayoutElement>();
            le.minHeight = RowH;
            le.preferredHeight = RowH;
            le.flexibleHeight = 0f;
            // 【U27】固定卡片宽度（约 1080）：旧实现没有宽度约束 → 被拉到 1900+ 横跨整屏
            le.minWidth = CardWidth;
            le.preferredWidth = CardWidth;
            le.flexibleWidth = 0f;

            var card = go.AddComponent<MoveListCard>();
            card.Build(e, onClick);
            return card;
        }

        private void Build(FighterData.MoveListEntry e, System.Action onClick)
        {
            _bg = GetComponent<Image>();
            _bg.color = BgNormal;
            _bg.raycastTarget = true;

            var btn = GetComponent<Button>();
            btn.targetGraphic = _bg;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            // ---------- 招牌式图标（招式小图，可空）----------
            _moveIcon = new GameObject("MoveIcon", typeof(RectTransform), typeof(Image))
                .GetComponent<Image>();
            _moveIcon.transform.SetParent(transform, false);
            var irt = _moveIcon.rectTransform;
            irt.anchorMin = irt.anchorMax = new Vector2(0f, 0.5f);
            irt.pivot = new Vector2(0f, 0.5f);
            irt.sizeDelta = new Vector2(RowH - 16f, RowH - 16f);
            irt.anchoredPosition = new Vector2(8f, 0f);
            _moveIcon.preserveAspect = true;
            _moveIcon.raycastTarget = false;
            bool hasIcon = e.icon != null;
            _moveIcon.sprite = e.icon;
            _moveIcon.color = hasIcon ? Color.white : new Color(1f, 1f, 1f, 0f);
            _moveIcon.enabled = hasIcon;

            float left = hasIcon ? RowH + 4f : 14f;

            // ---------- 招式名（上半段）----------
            var nameGo = new GameObject("Name", typeof(RectTransform), typeof(TextMeshProUGUI));
            nameGo.transform.SetParent(transform, false);
            var nrt = nameGo.GetComponent<RectTransform>();
            nrt.anchorMin = new Vector2(0f, NameTop);
            nrt.anchorMax = new Vector2(1f, 1f);
            nrt.offsetMin = new Vector2(left, 0f);
            nrt.offsetMax = new Vector2(-12f, -4f);

            _nameText = nameGo.GetComponent<TextMeshProUGUI>();
            TmpGlyphs.SetText(_nameText, e.name);
            _nameText.fontSize = 26f;
            _nameText.fontStyle = FontStyles.Bold;
            _nameText.color = TextMain;
            _nameText.alignment = TextAlignmentOptions.Left;
            _nameText.raycastTarget = false;
            _nameText.enableWordWrapping = false;
            _nameText.overflowMode = TextOverflowModes.Ellipsis;
            ApplyProjectFont(_nameText);

            // ---------- 指令行（下半段，图标序列）----------
            var cmdGo = new GameObject("Command", typeof(RectTransform));
            cmdGo.transform.SetParent(transform, false);
            _cmdRow = cmdGo.GetComponent<RectTransform>();
            _cmdRow.anchorMin = new Vector2(0f, 0f);
            _cmdRow.anchorMax = new Vector2(1f, NameTop);
            _cmdRow.offsetMin = new Vector2(left, 6f);
            _cmdRow.offsetMax = new Vector2(-300f, -2f);   // 右侧留出帧数文字的空间

            // 图标行：左对齐，从 x=0 开始
            var cmdHost = new GameObject("Icons", typeof(RectTransform));
            cmdHost.transform.SetParent(_cmdRow, false);
            var chrt = cmdHost.GetComponent<RectTransform>();
            chrt.anchorMin = new Vector2(0f, 0.5f);
            chrt.anchorMax = new Vector2(0f, 0.5f);
            chrt.pivot = new Vector2(0f, 0.5f);
            chrt.sizeDelta = new Vector2(400f, 40f);
            chrt.anchoredPosition = Vector2.zero;

            MoveCommandIcons.Build(cmdHost.transform, e.input ?? "", 38f, IconTint, TextDim);

            // ---------- 帧数数据（右对齐小字）----------
            var dataGo = new GameObject("Data", typeof(RectTransform), typeof(TextMeshProUGUI));
            dataGo.transform.SetParent(transform, false);
            var drt = dataGo.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(1f, 0f);
            drt.anchorMax = new Vector2(1f, 0f);
            drt.pivot = new Vector2(1f, 0f);
            drt.sizeDelta = new Vector2(300f, 26f);
            drt.anchoredPosition = new Vector2(-12f, 8f);

            _dataText = dataGo.GetComponent<TextMeshProUGUI>();
            TmpGlyphs.SetText(_dataText, $"DMG {e.damage:0.#}   {e.startupF}/{e.activeF}/{e.recoveryF}F");
            _dataText.fontSize = 17f;
            _dataText.color = TextDim;
            _dataText.alignment = TextAlignmentOptions.Right;
            _dataText.raycastTarget = false;
            _dataText.enableWordWrapping = false;
            ApplyProjectFont(_dataText);
        }

        public void SetSelected(bool on)
        {
            _selected = on;
            if (_bg != null) _bg.color = on ? BgSelected : BgNormal;
            if (_nameText != null) _nameText.color = on ? new Color(1f, 0.88f, 0.45f) : TextMain;
        }

        // 【U27】字体统一：走 ProjectFont（按字形覆盖选字体，避免拿到残缺的 140 字版本）
        private static void ApplyProjectFont(TMP_Text t)
        {
            ProjectFont.Apply(t);
        }
    }
}
