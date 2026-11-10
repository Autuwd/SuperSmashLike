using UnityEngine;

// ============================================================
// PixelFxSpawner — 像素特效播放器（M14）
// 职责：在世界坐标播放像素特效序列帧，播完自动销毁
// 架构位置：表现层
//
// 【设计取舍·为何用 SpriteRenderer 而不是 world-space Canvas】
//   实测：WorldSpace Canvas + Image 在本项目（正交相机 + 无 CanvasScaler）下
//   要么不渲染、要么尺寸算不对。SpriteRenderer 是 3D 场景里播放序列帧的标准做法，
//   一个 GameObject + 一个组件就能工作，且天然面向相机（可配 Billboard）。
// ============================================================
namespace SuperSmashLike.Core
{
    public class PixelFxSpawner : MonoBehaviour
    {
        private static PixelFxSpawner _instance;

        public static PixelFxSpawner Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindObjectOfType<PixelFxSpawner>();
                    if (_instance == null)
                    {
                        var go = new GameObject("PixelFxSpawner");
                        DontDestroyOnLoad(go);
                        _instance = go.AddComponent<PixelFxSpawner>();
                    }
                }
                return _instance;
            }
        }

        [Header("缩放")]
        [Tooltip("每像素对应的世界单位。实测标定：0.03 时 56px 高的火球约 1.68 单位，\n与角色（约 1.8 单位）比例协调；再大就会盖住角色。")]
        public float worldUnitsPerPixel = 0.03f;

        [Header("渲染层级")]
        [Tooltip("排序层名（留空用 Default）")]
        public string sortingLayer = "Default";
        public int sortingOrder = 100;

        [Header("是否始终面向相机")]
        public bool billboard = true;

        /// <summary>
        /// 在世界坐标播放一个像素特效。
        /// 返回创建的 GameObject（失败返回 null，调用方应退回 3D 粒子）
        /// </summary>
        public GameObject Play(string id, Vector3 worldPos, float scale = 1f, float duration = 0f,
                               bool flipX = false, Transform parent = null)
        {
            var entry = ResolveEntry(id);
            if (entry == null) return null;

            float naturalH = (entry.FrameH > 0 ? entry.FrameH : 1) * worldUnitsPerPixel;
            return Spawn(entry, worldPos, naturalH * Mathf.Max(0.01f, scale),
                         flipX, duration, parent, false, out _);
        }

        // ============================================================
        // 【M14·特效即判定】按"目标世界尺寸"播放攻击特效
        // 【做什么】把整张特效等比缩放到接近 (targetW, targetH)，并把整段动画
        //   压缩进 fitSeconds 内播完（否则 58 帧的重斩特效要 2 秒，比招式还长）。
        // 【返回】actualSize = 特效在场景里真实占据的世界范围 —— 调用方直接拿它当判定框大小，
        //   这样"看到的范围和打得到的范围"完全一致。
        // ============================================================
        public GameObject PlaySized(string id, Vector3 worldPos, float targetW, float targetH,
                                    bool flipX, float fitSeconds, Transform parent,
                                    out Vector2 actualSize)
        {
            actualSize = Vector2.zero;
            var entry = ResolveEntry(id);
            if (entry == null) return null;

            float naturalW = (entry.FrameW > 0 ? entry.FrameW : 1) * worldUnitsPerPixel;
            float naturalH = (entry.FrameH > 0 ? entry.FrameH : 1) * worldUnitsPerPixel;

            // 取两轴缩放比的均值：只按宽算会把纵向特效压扁，只按高算会横向拉爆
            float kx = targetW > 0.01f ? targetW / naturalW : 0f;
            float ky = targetH > 0.01f ? targetH / naturalH : 0f;
            float k;
            if (kx > 0f && ky > 0f) k = (kx + ky) * 0.5f;
            else if (kx > 0f) k = kx;
            else if (ky > 0f) k = ky;
            else k = 1f;
            k = Mathf.Clamp(k, 0.05f, 4f);

            var go = Spawn(entry, worldPos, naturalH * k, flipX, fitSeconds, parent, true, out actualSize);
            return go;
        }

        // ============================================================
        // 【M14·弹体判定】不生成对象，只算出某特效会占多大世界范围
        // 【为什么需要】弹体命中盒必须在"发射前"就定好（弹一出膛就开始飞），
        //   没法像近战那样等 PlaySized 的 out 参数。
        // 【参数】targetHeight <= 0 → 用素材原始尺寸（弹体走这条，视觉与判定严格一致）
        // ============================================================
        public Vector2 MeasureWorldSize(string id, float targetHeight = 0f)
        {
            var entry = ResolveEntry(id);
            if (entry == null) return Vector2.zero;

            float naturalW = (entry.FrameW > 0 ? entry.FrameW : 1) * worldUnitsPerPixel;
            float naturalH = (entry.FrameH > 0 ? entry.FrameH : 1) * worldUnitsPerPixel;

            if (targetHeight <= 0.01f) return new Vector2(naturalW, naturalH);

            float aspect = naturalH > 0.0001f ? naturalW / naturalH : 1f;
            return new Vector2(targetHeight * aspect, targetHeight);
        }

        private PixelFxLibrary.FxEntry ResolveEntry(string id)
        {
            var lib = PixelFxLibrary.Instance;
            if (lib == null) return null;
            var entry = lib.Get(id);
            if (entry == null || entry.frames == null || entry.frames.Length == 0)
                return null;
            return entry;
        }

        // 【参数】targetWorldH = 目标世界高度；lifeSeconds > 0 时兼作"整段动画播完的时间"
        private GameObject Spawn(PixelFxLibrary.FxEntry entry, Vector3 worldPos, float targetWorldH,
                                 bool flipX, float lifeSeconds, Transform parent,
                                 bool forceOnce, out Vector2 actualSize)
        {
            actualSize = Vector2.zero;
            var f0 = entry.frames[0];

            var go = new GameObject($"PixFx_{entry.id}");
            if (parent != null)
                go.transform.SetParent(parent, false);
            go.transform.position = worldPos;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = f0;
            sr.sortingLayerName = sortingLayer;
            sr.sortingOrder = sortingOrder;
            sr.flipX = flipX;

            // 世界尺寸：帧像素 × 每像素世界单位 × 倍率
            float spriteUnits = f0.rect.height / Mathf.Max(1f, f0.pixelsPerUnit);   // 该 sprite 自然高度
            float k = spriteUnits > 0.001f ? targetWorldH / spriteUnits : 1f;
            go.transform.localScale = new Vector3(k, k, 1f);

            float aspect = f0.rect.height > 0.001f ? f0.rect.width / f0.rect.height : 1f;
            actualSize = new Vector2(targetWorldH * aspect, targetWorldH);

            // 播放速度：有 fitSeconds 就把整段压进去，否则用素材自带 fps
            int fps = entry.fps;
            bool loop = forceOnce ? false : entry.loop;
            if (lifeSeconds > 0f)
            {
                fps = Mathf.Clamp(Mathf.RoundToInt(entry.frames.Length / lifeSeconds), 8, 60);
                loop = forceOnce ? false : loop;
            }

            var player = go.AddComponent<PixelFxSpritePlayer>();
            player.Configure(entry.frames, fps, loop);

            if (billboard)
            {
                var bb = go.AddComponent<BillboardToCamera>();
                bb.enabled = true;
            }

            // 生命周期：一次性播完销毁；循环类播 duration 秒
            float life = loop
                ? (lifeSeconds > 0f ? lifeSeconds : 2f)
                : (entry.frames.Length / Mathf.Max(1f, fps)) + 0.15f;
            if (forceOnce && lifeSeconds > 0f) life = lifeSeconds + 0.15f;
            Destroy(go, life);

            return go;
        }

        /// <summary>在命中位置播放（伤害决定尺寸）</summary>
        public GameObject PlayHit(string id, Vector3 worldPos, float damage)
        {
            float scale = Mathf.Lerp(0.75f, 1.6f, Mathf.Clamp01(damage / 22f));
            return Play(id, worldPos, scale);
        }
    }

    /// <summary>SpriteRenderer 版序列帧播放器</summary>
    public class PixelFxSpritePlayer : MonoBehaviour
    {
        private Sprite[] _frames;
        private float _fps = 30f;
        private bool _loop;
        private SpriteRenderer _sr;
        private float _t;
        private int _index;
        private bool _done;

        public void Configure(Sprite[] frames, int fps, bool loop)
        {
            _frames = frames;
            _fps = Mathf.Max(1f, fps);
            _loop = loop;
            _sr = GetComponent<SpriteRenderer>();
            if (_sr != null && _frames != null && _frames.Length > 0)
                _sr.sprite = _frames[0];
        }

        private void Update()
        {
            if (_done || _frames == null || _frames.Length == 0 || _sr == null) return;

            _t += Time.deltaTime;
            float step = 1f / _fps;
            while (_t >= step)
            {
                _t -= step;
                _index++;
                if (_index >= _frames.Length)
                {
                    if (_loop) _index = 0;
                    else { _index = _frames.Length - 1; _done = true; break; }
                }
                _sr.sprite = _frames[_index];
            }
        }
    }

    /// <summary>让对象始终面向主相机</summary>
    public class BillboardToCamera : MonoBehaviour
    {
        private Camera _cam;

        private void LateUpdate()
        {
            if (_cam == null) _cam = Camera.main;
            if (_cam == null) return;
            transform.rotation = _cam.transform.rotation;
        }
    }
}
