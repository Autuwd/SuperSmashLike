using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// ============================================================
// TitlePanel — 标题面板
// 职责：标题界面的"开始"按钮 → 切到选人阶段
// 架构位置：UI 层
// 依赖：GameManager（切状态）
// ============================================================
namespace SuperSmashLike.UI
{
    public class TitlePanel : MonoBehaviour
    {
        #region 1. Inspector 配置

        [SerializeField] private Button startButton;   // Inspector 拖入 StartBtn
        [SerializeField] private Button trainingButton; // Inspector 拖入 TrainingBtn

        [Header("Navigation")]
        [Tooltip("选中按钮的黄色高亮（与其它菜单一致）")]
        [SerializeField] private Color selectionColor = new Color(1f, 0.85f, 0.2f, 1f);

        #endregion

        #region 2. 运行时

        private Button[] _navButtons;
        private int _navIndex;
        private float _navNextTime;

        #endregion

        #region 3. Unity 生命周期

        private void Start()
        {
            if (startButton == null)
            {
                if (SmashDebug.IsOn(DebugChannel.UI))
                    SmashDebug.LogWarn(DebugChannel.UI, "startButton 未拖入 Inspector，标题界面无法开始游戏");
                return;
            }

            // 点击 → 进入选人阶段
            startButton.onClick.AddListener(() =>
            {
                GameManager.Instance?.CancelTrainingRequest();
                GameManager.Instance?.SwitchState(GameState.CharacterSelect);
            });

            if (trainingButton != null)
            {
                // 训练：走「选人 → 选图 → 训练」流程
                trainingButton.onClick.AddListener(() =>
                    GameManager.Instance?.RequestTraining());
            }
        }

        private void OnEnable()
        {
            _navButtons = null;
            BuildNav();
            _navIndex = 0;
            if (_navButtons.Length > 0)
                SelectNav(0);
        }

        private void Update()
        {
            // 对战记录面板打开时，标题菜单不消费输入
            if (MatchHistoryPanel.BlocksInput) return;

            // 【M11】任一赛事/模式面板打开时同理
            if (CompetitionPanelBase.BlocksInput) return;

            // 标题界面：按任意确认键/手柄开始，支持方向键选中按钮
            if (GameManager.Instance != null &&
                GameManager.Instance.CurrentGameState != GameState.Title)
                return;

            // T：进入训练流程（选人 → 选图 → 训练）
            // 【Q15】键盘 T / 手柄 Y(North) —— 给纯手柄玩家一个进入训练的入口（键位一一对应）。
            if (MenuInput.Down(KeyCode.T, Key.T) || MenuInput.GamepadButtonNorthPressed())
            {
                GameManager.Instance?.RequestTraining();
                return;
            }

            // 导航按钮列表（开始 / 训练）
            if (_navButtons == null) BuildNav();
            if (_navButtons.Length == 0) return;

            // 【M11-3】统一走全局导航：上下左右按视觉位置移动
            var action = UINavigator.Poll();

            switch (action)
            {
                case NavAction.Submit:
                    var b = _navButtons[_navIndex];
                    if (b != null && b.interactable) b.onClick.Invoke();
                    return;

                case NavAction.Up:
                case NavAction.Down:
                case NavAction.Left:
                case NavAction.Right:
                {
                    var list = new System.Collections.Generic.List<Selectable>(_navButtons);
                    var next = MenuLayoutNavigation.FindNext(list, _navButtons[_navIndex],
                        UINavigator.HorizontalDir(action), UINavigator.VerticalDir(action));
                    if (next == null) return;

                    int idx = list.IndexOf(next);
                    if (idx >= 0) { _navIndex = idx; SelectNav(idx); }
                    return;
                }

                default:
                    return;
            }
        }

        private void BuildNav()
        {
            var list = new System.Collections.Generic.List<Button>(2);
            if (startButton != null) list.Add(startButton);
            if (trainingButton != null) list.Add(trainingButton);
            _navButtons = list.ToArray();

            for (int i = 0; i < _navButtons.Length; i++)
            {
                var b = _navButtons[i];
                if (b == null) continue;

                // 与其它菜单一致：关闭 UGUI 自动导航 + 黄色选中高亮
                var nav = b.navigation;
                nav.mode = Navigation.Mode.None;
                b.navigation = nav;

                b.transition = Selectable.Transition.ColorTint;
                var cb = b.colors;
                cb.normalColor = Color.white;
                cb.selectedColor = selectionColor;
                cb.highlightedColor = selectionColor;
                cb.pressedColor = selectionColor * 0.8f;
                cb.colorMultiplier = 1f;
                cb.fadeDuration = 0.05f;
                b.colors = cb;
            }
        }

        // 选中：交给 EventSystem + Button 的黄色 selectedColor（与其它菜单一致）
        private void SelectNav(int i)
        {
            if (_navButtons == null || i < 0 || i >= _navButtons.Length) return;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(_navButtons[i].gameObject);
            else if (_navButtons[i] != null) _navButtons[i].Select();
        }

        #endregion
    }
}
