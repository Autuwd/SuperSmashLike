using UnityEngine;

// ============================================================
// VfxManager — 战斗特效统一入口（单例）
// 职责：
//   1. 按伤害分级生成命中特效（轻 / 中 / 重），并支持 AttackData 逐招覆盖
//   2. 护盾格挡 / 破盾 / 盾反 / KO 的专用特效
//   3. 提供"命中闪白"材质与"击飞拖尾"材质给 FighterController 使用
//   4. 所有特效一律走 ObjectPooler —— 运行时禁止再 Instantiate/Destroy
// 架构位置：Core 层（与 AudioManager 对称：一个管声音，一个管画面）
// 使用方式：
//   VfxManager.Instance.SpawnHit(pos, damage, attackData?.hitEffectPrefab);
//   VfxManager.Instance.SpawnKO(pos);
// 【注意】Instance 采用惰性自举：场景里没挂也能工作（但没配预制体时只会静默跳过），
//   正式场景由 Tools/SuperSmashLike/41. Setup VFX (M10-D1) 挂好并赋值。
// ============================================================
namespace SuperSmashLike.Core
{
    public class VfxManager : MonoBehaviour
    {
        #region 1. 分级 / 单例

        public enum HitTier
        {
            Light = 0,
            Medium = 1,
            Heavy = 2,
        }

        private static VfxManager _instance;

        // 【做什么】取实例；没有就自动建一个空壳（预制体为空时各 Spawn 方法安全返回 null）
        public static VfxManager Instance
        {
            get
            {
                if (_instance != null) return _instance;

                _instance = FindObjectOfType<VfxManager>();
                if (_instance == null)
                {
                    var go = new GameObject("[VfxManager]");
                    _instance = go.AddComponent<VfxManager>();
                }
                return _instance;
            }
        }

        // 【做什么】按伤害值分级：>=16 重击 / >=9 中击 / 其余轻击（与命中音效分档保持一致）
        public static HitTier TierFor(float damage)
        {
            if (damage >= 16f) return HitTier.Heavy;
            if (damage >= 9f) return HitTier.Medium;
            return HitTier.Light;
        }

        #endregion

        #region 2. Inspector 配置

        [Header("命中特效（按伤害分级）")]
        public GameObject hitLightFx;
        public GameObject hitMediumFx;
        public GameObject hitHeavyFx;

        [Header("防御 / 击杀特效")]
        public GameObject shieldHitFx;
        public GameObject shieldBreakFx;
        public GameObject parryFx;
        public GameObject koFx;

        [Header("材质（由 Setup VFX 向导生成并赋值）")]
        [Tooltip("命中闪白材质：Unlit/Color 纯白，临时替换角色材质制造闪白")]
        public Material hitFlashMaterial;
        [Tooltip("击飞拖尾材质：Alpha Blended 暖色")]
        public Material trailMaterial;

        [Header("表现参数")]
        [Tooltip("特效默认存活时长（秒）；预制体自带的粒子时长更长时以粒子为准")]
        public float defaultFxLife = 1.0f;
        [Tooltip("轻击特效缩放")]
        public float lightFxScale = 1.0f;
        [Tooltip("中击特效缩放")]
        public float mediumFxScale = 1.25f;
        [Tooltip("重击特效缩放")]
        public float heavyFxScale = 1.6f;
        [Tooltip("护盾类特效缩放")]
        public float shieldFxScale = 1.1f;
        [Tooltip("KO 特效缩放")]
        public float koFxScale = 2.0f;

        [Tooltip("招式/角色专属特效是否也按伤害分级缩放：开启则重击的专属特效更大，关闭则固定 1 倍")]
        public bool scaleOverrideByTier = true;

        [Header("Q13/Q14 程序化兜底配色（无预制体时使用）")]
        [Tooltip("破盾爆发色（青白 = 护盾碎裂）")]
        public Color shieldBreakColor = new Color(0.55f, 0.90f, 1f, 1f);
        [Tooltip("KO 爆发色（金红 = 击飞出界）")]
        public Color koColor = new Color(1f, 0.72f, 0.25f, 1f);

        #endregion

        #region 3. Unity 生命周期

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
        }

        #endregion

        #region 4. 公开 API

        // 【做什么】生成一次命中特效
        // 【参数】position = 命中点；damage = 伤害值（决定分级）；
        //        overridePrefab = AttackData.hitEffectPrefab（逐招覆盖，null 则用分级默认）
        // 【返回】被激活的特效实例（池对象），null = 未配置
        public GameObject SpawnHit(Vector3 position, float damage, GameObject overridePrefab = null)
        {
            HitTier tier = TierFor(damage);
            GameObject prefab = overridePrefab != null ? overridePrefab : TierPrefab(tier);
            // 【为什么】角色专属特效（override）如果固定 1 倍，重击就失去"更炸"的分量感；
            //   这里让它同样跟随分级缩放，保留伤害强度 → 视觉冲击的映射
            float scale = (overridePrefab != null && !scaleOverrideByTier) ? 1f : TierScale(tier);
            return Spawn(prefab, position, scale);
        }

        public GameObject SpawnShieldHit(Vector3 position)
            => Spawn(shieldHitFx, position, shieldFxScale);

        // ============================================================
        // 【Q13 修复 2026-12-05】破盾没有任何表现
        // ------------------------------------------------------------
        // 现象：盾被打碎时盾直接消失，玩家分不清"被打碎"还是"自己收盾"。
        // 根因：这里虽然调 SpawnShieldBreak，但
        //   ① `shieldBreakFx` 字段**默认是空的**（向导没配就永远是 null）；
        //   ② 空值时退回 hitHeavyFx → 观感与普通重击完全一样，等于"没有破盾表现"。
        // 修法：**加程序化兜底爆发**（不依赖任何预制体/美术资源）：
        //   一圈向外扩散的碎片粒子 + 一道闪光环，用代码生成，保证一定有可见反馈。
        //   有正式预制体时仍然优先用它（美术效果更好）。
        // ============================================================
        public GameObject SpawnShieldBreak(Vector3 position)
        {
            var fx = Spawn(shieldBreakFx, position, shieldFxScale * 1.4f);
            if (fx != null) return fx;

            // 无预制体 → 程序化兜底（见下方注释）
            SpawnProceduralBurst(position, shieldBreakColor, 18, 7f, 0.55f);
            return null;
        }

        public GameObject SpawnParry(Vector3 position)
            => Spawn(parryFx != null ? parryFx : shieldBreakFx, position, shieldFxScale * 1.2f);

        // 【Q14 修复 2026-12-05】KO 特效
        // ------------------------------------------------------------
        // 现象：击飞出界毫无表现，下一帧直接进结算。
        // 根因同上：`koFx` 默认空值 → 退回 hitHeavyFx，出界的那一下被"普通重击特效"顶替，
        //   画面读不出"这一击结束了".
        // 修法：程序化兜底 = 更大更慢的冲击波 + 放射线，配合相机白闪（Kill 里已有）。
        public GameObject SpawnKO(Vector3 position)
        {
            var fx = Spawn(koFx, position, koFxScale);
            if (fx != null) return fx;

            SpawnProceduralBurst(position, koColor, 32, 13f, 0.85f);
            SpawnProceduralRing(position, koColor, 0.55f);
            return null;
        }

        // 【做什么】上B 瞬移等"招式自带特效"：优先用招式配置，没有则退回中击特效
        public GameObject SpawnMoveFx(GameObject overridePrefab, Vector3 position)
            => Spawn(overridePrefab != null ? overridePrefab : hitMediumFx, position, mediumFxScale);

        #endregion

        #region 5. 私有实现

        // 【做什么】统一池化生成：取池对象 → 摆位/缩放/随机朝向 → 粒子重播 → 定时回收
        // 【注意】缩放必须每次重置 —— 池对象会残留上一次的缩放
        private GameObject Spawn(GameObject prefab, Vector3 position, float scale)
        {
            if (prefab == null) return null;

            var pool = ResolvePool();
            if (pool == null) return null;

            // 随机绕 Z 轴 → 同一特效连续命中不会完全重复
            Quaternion rotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            GameObject fx = pool.Spawn(prefab, position, rotation);
            if (fx == null) return null;

            fx.transform.localScale = Vector3.one * Mathf.Max(0.01f, scale);

            // 池化对象会带着上次的播放状态，必须 Clear 后重播
            var systems = fx.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                systems[i].Clear(true);
                systems[i].Play(true);
            }

            // 存活时长 = max(配置值, 粒子自身时长)，避免长特效被提前隐藏
            float life = Mathf.Max(defaultFxLife, ResolveParticleLife(systems));
            pool.Despawn(fx, life);
            return fx;
        }

        // 【做什么】取对象池；场景没挂 ObjectPooler 时自建一个（与 AudioManager 的自举思路一致）
        private ObjectPooler _fallbackPool;
        private ObjectPooler ResolvePool()
        {
            if (ObjectPooler.Instance != null) return ObjectPooler.Instance;

            if (_fallbackPool == null)
            {
                var go = new GameObject("[ObjectPooler]");
                _fallbackPool = go.AddComponent<ObjectPooler>();   // Awake 里会设置 Instance
            }
            return _fallbackPool;
        }

        private GameObject TierPrefab(HitTier tier)
        {
            switch (tier)
            {
                case HitTier.Heavy: return hitHeavyFx;
                case HitTier.Medium: return hitMediumFx;
                default: return hitLightFx;
            }
        }

        private float TierScale(HitTier tier)
        {
            switch (tier)
            {
                case HitTier.Heavy: return heavyFxScale;
                case HitTier.Medium: return mediumFxScale;
                default: return lightFxScale;
            }
        }

        // 【做什么】取粒子系统的最长存活时间（发射延迟 + 时长 + 粒子寿命）
        private static float ResolveParticleLife(ParticleSystem[] systems)
        {
            float life = 0f;
            for (int i = 0; i < systems.Length; i++)
            {
                var main = systems[i].main;
                float total = main.duration + main.startDelay.constantMax + main.startLifetime.constantMax;
                if (total > life) life = total;
            }
            return life;
        }

        // ============================================================
        // Q13 / Q14 程序化兜底特效
        // ------------------------------------------------------------
        // 【为什么要有】清单这两条的根因是"该有的特效预制体从来没被配进场景"，
        //   只加载预制体空值检查无法产生任何可见反馈。
        //   这里用代码生成粒子（不依赖任何美术资源），保证"破盾/出界"一定有表现。
        // 【为什么不用 ObjectPooler】这些是极轻量的临时特效（几十个粒子、<1s 自毁），
        //   池化反而要维护一套"程序化特效池"，收益不抵复杂度。
        // ============================================================

        /// <summary>向外飞散的碎片爆发（破盾 / KO 共用，参数控制规模）。</summary>
        private void SpawnProceduralBurst(Vector3 pos, Color color, int count, float speed, float life)
        {
            var go = new GameObject("[FxBurst]");
            go.transform.position = pos;
            var ps = go.AddComponent<ParticleSystem>();

            // 必须先 Stop 再改 main（运行中的粒子系统改 main 会告警）
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 0.12f;
            main.loop = false;
            main.startLifetime = life;
            main.startSpeed = speed;
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.32f);
            main.startColor = color;
            main.gravityModifier = 0.35f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(32, count * 2);
            main.stopAction = ParticleSystemStopAction.Destroy;   // 播完自毁，无需外部回收

            // 球形发射：碎片朝四面八方飞
            var emission = ps.emission;
            emission.enabled = false;   // 不用持续发射，下面一次性 Emit

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.15f;

            var colorOverLifetime = ps.colorOverLifetime;
            colorOverLifetime.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            colorOverLifetime.color = new ParticleSystem.MinMaxGradient(grad);

            var sizeOverLifetime = ps.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f,
                AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));

            ps.Play(true);
            ps.Emit(count);
        }

        /// <summary>向外扩张的圆环（KO 专用：给"这一击结束"加节奏感）。</summary>
        private void SpawnProceduralRing(Vector3 pos, Color color, float life)
        {
            var go = new GameObject("[FxRing]");
            go.transform.position = pos;
            var ps = go.AddComponent<ParticleSystem>();

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 0.1f;
            main.loop = false;
            main.startLifetime = life;
            main.startSpeed = 5.5f;          // 沿圆环法线向外扩张
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 0.7f);
            main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 64;
            main.stopAction = ParticleSystemStopAction.Destroy;

            var emission = ps.emission;
            emission.enabled = false;

            // 圆环发射：沿水平面一圈
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.2f;
            shape.rotation = new Vector3(90f, 0f, 0f);   // 立起来，俯视角下可见

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(color, 0f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);

            ps.Play(true);
            ps.Emit(36);
        }

        #endregion
    }
}
