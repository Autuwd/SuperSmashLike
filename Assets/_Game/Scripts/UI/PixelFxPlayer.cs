using UnityEngine;
using UnityEngine.UI;

// ============================================================
// PixelFxPlayer — 像素特效序列帧播放器（M14 原型验证用）
// 职责：按 fps 循环/单次播放一组 Sprite（从 pixelfx 的 sprite sheet 切片得来）
// 架构位置：表现层（原型验证，后续可扩展成技能命中特效）
//
// 【用途】只为让主人看到"像素特效在 3D 场景里到底是什么观感"。
//   接受则扩展为技能特效系统；不接受直接删。
// ============================================================
namespace SuperSmashLike.UI
{
    public class PixelFxPlayer : MonoBehaviour
    {
        [Header("帧序列")]
        public Sprite[] frames;

        [Header("播放参数")]
        public float fps = 30f;
        public bool loop = true;

        [Header("目标")]
        public Image target;

        private float _t;
        private int _index;
        private bool _done;

        private void Awake()
        {
            if (target == null) target = GetComponent<Image>();
        }

        public void Play(Sprite[] list, float framesPerSecond, bool doLoop)
        {
            frames = list;
            fps = framesPerSecond;
            loop = doLoop;
            _t = 0f;
            _index = 0;
            _done = false;
            ApplyFrame(0);
        }

        private void Update()
        {
            if (frames == null || frames.Length == 0 || target == null) return;
            if (_done) return;

            _t += Time.unscaledDeltaTime;
            float step = 1f / Mathf.Max(1f, fps);

            while (_t >= step)
            {
                _t -= step;
                _index++;

                if (_index >= frames.Length)
                {
                    if (loop) _index = 0;
                    else { _index = frames.Length - 1; _done = true; break; }
                }
                ApplyFrame(_index);
            }
        }

        private void ApplyFrame(int i)
        {
            if (target == null || frames == null || i < 0 || i >= frames.Length) return;
            var sp = frames[i];
            if (sp == null) return;
            target.sprite = sp;
            target.type = Image.Type.Simple;
            target.preserveAspect = true;
        }
    }
}
