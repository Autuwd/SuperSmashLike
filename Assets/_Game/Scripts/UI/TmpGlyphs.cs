using TMPro;
using UnityEngine;

// ============================================================
// TmpGlyphs — 动态字体缺字兜底（U27 2026-12-05）
// ------------------------------------------------------------
// 【为什么需要】
//   工程主字体 `MSYH_Dynamic SDF` 的 Atlas Population Mode 虽然是 Dynamic，
//   但实测它只烘焙了 **876 个字形**。界面里出现未烘焙的汉字时，
//   TMP 会渲染成方框 —— 这就是主人反复看到的"乱码"。
//   【实测证据】同一句话里 "起手 8F" 正常、"判定 12F" 变方框、
//   "描述" 整句方框 —— 因为它们不在已烘焙集合里。
//
// 【修法】
//   TMP 提供了 `TMP_FontAsset.TryAddCharacters(string)`：
//   动态字体可以在**运行时**把缺的字形加进图集。
//   统一封装成 `Ensure(text)`，凡是往 TMP 里写中文的地方先调一次即可。
//
// 【注意】加字有成本（要重新烘焙图集），所以：
//   · 只对"确实缺字"的字符调用（HasCharacters 预检）；
//   · 结果按字体缓存已尝试过的字符集，避免重复烘焙同一批字。
// ============================================================
namespace SuperSmashLike.UI
{
    public static class TmpGlyphs
    {
        private static readonly System.Collections.Generic.Dictionary<TMP_FontAsset, string> Added =
            new System.Collections.Generic.Dictionary<TMP_FontAsset, string>();

        /// <summary>
        /// 确保 font 能画出 text 里的每个字符（缺的就加进动态图集）。
        /// 【返回】是否全部可用。
        /// </summary>
        public static bool Ensure(TMP_FontAsset font, string text)
        {
            if (font == null || string.IsNullOrEmpty(text)) return true;

            // 预检：全都有字形就直接返回（绝大多数帧走这条，零成本）
            // 【注意】TMP 3.0.9 的 HasCharacters 签名是 (string, out List<char>)，
            //   没有 includeFallbacks 参数（那是 3.2+ 才有的重载），所以这里不传。
            if (font.HasCharacters(text, out _, true)) return true;

            // 同一字体已尝试过的字符不必重复加
            Added.TryGetValue(font, out var tried);

            var missing = new System.Text.StringBuilder();
            foreach (char c in text)
            {
                if (c == '\n' || c == '\r' || c == ' ') continue;
                if (font.HasCharacter(c, false, true)) continue;
                if (tried != null && tried.IndexOf(c) >= 0) continue;   // 试过且失败
                if (missing.ToString().IndexOf(c) < 0) missing.Append(c);
            }

            if (missing.Length == 0) return false;   // 缺，但都试过了（字体本身没有该字）

            font.TryAddCharacters(missing.ToString(), out string missingAfterAdd, true);

            Added[font] = (tried ?? string.Empty) + missing;

            return string.IsNullOrEmpty(missingAfterAdd);
        }

        /// <summary>便捷重载：直接对 TMP 文本组件调用。</summary>
        public static void Ensure(TMP_Text text)
        {
            if (text == null) return;
            Ensure(text.font, text.text);
        }

        /// <summary>
        /// 设置文本并保证字形可用（推荐所有运行时写中文的地方都用这个）。
        /// </summary>
        public static void SetText(TMP_Text text, string value)
        {
            if (text == null) return;
            Ensure(text.font, value);
            text.text = value;
        }
    }
}
