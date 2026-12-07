using UnityEngine;
using SuperSmashLike.Core;
using System.Collections.Generic;
using UnityEngine.UI;

// ============================================================
// CameraManager — 摄像机管理器
// 职责：
//   1. 大乱斗风格的多目标跟踪摄像机
//   2. 自动计算所有存活玩家的中心点
//   3. 根据玩家分散程度自动缩放（距离远→拉远，距离近→推近）
//   4. 限制摄像机移动范围（不超出舞台边界）
//   5. 提供打击感反馈：Shake（震屏）、FlashWhite（全屏闪白）
// 架构位置：Managers 层，场景中挂载在 Camera 物体上
// 依赖：GameManager（读 ActivePlayers）
// 被谁使用：Hitbox（震屏）、FighterController（盾反/受身闪白）
//
// 关键技术：
//   - SmoothDamp：平滑跟随，避免摄像机抖动
//   - InverseLerp：把玩家分散距离映射到推拉距离
//   - LateUpdate：在所有 Update 执行完后更新，确保玩家位置已更新
// 【注意】必须在 LateUpdate 算相机 —— 放 Update 会因时序问题导致抖动
//
// 【2026-11-28 方案C：正交 → 透视】
//   为什么要改：正交俯视下"地面必然占满画面"，远景背板只能在上下露一条边，
//   和大乱斗（透视 + 地平线在画面中部、天空占上半）的观感差别很大。
//   改法：orthographic=false + fieldOfView，变焦从"改 orthographicSize"改成"改相机到注视点的距离"（推拉）。
//   关键换算：透视可见高度 = 2 * 距离 * tan(FOV/2)，所以旧 ortho 8~20 → 距离 17~43（FOV 50）。
// ============================================================
namespace SuperSmashLike.Managers
{
    public class CameraManager : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Header("Camera Settings")]
        public Camera targetCamera;                        // 要控制的摄像机（默认 main camera）

        // 【2026-11-28 方案C·正交→透视】不再用 orthographicSize，改用「透视 + 推拉变焦」
        [Tooltip("透视相机的垂直视野角（度）。50 接近大乱斗的观感，越大越广角、纵深压缩越强")]
        public float fieldOfView = 50f;

        [Tooltip("俯角（度）。0 = 完全水平（地平线在画面正中，天空占上半、地面占下半）；越大越俯视（地面占得越多）")]
        public float cameraPitch = 6f;

        [Tooltip("注视点在角色中心之上多少（让角色略偏画面下方，上半留给天空）")]
        public float focusHeight = 0.5f;

        [Header("Zoom (dolly)")]
        // ============================================================
        // 【W03 第二次改版 2026-12-06 13:26】改回大乱斗的真正方案
        // ------------------------------------------------------------
        // 【上一版为什么错】上一版用"**两人间距 spread**"决定推远：
        //   spread ≤ nearFieldGrace(7) 就锁死在 minDistance。
        //   而格斗实战胜负手都在 0~8 格内 → 几乎永远锁最小距离，
        //   主人实测："现在视角不会随角色远近而缩放了，几乎不会变化"。完全正确，这是设计错。
        //
        // 【大乱斗的真实规则（主人这次说清楚了）】
        //   ① 角色都在画面内 → **画幅不变**（不因为两人靠近就推近、也不因为拉开就乱推）；
        //   ② 有角色**快要碰到画面边界** → 开始拉远，保证角色不出画；
        //   ③ 拉远有**上限**（maxDistance）；
        //   ④ **击飞区在"最大画幅"之外一圈**（不是"当前画幅"之外）——
        //      这是关键：这样被击飞后角色会先飞出可见画面，但**还没到击飞区**，
        //      才有空间用返场能力飞回来。上一版绑"当前画幅"导致击飞区随贴脸缩到 ±10，
        //      一碰就死，返场能力完全没用。
        //
        // 【实现】zoom 由 `requiredDistance`（把所有角色框进画面所需的最小距离）决定：
        //   构图目标：让存活角色都落在画面的 `safeFrameRatio`（0.78 = 78% 宽高）以内。
        //   需要距离 = 角色包围盒半尺寸 / (tan(FOV/2) × safeFrameRatio)。
        //   角色都在中心 → required 很小 → 夹到 minDistance（画幅不变）；
        //   有人跑向边上 → required 增大 → 拉远 → 夹在 maxDistance。
        // ============================================================
        public float minDistance = 11f;           // 最近距离（角色都在画面中部时的常态画幅）
        public float maxDistance = 30f;           // 最远距离（拉远上限，击飞区据此外扩）
        public float zoomSmoothTime = 0.3f;       // 缩放平滑时间（推拉速度）

        [Tooltip("构图安全框：让角色都落在画面的这个比例以内（0.78 = 78% 宽高）。越小越早拉远")]
        public float safeFrameRatio = 0.78f;

        [Tooltip("拉远的提前量（世界单位）：角色离边界还有这么远就开始拉，避免贴边才动的突变")]
        public float edgeLookahead = 2f;

        // ============================================================
        // 【W03 2026-12-06 第二版】旧序列化值自愈（本项目踩过多次的坑）
        // ------------------------------------------------------------
        // 【实测】改完代码后运行态读到的仍是场景里存的值（先后见过 17/43、11/26），
        //   代码里改字段初值对已存在的场景实例完全无效（排期表 R5-3 那条）。
        //   不处理的话，主人永远看不到新画幅，会一直说"改了没反应"。
        // 【做法】运行时把"旧版量程"识别出来并校正到新值。
        //   判据用旧默认值特征对（17/43 与 11/26），只在这两对上生效，
        //   不覆盖主人以后手工调过的任何其它值。
        // ============================================================
        private void NormalizeLegacyZoomRange()
        {
            bool legacyA = Mathf.Approximately(minDistance, 17f) && Mathf.Approximately(maxDistance, 43f);
            bool legacyB = Mathf.Approximately(minDistance, 11f) && Mathf.Approximately(maxDistance, 26f);

            if (legacyA || legacyB)
            {
                minDistance = 11f;
                maxDistance = 30f;

                if (safeFrameRatio <= 0.01f) safeFrameRatio = 0.78f;

                Debug.Log($"[CameraManager] W03 量程已校正为 min={minDistance} max={maxDistance} safeFrame={safeFrameRatio}");
            }

            // 新字段在旧场景里是 0（序列化时还不存在）→ 补默认
            if (safeFrameRatio <= 0.01f) safeFrameRatio = 0.78f;
            if (edgeLookahead < 0f) edgeLookahead = 2f;
        }

        [Header("Movement")]
        public float moveSmoothTime = 0.15f;                // 移动平滑时间
        public Vector2 cameraBoundsMin = new(-20f, -10f);   // 摄像机移动范围最小值（左下）
        public Vector2 cameraBoundsMax = new(20f, 15f);     // 摄像机移动范围最大值（右上）

        #endregion

        #region 2. 运行时状态

        private Vector3 moveVelocity;      // SmoothDamp 速度引用（机位移动）
        private Vector3 lookAtVelocity;    // SmoothDamp 速度引用（注视点）
        private float zoomVelocity;       // SmoothDamp 速度引用（推拉距离）
        private float currentDistance;    // 当前相机到注视点的距离（透视下取代 orthographicSize）
        private Vector3 currentLookAt;    // 当前注视点（平滑后）
        private bool viewInitialized;     // 首帧直接吸附，避免从场景里的旧位置飞过去

        // 震屏
        private float shakeIntensity;    // 当前震动强度
        private float shakeDuration;     // 总震动时长
        private float shakeElapsed;      // 已震动时间

        // 全屏闪白（代码自动创建，零场景操作）
        private Image whiteFlashImage;

        #endregion

        #region 3. Unity 生命周期

        // 【做什么】代码自动创建全屏白块（ScreenSpace Overlay Canvas + 拉伸 Image）
        // 【注意】跨场景常驻（选人 → 战斗通用），所以 DontDestroyOnLoad
        private void Awake()
        {
            var canvasGO = new GameObject("ParryFlashCanvas");
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var imgGO = new GameObject("WhiteFlash");
            imgGO.transform.SetParent(canvasGO.transform, false);

            var img = imgGO.AddComponent<Image>();
            img.color = new Color(1f, 1f, 1f, 0f);    // 默认全透明
            img.raycastTarget = false;                 // 不挡 UI 点击

            var rt = img.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;                // 全屏四角拉伸
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            whiteFlashImage = img;
            DontDestroyOnLoad(canvasGO);
        }

        private void Start()
        {
            NormalizeLegacyZoomRange();   // 【W03】先把场景里的旧量程校正掉，再算首帧机位

            if (targetCamera == null) targetCamera = Camera.main;

            // 【2026-11-28 方案C】透视相机：这里只做一次配置，之后不再每帧写 orthographicSize。
            // 【历史坑】旧版曾在此强制覆盖 cameraOffset（序列化旧值会盖掉代码默认值）；
            //   现在 offset 由 fieldOfView/cameraPitch/minDistance/maxDistance 推导，不再需要该覆盖。
            if (targetCamera != null)
            {
                targetCamera.orthographic = false;
                targetCamera.fieldOfView = fieldOfView;
            }

            currentDistance = minDistance;
            currentLookAt = transform.position + transform.forward * currentDistance;
            viewInitialized = false;
        }

        // 【做什么】每帧跟随：算中心 → 算分散 → 定距离 → 定注视点 → 定机位 → 看向中心
        // 【注意】必须是 LateUpdate（等所有角色移动完成后再算）
        private void LateUpdate()
        {
            // 【空守卫】退出 Play / 场景拆解时序中 GameManager.Instance 可能已被清空
            //   （直接从 BattleTest 进 Play、或 OnDestroy 顺序不确定时），
            //   此处静默跳过本帧跟随，避免空引用刷屏。
            GameManager gm = GameManager.Instance;
            if (gm == null) return;

            // 【Q25 2026-12-05】演出模式：开局逐个玩家聚焦期间，本组件**完全让出**机位，
            //   否则 LateUpdate 每帧都会把镜头拽回战斗中心，运镜根本看不出来。
            //   由 CountdownCameraDirector 在播放前设为 true、结束后设回 false。
            if (CinematicMode) return;

            List<FighterController> activePlayers = gm.ActivePlayers;
            if (activePlayers == null || activePlayers.Count == 0) return;

            if (targetCamera == null) return;

            // 1. 所有存活玩家的中心位置
            Vector3 center = CalculateCenter(activePlayers);

            // 2. 【W03 第二版】由"角色是否要出画"决定目标距离（不再看两人间距）
            float targetDistance = ComputeTargetDistance(activePlayers, center);

            // 4. 平滑推拉
            currentDistance = Mathf.SmoothDamp(currentDistance, targetDistance, ref zoomVelocity, zoomSmoothTime);

            // 5. 注视点 = 角色中心 + 略抬高；夹在边界内（边界语义仍是"世界平面上的活动范围"）
            Vector3 targetFocus = new Vector3(center.x, center.y + focusHeight, center.z);
            targetFocus.x = Mathf.Clamp(targetFocus.x, cameraBoundsMin.x, cameraBoundsMax.x);
            targetFocus.y = Mathf.Clamp(targetFocus.y, cameraBoundsMin.y, cameraBoundsMax.y);

            // 6. 平滑注视点（首帧直接吸附，避免从场景里的旧机位飞过来）
            if (!viewInitialized)
            {
                currentLookAt = targetFocus;
                viewInitialized = true;
            }
            else
            {
                currentLookAt = Vector3.SmoothDamp(currentLookAt, targetFocus, ref lookAtVelocity, moveSmoothTime);
            }

            // 7. 由俯角推出机位：注视点沿 -forward 退到 currentDistance
            //   【为什么不再用 center + cameraOffset】透视下画幅大小取决于"距离"，
            //   而机位方向必须由俯角决定；把两者绑在一起才是大乱斗的运镜方式。
            Quaternion viewRot = Quaternion.Euler(cameraPitch, 0f, 0f);
            Vector3 back = viewRot * Vector3.back;                 // 相机的 -forward 方向
            Vector3 desiredPosition = currentLookAt + back * currentDistance;

            // 8. 平滑移动 + 叠加震动偏移
            Vector3 finalPosition = Vector3.SmoothDamp(transform.position, desiredPosition, ref moveVelocity, moveSmoothTime);
            transform.position = finalPosition + CalculateShakeOffset();

            // 9. 朝向注视点（角度由 cameraPitch 决定，因此 LookAt 结果与 viewRot 一致）
            transform.LookAt(currentLookAt);
        }

        #endregion

        #region 4. 公开 API

        // 【Q25 2026-12-05】开局演出模式：true 时本组件不再写相机 transform，
        //   把控制权让给 CountdownCameraDirector。
        public bool CinematicMode { get; set; }

        // ============================================================
        // 【W03 2026-12-06】对外暴露机位状态（供 BlastZone 摆"视野外一圈"用）
        // ------------------------------------------------------------
        // 【为什么必须暴露】BlastZone 需要知道"当前视野有多宽"，而可视角只取决于
        //   相机到注视点的距离 currentDistance —— 这个值只有本组件权威掌握
        //   （相机 transform 被注视点夹边界后，用 position 反推会算错）。
        //   所以这里转成只读属性，避免 BlastZone 自己再猜一遍形成第二个真相源。
        // ============================================================
        public float CurrentDistance => currentDistance;
        public Vector3 CurrentLookAt => currentLookAt;

        /// <summary>
        /// 【Q25】立即把相机拉回"常态战斗机位"（不作平滑过渡）。
        /// 用于演出结束的那一帧：避免从特写慢慢飘回全景的尴尬。
        /// </summary>
        public void RefreshInstant()
        {
            CinematicMode = false;

            var gm = GameManager.Instance;
            var players = gm != null ? gm.ActivePlayers : null;
            if (players == null || players.Count == 0) return;

            Vector3 center = CalculateCenter(players);
            float targetDistance = ComputeTargetDistance(players, center);

            currentDistance = targetDistance;
            zoomVelocity = 0f;

            Vector3 focus = new Vector3(center.x, center.y + focusHeight, center.z);
            focus.x = Mathf.Clamp(focus.x, cameraBoundsMin.x, cameraBoundsMax.x);
            focus.y = Mathf.Clamp(focus.y, cameraBoundsMin.y, cameraBoundsMax.y);

            currentLookAt = focus;
            lookAtVelocity = Vector3.zero;
            moveVelocity = Vector3.zero;
            viewInitialized = true;

            Quaternion viewRot = Quaternion.Euler(cameraPitch, 0f, 0f);
            transform.position = focus + viewRot * Vector3.back * currentDistance;
            transform.LookAt(focus);
        }

        // 【做什么】触发震屏（命中/重击时调用）
        // 【参数】intensity = 强度；duration = 时长
        // 【注意】多次调用取最大值而不是叠加，避免连续命中震到失控
        public void Shake(float intensity, float duration)
        {
            shakeIntensity = Mathf.Max(shakeIntensity, intensity);
            shakeDuration = Mathf.Max(shakeDuration, duration);
            shakeElapsed = 0f;
        }

        // 【做什么】全屏闪白（盾反 / 受身反馈）
        // 【注意】先 StopAllCoroutines 防连触发叠加
        public void FlashWhite(float duration)
        {
            if (whiteFlashImage == null) return;

            StopAllCoroutines();
            StartCoroutine(FlashRoutine(duration));
        }

        #endregion

        #region 5. 私有逻辑

        // 【做什么】计算所有存活玩家的平均位置（摄像机跟踪中心）
        // 【注意】死亡角色不参与计算，否则死亡后镜头会被拖住
        // 【Q32 2026-12-05 修复】必须先剔除"已销毁但还挂在 ActivePlayers 里的僵尸引用"。
        //   【实测证据】Editor.log 里 1535 条 MissingReferenceException 全部指向本方法第 269 行
        //     `p.transform.position`：斗士 GameObject 被重建销毁后，列表里留下的组件是
        //     Unity 的"假 null"—— `p == null` 为真，但直接访问 `p.transform` 会抛异常。
        //     该异常从 LateUpdate 抛出后，同一帧后续的协程推进被打断，
        //     表现为 MatchFlow 卡在倒计时阶段、IsMatchActive 永远为 false（= Q32 对局不结束）。
        private Vector3 CalculateCenter(List<FighterController> players)
        {
            if (players == null || players.Count == 0) return Vector3.zero;

            Vector3 sum = Vector3.zero;
            int aliveCount = 0;

            foreach (var p in players)
            {
                if (p == null) continue;                       // 假 null（已销毁）直接跳过
                if (p.StateMachine.CurrentState == FighterState.Dead) continue;
                sum += p.transform.position;
                aliveCount++;
            }

            if (aliveCount > 0) return sum / aliveCount;

            // 全部阵亡时退回"第一个有效斗士"的位置，避免镜头瞬移到世界原点
            foreach (var p in players)
                if (p != null) return p.transform.position;

            return Vector3.zero;
        }

        // ============================================================
        // 【做什么】算出"把所有存活角色框进安全框所需的最小相机距离"（W03 第二版唯一换算入口）
        // ------------------------------------------------------------
        // 【为什么不再用 spread】spread 只是"两人间距"，它描述不了"角色在画面里的位置"。
        //   贴脸时 spread≈0 但两人可能在屏幕左边（该往右跟，不该推近）；
        //   两人相距 15 格但都在画面中区时也不需要拉远。
        //   大乱斗看的是**角色相对构图中心的位置**，所以这里改用包围盒半尺寸。
        // 【几何】透视相机在距离 d 处：
        //   可见半高 halfH = d·tan(FOV/2)，可见半宽 halfW = halfH·aspect。
        //   要让半尺寸 (hx, hy) 的角色包围盒落在 safeFrameRatio 之内：
        //     d·tan(FOV/2)·ratio ≥ hy     →  d ≥ hy / (tan·ratio)
        //     d·tan(FOV/2)·aspect·ratio ≥ hx → d ≥ hx / (tan·aspect·ratio)
        //   取两者较大值即"能框住"的最小距离。
        // 【提前量】给包围盒加 edgeLookahead，让拉远在贴边之前就开始，避免突变。
        // ============================================================
        private float ComputeRequiredDistance(List<FighterController> players, Vector3 center)
        {
            if (players == null || players.Count == 0) return minDistance;

            float halfX = 0f, halfY = 0f;
            int alive = 0;

            foreach (var p in players)
            {
                if (p == null) continue;
                if (p.StateMachine != null && p.StateMachine.CurrentState == FighterState.Dead) continue;

                alive++;
                Vector3 pos = p.transform.position;
                // 角色自身高度的一半（用包围盒；取不到时给保守值 1.2）
                float h = 1.2f;
                var r = p.GetComponentInChildren<Renderer>();
                if (r != null) h = Mathf.Max(0.5f, r.bounds.extents.y);

                halfX = Mathf.Max(halfX, Mathf.Abs(pos.x - center.x) + 0.6f);
                halfY = Mathf.Max(halfY, Mathf.Abs(pos.y - center.y) + h);
            }

            if (alive == 0) return minDistance;

            // 提前量：角色接近边界就提前开始拉远
            halfX += Mathf.Max(0f, edgeLookahead);
            halfY += Mathf.Max(0f, edgeLookahead);

            float tan = Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad);
            float ratio = Mathf.Clamp(safeFrameRatio, 0.3f, 1f);
            float aspect = targetCamera != null ? Mathf.Max(1f, targetCamera.aspect) : (16f / 9f);

            float needForY = halfY / Mathf.Max(0.01f, tan * ratio);
            float needForX = halfX / Mathf.Max(0.01f, tan * aspect * ratio);

            return Mathf.Max(needForY, needForX);
        }

        // 【做什么】把"需求距离"夹进 [min, max] 得到目标距离
        private float ComputeTargetDistance(List<FighterController> players, Vector3 center)
        {
            float need = ComputeRequiredDistance(players, center);
            return Mathf.Clamp(need, minDistance, maxDistance);
        }

        // 【做什么】计算存活玩家之间的最大距离（决定缩放）
        // 【注意】O(n²) 遍历所有玩家对；当前最多 4 人，性能无压力
        private float CalculateSpread(List<FighterController> players)
        {
            if (players == null || players.Count <= 1) return 0f;

            float maxDist = 0f;
            for (int i = 0; i < players.Count; i++)
            {
                var a = players[i];
                if (a == null) continue;                       // 同 CalculateCenter：跳过僵尸引用
                for (int j = i + 1; j < players.Count; j++)
                {
                    var b = players[j];
                    if (b == null) continue;
                    if (a.StateMachine.CurrentState == FighterState.Dead
                        || b.StateMachine.CurrentState == FighterState.Dead)
                        continue;

                    float dist = Vector3.Distance(a.transform.position, b.transform.position);
                    if (dist > maxDist) maxDist = dist;
                }
            }
            return maxDist;
        }

        // 【做什么】计算当前帧震动偏移
        // 【注意】必须用 unscaledDeltaTime —— Hitstop 把 timeScale 冻结时，震动仍要能播完
        private Vector3 CalculateShakeOffset()
        {
            if (shakeDuration <= 0f) return Vector3.zero;

            shakeElapsed += Time.unscaledDeltaTime;
            float t = shakeElapsed / shakeDuration;        // 0→1 进度
            float strength = shakeIntensity * (1f - t);    // 线性衰减

            // 每帧重新随机，产生不规则震动感
            Vector3 offset = new Vector3(
                (Random.value * 2f - 1f) * strength,
                (Random.value * 2f - 1f) * strength,
                0f);

            if (t >= 1f)
            {
                shakeDuration = 0f;
                shakeIntensity = 0f;
            }
            return offset;
        }

        // 【做什么】闪白协程：亮起 30% 时间 → 保持峰值 → 衰减归零
        // 【注意】全程用 unscaledDeltaTime，保证 Hitstop 期间也能闪完
        private System.Collections.IEnumerator FlashRoutine(float duration)
        {
            var c = whiteFlashImage.color;
            float t = 0f;
            float rise = duration * 0.3f;

            // 上升段
            while (t < rise)
            {
                t += Time.unscaledDeltaTime;
                c.a = Mathf.Clamp01(t / rise);
                whiteFlashImage.color = c;
                yield return null;
            }

            // 衰减段
            c.a = 1f;
            whiteFlashImage.color = c;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                c.a = Mathf.Clamp01(1f - (t - rise) / (duration - rise));
                whiteFlashImage.color = c;
                yield return null;
            }

            c.a = 0f;
            whiteFlashImage.color = c;
        }

        #endregion

        #region 6. 调试可视化

        // 【做什么】在 Scene 视图画出摄像机移动边界
        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.cyan;
            Vector3 center = (cameraBoundsMin + cameraBoundsMax) / 2f;
            Vector3 size = cameraBoundsMax - cameraBoundsMin;
            Gizmos.DrawWireCube(center, size);
        }

        #endregion
    }
}
