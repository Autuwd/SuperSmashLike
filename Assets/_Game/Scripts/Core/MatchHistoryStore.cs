using System.Collections.Generic;
using System.IO;
using UnityEngine;

// ============================================================
// MatchHistoryStore — 本地对战记录的持久化入口（M9-D2/D3）
// 职责：
//   1. 每局结束把 MatchStatsSnapshot 追加到本地 JSON（最多 50 场）
//   2. 提供总场次 / 人类胜率 / 角色使用统计
//   3. 提供清空记录
// 架构位置：Core 层（纯数据 + 文件 IO，不依赖场景对象）
//
// 【重点】持久化策略与 SettingsStore 保持一致：
//   先写 .tmp 再替换，崩溃时最多丢一局记录，不会留下半截 JSON。
// ============================================================
namespace SuperSmashLike.Core
{
    [System.Serializable]
    public class MatchHistoryData
    {
        public int version = 1;
        public List<MatchStatsSnapshot> records = new();
    }

    [System.Serializable]
    public class CharacterUsageStat
    {
        public string fighterName = "";
        public int uses;
        public int wins;

        public float WinRate => uses > 0 ? (float)wins / uses : 0f;
    }

    [System.Serializable]
    public class MatchHistorySummary
    {
        public int totalMatches;
        public int humanWins;
        public float humanWinRate;
        public List<CharacterUsageStat> characterUsage = new();
    }

    public static class MatchHistoryStore
    {
        public const int MaxRecords = 50;

        // 【重点】Data 始终非 null：静态初始化器先给默认实例
        public static MatchHistoryData Data { get; private set; } = new MatchHistoryData();

        // persistentDataPath/supersmashlike/match_history.json
        public static string FilePath { get; } =
            Path.Combine(Application.persistentDataPath, "supersmashlike", "match_history.json");

        public static bool Loaded { get; private set; }

        public static event System.Action OnHistoryChanged;

        public static IReadOnlyList<MatchStatsSnapshot> Records => Data.records;

        // ------------------------------------------------------------
        // 加载 / 保存
        // ------------------------------------------------------------

        public static void Load()
        {
            if (Loaded) return;
            Loaded = true;

            if (!File.Exists(FilePath))
            {
                Data = new MatchHistoryData();
                return;
            }

            try
            {
                string json = File.ReadAllText(FilePath);
                MatchHistoryData parsed = JsonUtility.FromJson<MatchHistoryData>(json);
                Data = parsed ?? new MatchHistoryData();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[MatchHistoryStore] 记录文件解析失败，使用空记录：{e.Message}");
                Data = new MatchHistoryData();
            }

            if (Data.records == null) Data.records = new List<MatchStatsSnapshot>();
            TrimToLimit();
        }

        public static void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string json = JsonUtility.ToJson(Data, true);

                string tmpPath = FilePath + ".tmp";
                File.WriteAllText(tmpPath, json);

                if (File.Exists(FilePath))
                {
                    try
                    {
                        File.Replace(tmpPath, FilePath, null);
                    }
                    catch
                    {
                        File.Delete(FilePath);
                        File.Move(tmpPath, FilePath);
                    }
                }
                else
                {
                    File.Move(tmpPath, FilePath);
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[MatchHistoryStore] 保存对战记录失败：{e.Message}");
            }
        }

        // ------------------------------------------------------------
        // 记录操作
        // ------------------------------------------------------------

        // 【做什么】追加一场比赛（最新在前）；空快照/无玩家直接忽略
        // 【Q30 2026-12-05】改为「**每个模式**各保留最近 30 场」。
        //   原来全局只留 50 场，锦标赛/联赛/冒险/无尽/普通对战的记录被混在一起，
        //   打得多了就会出现"挑战模式的记录把普通对战全挤掉"，无法按模式回看。
        public static void Add(MatchStatsSnapshot snapshot)
        {
            if (snapshot == null || snapshot.players == null || snapshot.players.Count == 0)
                return;

            Load();

            Data.records.Insert(0, snapshot);
            TrimToLimitPerMode();
            Save();
            OnHistoryChanged?.Invoke();
        }

        /// <summary>【Q30】每个模式独立保留最近 PerModeLimit 场（其余模式不受影响）。</summary>
        public const int PerModeLimit = 30;

        private static void TrimToLimitPerMode()
        {
            if (Data.records == null) Data.records = new List<MatchStatsSnapshot>();

            var countByMode = new Dictionary<string, int>();
            // 从新到旧扫描：每个模式数到上限后的条目直接标记删除
            var keep = new List<MatchStatsSnapshot>(Data.records.Count);
            for (int i = 0; i < Data.records.Count; i++)
            {
                var r = Data.records[i];
                if (r == null) continue;

                string mode = string.IsNullOrEmpty(r.mode) ? "普通" : r.mode;
                countByMode.TryGetValue(mode, out int n);
                if (n >= PerModeLimit) continue;   // 该模式已满 30 场，丢弃更早的
                countByMode[mode] = n + 1;
                keep.Add(r);
            }
            Data.records = keep;
        }

        /// <summary>【Q30】按模式过滤后的记录（供对战记录页分模式显示）。</summary>
        public static List<MatchStatsSnapshot> RecordsOfMode(string mode)
        {
            Load();
            var list = new List<MatchStatsSnapshot>();
            for (int i = 0; i < Data.records.Count; i++)
            {
                var r = Data.records[i];
                if (r == null) continue;
                string m = string.IsNullOrEmpty(r.mode) ? "普通" : r.mode;
                if (m == mode) list.Add(r);
            }
            return list;
        }

        /// <summary>【Q30】当前记录里出现过的全部模式（按首次出现顺序）。</summary>
        public static List<string> Modes()
        {
            Load();
            var modes = new List<string>();
            for (int i = 0; i < Data.records.Count; i++)
            {
                var r = Data.records[i];
                if (r == null) continue;
                string m = string.IsNullOrEmpty(r.mode) ? "普通" : r.mode;
                if (!modes.Contains(m)) modes.Add(m);
            }
            return modes;
        }

        public static void Clear()
        {
            Load();
            Data = new MatchHistoryData();
            Save();
            OnHistoryChanged?.Invoke();
        }

        public static MatchHistorySummary BuildSummary()
        {
            Load();

            var summary = new MatchHistorySummary
            {
                totalMatches = Data.records.Count
            };

            var usageMap = new Dictionary<string, CharacterUsageStat>();

            for (int i = 0; i < Data.records.Count; i++)
            {
                var record = Data.records[i];
                if (record == null || record.players == null) continue;

                var winner = record.GetPlayer(record.winnerId);
                if (winner != null && winner.isHuman) summary.humanWins++;

                for (int j = 0; j < record.players.Count; j++)
                {
                    var player = record.players[j];
                    if (player == null || string.IsNullOrEmpty(player.fighterName)) continue;

                    if (!usageMap.TryGetValue(player.fighterName, out var usage))
                    {
                        usage = new CharacterUsageStat { fighterName = player.fighterName };
                        usageMap[player.fighterName] = usage;
                    }

                    usage.uses++;
                    if (player.playerID == record.winnerId) usage.wins++;
                }
            }

            summary.humanWinRate = summary.totalMatches > 0
                ? (float)summary.humanWins / summary.totalMatches
                : 0f;

            summary.characterUsage.AddRange(usageMap.Values);
            summary.characterUsage.Sort((a, b) =>
            {
                if (a.uses != b.uses) return b.uses.CompareTo(a.uses);
                if (a.wins != b.wins) return b.wins.CompareTo(a.wins);
                return string.Compare(a.fighterName, b.fighterName, System.StringComparison.Ordinal);
            });

            return summary;
        }

        // ------------------------------------------------------------
        // 启动自动加载 / 调试
        // ------------------------------------------------------------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoLoad()
        {
            Load();
        }

        public static void Reload()
        {
            Loaded = false;
            Load();
        }

        // ------------------------------------------------------------
        // 私有辅助
        // ------------------------------------------------------------

        private static void TrimToLimit()
        {
            if (Data.records == null) Data.records = new List<MatchStatsSnapshot>();
            if (Data.records.Count > MaxRecords)
                Data.records.RemoveRange(MaxRecords, Data.records.Count - MaxRecords);
        }
    }
}
