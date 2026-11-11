using System.Collections.Generic;
using System.Text;
using SuperSmashLike.Combat;
using SuperSmashLike.Core;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// TestArenaRuntime — 测试场的运行时控制与 HUD
// ------------------------------------------------------------
// 【做什么】
//   1. 热键实时切换双方角色（不需要进菜单）
//   2. 开关 AI
//   3. 开关判定框可视化（Game 视图里能直接看到框什么时候开、多大、在哪）
//   4. 显示双方当前状态 / 招式 / 活跃框数，方便调攻击范围
//
// 【热键】
//   F1 / F2      切换 P1 / P2 角色（循环六角色）
//   F3           开关 P2 的 AI
//   F4           开关判定框可视化
//   F5           慢动作（0.25x）—— 看判定帧用
//   F6           重置（双方回出生点、清伤害）
//   F7           显示/隐藏 HUD
// ============================================================
public class TestArenaRuntime : MonoBehaviour
{
    [Header("场景引用（由向导自动填）")]
    public GameObject playerOne;
    public GameObject playerTwo;
    public string[] characterNames;

    [Header("运行时状态")]
    public bool aiEnabled = true;
    public bool showHitboxes = true;
    public bool showHud = true;
    public float timeScale = 1f;

    private int _p1Index;
    private int _p2Index = 2;
    private Text _hudText;
    private Canvas _canvas;
    private readonly List<HitboxDebugDrawer> _drawers = new List<HitboxDebugDrawer>();

    private static readonly string[] DefaultNames = { "Archer", "Barbarian", "Knight", "Mage", "Paladin", "Rogue" };

    private void Start()
    {
        if (characterNames == null || characterNames.Length == 0)
            characterNames = DefaultNames;

        _p1Index = IndexOf(playerOne);
        _p2Index = IndexOf(playerTwo);

        BuildHud();
        SyncAll();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F1)) { _p1Index = (_p1Index + 1) % characterNames.Length; SwapCharacter(ref playerOne, _p1Index); }
        if (Input.GetKeyDown(KeyCode.F2)) { _p2Index = (_p2Index + 1) % characterNames.Length; SwapCharacter(ref playerTwo, _p2Index); }
        if (Input.GetKeyDown(KeyCode.F3)) { aiEnabled = !aiEnabled; SyncAll(); }
        if (Input.GetKeyDown(KeyCode.F4)) { showHitboxes = !showHitboxes; SyncHitboxDrawers(); }
        if (Input.GetKeyDown(KeyCode.F5))
        {
            timeScale = timeScale >= 1f ? 0.25f : 1f;
            Time.timeScale = timeScale;
        }
        if (Input.GetKeyDown(KeyCode.F6)) ResetPositions();
        if (Input.GetKeyDown(KeyCode.F7)) { showHud = !showHud; if (_canvas != null) _canvas.enabled = showHud; }

        UpdateHud();
    }

    private int IndexOf(GameObject go)
    {
        if (go == null) return 0;
        for (int i = 0; i < characterNames.Length; i++)
            if (go.name.Contains(characterNames[i])) return i;
        return 0;
    }

    // 【做什么】把玩家槽位的角色整体换掉，保留位置与朝向
    // 【为什么】不走菜单选人，直接 Destroy + Instantiate 最快，切完立刻能打
    private void SwapCharacter(ref GameObject slot, int index)
    {
        string charName = characterNames[Mathf.Clamp(index, 0, characterNames.Length - 1)];
        string path = $"Assets/_Game/Prefabs/Fighters/Fighter_{charName}.prefab";
        GameObject prefab = null;
#if UNITY_EDITOR
        prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
#endif
        if (prefab == null)
        {
            Debug.LogWarning($"[TestArena] 找不到 {path}");
            return;
        }

        Vector3 pos = slot != null ? slot.transform.position : Vector3.zero;
        bool facing = true;
        if (slot != null)
        {
            var fcOld = slot.GetComponent<FighterController>();
            if (fcOld != null) facing = fcOld.isFacingRight;
            Destroy(slot);
        }

        var go = Instantiate(prefab, pos, Quaternion.identity);
        go.name = $"Test_{charName}";
        var fc = go.GetComponent<FighterController>();
        if (fc != null) fc.SetFacing(facing);
        slot = go;

        SyncAll();
        AttachDrawer(go);
    }

    private void ResetPositions()
    {
        if (playerOne != null) playerOne.GetComponent<FighterController>()?.ResetToSpawn(new Vector3(-3f, 1.5f, 0f));
        if (playerTwo != null) playerTwo.GetComponent<FighterController>()?.ResetToSpawn(new Vector3(3f, 1.5f, 0f));
    }

    private void SyncAll()
    {
        foreach (var fc in FindObjectsOfType<FighterController>())
        {
            bool isP1 = playerOne != null && fc.gameObject == playerOne;
            var ai = fc.GetComponent<CPUPlayer>();
            if (ai != null)
            {
                // P1 永远人类控制；P2 看开关
                ai.enabled = aiEnabled && !isP1;
                ai.SetAiFrozen(!(aiEnabled && !isP1));
            }
        }
        SyncHitboxDrawers();
        AttachDrawer(playerOne);
        AttachDrawer(playerTwo);
    }

    private void SyncHitboxDrawers()
    {
        foreach (var d in _drawers) if (d != null) d.drawEnabled = showHitboxes;
        foreach (var d in FindObjectsOfType<HitboxDebugDrawer>()) d.drawEnabled = showHitboxes;
    }

    private void AttachDrawer(GameObject go)
    {
        if (go == null) return;
        var d = go.GetComponent<HitboxDebugDrawer>();
        if (d == null) d = go.AddComponent<HitboxDebugDrawer>();
        d.drawEnabled = showHitboxes;
        if (!_drawers.Contains(d)) _drawers.Add(d);
    }

    // ===== HUD =====
    private void BuildHud()
    {
        var canvasGo = new GameObject("TestArenaCanvas");
        _canvas = canvasGo.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasGo.AddComponent<CanvasScaler>();
        canvasGo.AddComponent<GraphicRaycaster>();
        _canvas.enabled = showHud;

        var textGo = new GameObject("Hint");
        textGo.transform.SetParent(canvasGo.transform, false);
        _hudText = textGo.AddComponent<Text>();
        _hudText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        _hudText.fontSize = 16;
        _hudText.color = new Color(1f, 0.92f, 0.7f);
        _hudText.alignment = TextAnchor.UpperLeft;
        _hudText.horizontalOverflow = HorizontalWrapMode.Overflow;
        var rt = _hudText.rectTransform;
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(16f, -16f);
        rt.sizeDelta = new Vector2(900f, 400f);
    }

    private void UpdateHud()
    {
        if (_hudText == null || !showHud) return;
        var sb = new StringBuilder();
        sb.AppendLine("=== 角色与技能测试场 ===");
        sb.AppendLine($"P1: {NameOf(playerOne)}   P2: {NameOf(playerTwo)}");
        sb.AppendLine($"AI: {(aiEnabled ? "ON" : "OFF")}   判定框: {(showHitboxes ? "ON" : "OFF")}   速度: {timeScale:0.##}x");
        sb.AppendLine("F1/F2 换角色  F3 AI  F4 判定框  F5 慢动作  F6 重置  F7 HUD");
        sb.AppendLine("---");
        AppendFighterLine(sb, "P1", playerOne);
        AppendFighterLine(sb, "P2", playerTwo);
        _hudText.text = sb.ToString();
    }

    private static string NameOf(GameObject go)
    {
        if (go == null) return "<none>";
        var fc = go.GetComponent<FighterController>();
        return fc != null && fc.fighterData != null ? fc.fighterData.fighterName : go.name;
    }

    private static void AppendFighterLine(StringBuilder sb, string tag, GameObject go)
    {
        if (go == null) { sb.AppendLine($"{tag}: <none>"); return; }
        var fc = go.GetComponent<FighterController>();
        if (fc == null) { sb.AppendLine($"{tag}: 无 FighterController"); return; }

        string cur = "idle";
        if (fc.attackData != null) cur = fc.attackData.attackName;
        else if (fc.grabTarget != null) cur = "grab(已抓)";

        var hbs = go.GetComponentsInChildren<Hitbox>(true);
        int activeCount = 0;
        foreach (var hb in hbs) if (hb.IsActive) activeCount++;

        sb.AppendLine($"{tag}: state={fc.StateMachine.CurrentState} 招式={cur} 伤害={fc.CurrentDamage:0.#}% 活跃框={activeCount}");
    }
}
