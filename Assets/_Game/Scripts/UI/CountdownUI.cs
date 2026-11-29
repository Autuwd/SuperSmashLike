using TMPro;
using UnityEngine;

public class CountdownUI : MonoBehaviour
{
    [SerializeField] private TMP_Text label;
    [SerializeField] private float bigScale = 3.5f;     // 数字起始放大倍数
    [SerializeField] private float normalScale = 1f;

    private GameObject _bannerGo;   // M9-D1：GAME! 横幅独立节点，避免复用顶部倒计时文本

    private void Awake()
    {
        if (label == null) label = GetComponent<TMP_Text>();
        if (label == null) label = GetComponentInChildren<TMP_Text>(true);   // 文本在子物体也能找到
        if (label == null) Debug.LogError("[CountdownUI] 找不到 label（TMP_Text）");
    }

    // 【做什么】立即隐藏倒计时（离开对局 / 被中断时调用）
    public void Hide()
    {
        DestroyBanner();
        if (label == null) return;
        label.text = "";
        label.transform.localScale = Vector3.one;
        label.rectTransform.anchoredPosition = Vector2.zero;
        label.color = Color.white;
    }

    private void DestroyBanner()
    {
        if (_bannerGo != null)
        {
            Object.Destroy(_bannerGo);
            _bannerGo = null;
        }
    }

    // 【做什么】播放 from→1 的数字 + FIGHT!
    public System.Collections.IEnumerator Play(int from, float stepTime, float fightHold)
    {
        // 【M24·防御】label 为 null 时直接结束，而不是抛 NRE。
        //   【为什么必须加】协程里抛异常会让协程永久中止，但外层保存的 Coroutine 句柄
        //   仍然非空 —— 于是 MatchManager 看起来"协程还在跑"，实际上早就死了：
        //   IsMatchActive 永远为 false、比赛永不开始。实测表现就是"重开后还是上一局"。
        if (label == null)
        {
            Debug.LogWarning("[CountdownUI] label 为空，跳过倒计时（比赛直接开始）");
            yield break;
        }

        for (int n = from; n >= 1; n--)
            yield return PlayNumber(n.ToString(), stepTime);

        yield return PlayFight(fightHold);

        label.text = "";
        label.transform.localScale = Vector3.one;
        label.rectTransform.anchoredPosition = Vector2.zero;
    }

    // 【做什么】M9-D1：比赛结束的 GAME! 横幅（不受 Time.timeScale 影响）
    public System.Collections.IEnumerator PlayGameBanner(float dur)
    {
        if (label == null) yield break;

        DestroyBanner();

        // 独立节点：倒计时文本在顶部，GAME! 必须居中，不能复用同一个 RectTransform
        _bannerGo = new GameObject("GameBanner", typeof(RectTransform), typeof(TextMeshProUGUI));
        _bannerGo.transform.SetParent(label.transform.parent, false);
        _bannerGo.transform.SetAsLastSibling();

        var banner = _bannerGo.GetComponent<TextMeshProUGUI>();
        banner.font = label.font;
        banner.fontSharedMaterial = label.fontSharedMaterial;
        banner.fontSize = label.fontSize;
        banner.fontStyle = label.fontStyle;
        banner.alignment = TextAlignmentOptions.Center;
        banner.text = "GAME!";
        banner.color = new Color(1f, 0.32f, 0.18f);   // 红橙
        banner.raycastTarget = false;
        banner.enableWordWrapping = false;
        banner.overflowMode = TextOverflowModes.Overflow;

        var rt = banner.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(1200f, 300f);
        rt.localScale = Vector3.one;

        float t = 0f;
        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / dur);

            // 0→1 快速放大，随后缓落；末段轻微淡出
            float pop = k < 0.18f
                ? Mathf.Lerp(0.4f, 1.15f, k / 0.18f)
                : Mathf.Lerp(1.15f, 1f, (k - 0.18f) / 0.82f);
            float shake = (1f - k) * 0.18f;
            Vector2 off = new Vector2(Mathf.Sin(Time.unscaledTime * 62f),
                                      Mathf.Cos(Time.unscaledTime * 74f)) * shake;

            banner.transform.localScale = Vector3.one * pop;
            banner.rectTransform.anchoredPosition = off;

            Color c = banner.color;
            c.a = Mathf.Clamp01((dur - t) / 0.25f);   // 最后 0.25s 淡出
            banner.color = c;
            yield return null;
        }

        DestroyBanner();
    }

    // 数字：由大到小收缩，进入瞬间抖动（衰减）
    private System.Collections.IEnumerator PlayNumber(string text, float dur)
    {
        label.text = text;
        label.color = Color.white;
        float t = 0f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);

            float scale = Mathf.Lerp(bigScale, normalScale, Mathf.SmoothStep(0f, 1f, k)); // 大→小
            float shake = (1f - k) * 0.12f;                                                // 抖动衰减
            Vector2 off = new Vector2(Mathf.Sin(Time.time * 55f), Mathf.Cos(Time.time * 63f)) * shake;

            label.transform.localScale = Vector3.one * scale;
            label.rectTransform.anchoredPosition = off;
            yield return null;
        }
    }

    // FIGHT!：小→大→回落 pop + 强震动（打击感）
    private System.Collections.IEnumerator PlayFight(float dur)
    {
        label.text = "FIGHT!";
        label.color = new Color(1f, 0.85f, 0.2f);   // 亮黄
        float t = 0f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);

            float pop = 1f + 0.5f * Mathf.Sin(k * Mathf.PI);   // 冲到 1.5 再回落
            float shake = (1f - k) * 0.3f;                     // 比数字更猛
            Vector2 off = new Vector2(Mathf.Sin(Time.time * 70f), Mathf.Cos(Time.time * 80f)) * shake;

            label.transform.localScale = Vector3.one * pop;
            label.rectTransform.anchoredPosition = off;
            yield return null;
        }
        label.color = Color.white;
    }
}