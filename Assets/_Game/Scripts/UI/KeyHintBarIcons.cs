using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// KeyHintBarIcons — 底部提示条的"图标 + 文字"渲染器
// 职责：
//   1. 把 KeyHintBar 的纯文字提示换成「键位小图标 + 说明文字」的排布
//   2. 键盘/手柄两套图标自动切换（Synty InterfaceCore 的 Icons_Input）
// 架构位置：UI 层（KeyHintBar 的辅助组件）
//
// 【素材来源】Assets/Synty/InterfaceCore/Sprites/Icons_Input/
//   键盘 MouseKeyboard（19 种：方向/Enter/Tab/Space/鼠标）
//   Xbox/PlayStation/Switch（各 40+ 种：ABXY/LB/RB/十字键/摇杆）
//   每个图标有 _Clean（纯白线稿）与 _Underlay（带底衬）两个版本，
//   这里用 **Underlay** 版（自带深色底，压在暖色条上可读）。
//
// 【降级安全】任何图标缺失 → 自动退回纯文字（不报错、不留空框）。
// ============================================================
namespace SuperSmashLike.UI
{
    public class KeyHintBarIcons : MonoBehaviour
    {
        [Header("图标容器（横向排布）")]
        public RectTransform iconRow;

        [Header("说明文字")]
        public TMP_Text label;

        [Header("单个图标边长（像素）")]
        public float iconSize = 34f;

        [Header("图标间距")]
        public float iconGap = 8f;

        [Header("图标染色（Underlay 版是灰底白箭头，需提亮才能看清）")]
        public Color iconTint = new Color(1f, 1f, 1f, 1f);

        [Header("图标与说明文字之间的间距")]
        public float labelGap = 14f;

        private readonly List<GameObject> _spawned = new();
        private readonly List<Sprite> _cache = new();
        private static readonly Dictionary<string, Sprite> SpriteCache = new();

        /// <summary>上一次 SetHints 是否真的出现了图标（供 KeyHintBar 决定要不要显示大段文字）。</summary>
        public bool HasAnyIcon { get; private set; }

        // 上次内容签名：用于"内容没变就不重建"
        private string _lastSignature;

        private static string BuildSignature(HintEntry[] entries)
        {
            if (entries == null || entries.Length == 0) return string.Empty;
            var sb = new System.Text.StringBuilder();
            foreach (var e in entries)
                sb.Append(e.iconPath).Append('|').Append(e.iconPathB).Append('|')
                  .Append(e.caption).Append('|').Append(e.captionB).Append('|')
                  .Append(e.text).Append(';');
            return sb.ToString();
        }

        private static bool SignatureEquals(HintEntry[] entries, string signature)
            => string.Equals(BuildSignature(entries), signature, System.StringComparison.Ordinal);

        private static readonly string[] KeyBasePaths =
        {
            "Synty/InterfaceCore/Icons_Input",   // 若将来移到 Resources
        };

        // 直接按资产路径加载（编辑器/运行时都可用；打包时需把这些图进 Resources 或图集）
        private const string IconRoot = "Assets/Synty/InterfaceCore/Sprites/Icons_Input";

        #region 对外 API

        /// <summary>设置一组提示：每个条目 = 一个图标名 + 一段文字</summary>
        public void SetHints(params HintEntry[] entries)
        {
            // 【Q02 修复·性能与正确性】内容没变就直接返回。
            //   旧版每帧都销毁重建一遍，既产生大量 GC，又因为 Destroy 延迟到帧末
            //   导致新旧两批同时渲染（底部叠字）。
            if (SignatureEquals(entries, _lastSignature)) return;
            _lastSignature = BuildSignature(entries);

            DestroySpawned();

            HasAnyIcon = false;

            if (entries == null || entries.Length == 0) return;

            float x = 0f;
            bool anyIcon = false;

            // 【U34 2026-12-06】本条目的图标块宽度（单图标 / 成对图标 / 键帽）
            foreach (var e in entries)
            {
                if (string.IsNullOrEmpty(e.text)) continue;

                // ① 主图标（或键帽）
                var sp = e.icon != null ? e.icon : LoadIcon(e.iconPath);
                float blockStart = x;

                if (sp != null)
                {
                    var go = BuildIcon(sp, iconSize);
                    var rt = go.GetComponent<RectTransform>();
                    rt.anchoredPosition = new Vector2(x, 0f);
                    x += iconSize;
                    anyIcon = true;

                    // ② 键帽内符号：叠在键帽正中心（U34「J 是字符」→ 键帽 + 图内符号）
                    if (!string.IsNullOrEmpty(e.caption))
                        BuildCaption(e.caption, go.transform, iconSize);
                }

                // ③ 成对键帽：第二个键帽紧跟其后（↑ ↓ 并排，不再只画一个）
                if (!string.IsNullOrEmpty(e.captionB))
                {
                    var spB2 = e.icon != null ? e.icon : LoadIcon(e.iconPath);
                    if (spB2 != null)
                    {
                        x += iconGap * 0.35f;      // 成对键帽之间收紧，视觉上是一组
                        var goB = BuildIcon(spB2, iconSize);
                        var rtB = goB.GetComponent<RectTransform>();
                        rtB.anchoredPosition = new Vector2(x, 0f);
                        x += iconSize;

                        BuildCaption(e.captionB, goB.transform, iconSize);
                        anyIcon = true;
                    }
                }

                // ④ 成对图标（保留旧接口：两个不同的 sprite，如 ↑ 图 + ↓ 图）
                if (!string.IsNullOrEmpty(e.iconPathB))
                {
                    var spB = LoadIcon(e.iconPathB);
                    if (spB != null)
                    {
                        // 成对图标略窄，两枚并排后总宽约等于单图标，底部条不变长
                        float pairSize = iconSize * 0.86f;
                        // 若主图标缺失（只剩 B），从块起点开始画
                        if (sp == null) x = blockStart;
                        else x = blockStart + iconSize * 0.80f;

                        var goB = BuildIcon(spB, pairSize);
                        var rtB = goB.GetComponent<RectTransform>();
                        rtB.anchoredPosition = new Vector2(x, 0f);
                        x += pairSize;
                        anyIcon = true;
                    }
                }

                if (x > blockStart) x += iconGap;

                // 文字紧跟在图标后
                var txt = BuildText(e.text);
                var trt = txt.GetComponent<RectTransform>();
                float w = Mathf.Max(60f, txt.preferredWidth + 8f);
                trt.anchoredPosition = new Vector2(x + w * 0.5f, 0f);
                trt.sizeDelta = new Vector2(w, iconSize + 8f);
                x += w + labelGap;
            }

            // 整体居中：把内容左移一半宽度
            // 【Q02 修复】旧版只做水平居中，垂直方向沿用 iconRow 的中心 ——
            //   iconRow 若被拉伸成整条高度（anchors 0..1），图标会贴到条子中间偏上；
            //   这里统一把每项显式垂直居中，保证"图标 + 文字"在同一水平线。
            if (iconRow != null && _spawned.Count > 0)
            {
                float total = Mathf.Max(0f, x - labelGap);
                foreach (var go in _spawned)
                {
                    if (go == null) continue;
                    var rt = go.GetComponent<RectTransform>();
                    var p = rt.anchoredPosition;
                    rt.anchoredPosition = new Vector2(p.x - total * 0.5f, 0f);
                }
            }

            // 没有任何图标时，退化成纯文字（把整段文字写进 label）
            HasAnyIcon = anyIcon;

            if (!anyIcon && label != null)
            {
                var sb = new System.Text.StringBuilder();
                foreach (var e in entries)
                    if (!string.IsNullOrEmpty(e.text)) sb.Append(e.text).Append("    ");
                label.text = sb.ToString().Trim();
                label.enabled = true;
            }
            else if (label != null)
            {
                // 【Q02 修复】有图标时必须把大段文字关掉。
                //   旧版只写 label.enabled = false，但 KeyHintBar.UpdateVisibility 每帧
                //   又会把 hintText.enabled 置回 true 并写入整段文案 →
                //   结果是"逐条文字 + 整段文字"叠在同一行（实测底部出现叠字）。
                label.enabled = false;
                label.text = string.Empty;
            }
        }

        public struct HintEntry
        {
            public string iconPath;   // 相对 IconRoot 的路径，可空
            public string iconPathB;  // 【U34 2026-12-06】成对图标（↑↓ / ←→）的第二个，可空
            public string caption;    // 【U34】键帽内文字（字母键 J/K/1…），可空
            public string captionB;   // 【U34】成对键帽时第二个键帽的文字（↓ / → / E），可空
            public Sprite icon;       // 直接给 sprite（优先）
            public string text;

            public static HintEntry Make(string iconRelPath, string text)
                => new HintEntry { iconPath = iconRelPath, text = text };

            /// <summary>【U34】成对图标：如 ↑+↓ 合成一个"选择"条目，不再是单个箭头。</summary>
            public static HintEntry MakePair(string iconRelPathA, string iconRelPathB, string text)
                => new HintEntry { iconPath = iconRelPathA, iconPathB = iconRelPathB, text = text };

            /// <summary>
            /// 【U34 2026-12-06】键帽 + 图内符号（统一视觉的唯一入口）。
            /// 清单第 1/3/4 条抱怨的"图与字符混用"，根因是**两套载体**：
            ///   方向/回车走 Synty 的箭头图（黄色裸三角），字母键只能写文字，
            ///   于是同一行里一半是图、一半是字，颜色和形状都对不上。
            /// 做法：所有键位都用同一张键帽底（ICON_Input_PC_Button），
            ///   把 ↑ / ↓ / J / K / 空格 等符号戴进键帽正中。
            ///   → 形状一致（全是圆角键帽）、颜色一致（浅色键帽 + 深色字）。
            /// </summary>
            public static HintEntry Keycap(string keyCaption, string text)
                => new HintEntry { iconPath = KbKeycap, caption = keyCaption, text = text };

            /// <summary>
            /// 【U34】成对键帽：两个键帽并排，各戴一个符号（↑ ↓ / ← → / Q E）。
            /// 【为什么不用 Space 宽键帽】空格图本身是「横条 + 小方块」两段造型，
            ///   字符落在横条外的透明区，实测截图里完全看不见（11:13 复测）。
            ///   两个窄键帽并排既能"成对显示"，又保证字符落在实心键帽内。
            /// </summary>
            public static HintEntry KeycapPair(string keyCaptionA, string keyCaptionB, string text)
                => new HintEntry
                {
                    iconPath = KbKeycap,
                    caption = keyCaptionA,
                    captionB = keyCaptionB,
                    text = text
                };

            public static HintEntry TextOnly(string text)
                => new HintEntry { iconPath = null, text = text };
        }

        #endregion

        #region 构建

        private GameObject BuildIcon(Sprite sp, float size)
        {
            var go = new GameObject("HintIcon", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(iconRow != null ? iconRow : transform, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);    // 左对齐，便于按 x 累加
            rt.sizeDelta = new Vector2(size, size);

            var img = go.GetComponent<Image>();
            img.sprite = sp;
            img.type = Image.Type.Simple;
            img.preserveAspect = true;
            img.raycastTarget = false;

            // 【重点·图标要能被看清】
            //   Synty 的 _Underlay 版是「浅灰底 + 白线稿」，直接压在暖褐色条上
            //   白箭头几乎看不见（实测截图里几乎空）。这里把底衬提亮成暖金，
            //   线稿保持白 → 深底上形成明显对比。
            // 【U34 2026-12-06】键帽类图标（KbKeycap / KbKeycapWide）例外：
            //   它们要承载深色字符，染成金色会让「浅底深字」变成「金底金字」看不清，
            //   所以键帽保持本身的白/灰底（iconTint 白色），字符才有对比度。
            var th = UISkin.Theme;
            bool isKeycap = sp.name == KeycapSpriteName;
            img.color = isKeycap
                ? Color.white
                : (iconTint != Color.white
                    ? iconTint
                    : (th != null ? new Color(th.accent.r, th.accent.g, th.accent.b, 1f) : Color.white));

            _spawned.Add(go);
            return go;
        }

        /// <summary>
        /// 【U34】把键帽文字换算成"显示宽度单位"：CJK/全角记 2，ASCII/半角记 1。
        /// 用于反推能放进键帽的字号（只数 Length 会把「空格」算窄，撑破键帽）。
        /// </summary>
        private static float CaptionWidthUnits(string s)
        {
            if (string.IsNullOrEmpty(s)) return 1f;
            float sum = 0f;
            foreach (char c in s)
                sum += (c >= 0x2E80) ? 2f : 1f;
            return Mathf.Max(1f, sum);
        }

        /// <summary>
        /// 【U34 2026-12-06】在键帽图标正中叠一个字母（J / K / 1 / 空格…）。
        /// 目的：解决清单第 3 条「回车有图而 J 是字符」—— 现在所有字母键都有键帽底，
        ///   字母写在键帽里，与方向键/回车键是同一套视觉语言，不再图/字混用。
        /// </summary>
        private void BuildCaption(string caption, Transform parent, float keycapWidth)
        {
            var go = new GameObject("HintCaption", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;

            var t = go.GetComponent<TextMeshProUGUI>();
            t.font = UISkin.BodyFont(t.font);
            t.text = caption;
            // 键帽内文字：加粗、深色。
            // 【长度自适应·按显示宽度算】不能只数 .Length ——
            //   中文/全角字形宽度约等于字号，ASCII 只有一半。
            //   实测「空格」两个字按 2 字符算出来的字号仍然撑破键帽（白块被文字顶开），
            //   所以这里把 CJK 记 2 个单位、ASCII 记 1 个单位来反推字号。
            float units = CaptionWidthUnits(caption);
            float capInner = keycapWidth * 0.74f;                    // 键帽内可写宽度
            float fitSize = capInner / Mathf.Max(1f, units) * 1.7f;
            float baseSize = keycapWidth * 0.46f;
            t.fontSize = Mathf.Max(9f, Mathf.Min(baseSize, fitSize));
            t.fontStyle = FontStyles.Bold;
            t.color = new Color(0.16f, 0.13f, 0.10f, 1f);   // 深色字压在浅色键帽上
            t.alignment = TextAlignmentOptions.Center;
            t.enableWordWrapping = false;
            t.raycastTarget = false;
            t.overflowMode = TextOverflowModes.Overflow;

            // 【注意】不上 _spawned：它是键帽的子节点，删父即删子；
            //   但整体居中时会被当成独立元素平移，所以父图标在 _spawned 里就够了。
        }

        private TMP_Text BuildText(string content)
        {
            var go = new GameObject("HintLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(iconRow != null ? iconRow : transform, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            var t = go.GetComponent<TextMeshProUGUI>();
            var theme = UISkin.Theme;
            t.font = UISkin.BodyFont(t.font);
            t.text = content;
            t.fontSize = 22f;
            t.color = theme != null ? theme.textDim : new Color(0.76f, 0.71f, 0.61f, 1f);
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            t.enableWordWrapping = false;

            _spawned.Add(go);
            return t;
        }

        public void Clear()
        {
            DestroySpawned();
            _lastSignature = null;   // 对外清空：下次 SetHints 一定重建
        }

        /// <summary>只销毁已生成对象，不动签名（SetHints 内部用，避免签名被清掉又重复重建）。</summary>
        private void DestroySpawned()
        {
            for (int i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] == null) continue;
                // 【Q02 修复】必须先 SetActive(false) 再 Destroy：
                //   Destroy() 只是"标记为待销毁"，真正的移除发生在帧末，
                //   而本组件的内容可能在同一帧内重建（切换键鼠/手柄提示）——
                //   旧对象在帧末之前仍然可见，于是底部会短暂叠出两套（实测 7 个孩子只剩 3 个该留）。
                //   DestroyImmediate 不能用在运行时（Unity 会警告且可能破坏帧内对象引用），
                //   所以这里靠"先隐藏 + 帧末销毁"保证视觉上永远只有一套。
                var go = _spawned[i];
                go.SetActive(false);
                Destroy(go);
            }
            _spawned.Clear();
            HasAnyIcon = false;

            // 【兜底】清掉任何"不是本组件创建"的遗留子节点（同样先隐藏）
            if (iconRow != null)
            {
                for (int i = iconRow.childCount - 1; i >= 0; i--)
                {
                    var child = iconRow.GetChild(i);
                    if (child == null) continue;
                    if (child.name != "HintIcon" && child.name != "HintLabel") continue;
                    var go = child.gameObject;
                    go.SetActive(false);
                    Destroy(go);
                }
            }
        }

        private void OnDestroy() => Clear();

        #endregion

        #region 图标加载

        /// <summary>按相对路径加载图标（带缓存）。缺失返回 null → 调用方退化纯文字。</summary>
        public static Sprite LoadIcon(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return null;

            if (SpriteCache.TryGetValue(relPath, out var cached) && cached != null)
                return cached;

            string full = $"{IconRoot}/{relPath}.png";
            Sprite sp = null;

#if UNITY_EDITOR
            sp = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(full);
#else
            // 打包后走 Resources（需把用到的图标放进 Resources/Icons 或收进图集）
            string name = System.IO.Path.GetFileNameWithoutExtension(relPath);
            sp = Resources.Load<Sprite>($"Icons/{name}");
#endif
            if (sp != null) SpriteCache[relPath] = sp;
            return sp;
        }

        #endregion

        #region 常用图标路径常量

        // 键盘（MouseKeyboard 包）
        public const string KbUp = "MouseKeyboard/ICON_Input_PC_Arrow_Up_Underlay";
        public const string KbDown = "MouseKeyboard/ICON_Input_PC_Arrow_Down_Underlay";
        public const string KbLeft = "MouseKeyboard/ICON_Input_PC_Arrow_Left_Underlay";
        public const string KbRight = "MouseKeyboard/ICON_Input_PC_Arrow_Right_Underlay";
        public const string KbEnter = "MouseKeyboard/ICON_Input_PC_Enter_Underlay";
        public const string KbTab = "MouseKeyboard/ICON_Input_PC_Tab_Underlay";
        public const string KbSpace = "MouseKeyboard/ICON_Input_PC_Space_Underlay";

        /// <summary>【U34】空键帽（纯方框），用来承载字母键 J / K / 小键盘 1…</summary>
        public const string KbKeycap = "MouseKeyboard/ICON_Input_PC_Button_Underlay";

        /// <summary>【U34】宽键帽（空格键外形）—— 已弃用：空格图是「横条+小方块」两段造型，
        /// 字符落在透明区看不见（11:13 实测）。成对方向改由 KeycapPair 两枚窄键帽实现。</summary>
        public const string KbKeycapWide = "MouseKeyboard/ICON_Input_PC_Space_Underlay";

        // 【U34】判断"这是键帽类图标"用的 sprite 名（BuildIcon 里决定要不要染色）
        private const string KeycapSpriteName = "ICON_Input_PC_Button_Underlay";

        // 手柄（Xbox 包）
        public const string GpA = "Xbox/ICON_Input_Xbox_Button_A_Underlay";
        public const string GpB = "Xbox/ICON_Input_Xbox_Button_B_Underlay";
        public const string GpX = "Xbox/ICON_Input_Xbox_Button_X_Underlay";
        public const string GpY = "Xbox/ICON_Input_Xbox_Button_Y_Underlay";
        public const string GpLB = "Xbox/ICON_Input_Xbox_Button_LB_Underlay";
        public const string GpRB = "Xbox/ICON_Input_Xbox_Button_RB_Underlay";
        public const string GpDpad = "Xbox/ICON_Input_Xbox_Dpad_UpDown_Underlay";
        public const string GpStick = "GamepadGeneric/ICON_Input_Stick_Left_UpDown_Underlay";

        #endregion
    }
}
