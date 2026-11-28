using SuperSmashLike.Core;
using SuperSmashLike.Managers;
using System.Collections.Generic;
using UnityEngine;

// ============================================================
// StageManager — 舞台加载 / 切换管理器（M4-D2）
// 职责：
//   1. 按 GameSettings 选中的 StageData 实例化对应舞台预制体
//   2. 切换舞台时回填 MatchManager.spawnPoints 与 CameraManager 边界
// 架构位置：Stage 层，场景中一个实例（挂在 StageRoot 上）
// 依赖：GameManager（读选中舞台）、MatchManager、CameraManager
// ============================================================
namespace SuperSmashLike.Stage
{
    public class StageManager : MonoBehaviour
    {
        public static StageManager Instance { get; private set; }

        #region 1. Inspector 配置

        [Header("References")]
        public Transform stageRoot;              // 舞台实例的父节点
        public MatchManager matchManager;        // 用于回填出生点
        public CameraManager cameraManager;      // 用于更新相机边界
        public GameObject fallbackStagePrefab;   // 未选中舞台时的兜底舞台

        #endregion

        #region 2. 运行时状态

        private GameObject _current;             // 当前舞台实例

        #endregion

        #region 3. 生命周期

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            // 若场景里已摆放一个舞台实例（编辑器摆好），认领它作为当前舞台
            if (_current == null && stageRoot != null && stageRoot.childCount > 0)
                _current = stageRoot.GetChild(0).gameObject;
        }

        #endregion

        #region 4. 公开 API

        // 【做什么】加载当前 GameSettings 选中的舞台
        public void LoadSelectedStage()
        {
            var gs = GameManager.Instance != null ? GameManager.Instance.gameSettings : null;
            LoadStage(gs != null ? gs.GetSelectedStage() : null);
        }

        // 【做什么】切换舞台：销毁旧实例 → 实例化新舞台 → 回填出生点 / 相机边界
        // 【注意】未选中舞台或预制体为空时直接返回，保留场景中现有的舞台，不做破坏
        public void LoadStage(StageData sd)
        {
            GameObject prefab = (sd != null && sd.stagePrefab != null) ? sd.stagePrefab : fallbackStagePrefab;
            if (prefab == null) return;

            Transform parent = stageRoot != null ? stageRoot : transform;

            // 【M16·修「多张地图重叠」】原来只 Destroy(_current) 一个引用：
            //   ① Unity 的 Destroy 是**帧末**才真正移除，本帧里新旧舞台同时存在 →
            //      新舞台的光照/背景层/环境件与旧舞台叠在一起（主人看到的多场景重合）；
            //   ② 只要有任何一个舞台不是通过本类创建的（例如编辑器里手动摆过一个、
            //      或者 _current 引用被场景重载清空），那个实例就永远留在 stageRoot 下，
            //      每切一次地图就多叠一层。
            //   改成：把 stageRoot 下**所有**子物体都清掉（改父子关系让它立刻离开渲染树，
            //   再 Destroy），保证任何时刻 stageRoot 里只有一个舞台。
            ClearStageRoot(parent);

            _current = Instantiate(prefab, parent);
            // 【关键】归一化根节点：BattleArena.prefab 内部根位置有偏移，而场景里原实例是 (0,0,0)。
            // 不归一化 → 舞台整体偏移 → 与相机边界/出界边界对不上。
            _current.transform.localPosition = Vector3.zero;
            _current.transform.localRotation = Quaternion.identity;
            _current.transform.localScale = Vector3.one;
            _current.name = (sd != null && !string.IsNullOrEmpty(sd.stageName)) ? sd.stageName : prefab.name;

            // 回填出生点：舞台下所有名字以 SpawnPoint 开头的 Transform
            if (matchManager != null)
            {
                var list = new List<Transform>();
                foreach (var t in _current.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith("SpawnPoint")) list.Add(t);
                if (list.Count > 0) matchManager.spawnPoints = list.ToArray();
            }

            // 更新相机移动边界
            if (cameraManager != null && sd != null)
            {
                cameraManager.cameraBoundsMin = sd.cameraBoundsMin;
                cameraManager.cameraBoundsMax = sd.cameraBoundsMax;
            }
        }

        /// <summary>
        /// 清空舞台容器下的所有实例，并回收场景里**游离的**舞台实例。
        /// 【为什么先失活再 Destroy】Destroy 在本帧不会立刻生效，物体会继续渲染/参与光照，
        ///   于是新旧舞台会叠一帧。
        /// 【M16·为什么还要回收游离实例】实测 bug：场景根下曾残留一个 `Stage_Forest`
        ///   预制体实例（与 StageRoot 平级）。它不在 stageRoot 下，所以只清 stageRoot
        ///   永远清不到它 —— 表现为"每切一张图，旧森林就和新图叠在一起"，
        ///   全局统计能看到两套 M13_Surroundings / M13_CameraAnchor / M13_Skydome。
        ///   这里额外扫一遍场景根，凡名字等于某个 StageData.stageName 或舞台预制体名的
        ///   游离根物体，一律回收。
        /// </summary>
        private void ClearStageRoot(Transform parent)
        {
            if (parent == null) return;

            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                if (child == null) continue;
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            _current = null;

            ReclaimStrayStageInstances(parent);
        }

        /// <summary>回收场景里不在 stageRoot 下的舞台实例（编辑期误留 / 场景保存残留）。</summary>
        private void ReclaimStrayStageInstances(Transform parent)
        {
            var keep = new HashSet<int> { parent.gameObject.GetInstanceID(), gameObject.GetInstanceID() };

            // 收集"哪些名字算舞台"：所有已注册 StageData 的显示名 + 舞台预制体名
            var stageNames = new HashSet<string>();
            var gs = Core.GameManager.Instance != null ? Core.GameManager.Instance.gameSettings : null;
            if (gs != null && gs.selectableStages != null)
            {
                foreach (var s in gs.selectableStages)
                {
                    if (s == null) continue;
                    if (!string.IsNullOrEmpty(s.stageName)) stageNames.Add(s.stageName);
                    if (s.stagePrefab != null) stageNames.Add(s.stagePrefab.name);
                }
            }
            if (fallbackStagePrefab != null) stageNames.Add(fallbackStagePrefab.name);
            // 兜底：常见舞台预制体名（即使 GameSettings 没列出来）
            stageNames.Add("BattleArena");
            stageNames.Add("Stage_Forest");
            stageNames.Add("Stage_Dungeon");
            stageNames.Add("Stage_Colosseum");
            stageNames.Add("Stage_Tower");

            var stray = new List<GameObject>();
            foreach (var rootGo in gameObject.scene.GetRootGameObjects())
            {
                if (rootGo == null) continue;
                if (keep.Contains(rootGo.GetInstanceID())) continue;
                if (!stageNames.Contains(rootGo.name)) continue;
                stray.Add(rootGo);
            }

            foreach (var go in stray)
            {
                Debug.LogWarning($"[StageManager] 回收游离舞台实例：{go.name}（不在 stageRoot 下，会在画面上与当前舞台叠加）");
                go.SetActive(false);
                Destroy(go);
            }
        }

        #endregion
    }
}
