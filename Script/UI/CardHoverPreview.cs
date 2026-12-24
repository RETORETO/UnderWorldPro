using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using System.Collections.Generic;

namespace Script.UI
{
    /// <summary>
    /// 【鼠标悬浮预览】整张卡图的悬浮浮层（View 层，用户 2026-09 口径）。
    ///
    /// 用途：单机/联机战场里，**鼠标悬浮到一张卡上时弹出一个浮层显示这张卡的整张卡图**
    /// （手牌卡面较小，卡图细节看不清）。浮层**不吃鼠标事件**（`MouseFilter=Ignore`）、
    /// 定位在被悬浮卡的一侧并自动钳制在视口内。
    ///
    /// 是否允许显示由 **View 注入的判定**决定（`CardPreviewBus.Attach` 时给定的委托），
    /// 判定本体＝模型层单一真相源 `CovertInspectRule.CanViewerSeeCardFace`
    /// （自己的卡一律可看；对手手牌/对手暗藏者默认不可看；**JC057 未横置且同地区**时授权可看）
    /// —— 本类只做"显示/隐藏"，不含任何规则判断（View 不写 Model、也不重算规则）。
    ///
    /// 【2026-10-18 结论】角标展开"多卡列表"没有塞进本类，而是另起 `CardBadgePeek`
    /// （`Script/UI/CardBadgePeek.cs`）：本类只负责**单张整卡图**，它的"窗口自带浮层"语义
    /// （`CanPreviewOverride`、子窗口坐标系）都依赖"一张卡"这个前提，改造风险大于收益。
    /// 两者互斥由视图保证：打开 `CardBadgePeek` 前先 `CardPreviewBus.Overlay?.HidePreview()`，
    /// 且 `CardBadgePeek` 由每帧矩形轮询收起（鼠标移开即关，不会与整卡预览同时出现）。
    /// </summary>
    public partial class CardHoverPreview : Control
    {
        private const float PREVIEW_WIDTH = 260f;      // 卡图放大显示（基础卡面为 100×140）
        private const float PREVIEW_HEIGHT = 364f;

        private PanelContainer _frame;
        private TextureRect _image;
        private CardGlow _sourceGlow;
        private StackMark _sourceMark;
        private Rim _choice;
        internal void ShareChoice(Rim choice)
        {
            _choice = choice;
            SetStackMark(_sourceMark);
        }
        private bool _bindingCue;
        private CardCue _cue;
        internal void SetCue(CardCue cue)
        {
            if (_cue == cue) return;
            _cue = cue;
            SetStackMark(_sourceMark);
            if (!_bindingCue && IsShowing && _curTemplate != null)
                ShowTemplateCore(_curTemplate, _curAnchor, _curSide, _curAreaHint, _curInstance, _curUid);
        }
        internal void SetStackMark(StackMark mark)
        {
            _sourceMark = mark;
            if (_image != null) CardGlow.Apply(_image,ref _sourceGlow,_choice,mark,cue:_cue);
        }
        private Label _caption;
        private Label _hint;
        private CardInstance _current;

        // 【2026-10-31】记住本次展示的入参 ⇒ `CardTextVisibility.Changed`（`~` 开关）时原地重排一次
        // （卡还悬停着，不该要求用户"移开再移回来"才能看到测试信息）。
        private BaseCardData _curTemplate;
        private CardInstance _curInstance;
        private string _curUid;
        private string _curAreaHint;
        private Rect2 _curAnchor;
        private PreviewSide _curSide = PreviewSide.Right;

        /// <summary>
        /// 【2026-10-21】当前浮层的"归属者"（谁申请的悬浮）。用于 `CardPreviewBus.EndHover(owner)` 做**归属校验**：
        /// 鼠标从 A 卡快速滑到 B 卡时，Godot 的 `MouseExited`(A) 与 `MouseEntered`(B) 顺序不保证，
        /// 旧实现靠 `overlay.Current`（实例比对）在地区卡路径上根本无法判归属 ⇒ 会把 B 刚弹的浮层关掉。
        /// 模板直连（`ShowFor(BaseCardData)` 不写 `Current`）也必须能判归属，故用 object 而非实例。
        /// </summary>
        public object CurrentOwner { get; private set; }

        /// <summary>浮层当前所在矩形（全局坐标）；未显示时为零矩形。供 `CardBadgePeek` 判定"鼠标是否停在浮层上"。</summary>
        public Rect2 GetFrameGlobalRect()
            => !IsShowing ? new Rect2() : new Rect2(_frame.GlobalPosition, _frame.Size * _frame.Scale);

        internal System.Func<Rect2> ProtectedPopover { get; set; }

        /// <summary>
        /// 【2026-10-21】锚点跟随：手牌悬停时会**边放大边上浮**，若浮层只在 Show 时算一次位置，
        /// 会明显"跟丢"（卡变大了浮层还停在旧位置）。传一个委托，浮层可见期间每帧按它重算一次位置。
        /// null ⇒ 不跟随（场上/资产等静止卡，零开销）。
        /// </summary>
        public void TrackAnchor(System.Func<Rect2> provider) { if (!ClickPinned) _anchorProvider = provider; }
        private System.Func<Rect2> _anchorProvider;
        private PreviewSide _side = PreviewSide.Right;

        /// <summary>当前浮层尺寸（玩家卡/秘社卡＝竖版 260×364；地区卡＝横版 364×260，见 `ShowTemplateCore`）。</summary>
        private float _frameW = PREVIEW_WIDTH;
        private float _frameH = PREVIEW_HEIGHT;

        /// <summary>当前正在预览的卡（没有则为 null）。</summary>
        public CardInstance Current => _current;

        /// <summary>预览层是否可见（测试/诊断用）。</summary>
        public bool IsShowing => _frame != null && _frame.Visible && _frame.Modulate.A > 0f;

        /// <summary>
        /// 【测试/诊断】当前浮层展示的是**哪一张卡**的实例（模板直连路径没有实例 ⇒ null）。
        ///
        /// 只给断言用：`IsShowing` 只知道"弹了没弹"，不知道"弹的是不是那张牌"，
        /// 而牌库顶预览（LC001）恰恰要证明"弹的是**当前顶牌**、不是上一张"。
        /// </summary>
        internal CardInstance CurrentInstanceForTest => _current;

        /// <summary>
        /// 【2026-10-31·测试/诊断】当前"测试信息"文本（`~` 打开时浮层底部那块）。未显示时为空串。
        /// </summary>
        public string TestInfoText => _hint != null && _hint.Visible ? _hint.Text ?? "" : "";

        /// <summary>当前浮层尺寸（含/不含测试信息块）；未显示时为 0。</summary>
        public Vector2 FrameSize => IsShowing ? new Vector2(_frameW, _frameH) : Vector2.Zero;

        /// <summary>
        /// 【2026-09·检视窗】本浮层的**专用**"能否预览"判定（非空时优先于 `CardPreviewBus` 的全局判定）。
        /// 用途：检视窗里列出的卡**已经由效果授权**给检视者（可能属于"默认不可看"的区域——对手手牌、
        /// 对手暗藏者），故窗口自带的浮层用"本窗列出的卡一律可看"作为判定。
        /// </summary>
        public System.Func<CardInstance, bool> CanPreviewOverride;

        /// <summary>
        /// 【2026-09】浮层缩放（默认 1＝战场里的原尺寸 260×364）。子窗口（如检视窗）空间有限时按比例缩小，
        /// 避免浮层被窗口边界裁掉（浮层是窗口的子节点，超出窗口的部分会被裁）。
        /// </summary>
        public float PreviewScale = 1f;

        // ============================================================
        // 【2026-11-20·用户口径】滚轮缩放：**全进程共享一个比例**
        //
        // "放大任何一张卡UI，统一放大所有UI" ⇒ 比例必须是**静态**的：放大 A 卡之后把鼠标移到 B 卡，
        // B 卡弹出的浮层也是放大后的尺寸（否则每张卡各记一份，等于没有统一的观感）。
        // 上限＝**视口高度的 2/3**（再大就盖住整个战场，也没必要）。
        //
        // 滚轮有**两条**入口（任一条都够）：
        //  ① 本类自己的 `_Input`（见下方"二修"注释）—— 任何宿主（战场/组卡器/检视窗/选卡窗/
        //     调查窗/角标浮层成员预览）都能用，因为它与 `MouseFilter` 无关，不需要谁替它转发；
        //  ② 视图层 `TryHandleWheel` 转发（`ArenaOl` / `DeckBuilder`）—— 保留作为兜底，
        //     并在那儿加"落在 PM 面板/角标浮窗里就让位"的判定。
        //
        // 【2026-11-22·用户口径】两条入口都必须先越过 `AnyWheelZoomArmed`：指针在同一张卡上静止
        // ≥ 2s 才接管滚轮（详见下方"停留 2s 才接管"段）。否则浮层一出现就把列表滚动吃掉。
        // ============================================================

        /// <summary>浮层高度上限＝视口高度的 2/3（用户口径）。</summary>
        public const float MaxViewportFraction = 2f / 3f;

        /// <summary>当前共享缩放（1＝原尺寸）。只由 <see cref="NudgeZoom"/> 改。</summary>
        public static float UserZoom { get; private set; } = 1f;

        /// <summary>每档滚轮的倍率（向上 1 档 ×1.12，向下 ×1/1.12）。</summary>
        private const float ZoomStep = 1.12f;

        /// <summary>最小缩放：再小就看不清卡面文字，没有意义。</summary>
        private const float MinUserZoom = 0.6f;

        /// <summary>
        /// 当前的缩放上限（按视口高度算）：竖版框 364 高 ⇒ 1080 屏可放到 ≈1.98。
        /// 下限收紧到 1：**"上限"永远不低于原尺寸**，免得小屏上把正常尺寸也判成越界。
        /// </summary>
        public static float MaxUserZoom(float viewportHeight)
        {
            if (viewportHeight <= 1f) return 1f;
            return Mathf.Max(1f, (viewportHeight * MaxViewportFraction) / PREVIEW_HEIGHT);
        }

        // ============================================================
        // 【2026-11-22·用户口径】滚轮缩放要先"停留 2 秒"才接管
        //
        // 报障：鼠标只是路过/停在卡上想滚列表时，浮层一显示就把滚轮吃掉了 —— 卡池列表、卡组框
        // 全滚不动。用户裁定：**指针在同一张卡上静止超过 2s**，滚轮才归"放大/缩小整卡"；
        // 其余情况一律不碰滚轮，让它落到鼠标下面的列表（默认用途）。
        //
        // 判据（三条同时成立才 `Armed`）：
        //  ① 指针在"这张卡"的判定区内＝**卡的视觉矩形 ∪ 浮层矩形**（各外扩 12px，恰好跨过
        //     卡↔浮层那 12px 空隙，所以从卡面滑到浮层上不会把计时打断）；
        //  ② 自计时起点的漂移 ≤ `WheelZoomStillPx`（真的"没动"）；
        //  ③ 累计 ≥ `WheelZoomDwellMs`。
        // 计时起点＝指针落卡那一刻（`ShowFor` 之后的第一帧），不是"浮层画出来那一刻"：卡图还在
        // 异步下载时浮层会晚几百毫秒才出现，不该罚玩家多等。
        //
        // 为什么放这里而不是各视图：三个入口（本类 `_Input`、`ArenaOl._Input`、`DeckBuilder._Input`）
        // 都汇聚到这一个判据，谁转发都不会绕过；`Armed` 一旦为真就**保持**到指针离开这张卡或
        // 移动超容差（用户明确：不做"缩放到上限就还给列表"这类自动解除）。
        // ============================================================

        /// <summary>滚轮接管前需要静止停留的毫秒数（用户口径 2s）。</summary>
        public const int WheelZoomDwellMs = 2000;

        /// <summary>判定"没动"的抖动容差（px）：手抖、触控板微漂不算移动。</summary>
        private const float WheelZoomStillPx = 10f;

        /// <summary>判定区外扩量（px）：卡与浮层之间只有 12px 空隙，正好跨过去。</summary>
        private const float WheelZoomZoneGrowPx = 12f;

        /// <summary>是否正在为"滚轮接管"计时（`false`＝指针不在判定区，下一次进入重新起算）。</summary>
        private bool _dwellTracking;

        /// <summary>计时起点时刻（`Time.GetTicksMsec()`）与当时的指针位置。</summary>
        private ulong _dwellStartMs;
        private Vector2 _dwellOrigin;

        /// <summary>滚轮是否已归"整卡缩放"（只有它为真时三个入口才会消费滚轮）。</summary>
        private bool _wheelZoomArmed;

        /// <summary>本实例的滚轮是否已被接管（测试/诊断用）。</summary>
        public bool WheelZoomArmed => _wheelZoomArmed;

        /// <summary>当前正在预览的"卡身份"（模板 + 实例 + UID）：换卡才重置计时，同一张卡重复 `ShowFor` 不打断。</summary>
        private BaseCardData _dwellTemplate;
        private CardInstance _dwellInstance;
        private string _dwellUid;

        private void ResetWheelZoomDwell()
        {
            _dwellTracking = false;
            _dwellStartMs = 0;
            _dwellOrigin = Vector2.Zero;
            _wheelZoomArmed = false;
        }

        /// <summary>换了一张卡 ⇒ 计时从头算。同一张卡（含重复 `ShowFor`、缩放重排）保持计时。</summary>
        private void NoteWheelZoomTarget(BaseCardData template, CardInstance inst, string uid)
        {
            bool same = ReferenceEquals(template, _dwellTemplate)
                        && ReferenceEquals(inst, _dwellInstance)
                        && string.Equals(uid ?? "", _dwellUid ?? "", System.StringComparison.Ordinal);
            _dwellTemplate = template;
            _dwellInstance = inst;
            _dwellUid = uid;
            if (!same) ResetWheelZoomDwell();
        }

        /// <summary>指针是否还算"在这张卡上"：卡的视觉矩形 ∪ 浮层矩形，各外扩 12px（`internal`：守门直接断言）。</summary>
        internal bool WheelZoomZoneContains(Vector2 pointer)
        {
            if (AnchorRectNow().Grow(WheelZoomZoneGrowPx).HasPoint(pointer)) return true;
            Rect2 frame = GetFrameGlobalRect();
            return frame.Size.X > 0.5f && frame.Size.Y > 0.5f
                   && frame.Grow(WheelZoomZoneGrowPx).HasPoint(pointer);
        }

        /// <summary>每帧推进"停留计时"（真实鼠标；不在树里就跳过，避免无 viewport 时抛引擎 ERROR）。</summary>
        private void TickWheelZoomDwell()
        {
            if (!IsInsideTree()) { ResetWheelZoomDwell(); return; }
            TickWheelZoomDwellAt(GetGlobalMousePosition(), Time.GetTicksMsec());
        }

        /// <summary>同上，指针与时刻显式传入（headless 下拿不到真实鼠标位置，测试直接喂）。</summary>
        internal void TickWheelZoomDwellAt(Vector2 pointer, ulong nowMs)
        {
            if (!IsShowing || !WheelZoomZoneContains(pointer))
            {
                ResetWheelZoomDwell();
                return;
            }

            // ① 还没起算 / 漂移过大 ⇒ 以当前位置为新的起点，重新攒
            if (!_dwellTracking || pointer.DistanceTo(_dwellOrigin) > WheelZoomStillPx)
            {
                _dwellTracking = true;
                _dwellStartMs = nowMs;
                _dwellOrigin = pointer;
                _wheelZoomArmed = false;
                return;
            }

            // ② 攒够了 ⇒ 接管；已接管的不回退（滚轮本身不会移动指针）
            if (!_wheelZoomArmed && nowMs >= _dwellStartMs && nowMs - _dwellStartMs >= (ulong)WheelZoomDwellMs)
                _wheelZoomArmed = true;
        }

        // ============================================================
        // 【2026-11-20·用户报障「鼠标离开卡片UI直接关闭悬浮区，即使鼠标在悬浮区上也关闭」】
        //
        // 根因：浮层是"贴着卡放"的独立控件，且自身 `MouseFilter=Ignore`（`_frame` 也是 Ignore），
        // 所以鼠标从卡面滑到浮层上时，卡的 `MouseExited` 必然先触发 ⇒ 总线立刻 `HidePreview()`，
        // 玩家根本来不及在浮层上停留（更别说滚轮放大 —— 手指刚移过去浮层就没了）。
        //
        // 口径（只作用于**卡片UI 的单卡悬浮窗**，即 `CardPreviewBus` 驱动的那一层）：
        //  ① 指针已经在浮层上 ⇒ 卡的离开**不关**浮层，改由浮层自己盯着指针；
        //  ② 卡与浮层之间有 12px 空隙（`ComputeFramePosition` 的 `Gap`），鼠标斜穿时会有几帧
        //     既不在卡上也不在浮层上 ⇒ 只要指针在**浮层边缘带**（`PointerReachPx`）里，就给
        //     `PointerHoldGraceMs` 的过桥宽限；**指针往别处走则立刻关**（不留过期卡面）；
        //  ③ 指针离开浮层、又没回到原卡 ⇒ 关（回到原卡则交给 `MouseEntered` 重弹，这里不抢）。
        //
        // 为什么不是无条件粘住：`CardBadgePeek`（封印/附属/资产区/墓地 的 HOVER 面板）**自己**
        // 有一套几何轮询 + 宽限（`TickMemberHover`），它的成员浮层走 `ShowFor` 直连、从不经过总线，
        // 也不会被置上本开关 ⇒ 那一层的开合语义逐字未变。
        // ============================================================

        /// <summary>
        /// 是否启用"指针停在浮层上就不关"。**只有总线（`CardPreviewBus`）驱动的单卡浮层**会被打开；
        /// `CardBadgePeek` 的成员浮层 / 组卡界面 / 模板直连预览一律保持 false（行为不变）。
        /// </summary>
        public bool KeepOpenWhilePointerInside { get; set; }

        /// <summary>卡→浮层 的过桥宽限（鼠标穿过 12px 空隙的时间；超时仍未到浮层上就关）。</summary>
        public const int PointerHoldGraceMs = 220;

        /// <summary>浮层"算指针在上面"的外扩量（贴边晃动不闪断）。</summary>
        private const float PointerHoldGrowPx = 6f;

        /// <summary>
        /// 值得等指针过来的"浮层边缘带"：卡↔浮层只有 12px 空隙（`ComputeFramePosition` 的 `Gap`），
        /// 再留一点余量。指针不在这条带里 = 它走的是别的方向 ⇒ **立刻关**，
        /// 否则会留下一张过期卡面（LC001 授权撤销后尤其明显：`GuiInputSmokeTests` 有专门断言）。
        /// </summary>
        private const float PointerReachPx = 28f;

        /// <summary>指针已经滑到浮层上（此时不再由"卡被移出"关闭）。</summary>
        private bool _pointerPinned;

        /// <summary>过桥宽限的截止时刻（`Time.GetTicksMsec()`；0＝没有挂起的关闭）。</summary>
        private ulong _pointerGraceUntilMs;

        /// <summary>本实例当前生效的缩放（`PreviewScale × UserZoom`），竖版/横版都从它派生尺寸。</summary>
        private float ScaledWidth => PREVIEW_WIDTH * LiveScale;
        private float ScaledHeight => PREVIEW_HEIGHT * LiveScale;

        private const string VideoPath = "user://card_preview.cfg";
        internal static int DefaultPercent { get; private set; } = ReadDefault();
        private static int ReadDefault()
        {
            using var cfg = new ConfigFile();
            return cfg.Load(VideoPath) == Error.Ok
                ? Mathf.Clamp(cfg.GetValue("video","card_percent",115).AsInt32(),75,175) : 115;
        }

        internal static bool SetDefaultPercent(int percent)
        {
            DefaultPercent = Mathf.Clamp(percent,75,175);
            ResetUserZoom();
            using var cfg = new ConfigFile();
            cfg.SetValue("video","card_percent",DefaultPercent);
            return cfg.Save(VideoPath) == Error.Ok;
        }

        private float LiveScale => (PreviewScale > 0f ? PreviewScale : 1f) * UserZoom * DefaultPercent / 100f;
        internal string SourceUid => _current?.UID ?? (CurrentOwner as AreaCardUI)?.InstanceUid ?? _curUid;
        private readonly List<Button> _actions = new();
        internal object ActionSnapshot;
        internal string ActionSource;
        internal int ActionCount { get; private set; }
        internal bool ActionHit(Vector2 point)
        {
            for (int i = 0; i < ActionCount; i++)
                if (_actions[i].IsVisibleInTree() && _actions[i].GetGlobalRect().HasPoint(point)) return true;
            return false;
        }
        private readonly List<System.Action> _callbacks = new();
        internal void AddAction(string name, string title, System.Action callback, string hint = "")
        {
            int index = ActionCount++;
            if (_actions.Count == index)
            {
                var button = new Button { FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
                UITheme.ApplyPrimaryButton(button, shellFeedback: true);
                button.Pressed += () => { if (index < ActionCount && !Pinching && ClickPinned) _callbacks[index](); };
                _actions.Add(button);
                AddChild(button);
            }
            var action = _actions[index];
            action.Name = name;
            action.Text = title;
            action.TooltipText = hint;
            _callbacks.Add(callback);
            action.Show();
        }
        internal void ClearActions()
        {
            ActionSnapshot = null;
            ActionSource = null;
            for (int i = 0; i < ActionCount; i++)
            {
                _actions[i].Hide();
                _actions[i].Name = "UnusedAction" + i;
            }
            _callbacks.Clear();
            ActionCount = 0;
            _actionBackdrop?.Hide();
        }
        private Panel _actionBackdrop;
        private const float FooterPadding = 10f;
        internal void LayoutActionFooter(Rect2 obstruction = default)
        {
            if (!IsShowing || ActionCount == 0)
            {
                _actionBackdrop?.Hide();
                return;
            }
            if (_actionBackdrop == null)
            {
                _actionBackdrop = new Panel { Name = "HandPreviewBackdrop", MouseFilter = MouseFilterEnum.Ignore };
                var style = new StyleBoxFlat { BgColor = new Color(0, 0, 0, .88f) };
                style.SetCornerRadiusAll(9);
                _actionBackdrop.AddThemeStyleboxOverride("panel", style);
                AddChild(_actionBackdrop);
                MoveChild(_actionBackdrop, 0);
            }
            var safe = GetViewportRect().Grow(-FooterPadding);
            const float gap = 8f;
            float width = Mathf.Min(ActionCount == 1 ? 156 : 132, (safe.Size.X - gap * (ActionCount - 1)) / ActionCount);
            var button = new Vector2(0, 58);
            for (int i = 0; i < ActionCount; i++)
            {
                var item = _actions[i];
                item.Disabled = Pinching;
                int fontSize = width < 110 ? 15 : 19;
                if (item.GetThemeFontSize("font_size") != fontSize) item.AddThemeFontSizeOverride("font_size", fontSize);
                item.Size = new Vector2(width, 58);
                button.X += item.Size.X + (i > 0 ? gap : 0);
                button.Y = Mathf.Max(button.Y, item.Size.Y);
            }
            var card = GetFrameGlobalRect();
            float footer = button.Y + FooterPadding;
            float fit = Mathf.Min(1f, Mathf.Min(safe.Size.X / card.Size.X, (safe.Size.Y - footer) / card.Size.Y));
            if (fit > 0 && fit < 1)
            {
                _frame.Scale *= fit;
                card = GetFrameGlobalRect();
            }
            if (ProtectedPopover != null && !_reading)
            {
                var desired = _frame.Size + Vector2.Down * footer;
                var box = PlaceOutsidePopover(_curAnchor, desired, GetViewportRect().Size, ProtectedPopover().Grow(FooterPadding));
                if (box.Size.Y > footer)
                {
                    float scale = Mathf.Min(box.Size.X / _frame.Size.X, (box.Size.Y - footer) / _frame.Size.Y);
                    _frame.Scale = Vector2.One * scale;
                    _frame.GlobalPosition = box.Position + Vector2.Right * (box.Size.X - _frame.Size.X * scale) / 2;
                    card = GetFrameGlobalRect();
                }
            }
            var total = card.Size + Vector2.Down * footer;
            var origin = !_reading && _side == PreviewSide.Above
                ? ComputeFramePosition(_curAnchor, total, GetViewportRect().Size, _side)
                : card.Position;
            var pos = origin.Clamp(safe.Position, (safe.End - total).Max(safe.Position));
            // PM 窗在预览上层。卡面和按钮当作一整块避让，不改窗口布局或用户保存的状态。
            if (obstruction.HasArea() && !_reading)
            {
                float widthNeeded = Mathf.Max(button.X, total.X);
                var group = new Rect2(pos - Vector2.Right * ((widthNeeded - total.X) / 2),
                    new Vector2(widthNeeded, total.Y));
                if (group.Grow(FooterPadding).Intersects(obstruction))
                {
                    var space = PlaceOutsidePopover(group, group.Size, GetViewportRect().Size, obstruction.Grow(FooterPadding));
                    if (space.Size.X >= button.X && space.Size.Y > footer &&
                        (ProtectedPopover == null || !space.Grow(FooterPadding).Intersects(ProtectedPopover())))
                    {
                        float scale = Mathf.Min(1f, Mathf.Min(space.Size.X / card.Size.X, (space.Size.Y - footer) / card.Size.Y));
                        _frame.Scale *= scale;
                        card = GetFrameGlobalRect();
                        pos = space.Position + Vector2.Right * ((space.Size.X - card.Size.X) / 2);
                        pos = pos.Clamp(safe.Position, (safe.End - card.Size - Vector2.Down * footer).Max(safe.Position));
                    }
                }
            }
            _frame.GlobalPosition = pos;
            var center = Mathf.Clamp(pos.X + card.Size.X / 2, safe.Position.X + button.X / 2, safe.End.X - button.X / 2);
            var cursor = new Vector2(center - button.X / 2, pos.Y + card.Size.Y + FooterPadding);
            var bounds = GetFrameGlobalRect().Merge(new Rect2(cursor, button)).Grow(FooterPadding);
            for (int i = 0; i < ActionCount; i++)
            {
                _actions[i].GlobalPosition = cursor;
                cursor.X += _actions[i].Size.X + gap;
            }
            _actionBackdrop.GlobalPosition = bounds.Position;
            _actionBackdrop.Size = bounds.Size;
            _actionBackdrop.Show();
        }

        internal bool ClickPinned { get; private set; }
        private Vector2? _pinStart;

        internal void HandlePin(InputEvent ev)
        {
            if (!IsShowing || !IsVisibleInTree()) return;
            if (ev is InputEventMouse pointer && ActionHit(pointer.GlobalPosition)) return;
            if (_reading && ev is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } tap)
            {
                if (!ContainsGlobalPoint(tap.GlobalPosition)) HidePreview();
                return;
            }
            if (ClickPinned && ev.IsActionPressed("ui_cancel")) { HidePreview(); return; }
            if (ev is InputEventMouseMotion motion && _pinStart is Vector2 start &&
                start.DistanceTo(motion.GlobalPosition) > 7)
            {
                _pinStart = null;
                return;
            }
            if (ev is not InputEventMouseButton mb || mb.ButtonIndex != MouseButton.Left) return;
            var point = mb.GlobalPosition;
            if (mb.Pressed)
            {
                _pinStart = null;
                if (BattleCounters.HitOverflow(GetViewport().GuiGetHoveredControl(), point)) return;
                if (ClickPinned && !AnchorRectNow().HasPoint(point) && !ContainsGlobalPoint(point))
                {
                    HidePreview();
                    if (KeepOpenWhilePointerInside)
                        CardPreviewBus.RefreshHoveredCard(this, GetViewport().GuiGetHoveredControl());
                    return;
                }
                if (ClickPinned || (!mb.DoubleClick && AnchorRectNow().HasPoint(point)))
                    _pinStart = point;
                return;
            }

            // 按下时仍是普通悬浮。只有同一张牌上完成短距离按放才切换固定状态。
            var down = _pinStart;
            _pinStart = null;
            if (!down.HasValue || down.Value.DistanceTo(point) > 7) return;
            _pointerPinned = false;
            _pointerGraceUntilMs = 0;
            if (ClickPinned)
            {
                ClickPinned = false;
                if (!AnchorRectNow().HasPoint(point))
                {
                    HidePreview();
                    if (KeepOpenWhilePointerInside)
                        CardPreviewBus.RefreshHoveredCard(this, GetViewport().GuiGetHoveredControl());
                }
                return;
            }
            if (!AnchorRectNow().HasPoint(point)) return;
            _curAnchor = AnchorRectNow();
            ClickPinned = true;
        }

        /// <summary>存活实例表（滚轮改比例后要通知每一个正在显示的浮层原地重排）。</summary>
        private static readonly List<CardHoverPreview> Live = new();

        /// <summary>
        /// 是否有任一浮层**已接管滚轮**（＝正显示且指针已在同一张卡上静止 ≥ 2s）。
        /// 视图层用它决定"这一枚滚轮该不该被缩放吃掉"；未接管时必须原样放行给列表。
        /// 【2026-11-22】原 `AnyShowing`（"有浮层显示就吃滚轮"）已删：那个判据正是"路过卡上也
        /// 把列表滚动吃掉"的根因，留着会被再次误用。
        /// </summary>
        public static bool AnyWheelZoomArmed
        {
            get
            {
                for (int i = Live.Count - 1; i >= 0; i--)
                {
                    var p = Live[i];
                    if (p == null || !GodotObject.IsInstanceValid(p)) { Live.RemoveAt(i); continue; }
                    if (p.IsShowing && p._wheelZoomArmed) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// 视图层把滚轮事件转进来：**仅当某个浮层已接管滚轮**时改共享比例并原地重排所有浮层。
        /// 返回 true ＝已消费（调用方应 `AcceptEvent()`，别让滚轮再去滚列表）。
        /// 未接管（停留不足 2s / 指针不在卡上）返回 false ⇒ 滚动列表照旧，这是用户要的默认行为。
        /// </summary>
        public static bool TryHandleWheel(MouseButton button, float viewportHeight)
        {
            if (button != MouseButton.WheelUp && button != MouseButton.WheelDown) return false;
            if (!AnyWheelZoomArmed) return false;
            NudgeZoom(button == MouseButton.WheelUp ? 1 : -1, viewportHeight);
            return true;
        }

        /// <summary>按档位改共享缩放（夹在 `MinUserZoom`..`MaxUserZoom`）。返回是否真的发生了变化。</summary>
        public static bool NudgeZoom(int steps, float viewportHeight)
        {
            if (steps == 0) return false;
            float max = MaxUserZoom(viewportHeight);
            float next = Mathf.Clamp(UserZoom * Mathf.Pow(ZoomStep, steps), MinUserZoom, max);
            if (Mathf.Abs(next - UserZoom) < 0.001f) return false;
            UserZoom = next;
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                var p = Live[i];
                if (p == null || !GodotObject.IsInstanceValid(p)) { Live.RemoveAt(i); continue; }
                p.ReapplyZoom();
            }
            return true;
        }

        /// <summary>测试/诊断：把共享缩放复位到 1（套件之间不得互相污染）。</summary>
        public static void ResetUserZoom()
        {
            UserZoom = 1f;
            _lastWheelEvent = null;
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                var p = Live[i];
                if (p == null || !GodotObject.IsInstanceValid(p)) { Live.RemoveAt(i); continue; }
                p.ReapplyZoom();
            }
        }

        // ============================================================
        // 【2026-11-20 二修·用户报障「滚轮放大无效」】浮层**自己**也吃滚轮
        //
        // 一修只让视图（`ArenaOl._Input` / `DeckBuilder._Input`）转发，于是只要浮层不在那两个视图里
        // ——检视窗 / 选卡窗 / 多选窗 / 调查窗 / 触发排序窗 / 角标浮层的成员预览——**完全没有转发者**，
        // 用户滚多少下都没反应。而 `Node._Input` 是**每个节点都会收到**的回调（与 `MouseFilter` 无关，
        // `MouseFilter=Ignore` 只影响 GUI 命中），所以最稳的做法是浮层自己接。
        //
        // 两条让位规则（否则会把别人的滚动吃掉）：
        //  ① 指针落在 `ScrollContainer` 里 ⇒ 滚轮归那个列表（PM 面板指令/历史、角标面板横向条、窗口列表）；
        //  ② 同一枚滚轮事件只处理一次 —— 多个浮层实例（战场 + 角标成员 + 窗口自带）都会收到同一次滚动，
        //     不去重就会一格滚出 N 档（按**事件对象**去重，而不是按帧：快速连滚的多个 notch 各自生效）。
        // ============================================================

        /// <summary>上一枚已消费的滚轮事件（同一事件被多个实例看到时只处理一次）。</summary>
        private static InputEvent _lastWheelEvent;

        /// <summary>
        /// 该控件是否位于滚动列表里（滚轮应归它）。逐级上溯父链找 `ScrollContainer`。
        /// 提成静态纯函数是为了能直接断言（headless 拿不到真实 hover 控件时仍可测）。
        /// </summary>
        public static bool WheelBelongsToScroller(Node hovered)
        {
            for (Node n = hovered; n != null; n = n.GetParent())
                if (n is ScrollContainer) return true;
            return false;
        }

        /// <summary>测试/诊断：清掉"已消费滚轮"的去重标记。</summary>
        internal static void ResetWheelRoutingForTest() => _lastWheelEvent = null;

        private int _fingerA = -1, _fingerB = -1;
        private Vector2 _pointA, _pointB, _zoomCenter;
        private float _initialSpan, _initialScale;
        private ulong _suppressMouseUntil;
        private bool _reading;
        internal bool Pinching => _fingerB >= 0;
        internal void PinCurrent()
        {
            if (!IsShowing) return;
            _pinStart = null;
            _curAnchor = AnchorRectNow();
            ClickPinned = true;
        }

        // 使用本视口坐标。独立选卡窗口和附属面板各自拥有预览，不改共享滚轮比例。
        internal bool HandleReadingTouch(InputEvent ev)
        {
            if (ev is InputEventMouse mouse && mouse.Device == InputEvent.DeviceIdEmulation &&
                (Pinching || Time.GetTicksMsec() < _suppressMouseUntil ||
                 _fingerA >= 0)) return true;

            if (ev is InputEventScreenTouch t)
            {
                if (t.Pressed && !t.Canceled)
                {
                    if (_fingerA < 0)
                    {
                        if (!IsShowing || !IsVisibleInTree() || !GetFrameGlobalRect().HasPoint(t.Position)) return false;
                        _fingerA = t.Index;
                        _pointA = t.Position;
                        return true;
                    }
                    if (t.Index == _fingerA || Pinching) return true;
                    _fingerB = t.Index;
                    _pointB = t.Position;
                    _initialSpan = Mathf.Max(1, _pointA.DistanceTo(_pointB));
                    _initialScale = _frame.Scale.X;
                    _zoomCenter = GetFrameGlobalRect().GetCenter();
                    _reading = true;
                    PinCurrent();
                    return true;
                }
                if (t.Index != _fingerA && t.Index != _fingerB) return Pinching;
                if (t.Index == _fingerA)
                {
                    _fingerA = _fingerB;
                    _pointA = _pointB;
                }
                _fingerB = -1;
                if (_reading) _suppressMouseUntil = Time.GetTicksMsec() + 80;
                if (t.Canceled) _fingerA = _fingerB = -1;
                return true;
            }
            if (ev is not InputEventScreenDrag d || _fingerA < 0) return false;
            if (d.Index == _fingerA) _pointA = d.Position;
            else if (d.Index == _fingerB) _pointB = d.Position;
            else return Pinching;
            if (!Pinching || !IsShowing) return true;
            var safe = GetViewportRect().Grow(-12);
            var size = _frame.Size;
            float max = Mathf.Min(safe.Size.X / size.X, safe.Size.Y / size.Y);
            if (max <= 0) return true;
            float scale = Mathf.Clamp(_initialScale * _pointA.DistanceTo(_pointB) / _initialSpan,
                Mathf.Min(.55f, max), max);
            _frame.Scale = Vector2.One * scale;
            _frame.GlobalPosition = (_zoomCenter - size * scale * .5f).Clamp(safe.Position, safe.End - size * scale);
            return true;
        }

        /// <summary>
        /// 浮层自己收滚轮（见上方段落注释）。只在本实例**正显示且已接管滚轮**（停留 ≥ 2s）时介入，
        /// 且不改 `MouseFilter` —— `_Input` 与 GUI 命中是两条互不影响的通道。
        /// </summary>
        public override void _Input(InputEvent @event)
        {
            if (HandleReadingTouch(@event))
            {
                GetViewport().SetInputAsHandled();
                return;
            }
            HandlePin(@event);
            if (@event is not InputEventMouseButton mb || !mb.Pressed) return;
            if (mb.ButtonIndex != MouseButton.WheelUp && mb.ButtonIndex != MouseButton.WheelDown) return;
            if (!IsShowing) return;
            if (!_wheelZoomArmed) return;                       // 停留不足 2s：滚轮归列表（默认用途）
            if (ReferenceEquals(_lastWheelEvent, mb)) return;   // 同一 notch 已被本层的某个实例处理过
            if (WheelBelongsToScroller(GetViewport()?.GuiGetHoveredControl())) return;

            _lastWheelEvent = mb;
            NudgeZoom(mb.ButtonIndex == MouseButton.WheelUp ? 1 : -1, GetViewportRect().Size.Y);
            GetViewport()?.SetInputAsHandled();
        }

        /// <summary>比例变了：还挂着的浮层按**原入参**重排一次（位置也重算，贴边钳制跟着尺寸走）。</summary>
        private void ReapplyZoom()
        {
            if (!IsShowing || _curTemplate == null) return;
            ShowTemplateCore(_curTemplate, _curAnchor, _curSide, _curAreaHint, _curInstance, _curUid);
        }

        public override void _Ready()
        {
            // 浮层自身不吃鼠标事件（否则会挡住底下的卡，导致悬浮抖动/点不到牌）
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            Visible = false;

            _frame = new PanelContainer();
            _frame.MouseFilter = MouseFilterEnum.Ignore;
            _frame.ClipContents = ProtectedPopover != null;
            _frameW = ScaledWidth;    // 与 _frame 的初始尺寸保持一致，避免首次 Show 时又白改一遍
            _frameH = ScaledHeight;
            _frame.CustomMinimumSize = new Vector2(ScaledWidth, ScaledHeight);
            _frame.Size = new Vector2(ScaledWidth, ScaledHeight);
            AddChild(_frame);

            var box = new VBoxContainer();
            box.MouseFilter = MouseFilterEnum.Ignore;
            _frame.AddChild(box);

            _image = new TextureRect
            {
                MouseFilter = MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(ScaledWidth - 8f, ScaledHeight - 30f),
            };
            box.AddChild(_image);

            _caption = new Label
            {
                MouseFilter = MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextOverrunBehavior = ProtectedPopover == null ? TextServer.OverrunBehavior.NoTrimming : TextServer.OverrunBehavior.TrimEllipsis,
            };
            ApplyTextShadow(_caption, 13);
            box.AddChild(_caption);

            // 【2026-10-31·用户口径】按 `~` 时，卡面原本显示的那批"测试信息"（实例编号/类别/子类型/领域…）
            // 也要在悬浮浮层里出现（卡面缩小后看不清，浮层是放大版就该有同样信息）。
            // 常隐藏（高度 0）⇒ 关闭命令框时浮层尺寸与旧版逐像素一致。
            _hint = new Label
            {
                MouseFilter = MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                Visible = false,
            };
            ApplyTextShadow(_hint, _hintFontSize);
            box.AddChild(_hint);

            CardTextVisibility.Changed += OnCardTextVisibilityChanged;
            // 【2026-11-20】登记存活实例：滚轮改共享比例时要逐个原地重排（见 `NudgeZoom`）
            if (!Live.Contains(this)) Live.Add(this);
        }

        public override void _ExitTree()
        {
            CardTextVisibility.Changed -= OnCardTextVisibilityChanged;
            Live.Remove(this);
        }

        /// <summary>开关变化（`~`）⇒ 卡还悬停着就原地重排（见 `_curTemplate` 注释）。</summary>
        private void OnCardTextVisibilityChanged()
        {
            if (!GodotObject.IsInstanceValid(this)) return;
            if (_curTemplate == null || !IsShowing) return;
            ShowTemplateCore(_curTemplate, _curAnchor, _curSide, _curAreaHint, _curInstance, _curUid);
        }

        /// <summary>给浮层文字加"黑描边 + 右下偏移"的阴影 —— 卡图底色深浅不一，没有阴影时小字看不清。</summary>
        private static void ApplyTextShadow(Label label, int fontSize)
        {
            label.AddThemeFontSizeOverride("font_size", fontSize);
            label.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f, 1f));
            label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.85f));
            label.AddThemeConstantOverride("shadow_offset_x", 2);
            label.AddThemeConstantOverride("shadow_offset_y", 2);
            label.AddThemeConstantOverride("shadow_outline_size", 3);
            label.AddThemeConstantOverride("outline_size", 3);
            label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
        }

        /// <summary>显示某张卡的整张卡图（调用方需已确认"允许查看"）。
        /// 兼容玩家卡（PlayerTemplate）与秘社卡（CouncilTemplate）：秘社卡卡图路径用
        /// CouncilCardData.CardImagePath（非 PlayerCards 目录），卡名取 CouncilTemplate.CardName。</summary>
        /// <param name="anchorRect">被悬浮卡的**真实视觉矩形**（含缩放/旋转，`GetVisualGlobalRect()`），
        /// 浮层按它决定放哪一侧、翻边与钳制。</param>
        /// <param name="owner">归属者（`CardPreviewBus.EndHover` 用它做归属校验）。</param>
        public void ShowFor(CardInstance card, Rect2 anchorRect, object owner, PreviewSide side,
            string areaHint = null)
        {
            if (ClickPinned) return;
            if (card == null) { HidePreview(); return; }
            if (_frame == null) return;   // 尚未 _Ready

            if (!ReferenceEquals(CurrentOwner, owner) || !ReferenceEquals(_current, card)) _pinStart = null;
            _anchorProvider = null;
            _current = card;
            CurrentOwner = owner;
            _pointerPinned = false;          // 新的一次悬浮：指针保持状态从头算（见上方"指针保持"段）
            _pointerGraceUntilMs = 0;
            BaseCardData template = (BaseCardData)card.AreaTemplate ?? card.Template;
            if (template == null) { HidePreview(); return; }

            NoteWheelZoomTarget(template, card, null);   // 换卡才重新攒"停留 2s"，同一张卡重复弹不打断
            ShowTemplateCore(template, anchorRect, side, areaHint, card);
        }

        /// <summary>【兼容】旧签名（锚点只给了卡片左上角，按历史假设的 100×140 补成矩形）。</summary>
        public void ShowFor(CardInstance card, Vector2 anchorGlobalPos, string areaHint = null)
            => ShowFor(card, LegacyAnchorRect(anchorGlobalPos), null, PreviewSide.Right, areaHint);

        /// <summary>
        /// 【2026-10-17 · 卡组编辑器】按**卡模板**直接预览，不需要 `CardInstance`。
        ///
        /// 用途：构筑界面里的卡是"模板路径 + 份数"（`DeckBuilder._workingCards`），根本没有实例；
        /// 且构筑界面是独立场景、不接 `CardPreviewBus`（进场景时战场视图已 `Detach`，总线的全局浮层为空），
        /// 故由 `DeckBuilder` 自己挂一个 `CardHoverPreview` 并直接调本重载。
        ///
        /// 相比"临时 `new CardInstance(模板)`"：`CardInstance` 的构造会做领域重建、子类别拷贝等
        /// 有副作用与分配的工作，而悬浮是高频操作，故新增本重载而非造实例。
        /// 【2026-10-21】归属改记 `owner`；`_current` 仍留空（该路径没有实例）。
        /// 【2026-10-31】新增 `instanceUid`：地区卡/分数区地区卡没有 `CardInstance`，
        /// 但按 `~` 的"测试信息"要显示实例编号（`inst_N`，PM 命令定位用），故由调用方补传。
        /// </summary>
        public void ShowFor(BaseCardData template, Rect2 anchorRect, object owner, PreviewSide side,
            string areaHint = null, string instanceUid = null)
        {
            if (ClickPinned) return;
            if (template == null) { HidePreview(); return; }
            if (_frame == null) return;   // 尚未 _Ready

            if (!ReferenceEquals(CurrentOwner, owner) || !ReferenceEquals(_curTemplate, template) || _curUid != instanceUid)
                _pinStart = null;
            _anchorProvider = null;
            _current = null;
            CurrentOwner = owner;
            _pointerPinned = false;          // 新的一次悬浮：指针保持状态从头算（见上方"指针保持"段）
            _pointerGraceUntilMs = 0;
            NoteWheelZoomTarget(template, null, instanceUid);   // 同上：只有换卡才重置停留计时
            ShowTemplateCore(template, anchorRect, side, areaHint, null, instanceUid);
        }

        /// <summary>【兼容】旧签名（模板直连 + 左上角锚点）。</summary>
        public void ShowFor(BaseCardData template, Vector2 anchorGlobalPos, string areaHint = null)
            => ShowFor(template, LegacyAnchorRect(anchorGlobalPos), null, PreviewSide.Right, areaHint);

        /// <summary>旧签名只给了一个"左上角点"，按历史实现的假设（卡面 100×140）补成矩形。</summary>
        private static Rect2 LegacyAnchorRect(Vector2 anchorGlobalPos)
            => new Rect2(anchorGlobalPos, new Vector2(100f, 140f));

        /// <summary>取图 + 贴图 + 定位（`CardInstance` 路径与"模板直连"路径共用的一段）。</summary>
        private void ShowTemplateCore(BaseCardData template, Rect2 anchorRect, PreviewSide side, string areaHint,
            CardInstance inst = null, string uidOverride = null)
        {
            string path;
            string cardName;
            // 【2026-10-20·用户口径】地区卡也要有悬浮整卡图（"和秘社卡玩家卡类似"）。
            // 地区卡是**横版** 560×400，浮层必须用横版框（否则竖框里上下大片留白、卡图被压得很小）。
            bool landscape = false;
            if (template is PlayerCardData player)
            {
                path = CardUI.ResolveCardImagePath(player.UID);
                cardName = player.CardName;
                landscape = player.IsTaskArea;
            }
            else if (template is CouncilCardData council)
            {
                path = council.CardImagePath;
                cardName = council.CardName;
            }
            else if (template is AreaCardData area)
            {
                path = CardArtPath.ForArea(area);
                cardName = area.CardName;
                landscape = true;
            }
            else
            {
                HidePreview();
                return;
            }

            var tex = CardArtStore.Get(path);
            if (tex == null)
            {
                // 【A-2】Web 上卡图不在包内，首次悬停可能还没下到。这里不报错也不阻塞：
                // 排进队列（下一次悬停必命中缓存），本次先不弹。绝大多数情况下同屏卡牌
                // 早已把纹理预热进缓存，会走到上面的同步分支。
                CardArtStore.Request(path, null);
                HidePreview();
                return;
            }

            bool task = template is PlayerCardData { IsTaskArea: true }
                || template is AreaCardData taskArea && (taskArea.Category & CardCategory.QuestLand) == CardCategory.QuestLand;
            TaskCardPresentation.SetOrientation(_image, task ? true : null);
            TaskCardPresentation.SetTexture(_image, tex);
            // 【转变·2026-11-09 用户口径】"悬浮 UI 也要倒置"：转变后的那一面整体倒过来。
            // 用 `FlipH + FlipV` 实现 180°（等价于绕中心转 180°，且不需要算 PivotOffset/尺寸，
            // 浮层尺寸在下面还会按横竖版重算，用旋转就得跟着重算 pivot）。
            bool inverted = inst?.IsTransformed == true
                || (inst == null && CardArtPath.IsInvertedCouncilForm(template as CouncilCardData));
            _image.FlipH = inverted;
            _image.FlipV = inverted;
            _caption.Text = string.IsNullOrEmpty(areaHint)
                ? cardName
                : $"{cardName}（{areaHint}）";
            if (task)
            {
                var taskCard = template as PlayerCardData ?? inst?.PlayerTemplate
                    ?? CardTemplateLookup.ResolveByUid(template.UID) as PlayerCardData;
                if (taskCard != null)
                    _caption.Text += $"  ·  打出费用 {taskCard.Cost}  ·  赢取势力 {taskCard.TaskRequiredPower}";
            }

            // 【2026-10-31·用户口径】`~`（命令框）打开时，浮层底部追加"测试信息"块
            // （实例编号 / 类别 / 子类型 / 领域 / 需求势力 / 分数…，即卡面上原本那批提示性文字）。
            // 关闭时高度归零 ⇒ 浮层尺寸与旧版逐像素一致。
            string info = CardTextVisibility.ShowHintText ? BuildTestInfo(template, inst, uidOverride) : null;
            _bindingCue = true;
            try { ArenaOl.BindMirror(this,inst?.UID ?? uidOverride); }
            finally { _bindingCue = false; }
            string description = _cue.Explain();
            if (description.Length > 0) info = string.IsNullOrEmpty(info) ? description : description + "\n" + info;
            bool showHint = !string.IsNullOrEmpty(info);
            // 宽度随共享缩放一起变（否则放大后信息块仍按旧宽度折行，右侧留一大条空）
            float contentW = (landscape ? PREVIEW_HEIGHT : PREVIEW_WIDTH) * LiveScale - 8f;
            float hintH = showHint ? MeasureHintHeight(info, contentW) : 0f;
            ApplyFrameSize(landscape, hintH, fitLandscapeArt: task);
            if (_hint != null)
            {
                _hint.Visible = showHint;
                _hint.Text = showHint ? info : "";
                _hint.CustomMinimumSize = new Vector2(contentW, hintH);
            }

            // 记住本次入参：`~` 开关在悬停期间被按下时原地重排（不必移开再移回）
            _curTemplate = template;
            _curInstance = inst;
            _curUid = uidOverride;

            _curAreaHint = areaHint;
            _curAnchor = anchorRect;
            _curSide = side;

            Visible = true;
            _frame.Visible = true;
            _side = side;
            PositionFrame(anchorRect);
        }

        /// <summary>
        /// 按**实际宽度**量出"测试信息"块需要多高（自动换行后的真实行高之和）。
        /// 不能写死两行：秘社卡的子类型（"秘社-法师结社/分支"）+ 玩家卡的领域可能换行，
        /// 写死就会把最后一行顶出面板底边（实测被切掉一半）。
        /// </summary>
        private float MeasureHintHeight(string info, float width)
        {
            if (_hint == null) return 2 * (_hintFontSize + 6);
            Font font = _hint.GetThemeFont("font");
            int fontSize = _hint.GetThemeFontSize("font_size");
            if (font == null || fontSize <= 0) return 2 * (_hintFontSize + 6);
            float h = font.GetMultilineStringSize(info, HorizontalAlignment.Center, width, fontSize).Y;
            return Mathf.Ceil(h) + 6f;   // +6：描边/阴影与上下留白
        }

        /// <summary>测试信息块的字号（`ApplyTextShadow` 用的同一个值）。</summary>
        private const int _hintFontSize = 11;

        /// <summary>
        /// 组装"测试信息"文本。口径＝**卡面上那批提示性文字**：
        /// 实例编号（`inst_N`，PM 命令 attach/seal 的目标）+ 类别 / 子类型（种族）/ 领域（玩家卡）；
        /// 秘社卡给秘社名 + 子类型；地区卡给需求势力 / 分数 / 子类别。
        /// 无任何可用信息时返回 null（浮层不加块）。
        /// </summary>
        private static string BuildTestInfo(BaseCardData template, CardInstance inst, string uidOverride)
        {
            string uid = !string.IsNullOrEmpty(uidOverride) ? uidOverride : inst?.UID;
            // 【2026-11-14·用户口径】按 `~` 时浮层要显示**卡片编号**（`JC001` 这种），
            // 并且和"实例编号"分开写清楚：编号说明"这是哪张牌"，实例说明"场上/区里的哪一个"
            // （PM 面板的 `attach / seal / move / kill` 要的是后者）。两者都缺才不加这一行。
            string code = TemplateCode(template);
            string head;
            if (string.IsNullOrEmpty(code)) head = string.IsNullOrEmpty(uid) ? null : "实例：" + uid;
            else if (string.IsNullOrEmpty(uid)) head = "编号：" + code;
            else head = "编号：" + code + " ｜ 实例：" + uid;
            string detail = null;

            if (template is PlayerCardData player)
            {
                // 子类型（种族）：静态模板顺序在前，运行时授予（如 JC030 的"吸血鬼"）追加在后；
                // 被"改写掉"的模板固有条目跳过 —— 与 `CardUI.RefreshSubCategoriesLabel` 同解。
                var subs = new List<string>();
                if (inst != null)
                {
                    foreach (string s in player.SubCategories)
                        if (inst.HasSubCategory(s)) subs.Add(s);
                    foreach (string s in inst.EffectiveSubCategories)
                        if (!subs.Contains(s)) subs.Add(s);
                }
                else
                {
                    foreach (string s in player.SubCategories) subs.Add(s);
                }

                var domainNames = new List<string>();
                if (inst != null)
                {
                    foreach (var d in inst.MagicDomains) domainNames.Add(DomainName(d));
                }
                else
                {
                    foreach (var d in player.MagicDomains) domainNames.Add(DomainName(d));
                }

                var cells = new List<string>
                {
                    CardUI.CategoryText(inst?.EffectiveCategoryFlag ?? player.CategoryFlag)
                };
                if (subs.Count > 0) cells.Add("子类型 " + string.Join("/", subs));
                if (domainNames.Count > 0) cells.Add("领域 " + string.Join("/", domainNames));
                detail = string.Join(" ｜ ", cells);
            }
            else if (template is CouncilCardData council)
            {
                // 卡名已在浮层标题行（`_caption`）里，这里不重复，避免信息行换行
                detail = string.IsNullOrEmpty(council.SubType) ? null : "子类型 " + council.SubType;
            }
            else if (template is AreaCardData area)
            {
                var cells = new List<string>
                {
                    "需求势力 " + area.RequiredPower,
                    "分数 " + area.Score,
                };
                if (area.SubCategories != null && area.SubCategories.Count > 0)
                    cells.Add("子类别 " + string.Join("/", area.SubCategories));
                detail = string.Join(" ｜ ", cells);
            }
            else
            {
                return null;
            }

            if (string.IsNullOrEmpty(head)) return detail;
            return string.IsNullOrEmpty(detail) ? head : head + "\n" + detail;
        }

        /// <summary>
        /// 模板 UID 的"编号"部分＝第一个下划线之前那段（`JC001_tonglingmaotouying` → `JC001`）。
        ///
        /// 与 `PMCommandManager.NormalizeCardCode` **同一口径**：服务端 `draw JC001` / `setassetfromdeck JC001`
        /// 认的就是这一段，所以浮层显示的编号必须与能敲进命令里的字符串一致，否则玩家会照着一个
        /// 抄不进去的编号去敲。无下划线时整串就是编号（旧数据/手搓模板的兜底）。
        /// Web 安全：`IndexOf(char)` 是序号路径，不走 ICU。
        /// </summary>
        private static string TemplateCode(BaseCardData template)
        {
            string uid = template?.UID;
            if (string.IsNullOrEmpty(uid)) return null;
            int idx = uid.IndexOf('_');
            return (idx > 0 ? uid.Substring(0, idx) : uid).Trim();
        }

        /// <summary>领域枚举 → 中文（与 `CardUI` 的领域标签同一份映射 `ArenaTexts.DomainCn`）。</summary>
        private static string DomainName(Script.Enums.MagicDomain d)
            => ArenaTexts.DomainCn.TryGetValue(d, out var cn) ? cn : d.ToString();

        /// <summary>隐藏浮层。</summary>
        public void HidePreview()
        {
            ClickPinned = false;
            if (_fingerA >= 0) _suppressMouseUntil = Time.GetTicksMsec() + 80;
            _fingerA = _fingerB = -1;
            if ((_reading || _actionBackdrop?.Visible == true) && _frame != null) _frame.Scale = Vector2.One;
            _actionBackdrop?.Hide();
            ClearActions();
            _reading = false;
            _pinStart = null;
            _current = null;
            CurrentOwner = null;
            _anchorProvider = null;
            _curTemplate = null;      // 不再跟随 `~` 开关重排（浮层已不可见）
            _curInstance = null;
            _curUid = null;
            _pointerPinned = false;
            _pointerGraceUntilMs = 0;
            ResetWheelZoomDwell();      // 收起即解除接管：下次悬浮要重新等 2s
            _dwellTemplate = null;
            _dwellInstance = null;
            _dwellUid = null;
            Visible = false;
            if (_frame != null) _frame.Visible = false;
        }

        // ============================================================
        // 指针保持（"从卡面滑到浮层上不关"，见上方段落注释）
        // ============================================================

        /// <summary>浮层矩形是否包含该全局点（含 6px 容差）。浮层自身 `Ignore` 收不到事件，只能几何判。</summary>
        public bool ContainsGlobalPoint(Vector2 globalPos)
            => IsShowing && (GetFrameGlobalRect().Grow(PointerHoldGrowPx).HasPoint(globalPos)
                || (_actionBackdrop?.Visible == true && _actionBackdrop.GetGlobalRect().HasPoint(globalPos)));

        /// <summary>归属卡被移出：能接力就挂起关闭（返回 true＝本次不关，交给每帧的指针轮询）。</summary>
        public bool TryHoldOnPointerExit()
        {
            if (ClickPinned) return true;
            // 总线上的 `Overlay` 可能是**已移出场景树**的悬挂引用（视图切换/测试收尾时不会立刻 Free）
            // ⇒ 先判在树再取鼠标：`GetGlobalMousePosition()` 在无 viewport 时会抛引擎 ERROR，
            // 而 `EngineErrorGate` 会把这条 ERROR 归因到当前测试套件，造成"用例全绿却 exit 1"。
            if (!IsInsideTree()) return false;
            return TryHoldOnPointerExitAt(GetGlobalMousePosition(), Time.GetTicksMsec());
        }

        /// <summary>同上，指针与时刻显式传入（headless 下拿不到真实鼠标位置，测试直接喂坐标）。</summary>
        internal bool TryHoldOnPointerExitAt(Vector2 pointer, ulong nowMs)
        {
            if (!KeepOpenWhilePointerInside || !IsShowing) return false;
            var frame = GetFrameGlobalRect();
            if (frame.Grow(PointerHoldGrowPx).HasPoint(pointer))
            {
                _pointerPinned = true;
                _pointerGraceUntilMs = 0;
                return true;
            }
            // 指针不在浮层边上（往别处走）⇒ 不接力：立刻关，绝不留过期卡面
            if (!frame.Grow(PointerReachPx).HasPoint(pointer)) return false;
            // 正穿过卡与浮层之间那 12px 空隙 ⇒ 给一段过桥宽限
            _pointerPinned = false;
            _pointerGraceUntilMs = nowMs + PointerHoldGraceMs;
            return true;
        }

        /// <summary>每帧推进指针保持（真实鼠标）。只在开关打开时介入，其它浮层零开销。</summary>
        private void TickPointerHold()
        {
            if (!KeepOpenWhilePointerInside) return;
            TickPointerHoldAt(GetGlobalMousePosition(), Time.GetTicksMsec());
        }

        /// <summary>同上，指针与时刻显式传入（测试用）。</summary>
        internal void TickPointerHoldAt(Vector2 pointer, ulong nowMs)
        {
            if (!KeepOpenWhilePointerInside || !IsShowing)
            {
                _pointerPinned = false;
                _pointerGraceUntilMs = 0;
                return;
            }

            // 只有收到源卡退出事件后才能进入过桥状态，浮层与源卡重叠不会自行锁住。
            if (!_pointerPinned && _pointerGraceUntilMs == 0) return;
            if (ContainsGlobalPoint(pointer))
            {
                _pointerPinned = true;
                _pointerGraceUntilMs = 0;
                return;
            }

            // ② 还没到浮层上：过桥宽限内继续等，超时才关
            if (!_pointerPinned)
            {
                if (_pointerGraceUntilMs == 0 || nowMs < _pointerGraceUntilMs) return;
                _pointerGraceUntilMs = 0;
                HidePreview();
                return;
            }

            // ③ 钉住之后又移开：回到原卡上不算离开（`MouseEntered` 会重弹，这里先兜一层防闪）
            if (AnchorRectNow().Grow(PointerHoldGrowPx).HasPoint(pointer)) return;
            _pointerPinned = false;
            HidePreview();
        }

        /// <summary>当前锚点矩形（手牌会随放大/回落逐帧变；静止卡直接用 Show 时的矩形）。</summary>
        private Rect2 AnchorRectNow() => _anchorProvider != null ? _anchorProvider() : _curAnchor;

        /// <summary>锚点跟随：浮层可见期间每帧按 `_anchorProvider` 重算位置（见 `TrackAnchor`）。</summary>
        public override void _Process(double delta)
        {
            if (CurrentOwner is Control source && (!IsInstanceValid(source) || !source.IsVisibleInTree()))
            {
                HidePreview();
                return;
            }
            TickWheelZoomDwell();   // 【2026-11-22】滚轮接管前的"静止 2s"计时（见上方段落注释）
            if (ClickPinned)
            {
                if (CurrentOwner is CardUI card && !card.VisualFaceUp) HidePreview();
                return;
            }
            if (KeepOpenWhilePointerInside && IsShowing && IsInsideTree())
            {
                // 浮层忽略鼠标。穿过旧预览时，以其下真实命中的牌为准，补上漏掉的进入事件。
                CardPreviewBus.RefreshHoveredCard(this, GetViewport().GuiGetHoveredControl());
            }
            TickPointerHold();   // 【2026-11-20】"指针停在浮层上就不关"（仅总线驱动的单卡浮层开启）
            if (_anchorProvider == null || _frame == null || !_frame.Visible) return;
            // 钉住期间**不再跟锚点**：卡离场后会缩回静止尺寸/落回原位，跟过去等于把浮层从指针底下拖走，
            // 下一帧就判成"指针离开了浮层"⇒ 刚停留就闪没。指针回到原卡时 `MouseEntered` 会重弹并解除钉住。
            if (_pointerPinned) return;
            var rect = _anchorProvider();
            if (rect.Size.X > 0.5f && rect.Size.Y > 0.5f) PositionFrame(rect);
        }

        /// <summary>
        /// 把浮层放到被悬浮卡的一侧（按侧别算，贴边翻边，最后钳进视口）。
        /// 【2026-10-21】旧实现写死 `x = anchor.X + 110`、`y = anchor.Y - 40`（注释按"卡宽 100"写），
        /// 实际卡面 140×196、地区卡 196×140 ⇒ 浮层明显偏右压住自己。改为按**真实视觉矩形**计算，
        /// 算式抽成纯函数 `ComputeFramePosition` 以便 headless 断言。
        /// </summary>
        private void PositionFrame(Rect2 anchor)
        {
            if (_frame == null) return;
            var size = new Vector2(_frameW, _frameH);
            var viewport = GetViewportRect().Size;
            if (ProtectedPopover == null)
            {
                _frame.GlobalPosition = ComputeFramePosition(anchor, size, viewport, _side);
                return;
            }

            size = _frame.Size;
            Rect2 placement = PlaceOutsidePopover(anchor, size, viewport, ProtectedPopover());
            _frame.Scale = Vector2.One * Mathf.Max(0.01f, placement.Size.X / size.X);
            _frame.Modulate = placement.HasArea() ? Colors.White : Colors.Transparent;
            _frame.GlobalPosition = placement.Position;
        }

        internal static Rect2 PlaceOutsidePopover(Rect2 anchor, Vector2 size, Vector2 viewport, Rect2 popover)
        {
            var bounds = new Rect2(Vector2.One * 8f, viewport - Vector2.One * 16f);
            var obstacle = popover.Grow(12f).Intersection(bounds);
            if (!obstacle.HasArea())
                return new Rect2(ComputeFramePosition(anchor, size, viewport, PreviewSide.Right), size);

            Rect2[] spaces =
            {
                new(obstacle.End.X, bounds.Position.Y, bounds.End.X - obstacle.End.X, bounds.Size.Y),
                new(bounds.Position.X, bounds.Position.Y, obstacle.Position.X - bounds.Position.X, bounds.Size.Y),
                new(bounds.Position.X, bounds.Position.Y, bounds.Size.X, obstacle.Position.Y - bounds.Position.Y),
                new(bounds.Position.X, obstacle.End.Y, bounds.Size.X, bounds.End.Y - obstacle.End.Y),
            };
            Rect2 best = default;
            float bestScale = 0.5f;
            foreach (var space in spaces)
            {
                float scale = Mathf.Min(1f, Mathf.Min(space.Size.X / size.X, space.Size.Y / size.Y));
                if (scale <= bestScale) continue;
                var resized = size * scale;
                var centered = anchor.GetCenter() - resized / 2f;
                var position = centered.Clamp(space.Position, space.End - resized);
                best = new Rect2(position, resized);
                if (scale >= 1f) break;
                bestScale = scale;
            }
            return best;
        }

        /// <summary>
        /// 纯函数：给定锚点矩形 / 浮层尺寸 / 视口尺寸 / 侧别，算出浮层全局左上角。
        /// 规则：
        ///  · `Right`：`x = anchor.End.X + Gap`；右侧放不下则翻到左侧（`anchor.X - w - Gap`）；
        ///  · `Left` ：恒定放左侧；
        ///  · `Above`：`x` 与卡水平居中对齐、`y = anchor.Y - h - Gap`；
        ///  · 最后统一钳进 `[8, 视口 - 尺寸 - 8]`。
        /// </summary>
        public static Vector2 ComputeFramePosition(Rect2 anchor, Vector2 frameSize, Vector2 viewportSize,
            PreviewSide side)
        {
            const float Gap = 12f;
            float w = frameSize.X, h = frameSize.Y;
            float x, y;

            switch (side)
            {
                case PreviewSide.Above:
                    x = anchor.Position.X + (anchor.Size.X - w) / 2f;   // 与卡水平居中
                    y = anchor.Position.Y - h - Gap;
                    break;

                case PreviewSide.Left:
                    x = anchor.Position.X - w - Gap;
                    y = anchor.Position.Y + (anchor.Size.Y - h) / 2f;
                    break;

                default: // Right
                    x = anchor.End.X + Gap;
                    if (x + w > viewportSize.X - 8f)                    // 右边放不下 → 翻到左边
                    {
                        x = anchor.Position.X - w - Gap;
                        y = anchor.Position.Y + (anchor.Size.Y - h) / 2f;
                    }
                    else
                    {
                        y = anchor.Position.Y + (anchor.Size.Y - h) / 2f;
                    }
                    break;
            }

            x = Mathf.Clamp(x, 8f, Mathf.Max(8f, viewportSize.X - w - 8f));
            y = Mathf.Clamp(y, 8f, Mathf.Max(8f, viewportSize.Y - h - 8f));
            return new Vector2(x, y);
        }

        /// <summary>
        /// 按卡种切换浮层尺寸：竖卡 260×364、地区卡（横版）364×260，另加 `hintHeight`
        /// （`~` 打开时的测试信息块，关闭时为 0）。
        /// <para>【2026-10-31】不再是"尺寸没变就不动"：测试信息块有无会让高度变化，
        /// 且卡图必须**让出**这块高度（否则文字被挤出面板/盖住卡图），故每次都重算。</para>
        /// <para>【2026-11-20】新增两条：① 乘上共享的滚轮缩放（`UserZoom`）；② **高度硬上限＝视口 2/3**
        /// （用户口径），越界时按比例回缩 —— 上限在这里兜而不是只靠 `MaxUserZoom`，因为横版框
        /// 与带测试信息块的框高度都不等于 364，单看比例算不准。</para>
        /// </summary>
        private void ApplyFrameSize(bool landscape, float hintHeight = 0f, bool fitLandscapeArt = false)
        {
            float scale = LiveScale;
            float w = (landscape ? PREVIEW_HEIGHT : PREVIEW_WIDTH) * scale;
            float h = (landscape ? PREVIEW_WIDTH : PREVIEW_HEIGHT) * scale + hintHeight;

            float viewportH = GetViewportRect().Size.Y;
            float maxH = viewportH > 1f ? viewportH * MaxViewportFraction : 0f;
            if (maxH > 1f && h > maxH)
            {
                float k = maxH / h;
                w *= k;
                h *= k;
            }

            _frameW = w;
            _frameH = h;
            if (_frame != null)
            {
                _frame.CustomMinimumSize = new Vector2(w, h);
                _frame.Size = new Vector2(w, h);
            }
            // 卡图让出"标题行(约 30px) + 测试信息块"的高度。
            // 多让 10px：`PanelContainer` 默认主题样式自带内边距，卡图/标题/信息块三者
            // 的最小高度之和会略微超出内容区 ⇒ 贴底那行被面板边缘切掉一半（实测）。
            // 回缩后 h 可能小于"标题 + 信息块"，故下限压到 32px（宁可变矮，不给负尺寸）。
            if (_image != null)
            {
                float imgH = Mathf.Max(32f, h - 30f - hintHeight - (hintHeight > 0f ? 10f : 0f));
                float imgW = Mathf.Max(24f, w - 8f);
                _image.SizeFlagsHorizontal = fitLandscapeArt ? SizeFlags.ShrinkCenter : SizeFlags.Fill;
                if (fitLandscapeArt)
                {
                    const float ratio = AreaCardUI.CARD_WIDTH / AreaCardUI.CARD_HEIGHT;
                    imgW = Mathf.Min(imgW, imgH * ratio);
                    imgH = imgW / ratio;
                }
                _image.CustomMinimumSize = new Vector2(imgW, imgH);
            }
        }
    }
}
