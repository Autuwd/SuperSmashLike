using System.Collections;
using UnityEngine;
using SuperSmashLike.Managers;   // MatchManager 在 SuperSmashLike.Managers

// ============================================================
// MatchPresentationFx — 第 4 期：入场 / 胜利表现层
// 职责：
//   1. 比赛正式开始（MatchManager.OnMatchStart）时，每个斗士脚下炸开一圈自身配色的入场光环
//   2. 比赛结束（MatchManager.OnGameOver）时，胜者身上亮起持续光晕，
//      并在其头顶每隔一小段时间爆一簇自身配色的火花，直到结算面板接管
// 架构位置：Core 层（纯表现，不参与战斗判定，不改任何数值）
// 自举方式：RuntimeInitializeOnLoadMethod 自动建实例 —— 场景不用手工挂载
// 【为什么不用新动画】工程里没有胜利 / 入场动画剪辑（Animations/Clips 下只有战斗与移动动作），
//   所以这一期用"特效 + 时序"表达，等有美术资源再替换成真正的胜利动作。
// ============================================================
namespace SuperSmashLike.Core
{
    public class MatchPresentationFx : MonoBehaviour
    {
        private static MatchPresentationFx _instance;

        // 特效资源放在 Resources 下，运行时按角色名加载，避免每个场景手工拖引用
        private const string EntranceFolder = "CharacterFx/FX_Entrance_";
        private const string AuraFolder = "CharacterFx/FX_Aura_";
        private const string HitFolder = "CharacterFx/FX_Hit_";

        [Header("入场")]
        [Tooltip("入场光环相对斗士脚底的偏移")]
        public float entranceGroundOffset = 0.55f;
        [Tooltip("入场后多久才允许再次触发（防抖）")]
        public float entranceCooldown = 1.5f;

        [Header("胜利")]
        [Tooltip("胜者头顶爆花的持续时间（秒）")]
        public float victoryFxDuration = 4f;
        [Tooltip("爆花间隔（秒）")]
        public float victoryBurstInterval = 0.45f;
        [Tooltip("爆花相对胜者中心的竖直偏移")]
        public float victoryBurstHeight = 1.2f;

        private MatchManager _match;
        private float _lastEntrance = -99f;
        private bool _victoryRunning;

        // 【做什么】场景加载后自动建一个常驻实例（不需要在场景里手工挂）
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null) return;
            var go = new GameObject("[MatchPresentationFx]");
            _instance = go.AddComponent<MatchPresentationFx>();
        }

        private void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(gameObject); return; }
            _instance = this;
        }

        private void OnDestroy()
        {
            Unbind();
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            // MatchManager 可能比本组件晚出现（场景切换 / 重开对局），惰性绑定
            if (_match == null)
            {
                _match = MatchManager.Instance != null ? MatchManager.Instance : FindObjectOfType<MatchManager>();
                if (_match != null) Bind();
            }
        }

        #region 事件绑定

        private void Bind()
        {
            _match.OnMatchStart -= HandleMatchStart;
            _match.OnMatchStart += HandleMatchStart;
            _match.OnGameOver -= HandleGameOver;
            _match.OnGameOver += HandleGameOver;
        }

        private void Unbind()
        {
            if (_match == null) return;
            _match.OnMatchStart -= HandleMatchStart;
            _match.OnGameOver -= HandleGameOver;
        }

        #endregion

        #region 入场

        private void HandleMatchStart()
        {
            if (Time.unscaledTime - _lastEntrance < entranceCooldown) return;
            _lastEntrance = Time.unscaledTime;

            if (GameManager.Instance == null) return;
            var players = GameManager.Instance.ActivePlayers;
            for (int i = 0; i < players.Count; i++)
            {
                var f = players[i];
                if (f == null) continue;
                SpawnAtFeet(EntranceFolder, f);
            }
        }

        // 【做什么】在斗士脚下放一个入场光环
        private void SpawnAtFeet(string folder, FighterController f)
        {
            var prefab = LoadCharFx(folder, f);
            if (prefab == null) return;
            Vector3 pos = f.transform.position + Vector3.down * entranceGroundOffset;
            SpawnPooled(prefab, pos);
        }

        #endregion

        #region 胜利

        private void HandleGameOver(int winnerID)
        {
            if (_victoryRunning) return;
            var winner = FindWinner(winnerID);
            if (winner == null) return;          // 平局 / 时间到无胜者 → 不播
            _victoryRunning = true;
            StartCoroutine(VictoryRoutine(winner));
        }

        private FighterController FindWinner(int winnerID)
        {
            if (GameManager.Instance == null) return null;
            var players = GameManager.Instance.ActivePlayers;
            if (winnerID >= 0)
            {
                for (int i = 0; i < players.Count; i++)
                    if (players[i] != null && players[i].playerID == winnerID) return players[i];
            }
            // 兜底：没有明确胜者 ID 时，取伤害最低的存活者（与 MatchManager 的判定口径一致）
            FighterController best = null;
            float bestDamage = float.MaxValue;
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                if (p == null) continue;
                if (p.StateMachine.CurrentState == FighterState.Dead) continue;
                if (p.matchDamageTaken < bestDamage) { bestDamage = p.matchDamageTaken; best = p; }
            }
            return best;
        }

        // 【做什么】胜者光晕跟随 + 周期爆花
        private IEnumerator VictoryRoutine(FighterController winner)
        {
            var auraPrefab = LoadCharFx(AuraFolder, winner);
            var burstPrefab = LoadCharFx(HitFolder, winner);

            GameObject aura = null;
            if (auraPrefab != null)
            {
                aura = SpawnPooled(auraPrefab, winner.transform.position);
                if (aura != null)
                {
                    var systems = aura.GetComponentsInChildren<ParticleSystem>(true);
                    for (int i = 0; i < systems.Length; i++) { systems[i].Clear(true); systems[i].Play(true); }
                }
            }

            float elapsed = 0f;
            float nextBurst = 0f;
            while (elapsed < victoryFxDuration)
            {
                if (winner == null) break;
                Vector3 basePos = winner.transform.position;

                // 光晕跟随（池对象是世界的，不跟随 → 每帧手动摆位）
                if (aura != null)
                    aura.transform.position = basePos + Vector3.up * 0.2f;

                if (burstPrefab != null && elapsed >= nextBurst)
                {
                    nextBurst = elapsed + Mathf.Max(0.1f, victoryBurstInterval);
                    SpawnPooled(burstPrefab, basePos + Vector3.up * victoryBurstHeight);
                }

                elapsed += Time.unscaledDeltaTime;   // 结算阶段可能改过 timeScale，用不受影响的时间
                yield return null;
            }

            if (aura != null)
            {
                var pool = ObjectPooler.Instance;
                if (pool != null) pool.Despawn(aura, 0.5f);
                else Destroy(aura);
            }
            _victoryRunning = false;
        }

        #endregion

        #region 工具

        // 【做什么】按角色名加载对应特效：FX_Hit_Knight / FX_Entrance_Knight / FX_Aura_Knight
        private static GameObject LoadCharFx(string folder, FighterController f)
        {
            string tag = ResolveTag(f);
            if (string.IsNullOrEmpty(tag)) return null;
            return Resources.Load<GameObject>(folder + tag);
        }

        // 【做什么】从 FighterData 资源名推出角色短名（FD_Knight → Knight）
        private static string ResolveTag(FighterController f)
        {
            if (f == null || f.fighterData == null) return null;
            string n = f.fighterData.name;               // FD_Knight
            int idx = n.IndexOf('_');
            return idx >= 0 && idx + 1 < n.Length ? n.Substring(idx + 1) : n;
        }

        // 【做什么】统一走对象池生成 + 播放（与 VfxManager 同一套规矩，不裸 Instantiate）
        private static GameObject SpawnPooled(GameObject prefab, Vector3 pos)
        {
            if (prefab == null) return null;
            var pool = ObjectPooler.Instance;
            if (pool == null) return null;

            var fx = pool.Spawn(prefab, pos, Quaternion.identity);
            if (fx == null) return null;

            var systems = fx.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++) { systems[i].Clear(true); systems[i].Play(true); }

            // 单次特效：按粒子时长自动回收；循环特效（光晕）由调用方负责 Despawn
            if (!IsLooping(systems))
                pool.Despawn(fx, MaxLife(systems));

            return fx;
        }

        private static bool IsLooping(ParticleSystem[] systems)
        {
            for (int i = 0; i < systems.Length; i++)
                if (systems[i].main.loop) return true;
            return false;
        }

        private static float MaxLife(ParticleSystem[] systems)
        {
            float life = 0.5f;
            for (int i = 0; i < systems.Length; i++)
            {
                var m = systems[i].main;
                float total = m.duration + m.startDelay.constantMax + m.startLifetime.constantMax;
                if (total > life) life = total;
            }
            return life;
        }

        #endregion
    }
}
