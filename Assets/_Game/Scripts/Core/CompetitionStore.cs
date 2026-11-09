using System;
using System.Collections.Generic;
using System.IO;
using SuperSmashLike.Competition;
using UnityEngine;

// ============================================================
// CompetitionStore — 赛事成就的本地持久化（M11-D8）
// 职责：
//   1. 保存 / 读取无尽头衔（最高连胜）、闯关最高分与评级
//   2. 保存挑战完成列表
//   3. 原子写（.tmp + File.Replace），与 SettingsStore / MatchHistoryStore 一致
// 架构位置：Core 层
// ============================================================
namespace SuperSmashLike.Core
{
    public static class CompetitionStore
    {
        public static CompetitionSave Data { get; private set; } = new CompetitionSave();
        public static bool Loaded { get; private set; }
        public static event Action OnChanged;

        public static string FilePath { get; } =
            Path.Combine(Application.persistentDataPath, "supersmashlike", "competition.json");

        public static void Load()
        {
            if (Loaded) return;
            Loaded = true;

            if (!File.Exists(FilePath)) return;

            try
            {
                var parsed = JsonUtility.FromJson<CompetitionSave>(File.ReadAllText(FilePath));
                if (parsed != null) Data = parsed;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[CompetitionStore] 读取失败，使用默认：{e.Message}");
            }

            if (Data.completedChallenges == null)
                Data.completedChallenges = new List<string>();
        }

        public static void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(Data, true));

                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[CompetitionStore] 保存失败：{e.Message}");
            }

            OnChanged?.Invoke();
        }

        // 【做什么】记录无尽模式连胜纪录（只在破纪录时写盘）
        public static bool RecordEndlessStreak(int streak)
        {
            Load();
            if (streak <= Data.endlessBestStreak) return false;
            Data.endlessBestStreak = streak;
            Save();
            return true;
        }

        // 【做什么】记录闯关最高分
        public static bool RecordArcadeScore(int score, string grade)
        {
            Load();
            if (score <= Data.arcadeBestScore) return false;
            Data.arcadeBestScore = score;
            Data.arcadeBestGrade = grade ?? "";
            Save();
            return true;
        }

        // 【做什么】标记挑战完成（幂等）
        public static bool CompleteChallenge(string id, string note = "")
        {
            if (string.IsNullOrEmpty(id)) return false;
            Load();
            if (Data.completedChallenges.Contains(id)) return false;
            Data.completedChallenges.Add(id);
            Save();
            return true;
        }

        public static bool IsChallengeCompleted(string id)
        {
            Load();
            return Data.completedChallenges.Contains(id);
        }

        public static int CompletedCount
        {
            get { Load(); return Data.completedChallenges.Count; }
        }
    }
}
