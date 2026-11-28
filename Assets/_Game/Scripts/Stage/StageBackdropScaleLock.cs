using UnityEngine;

namespace SuperSmashLike.Stage
{
    /// <summary>
    /// 【M19·第三版】远景背板 = **屏幕固定的整幅画面**。
    ///
    /// 【为什么要第三版（前两版都被主人 Play 打回）】
    ///   第一版：LateUpdate 每帧搬到相机轴线 → 与 CameraManager 执行顺序不确定 → **上下抖**。
    ///   第二版：想用 SetParent(相机) 一劳永逸 → **预制体实例上 SetParent 不生效**
    ///           （实测 parent 仍是舞台根节点），所以根本没挂上去。
    ///
    /// 【第三版做法：每帧直接算世界变换，不依赖父子关系】
    ///   背板位置 = 相机位置 + 相机 forward * distance
    ///   背板朝向 = 相机朝向
    ///   背板尺寸 = 屏幕尺寸 × coverMargin（屏幕高 = 2*ortho，宽 = 高*aspect）
    ///
    /// 【执行顺序·关键】用 `[DefaultExecutionOrder(10000)]` 保证在所有相机脚本
    ///   （CameraManager 是 LateUpdate 默认顺序 0）之后执行，取到的是**本帧最终**的相机位姿。
    ///   第一版抖动就是因为顺序不定，可能用了上一帧的位置。
    ///
    /// 【效果】
    ///   · 背板永远铺满整屏（× 1.6 余量）→ 相机怎么动都不会露边
    ///   · 位置完全跟着相机 → 在画面上**一动不动**
    ///   · 尺寸随 orthographicSize 变化 → 拉远拉近时构图稳定
    ///   这正是主人 2026-11-27 的要求：
    ///   「这个图不会随着相机转动而移动，只是会随着画面缩放而变化」。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10000)]
    public class StageBackdropScaleLock : MonoBehaviour
    {
        [Tooltip("挂在相机前方的距离。正交相机下不影响大小，但必须 > 近裁剪面且 < 远裁剪面")]
        public float distance = 40f;

        [Tooltip("覆盖倍数：1.0 = 刚好铺满屏幕，1.6 = 四周各留 30% 余量（推荐）")]
        public float coverMargin = 1.6f;

        [Tooltip("留空则依次尝试 CameraManager.targetCamera、Camera.main")]
        public Camera targetCamera;

        // ---- 兼容第一/二版遗留字段（不再使用，保留避免 Inspector 丢引用报错）----
        [HideInInspector] public float referenceOrthoSize = 20f;
        [HideInInspector] public bool snapToCameraForward = true;
        [HideInInspector] public bool pinToScreen = true;
        [HideInInspector] public float pinnedZ = 300f;
        [HideInInspector] public float screenOffsetY = 0f;

        private void LateUpdate()
        {
            Apply();
        }

        /// <summary>立即应用一次（编辑器验证渲染会显式调）。</summary>
        public void Apply()
        {
            var cam = ResolveCamera();
            if (cam == null) return;

            var ct = cam.transform;

            // ① 位置：相机正前方 distance 处（每帧跟随，保证在画面上纹丝不动）
            transform.position = ct.position + ct.forward * distance;

            // ② 朝向：与相机一致（正面朝镜头）
            transform.rotation = ct.rotation;

            // ③ 尺寸：按当前正交尺寸 + 宽高比现算，× 覆盖倍数
            //    正交相机：可见高 = 2*ortho，可见宽 = 高 * aspect
            //    Quad 是 1×1 单位，所以 localScale 直接等于"要覆盖的世界尺寸"
            float screenH = 2f * cam.orthographicSize;
            float screenW = screenH * cam.aspect;
            float m = Mathf.Max(1f, coverMargin);
            transform.localScale = new Vector3(screenW * m, screenH * m, 1f);
        }

        private Camera ResolveCamera()
        {
            if (targetCamera != null) return targetCamera;

            var mgr = FindObjectOfType<Managers.CameraManager>();
            if (mgr != null && mgr.targetCamera != null)
            {
                targetCamera = mgr.targetCamera;
                return targetCamera;
            }

            var main = Camera.main;
            if (main != null)
            {
                targetCamera = main;
                return targetCamera;
            }
            return null;
        }
    }
}
