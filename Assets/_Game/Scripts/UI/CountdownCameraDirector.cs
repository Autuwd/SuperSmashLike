using System.Collections;
using System.Collections.Generic;
using SuperSmashLike.Core;
using SuperSmashLike.Managers;
using UnityEngine;

// ============================================================
// CountdownCameraDirector — 开局 3-2-1 的逐个玩家聚焦运镜（Q25，2026-12-05）
// ------------------------------------------------------------
// 【要解决什么（清单 Q25）】
//   · 开局倒计时希望**从 P1 起逐个玩家聚焦**，Fight 时回战斗镜头；
//   · 当前聚焦**过远**，2 人对战应更近、角色更大；≥3 人才用较远距离。
//
// 【为什么单独一个组件，而不是写进 CameraManager】
//   CameraManager 负责"跟随战斗中心 + 变焦"，是整局的常态相机；
//   开局运镜是一次性的演出（几秒后必须交还控制权）。
//   混在一起会让 CameraManager 的跟随逻辑被"演出模式"污染，
//   也更容易出现"演出结束后相机不回来"这类历史问题。
//   这里做成独立组件：播完自己销毁，CameraManager 全程不知道有它存在。
//
// 【和 CameraManager 的关系】
//   运镜期间直接写 Camera 的 transform（正交/透视都适用），
//   结束后调用 CameraManager.RefreshInstant() 把常态机位硬拉回来，
//   避免"演出结束相机慢慢飘回"的尴尬。
//
// 【人数自适应（主人明确要求）】
//   2 人：更近（distance 15 → 角色明显更大）
//   3-4 人：稍远（distance 21），保证同屏能看到所有人
//   具体数值以"卡片显形"为准，可在 Inspector 调。
// ============================================================
namespace SuperSmashLike.UI
{
    public class CountdownCameraDirector : MonoBehaviour
    {
        [Header("时长")]
        [Tooltip("每个玩家的聚焦时长（秒）")]
        public float perPlayerTime = 0.55f;
        [Tooltip("聚焦之间的过渡时长（秒）")]
        public float blendTime = 0.22f;

        [Header("机位")]
        [Tooltip("2 人时的镜头距离（更近 → 角色更大）")]
        public float distance2P = 15f;
        [Tooltip("3-4 人时的镜头距离")]
        public float distanceMany = 21f;
        [Tooltip("镜头相对角色的高度偏移")]
        public float heightOffset = 1.6f;
        [Tooltip("聚焦时镜头看向角色的肩部（y 偏移）")]
        public float lookAtHeight = 1.0f;

        private Camera _cam;
        private bool _finished;

        // 【安全网 2026-12-05】演出最长时间：逐人聚焦（perPlayer+blend）× 人数 + 余量。
        // 【为什么必须有】本协程一旦被异常/StopCoroutine 打断，就**永远不会执行收尾那一段**，
        //   于是 CameraManager.CinematicMode 一直停在 true —— 相机再也不跟人、MatchFlow 也
        //   等不到 `yield return camCo` 返回。实测曾留下一个 active=True 的孤儿
        //   [CountdownCameraDirector]，把整局比赛冻在倒计时阶段。
        //   这里改成"无论协程怎么结束都保证收尾"，并把 CinematicMode 的复位做成幂等。
        private float SafetyTimeout(IList<FighterController> players)
        {
            int n = players != null ? Mathf.Max(1, players.Count) : 1;
            return 1.5f + n * (Mathf.Max(0f, perPlayerTime) + Mathf.Max(0f, blendTime)) + 2f;
        }

        /// <summary>
        /// 【入口】开始逐个玩家聚焦运镜。
        /// 【返回】协程：全部播完后会自动收尾（回战斗镜头），调用方 yield 它即可。
        /// </summary>
        public static CountdownCameraDirector Begin(Camera cam)
        {
            if (cam == null) return null;

            var go = new GameObject("[CountdownCameraDirector]");
            var d = go.AddComponent<CountdownCameraDirector>();
            d._cam = cam;
            return d;
        }

        /// <summary>
        /// 【兜底】强制收尾：把相机交还 CameraManager 并销毁自己。
        /// 由 MatchFlow 在等待超时、或场景被中断时调用；重复调用安全。
        /// </summary>
        public void Abort()
        {
            FinishUp();
        }

        private void FinishUp()
        {
            if (_finished) return;
            _finished = true;

            // 【关键】先复位 CinematicMode —— 即使 CameraManager 已不在，也不会留下"永久让位"状态
            var cm = Object.FindObjectOfType<CameraManager>();
            if (cm != null)
            {
                cm.CinematicMode = false;
                cm.RefreshInstant();
            }

            if (this != null && gameObject != null) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            // 协程被外部停止 / 对象被销毁时也保证相机不会停在演出模式
            if (!_finished)
            {
                var cm = Object.FindObjectOfType<CameraManager>();
                if (cm != null) cm.CinematicMode = false;
            }
        }

        /// <summary>播放一轮"逐个玩家聚焦"，结束时把相机交还常态机位。</summary>
        public IEnumerator Play(IList<FighterController> players)
        {
            try
            {
                float deadline = Time.unscaledTime + SafetyTimeout(players);

                if (_cam != null && players != null && players.Count > 0)
                {
                    // 按"人类序号"排序：P1 起逐个（清单明确要求从 P1 开始）
                    var ordered = new List<FighterController>();
                    for (int i = 0; i < players.Count; i++)
                        if (players[i] != null) ordered.Add(players[i]);
                    ordered.Sort((a, b) => a.playerID.CompareTo(b.playerID));

                    float dist = ordered.Count <= 2 ? distance2P : distanceMany;
                    Vector3 baseDir = new Vector3(0f, 0.42f, -1f).normalized;   // 略俯视的后方机位

                    for (int i = 0; i < ordered.Count; i++)
                    {
                        var f = ordered[i];
                        if (f == null || _cam == null) continue;

                        Vector3 target = f.transform.position;
                        Vector3 camPos = target + baseDir * dist + Vector3.up * heightOffset;
                        Quaternion camRot = Quaternion.LookRotation(
                            (target + Vector3.up * lookAtHeight) - camPos);

                        yield return BlendTo(camPos, camRot, i == 0 ? 0f : blendTime);
                        if (Time.unscaledTime > deadline) break;   // 超时不再拖，直接收尾
                        yield return new WaitForSeconds(perPlayerTime);
                    }
                }
            }
            finally
            {
                // 【必须放 finally】协程里任何异常跳出去（例如斗士被销毁抛
                //   MissingReferenceException）都要把相机控制权交还，否则整局报废。
                FinishUp();
            }
        }

        private IEnumerator BlendTo(Vector3 pos, Quaternion rot, float dur)
        {
            if (_cam == null) yield break;

            if (dur <= 0.001f)
            {
                _cam.transform.position = pos;
                _cam.transform.rotation = rot;
                yield break;
            }

            Vector3 fromPos = _cam.transform.position;
            Quaternion fromRot = _cam.transform.rotation;
            float t = 0f;
            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur));
                _cam.transform.position = Vector3.Lerp(fromPos, pos, k);
                _cam.transform.rotation = Quaternion.Slerp(fromRot, rot, k);
                yield return null;
            }
            _cam.transform.position = pos;
            _cam.transform.rotation = rot;
        }
    }
}
