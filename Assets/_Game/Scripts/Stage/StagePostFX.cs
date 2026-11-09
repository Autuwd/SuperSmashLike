using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;

// ============================================================
// StagePostFX — 全局画面后处理（Bloom + 暗角 + 色彩分级）
// 职责：
//   1. 在场景相机上挂 PostProcessVolume（全局，优先级高）
//   2. 按当前舞台主题调整参数（明亮场景轻 Bloom，暗场景重暗角）
// 架构位置：渲染层，场景中一个实例（挂在 Camera 或任意常驻对象）
// 依赖：com.unity.postprocessing 3.4.0（Built-in RP）
//
// 【重点·降级安全】若后处理包被移除，本类编译失败会连带整个程序集失败；
//   因此把与后处理相关的代码全部放在本文件内，移除包时只需删掉本文件。
// ============================================================
namespace SuperSmashLike.Stage
{
    [RequireComponent(typeof(Camera))]
    public class StagePostFX : MonoBehaviour
    {
        [Header("全局强度（0 = 关闭后处理）")]
        [Range(0f, 2f)] public float bloomIntensity = 0.55f;
        [Range(0f, 2f)] public float vignetteIntensity = 0.42f;
        [Range(0f, 1f)] public float saturation = 0.14f;
        [Range(0f, 2f)] public float contrast = 0.10f;

        private PostProcessVolume _volume;
        private Bloom _bloom;
        private Vignette _vignette;
        private ColorGrading _grading;

        private void Awake()
        {
            EnsureVolume();
        }

        private void OnEnable()
        {
            EnsureVolume();
            ApplyAll();
        }

        private void EnsureVolume()
        {
            if (_volume != null) return;

            var profile = ScriptableObject.CreateInstance<PostProcessProfile>();

            _bloom = profile.AddSettings<Bloom>();
            _bloom.enabled.Override(true);
            _bloom.intensity.Override(bloomIntensity);
            _bloom.threshold.Override(1.0f);
            _bloom.softKnee.Override(0.6f);
            _bloom.diffusion.Override(7.5f);

            _vignette = profile.AddSettings<Vignette>();
            _vignette.enabled.Override(true);
            _vignette.intensity.Override(vignetteIntensity);
            _vignette.smoothness.Override(0.42f);
            _vignette.color.Override(new Color(0.02f, 0.02f, 0.05f));
            _vignette.rounded.Override(false);

            _grading = profile.AddSettings<ColorGrading>();
            _grading.enabled.Override(true);
            _grading.saturation.Override(saturation);
            _grading.contrast.Override(contrast);
            _grading.tonemapper.Override(Tonemapper.Neutral);

            // 运行时创建的 Volume（不落盘，避免污染场景资产）
            var go = new GameObject("StagePostFX_Volume");
            go.transform.SetParent(transform, false);
            _volume = go.AddComponent<PostProcessVolume>();
            _volume.isGlobal = true;
            _volume.priority = 1.5f;
            _volume.sharedProfile = profile;
            _volume.weight = 1f;
        }

        public void ApplyAll()
        {
            if (_bloom != null) _bloom.intensity.Override(bloomIntensity);
            if (_vignette != null) _vignette.intensity.Override(vignetteIntensity);
            if (_grading != null)
            {
                _grading.saturation.Override(saturation);
                _grading.contrast.Override(contrast);
            }
        }

        // 【对外】按舞台亮暗程度调整（暗图重暗角、亮图轻 Bloom）
        public void SetMood(float lightness)
        {
            bloomIntensity = Mathf.Lerp(0.35f, 0.75f, 1f - lightness);
            vignetteIntensity = Mathf.Lerp(0.30f, 0.60f, 1f - lightness);
            ApplyAll();
        }
    }
}
