using SuperSmashLike.Core;
using SuperSmashLike.Managers;
using UnityEngine;

// ============================================================
// Hitbox — 攻击判定框
// 职责：
//   1. 挂在角色手脚/武器上的碰撞体，检测是否命中对手
//   2. 由 Animation Event 控制激活/停用时机（匹配攻击动画的判定帧）
//   3. 命中后调用 FighterController.ApplyDamage 处理伤害和击飞
//   4. 实现 Hitstop（打击暂停）—— 命中时短暂冻结时间，增强打击感
// 架构位置：Combat 层
// 依赖：HitboxEventRelay（动画事件转发）、CameraManager（震屏）、GameManager（读 hitstopScale）
// 使用方式：
//   在角色子物体上加 BoxCollider2D + Hitbox 脚本
//   在攻击动画中用 Animation Event 调用 Activate() / Deactivate() / AttackFinished()
//
// 【注意】Activate() 里必须做 collider off→on 强制翻转 ——
//   Unity 的 OnTriggerEnter2D 是"边沿触发"，不翻转则同一判定框重复攻击不触发。
// ============================================================
namespace SuperSmashLike.Combat
{
    public class Hitbox : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Header("Settings")]
        public AttackData attackData;                      // 这个攻击框对应的攻击数据
        [HideInInspector] public FighterController owner;  // 所属角色（由 FighterController 在 Awake 中赋值）

        [Header("Debug")]
        public bool showGizmos = true;
        public Color activeColor = Color.red;       // 激活时红色
        public Color inactiveColor = Color.green;   // 未激活时绿色

        #endregion

        #region 2. 运行时状态

        public bool IsActive { get; private set; }      // 判定框当前是否打开
        public System.Action<FighterController> OnHit;  // 命中回调（预留：音效/连击计数等）

        private Collider2D hitCollider;

        // ===== M8-D2 音效参数 =====
        private const float HitSfxVolume = 0.8f;      // 命中音量
        private const float SwingSfxVolume = 0.35f;   // 挥击音量

        #endregion

        #region 3. Unity 生命周期

        private void Awake()
        {
            hitCollider = GetComponent<Collider2D>();
            if (hitCollider != null)
                hitCollider.enabled = false;  // 默认禁用，由动画事件激活
        }

        #endregion

        #region 4. 动画事件入口（由 HitboxEventRelay 转发）

        // 【做什么】开启判定框
        // 【副作用】置 owner.hitboxActivatedThisAttack = true（连段守卫依赖此标记）
        // 【注意】collider 先 disable 再 enable 是必须的 —— 强制产生一次 on→off→on 边沿，
        //   否则同一次攻击的第二下不会触发 OnTriggerEnter2D
        public void Activate()
        {
            IsActive = true;
            if (owner != null) owner.hitboxActivatedThisAttack = true;

            if (hitCollider != null)
            {
                hitCollider.enabled = false;
                hitCollider.enabled = true;
            }

            // 【M8-D2】挥击音：Activate 每次攻击只被动画事件调用一次（放 Update 里会逐帧连响）；
            //   pitch 随机 0.95~1.05，避免连续攻击音高完全一致
            AudioManager.Sfx(SfxId.Swing, SwingSfxVolume, Random.Range(0.95f, 1.05f));
        }

        // 【做什么】关闭判定框
        public void Deactivate()
        {
            IsActive = false;
            if (hitCollider != null)
                hitCollider.enabled = false;
        }

        // 【做什么】攻击动画播完 → 解除攻击态，恢复操作能力
        // 【注意】条件放宽到"只要还在攻击中"就解除，因为动画可能被落地逻辑提前切走状态；
        //   只有状态机还停在 Attack 时才切回 Idle，避免重复切换
        // 【M15·安全网】这里顺手强制关框。
        //   必杀技 clip 只有 AttackFinished、没有 Deactivate 事件（普通技才有三件套），
        //   而 FighterController.ActivateMeleeHitboxes 又直接开了框不关 →
        //   不在这里兜底就是「放一次近战必杀，判定框永久亮着、一直吃伤害」。
        //   普通技正常路径会先走 Deactivate 事件，这里重复调用是幂等的（只是再置 false）。
        public void AttackFinished()
        {
            // 无论 owner 状态如何，先保证框是关的
            Deactivate();

            if (owner == null || !owner.isAttacking) return;

            owner.comboStep = 0;
            owner.isAttacking = false;
            if (owner.StateMachine.CurrentState == FighterState.Attack)
                owner.StateMachine.TransitionTo(FighterState.Idle);
        }

        #endregion

        #region 5. 命中检测

        // 【做什么】判定框与受击框接触 → 应用伤害 + 打击感三件套
        // 【副作用】改目标伤害/击飞、触发震屏、生成特效、冻结时间（Hitstop）
        private void OnTriggerEnter2D(Collider2D other)
        {
            if (!IsActive) return;

            Hurtbox hurtbox = other.GetComponent<Hurtbox>();
            // 确认碰撞到的是受击框，且不是自己（避免自伤）
            if (hurtbox == null || hurtbox.owner == owner) return;

            // 【M11-D5】团队赛友军伤害：同队互不造成伤害
            // 【为什么放在这里】ApplyDamage 之前拦下 —— 避免盾反/破盾/音效/特效等
            //   一整套副作用被"友军误伤"触发；比在 ApplyDamage 内早退更干净。
            if (IsFriendlyFireBlocked(hurtbox.owner)) return;

            // 【M8-D2】先快照命中确认态，再调 ApplyDamage —— ApplyDamage 会让被击者进受击/击飞态，
            //   无敌/举盾（盾反/破盾走护盾音效分支）等情况不算"真正打中人"，不播分级命中音，
            //   避免与 ShieldHit/Parry/ShieldBreak 叠加
            FighterController hitTarget = hurtbox.owner;
            bool hitConfirmed = !hitTarget.isInvincible
                             && !hitTarget.debugInvincible
                             && hitTarget.StateMachine.CurrentState != FighterState.Dead
                             && !hitTarget.isShielding;

            // 1. 对目标斗士应用伤害（统一伤害流程入口）
            hurtbox.owner.ApplyDamage(attackData, owner);

            // 1.2 【M10-D1】命中闪白：贴图整体短暂换成纯白材质（由被击方恢复原材质）
            if (hitConfirmed) hitTarget.FlashHit();

            float damage = attackData != null ? attackData.damage : 0f;

            // 1.5 【M8-D2 / M10-D1】命中音：优先用 AttackData.hitSound 逐招覆盖；
            //     没配则回落到按伤害分级：>=16 重击 / >=9 中击 / 其余轻击
            if (hitConfirmed && attackData != null)
            {
                if (attackData.hitSound != null)
                {
                    var am = AudioManager.Instance;
                    if (am != null) am.PlaySFX(attackData.hitSound, HitSfxVolume, Random.Range(0.95f, 1.05f));
                }
                else
                    AudioManager.Sfx(SelectHitSfx(damage), HitSfxVolume);
            }

            // 2. 打击感：震屏（伤害越高越强，0.15~0.5）；重击额外闪白一帧
            Camera cam = Camera.main;
            if (cam != null && cam.TryGetComponent<CameraManager>(out var camMgr))
            {
                float intensity = Mathf.Clamp(0.15f + damage * 0.012f, 0.15f, 0.5f);
                camMgr.Shake(intensity, 0.15f);
                if (hitConfirmed && damage >= 16f) camMgr.FlashWhite(0.06f);
            }

            // 3. 【M10-D1】命中特效：走 VfxManager 池化（禁止运行时 Instantiate）；
            //    AttackData.hitEffectPrefab 非空则逐招覆盖，否则按伤害分级选默认特效
            // 【M14 变更】出手特效已经由 HitboxEventRelay 在判定帧播过了（挥出去就有），
            //    这里只补"打中了"的那一下，改用通用打击特效，避免同一张挥砍图播两遍。
            if (hitConfirmed && attackData != null)
            {
                Vector3 hitPos = other.ClosestPoint(transform.position);   // 受击框上离判定框最近的点

                // 【M14·像素特效优先】配了 pixelFxId 就播像素特效；
                //   播不出来（素材缺失）时自动退回原 3D 粒子，保证不会"什么都不发生"。
                bool playedPixel = false;
                var fx = PixelFxSpawner.Instance;
                if (fx != null)
                {
                    // 招式本身配的就是打击特效（impacts_*）→ 沿用它；否则统一用通用重击特效
                    string impactId = (!string.IsNullOrEmpty(attackData.pixelFxId)
                                       && attackData.pixelFxId.StartsWith("impacts_"))
                        ? attackData.pixelFxId
                        : PixelFxLibrary.CritHit;

                    playedPixel = fx.PlayHit(impactId, hitPos, damage) != null;
                }

                if (!playedPixel)
                    VfxManager.Instance.SpawnHit(hitPos, damage, attackData.hitEffectPrefab);
            }

            OnHit?.Invoke(hurtbox.owner);

            // 4. 打击感：Hitstop（格斗游戏的 hit freeze）
            if (attackData != null && GameManager.Instance.gameSettings.hitstopScale > 0f)
                StartCoroutine(HitstopRoutine());
        }

        // 【做什么】M11-D5 团队赛：判断这次命中是否属于友军误伤（应被忽略）
        // 【规则】开启团队模式且关闭友军伤害时，同队（TeamOf 相同）的双方不互相伤害
        // 【注意】TeamOf 由 MatchManager 按 playerID 写入；未初始化时退回"红蓝各半"默认
        // 【注意】必须是实例方法 —— 要读本 Hitbox 的 owner（攻击方）
        private bool IsFriendlyFireBlocked(FighterController target)
        {
            if (target == null || owner == null) return false;

            var gm = GameManager.Instance;
            if (gm == null || gm.gameSettings == null) return false;
            if (!gm.gameSettings.enableTeamMode) return false;
            if (gm.gameSettings.enableFriendlyFire) return false;

            var cm = CompetitionManager.Instance;
            int[] team = (cm != null) ? cm.TeamOf : null;
            if (team == null || team.Length < 2) return false;

            int a = owner.playerID;
            int b = target.playerID;
            if (a < 0 || b < 0 || a >= team.Length || b >= team.Length) return false;

            return team[a] == team[b];
        }

        // 【做什么】冻结时间一小段再恢复
        // 【注意】必须用 WaitForSecondsRealtime —— Time.timeScale = 0 时普通 WaitForSeconds 不会计时
        private System.Collections.IEnumerator HitstopRoutine()
        {
            float duration = attackData.hitstopDuration * GameManager.Instance.gameSettings.hitstopScale;
            if (duration <= 0f) yield break;

            float restoreTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            yield return new WaitForSecondsRealtime(duration);

            if (GameManager.Instance == null)
            {
                Time.timeScale = restoreTimeScale;
                yield break;
            }

            // 统一走 ApplyTimeScale：尊重 Paused / 外部冻结（训练菜单），不再直写 BaseTimeScale
            GameManager.Instance.ApplyTimeScale();
        }

        // 【做什么】按伤害值选分级命中音（【M8-D2】）：>=16 重击 / >=9 中击 / 其余轻击
        private static SfxId SelectHitSfx(float damage)
        {
            if (damage >= 16f) return SfxId.HitHeavy;
            if (damage >= 9f) return SfxId.HitMedium;
            return SfxId.HitLight;
        }

        #endregion

        #region 6. 调试可视化

        // 【做什么】在 Scene 视图画出判定框范围（红=激活 / 绿=未激活）
        // ============================================================
        // 【2026-12-06 修 MissingReferenceException 刷屏】
        // 【现象】Console 被 "The object of type 'BoxCollider2D' has been destroyed
        //   but you are still trying to access it" 刷满（一次几百条），调用栈指向本方法 269 行。
        // 【根因】`hitCollider` 在 Awake 里缓存了 GetComponent 的结果。
        //   编辑模式下对象被销毁/替换（场景重载、Prefab 实例重建、程序集重载后场景对象重建）时，
        //   **C# 引用不会变 null，但底层原生对象已经没了** —— 也就是"假 null"。
        //   而 OnDrawGizmos 由编辑器 GUI 每帧调用，根本不走 Awake，
        //   于是它拿着一根死引用去读 box.offset / box.size → 每帧抛一次。
        //   【为什么之前没暴露】运行时 Play 里对象生命周期正常；只有"编辑态 + 对象被销毁"才触发，
        //   而 OnDrawGizmos 恰好在编辑态持续执行。
        // 【修法】
        //   ① 不缓存：Gizmos 里现取 GetComponent（编辑器每帧一次，开销可忽略）；
        //   ② 用 Unity 的假-null 判别 `== null` 兜住已销毁的情况；
        //   ③ 再加 try/catch 兜底 —— OnDrawGizmos 抛异常会污染 Console，
        //      而它只是**调试可视化**，任何情况下都不该阻断编辑器。
        // ============================================================
        private void OnDrawGizmos()
        {
            if (!showGizmos) return;

            try
            {
                // 现取而不是用缓存：缓存可能在对象被销毁后变成"假 null"
                var col = GetComponent<Collider2D>();
                if (col == null) return;   // Unity 的 == 会正确识别"已销毁"

                Gizmos.color = IsActive ? activeColor : inactiveColor;

                if (col is BoxCollider2D box)
                {
                    if (box == null) return;
                    Gizmos.DrawWireCube(transform.position + (Vector3)box.offset, box.size);
                }
                else if (col is CircleCollider2D circle)
                {
                    if (circle == null) return;
                    Gizmos.DrawWireSphere(transform.position + (Vector3)circle.offset, circle.radius);
                }
            }
            catch (MissingReferenceException)
            {
                // 对象在绘制中途被销毁：本次跳过即可，不刷 Console
            }
        }

        #endregion
    }
}
