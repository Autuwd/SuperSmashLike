using TMPro;
using UnityEngine;

// ============================================================
// ProjectFont — 工程主字体的唯一解析入口（U27 2026-12-05）
// ------------------------------------------------------------
// 【为什么必须集中】
//   工程里有**两个**名字都带 "MSYH" 的 TMP 字体资产，能力差别巨大：
//     MSYH_Regular SDF   pop=Dynamic  glyphs=140   has('判') = False   ← 残缺
//     MSYH_Dynamic SDF   pop=Dynamic  glyphs=889   has('判') = True    ← 正确
//   【实测证据】按名字"包含 MSYH"取第一个 → 拿到 140 字形的那个 →
//   "判定/收招/描述" 这些常用字渲染成方框（主人反复反馈的"乱码"）。
//   更糟的是它 `TryAddCharacters("判定")` **返回 false 且不加字**
//   （源字体 MSYH_Regular.ttf 本身缺字/损坏），所以运行时兜底也救不回来。
//
// 【正确判据】**不看名字，看字形覆盖**：
//   只有"真实含有界面所需汉字"的字体才配当主字体。
//   判据用一组高频界面字（不只是一个字），避免偶然命中。
// ============================================================
namespace SuperSmashLike.UI
{
    public static class ProjectFont
    {
        // 用一组"界面里高频出现、且残缺字体恰好缺失"的字做探针。
        // 【为什么是这组】它们覆盖了帧数条（判定/收招/起手）、
        //   列表（招式/伤害）、详情（描述）三类文案，缺一个就会露方框。
        private static readonly char[] Probe = { '判', '定', '收', '招', '起', '手', '描', '述', '伤', '害' };

        private static TMP_FontAsset _resolved;
        private static bool _searched;

        /// <summary>取工程主字体（含中文字形）。结果缓存。</summary>
        public static TMP_FontAsset Get()
        {
            if (_searched && _resolved != null) return _resolved;
            _searched = true;

            TMP_FontAsset best = null;
            int bestScore = -1;

            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (f == null) continue;

                // 必须能真的画：统计探针字里能命中的个数
                int score = 0;
                for (int i = 0; i < Probe.Length; i++)
                    if (f.HasCharacter(Probe[i], false, true)) score++;

                if (score <= 0) continue;

                // 同分时优先名字带 MSYH 的（雅黑观感更统一）
                bool msyh = f.name.IndexOf("MSYH", System.StringComparison.OrdinalIgnoreCase) >= 0;
                int weighted = score * 10 + (msyh ? 5 : 0);

                if (weighted > bestScore) { bestScore = weighted; best = f; }
            }

            // 场景里还没有任何字体资产（极早期）→ 用场景里已有 TMP 文本的字体兜底
            if (best == null)
            {
                foreach (var t in Object.FindObjectsOfType<TMP_Text>(true))
                {
                    if (t == null || t.font == null) continue;
                    if (t.font.HasCharacter('判', false, true)) { best = t.font; break; }
                }
            }

            _resolved = best != null ? best : TMP_Settings.defaultFontAsset;
            return _resolved;
        }

        /// <summary>把字体套上去（null 安全）。</summary>
        public static void Apply(TMP_Text t)
        {
            if (t == null) return;
            var f = Get();
            if (f != null) t.font = f;
        }

        /// <summary>递归把字体套到整棵子树的所有 TMP 文本。</summary>
        public static void ApplyAll(Transform root)
        {
            if (root == null) return;
            var f = Get();
            if (f == null) return;
            foreach (var t in root.GetComponentsInChildren<TMP_Text>(true))
                if (t != null) t.font = f;
        }
    }
}
