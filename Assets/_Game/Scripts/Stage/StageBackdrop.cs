using System;
using System.Collections.Generic;
using SuperSmashLike.Managers;
using UnityEngine;

namespace SuperSmashLike.Stage
{
    /// <summary>
    /// 舞台远景层"永不露边"运行时保证。
    ///
    /// 【问题】相机是正交相机，位置随玩家在 StageData.cameraBounds 内移动（缩放 8~20）。
    /// 固定在舞台平面附近的背景板，在相机拉到边界+最大缩放时会被甩出画面 -> 露底。
    ///
    /// 【做法】把每一层远景（天穹 / 剪影环 / 云海 / 浮空岛）的**世界包围盒中心**
    /// 每帧对齐到"相机轴线在该层自身深度处的交点"（正交感相机下即屏幕正中），
    /// 同时**保持该层原有的 z 不变**（只平移 X/Y），并按 followX/followY 保留视差。
    ///   - followX = followY = 1 -> 完全锁定屏幕（等价于"无限远"，永不露边）；
    ///   - followX/Y 取 0~1 之间   -> 保留一层视差（0=世界固定，1=完全跟随）；
    ///   - cameraSpaceOffset       -> 相机 right/up/forward 空间的构图微调。
    /// 因此"覆盖保证"由跟随数学给出，而不是靠把背板堆到超大尺寸硬怼。
    ///
    /// 【重点】不要加 [ExecuteAlways]：编辑器里也会跑，会把预制体资产挪脏。
    /// 编辑器侧需要立即生效时（缩略图 / 验证渲染）显式调 ApplyNow()。
    /// </summary>
    [DisallowMultipleComponent]
    public class StageBackdrop : MonoBehaviour
    {
        [Serializable]
        public class FollowLayer
        {
            [Tooltip("调试标签，不参与计算")]
            public string label;

            [Tooltip("该层根节点：以它（含子节点）的世界包围盒中心作为对齐基准")]
            public Transform target;

            [Tooltip("X 跟随强度：1 = 完全跟随相机（锁定屏幕），0 = 世界固定（有视差）")]
            [Range(0f, 1f)] public float followX = 1f;

            [Tooltip("Y 跟随强度：1 = 完全跟随相机（锁定屏幕），0 = 世界固定（有视差）")]
            [Range(0f, 1f)] public float followY = 1f;

            [Tooltip("是否把该层转成与相机视平面平行。背板/云海/浮空岛组必须 true；360 度环 false")]
            public bool faceCamera = true;

            [Tooltip("相机空间微调：x=right, y=up, z=forward（只改构图，不影响覆盖保证）")]
            public Vector3 cameraSpaceOffset = Vector3.zero;

            // ============================================================
            // 【M17 新增】两个开关，给"按屏幕坐标搭的布景"用
            // ------------------------------------------------------------
            // 背景（为什么需要）：本游戏的相机是**正交 + 固定俯角**，没有透视缩放，
            //   所以"世界坐标里摆远一点"并不等于"看起来远一点"——它只会让物体
            //   沿俯角斜线往上跑（世界 z 每 +1，屏幕 y 就 +0.4167）。
            //   M16 把装饰摆在世界半径 40~80、y=地面高度，结果全部被顶到画面顶部
            //   甚至画面外，于是"镜头拉远后只有中心有东西"。
            //   正确做法：布景直接按**屏幕坐标**摆（StageVisualWizard.CamPoint），
            //   再整组锁死在屏幕上（follow=1,1）。这两个字段就是为此服务。
            // ============================================================

            [Tooltip("以 target 自身原点作为对齐基准，而不是它子物体的包围盒中心。按屏幕坐标搭的布景必须开，否则构图会被包围盒偏移带歪")]
            public bool anchorAtOrigin;

            [Tooltip("正交尺寸基准：大于 0 时，本层缩放会按 (相机正交尺寸 / 本值) 同比缩放，保证镜头拉近拉远时布景始终占同样比例的屏幕。0 = 不缩放")]
            public float referenceOrthoSize;
        }

        [Header("远景层（由 StageVisualWizard 自动填充）")]
        public FollowLayer[] layers = Array.Empty<FollowLayer>();

        [Header("相机")]
        [Tooltip("留空则依次尝试 CameraManager.targetCamera、Camera.main")]
        public Camera targetCamera;

        [Tooltip("兜底：把相机远裁剪面抬到至少这个距离，避免 z 很远的背板被裁掉")]
        public float minFarClipPlane = 400f;

        [Header("自动模式（layers 为空时）")]
        [Tooltip("layers 为空时，退化为把本节点下所有 Renderer 的合并包围盒中心对齐到相机屏幕中心")]
        public bool collectChildRenderers = true;

        private readonly List<Renderer> _buffer = new List<Renderer>(32);

        // 【M17 新增】referenceOrthoSize 功能要记住各层的初始缩放，只记一次，
        //   否则每帧乘一遍会指数发散。
        private readonly Dictionary<Transform, Vector3> _baseScale = new Dictionary<Transform, Vector3>();

        private void LateUpdate()
        {
            ApplyNow();
        }

        /// <summary>立即执行一次跟随对齐（LateUpdate 会调，编辑器验证也会显式调）。</summary>
        public void ApplyNow()
        {
            var cam = ResolveCamera();
            if (cam == null) return;
            var camT = cam.transform;

            if (minFarClipPlane > 0f && cam.farClipPlane < minFarClipPlane)
            {
                cam.farClipPlane = minFarClipPlane;
            }

            if (layers != null && layers.Length > 0)
            {
                for (int i = 0; i < layers.Length; i++)
                {
                    AlignLayer(layers[i], cam, camT);
                }
                return;
            }

            if (collectChildRenderers) AlignMerged(cam, camT);
        }

        // ------------------------------------------------------------
        // 单层对齐
        // ------------------------------------------------------------
        private void AlignLayer(FollowLayer layer, Camera cam, Transform camT)
        {
            if (layer == null || layer.target == null) return;

            // ① 先朝向：背板与视平面平行后，正交感相机下"世界单位 -> 像素"覆盖恒定，
            //    覆盖只取决于尺寸与距离，不再受俯角影响。
            if (layer.faceCamera)
            {
                layer.target.rotation = Quaternion.LookRotation(camT.forward, camT.up);
            }

            // ② 取该层世界包围盒中心
            Bounds b;
            if (!TryGetBounds(layer.target, out b)) return;

            // ②b【M17】按屏幕坐标搭的布景用自身原点做基准：
            //     target 是空节点，子件按 CamPoint 摆好后相对原点是固定构图，
            //     用包围盒中心会被"最高的那棵树/最远那块岩"带偏整个构图。
            if (layer.anchorAtOrigin) b.center = layer.target.position;

            // ②c【M17】正交尺寸联动缩放：镜头从 8 拉到 20 时，
            //     布景如果不跟着放大，画面就会"越拉越空"。
            //     基准缩放只记一次（_baseScale），之后每帧按当前 size / 参考 size 覆盖。
            if (layer.referenceOrthoSize > 0.01f)
            {
                Vector3 baseScale;
                if (!_baseScale.TryGetValue(layer.target, out baseScale))
                {
                    baseScale = layer.target.localScale;
                    _baseScale[layer.target] = baseScale;
                }
                float k = Mathf.Max(0.05f, cam.orthographicSize) / layer.referenceOrthoSize;
                layer.target.localScale = baseScale * k;
                // 缩放变了，包围盒也变了 → 重取一次，否则对齐基准仍是放大前的中心
                Bounds b2;
                if (TryGetBounds(layer.target, out b2))
                {
                    if (layer.anchorAtOrigin) b2.center = layer.target.position;
                    else b.center = b2.center;
                }
            }

            // ③ 保持 z 不变：算出相机轴线在该 z 深度的交点（= 屏幕正中在该深度处的世界位置）
            float z = b.center.z;
            Vector3 axis = AxisPointAtDepth(cam, z);

            // ④ 平移 X/Y（按 follow 强度），z 不动
            float dx = (axis.x - b.center.x) * Mathf.Clamp01(layer.followX);
            float dy = (axis.y - b.center.y) * Mathf.Clamp01(layer.followY);
            layer.target.position += new Vector3(dx, dy, 0f);

            // ⑤ 相机空间构图微调
            if (layer.cameraSpaceOffset != Vector3.zero)
            {
                Vector3 off = camT.right * layer.cameraSpaceOffset.x
                            + camT.up * layer.cameraSpaceOffset.y
                            + camT.forward * layer.cameraSpaceOffset.z;
                layer.target.position += off;
            }
        }

        // ------------------------------------------------------------
        // 退化模式：合并包围盒中心对齐屏幕中心
        // ------------------------------------------------------------
        private void AlignMerged(Camera cam, Transform camT)
        {
            Bounds b;
            if (!TryGetBounds(transform, out b)) return;

            Vector3 axis = AxisPointAtDepth(cam, b.center.z);
            transform.position += new Vector3(axis.x - b.center.x, axis.y - b.center.y, 0f);
        }

        // ------------------------------------------------------------
        // 工具
        // ------------------------------------------------------------

        /// <summary>相机轴线在指定 z 深度处的点（正交/透视通用；相机朝 -Z 拍时同样成立）。</summary>
        public static Vector3 AxisPointAtDepth(Camera cam, float z)
        {
            var camT = cam.transform;
            Vector3 p = camT.position;
            Vector3 fw = camT.forward;
            if (Mathf.Abs(fw.z) < 1e-5f) return new Vector3(p.x, p.y, z);
            float k = (z - p.z) / fw.z;
            if (k < 0f) k = 0f;
            Vector3 hit = p + fw * k;
            return new Vector3(hit.x, hit.y, z);
        }

        /// <summary>该节点下所有有效 Renderer 的世界包围盒（跳过粒子：粒子包围盒会随播放乱跳）。</summary>
        private bool TryGetBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            if (root == null) return false;

            _buffer.Clear();
            root.GetComponentsInChildren(true, _buffer);

            bool has = false;
            for (int i = 0; i < _buffer.Count; i++)
            {
                var r = _buffer[i];
                if (r == null || !r.enabled) continue;
                if (r is ParticleSystemRenderer) continue;
                if (r is TrailRenderer || r is LineRenderer) continue;
                if (!has)
                {
                    bounds = r.bounds;
                    has = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return has;
        }

        private Camera ResolveCamera()
        {
            if (targetCamera != null) return targetCamera;

            var mgr = FindObjectOfType<CameraManager>();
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

        private void OnDrawGizmosSelected()
        {
            if (layers == null) return;
            for (int i = 0; i < layers.Length; i++)
            {
                if (layers[i] == null || layers[i].target == null) continue;
                Bounds b;
                if (!TryGetBounds(layers[i].target, out b)) continue;
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireCube(b.center, b.size);
            }
        }
    }
}
