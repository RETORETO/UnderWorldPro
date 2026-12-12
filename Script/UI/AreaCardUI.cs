using Godot;
using Script.Data.Cards;

namespace Script.UI
{
    public partial class AreaCardUI : Control
    {
        internal bool KeepPrintedFace { get; set; }
        // ---------- 尺寸（唯一真源） ----------
        /// <summary>地区卡尺寸：地区卡图是 560×400（1.4:1）的**横向**卡，故与玩家卡（140×196 竖卡）不同源。
        /// 196×140 恰好保持 1.4:1，且争夺区槽 480×540 里上下各留 200 高，正好容纳 196 高的角色卡。</summary>
        public const float CARD_WIDTH = 196f;
        public const float CARD_HEIGHT = 140f;
        // ---------- 导出的子节点引用（对应 AreaCardUI 场景结构） ----------
        [Export] private TextureRect _cardImage;          // CardImage
        [Export] private Label _nameLabel;                // NameLabel
        [Export] private Label _powerLabel;               // PowerLabel
        [Export] private Label _scoreLabel;               // ScoreLabel
        [Export] private Label _marksLabel;               // MarksLabel

        [Export] private TextureRect _frontface;          // 正面卡图（当前未使用）
        [Export] private TextureRect _backface;           // 背面卡图（小尺寸备用）
        [Export] private TextureRect _background;         // 卡背底图（Background 节点）

        // ---------- 信号 ----------
        [Signal] public delegate void AreaCardClickedEventHandler(AreaCardUI cardUI);
        [Signal] public delegate void AreaCardDragStartedEventHandler(AreaCardUI cardUI);
        [Signal] public delegate void AreaCardDragEndedEventHandler(AreaCardUI cardUI, bool dropped);

        // ---------- 数据 ----------
        private AreaCardData _data;
        public AreaCardData Data => _data;

        /// <summary>
        /// 【2026-10-31】本卡对应的**地区实例 UID**（`inst_N`，与 `CardInstance.UID` 同值）。
        /// 地区卡在 UI 上只有模板（`AreaCardData`），没有 `CardInstance`，但悬浮浮层在 `~` 打开时
        /// 要显示"实例编号"（PM 命令 `kill/attach` 的定位依据）⇒ 由宿主 `AreaSlot` 在 Setup 时补写。
        /// 空串＝未知（分数区的地区卡面等），浮层就不显示编号行。
        /// </summary>
        public string InstanceUid { get; set; } = "";

        // ---------- 【2026-10-20】地区卡新增角标 ----------
        /// <summary>势力点角标（"红方势力：X" / "蓝方势力：X"）：代码创建，走封/附同款角标风格。</summary>
        private Label _influenceLabel;
        /// <summary>当前势力方（0＝无、1＝红方、2＝蓝方）——用于翻面/开关变化时恢复显隐。</summary>
        private int _influenceSide;

        /// <summary>
        /// 【毁灭标记·2026-11-22 用户口径】地区上的"已毁灭"文字角标。
        ///
        /// 卡文口径：「毁灭的效果是在地区放置一个毁灭标记，**有毁灭标记的地区是被毁灭的地区**」
        /// ⇒ 判据唯一收口 `AreaManager.IsAreaDestroyed`（读地区卡实例的 `Counters["毁灭标志"]`），
        /// 本控件只负责**把它显示出来** —— 玩家必须能从盘面一眼看出"这个地区已经废了"，
        /// 否则 JZ032「若位于已毁灭的地区」之类的前提在 UI 上完全不可读。
        ///
        /// 位置（用户原话）：**地区居中的位置显示文字**；若同时有势力标记，则**显示在势力标记下方**。
        /// 势力标记（`_influenceLabel`）本身就在正中（136×22，±11）⇒ 有势力时毁灭文字下移到
        /// `13..35`，无势力时占据正中 `-11..11`。位置由 `RelayoutBadges()` 统一决定（两处调用不各算一份）。
        /// </summary>
        private Label _destroyLabel;
        /// <summary>本地区是否已毁灭（`UpdateDestroyed` 写入；翻面时用来恢复显隐）。</summary>
        private bool _destroyed;
        /// <summary>
        /// 【JZ-RF03·2026-11-23】地区上的"时间标志：N"角标（JZ036 血祭「在该地区放置 X 个时间标志」）。
        ///
        /// 服务端早已把地区卡实例的 `Counters` 下发到快照（`AreaManager.ToSnapshot`），客户端也还原进了实例，
        /// 但旧 UI 只把"毁灭布尔"投给地区控件 ⇒ 玩家放完时间标志**盘面上完全看不到**，
        /// 而"该地区有四个或更多时间标志"又是血祭后半段的判定条件。本角标只显示数量，
        /// 判据仍由调用方从模型取（`AreaManager.GetAreaCounter`），控件不猜标志语义。
        /// 位置：排在"已毁灭"文字下方一行（两者互不遮挡，见 `RelayoutBadges`）。
        /// </summary>
        private Label _timeMarkLabel;
        /// <summary>地区时间标志数量（0＝不显示）。</summary>
        private int _timeMarkCount;
        /// <summary>正/背面状态（`SetFace` 无 `IsFaceUp` 属性，故自己记一份）。</summary>
        private bool _isFaceUp = true;

        /// <summary>当前画着的面（起点采集要用：`CardPose.FaceUp`）。</summary>
        public bool IsFaceUp => _isFaceUp;

        /// <summary>
        /// 【2026-11-04·M4】平滑目标（换区飞行）。
        ///
        /// 为什么地区卡要自带一个目标位、而玩家卡不用：`CardUI` 的归位插值是"`TargetPosition` 由排版写死、
        /// `_Process` 每帧 Lerp"；地区卡的位置由 `AreaSlot` 的锚点铺满决定，没有"目标位"这个概念，
        /// 也没有归位插值。给它补一个**可选**目标位，就能让"赢取地区飞进分数区 / 新地区从世界牌堆飞入"
        /// 复用同一套观感，而不必改造 `AreaSlot` 的定位结构。
        /// 由 `ArenaOl` 在**全部排版之后**写入（否则写进去的是排版前的陈旧位）。
        /// </summary>
        public Vector2? SmoothTarget { get; set; }

        /// <summary>
        /// 【2026-10-20·用户口径】文字底衬面板（`AreaCardDisplay`）。
        /// 它是 Godot 默认主题的 `Panel`＝半透明深灰块，原本给"提示性文字"当底衬；
        /// 文字默认隐藏后**只剩这块灰底** ⇒ 整张地区卡看着像蒙了一层灰。故与文字同开关：
        /// 只有打开 GM 输入框（文字要显示）时才显示底衬，平时完全透明。
        /// </summary>
        private Control _display;

        // ---------- 交互状态 ----------
        private bool _isDragging;
        private Vector2 _dragOffset;
        private Vector2 _initialPosition;

        // ---------- 卡背缓存 ----------
        private static Texture2D _cachedBackTexture;

        // ============================================================
        // 生命周期
        // ============================================================
        public override void _Ready()
        {
            CheckExports();
            EnsureInfluenceLabel();
            _display = GetNodeOrNull<Control>("AreaCardDisplay");
            CardTextVisibility.Changed += OnCardTextVisibilityChanged;
            SetFace(false); // 默认显示背面（安全起见）

            // 地区卡拖拽已禁用，仅手牌可拖拽（如需恢复取消下一行注释）
            // GuiInput += OnGuiInput;

            // 【2026-10-20·用户口径】地区卡接入鼠标悬浮整卡图（与 `CardUI`/`CouncilCardUI` 同款体验）。
            // 地区卡图是 560×400 横版，浮层会按卡种自动切横版框（见 `CardHoverPreview.ApplyFrameSize`）。
            MouseEntered += OnMouseEnteredPreview;
            MouseExited += OnMouseExitedPreview;

        }

        public override void _ExitTree()
        {
            CardTextVisibility.Changed -= OnCardTextVisibilityChanged;
        }

        private void OnCardTextVisibilityChanged() => SetFace(_isFaceUp);

        private void OnMouseEnteredPreview()
        {
            if (!_isFaceUp) return;
            // 【2026-10-21】策略表：争夺区槽位 / 分数区赢取地区 = 放大 + 浮层；世界牌堆 = 不响应；
            // 堆叠面板副本 = 只弹浮层（见 `CardHoverPolicy.ForAreaCard`）。
            var style = CardHoverPolicy.ForAreaCard(this);
            _hoverStyle = style;
            if (!style.Scale && !style.Preview) return;

            if (style.Scale)
            {
                // 以中心为缩放原点（本卡在槽里铺满容器，从左上角放大会整体偏右下）
                if (!_hoverPivotApplied)
                {
                    _hoverSavedPivot = PivotOffset;
                    _hoverPivotApplied = true;
                    PivotOffset = Size / 2f;
                }
                _hoverTarget = 1;
            }

            if (style.Preview && _data != null)
            {
                CardPreviewBus.RequestHover(this, _data, GetVisualGlobalRect(), style.Side);
                if (style.Scale) CardPreviewBus.TrackAnchor(this, _anchorProvider ??= GetVisualGlobalRect);
            }
        }

        private void OnMouseExitedPreview()
        {
            _hoverTarget = 0;
            CardPreviewBus.EndHover(this);
        }

        // ---------- 悬停表现（与 CardUI 同口径） ----------
        private HoverStyle _hoverStyle = HoverStyle.AreaCard;
        private float _hoverT;
        private int _hoverTarget;
        private int _hoverSavedZ;
        private bool _hoverSavedZRel;
        private bool _hoverZApplied;
        private bool _hoverApplied;
        private Vector2 _hoverSavedPivot;
        private bool _hoverPivotApplied;
        private System.Func<Rect2> _anchorProvider;
        public float RestVisualScale { get; private set; } = 1f;

        public void SetRestVisualScale(float scale)
        {
            RestVisualScale = scale;
            ResetVisualScale();
        }

        internal void ResetVisualScale() => Scale = Vector2.One * RestVisualScale;

        /// <summary>
        /// 【2026-10-21】地区卡的悬停动画。注意：地区卡父节点 `AreaSlot` 自身带 z（100~199），
        /// 若继续用**相对层** +45，会算成 145 而压不住相邻槽位 ⇒ 悬停期间改成**绝对层**
        /// `Layers.CardBase + 45`（345，低于拖拽层 400、远低于浮层 830），松手恢复原样。
        /// </summary>
        private void UpdateHoverVisual(float delta)
        {
            if (_hoverTarget == 0 && _hoverT <= 0.001f && !_hoverApplied && !_hoverZApplied) return;  // 常态零开销
            _hoverT = Mathf.MoveToward(_hoverT, _hoverTarget, delta * 8f);

            if (_hoverT > 0.001f)
            {
                float s = 1f + (_hoverStyle.ScaleMax - 1f) * _hoverT;
                Scale = Vector2.One * (RestVisualScale * s);
                _hoverApplied = true;
                if (!_hoverZApplied)
                {
                    _hoverSavedZ = ZIndex;
                    _hoverSavedZRel = ZAsRelative;
                    _hoverZApplied = true;
                    ZAsRelative = false;
                    ZIndex = Layers.CardBase + 45;
                }
            }
            else
            {
                if (_hoverApplied) { ResetVisualScale(); _hoverApplied = false; }
                if (_hoverZApplied)
                {
                    ZIndex = _hoverSavedZ;
                    ZAsRelative = _hoverSavedZRel;
                    _hoverZApplied = false;
                }
                if (_hoverPivotApplied) { PivotOffset = _hoverSavedPivot; _hoverPivotApplied = false; }
            }
        }

        public override void _Process(double delta)
        {
            StepSmoothMove((float)delta);
            UpdateHoverVisual((float)delta);
        }

        /// <summary>
        /// 【2026-11-04·M4】朝 `SmoothTarget` 归位（帧率无关，与 `CardUI` 同一套 `StepFactor`）。
        /// 与悬停缩放互不影响：一个写位置、一个写 Scale。
        /// </summary>
        private void StepSmoothMove(float delta)
        {
            if (!SmoothTarget.HasValue) return;

            Vector2 goal = SmoothTarget.Value;
            GlobalPosition = GlobalPosition.Lerp(goal, CardMoveAnim.StepFactor(0.15f, delta));
            if (GlobalPosition.DistanceTo(goal) <= CardMoveAnim.ArriveEpsilon)
            {
                GlobalPosition = goal;
                SmoothTarget = null;   // 到位即停：常态零开销
            }
        }

        /// <summary>真实视觉包围盒（与 `CardUI.GetVisualGlobalRect` 同款：旋转/缩放后的 AABB）。</summary>
        public Rect2 GetVisualGlobalRect() => CardLayoutHelper.VisualGlobalRect(this);

        /// <summary>
        /// 【2026-10-20】创建"势力点"角标。只在没有时创建一次，之后只改文本/颜色/显隐。
        ///
        /// 【2026-10-22·用户口径】**位置改为地区卡正中**（原为右下角）。
        /// 原因：右下角与下半区的「调查/战斗/势力」统计行、以及 `MarksLabel`（P1/P2 计数）抢同一块地方；
        /// 统计行本轮已移进地区卡内部底边（见 `Scenes/UI/AreaSlot.tscn`），角标挪到中央才不与它重叠。
        /// 尺寸仍为 136×22（够放"红方势力：99"，12px 字号），锚点四边取 0.5 以中心对称偏移。
        /// </summary>
        private void EnsureInfluenceLabel()
        {
            if (_influenceLabel != null && GodotObject.IsInstanceValid(_influenceLabel)) return;
            _influenceLabel = new Label
            {
                Name = "__InfluenceBadge",
                MouseFilter = MouseFilterEnum.Ignore,   // 纯显示：不抢点击/hover
                AnchorLeft = 0.5f, AnchorTop = 0.5f,
                AnchorRight = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -68f, OffsetTop = -11f,
                OffsetRight = 68f, OffsetBottom = 11f,
                ZAsRelative = true,
                ZIndex = 1,
            };
            CardBadgeStyle.Apply(_influenceLabel);
            _influenceLabel.Visible = false;
            AddChild(_influenceLabel);
        }

        /// <summary>
        /// 【2026-10-20·用户口径】势力点改为「红方势力：X」/「蓝方势力：X」，走封/附同款角标风格。
        /// 规则上红蓝不可能同时在同区有势力（`AreaManager.AddPowerMark` 先抵扣对方），故**只显示非零的那一方**；
        /// 两方都为 0 时不显示。
        /// <para>注意：本方法吃的是**座位原始值**（p1＝红方/座位1、p2＝蓝方/座位2），
        /// **不得**按镜像视图交换——"红方"是绝对身份，不是"本方/对手"。</para>
        /// </summary>
        public void UpdateInfluence(int redSide, int blueSide)
        {
            EnsureInfluenceLabel();
            if (_influenceLabel == null) return;

            if (redSide > 0)
            {
                _influenceSide = 1;
                _influenceLabel.Text = $"红方势力：{redSide}";
                CardBadgeStyle.Apply(_influenceLabel, CardBadgeStyle.BadgeFontSize, CardBadgeStyle.BadgeOutline,
                    CardBadgeStyle.RedSide);
            }
            else if (blueSide > 0)
            {
                _influenceSide = 2;
                _influenceLabel.Text = $"蓝方势力：{blueSide}";
                CardBadgeStyle.Apply(_influenceLabel, CardBadgeStyle.BadgeFontSize, CardBadgeStyle.BadgeOutline,
                    CardBadgeStyle.BlueSide);
            }
            else
            {
                _influenceSide = 0;
                _influenceLabel.Text = "";
            }
            _influenceLabel.Visible = _isFaceUp && _influenceSide != 0;
            RelayoutBadges();   // 势力标记出现/消失 ⇒ 毁灭文字要跟着换位（居中 ↔ 下方）
        }

        /// <summary>创建"已毁灭"文字角标（只在没有时创建一次）。</summary>
        private void EnsureDestroyLabel()
        {
            if (_destroyLabel != null && GodotObject.IsInstanceValid(_destroyLabel)) return;
            _destroyLabel = new Label
            {
                Name = "__DestroyBadge",
                MouseFilter = MouseFilterEnum.Ignore,
                AnchorLeft = 0.5f, AnchorTop = 0.5f,
                AnchorRight = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -68f, OffsetTop = -11f,
                OffsetRight = 68f, OffsetBottom = 11f,
                ZAsRelative = true,
                ZIndex = 1,          // 与势力角标同层；两者不重叠（下方见 RelayoutBadges）
            };
            CardBadgeStyle.Apply(_destroyLabel, CardBadgeStyle.BadgeFontSize, CardBadgeStyle.BadgeOutline,
                CardBadgeStyle.Neutral);
            _destroyLabel.Visible = false;
            AddChild(_destroyLabel);
        }

        /// <summary>
        /// 【毁灭·2026-11-22】更新"已毁灭"显示。
        ///
        /// **只吃布尔**（由调用方从 `AreaManager.IsAreaDestroyed` 取值）：本控件不去猜"哪个标志算毁灭"，
        /// 判据与 `EffectData.AreaTargetDestroyedOnly` / `PrereqKind.SelfAreaDestroyed` 同源。
        /// </summary>
        public void UpdateDestroyed(bool destroyed)
        {
            EnsureDestroyLabel();
            if (_destroyLabel == null) return;
            _destroyed = destroyed;
            _destroyLabel.Text = destroyed ? "已毁灭" : "";
            RelayoutBadges();
            _destroyLabel.Visible = _isFaceUp && destroyed;
        }

        /// <summary>测试观测口：毁灭角标当前是否可见 / 文本（headless 用例不读渲染，读这两个）。</summary>
        public bool DestroyBadgeVisible => _destroyLabel != null && GodotObject.IsInstanceValid(_destroyLabel)
                                           && _destroyLabel.Visible;
        /// <summary>测试观测口：毁灭角标文本。</summary>
        public string DestroyBadgeText => _destroyLabel != null && GodotObject.IsInstanceValid(_destroyLabel)
                                          ? _destroyLabel.Text : "";
        /// <summary>测试观测口：毁灭角标的纵向位置（有势力标记时应在下方，否则居中）。</summary>
        public Vector2 DestroyBadgeOffsetTop => _destroyLabel != null && GodotObject.IsInstanceValid(_destroyLabel)
            ? new Vector2(_destroyLabel.OffsetLeft, _destroyLabel.OffsetTop) : Vector2.Zero;

        /// <summary>
        /// 【JZ-RF03·2026-11-23】更新地区"时间标志"角标（只吃数量，判据在调用方）。
        /// `count &lt;= 0` ⇒ 隐藏（标志归零后必须立刻消失，不能留一个"时间标志：0"）。
        /// </summary>
        public void UpdateTimeMark(int count)
        {
            EnsureTimeMarkLabel();
            if (_timeMarkLabel == null) return;
            _timeMarkCount = count > 0 ? count : 0;
            _timeMarkLabel.Text = _timeMarkCount > 0 ? $"时间标志：{_timeMarkCount}" : "";
            RelayoutBadges();
            _timeMarkLabel.Visible = _isFaceUp && _timeMarkCount > 0;
        }

        private void EnsureTimeMarkLabel()
        {
            if (_timeMarkLabel != null && GodotObject.IsInstanceValid(_timeMarkLabel)) return;
            _timeMarkLabel = new Label
            {
                Name = "__TimeMarkBadge",
                MouseFilter = MouseFilterEnum.Ignore,
                AnchorLeft = 0.5f, AnchorTop = 0.5f,
                AnchorRight = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -68f, OffsetTop = 37f,
                OffsetRight = 68f, OffsetBottom = 59f,
                ZAsRelative = true,
                ZIndex = 1,
            };
            CardBadgeStyle.Apply(_timeMarkLabel, CardBadgeStyle.BadgeFontSize, CardBadgeStyle.BadgeOutline,
                CardBadgeStyle.Gold);
            _timeMarkLabel.Visible = false;
            AddChild(_timeMarkLabel);
        }

        /// <summary>测试观测口：时间标志角标是否可见 / 文本。</summary>
        public bool TimeMarkBadgeVisible => _timeMarkLabel != null && GodotObject.IsInstanceValid(_timeMarkLabel)
                                             && _timeMarkLabel.Visible;
        public string TimeMarkBadgeText => _timeMarkLabel != null && GodotObject.IsInstanceValid(_timeMarkLabel)
                                           ? _timeMarkLabel.Text : "";
        /// <summary>测试观测口：时间标志角标的纵向区间（用于断言不与势力/毁灭角标重叠）。</summary>
        public Vector2 TimeMarkBadgeOffsetTop => _timeMarkLabel != null && GodotObject.IsInstanceValid(_timeMarkLabel)
            ? new Vector2(_timeMarkLabel.OffsetTop, _timeMarkLabel.OffsetBottom) : Vector2.Zero;

        /// <summary>
        /// 两个中央角标的**互让位置**（唯一实现）：
        ///  · 有势力标记 ⇒ 势力占正中（-11..11），毁灭文字下移到 13..35；
        ///  · 无势力标记 ⇒ 毁灭文字自己占正中（-11..11）；
        ///  · 时间标志永远排在"毁灭文字"的下方一行（无毁灭时紧跟其后），两者不重叠。
        /// </summary>
        private void RelayoutBadges()
        {
            float y = _isFaceUp && _influenceSide != 0 ? 13f : -11f;
            if (_destroyLabel != null && GodotObject.IsInstanceValid(_destroyLabel))
            {
                _destroyLabel.OffsetTop = y;
                _destroyLabel.OffsetBottom = y + 22f;
            }
            // 【JZ-RF03】时间标志排在"毁灭文字**实际显示**"的下一行：没毁灭时不留空行（否则居中位置空一格）。
            if (_destroyed) y += 24f;
            if (_timeMarkLabel != null && GodotObject.IsInstanceValid(_timeMarkLabel))
            {
                _timeMarkLabel.OffsetTop = y;
                _timeMarkLabel.OffsetBottom = y + 22f;
            }
        }

        // ============================================================
        // 核心方法
        // ============================================================
        /// <summary>
        /// 设置地区卡数据并显示正面
        /// </summary>
        public void Setup(AreaCardData data, string instanceUid = null)
        {
            // null＝"不声明实例身份"（`RefreshDisplay` 重刷时保持原值）；空串＝明确清空
            if (instanceUid != null) InstanceUid = instanceUid;
            if (data == null)
            {
                _data = null;
                ClearLabels();
                SetFace(false);
                return;
            }

            _data = data;

            // 名称
            if (_nameLabel != null)
                _nameLabel.Text = data.CardName ?? "未知地区";

            // 势力值（RequiredPower）
            if (_powerLabel != null)
                _powerLabel.Text = data.RequiredPower > 0 ? data.RequiredPower.ToString() : "—";

            // 分数（来自 BaseCardData.Score）
            if (_scoreLabel != null)
                _scoreLabel.Text = data.Score.ToString();

            // 标记/效果（WinTriggerEffect）
            if (_marksLabel != null)
                _marksLabel.Text = string.IsNullOrEmpty(data.WinTriggerEffect) ? "无效果" : data.WinTriggerEffect;

            // ---------- 加载正面卡图 ----------
            // 注意：地区卡资源（AreaCards/xxx.jpg）本身就是完整正面，只赋给 CardImage 即可
            if (_cardImage != null)
            {
                bool task = (data.Category & Script.Enums.CardCategory.QuestLand) == Script.Enums.CardCategory.QuestLand;
                TaskCardPresentation.SetOrientation(_cardImage, task ? true : null);
                if (!KeepPrintedFace) BattleCardPlate.Attach(_cardImage).SetLand(task);
                string imagePath = CardArtPath.ForArea(data);
                if (string.IsNullOrEmpty(imagePath))
                {
                    GD.PrintErr($"[AreaCardUI] 地区卡 {data.CardName} 的 CardImagePath 为空，使用默认占位图");
                    _cardImage.Modulate = new Color(0.8f, 0.8f, 0.8f);
                }
                else
                {
                    // 【A-2】走 CardArtStore（Web 上异步到货再贴；取不到就留占位灰，不抛异常）。
                    var img = _cardImage;
                    img.Modulate = new Color(0.8f, 0.8f, 0.8f);
                    CardArtStore.Request(imagePath, texture =>
                    {
                        if (texture == null) return;
                        if (!GodotObject.IsInstanceValid(img)) return;
                        TaskCardPresentation.SetTexture(img, texture);
                        img.Modulate = Colors.White;
                    });
                }
            }

            // ---------- 加载背面卡图（缓存） ----------
            if (_backface != null)
            {
                if (_cachedBackTexture == null)
                {
                    string backPath = "res://Assets/CardBacks/card_back.jpg"; // 可替换为地区卡专用背
                    _cachedBackTexture = ResourceLoader.Load<Texture2D>(backPath);
                    if (_cachedBackTexture == null)
                        GD.PrintErr($"[AreaCardUI] 卡背加载失败: {backPath}");
                }
                _backface.Texture = _cachedBackTexture;
            }

            SetFace(true); // 默认显示正面
        }

        /// <summary>
        /// 【2026-11·堆叠区】只按**卡图路径**显示正面（不依赖 `AreaCardData`）。
        ///
        /// 用途：联机堆叠区拿不到 `AreaCardData` 模板（地区卡已进计分区），服务端只下发
        /// `StackEntrySnap.SourceArtPath`。设置卡图与正面即可，名称/分数等提示文字默认隐藏。
        /// </summary>
        public void SetupImage(string imagePath)
        {
            if (string.IsNullOrEmpty(imagePath)) return;
            string uid = System.IO.Path.GetFileNameWithoutExtension(imagePath);
            var template = Script.IO.CardTemplateLookup.ResolveByUid(uid);
            var area = template as AreaCardData ?? (template as PlayerCardData)?.GetTaskAreaView();
            if (area != null)
            {
                Setup(area);
                return;
            }
            if (_cardImage != null)
            {
                // 【A-2】走 CardArtStore（同上：Web 异步到货再贴）。
                var img = _cardImage;
                TaskCardPresentation.SetOrientation(img, true);
                if (!KeepPrintedFace) BattleCardPlate.Attach(img).SetLand(false);
                img.Modulate = new Color(0.8f, 0.8f, 0.8f);
                CardArtStore.Request(imagePath, texture =>
                {
                    if (texture == null) return;
                    if (!GodotObject.IsInstanceValid(img)) return;
                    TaskCardPresentation.SetTexture(img, texture);
                    img.Modulate = Colors.White;
                });
            }
            SetFace(true);
        }

        /// <summary>
        /// 切换正面/背面显示
        /// </summary>
        public void SetFace(bool isFaceUp)
        {
            _isFaceUp = isFaceUp;
            if (_frontface != null) _frontface.Visible = false;       // 当前未使用，避免重复显示
            if (_backface != null) _backface.Visible = !isFaceUp;
            if (_cardImage != null) _cardImage.Visible = isFaceUp;      // 正面完整卡图
            if (_background != null) _background.Visible = !isFaceUp;   // 卡背底图，正面时隐藏

            // 【2026-10-20·用户口径】地区卡上的名称/需求势力/分数/效果说明全是"与印刷卡图重复的提示性文字"
            // ⇒ 默认全部屏蔽，只有打开 GM 命令框才显示；常显的只有下方"势力点"角标。
            bool hint = isFaceUp && CardTextVisibility.ShowHintText;
            if (_display == null) _display = GetNodeOrNull<Control>("AreaCardDisplay");   // 兜底：_Ready 之前调用
            if (_display != null) _display.Visible = hint;   // 灰底随文字一起消失（否则卡面像蒙了一层灰）
            if (_nameLabel != null) _nameLabel.Visible = hint;
            if (_powerLabel != null) _powerLabel.Visible = hint;
            if (_scoreLabel != null) _scoreLabel.Visible = hint;
            if (_marksLabel != null) _marksLabel.Visible = hint;

            if (_influenceLabel != null) _influenceLabel.Visible = isFaceUp && _influenceSide != 0;
            // 【毁灭·2026-11-22】翻面时毁灭角标同款跟随；翻转后"有没有势力"可能没变，
            // 但显隐必须是"正面才显示"（卡背朝上时一枚字都不该露）。
            if (_destroyLabel != null) _destroyLabel.Visible = isFaceUp && _destroyed;
            // 【JZ-RF03】时间标志角标同款：只有正面才显示，数量为 0 时恒隐藏。
            if (_timeMarkLabel != null) _timeMarkLabel.Visible = isFaceUp && _timeMarkCount > 0;
            RelayoutBadges();
        }

        /// <summary>
        /// 刷新显示（数据可能外部改变时调用）
        /// </summary>
        public void RefreshDisplay()
        {
            if (_data != null)
                Setup(_data);
        }

        // ============================================================
        // 交互（点击 + 拖拽）
        // ============================================================
        /// <summary>
        /// 【2026-10-30·**"点地区毫无反馈"的真正根因**】把点击**让给宿主地区槽位**（默认 false＝照旧可拖拽）。
        ///
        /// 地区卡面正好盖住槽位中央，而本类的 `OnGuiInput` 在左键按下时**无条件 `AcceptEvent()`**（起拖拽），
        /// 于是事件被标记"已处理"⇒ Godot 向上冒泡到父 `AreaSlot._GuiInput` 时直接跳过
        /// ⇒ `AreaSlot.OnAreaClicked` 永不触发，表现为"地区高亮后点击**毫无反馈**"。
        ///
        /// 选目标/分配类流程（机动、遏制、JC021 多选…）打开时由 `AreaSlot.IsTargetSelectable`
        /// 同步本标记为 true：此时左键**不拖拽、不 accept**，让事件继续冒泡到槽位的点击回调。
        /// </summary>
        public bool PassClickToHost { get; set; }

        /// <summary>
        /// 运行时判定"是否该把点击让给宿主槽位"。
        /// **不用缓存的 `PassClickToHost`**：快照重建会把地区卡 UI 换成新实例（而槽位的
        /// `IsTargetSelectable` 早已为 true），缓存值会漏同步 ⇒ 又变回"点了毫无反馈"。
        /// 沿父链现查 `AreaSlot.IsTargetSelectable`，代价可忽略但永不失效。
        /// </summary>
        private bool ShouldPassClickToHost()
        {
            if (PassClickToHost) return true;
            for (Node n = GetParent(); n != null; n = n.GetParent())
                if (n is AreaSlot slot) return slot.IsTargetSelectable;
            return false;
        }

        private void OnGuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton passMb && passMb.Pressed
                && passMb.ButtonIndex == MouseButton.Left && ShouldPassClickToHost())
                return;      // 关键：**不 AcceptEvent**，让冒泡继续到 `AreaSlot._GuiInput`
            GD.Print("[AreaCardUI] OnGuiInput 触发");
            if (@event is InputEventMouseButton mouse)
            {
                if (mouse.ButtonIndex == MouseButton.Left)
                {
                    if (mouse.Pressed)
                    {
                        // 开始拖拽
                        _isDragging = true;
                        _initialPosition = Position;
                        _dragOffset = GetGlobalMousePosition() - GlobalPosition;
                        // 提升层级（区域内卡牌拖拽态；层号由 Script.UI.Layers 统一分配）
                        ZIndex = Layers.CardDragging;
                        EmitSignal(SignalName.AreaCardDragStarted, this);
                        AcceptEvent();
                        GD.Print($"[AreaCardUI] 拖拽开始: {_data?.CardName}");
                    }
                    else if (_isDragging)
                    {
                        // 结束拖拽（未释放到目标）
                        _isDragging = false;
                        ZIndex = 0;
                        EmitSignal(SignalName.AreaCardDragEnded, this, false);
                        AcceptEvent();
                        GD.Print($"[AreaCardUI] 拖拽结束 (未放置)");
                    }
                }
            }
            else if (@event is InputEventMouseButton click && click.ButtonIndex == MouseButton.Left && click.Pressed)
            {
                // 单击（不拖拽时触发）
                EmitSignal(SignalName.AreaCardClicked, this);
                AcceptEvent();
            }
        }

        // 处理鼠标移动（拖拽中）
        public override void _Input(InputEvent @event)
        {
            if (@event is InputEventMouseMotion motion && _isDragging)
            {
                GlobalPosition = GetGlobalMousePosition() - _dragOffset;
                AcceptEvent();
            }
        }

        /// <summary>
        /// 取消拖拽（例如拖拽到非法区域时）
        /// </summary>
        public void CancelDrag()
        {
            if (!_isDragging) return;

            _isDragging = false;
            ZIndex = 0;
            // 不需要设置 Position，因为父容器会重新排列
            GD.Print("[AreaCardUI] 拖拽状态已取消");
        }
        // ============================================================
        // 辅助
        // ============================================================
        private void ClearLabels()
        {
            if (_nameLabel != null) _nameLabel.Text = "";
            if (_powerLabel != null) _powerLabel.Text = "";
            if (_scoreLabel != null) _scoreLabel.Text = "";
            if (_marksLabel != null) _marksLabel.Text = "";
        }

        private void CheckExports()
        {
            if (_cardImage == null) GD.PrintErr("[AreaCardUI] ❌ _cardImage 未绑定");
            if (_nameLabel == null) GD.PrintErr("[AreaCardUI] ❌ _nameLabel 未绑定");
            if (_powerLabel == null) GD.PrintErr("[AreaCardUI] ❌ _powerLabel 未绑定");
            if (_scoreLabel == null) GD.PrintErr("[AreaCardUI] ❌ _scoreLabel 未绑定");
            if (_marksLabel == null) GD.PrintErr("[AreaCardUI] ❌ _marksLabel 未绑定");
            if (_frontface == null) GD.PrintErr("[AreaCardUI] ❌ _frontface 未绑定");
            if (_backface == null) GD.PrintErr("[AreaCardUI] ❌ _backface 未绑定");
            if (_background == null) GD.PrintErr("[AreaCardUI] ❌ _background 未绑定");
        }
        /// <summary>
        /// 地区卡右下角的"势力标记"计数。
        /// <paramref name="localFirst"/> = true 时（联机镜像视图：本地座位 2）文案改用「本方/对手」，
        /// 否则仍是「P1/P2」——因为此时 P1 是**对手**，继续标 P1 会指错人。
        /// </summary>
        public void UpdateMarks(int p1, int p2, bool localFirst = false)
        {
            if (_marksLabel == null) return;
            _marksLabel.Text = localFirst ? $"本方 {p1} / 对手 {p2}" : $"P1: {p1}  P2: {p2}";
        }

        // ============================================================
        // 【选卡/找卡 UI 优化·批次 1】选目标"可选"黄色高光环
        // ------------------------------------------------------------
        // 与 `CardUI.SetSelectableHighlight` / `CouncilCardUI.SetSelectableHighlight` 逐字同款。
        // 用途：**以地区为目标**（机动类、12 张"打出目标＝地区"的卡等）时给地区卡画黄框，
        // 让"这一格地区可选"在视觉上可见（此前 `AreaSlot.SetHighlight` 的 `SelfModulate`
        // 画在**不自绘**的根节点上，玩家什么都看不到——本次一并修掉）。
        // ============================================================
        private bool _showSelectableHighlight = false;

        /// <summary>"可选目标"框颜色（默认原黄色；蒙版模式会换成绿/紫，见 <see cref="SetSelectableHighlight"/>）。</summary>
        public static readonly Color SelectableHighlightColor = new Color(1f, 0.85f, 0.1f);
        private Color _selectableHighlightColor = SelectableHighlightColor;
        /// <summary>【2026-10-16】"**已选中**"态（JC021 多选：地区已被选中）——与"可选"黄框**不同的颜色**
        /// （青色粗框），用户口径："JC021 选中地区后地区高亮消失，我需要一个**区别于原有高亮的其他高亮**
        /// 代表地区被选中"。两个标志可同时为真，绘制时**已选中优先**（粗青框覆盖黄框）。</summary>
        private bool _showChosenHighlight = false;

        /// <summary>地区卡"可选目标"黄色高光环（由 AreaSlot.SetHighlight 转发）。
        /// 【2026-11-07】增加颜色重载：蒙版模式（建立资产=绿 / 秘密派遣=紫）的落点描边要换色，
        /// 默认参数＝原黄色，(1, 0.85, 0.1) 保持不变。</summary>
        public void SetSelectableHighlight(bool on, Color? color = null)
        {
            var c = color ?? SelectableHighlightColor;
            if (_showSelectableHighlight == on && _selectableHighlightColor == c) return;
            _showSelectableHighlight = on;
            _selectableHighlightColor = c;
            QueueRedraw();
        }

        /// <summary>地区卡"已选中"青色粗框（由 AreaSlot.SetSelected 转发；与可选黄框区分）。</summary>
        public void SetChosenHighlight(bool on)
        {
            if (_showChosenHighlight == on) return;
            _showChosenHighlight = on;
            QueueRedraw();
        }

        public override void _Draw()
        {
            base._Draw();
            if (_showChosenHighlight)
            {
                // 已选中：**青色粗框**（宽 8、外扩 3），与"可选"黄框（宽 6、外扩 2）明显区分
                DrawRect(new Rect2(new Vector2(-3, -3), Size + new Vector2(6, 6)),
                    new Color(0.15f, 0.85f, 1f), false, 8f);
            }
            else if (_showSelectableHighlight)
            {
                // 外扩 2px、宽 6，与 CardUI / CouncilCardUI 同款视觉
                DrawRect(new Rect2(new Vector2(-2, -2), Size + new Vector2(4, 4)),
                    _selectableHighlightColor, false, 6f);
            }
        }

    }
}
