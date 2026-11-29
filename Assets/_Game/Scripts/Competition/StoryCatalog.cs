using System.Collections.Generic;
using SuperSmashLike.Core;
using UnityEngine;

// ============================================================
// StoryCatalog — 演出美术解析器（CG 图 / 说话人头像 / 基调配色）
// 职责：
//   1. 按剧情 id 找 CG 图（有美术就用美术，没有就用程序化生成的远景图）
//   2. 按说话人 key 找头像（先 Resources/Story，再退回角色表 portraitIcon）
//   3. 提供四种「基调」的配色，程序化 CG 与 UI 文字共用一套色
// 架构位置：Competition 层（运行时服务，纯计算 + 缓存）
//
// 【重点·为什么 CG 要能程序化生成】
//   剧情文本必须马上能跑（主人要求"每关推进前播放对话和 CG 演出"），
//   但美术资源不可能立刻齐套。做法是：
//     · 先把美术入口留好 —— Resources/Story/cg_&lt;剧情id&gt;.png 丢进去就自动顶上
//     · 没有美术时，用基调配色 + 山脊剪影 + 日轮 + 暗角**程序化现画**一张
//   这样"没图"不等于"没演出"，后续补图零代码改动。
// ============================================================
namespace SuperSmashLike.Competition
{
    public static class StoryCatalog
    {
        private const string StoryResDir = "Story/";

        // 程序化 CG 的尺寸（16:9；实际显示时按屏幕拉伸）
        // 【为什么是 960x540 而不是 512x288】实测 512 宽拉到 1920 后山脊会出现肉眼可见的阶梯锯齿。
        //   960x540 正好是 1/2 屏，拉伸后过渡自然，内存也才 2MB 一张。
        private const int CgW = 960;
        private const int CgH = 540;

        private static readonly Dictionary<string, Sprite> _cgCache = new();
        private static readonly Dictionary<StoryMood, Sprite> _moodCache = new();

        // ---------------- 基调配色 ----------------
        // 【配色原则】沿用工程「奇幻暖色」主题：不用冷蓝黑，最暗也带一点暖褐。

        public struct MoodPalette
        {
            public Color skyTop;      // 天空上缘
            public Color skyMid;      // 天空中部（地平线附近）
            public Color ground;      // 地面前景
            public Color sun;         // 日轮 / 光源
            public Color ridgeBack;   // 远山
            public Color ridgeFront;  // 近山
        }

        public static MoodPalette Palette(StoryMood mood) => mood switch
        {
            StoryMood.Dusk => new MoodPalette
            {
                skyTop = new Color(0.290f, 0.153f, 0.204f),
                skyMid = new Color(0.788f, 0.416f, 0.278f),
                ground = new Color(0.157f, 0.106f, 0.078f),
                sun = new Color(1.000f, 0.702f, 0.361f),
                ridgeBack = new Color(0.345f, 0.216f, 0.208f),
                ridgeFront = new Color(0.176f, 0.114f, 0.106f),
            },
            StoryMood.Night => new MoodPalette
            {
                skyTop = new Color(0.086f, 0.086f, 0.153f),
                skyMid = new Color(0.196f, 0.184f, 0.290f),
                ground = new Color(0.098f, 0.086f, 0.086f),
                sun = new Color(0.855f, 0.855f, 0.925f),
                ridgeBack = new Color(0.176f, 0.169f, 0.243f),
                ridgeFront = new Color(0.114f, 0.106f, 0.137f),
            },
            StoryMood.Inferno => new MoodPalette
            {
                skyTop = new Color(0.259f, 0.078f, 0.063f),
                skyMid = new Color(0.831f, 0.361f, 0.149f),
                ground = new Color(0.145f, 0.075f, 0.055f),
                sun = new Color(1.000f, 0.878f, 0.549f),
                ridgeBack = new Color(0.400f, 0.149f, 0.106f),
                ridgeFront = new Color(0.169f, 0.078f, 0.063f),
            },
            _ => new MoodPalette   // Dawn
            {
                skyTop = new Color(0.318f, 0.435f, 0.545f),
                skyMid = new Color(0.925f, 0.780f, 0.573f),
                ground = new Color(0.259f, 0.196f, 0.129f),
                sun = new Color(1.000f, 0.925f, 0.749f),
                ridgeBack = new Color(0.475f, 0.435f, 0.400f),
                ridgeFront = new Color(0.290f, 0.239f, 0.188f),
            },
        };

        // ---------------- CG ----------------

        /// <summary>
        /// 取一段剧情的 CG。
        /// 【优先级】Resources/Story/cg_&lt;id&gt; → Resources/Story/cg_&lt;mood&gt; → 程序化生成。
        /// </summary>
        public static Sprite ResolveCg(StoryBeat beat)
        {
            if (beat == null) return CgForMood(StoryMood.Dawn);

            if (!string.IsNullOrEmpty(beat.id))
            {
                var byId = LoadSprite(StoryResDir + "cg_" + beat.id);
                if (byId != null) { _cgCache[beat.id] = byId; return byId; }
            }

            return CgForMood(beat.mood);
        }

        public static Sprite CgForMood(StoryMood mood)
        {
            if (_moodCache.TryGetValue(mood, out var cached) && cached != null) return cached;

            var sp = LoadSprite(StoryResDir + "cg_" + mood.ToString().ToLowerInvariant());
            if (sp == null) sp = GenerateCg(mood);

            _moodCache[mood] = sp;
            return sp;
        }

        // ---------------- 头像 ----------------

        /// <summary>
        /// 取说话人头像。
        /// 【优先级】Resources/Story/portrait_&lt;key&gt; → 角色表里名字匹配的角色头像 → null（画剪影）。
        /// </summary>
        public static Sprite ResolvePortrait(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;

            var byRes = LoadSprite(StoryResDir + "portrait_" + key.ToLowerInvariant());
            if (byRes != null) return byRes;

            return FindFighterPortrait(key);
        }

        // 【做什么】在可选手角色表里按"资产名 / 角色名"模糊匹配（knight / 骑士 / FD_Knight 都能中）
        private static Sprite FindFighterPortrait(string key)
        {
            var gm = GameManager.Instance;
            var gs = gm != null ? gm.gameSettings : null;
            var pool = gs != null ? gs.GetSelectableFighters() : null;
            if (pool == null) return null;

            string k = key.ToLowerInvariant();

            foreach (var fd in pool)
            {
                if (fd == null) continue;
                string asset = (fd.name ?? "").ToLowerInvariant();
                string display = (fd.fighterName ?? "").ToLowerInvariant();

                if (asset == k || display == k) return fd.portraitIcon;
                if (asset.Contains(k) || display.Contains(k)) return fd.portraitIcon;
            }
            return null;
        }

        // 【做什么】"这个说话人是不是某个角色的名字"——用于给带名字的台词自动配头像
        public static string GuessPortraitKey(string speaker)
        {
            if (string.IsNullOrEmpty(speaker)) return "";

            // 剧本里的写法是「仲裁官 奥尔登」「铁匠 格罗姆」「蚀日者」这种"称号 + 名字"
            // 这里取最后一个空格后的词作为候选 key，交给 ResolvePortrait 去模糊匹配。
            string s = speaker.Trim();
            int idx = s.LastIndexOf(' ');
            return idx >= 0 && idx + 1 < s.Length ? s.Substring(idx + 1) : s;
        }

        // ---------------- 玩家说话人（M23） ----------------

        /// <summary>
        /// 玩家当前操作的角色（P1 的选人结果）。取不到返回 null。
        /// 【为什么要每次现查而不是缓存】冒险流程里玩家可以反复重开、换角色重进，
        ///   GameSettings 的 _selections 会跟着变；缓存一份会在换角色后说错人。
        /// </summary>
        public static FighterData PlayerFighter()
        {
            var gm = GameManager.Instance;
            var gs = gm != null ? gm.gameSettings : null;
            if (gs == null) return null;

            var fd = gs.GetSelection(0);
            if (fd != null) return fd;

            // 没走过选人（例如直接用 forcedSlots 起手）：退到场上第一个斗士
            if (gm.ActivePlayers != null && gm.ActivePlayers.Count > 0)
                return gm.ActivePlayers[0] != null ? gm.ActivePlayers[0].fighterData : null;

            return null;
        }

        /// <summary>玩家角色在剧情里显示的名字。</summary>
        public static string PlayerDisplayName()
        {
            var fd = PlayerFighter();
            if (fd == null) return "你";
            string n = fd.fighterName;
            return string.IsNullOrEmpty(n) ? "你" : n;
        }

        /// <summary>玩家角色的头像（直接取角色的 portraitIcon，没有再退回 Resources 命名约定）。</summary>
        public static Sprite PlayerPortrait()
        {
            var fd = PlayerFighter();
            if (fd == null) return null;
            if (fd.portraitIcon != null) return fd.portraitIcon;

            string key = (fd.name ?? "").Replace("FD_", "");
            return ResolvePortrait(key);
        }

        /// <summary>
        /// 解析一行的说话人显示名。
        /// 【规则】玩家行 → 运行时角色名；其余 → 剧本里写的说话人名。
        /// </summary>
        public static string SpeakerName(StoryLine line)
        {
            if (line == null) return "";
            return line.isPlayer ? PlayerDisplayName() : (line.speaker ?? "");
        }

        /// <summary>解析一行的头像 sprite（玩家行取玩家头像，其余走 ResolvePortrait）。</summary>
        public static Sprite SpeakerPortrait(StoryLine line)
        {
            if (line == null) return null;
            if (line.isPlayer) return PlayerPortrait();

            string key = string.IsNullOrEmpty(line.portraitKey)
                ? GuessPortraitKey(line.speaker)
                : line.portraitKey;
            return ResolvePortrait(key);
        }

        // ---------------- 加载 ----------------

        private static Sprite LoadSprite(string path)
        {
            var sp = Resources.Load<Sprite>(path);
            if (sp != null) return sp;

            // 【降级】纹理导入为 Default（非 Sprite）时，用 Texture2D 兜底转 Sprite
            var tex = Resources.Load<Texture2D>(path);
            if (tex == null) return null;
            return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f), 100f);
        }

        // ---------------- 程序化 CG ----------------

        /// <summary>
        /// 现画一张风格化远景：天空渐变 + 日轮 + 两层山脊 + 地面 + 暗角。
        /// 【注意】只在缺美术时跑一次，结果进缓存；不要在每帧调用。
        /// </summary>
        private static Sprite GenerateCg(StoryMood mood)
        {
            var p = Palette(mood);

            var tex = new Texture2D(CgW, CgH, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "StoryCG_" + mood,
            };

            var px = new Color[CgW * CgH];
            float horizon = 0.62f;   // 地平线在画面高度的 62% 处（0 = 底）

            // 两条山脊的高度曲线（用两组不同相位的正弦叠出"不规则山形"）
            float[] ridgeBack = new float[CgW];
            float[] ridgeFront = new float[CgW];
            for (int x = 0; x < CgW; x++)
            {
                float t = x / (float)(CgW - 1);
                ridgeBack[x] = horizon + 0.055f
                    + 0.030f * Mathf.Sin(t * 9.1f + 1.3f)
                    + 0.016f * Mathf.Sin(t * 23.7f + 0.4f);
                ridgeFront[x] = horizon - 0.015f
                    + 0.045f * Mathf.Sin(t * 5.3f + 2.1f)
                    + 0.012f * Mathf.Sin(t * 17.2f + 1.9f);
            }

            Vector2 sunPos = new Vector2(0.70f, horizon + 0.16f);
            float sunR = mood == StoryMood.Night ? 0.055f : 0.075f;

            for (int y = 0; y < CgH; y++)
            {
                float v = y / (float)(CgH - 1);          // 0 = 底，1 = 顶

                for (int x = 0; x < CgW; x++)
                {
                    float u = x / (float)(CgW - 1);
                    Color c;

                    float ridgeB = Sample(ridgeBack, u);
                    float ridgeF = Sample(ridgeFront, u);

                    if (v >= ridgeF)
                    {
                        // ---- 天空：上缘 → 地平线 两段插值 ----
                        float t = Mathf.InverseLerp(ridgeF, 1f, v);
                        c = t < 0.55f
                            ? Color.Lerp(p.skyMid, Color.Lerp(p.skyMid, p.skyTop, 0.35f), t / 0.55f)
                            : Color.Lerp(Color.Lerp(p.skyMid, p.skyTop, 0.35f), p.skyTop,
                                (t - 0.55f) / 0.45f);

                        // 日轮 + 辉光
                        float d = Vector2.Distance(new Vector2(u, v), sunPos);
                        if (d < sunR) c = Color.Lerp(c, p.sun, Mathf.Clamp01((sunR - d) / (sunR * 0.45f)));
                        else
                        {
                            float glow = Mathf.Exp(-(d - sunR) * 11f) * 0.55f;
                            c = Color.Lerp(c, p.sun, glow);
                        }

                        // 远山剪影
                        if (v < ridgeB) c = Color.Lerp(p.ridgeBack, c, 0.18f);
                    }
                    else if (v >= ridgeB)
                    {
                        // ---- 远山与近山之间：只露出远山顶部 ----
                        c = Color.Lerp(p.ridgeBack, p.skyMid, 0.12f);
                    }
                    else
                    {
                        // ---- 前景地面：近山 → 地面 ----
                        float t = Mathf.InverseLerp(0f, Mathf.Max(0.01f, ridgeB), v);
                        c = Color.Lerp(p.ground, p.ridgeFront, t * 0.75f);
                        if (v < ridgeF) c = Color.Lerp(c, p.ridgeFront, 0.25f);
                    }

                    // 暗角（四周压暗，中心亮）—— 让文字区可读
                    float dx = (u - 0.5f) * 2f;
                    float dy = (v - 0.5f) * 2f;
                    float vig = Mathf.Clamp01(1f - (dx * dx * 0.42f + dy * dy * 0.55f));
                    c *= Mathf.Lerp(0.55f, 1f, vig);

                    c.a = 1f;
                    px[y * CgW + x] = c;
                }
            }

            tex.SetPixels(px);
            tex.Apply(false, false);

            var sprite = Sprite.Create(tex, new Rect(0f, 0f, CgW, CgH), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "CG_" + mood;
            return sprite;
        }

        // 双线性采样一维高度曲线（避免山脊出现阶梯）
        private static float Sample(float[] arr, float u)
        {
            float f = Mathf.Clamp01(u) * (arr.Length - 1);
            int i0 = Mathf.FloorToInt(f);
            int i1 = Mathf.Min(i0 + 1, arr.Length - 1);
            return Mathf.Lerp(arr[i0], arr[i1], f - i0);
        }
    }
}
