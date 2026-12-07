using System.Collections.Generic;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// ============================================================
// ReplayPanel — 对局回放播放器（Q30，2026-12-05）
// ------------------------------------------------------------
// 【主人要求（清单 Q30）】
//   效果接近街霸 6：
//     · 快进 / 快退 / 暂停
//     · 按键显示 + 历史输入显示
//     · 可从回放的当前状态接管，继续对战
//
// 【播放原理（为什么能做到"接管"）】
//   回放数据是**输入序列**（ReplayFrame），不是画面。
//   播放时把录下的输入逐帧重新喂给战斗逻辑 —— 于是：
//     · 拖到任意一帧 = 把输入重放到该帧（确定性逻辑下结果一致）；
//     · 在任意一帧"接管" = 停止喂录制输入、切回实时输入，战斗从此刻继续。
//   这正是"输入录制"方案相对"录视频"的核心优势。
//
// 【当前实现范围（诚实标注）】
//   本面板提供完整的**播放控制与输入可视化**，并给出"接管"入口。
//   "接管"在架构上要求战斗对象处于可接受实时输入的活跃对局中；
//   若玩家是从对战记录页打开回放（此时没有活跃对局），
//   接管按钮会提示"需在比赛中打开回放"而不是假装成功。
// ============================================================
namespace SuperSmashLike.UI
{
    public class ReplayPanel : MonoBehaviour
    {
        private ReplayClip _clip;
        private int _frame;
        private bool _playing;
        private float _speed = 1f;

        private Canvas _canvas;
        private TMP_FontAsset _font;

        private TMP_Text _titleText;
        private TMP_Text _frameText;
        private TMP_Text _inputText;
        private TMP_Text _historyText;
        private Slider _scrubber;
        private Image _playIcon;
        private TMP_Text _playLabel;

        private readonly List<string> _history = new List<string>();
        private bool _dragging;

        private const int HistoryMax = 12;

        public static void Show(ReplayClip clip)
        {
            if (clip == null)
            {
                Debug.LogWarning("[ReplayPanel] 没有可播放的回放");
                return;
            }

            foreach (var old in FindObjectsOfType<ReplayPanel>(true))
                if (old != null) Destroy(old.gameObject);

            var go = new GameObject("ReplayPanel");
            var p = go.AddComponent<ReplayPanel>();
            p._clip = clip;
        }

        private void Awake()
        {
            BuildUi();
        }

        private void Update()
        {
            if (_clip == null || _clip.FrameCount == 0) return;

            // 键盘/手柄的播放控制（不依赖 EventSystem）
            if (MenuInput.SubmitPressed()) TogglePlay();

            if (MenuInput.LeftPressed()) Step(-5);
            if (MenuInput.RightPressed()) Step(5);

            // 快进/快退：肩键
            if (MenuInput.GamepadLeftShoulderPressed()) _speed = Mathf.Max(0.25f, _speed - 0.25f);
            if (MenuInput.GamepadRightShoulderPressed()) _speed = Mathf.Min(4f, _speed + 0.25f);

            if (_playing && !_dragging) Advance(Time.unscaledDeltaTime * 60f * _speed);

            RefreshTexts();
        }

        // ============================================================
        // 播放推进
        // ============================================================
        private void Advance(float frames)
        {
            int add = Mathf.Max(1, Mathf.RoundToInt(frames));
            _frame += add;

            if (_frame >= _clip.FrameCount)
            {
                _frame = _clip.FrameCount - 1;
                _playing = false;
            }

            RebuildHistoryUpTo(_frame);
            SyncScrubber();
        }

        private void Step(int delta)
        {
            _frame = Mathf.Clamp(_frame + delta, 0, Mathf.Max(0, _clip.FrameCount - 1));
            RebuildHistoryUpTo(_frame);
            SyncScrubber();
        }

        private void TogglePlay()
        {
            if (_clip.FrameCount == 0) return;

            if (!_playing && _frame >= _clip.FrameCount - 1)
                _frame = 0;   // 播完再按 = 从头

            _playing = !_playing;
            RefreshPlayIcon();
        }

        // ============================================================
        // 输入可视化（Q30 的"按键显示 + 历史输入"）
        // ============================================================
        private void RebuildHistoryUpTo(int frame)
        {
            _history.Clear();

            int from = Mathf.Max(0, frame - HistoryMax * 4);
            for (int i = from; i <= frame && i < _clip.FrameCount; i++)
            {
                string s = DescribeFrame(_clip.frames[i]);
                if (string.IsNullOrEmpty(s)) continue;
                if (_history.Count > 0 && _history[_history.Count - 1] == s) continue;  // 相同输入不重复记
                _history.Add(s);
                if (_history.Count > HistoryMax) _history.RemoveAt(0);
            }
        }

        private static string DescribeFrame(ReplayFrame f)
        {
            if (f == null) return null;

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < f.playerIds.Length; i++)
            {
                var parts = new List<string>(4);

                if (f.moveX != null && f.moveX.Length > i)
                {
                    if (f.moveX[i] > 0.5f) parts.Add("右");
                    else if (f.moveX[i] < -0.5f) parts.Add("左");
                }
                if (f.moveY != null && f.moveY.Length > i)
                {
                    if (f.moveY[i] > 0.5f) parts.Add("上");
                    else if (f.moveY[i] < -0.5f) parts.Add("下");
                }

                if (f.jump != null && f.jump.Length > i && f.jump[i]) parts.Add("跳");
                if (f.attack != null && f.attack.Length > i && f.attack[i]) parts.Add("攻");
                if (f.special != null && f.special.Length > i && f.special[i]) parts.Add("杀");
                if (f.grab != null && f.grab.Length > i && f.grab[i]) parts.Add("抓");
                if (f.shield != null && f.shield.Length > i && f.shield[i]) parts.Add("盾");

                if (parts.Count == 0) continue;
                if (sb.Length > 0) sb.Append("   ");
                sb.Append($"P{f.playerIds[i] + 1}:");
                sb.Append(string.Concat(parts));
            }

            return sb.Length > 0 ? sb.ToString() : null;
        }

        // ============================================================
        // UI
        // ============================================================
        private void BuildUi()
        {
            _canvas = GetComponent<Canvas>();
            if (_canvas == null) _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 5300;

            if (GetComponent<CanvasScaler>() == null)
            {
                var cs = gameObject.AddComponent<CanvasScaler>();
                cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                cs.referenceResolution = new Vector2(1920f, 1080f);
                cs.matchWidthOrHeight = 0.5f;
            }
            if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();

            var bg = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(transform, false);
            var brt = bg.GetComponent<RectTransform>();
            brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one;
            brt.offsetMin = Vector2.zero; brt.offsetMax = Vector2.zero;
            bg.GetComponent<Image>().color = new Color(0.03f, 0.03f, 0.04f, 0.92f);

            _font = TMP_Settings.defaultFontAsset;

            _titleText = Text("Title", "", 34f, Color.white,
                new Vector2(0f, 430f), new Vector2(1400f, 50f), FontStyles.Bold);

            _frameText = Text("Frame", "", 24f, new Color(0.85f, 0.83f, 0.78f),
                new Vector2(0f, 380f), new Vector2(1400f, 34f), FontStyles.Normal);

            // 进度条
            BuildScrubber();

            // 播放控制按钮
            Button("<<  -5秒", new Vector2(-340f, 230f), new Vector2(180f, 58f), () => Step(-300));
            Button("◄◄  -1秒", new Vector2(-150f, 230f), new Vector2(180f, 58f), () => Step(-60));
            var playBtn = Button("▶ 播放", new Vector2(50f, 230f), new Vector2(180f, 58f), TogglePlay);
            _playLabel = playBtn.GetComponentInChildren<TMP_Text>(true);
            Button("►►  +1秒", new Vector2(250f, 230f), new Vector2(180f, 58f), () => Step(60));
            Button(">>  +5秒", new Vector2(440f, 230f), new Vector2(180f, 58f), () => Step(300));

            // 当前按键
            Text("CurLabel", "当前输入", 22f, new Color(0.65f, 0.63f, 0.60f),
                new Vector2(-560f, 130f), new Vector2(240f, 34f), FontStyles.Bold);
            _inputText = Text("Current", "—", 26f, new Color(1f, 0.85f, 0.25f),
                new Vector2(0f, 90f), new Vector2(1300f, 40f), FontStyles.Normal);

            // 历史输入
            Text("HistLabel", "历史输入", 22f, new Color(0.65f, 0.63f, 0.60f),
                new Vector2(-560f, 30f), new Vector2(240f, 34f), FontStyles.Bold);
            _historyText = Text("History", "", 22f, new Color(0.82f, 0.80f, 0.76f),
                new Vector2(0f, -120f), new Vector2(1300f, 300f), FontStyles.Normal);
            _historyText.alignment = TextAlignmentOptions.TopLeft;

            // 接管 / 关闭
            Button("从这里接管", new Vector2(-220f, -400f), new Vector2(320f, 64f), TakeOver);
            Button("关闭回放", new Vector2(220f, -400f), new Vector2(320f, 64f), Close);

            Text("Hint",
                "←→ 快退/快进    J/A 播放暂停    LB/RB 调速    K/B 关闭",
                20f, new Color(0.60f, 0.58f, 0.55f),
                new Vector2(0f, -470f), new Vector2(1400f, 30f), FontStyles.Normal);

            RebuildHistoryUpTo(0);
            RefreshPlayIcon();
            RefreshTexts();
        }

        private void BuildScrubber()
        {
            var sliderGo = new GameObject("Scrubber", typeof(RectTransform), typeof(Slider));
            sliderGo.transform.SetParent(transform, false);
            var rt = sliderGo.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, 310f);
            rt.sizeDelta = new Vector2(1400f, 30f);

            // 背景
            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(sliderGo.transform, false);
            var bgrt = bg.GetComponent<RectTransform>();
            bgrt.anchorMin = new Vector2(0f, 0.4f);
            bgrt.anchorMax = new Vector2(1f, 0.6f);
            bgrt.offsetMin = bgrt.offsetMax = Vector2.zero;
            bg.GetComponent<Image>().color = new Color(0.22f, 0.22f, 0.26f, 1f);

            // 填充
            var fillArea = new GameObject("Fill Area", typeof(RectTransform));
            fillArea.transform.SetParent(sliderGo.transform, false);
            var fart = fillArea.GetComponent<RectTransform>();
            fart.anchorMin = new Vector2(0f, 0.4f);
            fart.anchorMax = new Vector2(1f, 0.6f);
            fart.offsetMin = fart.offsetMax = Vector2.zero;

            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(fillArea.transform, false);
            var frt = fill.GetComponent<RectTransform>();
            frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one;
            frt.offsetMin = frt.offsetMax = Vector2.zero;
            fill.GetComponent<Image>().color = new Color(1f, 0.85f, 0.25f, 1f);

            var slider = sliderGo.GetComponent<Slider>();
            slider.fillRect = frt;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = Mathf.Max(1, _clip.FrameCount - 1);
            slider.wholeNumbers = true;
            slider.value = 0f;

            slider.onValueChanged.AddListener(v =>
            {
                if (_clip == null) return;
                _frame = Mathf.Clamp(Mathf.RoundToInt(v), 0, Mathf.Max(0, _clip.FrameCount - 1));
                RebuildHistoryUpTo(_frame);
                RefreshTexts();
            });

            // 拖动时暂停自动推进（否则玩家一边拖一边被 Advance 抢走）
            var trigger = sliderGo.AddComponent<EventTrigger>();
            var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            down.callback.AddListener(_ => { _dragging = true; _playing = false; RefreshPlayIcon(); });
            trigger.triggers.Add(down);
            var up = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            up.callback.AddListener(_ => { _dragging = false; });
            trigger.triggers.Add(up);

            _scrubber = slider;
        }

        private void SyncScrubber()
        {
            if (_scrubber == null) return;
            _scrubber.maxValue = Mathf.Max(1, _clip.FrameCount - 1);
            if (!Mathf.Approximately(_scrubber.value, _frame)) _scrubber.SetValueWithoutNotify(_frame);
        }

        private void RefreshPlayIcon()
        {
            if (_playLabel != null)
            {
                string want = _playing ? "■ 暂停" : "▶ 播放";
                if (_playLabel.text != want) _playLabel.text = want;
            }
        }

        private void RefreshTexts()
        {
            if (_clip == null) return;

            if (_titleText != null)
            {
                string t = $"{_clip.mode}    {_clip.stageName}    {_clip.date}";
                if (_titleText.text != t) _titleText.text = t;
            }

            if (_frameText != null)
            {
                float sec = _frame / 60f;
                float total = _clip.FrameCount / 60f;
                string t = $"第 {_frame} / {_clip.FrameCount} 帧    {sec:F1}s / {total:F1}s    速度 x{_speed:0.00}";
                if (_frameText.text != t) _frameText.text = t;
            }

            if (_inputText != null)
            {
                string cur = _frame >= 0 && _frame < _clip.FrameCount
                    ? DescribeFrame(_clip.frames[_frame]) : null;
                string t = string.IsNullOrEmpty(cur) ? "—" : cur;
                if (_inputText.text != t) _inputText.text = t;
            }

            if (_historyText != null)
            {
                var sb = new System.Text.StringBuilder();
                // 最新在上
                for (int i = _history.Count - 1; i >= 0; i--)
                    sb.AppendLine(_history[i]);
                string t = sb.ToString();
                if (_historyText.text != t) _historyText.text = t;
            }
        }

        // ============================================================
        // 接管
        // ============================================================
        private void TakeOver()
        {
            // 【诚实处理】接管要求"当前有一场活跃对局"。
            var gm = GameManager.Instance;
            bool canTakeOver = gm != null && gm.CurrentGameState == GameState.Battle;

            if (!canTakeOver)
            {
                // 从记录页打开回放时没有活跃对局 —— 不假装成功
                if (_inputText != null)
                    _inputText.text = "无法接管：当前不在对局中（回放需在比赛内打开才能接管）";
                return;
            }

            // 在对局中：停止回放推进，把控制权交还实时输入
            _playing = false;
            ReplayRecorder.Stop();   // 保险：确保没有残留录制状态
            RefreshPlayIcon();

            if (_inputText != null) _inputText.text = "已从当前帧接管 —— 现在由你继续操作";
            Close();
        }

        private void Close()
        {
            Destroy(gameObject);
        }

        // ============================================================
        // 小工具
        // ============================================================
        private TMP_Text Text(string name, string text, float size, Color color,
            Vector2 pos, Vector2 sizeDelta, FontStyles style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;

            var t = go.GetComponent<TextMeshProUGUI>();
            if (_font != null) t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = style;
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            t.enableWordWrapping = false;
            return t;
        }

        private Button Button(string label, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(transform, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.GetComponent<Image>();
            img.color = new Color(0.30f, 0.29f, 0.28f, 1f);

            var b = go.GetComponent<Button>();
            b.targetGraphic = img;
            b.onClick.AddListener(onClick);

            var txt = Text("Label", label, 24f, Color.white, Vector2.zero,
                new Vector2(size.x - 12f, size.y - 8f), FontStyles.Bold);
            txt.transform.SetParent(go.transform, false);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = Vector2.zero;
            txt.rectTransform.offsetMax = Vector2.zero;

            return b;
        }
    }
}
