using System.Collections.Generic;
using System.IO;
using UnityEngine;

// ============================================================
// ReplayStore — 对局回放的本地存储（Q30，2026-12-05）
// ------------------------------------------------------------
// 【存什么】只存"输入录制"（ReplayClip），不存画面/状态。
//   一场 3 分钟的对局约 10800 帧 × 几十字节 ≈ 几百 KB；
//   按"每模式最近 30 场"限流后总量可控。
//
// 【为什么用 JSON 而不是二进制】
//   与工程既有的 MatchHistoryStore / SettingsStore 保持一致（都用 JsonUtility），
//   排查问题时可以直接打开文件看内容；体积差异在这个量级下不重要。
//
// 【文件位置】Application.persistentDataPath/replays.json
// ------------------------------------------------------------
namespace SuperSmashLike.Core
{
    [System.Serializable]
    public class ReplayFile
    {
        public int version = 1;
        public List<ReplayClip> clips = new();
    }

    public static class ReplayStore
    {
        /// <summary>每个模式保留的最近场次（与记录页的 30 场口径一致）。</summary>
        public const int PerModeLimit = 30;

        private static ReplayFile _data = new ReplayFile();
        private static bool _loaded;

        public static string FilePath =>
            Path.Combine(Application.persistentDataPath, "replays.json");

        public static IReadOnlyList<ReplayClip> Clips => _data.clips;

        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;

            try
            {
                if (!File.Exists(FilePath)) return;
                string json = File.ReadAllText(FilePath);
                if (string.IsNullOrEmpty(json)) return;
                var parsed = JsonUtility.FromJson<ReplayFile>(json);
                if (parsed != null && parsed.clips != null) _data = parsed;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[ReplayStore] 读取失败，使用空数据：{e.Message}");
                _data = new ReplayFile();
            }
        }

        public static void Save()
        {
            try
            {
                string json = JsonUtility.ToJson(_data);
                File.WriteAllText(FilePath, json);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[ReplayStore] 保存失败：{e.Message}");
            }
        }

        public static void Add(ReplayClip clip)
        {
            if (clip == null || clip.FrameCount == 0) return;
            Load();

            _data.clips.Insert(0, clip);
            TrimPerMode();
            Save();
        }

        private static void TrimPerMode()
        {
            var count = new Dictionary<string, int>();
            var keep = new List<ReplayClip>(_data.clips.Count);

            for (int i = 0; i < _data.clips.Count; i++)
            {
                var c = _data.clips[i];
                if (c == null) continue;

                string mode = string.IsNullOrEmpty(c.mode) ? "普通" : c.mode;
                count.TryGetValue(mode, out int n);
                if (n >= PerModeLimit) continue;
                count[mode] = n + 1;
                keep.Add(c);
            }
            _data.clips = keep;
        }

        /// <summary>按日期/模式找最近一段回放（"播放最近一局"用）。</summary>
        public static ReplayClip Latest(string modeFilter = null)
        {
            Load();
            for (int i = 0; i < _data.clips.Count; i++)
            {
                var c = _data.clips[i];
                if (c == null) continue;
                if (string.IsNullOrEmpty(modeFilter)) return c;
                string m = string.IsNullOrEmpty(c.mode) ? "普通" : c.mode;
                if (m == modeFilter) return c;
            }
            return null;
        }

        public static void Clear()
        {
            _data = new ReplayFile();
            Save();
        }
    }
}
