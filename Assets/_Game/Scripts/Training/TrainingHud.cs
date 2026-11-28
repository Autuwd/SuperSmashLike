using SuperSmashLike.Core;
using TMPro;
using UnityEngine;

namespace SuperSmashLike.Training
{
    public class TrainingHud : MonoBehaviour
    {
        [Header("UI")]
        public TextMeshProUGUI p1DamageText;
        public TextMeshProUGUI p2DamageText;
        public TextMeshProUGUI comboText;
        public TextMeshProUGUI hintText;

        private FighterController p1;
        private FighterController p2;

        [Header("Damage Popup")]
        [Tooltip("伤害飘字颜色")]
        public Color popupColor = new Color(1f, 0.85f, 0.2f, 1f);

        private Canvas _canvas;
        private TMP_FontAsset _popupFont;

        private void Start()
        {
            _canvas = GetComponentInParent<Canvas>();
            _popupFont = hintText != null ? hintText.font : null;

            if (comboText != null)
                comboText.text = "Combo: 0";
            if (hintText != null)
                hintText.text = "Esc 菜单   R 重置   T CPU   I 无敌   H HUD   F 摆位（帧数据/慢动作见菜单）";

            // 【M18-B3】按键显示条：挂在同一 Canvas 下，由 HUD 开关一起隐藏。
            //   【为什么在这里自建而不是让向导摆】它是纯运行时 UI（16 个格子全靠代码生成），
            //   摆进场景只会让预制体更难维护；挂到 HUD 根节点下即可随 HUD 一起显隐。
            EnsureInputDisplay();
        }

        /// <summary>【M18-B3】确保输入显示条存在（幂等）。</summary>
        private void EnsureInputDisplay()
        {
            if (GetComponentInChildren<TrainingInputDisplay>(true) != null) return;

            var parent = transform as RectTransform;
            if (parent == null) return;

            var go = new GameObject("TrainingInputDisplay", typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 44f);
            rt.sizeDelta = new Vector2(420f, 66f);

            go.AddComponent<TrainingInputDisplay>();
        }

        // 【做什么】每次激活时重新绑定斗士引用与受击事件
        // 【为什么用 OnEnable 而不是 Start】训练重进（退出→再进）时斗士会销毁重建，
        //   Start 只跑一次会留下死引用；HUD 根每次激活都重新绑定，
        //   H 键开关 HUD 也走同一路径，订阅/解绑成对，不会重复订阅
        private void OnEnable()
        {
            UnbindFighters();   // 防御：先清旧订阅，避免重复订阅导致伤害飘字/文本异常
            BindFighters();
        }

        private void OnDisable()
        {
            UnbindFighters();
        }

        private void BindFighters()
        {
            foreach (var f in FindObjectsOfType<FighterController>())
            {
                if (f.playerID == 0) p1 = f;
                if (f.playerID == 1) p2 = f;
            }

            if (p1 != null)
                p1.OnDamaged += OnP1Damaged;
            if (p2 != null)
                p2.OnDamaged += OnP2Damaged;
        }

        private void UnbindFighters()
        {
            if (p1 != null)
                p1.OnDamaged -= OnP1Damaged;
            if (p2 != null)
                p2.OnDamaged -= OnP2Damaged;
            p1 = null;
            p2 = null;
        }

        private void OnP1Damaged(float dmg, FighterController attacker)
        {
            if (p1 != null && p1DamageText != null)
                p1DamageText.text = $"P1: {p1.CurrentDamage:F1}%";
            SpawnPopup(p1, dmg, attacker);
            UpdateCombo();
        }

        private void OnP2Damaged(float dmg, FighterController attacker)
        {
            if (p2 != null && p2DamageText != null)
                p2DamageText.text = $"P2: {p2.CurrentDamage:F1}%";
            SpawnPopup(p2, dmg, attacker);
            UpdateCombo();
        }

        // 【做什么】在受击者头顶生成伤害飘字
        // 【注意】仅真实命中才飘字：attacker 非空（排除 ResetToSpawn 时 attacker=null 的自伤广播）
        private void SpawnPopup(FighterController victim, float dmg, FighterController attacker)
        {
            if (attacker == null || dmg <= 0f) return;
            if (_canvas == null) _canvas = GetComponentInParent<Canvas>();
            if (_canvas == null) return;
            DamagePopup.Spawn(_canvas, victim, dmg, _popupFont, popupColor);
        }

        private void UpdateCombo()
        {
            if (comboText == null) return;
            int c = 0;
            if (p1 != null) c = Mathf.Max(c, p1.comboStep);
            if (p2 != null) c = Mathf.Max(c, p2.comboStep);
            comboText.text = $"Combo: {c}";
        }

        private void Update()
        {
            // 【自愈】引用失效（斗士被未经根激活切换的重建替换）→ 重新绑定
            if (p1 == null || p2 == null)
            {
                UnbindFighters();
                BindFighters();
            }

            if (p1 != null && p1DamageText != null)
                p1DamageText.text = $"P1: {p1.CurrentDamage:F1}%";
            if (p2 != null && p2DamageText != null)
                p2DamageText.text = $"P2: {p2.CurrentDamage:F1}%";
            UpdateCombo();
        }
    }
}