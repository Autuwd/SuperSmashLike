using System.Collections.Generic;
using UnityEngine;

// ============================================================
// GameSettings — 全局游戏规则配置（ScriptableObject 资产）
// 职责：
//   1. 集中管理所有游戏参数，无需修改代码即可调整规则
//   2. 支持创建多个配置资产（快速换不同规则集测试）
//   3. 缓存"选人结果"实现跨场景保持
// 架构位置：Data 层
// 使用方式：
//   右键 → Create → SuperSmashLike → Game Settings
//   创建后拖到 GameManager.gameSettings 字段
//
// 【注意】本资产里的字段分三类，改之前先看字段注释：
//   【已生效】—— 运行时有读取点，改了立刻生效
//   【死字段】—— 声明+序列化，但全工程 0 个读取点，改了【不会】有任何效果
//   最近一次全量核对：2026-11-28（本次把多处"未实现"的过期注释纠正为实际状态）
// ============================================================
namespace SuperSmashLike.Core
{
    [CreateAssetMenu(menuName = "SuperSmashLike/Game Settings", fileName = "GS_NewSettings")]
    public class GameSettings : ScriptableObject
    {
        [System.Serializable]
        public struct PlayerSelection
        {
            public bool hasSelected;  // 已确认
            public bool isSelecting;  // 当前是否在选人（可选）
            public FighterData fighterData;
        }
        
        #region 1. 比赛规则

        [Header("Match Rules")]
        public MatchMode matchMode = MatchMode.Stock;  // 比赛模式（命数制 / 时间制）
        public int stockCount = 3;                      // 命数制：每人几条命（已生效）
        public float matchTimeSeconds = 300f;           // 时间制：比赛时长（秒）（已生效）
        public float damageRatio = 1f;                  // 伤害比例（全局难度缩放，已生效）
        public bool enableTeamMode;                     // 【已生效】团队模式：CompetitionManager 写入 + Hitbox 读

        // 【M4-D3】CPU 难度（0=简单 1=普通 2=困难 3=疯狂）
        // 由规则选择界面写入，CPUPlayer 在进入战斗时读取覆盖自身档位。
        [Header("CPU")]
        [Range(0, 3)] public int cpuDifficulty = 1;

        #endregion

        #region 2. 出生与边界

        // 【注意·死字段】下面两个是"每舞台出界边界"的早期设计，实际边界由 StageData 管
        //   （StageData.blastZoneWidth/Height 才是运行时真值，见 StageSelectPanel 读法）。
        //   这里保留是为了不破坏已有资产的序列化布局，改【不会】影响出界判定。
        [Header("Spawn")]
        public Vector2 blastZoneWidth = new(30f, 30f);   // 【死字段】真值在 StageData.blastZoneWidth
        public float blastZoneHeight = 20f;              // 【死字段】真值在 StageData.blastZoneHeight
        public float respawnTime = 3f;                   // 【已生效】重生等待时间
        // 【死字段】重生无敌时长实际由 respawnTime 与 FighterController 内部常量控制
        public int respawnInvincibilityFrames = 120;

        #endregion

        #region 3. 战斗

        [Header("Combat")]
        public float hitstopScale = 1f;          // 【已生效】Hitstop 缩放（0=关，1=正常）
        // 【死字段】护盾视觉半径由 ShieldVisual 的预制体尺寸决定，无运行时读取
        public float shieldSize = 1.5f;
        public float shieldMaxHP = 100f;         // 【已生效】护盾最大耐久
        public float shieldRegenPerSecond = 10f; // 【已生效】护盾每秒变化量（举盾时扣、松盾时回）
        // 【已生效】友军伤害：Hitbox.IsFriendlyFireBlocked 读它决定同队是否免伤
        public bool enableFriendlyFire;

        #endregion

        #region 4. 道具（功能未实现 · 三个字段全是死字段）

        // 【整块未实现】工程内没有 Item/Pickup 任何运行时脚本，这三个字段只被规则界面读写，
        //   开关打开【不会】掉道具。要做道具系统需先建 Item 基类 + 刷怪 + 拾取判定。
        [Header("Items")]
        public bool enableItems = true;          // 【死字段】仅规则界面读写，无运行时消费方
        public float itemSpawnInterval = 15f;    // 【死字段】道具刷新间隔
        public int maxItemsOnField = 5;          // 【死字段】场上最大道具数

        #endregion

        #region 5. 选人

        [Header("Character Select")]
        public List<FighterData> selectableFighters = new();   // 可选手列表（Inspector 配置）

        // 每名玩家选中的角色（不序列化，靠 ScriptableObject 资产实现跨场景保持）
        private FighterData[] _selections = new FighterData[4];

        // 【做什么】返回可选手列表（供选人面板用）
        public List<FighterData> GetSelectableFighters() => selectableFighters;

        // 【做什么】记录某玩家的选择（跨场景保持）
        public void SetSelection(int playerIndex, FighterData fd)
        {
            if (playerIndex >= 0 && playerIndex < _selections.Length)
                _selections[playerIndex] = fd;
        }

        // 【做什么】读取某玩家的选择（战斗场景 Spawn 用）
        // 【返回】下标越界或未选择时返回 null
        public FighterData GetSelection(int playerIndex)
            => playerIndex >= 0 && playerIndex < _selections.Length ? _selections[playerIndex] : null;

        // ---- 【M17】皮肤 / 配色：同样按玩家槽位存，跨场景保持 ----
        // 【为什么跟 _selections 一样用私有字段而不序列化】
        //   这两项是"本次开局的临时选择"，不该写进 ScriptableObject 资产，
        //   否则下次打开编辑器还会留着上一次的皮肤，容易误判成"默认值变了"。
        private int[] _skinIndex    = new int[4];
        private int[] _paletteIndex = new int[4];

        public void SetSkin(int playerIndex, int skinIndex)
        {
            if (playerIndex >= 0 && playerIndex < _skinIndex.Length)
                _skinIndex[playerIndex] = Mathf.Max(0, skinIndex);
        }

        public int GetSkin(int playerIndex)
            => (playerIndex >= 0 && playerIndex < _skinIndex.Length) ? _skinIndex[playerIndex] : 0;

        public void SetPalette(int playerIndex, int paletteIndex)
        {
            if (playerIndex >= 0 && playerIndex < _paletteIndex.Length)
                _paletteIndex[playerIndex] = Mathf.Max(0, paletteIndex);
        }

        public int GetPalette(int playerIndex)
            => (playerIndex >= 0 && playerIndex < _paletteIndex.Length) ? _paletteIndex[playerIndex] : 0;

        /// <summary>清空全部皮肤/配色选择（回标题重开时复位，避免上一局残留）。</summary>
        public void ResetAppearanceSelections()
        {
            for (int i = 0; i < 4; i++) { _skinIndex[i] = 0; _paletteIndex[i] = 0; }
        }

        #endregion

        #region 5.5 舞台与单人流程（M4-D2 / D3）

        [Header("Stage Select")]
        public List<StageData> selectableStages = new();   // 可选舞台列表（Inspector 配置，M4 为 3 个）

        // 当前选中的舞台（不序列化，靠 ScriptableObject 资产实现跨状态保持）
        private StageData _selectedStage;

        // 【做什么】返回可选舞台列表（供选图面板用）
        public List<StageData> GetSelectableStages() => selectableStages;

        // 【做什么】记录选中的舞台（M4-D2 确认锁定时写入）
        public void SetSelectedStage(StageData sd) => _selectedStage = sd;

        // 【做什么】读取选中的舞台；未选择时回退到列表第一个（都没有则 null）
        public StageData GetSelectedStage()
        {
            if (_selectedStage != null) return _selectedStage;
            return (selectableStages != null && selectableStages.Count > 0) ? selectableStages[0] : null;
        }

        // 【做什么】CPU 难度中文名（UI 显示用）
        public static string GetCpuDifficultyName(int d)
        {
            switch (d)
            {
                case 0: return "简单";
                case 1: return "普通";
                case 2: return "困难";
                case 3: return "疯狂";
                default: return "普通";
            }
        }

        // 【做什么】CPU 难度一句话说明（UI 显示用）
        public static string GetCpuDifficultyDesc(int d)
        {
            switch (d)
            {
                case 0: return "反应慢 · 少攻击";
                case 1: return "反应适中 · 基本连段";
                case 2: return "反应快 · 会防御闪避";
                case 3: return "预读输入 · 压制力强";
                default: return "";
            }
        }

        #endregion

        #region 6. 枚举

        public enum MatchMode
        {
            Stock,  // 命数制：每人几条命，死了扣命→重生，命用完→淘汰
            Time,   // 时间制：限时内击杀数决定胜负
        }

        #endregion
    }
}
