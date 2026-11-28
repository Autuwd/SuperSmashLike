using System.Collections.Generic;
using UnityEngine;

namespace SuperSmashLike.Combat
{
    /// <summary>
    /// 运行时判定框可视化。
    /// 在 Game 视图里用 GL 画线框（OnDrawGizmos 只在 Scene 视图可见，测玩法时看不到）。
    /// 每个角色挂一个，自动收集自己身上的 Hitbox 并每帧重画。
    /// </summary>
    public class HitboxDebugDrawer : MonoBehaviour
    {
        // 【M16 修正】默认关闭。
        //   原来 drawEnabled 默认 true，于是**正式对战**里角色身上一直画着红色判定框，
        //   地牢 Play 截图里那两个红色 X 就是它（看着像贴图错误）。
        //   判定框可视化是训练/调试用的：现在默认关，由 TrainingModeController 在训练模式打开。
        public bool drawEnabled = false;

        [Tooltip("激活中的判定框颜色（正在出判定帧）")]
        public Color activeColor = new Color(1f, 0.25f, 0.2f, 0.9f);

        [Tooltip("待机（未激活）判定框颜色")]
        public Color idleColor = new Color(0.3f, 0.8f, 1f, 0.25f);

        [Tooltip("抓取框颜色")]
        public Color grabColor = new Color(1f, 0.85f, 0.2f, 0.7f);

        [Header("抓取框（从 FighterController 读）")]
        public bool drawGrabBox = true;

        private Hitbox[] _hitboxes;
        private SuperSmashLike.Core.FighterController _fc;
        private Material _lineMat;

        private void Awake()
        {
            _hitboxes = GetComponentsInChildren<Hitbox>(true);
            _fc = GetComponent<SuperSmashLike.Core.FighterController>();
        }

        private void OnEnable()
        {
            if (_hitboxes == null || _hitboxes.Length == 0)
                _hitboxes = GetComponentsInChildren<Hitbox>(true);
        }

        private void OnRenderObject()
        {
            if (!drawEnabled) return;

            if (_lineMat == null)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                if (shader == null) return;
                _lineMat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _lineMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _lineMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
                _lineMat.SetInt("_ZWrite", 0);
            }

            _lineMat.SetPass(0);

            if (_hitboxes != null)
            {
                foreach (var hb in _hitboxes)
                {
                    if (hb == null) continue;
                    var box = hb.GetComponent<BoxCollider2D>();
                    if (box == null) continue;
                    Color c = hb.IsActive ? activeColor : idleColor;
                    DrawBox(box, c);
                }
            }

            if (drawGrabBox && _fc != null)
                DrawGrabBox();
        }

        // 【做什么】把 BoxCollider2D 的当前世界包围盒画成矩形（含激活状态填充）
        private static void DrawBox(BoxCollider2D box, Color c)
        {
            Vector2 center = box.transform.TransformPoint(box.offset);
            Vector2 half = Vector2.Scale(box.size * 0.5f, box.transform.lossyScale);
            half = new Vector2(Mathf.Abs(half.x), Mathf.Abs(half.y));

            float x0 = center.x - half.x, x1 = center.x + half.x;
            float y0 = center.y - half.y, y1 = center.y + half.y;
            const float z = -1f;

            // 边框
            GL.Begin(GL.LINES);
            GL.Color(c);
            GL.Vertex3(x0, y0, z); GL.Vertex3(x1, y0, z);
            GL.Vertex3(x1, y0, z); GL.Vertex3(x1, y1, z);
            GL.Vertex3(x1, y1, z); GL.Vertex3(x0, y1, z);
            GL.Vertex3(x0, y1, z); GL.Vertex3(x0, y0, z);
            GL.End();

            // 激活时加半透明填充，一眼能看出判定帧是否开着
            if (c.a > 0.5f)
            {
                var fill = c; fill.a = 0.18f;
                GL.Begin(GL.QUADS);
                GL.Color(fill);
                GL.Vertex3(x0, y0, z); GL.Vertex3(x0, y1, z);
                GL.Vertex3(x1, y1, z); GL.Vertex3(x1, y0, z);
                GL.End();
            }
        }

        // 【做什么】画抓取框 —— TryGrab 用的是 Physics2D.OverlapBoxAll，不是 Hitbox 组件，得单独画
        private void DrawGrabBox()
        {
            Vector2 size = _fc.grabBoxSize;
            Vector2 offset = _fc.grabBoxOffset;
            float dir = _fc.isFacingRight ? 1f : -1f;
            Vector2 center = (Vector2)transform.position
                             + new Vector2(offset.x * dir, offset.y);

            float x0 = center.x - size.x * 0.5f, x1 = center.x + size.x * 0.5f;
            float y0 = center.y - size.y * 0.5f, y1 = center.y + size.y * 0.5f;
            const float z = -1f;

            GL.Begin(GL.LINES);
            GL.Color(grabColor);
            GL.Vertex3(x0, y0, z); GL.Vertex3(x1, y0, z);
            GL.Vertex3(x1, y0, z); GL.Vertex3(x1, y1, z);
            GL.Vertex3(x1, y1, z); GL.Vertex3(x0, y1, z);
            GL.Vertex3(x0, y1, z); GL.Vertex3(x0, y0, z);
            GL.End();
        }
    }
}
