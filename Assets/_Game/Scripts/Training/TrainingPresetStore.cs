using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// ============================================================
// TrainingPresetStore — M18-B2：训练设置保存 / 加载（缺口 4）
//
// 【要解决什么】训练菜单里调好一套设置（CPU 关 + 慢动作 0.35 + P1 伤害 80% + P2 在上平台），
//   退出训练就全丢了，下次要重调一遍。B2 给 3 个存档槽。
//
// 【做法】照 Core/SettingsStore 的风格：JSON 单文件 + JsonUtility + persistentDataPath。
//   【为什么不用 PlayerPrefs】SettingsStore 已经确立了"JSON 单文件"口径，
//   两处持久化用同一套机制才好排查（玩家只要删一个目录就能重置全部设置）。
//   M18 文档里写的键名 `SuperSmashLike.TrainingPresets` 是这个 JSON 的文件名，
//   不是 PlayerPrefs 键 —— 语义一致、实现收敛到工程既有做法。
//
// 【不保存什么】暂停状态、菜单开关。保存了会在加载后卡在 timeScale=0，
//   玩家会以为"点加载之后游戏卡死了"。
//
// 【容错】文件缺失 / JSON 坏 / 槽位为 null 一律静默回退，绝不抛给调用方；
//   训练是个高频开关的功能，不能因为存档坏了就崩。
// ============================================================
namespace SuperSmashLike.Training
{
    [Serializable]
    public class TrainingPreset
    {
        /// <summary>
        /// 【空槽标记】JsonUtility 无法序列化 null 列表项 —— 写出去的 null 读回来会变成
        /// `new TrainingPreset()`（字段全默认）。所以"槽为空"必须用一个字段显式表达，
        /// 不能靠列表项为 null 判断（2026-11-25 实测踩到：清空后读回仍是"已存"）。
        /// </summary>
        public bool empty = true;

        public string name;                 // 槽位显示名（可选，默认"槽 N"）
        public bool cpuEnabled = true;      // CPU（木桩）开关
        public bool invincible;             // P1 无敌
        public bool slowMo;                 // 慢动作
        public bool showBoxes = true;       // 判定框
        public bool frameData = true;       // 帧数据面板
        public bool hud = true;             // HUD
        public float slowMoScale = 0.5f;    // 慢动作倍率

        // B1 的摆位预设（0 出生点 / 1 左 / 2 中央 / 3 右 / 4 上平台）
        public int p1Place = 0;
        public int p2Place = 0;
        public float p1Damage = 0f;
        public float p2Damage = 0f;
        public bool p1FaceRight = true;
        public bool p2FaceRight = false;
    }

    [Serializable]
    public class TrainingPresetData
    {
        public int version = 1;
        public List<TrainingPreset> presets = new List<TrainingPreset>();
    }

    public static class TrainingPresetStore
    {
        /// <summary>槽位数量（菜单里"保存槽 1/2/3"）。</summary>
        public const int SlotCount = 3;

        private static TrainingPresetData _data;

        /// <summary>持久化路径：persistentDataPath/supersmashlike/training_presets.json</summary>
        public static string FilePath { get; } =
            Path.Combine(Application.persistentDataPath, "supersmashlike", "training_presets.json");

        public static TrainingPresetData Data
        {
            get
            {
                if (_data == null) Load();
                if (_data == null) _data = new TrainingPresetData();
                if (_data.presets == null) _data.presets = new List<TrainingPreset>();
                // 补齐到 SlotCount 个槽（null = 空槽）
                while (_data.presets.Count < SlotCount) _data.presets.Add(null);
                return _data;
            }
        }

        /// <summary>读盘（幂等：已读过就用内存里的）。</summary>
        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    _data = new TrainingPresetData();
                    return;
                }
                string json = File.ReadAllText(FilePath);
                _data = JsonUtility.FromJson<TrainingPresetData>(json) ?? new TrainingPresetData();
                if (_data.presets == null) _data.presets = new List<TrainingPreset>();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TrainingPreset] 读取失败，使用空预设：{e.Message}");
                _data = new TrainingPresetData();
            }
        }

        /// <summary>写盘（准原子：先写 .tmp 再替换；失败只告警不抛）。</summary>
        public static void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string json = JsonUtility.ToJson(Data, true);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TrainingPreset] 保存失败：{e.Message}");
            }
        }

        /// <summary>某槽是否已有预设（菜单显示"空"用）。</summary>
        /// <remarks>
        /// 【为什么既要判 null 又要判 empty】JsonUtility 会把序列化出去的 null 读回成
        /// new TrainingPreset()，所以"空"的权威判据是 empty 标记；null 只是内存未写过时的状态。
        /// </remarks>
        public static bool HasSlot(int slot)
        {
            if (slot < 0 || slot >= SlotCount) return false;
            var p = Data.presets[slot];
            return p != null && !p.empty;
        }

        public static TrainingPreset GetSlot(int slot)
        {
            if (slot < 0 || slot >= SlotCount) return null;
            var p = Data.presets[slot];
            // 空槽对外一律返回 null，调用方（菜单/加载）不需要关心 empty 字段
            return (p == null || p.empty) ? null : p;
        }

        public static void SetSlot(int slot, TrainingPreset p)
        {
            if (slot < 0 || slot >= SlotCount) return;
            // 写入前清空 empty：调用方 new 出来的预设默认 empty=true（"空"），必须显式标非空
            if (p != null) p.empty = false;
            Data.presets[slot] = p;
            Save();
        }

        /// <summary>清空某槽（单槽）。</summary>
        public static void ClearSlot(int slot)
        {
            if (slot < 0 || slot >= SlotCount) return;
            Data.presets[slot] = new TrainingPreset();   // empty=true 即为空槽（见 empty 注释）
            Save();
        }

        /// <summary>清空全部（菜单"清空"行）。</summary>
        public static void ClearAll()
        {
            // 【不要 clear 再 add null】Data 的 getter 会自动把列表补齐到 SlotCount，
            //   所以"清空"必须是**把已有槽位置成 null**，而不是缩减列表长度。
            var d = Data;
            for (int i = 0; i < d.presets.Count; i++) d.presets[i] = new TrainingPreset();
            Save();
        }

        /// <summary>槽位摘要文字（菜单行显示用，例如"槽1 慢0.35 P1 80%"）。</summary>
        public static string SummaryOf(int slot)
        {
            var p = GetSlot(slot);
            if (p == null) return "空";
            var parts = new List<string>();
            if (p.slowMo) parts.Add($"慢{p.slowMoScale:0.##}");
            if (!p.cpuEnabled) parts.Add("木桩");
            if (p.p1Damage > 0f) parts.Add($"P1 {p.p1Damage:0}%");
            if (p.p2Damage > 0f) parts.Add($"P2 {p.p2Damage:0}%");
            if (p.p1Place != 0 || p.p2Place != 0)
                parts.Add($"{TrainingModeController.PlaceKindName(p.p1Place)}/{TrainingModeController.PlaceKindName(p.p2Place)}");
            return parts.Count == 0 ? "已存" : string.Join(" ", parts);
        }
    }
}
