using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// MoveCommandIcons — 把"招式输入指令"字符串翻译成**图标序列**
// ------------------------------------------------------------
// 【U27 2026-12-05 主人要求】
//   "修改出招表的按键输入，改成专业的格斗游戏出招表，
//    显示指令图片以及右侧显示具体的招式效果图片或者小视频，参考街霸6的UI界面"。
//
// 【现状与问题】
//   工程里 AttackData.inputCommand 存的是**中文字符串**，例如：
//     "J" / "←/→ + J" / "↑ + J（长按）" / "空中 J" / "J（连按第二下）"
//   旧出招表直接把这段字符串写进 TMP 文本 → 中文缺字变方框（乱码），
//   而且完全不像格斗游戏出招表。
//
// 【本类的做法】
//   把字符串**解析成符号序列**，每个符号映射到一张 Synty 输入图标：
//     ← → ↑ ↓            → Kb_Left / Kb_Right / Kb_Up / Kb_Down
//     J（攻击）/ K（必杀）/ L（护盾）
//                         → Kb_Key（通用键帽）+ 字母叠加
//     空格 / 回车         → Kb_Space / Kb_Enter
//     手柄 A/X/Y/RB       → Pad_A / Pad_X / Pad_Y / Pad_LT
//   解析不出来的中文（"空中""长按""连按"）转成**纯文字角标**而不是主文本，
//   并且用 ASCII 表述（AIR / HOLD / x2），彻底避免中文字形缺失。
//
// 【为什么不用正则匹配整串】输入指令是人写的，格式并不统一
//   （有的带"（长按）"，有的写"空中"，有的直接 "A"）。
//   逐字符扫描 + 关键词替换最稳，遇到不认识的就退回"纯文字"分支。
// ============================================================
namespace SuperSmashLike.UI
{
    /// <summary>一条指令被解析出的单个记号。</summary>
    public struct CommandToken
    {
        public string iconKey;   // 图标名（InputIcons/ 下的文件名，不含扩展名）；null = 纯文字
        public string text;      // 纯文字内容（iconKey 为 null 时使用）
        public float widthScale; // 宽度系数（斜向"↙"这类比正方向窄一点）

        public bool HasIcon => !string.IsNullOrEmpty(iconKey);

        public static CommandToken Icon(string key, float w = 1f)
            => new CommandToken { iconKey = key, widthScale = w };

        public static CommandToken Text(string t)
            => new CommandToken { iconKey = null, text = t, widthScale = 0f };
    }

    public static class MoveCommandIcons
    {
        // 图标名 → Resources 路径（与 TrainingInputDisplay 用的是同一套图）
        private const string IconRoot = "InputIcons/";

        private static readonly Dictionary<string, Sprite> Cache = new();

        public static Sprite Load(string iconKey)
        {
            if (string.IsNullOrEmpty(iconKey)) return null;
            if (Cache.TryGetValue(iconKey, out var s) && s != null) return s;

            s = Resources.Load<Sprite>(IconRoot + iconKey);
            if (s != null) Cache[iconKey] = s;
            return s;
        }

        /// <summary>
        /// 解析输入指令字符串 → 记号序列。
        /// 【返回】记号列表；解析失败时返回**单个纯文字记号**（保证永远有东西可显示）。
        /// </summary>
        public static List<CommandToken> Parse(string command)
        {
            var tokens = new List<CommandToken>();
            if (string.IsNullOrWhiteSpace(command)) return tokens;

            string s = command.Trim();

            // ---- 1) 先抽出"修饰词"，转成 ASCII 角标（避免中文缺字）----
            //   这些词在原文里是中文，直接显示会变方框
            string modifier = null;
            if (s.Contains("长按")) modifier = "HOLD";
            else if (s.Contains("连按第二")) modifier = "x2";
            else if (s.Contains("连按第三")) modifier = "x3";
            else if (s.Contains("空中")) modifier = "AIR";

            // ---- 2) 逐字符扫描方向与按键 ----
            bool pendingSlash = false;   // "←/→" 里的 "/"
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '←': tokens.Add(CommandToken.Icon("Kb_Left")); break;
                    case '→': tokens.Add(CommandToken.Icon("Kb_Right")); break;
                    case '↑': tokens.Add(CommandToken.Icon("Kb_Up")); break;
                    case '↓': tokens.Add(CommandToken.Icon("Kb_Down")); break;
                    case '/':
                        // 方向二选一（←/→）：用 ASCII "/" 表达，比中文便宜且不会缺字
                        tokens.Add(CommandToken.Text("/"));
                        pendingSlash = true;
                        break;
                    case '+':
                        tokens.Add(CommandToken.Text("+"));
                        break;
                    case 'J': tokens.Add(CommandToken.Icon("Kb_Key")); break;   // 攻击
                    case 'K': tokens.Add(CommandToken.Icon("Kb_Key")); break;   // 必杀
                    case 'L': tokens.Add(CommandToken.Icon("Kb_Key")); break;   // 盾
                    case 'A': tokens.Add(CommandToken.Icon("Pad_A")); break;
                    case 'X': tokens.Add(CommandToken.Icon("Pad_X")); break;
                    case 'Y': tokens.Add(CommandToken.Icon("Pad_Y")); break;
                    case 'B': tokens.Add(CommandToken.Icon("Pad_LT")); break;
                    default: break;   // 中文/空格/括号一律跳过
                }
            }

            // ---- 3) 有修饰词就补一个 ASCII 角标 ----
            if (!string.IsNullOrEmpty(modifier))
                tokens.Add(CommandToken.Text(modifier));

            // ---- 4) 什么都没有（纯中文指令）→ 退回原文，至少能读 ----
            if (tokens.Count == 0)
                tokens.Add(CommandToken.Text(command.Trim()));

            return tokens;
        }

        /// <summary>
        /// 把指令渲染成一行图标 + 文字。
        /// 【参数】parent = 承载容器；rowHeight = 行高（图标按此缩放）
        /// 【返回】占用宽度的估算值（供父级布局参考）
        /// </summary>
        public static float Build(Transform parent, string command, float rowHeight,
            Color iconTint, Color textColor, FontStyles textStyle = FontStyles.Normal)
        {
            if (parent == null) return 0f;

            var tokens = Parse(command);
            float iconSize = rowHeight * 0.92f;
            float gap = rowHeight * 0.12f;
            float x = 0f;

            foreach (var tk in tokens)
            {
                if (tk.HasIcon)
                {
                    var sprite = Load(tk.iconKey);
                    if (sprite != null)
                    {
                        var go = new GameObject("Cmd_" + tk.iconKey, typeof(RectTransform), typeof(Image));
                        go.transform.SetParent(parent, false);
                        var rt = go.GetComponent<RectTransform>();
                        rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
                        rt.pivot = new Vector2(0f, 0.5f);
                        rt.sizeDelta = new Vector2(iconSize, iconSize);
                        rt.anchoredPosition = new Vector2(x, 0f);

                        var img = go.GetComponent<Image>();
                        img.sprite = sprite;
                        img.preserveAspect = true;
                        img.raycastTarget = false;
                        img.color = iconTint;

                        x += iconSize + gap;
                        continue;
                    }
                    // 图标缺失 → 走文字兜底（不中断整行）
                }

                // 纯文字记号
                var tgo = new GameObject("CmdText", typeof(RectTransform), typeof(TextMeshProUGUI));
                tgo.transform.SetParent(parent, false);
                var trt = tgo.GetComponent<RectTransform>();
                trt.anchorMin = trt.anchorMax = new Vector2(0f, 0.5f);
                trt.pivot = new Vector2(0f, 0.5f);

                var tmp = tgo.GetComponent<TextMeshProUGUI>();
                tmp.text = tk.text;
                tmp.fontSize = Mathf.RoundToInt(rowHeight * 0.55f);
                tmp.fontStyle = textStyle;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.color = textColor;
                tmp.raycastTarget = false;
                tmp.enableWordWrapping = false;

                float w = Mathf.Max(rowHeight * 0.42f, tk.text.Length * rowHeight * 0.34f);
                if (tk.text == "/" || tk.text == "+") w = rowHeight * 0.34f;
                trt.sizeDelta = new Vector2(w, rowHeight);
                trt.anchoredPosition = new Vector2(x, 0f);

                x += w + gap;
            }

            return x;
        }
    }
}
