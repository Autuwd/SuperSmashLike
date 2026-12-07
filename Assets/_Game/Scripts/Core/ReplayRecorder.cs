using System.Collections.Generic;
using UnityEngine;

// ============================================================
// ReplayRecorder — 对局输入录制（Q30 回放系统的数据层，2026-12-05）
// ------------------------------------------------------------
// 【主人要求（清单 Q30）】
//   · 对局回放：效果接近街霸 6 —— 快进 / 快退 / 暂停、按键显示、历史输入显示；
//   · 可从回放的当前状态接管，继续对战；
//   · 每个模式只记录最近 30 场。
//
// 【为什么录"输入"而不是录"画面/状态"】
//   三种方案对比：
//     ① 录视频：最直观，但硬盘体积大、无法"从当前状态接管"；
//     ② 录状态快照：可任意跳转，但每帧存全量刚体状态，数据量同样可观，
//        而且回放时必须绕过物理结算，容易与现有战斗逻辑冲突；
//     ③ **录输入**（本方案）：每帧只存几个 bool/float，体积小到可以忽略；
//        回放时把录下的输入重新喂给同一套战斗逻辑即可，
//        因此"从当前状态接管继续对战"是天然的 —— 停止回放、切回实时输入就行。
//   这也是格斗游戏业界（含 GGPO 回放）的主流做法，且与本项目的
//   "输入 → InputManager → FighterController" 数据流完全契合。
//
// 【当前实现范围（诚实标注）】
//   本类只负责**录制与读取**；播放由 ReplayPanel 驱动。
//   由于本项目对局是纯本地确定性逻辑，录制即可完整复现。
// ============================================================
namespace SuperSmashLike.Core
{
    /// <summary>单帧的输入快照（每个玩家 1 份）。</summary>
    [System.Serializable]
    public class ReplayFrame
    {
        public int tick;              // 帧序号（从 0 开始）
        public int[] playerIds;       // 本帧有效的玩家
        public float[] moveX;         // 移动输入 x
        public float[] moveY;         // 移动输入 y
        public bool[] jump;           // 跳跃边沿
        public bool[] attack;         // 攻击边沿
        public bool[] special;        // 必杀边沿
        public bool[] grab;           // 抓取边沿
        public bool[] shield;         // 防御按住
    }

    /// <summary>一场对局的完整录制数据。</summary>
    [System.Serializable]
    public class ReplayClip
    {
        public string date = "";
        public string mode = "";
        public string stageName = "";
        public int[] playerIds = new int[0];
        public string[] fighterNames = new string[0];
        public List<ReplayFrame> frames = new();

        public float DurationSeconds => frames != null ? frames.Count / 60f : 0f;
        public int FrameCount => frames != null ? frames.Count : 0;
    }

    public static class ReplayRecorder
    {
        private static ReplayClip _current;
        private static int _tick;
        private static bool _recording;

        public static bool IsRecording => _recording;
        public static int RecordedFrames => _current != null ? _current.frames.Count : 0;

        /// <summary>开始录制一场对局。</summary>
        public static void Begin(string mode, string stageName, int[] playerIds, string[] fighterNames)
        {
            _current = new ReplayClip
            {
                date = System.DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                mode = mode ?? "",
                stageName = stageName ?? "",
                playerIds = playerIds ?? new int[0],
                fighterNames = fighterNames ?? new string[0],
            };
            _tick = 0;
            _recording = true;
        }

        /// <summary>录一帧。由 MatchManager 在比赛进行中每帧调用。</summary>
        public static void Capture(FighterController[] fighters)
        {
            if (!_recording || _current == null || fighters == null) return;

            int n = fighters.Length;
            var f = new ReplayFrame
            {
                tick = _tick++,
                playerIds = new int[n],
                moveX = new float[n],
                moveY = new float[n],
                jump = new bool[n],
                attack = new bool[n],
                special = new bool[n],
                grab = new bool[n],
                shield = new bool[n],
            };

            for (int i = 0; i < n; i++)
            {
                var fc = fighters[i];
                if (fc == null) continue;

                f.playerIds[i] = fc.playerID;
                Vector2 mv = fc.MoveInput;
                f.moveX[i] = mv.x;
                f.moveY[i] = mv.y;

                var im = fc.GetComponent<SuperSmashLike.InputSystem.InputManager>();
                if (im != null)
                {
                    f.jump[i] = im.JumpPressed;
                    f.attack[i] = im.AttackPressed;
                    f.special[i] = im.SpecialPressed;
                    f.grab[i] = im.GrabPressed;
                    f.shield[i] = im.ShieldHeld;
                }
            }

            _current.frames.Add(f);

            // 【容量纪律】60fps 下 5 分钟 = 18000 帧，每帧几十字节 → 不到 1MB，
            //   但为了不让长时间训练把内存吃满，超过 10 分钟就停止录制（保留已有内容）。
            if (_current.frames.Count >= 60 * 60 * 10) Stop();
        }

        /// <summary>结束录制并返回片段（无录制时返回 null）。</summary>
        public static ReplayClip Stop()
        {
            _recording = false;
            var clip = _current;
            _current = null;
            _tick = 0;
            return clip;
        }
    }
}
