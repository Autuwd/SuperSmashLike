using System.Collections.Generic;
using UnityEngine;

// ============================================================
// PixelFxLibrary — 像素特效注册表（M14）
// 职责：
//   1. 运行时按特效 id 取到「帧序列 + fps + loop」三元组
//   2. 帧从 Art/PixFx/*.png 的切片子资源读取（项目内 Resource，不是 Resources 目录）
//   3. 缓存，避免每次命中都做一次 Asset 查询
// 架构位置：表现层基础设施
//
// 【素材来源】patch-gg/pixelfx（MIT 授权，可商用）
//   导出 → 切片由 PixelFxImportWizard 完成（菜单 52）
//
// 【降级安全】特效缺失 → 返回 null，调用方退回原 VfxManager 3D 粒子。
// ============================================================
namespace SuperSmashLike.Core
{
    public class PixelFxLibrary : MonoBehaviour
    {
        private static PixelFxLibrary _instance;

        public static PixelFxLibrary Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindObjectOfType<PixelFxLibrary>();
                    if (_instance == null && GameManager.Instance != null)
                    {
                        var go = new GameObject("PixelFxLibrary");
                        go.transform.SetParent(GameManager.Instance.transform, false);
                        _instance = go.AddComponent<PixelFxLibrary>();
                    }
                }
                return _instance;
            }
        }

        [Header("特效条目（切图在 Art/PixFx，按名加载）")]
        [Tooltip("留空则运行时按下面的 id 列表自动从 Resources 加载")]
        public bool autoLoadFromResources = true;

        [Tooltip("单帧 Sprite 直接在 Resources 里按名读取的前缀")]
        public string resourcePrefix = "PixFx/";

        private static readonly Dictionary<string, FxEntry> _cache = new();

        /// <summary>一个特效的播放数据</summary>
        public class FxEntry
        {
            public string id;
            public Sprite[] frames;
            public int fps = 30;
            public bool loop;
            public float PivotX = 0.5f;
            public float PivotY = 0.5f;

            // 【M14·特效即判定】单帧像素尺寸（取第一帧）。
            // 用途：把"特效画多大"换算成世界单位，从而让判定框和特效完全重合。
            public int FrameW;
            public int FrameH;
        }

        /// <summary>按 id 取特效（如 "fire_fireball"）；不存在返回 null</summary>
        public FxEntry Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_cache.TryGetValue(id, out var e) && e != null) return e;

            var loaded = LoadFrames(id);
            if (loaded == null || loaded.Length == 0) { _cache[id] = null; return null; }

            e = new FxEntry
            {
                id = id,
                frames = loaded,
                fps = 30,
                loop = GuessLoop(id),
                FrameW = Mathf.Max(1, Mathf.RoundToInt(loaded[0].rect.width)),
                FrameH = Mathf.Max(1, Mathf.RoundToInt(loaded[0].rect.height)),
            };
            _cache[id] = e;
            return e;
        }

        /// <summary>从 Resources 里按名加载该 id 的全部帧</summary>
        private Sprite[] LoadFrames(string id)
        {
            // 切片后的多帧名字是 id_000 / id_001 ...，用 LoadAll 一次取全
            var all = Resources.LoadAll<Sprite>(resourcePrefix + id);
            if (all != null && all.Length > 0) return SortByName(all);

            return null;
        }

        private static Sprite[] SortByName(Sprite[] arr)
        {
            var list = new List<Sprite>(arr);
            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return list.ToArray();
        }

        /// <summary>循环类特效（护盾/光环/火球飞行），其余为一次性</summary>
        private static bool GuessLoop(string id)
        {
            string[] loopIds =
            {
                "holy_divine-shield", "holy_blessing", "fire_fireball",
                "ice_ice-lance", "shadow_void-orb", "nature_poison-cloud",
                "projectiles_arrow",
            };
            foreach (var n in loopIds) if (id == n) return true;
            return false;
        }

        // ==================== 常用 id 常量（避免拼写错误）====================

        // 必杀技
        public const string ArrowShot = "projectiles_arrow";
        public const string FlareBurst = "projectiles_flare";
        public const string SummonRise = "spawn_summon-rise";
        public const string RootSnare = "nature_root-snare";
        public const string Fireball = "fire_fireball";
        public const string IceLance = "ice_ice-lance";
        public const string LightningStrike = "lightning_lightning-strike";
        public const string VoidOrb = "shadow_void-orb";
        public const string DaggerFlurry = "melee_dagger-flurry";
        public const string BlinkIn = "arcane_blink-in";
        public const string ShadowTendrils = "shadow_shadow-tendrils";
        public const string PoisonCloud = "nature_poison-cloud";
        public const string Thrust = "melee_thrust";
        public const string DoubleSlash = "melee_double-slash";
        public const string Uppercut = "melee_uppercut";
        public const string HeavyCleave = "melee_heavy-cleave";
        public const string DivineShield = "holy_divine-shield";
        public const string CritHit = "impacts_crit-hit";
        public const string Blessing = "holy_blessing";
        public const string Quake = "nature_quake";
        public const string EarthSpike = "nature_earth-spike";
        public const string FlamePillar = "fire_flame-pillar";

        // 普通技
        public const string SwordSlash = "melee_sword-slash";
        public const string ClawSwipe = "melee_claw-swipe";
        public const string HammerSmash = "melee_hammer-smash";
        public const string SpinSlash = "melee_spin-slash";
        public const string BluntHit = "impacts_blunt-hit";
        public const string BulletImpact = "impacts_bullet-impact";
        public const string FrostNova = "ice_frost-nova";
        public const string AcidSplash = "nature_acid-splash";
    }
}
