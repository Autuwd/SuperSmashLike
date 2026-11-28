using UnityEngine;
using UnityEngine.Rendering;

// ============================================================
// StageAtmosphere — 舞台氛围载体（每张舞台预制体里挂一个）
// 职责：
//   1. 保存该舞台的环境光色 / 雾色 / 雾浓度（由 StageVisualWizard 写进预制体）
//   2. 舞台被加载时把本舞台的氛围应用到场景（切换舞台自动换气氛）
// 架构位置：Stage 层，与 StageManager 配合
//
// 【重点·为什么用组件而不是直接改 RenderSettings】
//   直接改场景 RenderSettings 会被场景保存覆盖，5 张图只能固定一套气氛。
//   做成组件后，每张图的氛围跟着预制体走，切换舞台 = 自动换天的颜色与雾。
// ============================================================
namespace SuperSmashLike.Stage
{
    public class StageAtmosphere : MonoBehaviour
    {
        [Header("氛围参数（由 StageVisualWizard 写入）")]
        public Color ambientColor = new Color(0.34f, 0.42f, 0.56f, 1f);
        public Color fogColor = new Color(0.52f, 0.64f, 0.82f, 1f);
        [Range(0f, 0.2f)] public float fogDensity = 0.008f;
        public bool enableFog = true;

        [Header("天空盒（M13 天穹，第 1 层背景的兜底）")]
        [Tooltip("本舞台的 Skybox 材质；赋值后 Apply() 会写进 RenderSettings.skybox，相机 ClearFlags=Skybox 时生效")]
        public Material skyboxMaterial;
        [Tooltip("是否把 skyboxMaterial 应用到 RenderSettings.skybox")]
        public bool applySkybox = true;

        [Header("运行时应用")]
        [Tooltip("舞台被 StageManager 实例化后自动应用（关闭则需手动调 Apply()）")]
        public bool applyOnEnable = true;

        private void OnEnable()
        {
            if (applyOnEnable) Apply();
        }

        /// <summary>把本舞台的氛围应用到场景</summary>
        public void Apply()
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambientColor;

            RenderSettings.fog = enableFog;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = fogDensity;

            // 天穹第 1 层：真正让相机看不清"画面外"的是天空盒，
            // 但它只在 Camera.clearFlags = Skybox 时可见，所以 M13 还额外做了跟随相机的天穹背板兜底。
            if (applySkybox && skyboxMaterial != null)
            {
                RenderSettings.skybox = skyboxMaterial;
            }
        }
    }
}
