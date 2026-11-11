using SuperSmashLike.Core;
using UnityEngine;

// ============================================================
// HitboxEventRelay — 动画事件转发器
// 职责：
//   1. 接收挂在 Visual（Animator 所在物体）上的 Animation Event
//   2. 转发给真正跟随武器挥动的 Hitbox（判定框不在 Visual 上）
// 架构位置：Combat 层，挂在 Visual 子物体上
// 依赖：Hitbox（target）
//
// 【为什么需要它】Animation Event 只能调用 Animator 所在物体上组件的方法，
//   但判定框必须挂在武器附近才能跟随挥动 → 中间加一层转发。
// ============================================================
namespace SuperSmashLike.Combat
{
    public class HitboxEventRelay : MonoBehaviour
    {
        #region 1. Inspector 配置

        [Tooltip("拖入判定框物体上的 Hitbox")]
        public Hitbox target;

        #endregion

        #region 2. 运行时状态

        // hitboxSize 未配置的告警只打一次，避免每次攻击刷屏
        private bool _sizeWarned;

        #endregion

        #region 3. 动画事件入口（由 Animation Event 调用）

        // 【做什么】按当前攻击数据把判定框摆到正确位置和大小，然后激活
        // 【副作用】会修改 target 的 localPosition 和 BoxCollider2D.size
        // 【注意】必须先摆位再 Activate —— Activate 会打开 collider，
        //         位置不对会导致判定框出现在错误的地方
        //
        // 【M14·特效即判定】本方法同时承担"出手播特效"：
        //   原来特效只在 Hitbox 命中回调里播 → 打空气什么都没有，与"挥出去了"不符。
        //   现在改成：动画事件一到（判定帧）就先播特效，再拿特效的真实世界尺寸当判定框，
        //   做到「看到多大 = 打得到多远」。
        public void Activate()
        {
            if (target == null) return;
            if (target.attackData == null || target.owner == null) return;

            AttackData data = target.attackData;

            // 【抓取与投技不开近战判定框】
            //   【为什么】CharacterAnimSetWizard 给所有槽位统一打了 Activate/Deactivate 三件套，
            //   于是 Grab / Attack_Throw* 也带上了 Activate 事件。但这些招的伤害由
            //   TryGrab（OverlapBox 找 Hurtbox）与 PerformThrow（直接结算）负责，
            //   走的是独立流程，根本不需要这个近战 Hitbox。
            //   不拦的话就是「一按抓取，AttackHitbox 打开，对面被这个空白框击飞/无反应但框一直亮」。
            //   【判据】用 owner 的当前状态 + 招式是否在 grab/throw 家族上判定，比看 clip 名字可靠。
            if (target.owner.IsGrabOrThrowAttack(data))
            {
                target.Deactivate();
                return;
            }

            // 【远程普通技】射手/法师的普通攻击不打开近战框，改成发射一发弹。
            // 判定时机与近战完全一致（都由动画事件 Activate 决定），所以帧数表不用改。
            if (data.rangedAttack && data.projectilePrefab != null)
            {
                // 【必须补这一行】连段推进（FighterController.Update 的 isJabChain 分支）
                //   靠 hitboxActivatedThisAttack 判断"这一下真的出手了"。
                //   近战走 Hitbox.Activate() 会自动置位，远程在这里提前 return 就漏了，
                //   结果射手/法师的 1-2-3 连段永远停在第一下。
                target.owner.hitboxActivatedThisAttack = true;
                target.owner.SpawnNormalProjectile(data);
                return;
            }

            // 1. 出手特效：先播特效，拿到它实际占据的世界尺寸
            //    【注意】同一招可能挂多个 relay（手 / 武器），只让第一个播，后面的复用尺寸
            Vector2 size = data.hitboxSize;
            Vector2 fxSize = target.owner.HasAttackFx
                ? target.owner.AttackFxWorldSize
                : target.owner.PlayAttackFx(data, data.hitboxOffset);

            if (fxSize.x > 0.01f && fxSize.y > 0.01f)
            {
                size = fxSize;          // 特效即判定：判定框 = 特效范围
            }
            else if (!_sizeWarned && size == Vector2.zero)
            {
                _sizeWarned = true;
                // 配置类错误：保留无条件告警（不走通道开关），否则攻击静默失效很难查
                Debug.LogWarning($"[HitboxEventRelay] {name} 既没配 pixelFxId、hitboxSize 又是 0，攻击将无判定！", this);
            }

            // 2. 方向：x 按角色朝向翻转
            float dir = target.owner.isFacingRight ? 1f : -1f;

            // 3. 移动判定框到攻击位置（相对角色根）
            target.transform.localPosition = new Vector3(
                data.hitboxOffset.x * dir,
                data.hitboxOffset.y, 0);

            // 4. 设置判定框大小
            if (target.GetComponent<Collider2D>() is BoxCollider2D box)
                box.size = size;

            // 5. 最后激活
            target.Activate();
        }

        // 【做什么】关闭判定框（动画事件调用）
        public void Deactivate()
        {
            if (target != null) target.Deactivate();
        }

        // 【做什么】攻击动画播完（动画事件调用）→ 解除 isAttacking
        public void AttackFinished()
        {
            if (target != null) target.AttackFinished();
        }

        #endregion
    }
}
