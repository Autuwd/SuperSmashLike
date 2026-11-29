using System;
using System.Collections.Generic;
using SuperSmashLike.Competition;
using SuperSmashLike.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ============================================================
// StoryPanel — 剧情演出面板（CG 阶段 + 对话框阶段）
// 职责：
//   1. 全屏播放一段剧情：先出 CG（带镜头缓推 + 章节标题 + 旁白），再逐行播对话
//   2. 对话支持打字机效果、说话人名牌、左右头像
//   3. 键盘 / 手柄驱动：J/回车 推进，K/Esc 整段跳过
// 架构位置：UI 层（继承 CompetitionPanelBase，复用独占页 + 输入屏蔽 + 主题取色）
//
// 【为什么继承 CompetitionPanelBase 而不是自己搭 Canvas】
//   冒险模式的"开始闯关 → 路线图 → 战斗"全程都是赛事独占页。
//   剧情插在中间，必须同样满足：① 全屏盖住主菜单；② 打开期间主菜单不抢输入
//   （TitlePanel / MainMenuPanel 的 Update 都看 CompetitionPanelBase.BlocksInput）。
//   自己搭 Canvas 会漏掉这两点，表现为"剧情页在演、主菜单同时吃按键"。
//
// 【两阶段设计的原因】
//   CG 阶段是"看画面"，对话阶段是"读台词"，两者节奏不同：
//   CG 自动停留（可按 J 提前过），对话必须玩家确认才前进。
// ============================================================
namespace SuperSmashLike.UI
{
    public class StoryPanel : CompetitionPanelBase
    {
        private enum Phase { Cg, Lines, Done }

        // ---------------- 静态入参（沿用 RouteMapPanel 的 Show 模式） ----------------

        private static List<StoryBeat> s_beats;
        private static Action s_onDone;

        /// <summary>
        /// 播放一组剧情段落；全部播完（或被跳过）后回调 onDone。
        /// 【注意】同一时刻只有一个剧情面板：旧的会被 ClaimInstance 顶掉。
        /// </summary>
        public static StoryPanel Play(List<StoryBeat> beats, Action onDone = null)
        {
            if (beats == null || beats.Count == 0) { onDone?.Invoke(); return null; }

            s_beats = beats;
            s_onDone = onDone;

            var go = new GameObject("StoryPanel");
            var p = go.AddComponent<StoryPanel>();
            return p;
        }

        public static StoryPanel Play(StoryBeat beat, Action onDone = null)
        {
            if (beat == null) { onDone?.Invoke(); return null; }
            return Play(new List<StoryBeat> { beat }, onDone);
        }

        protected override string PanelTitle => "剧情";

        // ---------------- 运行时状态 ----------------

        private int _beatIdx;
        private StoryBeat _beat;

        private Phase _phase = Phase.Cg;
        private float _phaseAt;

        private int _lineIdx = -1;
        private float _reveal;          // 已显示字符数（浮点，便于匀速增长）
        private TMP_Text _lineText;
        private int _lineLen;

        private bool _finished;

        private const float CharsPerSecond = 34f;
        private const float InputGuard = 0.14f;

        // ---------------- 视觉部件 ----------------

        private Image _cgImage;
        private RectTransform _cgHolder;
        private Image _topBar;
        private Image _bottomBar;
        private TMP_Text _stageLabel;
        private TMP_Text _captionText;
        private TMP_Text _continueHint;

        private RectTransform _dialogBox;
        private RectTransform _portraitFrame;  // 头像框（左右位置随说话人切换）
        private Image _portraitImage;
        private TMP_Text _portraitFallback;   // 无立绘时画"姓名首字"
        private TMP_Text _speakerText;
        private RectTransform _namePlate;
        private TMP_Text _nextMark;

        // 【M23·玩家说话人】玩家名牌用蓝青，和 NPC 的金色名牌区分开。
        // 【为什么不用同一套金】金色是"这个世界的权威"（仲裁官 / 铁匠），
        //   玩家在故事里是外来的挑战者，用一抹冷色反而更跳。
        private static readonly Color PlayerAccent = new Color(0.42f, 0.72f, 0.86f, 1f);

        private float _openedAtReal;

        // ==================================================================
        // 构建
        // ==================================================================

        // 【重点·为什么要在 base.Awake() 之后再把颜色写一遍】
        //   CompetitionPanelBase.Awake 的顺序是 BuildSkeleton → BuildContent → SettleSkinOnce。
        //   SettleSkinOnce 里的 UISkinApplier 会把**整页的 Image 都重新染一遍**
        //   （深色块被"暖化"成木纹色、亮块被套金框），实测把我们刻意做的两层吃掉了：
        //     · CgBlack（纯黑过场底）被染成褐色 → CG 淡入时看到的不是黑场
        //     · NamePlate（金色名牌条）被染成灰褐 → 说话人条发灰、和正文糊在一起
        //   因此本面板在皮肤落定后重新主张自己的配色，只覆盖这几处，其余保持主题风格。
        protected override void Awake()
        {
            base.Awake();
            ReassertOwnColors();
        }

        private void ReassertOwnColors()
        {
            // 过场黑场底：必须是真的黑，否则 CG 淡入时露出的是一层木纹色
            var black = PanelRoot != null ? PanelRoot.Find("CgBlack") : null;
            if (black != null)
            {
                var bi = black.GetComponent<Image>();
                if (bi != null)
                {
                    bi.sprite = null;
                    bi.type = Image.Type.Simple;
                    bi.color = new Color(0.015f, 0.012f, 0.008f, 1f);
                }
            }

            // 对话框：深色半透明（皮肤会给它套金框并把底提亮）
            if (_dialogBox != null)
            {
                var di = _dialogBox.GetComponent<Image>();
                if (di != null)
                {
                    di.color = new Color(0.055f, 0.042f, 0.030f, 0.94f);
                    // 框保留（它是美术），只是不许改底色
                    if (di.sprite != null) di.type = Image.Type.Sliced;
                }
            }

            // 名牌：实心金条（这是身份标识，必须是主题的强调金，不能变灰）
            if (_namePlate != null)
            {
                var ni = _namePlate.GetComponent<Image>();
                if (ni != null)
                {
                    ni.sprite = null;
                    ni.type = Image.Type.Simple;
                    ni.color = Accent;
                }
            }
            if (_speakerText != null)
                _speakerText.color = new Color(0.118f, 0.086f, 0.043f, 1f);

            // 头像底框：深色内衬（否则头像透明区域会透出对话框底色，看着像"浮"着）
            var pf = _dialogBox != null ? _dialogBox.Find("PortraitFrame") : null;
            if (pf != null)
            {
                var pi = pf.GetComponent<Image>();
                if (pi != null && pi.sprite == null)
                    pi.color = new Color(0.098f, 0.075f, 0.055f, 1f);
            }

            // 正文与旁白文字：必须是米白（皮肤会按背景亮度把正文翻成别的颜色）
            if (_lineText != null) _lineText.color = TextMain;
            if (_captionText != null) _captionText.color = TextMain;
            if (_stageLabel != null) _stageLabel.color = TextDim;
        }

        protected override void BuildContent()
        {
            _beat = (s_beats != null && s_beats.Count > 0) ? s_beats[0] : null;
            _beatIdx = 0;

            // 章节标题复用骨架里的 TitleText，位置下移到大黑边之下
            if (TitleText != null)
            {
                TitleText.rectTransform.anchoredPosition = new Vector2(0f, 392f);
                TitleText.text = _beat != null ? _beat.chapter : "";
                TitleText.fontSize = 46f;
                TitleText.color = Accent;
                UISkin.ApplyOutline(TitleText, 1.6f);
            }

            // 演出进度提示（提示条文案统一改成本面板语义）
            if (HintText != null)
            {
                HintText.text = "J / 回车 继续        K / Esc 跳过本段";
                HintText.rectTransform.anchoredPosition = new Vector2(0f, -500f);
            }

            BuildLetterbox();
            BuildCgLayer();
            BuildStageLabel();
            BuildDialogBox();

            // CG 字幕与"继续"提示
            _captionText = CreateText(PanelRoot, "Caption", "", 26f, TextMain,
                new Vector2(0f, -352f), new Vector2(1500f, 40f), FontStyles.Normal);
            _captionText.enableWordWrapping = false;

            _continueHint = CreateText(PanelRoot, "CgNext", "▼  J / 回车 进入对话", 22f, Accent,
                new Vector2(0f, -404f), new Vector2(700f, 32f), FontStyles.Bold);

            _openedAtReal = Time.unscaledTime;

            EnterCg();
        }

        // 上下黑边：把画面变成"过场 CG"的宽银幕比例
        private void BuildLetterbox()
        {
            _topBar = CreateImage(PanelRoot, "BarTop", new Color(0.02f, 0.015f, 0.01f, 0.94f));
            var tr = _topBar.rectTransform;
            tr.anchorMin = new Vector2(0f, 1f);
            tr.anchorMax = new Vector2(1f, 1f);
            tr.pivot = new Vector2(0.5f, 1f);
            tr.offsetMin = new Vector2(0f, -82f);
            tr.offsetMax = Vector2.zero;
            _topBar.raycastTarget = false;

            _bottomBar = CreateImage(PanelRoot, "BarBottom", new Color(0.02f, 0.015f, 0.01f, 0.94f));
            var br = _bottomBar.rectTransform;
            br.anchorMin = new Vector2(0f, 0f);
            br.anchorMax = new Vector2(1f, 0f);
            br.pivot = new Vector2(0.5f, 0f);
            br.offsetMin = Vector2.zero;
            br.offsetMax = new Vector2(0f, 82f);
            _bottomBar.raycastTarget = false;
        }

        private void BuildCgLayer()
        {
            // 黑场底：CG 淡入时从纯黑起，而不是从菜单美术底起（更像过场）
            // 【注意】这层要先建、再把它压到最底：BuildSkeleton 已经建了 Bg / Title / 全屏 Frame，
            //   新加的子物体默认排最后（会被先画 = 盖在上面）。所以下面统一 SetSiblingIndex 归位。
            var black = CreateImage(PanelRoot, "CgBlack", new Color(0.02f, 0.015f, 0.01f, 1f));
            StretchRect(black.rectTransform);
            black.raycastTarget = false;
            black.rectTransform.SetSiblingIndex(0);

            // 载体：单独一层，镜头缓推只缩放它，不影响 UI 文字
            var holder = new GameObject("CgHolder", typeof(RectTransform), typeof(Image));
            holder.transform.SetParent(PanelRoot, false);
            _cgHolder = holder.GetComponent<RectTransform>();
            StretchRect(_cgHolder);
            _cgHolder.SetSiblingIndex(1);

            _cgImage = holder.GetComponent<Image>();
            _cgImage.sprite = StoryCatalog.ResolveCg(_beat);
            _cgImage.type = Image.Type.Simple;
            _cgImage.preserveAspect = false;
            _cgImage.raycastTarget = false;
            _cgImage.color = new Color(1f, 1f, 1f, 0f);   // 从黑场淡入
        }

        private void BuildStageLabel()
        {
            _stageLabel = CreateText(PanelRoot, "StageLabel",
                _beat != null ? _beat.stageLabel : "", 22f, TextDim,
                new Vector2(0f, 340f), new Vector2(1500f, 34f), FontStyles.Normal);
        }

        private void BuildDialogBox()
        {
            // 对话框：深色半透明 + 金框，贴在下黑边之上
            // 【尺寸依据】实测 296 高时正文只占上半，下半空一大块（截图确认），收紧到 262。
            var box = CreateImage(PanelRoot, "DialogBox", new Color(0.06f, 0.045f, 0.032f, 0.92f));
            _dialogBox = box.rectTransform;
            _dialogBox.anchoredPosition = new Vector2(0f, -306f);
            _dialogBox.sizeDelta = new Vector2(1620f, 232f);
            UISkin.ApplyFrame(box, UIThemeAsset.FrameKind.Panel, true);
            box.color = new Color(0.06f, 0.045f, 0.032f, 0.92f);
            box.raycastTarget = false;
            _dialogBox.gameObject.SetActive(false);

            // 头像框（M23 起位置由 ApplySideLayout 按说话人切换左/右，这里只给默认左位）
            var pf = CreateImage(_dialogBox, "PortraitFrame", new Color(0.10f, 0.075f, 0.055f, 1f));
            var pfr = pf.rectTransform;
            _portraitFrame = pfr;
            pfr.anchoredPosition = new Vector2(-672f, -2f);
            pfr.sizeDelta = new Vector2(172f, 172f);
            UISkin.ApplyFrame(pf, UIThemeAsset.FrameKind.Small, true);
            pf.raycastTarget = false;

            _portraitImage = CreateImage(pfr, "Portrait", Color.white);
            StretchRect(_portraitImage.rectTransform, 6f);
            _portraitImage.preserveAspect = true;
            _portraitImage.raycastTarget = false;
            _portraitImage.enabled = false;

            _portraitFallback = CreateText(pfr, "Fallback", "", 48f, Accent,
                Vector2.zero, new Vector2(160f, 160f), FontStyles.Bold);
            _portraitFallback.gameObject.SetActive(false);

            // 名牌（压在对话框上沿，像一枚标签）
            // 【注意】这里刻意**不套九宫格框**：框体美术本身是金色，
            //   再乘上金色 tint 会糊成一片；名牌要的是"实心金条 + 深字"的清晰对比。
            //   实测套 Small 框时被皮肤染成灰褐 → 说话人条发灰、和正文糊在一起。
            var plate = CreateImage(_dialogBox, "NamePlate", Accent);
            _namePlate = plate.rectTransform;
            _namePlate.anchoredPosition = new Vector2(-436f, 128f);
            _namePlate.sizeDelta = new Vector2(400f, 48f);
            plate.raycastTarget = false;

            _speakerText = CreateText(_namePlate, "Speaker", "", 24f,
                new Color(0.12f, 0.09f, 0.04f, 1f), Vector2.zero,
                new Vector2(380f, 40f), FontStyles.Bold);

            // 正文
            // 【两种排版】旁白 = 整宽居中（朗读感）；对话 = 右侧留出头像位
            _lineText = CreateText(_dialogBox, "Line", "", 30f, TextMain,
                new Vector2(140f, 24f), new Vector2(1150f, 150f), FontStyles.Normal);
            _lineText.alignment = TextAlignmentOptions.TopLeft;
            _lineText.enableWordWrapping = true;
            _lineText.overflowMode = TextOverflowModes.Overflow;

            // 下一行指示
            _nextMark = CreateText(_dialogBox, "NextMark", "▼", 26f, Accent,
                new Vector2(742f, -86f), new Vector2(40f, 34f), FontStyles.Bold);
            _nextMark.gameObject.SetActive(false);
        }

        private static void StretchRect(RectTransform rt, float inset = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset);
            rt.offsetMax = new Vector2(-inset, -inset);
        }

        // ==================================================================
        // 阶段流转
        // ==================================================================

        private void EnterCg()
        {
            _phase = Phase.Cg;
            _phaseAt = Time.unscaledTime;

            if (TitleText != null && _beat != null) TitleText.text = _beat.chapter;
            if (_stageLabel != null && _beat != null) _stageLabel.text = _beat.stageLabel;
            if (_captionText != null) _captionText.text = _beat != null ? _beat.cgCaption : "";

            // 【重点·CG 字幕只在 CG 阶段显示】
            //   实测问题：进对话后如果不关掉，那行 CG 旁白会一直停在对话框下沿，
            //   看上去像"两句台词叠在一起"（截图 M20_03 就是这个 bug）。
            if (_captionText != null) _captionText.gameObject.SetActive(true);

            if (_cgImage != null)
            {
                _cgImage.sprite = StoryCatalog.ResolveCg(_beat);
                _cgImage.color = new Color(1f, 1f, 1f, 0f);
            }
            if (_cgHolder != null) _cgHolder.localScale = Vector3.one * 1.03f;

            if (_dialogBox != null) _dialogBox.gameObject.SetActive(false);
            if (_continueHint != null) _continueHint.gameObject.SetActive(true);
            if (_stageLabel != null) _stageLabel.gameObject.SetActive(true);
        }

        private void EnterLines()
        {
            _phase = Phase.Lines;
            _phaseAt = Time.unscaledTime;
            _lineIdx = -1;

            if (_continueHint != null) _continueHint.gameObject.SetActive(false);
            if (_captionText != null) _captionText.gameObject.SetActive(false);   // 见 EnterCg 注释
            if (_dialogBox != null) _dialogBox.gameObject.SetActive(true);
            if (_cgImage != null) _cgImage.color = Color.white;

            // 【重点·CG 停下缓推】对话阶段画面不能再继续放大，
            //   否则读台词时背景一直在动，久了会晃眼。
            if (_cgHolder != null) _cgHolder.localScale = Vector3.one * 1.085f;

            NextLine();
        }

        private void NextLine()
        {
            _lineIdx++;

            if (_beat == null || _beat.lines == null || _lineIdx >= _beat.lines.Count)
            {
                NextBeat();
                return;
            }

            var line = _beat.lines[_lineIdx];
            string text = line != null ? (line.text ?? "") : "";

            _lineLen = text.Length;
            _reveal = 0f;

            if (_lineText != null)
            {
                _lineText.text = text;
                _lineText.maxVisibleCharacters = 0;
            }

            // 说话人为空或「旁白」= 旁白：不显示名牌、不显示头像框
            bool isNarration = StoryScript.IsNarration(line != null ? line.speaker : null)
                               && (line == null || !line.isPlayer);

            // 【M23·玩家说话人】显示名与头像在运行时解析，剧本里不写死角色名。
            string speakerName = isNarration ? "" : StoryCatalog.SpeakerName(line);

            if (_namePlate != null) _namePlate.gameObject.SetActive(!isNarration);
            if (_speakerText != null) _speakerText.text = speakerName;
            ApplyPortrait(line, isNarration);

            // 【M23·左右对话】玩家在右、NPC 在左。名牌跟着头像左右镜像，
            //   否则头像在右、名字条却还挂在左边，会读成"两个人在说同一句话"。
            bool onRight = !isNarration && line != null && line.rightSide;
            ApplySideLayout(onRight);

            // 旁白文字整宽居中，对话左对齐（读起来更像剧本）
            if (_lineText != null)
            {
                _lineText.alignment = isNarration
                    ? TextAlignmentOptions.Center
                    : TextAlignmentOptions.MidlineLeft;
                _lineText.rectTransform.anchoredPosition = isNarration
                    ? new Vector2(0f, -2f)
                    : new Vector2(onRight ? -140f : 140f, -2f);
                _lineText.rectTransform.sizeDelta = isNarration
                    ? new Vector2(1420f, 150f)
                    : new Vector2(1150f, 150f);
            }

            if (_nextMark != null) _nextMark.gameObject.SetActive(false);

            // 每行都轻微"弹"一下，避免翻页没有反馈
            if (_dialogBox != null) _dialogBox.localScale = Vector3.one * 0.995f;
        }

        // 【做什么】把"头像框 + 名牌"整体挪到左/右两侧（M23 玩家说话人）
        // 【为什么连名牌一起挪】头像在右边而名字条还留在左边时，视线会先读到左边的名字、
        //   再看到右边的头像，读起来像两个人在说同一句台词。两者必须同侧才像"左右对话"。
        // 【注意】正文的让位也用镜像坐标，见 ShowLine 里 onRight ? -140 : 140。
        private void ApplySideLayout(bool onRight)
        {
            float sx = onRight ? 1f : -1f;

            if (_portraitFrame != null)
                _portraitFrame.anchoredPosition = new Vector2(672f * sx, -2f);

            if (_namePlate != null)
                _namePlate.anchoredPosition = new Vector2(436f * sx, 128f);

            // 【玩家名牌用蓝青色，NPC 用金】只靠左右位置区分仍然太弱 ——
            //   一屏里两三种配色轮换时，玩家一眼能认出"这句是我的"。
            var plateImg = _namePlate != null ? _namePlate.GetComponent<Image>() : null;
            if (plateImg != null)
                plateImg.color = onRight ? PlayerAccent : Accent;

            // 【下一行指示】头像在右时会压住右下角的 ▼（实测重叠区间 722..758）
            //   → 整颗指示器镜像到左下，别让玩家盯着头像找"还有没有下一句"。
            if (_nextMark != null)
                _nextMark.rectTransform.anchoredPosition = new Vector2(onRight ? -742f : 742f, -86f);
        }

        private void ApplyPortrait(StoryLine line, bool isNarration)
        {
            if (_portraitImage == null) return;

            // 【旁白不显示头像框】空框会让旁白看着像"忘了配图"，
            //   也把正文挤到右边；旁白直接居中整幅宽度更有"朗读"感。
            var frame = _portraitImage.transform.parent != null
                ? _portraitImage.transform.parent.gameObject
                : null;
            if (frame != null) frame.SetActive(!isNarration);

            // 【M23】玩家行 → 玩家头像；其余 → 剧本配置的 key / 按名字猜
            var sp = isNarration ? null : StoryCatalog.SpeakerPortrait(line);

            if (sp != null)
            {
                _portraitImage.sprite = sp;
                _portraitImage.enabled = true;
                if (_portraitFallback != null) _portraitFallback.gameObject.SetActive(false);
            }
            else
            {
                _portraitImage.enabled = false;
                if (_portraitFallback != null)
                {
                    // 没有立绘：用称呼首字当占位，比空白框好看，也不依赖美术
                    string s = isNarration ? "" : StoryCatalog.SpeakerName(line);
                    _portraitFallback.text = s.Length > 0 ? s.Substring(0, 1) : "?";
                    _portraitFallback.gameObject.SetActive(!isNarration);
                }
            }
        }

        private void NextBeat()
        {
            _beatIdx++;
            if (s_beats != null && _beatIdx < s_beats.Count)
            {
                _beat = s_beats[_beatIdx];
                EnterCg();
                return;
            }
            Finish();
        }

        private void Finish()
        {
            if (_finished) return;
            _finished = true;
            _phase = Phase.Done;

            var cb = s_onDone;
            s_onDone = null;
            s_beats = null;

            // 【重点·顺序】先回调、后关面板：
            //   回调里往往会立刻打开下一个面板（路线图 / 战斗），它的 ClaimInstance 会把
            //   本面板顶掉；此时若先关面板，ReleaseInstance 会把底层主菜单恢复出来，
            //   造成"关一格、闪一下主菜单、再盖回去"的抖动。
            try { cb?.Invoke(); }
            catch (Exception e) { Debug.LogError("[StoryPanel] 剧情结束回调异常：" + e); }

            ClosePanel();
        }

        // ==================================================================
        // 输入与动画
        // ==================================================================

        protected override void Update()
        {
            // 打开瞬间不吃键，避免"上一步的确认键"把第一段直接翻过去
            if (Time.unscaledTime < _openedAtReal + InputGuard) return;
            if (_phase == Phase.Done) return;

            TickVisual();

            var a = UINavigator.Poll();

            if (a == NavAction.Cancel)
            {
                AudioManager.Ui(SfxId.UiCancel);
                Finish();          // K / Esc：整段跳过
                return;
            }

            if (a != NavAction.Submit) return;

            if (_phase == Phase.Cg)
            {
                AudioManager.Ui(SfxId.UiConfirm);
                EnterLines();
                return;
            }

            // 仍在打字：第一次确认 = 立刻显示整行
            if (_lineText != null && _lineText.maxVisibleCharacters < _lineLen)
            {
                _reveal = _lineLen;
                _lineText.maxVisibleCharacters = _lineLen;
                return;
            }

            AudioManager.Ui(SfxId.UiMove);
            NextLine();
        }

        private void TickVisual()
        {
            float now = Time.unscaledTime;

            // ---- CG 淡入 + 镜头缓推 ----
            if (_cgImage != null && _phase == Phase.Cg)
            {
                float t = Mathf.Clamp01((now - _phaseAt) / 0.45f);
                _cgImage.color = new Color(1f, 1f, 1f, t);

                float kb = Mathf.Clamp01((now - _phaseAt) / Mathf.Max(2f, _beat != null ? _beat.cgHoldSeconds : 2f));
                if (_cgHolder != null)
                    _cgHolder.localScale = Vector3.one * Mathf.Lerp(1.03f, 1.085f, kb);

                if (_continueHint != null)
                {
                    var c = Accent;
                    c.a = 0.45f + 0.55f * (0.5f + 0.5f * Mathf.Sin(now * 4.2f));
                    _continueHint.color = c;
                }

                // CG 到点自动进对话（也可以按 J 提前进）
                if (_beat != null && now - _phaseAt >= _beat.cgHoldSeconds)
                    EnterLines();
            }

            // ---- 对话框轻微回弹 ----
            if (_dialogBox != null && _phase == Phase.Lines)
            {
                float s = Mathf.Lerp(0.995f, 1f, Mathf.Clamp01((now - _phaseAt) * 8f));
                if (_dialogBox.localScale.x < 0.9999f)
                    _dialogBox.localScale = Vector3.one * s;
            }

            // ---- 打字机 ----
            if (_phase == Phase.Lines && _lineText != null && _reveal < _lineLen)
            {
                _reveal += Time.unscaledDeltaTime * CharsPerSecond;
                int n = Mathf.Min(_lineLen, Mathf.FloorToInt(_reveal));
                _lineText.maxVisibleCharacters = n;

                if (n >= _lineLen && _nextMark != null) _nextMark.gameObject.SetActive(true);
            }

            // ---- "▼ 下一句"闪烁 ----
            if (_nextMark != null && _nextMark.gameObject.activeSelf)
            {
                var c = Accent;
                c.a = 0.4f + 0.6f * (0.5f + 0.5f * Mathf.Sin(now * 5f));
                _nextMark.color = c;
            }
        }

        protected override void RefreshHighlights() { }

        // ==================================================================
        // 关闭
        // ==================================================================

        protected override void OnCancel() => Finish();
    }
}
