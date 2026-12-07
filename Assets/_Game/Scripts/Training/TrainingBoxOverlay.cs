using System.Collections.Generic;
using SuperSmashLike.Combat;
using SuperSmashLike.Core;
using UnityEngine;

// ============================================================
// TrainingBoxOverlay — 训练模式判定框游戏内可视化
// 职责：在 Game 视图（不只是 Scene 视图）常开绘制判定框
//
// 【U29-C2 2026-12-05 判定框分色】主人勾选的训练功能之一。
//   旧实现直接读**每个 Hitbox 实例自己序列化**的 activeColor/inactiveColor：
//     · 这些颜色散落在几十个预制体里，改一处不影响别处；
//     · Hurtbox 只有一种半透明橙 → 分不出"受击框 / 推挤框"；
//     · 无法整体统一配色（想换一套颜色得逐个预制体改）。
//   现在改为**由本组件统一决定颜色**，并提供一整套可调配置：
//     攻击框·激活   红   （打到了）
//     攻击框·未激活 灰蓝 （招式挥出去但没判定）
//     受击框        青   （可被打到的身体）
//     推挤框        黄   （角色之间互相推的碰撞体）
//   另提供"仅显示攻击框 / 仅显示受击框"的过滤，配合独立开关用。
// ============================================================
namespace SuperSmashLike.Training
{
    public class TrainingBoxOverlay : MonoBehaviour
    {
        [Tooltip("是否显示判定框")]
        public bool showBoxes = true;

        [Header("【U29-C2】分色配置（本组件统一决定，不读各实例的颜色）")]
        [Tooltip("攻击框·激活（判定生效中）")]
        public Color hitActiveColor = new Color(1f, 0.20f, 0.20f, 0.95f);
        [Tooltip("攻击框·未激活（招式挥出但无判定）")]
        public Color hitInactiveColor = new Color(0.45f, 0.55f, 0.70f, 0.55f);
        [Tooltip("受击框（可被打到的身体）")]
        public Color hurtColor = new Color(0.20f, 0.85f, 0.95f, 0.75f);
        [Tooltip("推挤框（角色之间互相推的碰撞体）")]
        public Color pushColor = new Color(1f, 0.85f, 0.25f, 0.60f);

        [Header("【U29-C2】显示过滤")]
        [Tooltip("显示攻击框")]
        public bool showHitboxes = true;
        [Tooltip("显示受击框")]
        public bool showHurtboxes = true;
        [Tooltip("显示推挤框（角色主碰撞体）")]
        public bool showPushboxes = false;

        [Tooltip("判定框刷新间隔（秒）；判定的开/关实时读取，这里只控制重新搜集对象的频率")]
        public float refreshInterval = 0.5f;

        private Material _lineMat;
        private float _nextRefresh;
        private readonly List<Hitbox> _hitboxes = new();
        private readonly List<Hurtbox> _hurtboxes = new();
        private readonly List<FighterController> _fighters = new();

        private void OnRenderObject()
        {
            if (!showBoxes) return;
            if (GameManager.Instance == null) return;
            // 【M16·修「正式对战里一直画红色判定框」】
            //   原来只靠 `CurrentGameState != GameState.Training` 早退。
            //   但 OnRenderObject 是**每个相机、每帧**都会回调的，且 GL 批次在 Editor 下
            //   可能被延迟执行；一旦状态切到 Result/Battle 的那一帧还有残留批次，
            //   训练用的红框就会画进战斗/结算画面（主人看到的红色 X）。
            //   现在用双保险：①状态必须严格是 Training；②不在训练时直接 return，
            //   并且不建立任何 GL 状态。开关恢复由 showBoxes 字段负责（训练菜单里切换）。
            if (GameManager.Instance.CurrentGameState != GameState.Training) return;

            Camera cam = Camera.main;
            if (cam == null || Camera.current != cam) return;   // 只画一次，避免多相机重复

            if (_lineMat == null) CreateMaterial();
            if (_lineMat == null) return;

            if (Time.unscaledTime >= _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + Mathf.Max(0.1f, refreshInterval);
                RefreshLists();
            }

            _lineMat.SetPass(0);
            GL.PushMatrix();
            GL.LoadOrtho();
            GL.Begin(GL.LINES);

            // ---- 攻击框：激活红 / 未激活灰蓝 ----
            if (showHitboxes)
            {
                for (int i = 0; i < _hitboxes.Count; i++)
                {
                    var hb = _hitboxes[i];
                    if (hb == null) continue;
                    var col = hb.GetComponent<Collider2D>();
                    if (col == null) continue;
                    DrawBox(cam, col, hb.IsActive ? hitActiveColor : hitInactiveColor);
                }
            }

            // ---- 受击框：青 ----
            if (showHurtboxes)
            {
                for (int i = 0; i < _hurtboxes.Count; i++)
                {
                    var hu = _hurtboxes[i];
                    if (hu == null) continue;
                    var col = hu.GetComponent<Collider2D>();
                    if (col == null) continue;
                    DrawBox(cam, col, hurtColor);
                }
            }

            // ---- 推挤框：黄（角色主碰撞体，不含触发器）----
            if (showPushboxes)
            {
                for (int i = 0; i < _fighters.Count; i++)
                {
                    var f = _fighters[i];
                    if (f == null || f.mainCollider == null) continue;
                    if (f.mainCollider.isTrigger) continue;
                    DrawBox(cam, f.mainCollider, pushColor);
                }
            }

            GL.End();
            GL.PopMatrix();
        }

        private void CreateMaterial()
        {
            var sh = Shader.Find("Hidden/Internal-Colored");
            if (sh == null) return;
            _lineMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            _lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            _lineMat.SetInt("_ZWrite", 0);
            _lineMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        }

        private void RefreshLists()
        {
            _hitboxes.Clear();
            _hurtboxes.Clear();
            _fighters.Clear();
            _hitboxes.AddRange(Object.FindObjectsOfType<Hitbox>());
            _hurtboxes.AddRange(Object.FindObjectsOfType<Hurtbox>());
            _fighters.AddRange(Object.FindObjectsOfType<FighterController>());
        }

        private static void DrawBox(Camera cam, Collider2D col, Color color)
        {
            Vector2 center;
            Vector2 size;

            if (col is BoxCollider2D box)
            {
                center = col.transform.TransformPoint(box.offset);
                size = Vector2.Scale(box.size, col.transform.lossyScale);
            }
            else if (col is CircleCollider2D circle)
            {
                center = col.transform.TransformPoint(circle.offset);
                float r = circle.radius * Mathf.Abs(col.transform.lossyScale.x);
                size = new Vector2(r * 2f, r * 2f);
            }
            else
            {
                return;
            }

            Vector2 h = size * 0.5f;
            Vector3 c0 = new Vector3(center.x - h.x, center.y - h.y, 0f);
            Vector3 c1 = new Vector3(center.x + h.x, center.y - h.y, 0f);
            Vector3 c2 = new Vector3(center.x + h.x, center.y + h.y, 0f);
            Vector3 c3 = new Vector3(center.x - h.x, center.y + h.y, 0f);

            GL.Color(color);
            Line(cam, c0, c1);
            Line(cam, c1, c2);
            Line(cam, c2, c3);
            Line(cam, c3, c0);
        }

        private static void Line(Camera cam, Vector3 a, Vector3 b)
        {
            GL.Vertex(ToViewport(cam, a));
            GL.Vertex(ToViewport(cam, b));
        }

        private static Vector3 ToViewport(Camera cam, Vector3 world)
        {
            Vector3 sp = cam.WorldToScreenPoint(world);
            return new Vector3(sp.x / Screen.width, sp.y / Screen.height, 0f);
        }

        private void OnDestroy()
        {
            if (_lineMat != null) Destroy(_lineMat);
        }
    }
}
