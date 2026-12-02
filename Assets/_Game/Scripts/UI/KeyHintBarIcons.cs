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
                sb.Append(e.iconPath).Append('|').Append(e.text).Append(';');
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

            foreach (var e in entries)
            {
                if (string.IsNullOrEmpty(e.text)) continue;

                var sp = e.icon != null ? e.icon : LoadIcon(e.iconPath);
                if (sp != null)
                {
                    var go = BuildIcon(sp);
                    var rt = go.GetComponent<RectTransform>();
                    rt.anchoredPosition = new Vector2(x, 0f);
                    x += iconSize + iconGap;
                    anyIcon = true;
                }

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
            public Sprite icon;       // 直接给 sprite（优先）
            public string text;

            public static HintEntry Make(string iconRelPath, string text)
                => new HintEntry { iconPath = iconRelPath, text = text };

            public static HintEntry TextOnly(string text)
                => new HintEntry { iconPath = null, text = text };
        }

        #endregion

        #region 构建

        private GameObject BuildIcon(Sprite sp)
        {
            var go = new GameObject("HintIcon", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(iconRow != null ? iconRow : transform, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);    // 左对齐，便于按 x 累加
            rt.sizeDelta = new Vector2(iconSize, iconSize);

            var img = go.GetComponent<Image>();
            img.sprite = sp;
            img.type = Image.Type.Simple;
            img.preserveAspect = true;
            img.raycastTarget = false;

            // 【重点·图标要能被看清】
            //   Synty 的 _Underlay 版是「浅灰底 + 白线稿」，直接压在暖褐色条上
            //   白箭头几乎看不见（实测截图里几乎空）。这里把底衬提亮成暖金，
            //   线稿保持白 → 深底上形成明显对比。
            var th = UISkin.Theme;
            img.color = iconTint != Color.white
                ? iconTint
                : (th != null ? new Color(th.accent.r, th.accent.g, th.accent.b, 1f) : Color.white);

            _spawned.Add(go);
            return go;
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
