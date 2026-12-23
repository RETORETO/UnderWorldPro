using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Script.Game.Entities;

namespace Script.UI
{
    /// <summary>
    /// 【选卡/找卡 UI 优化·批次 2】选择窗的一次性请求参数（由 Arena 构造，协调器亦可复用）。
    /// 只承载"展示什么 + 选完交给谁"，**不含任何规则判定**（候选集合由 Controller 给定，本窗不增不减）。
    /// </summary>
    public sealed class CardPickRequest
    {
        /// <summary>窗口标题（＝效果提示语）。</summary>
        public string Title;
        /// <summary>标题下的一行提示（缺省时用"点选一张牌后按「确认」"）。</summary>
        public string Hint;
        /// <summary>候选卡（顺序＝Controller 给定顺序，本窗不改动）。</summary>
        public System.Collections.Generic.List<CardInstance> Cards;
        /// <summary>本次做选择的玩家（"你"的判定基准）。</summary>
        public int ChooserId;
        /// <summary>玩家 id → 显示名（Arena 注入；组件内不出现"玩家1/玩家2"字面量）。</summary>
        public Func<int, string> PlayerNameOf;
        /// <summary>地区 UID → 地区编号（Arena 注入）。</summary>
        public Func<string, int> AreaIndexOf;
        /// <summary>是否允许取消（false ⇒ 不显示取消按钮，且点窗外不关闭）。</summary>
        public bool AllowCancel;
        /// <summary>取消按钮文案（如"取消（不打出）"）。</summary>
        public string CancelLabel = "取消";
        /// <summary>选中并确认后回调一次。</summary>
        public Action<CardInstance> OnPicked;
        /// <summary>取消时回调一次（与 OnPicked 互斥，保证恰好交付一次）。</summary>
        public Action OnCancelled;

        /// <summary>
        /// 【2026-11-01 用户口径】**本窗需要选几张卡**（缺省 1＝沿用所有旧窗的单选语义）。
        ///
        /// `&gt; 1` 时进入**多选模式**：点击＝切换选中（选中数达上限后再点别的卡无效），
        /// **选满 PickCount 张"确认"才可点**；回包顺序＝玩家点击顺序（有序，便于"先选先处理"类效果）。
        /// 用户原话："需要选择两张卡的时候参数为2，并且选下两张卡才能点击确认"。
        /// </summary>
        public int PickCount = 1;

        /// <summary>
        /// 【XQ 批G·2026-11-03】多选模式下的**最低选取数**（`-1` 缺省＝必须恰好 `PickCount` 张）。
        /// `0` ⇒ 「至多 PickCount 张」：可以一张都不选直接确认（XQ048 街头演说家「寻找**至多**三张」）。
        /// 只放宽"确认"的门槛；上限仍是 `PickCount`（再多点会被忽略）。
        /// </summary>
        public int MinPick = -1;
        /// <summary>非空时按标志数计数，同一张卡可多次选择，直至达到该卡上限。</summary>
        public Dictionary<string, int> TimeMarkerLimits;

        public bool DistinctCardNames;
        public bool RightClickDeselect;
        public bool PrivateChoice;
        public Action<int> OnSeatShortcut;

        /// <summary>多选模式下的确认回调（与 <see cref="OnPicked"/> 二选一；列表有序＝点击顺序）。</summary>
        public Action<System.Collections.Generic.List<CardInstance>> OnPickedMany;

        /// <summary>
        /// 【JZ-RF04·2026-11-23】与本窗**同窗呈现**的**非卡目标（地区）**：`(地区UID, 显示名)`。
        ///
        /// 为什么需要：有些卡（JZ036 血祭「在目标角色、附属**或地区**上放置…」）的目标同时接受
        /// 场上卡与地区。旧实现把它拆成"指定角色或附属／指定地区"**两个入口**（先猜类型再选），
        /// 并且拖拽落点会被直接当作已选目标 ⇒ 玩家在同一个窗里看不到全部候选，也容易被落点锁死。
        /// 现在地区与卡在**同一个网格窗**里并排呈现，只能选一个（`OnPicked` / `OnPickedArea` 互斥）。
        /// 地区不是卡实例（没有卡面），因此以"整格按钮"呈现，尺寸与卡面槽一致。
        /// </summary>
        public System.Collections.Generic.List<(string Uid, string Label)> Areas
            = new System.Collections.Generic.List<(string, string)>();

        /// <summary>选中地区后的回调（与 <see cref="OnPicked"/> 互斥，保证恰好交付一次）。</summary>
        public Action<string> OnPickedArea;
    }

    /// <summary>
    /// 【选卡/找卡 UI 优化·批次 2】选择窗：**卡面网格 + 每卡所在区域标签 + 确认/取消**。
    /// 取代旧的 `ActivationChoiceWindow`（一列纯按钮、只显示卡名）作为"选卡"的主形态。
    ///
    /// 对照方案 §5.1 的三条既有坑（`InspectWindow` 踩过，务必沿用）：
    ///  ① `Window` 默认 100×100 且不按内容撑开 ⇒ **必须显式设 `Size`**；
    ///  ② **必须先 `AddChild` 再 `Init`**（`CardUI._Ready()` 的 `SetFace(false)` 否则会盖掉翻好的正面）；
    ///  ③ 子窗口有**自己的视口与渲染层级** ⇒ 窗内悬浮预览要**自带** `CardHoverPreview` 子节点。
    ///
    /// 点击捕获走 `CardUI.GuiInput`（不叠透明遮挡层）：遮挡层会吃掉 `MouseEntered`，
    /// 导致窗内悬浮预览失效。卡片在本窗内 `CanDrag=false`，`CardUI.OnGuiInput` 会提前返回，
    /// 故本窗的处理器能稳定收到左键。
    ///
    /// View 只负责"展示 + 收集一次选择"，**不写 Model**：落地由 `OnPicked` 的回调方（Controller）执行。
    /// </summary>
    public partial class CardPickWindow : Window
    {
        private CardPickRequest _req;
        private readonly System.Collections.Generic.List<CardInstance> _cards
            = new System.Collections.Generic.List<CardInstance>();
        private readonly System.Collections.Generic.Dictionary<string, CardUI> _cardUis
            = new System.Collections.Generic.Dictionary<string, CardUI>();

        private ScrollContainer _scroll;
        private Button _confirmBtn;
        private Label _hintRow;
        private string _selectedUid;
        /// <summary>【JZ-RF04】同窗呈现的地区目标选中值（与 `_selectedUid` 互斥）。</summary>
        private string _selectedAreaUid;
        private readonly System.Collections.Generic.Dictionary<string, Button> _areaButtons
            = new System.Collections.Generic.Dictionary<string, Button>();
        /// <summary>【2026-11-01】多选模式下的已选项（有序＝点击顺序）；单选模式恒为空/单元素。</summary>
        private readonly System.Collections.Generic.List<string> _selectedUids
            = new System.Collections.Generic.List<string>();
        private bool _done;

        private bool TimeAllocation => _req?.TimeMarkerLimits != null;
        private bool MultiMode => TimeAllocation || (_req?.PickCount ?? 1) > 1;
        private int NeedCount => System.Math.Max(1, _req?.PickCount ?? 1);
        /// <summary>
        /// 【XQ 批G】本窗"确认"所需的最低张数：`MinPick &gt;= 0` 时用它（至多 N 张，可为 0），
        /// 否则沿用旧口径＝必须恰好 `NeedCount` 张。
        /// </summary>
        private int NeedMin => _req != null && _req.MinPick >= 0
            ? System.Math.Min(_req.MinPick, NeedCount)
            : NeedCount;

        /// <summary>当前是否已有选中项（供外部查询，勿直接读私有字段）。</summary>
        public bool HasSelection => !string.IsNullOrEmpty(_selectedUid) || _selectedUids.Count > 0
                                    || !string.IsNullOrEmpty(_selectedAreaUid);

        internal string[] CopySelectedCardUids() => MultiMode ? _selectedUids.ToArray()
            : string.IsNullOrEmpty(_selectedUid) ? Array.Empty<string>() : new[] { _selectedUid };

        /// <summary>构建窗口内容（**必须在 `AddChild` 之后**调用，见类注释②）。</summary>
        public void Init(CardPickRequest req)
        {
            _req = req ?? new CardPickRequest();
            Title = string.IsNullOrEmpty(_req.Title) ? "选择卡牌" : _req.Title;

            _cards.Clear();
            if (_req.Cards != null)
                foreach (var c in _req.Cards)
                    if (c != null) _cards.Add(c);

            var panel = new PanelContainer();
            panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            AddChild(panel);
            UITheme.ApplyDialogShell(this, panel);
            var vb = new VBoxContainer();
            vb.AddThemeConstantOverride("separation", 10);
            panel.AddChild(vb);

            var hintRow = new Label
            {
                Text = string.IsNullOrEmpty(_req.Hint)
                    ? (MultiMode ? MultiHint(0) : "点选一张牌后按「确认」")
                    : _req.Hint,
                HorizontalAlignment = HorizontalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
            };
            _hintRow = hintRow;
            vb.AddChild(hintRow);

            // ---- 卡面横排（单行"胶片条"；一次最多看 7.5 张，超出靠底部横向滚动条左右滑）----
            // 【2026-10-19 用户口径】旧实现是**固定最多 6 列的网格**，卡一多就换行、只做纵向滚动，
            // 玩家永远看不到"第 7 张以后"，也拿不到"还剩多少"的视觉提示。现改为：
            //  · 全部卡排成**一行**（HBox），只开**横向**滚动（竖向禁用，避免误滚出可视区）；
            //  · 卡面缩放按"7.5 张刚好占满可用宽度"**反算**：1280+ 屏 ≈ 1.0（战场满尺寸 140×196），
            //    小屏自动回落到 0.55 下限；第 8 张只露半张＝"右边还有卡"的天然提示；
            //  · 卡少时窗口跟着变窄（不强行占满 7.5 张的宽度）。
            // 注意：卡面槽必须显式定尺寸（旧坑：CardUI 直接进 VBox 会被横向拉伸到列宽）。
            float cardBaseW = CardLayoutHelper.CARD_WIDTH, cardBaseH = CardLayoutHelper.CARD_HEIGHT;
            const float VisibleCards = 7.5f;      // 一次最多显示的卡数（半张＝滚动提示）
            const float gapX = 10f, colPad = 10f, labelH = 44f, scrollBarH = 14f;
            // 【JZ-RF04】地区格与卡面格同宽同高，一并计入"要显示多少个单元"。
            int n = System.Math.Max(1, _cards.Count + (_req?.Areas?.Count ?? 0));

            var screen = GetTree()?.Root?.GetVisibleRect().Size ?? new Vector2(1280, 720);
            float maxWinW = System.Math.Min(1184f, screen.X * 0.92f);
            float maxWinH = System.Math.Max(260f, screen.Y * 0.86f);

            // 可用宽度 = 窗口上限 − 左右留白 − 横向滚动条占位
            float avail = System.Math.Max(220f, maxWinW - 60f - scrollBarH);
            // 7.5 个"卡宽 + 间距"单元刚好铺满 avail（最后一张后面不留间距）
            float unit = (avail + gapX) / VisibleCards;
            float dispW0 = System.Math.Max(1f, unit - gapX);
            float cardScale = System.Math.Clamp(dispW0 / cardBaseW, 0.55f, 1.0f);
            float dispW = cardBaseW * cardScale;
            float dispH = cardBaseH * cardScale;
            float colW = dispW + colPad;

            // 卡面 + 间距 + 区域标签 + 横向滚动条（滚动条在卡片外侧底部）
            float scrollH = dispH + 4f + labelH + scrollBarH;
            // 要显示的宽度：min(全部卡, 7.5 张)；卡少时窗口自然变窄（末张后面不留间距）
            float contentW = n * (dispW + gapX) - gapX;
            float scrollW = System.Math.Min(contentW, avail);

            _scroll = new ScrollContainer
            {
                CustomMinimumSize = new Vector2(scrollW, scrollH),
                SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
                VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
                ScrollHorizontal = 0,
            };
            vb.AddChild(_scroll);

            var row = new HBoxContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,   // 不随滚动容器横向拉伸
            };
            row.AddThemeConstantOverride("separation", (int)gapX);
            _scroll.AddChild(row);

            var cardScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            foreach (var inst in _cards)
            {
                var col = new VBoxContainer { CustomMinimumSize = new Vector2(colW, 0) };
                col.AddThemeConstantOverride("separation", 4);
                row.AddChild(col);

                // 卡面槽：显式尺寸 + 鼠标穿透（卡面本身仍是 Click 的接收者）
                var slot = new Control
                {
                    CustomMinimumSize = new Vector2(dispW, dispH),
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                col.AddChild(slot);

                CardUI ui = null;
                if (cardScene != null)
                {
                    ui = cardScene.Instantiate<CardUI>();
                    ui.CanDrag = false;           // 选择窗只展示，不可拖动
                    ui.FreezeSmoothMove = true;   // 位置由容器统一排布
                    slot.AddChild(ui);            // 先入树（`_Ready` 会写 PivotOffset/SetFace(false)）
                    ui.PivotOffset = Vector2.Zero;      // 缩放锚点归零：否则缩放会把卡面推离左上角
                    ui.Scale = new Vector2(cardScale, cardScale);
                    ui.Position = Vector2.Zero;
                    ui.Setup(inst);
                    ui.SetGridCandidate(true);
                    ArenaOl.BindMirror(ui,inst.UID,grid:true);
                    // 隐藏占位（对手手牌/牌库）只画卡背；其余一律显示真卡面（单机热座无信息隔离问题）
                    ui.SetFace(!inst.IsHidden && !inst.IsPlanFaceDown);
                    if (ui.VisualFaceUp) CardBadges.ApplyFor(ui, inst, registerHover: false);
                    if (TimeAllocation && _req.TimeMarkerLimits.TryGetValue(inst.UID, out int available))
                        CardBadges.ShowTimeAllocation(ui, 0, available, grid: true);
                    ui.GuiInput += ev => OnCardGuiInput(ev, ui);
                    if (!string.IsNullOrEmpty(inst.UID)) _cardUis[inst.UID] = ui;
                }
                else
                {
                    // 场景缺失兜底：至少显示卡名，绝不静默丢信息
                    col.AddChild(new Label
                    {
                        Text = inst.PlayerTemplate?.CardName ?? inst.UID,
                        AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    });
                }

                // ---- 所在区域标签（唯一解析入口，明确到"哪个玩家 / 哪个地区"）----
                string zoneText = CardZoneLabel.Describe(inst, _req.ChooserId, _req.PlayerNameOf, _req.AreaIndexOf);
                col.AddChild(new Label
                {
                    Text = zoneText,
                    TooltipText = zoneText,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    CustomMinimumSize = new Vector2(colW, labelH),
                    SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
                });
            }

            // ---- 【JZ-RF04】地区格（与卡面格同排同尺寸，单选、与卡互斥）----
            if (_req?.Areas != null)
            {
                foreach (var (areaUid, label) in _req.Areas)
                {
                    if (string.IsNullOrEmpty(areaUid)) continue;
                    var col = new VBoxContainer { CustomMinimumSize = new Vector2(colW, 0) };
                    col.AddThemeConstantOverride("separation", 4);
                    row.AddChild(col);

                    var btn = new Button
                    {
                        Text = string.IsNullOrEmpty(label) ? "地区" : label,
                        ToggleMode = true,
                        CustomMinimumSize = new Vector2(dispW, dispH),
                        AutowrapMode = TextServer.AutowrapMode.WordSmart,
                        ClipText = false,
                    };
                    string capturedUid = areaUid;
                    UITheme.ApplySecondaryButton(btn);
                    CardGlow areaGlow = null;
                    CardGlow.Apply(btn,ref areaGlow,Rim.Grid);
                    btn.Toggled += on => CardGlow.Apply(btn,ref areaGlow,on ? Rim.Pick : Rim.Grid);
                    btn.Pressed += () => SelectArea(capturedUid);
                    col.AddChild(btn);
                    _areaButtons[areaUid] = btn;

                    col.AddChild(new Label
                    {
                        Text = "地区",
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Top,
                        CustomMinimumSize = new Vector2(colW, labelH),
                        SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
                    });
                }
            }

            // ---- 确认 / 取消 ----
            var btnRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            btnRow.AddThemeConstantOverride("separation", 16);

            _confirmBtn = new Button
            {
                Text = "确认",
                Disabled = true,   // 未选中不可确认
                CustomMinimumSize = new Vector2(120, 0),
            };
            UITheme.ApplyPrimaryButton(_confirmBtn);
            _confirmBtn.Pressed += Confirm;
            btnRow.AddChild(_confirmBtn);
            // 【XQ 批G·2026-11-03】多选模式按**下限**初始化一次可用性：上面的 `Disabled = true` 是单选语义
            // （未选中不可确认），而「**至多** N 张」的下限是 0 ⇒ 一进窗就该能直接确认"一张都不选"。
            // 缺这一句时玩家必须先随便点一张再取消，才能解锁确认键。
            if (MultiMode) UpdateMultiConfirmState();

            if (_req.AllowCancel)
            {
                var cancel = new Button
                {
                    Text = string.IsNullOrEmpty(_req.CancelLabel) ? "取消" : _req.CancelLabel,
                    CustomMinimumSize = new Vector2(120, 0),
                };
                UITheme.ApplySecondaryButton(cancel);
                cancel.Pressed += Cancel;
                btnRow.AddChild(cancel);
            }
            vb.AddChild(btnRow);
            UITheme.ApplyDialogText(panel);

            // ---- 窗内专用悬浮预览（子窗口自有视口，主视口浮层压不到窗上）----
            // 【2026-10-19】卡面已放大到接近满尺寸（scale≈1.0），仍按 0.72 预览会"越看越小"⇒ 预览恒定略大于卡面。
            var hover = new CardHoverPreview
            {
                Name = CardPreviewBus.WindowOverlayName,
                PreviewScale = System.Math.Max(0.86f, cardScale + 0.1f),
            };
            hover.CanPreviewOverride = c => c != null && !c.IsHidden && !c.IsPlanFaceDown && _cards.Contains(c);
            AddChild(hover);
            AddChild(new PickBadgePeek { IsNested = true, BrowseOnly = true, Preview = hover });

            // ---- 显式窗口尺寸（Window 默认 100×100，PopupCentered 只按当前 Size）----
            // 宽高都按"内容 + 留白"算，并钳制在屏幕内（见上方 maxWinW/maxWinH）。
            // 高度：标题栏 36 + 提示 26 + 间距 10 + 卡面区 + 间距 10 + 按钮行 44 + 内边距 12
            float winH = 36f + 26f + 10f + scrollH + 10f + 44f + UITheme.DialogPadding * 2f;
            Size = new Vector2I(
                (int)System.Math.Clamp(scrollW + 60f, 420f, maxWinW),
                (int)System.Math.Clamp(winH, 240f, maxWinH));

            // 关闭语义：允许取消 ⇒ **仅**"取消"按钮 / 窗口关闭按钮（X）＝ 取消；不允许 ⇒ 一律忽略（强制选择）。
            // 【2026-10-19 修复·JC107】**点窗口外 ≠ 取消**：用户去点场上 hover 展开面板里的卡（资产/墓地/角标）
            // 期望"等效窗口内选中同一张卡"（`SelectByUid`），而旧实现订阅 `FocusExited` 会在鼠标点到主视口
            // 时把选卡窗取消掉 ⇒ 点 hover 面板的卡变成了"取消"。故不再订阅 FocusExited，取消只走显式按钮。
            CloseRequested += OnCloseRequested;
            if (_req.OnSeatShortcut != null) WindowInput += OnSeatShortcut;
        }

        private void OnSeatShortcut(InputEvent ev)
        {
            if (_done || ev is not InputEventKey { Pressed: true, Echo: false } key) return;
            if (key.Keycode == Key.F1) _req.OnSeatShortcut(1);
            else if (key.Keycode == Key.F2) _req.OnSeatShortcut(2);
        }

        private void OnCloseRequested()
        {
            if (GuiDisableInput) return;
            if (_done) return;
            if (_req == null || !_req.AllowCancel) return;   // 强制选择期间忽略关闭请求
            Cancel();
        }

        private void OnCardGuiInput(InputEvent ev, CardUI ui)
        {
            if (_done || ev is not InputEventMouseButton { Pressed: true } mb || ui?.Instance == null) return;
            if (mb.ButtonIndex == MouseButton.Left) Select(ui.Instance.UID);
            else if (mb.ButtonIndex == MouseButton.Right && MultiMode && (TimeAllocation || _req.RightClickDeselect)) DeselectMulti(ui);
            else return;
            ui.AcceptEvent();
        }

        /// <summary>该 uid 是否属于本次候选（供 P3b 角标展开面板判断"点了有没有用"）。</summary>
        public bool HasCard(string uid) => !string.IsNullOrEmpty(uid) && _cardUis.ContainsKey(uid);

        /// <summary>
        /// 【跨方案接口】把指定 uid 置为选中（**只置选中，不提交、不关窗**）。
        /// 供协调器"选择窗模式下点场上高亮的卡"（方案 4.5）与《UI美化》的 hover 展开面板复用；
        /// 对"该卡当前没有场上 UI（折叠/层叠中）"同样有效——只要它在本次候选里即可。
        /// </summary>
        public void SelectByUid(string uid)
        {
            if (_done || string.IsNullOrEmpty(uid)) return;
            if (!_cardUis.ContainsKey(uid))
            {
                GD.Print($"[CardPickWindow] SelectByUid 忽略：{uid} 不在本次候选内");
                return;
            }
            Select(uid);
        }

        private void Select(string uid)
        {
            if (_done || string.IsNullOrEmpty(uid)) return;

            // ---- 多选模式（`PickCount > 1`）：点击＝切换选中，选满才允许确认 ----
            if (MultiMode)
            {
                if (!_cardUis.TryGetValue(uid, out var mui) || mui == null || !GodotObject.IsInstanceValid(mui)) return;
                if (TimeAllocation)
                {
                    ChangeTimeAllocation(mui, true);
                    return;
                }
                if (_selectedUids.Contains(uid))
                {
                    if (!_req.RightClickDeselect) DeselectMulti(mui);
                    return;
                }
                if (_selectedUids.Count >= NeedCount)
                {
                    GD.Print($"[CardPickWindow] 已选满 {NeedCount} 张，需先取消一张才能改选（忽略 {uid}）");
                    return;
                }
                if (_req.DistinctCardNames && _selectedUids.Any(selected => string.Equals(
                    _cardUis[selected].Instance?.PlayerTemplate?.CardName,
                    mui.Instance?.PlayerTemplate?.CardName, StringComparison.Ordinal))) return;
                _selectedUids.Add(uid);
                mui.SetPickedHighlight(true);
                _scroll?.EnsureControlVisible(mui);
                UpdateMultiConfirmState();
                return;
            }

            if (_selectedUid == uid) return;   // 重复点同一张：保持选中（不来回切换，避免误触取消）
            ClearAreaSelection();              // 【JZ-RF04】卡与地区只能选一个

            if (!string.IsNullOrEmpty(_selectedUid)
                && _cardUis.TryGetValue(_selectedUid, out var prev) && prev != null
                && GodotObject.IsInstanceValid(prev))
            {
                prev.SetPickedHighlight(false);
            }

            _selectedUid = uid;
            if (_cardUis.TryGetValue(uid, out var ui) && ui != null && GodotObject.IsInstanceValid(ui))
            {
                ui.SetPickedHighlight(true);
                _scroll?.EnsureControlVisible(ui);   // 长列表时滚到该项
            }
            if (_confirmBtn != null) _confirmBtn.Disabled = false;
        }

        private void DeselectMulti(CardUI ui)
        {
            if (TimeAllocation)
            {
                ChangeTimeAllocation(ui, false);
                return;
            }
            if (!_selectedUids.Remove(ui.Instance.UID)) return;
            ui.SetPickedHighlight(false);
            UpdateMultiConfirmState();
        }

        private void ChangeTimeAllocation(CardUI ui, bool add)
        {
            string uid = ui.Instance.UID;
            if (!_req.TimeMarkerLimits.TryGetValue(uid, out int limit)) return;
            int count = _selectedUids.Count(id => id == uid);
            if (add)
            {
                if (count >= limit || _selectedUids.Count >= NeedCount) return;
                _selectedUids.Add(uid);
                count++;
            }
            else
            {
                if (count == 0) return;
                _selectedUids.RemoveAt(_selectedUids.LastIndexOf(uid));
                count--;
            }
            ui.SetPickedHighlight(count > 0);
            CardBadges.ShowTimeAllocation(ui, count, limit, grid: true);
            _scroll?.EnsureControlVisible(ui);
            UpdateMultiConfirmState();
        }

        /// <summary>
        /// 【JZ-RF04·2026-11-23】选中一个**地区**格（与卡面选中互斥）。
        /// 语义与 `Select(uid)` 同款：单选模式下"点一个即选中"，需按「确认」才交付。
        /// </summary>
        private void SelectArea(string areaUid)
        {
            if (_done || string.IsNullOrEmpty(areaUid)) return;
            if (MultiMode)
            {
                // 多选窗不支持地区目标（"多选地区"目前没有卡文需求）⇒ 忽略，避免出现半实现状态。
                GD.Print($"[CardPickWindow] 多选窗忽略地区目标 {areaUid}");
                return;
            }
            if (_selectedAreaUid == areaUid)
            {
                // 再点一次＝取消（与 ToggleMode 的视觉一致）
                ClearAreaSelection();
                if (_confirmBtn != null) _confirmBtn.Disabled = string.IsNullOrEmpty(_selectedUid);
                return;
            }

            // 清掉卡面选中
            if (!string.IsNullOrEmpty(_selectedUid)
                && _cardUis.TryGetValue(_selectedUid, out var prev) && prev != null
                && GodotObject.IsInstanceValid(prev))
                prev.SetPickedHighlight(false);
            _selectedUid = null;

            _selectedAreaUid = areaUid;
            foreach (var kv in _areaButtons)
                if (kv.Value != null && GodotObject.IsInstanceValid(kv.Value))
                    kv.Value.ButtonPressed = (kv.Key == areaUid);
            if (_confirmBtn != null) _confirmBtn.Disabled = false;
        }

        private void ClearAreaSelection()
        {
            _selectedAreaUid = null;
            foreach (var kv in _areaButtons)
                if (kv.Value != null && GodotObject.IsInstanceValid(kv.Value))
                    kv.Value.ButtonPressed = false;
        }

        /// <summary>多选模式下刷新"已选 X/N"提示与"确认"可用性（选满才能点）。</summary>
        private void UpdateMultiConfirmState()
        {
            int got = _selectedUids.Count;
            foreach (var (id, card) in _cardUis)
            {
                bool available = got < NeedCount && (!TimeAllocation ||
                    _selectedUids.Count(x => x == id) < _req.TimeMarkerLimits.GetValueOrDefault(id));
                if (available && _req.DistinctCardNames)
                    available = !_selectedUids.Any(x => _cardUis[x].Instance?.PlayerTemplate?.CardName ==
                        card.Instance?.PlayerTemplate?.CardName);
                card.SetGridCandidate(available);
            }
            if (_hintRow != null) _hintRow.Text = MultiHint(got);
            if (_confirmBtn != null) _confirmBtn.Disabled = got < NeedMin;
        }

        /// <summary>
        /// 多选模式的一行提示（`NeedMin == NeedCount` 时逐字沿用旧文案）。
        /// 【XQ 批G】`NeedMin &lt; NeedCount`＝「至多 N 张」，文案改成"最多 N 张"并说明下限，
        /// 否则玩家会以为必须选满（卡文是「寻找**至多**三张」）。
        /// </summary>
        private string MultiHint(int got)
        {
            if (TimeAllocation)
            {
                string rule = NeedMin == NeedCount ? $"须选满 {NeedCount} 个"
                    : NeedMin == 0 ? "可不选" : $"至少选 {NeedMin} 个";
                return $"时间标志已选 {got}/{NeedCount} 个（{rule}）。左键增加，右键减少，点击「确认」提交。";
            }
            if (_req.RightClickDeselect && _req.DistinctCardNames)
                return $"已选 {got}/{NeedCount} 张（每个名称限一张）。左键选牌，右键取消选中，点击「确认」提交。";
            if (NeedMin < NeedCount)
            {
                string tail = NeedMin <= 0 ? "也可以一张都不选" : $"至少选 {NeedMin} 张才能确认";
                return got >= NeedCount
                    ? $"已选 {got}/{NeedCount} 张（已达上限），可以确认"
                    : $"最多选择 {NeedCount} 张牌（已选 {got}/{NeedCount}），{tail}";
            }
            return got >= NeedCount
                ? $"已选 {got}/{NeedCount} 张，可以确认"
                : $"请选择 {NeedCount} 张牌（已选 {got}/{NeedCount}），选满后才能确认";
        }

        private void Confirm()
        {
            if (_done) return;

            if (MultiMode)
            {
                // 【XQ 批G】下限改判 `NeedMin`：缺省恰等于 `NeedCount`（旧语义逐字不变），
                // 「至多 N 张」时 `NeedMin` 可为 0 ⇒ 玩家不选也能确认。
                if (_selectedUids.Count < NeedMin)
                {
                    GD.Print($"[CardPickWindow] 多选未达下限（{_selectedUids.Count}/{NeedMin}）→ 忽略确认");
                    return;
                }
                var picked = new System.Collections.Generic.List<CardInstance>();
                foreach (var uid in _selectedUids)
                    if (_cardUis.TryGetValue(uid, out var u) && u?.Instance != null) picked.Add(u.Instance);
                if (picked.Count < NeedMin) return;
                CloseSilently();
                _req?.OnPickedMany?.Invoke(picked);
                return;
            }

            // 【JZ-RF04】地区选中 ⇒ 交给 OnPickedArea（与卡回调互斥，恰好交付一次）
            if (!string.IsNullOrEmpty(_selectedAreaUid))
            {
                var areaUid = _selectedAreaUid;
                CloseSilently();
                _req?.OnPickedArea?.Invoke(areaUid);
                return;
            }

            if (string.IsNullOrEmpty(_selectedUid)) return;
            if (!_cardUis.TryGetValue(_selectedUid, out var ui) || ui?.Instance == null) return;
            var one = ui.Instance;

            // 先关窗、再回调：回调里常会立刻打开下一个窗口，本窗仍是可见模态时会把新窗吞掉
            // （同 `ActivationChoiceWindow.Dismiss` 的既有教训）。
            CloseSilently();
            _req?.OnPicked?.Invoke(one);
        }

        private void Cancel()
        {
            if (_done) return;
            CloseSilently();
            _req?.OnCancelled?.Invoke();
        }

        /// <summary>
        /// 由外部收尾时**静默关闭**（不回调）：用于协调器已从别的出口结束本次选择
        /// （如场上右键取消）——避免 `OnCancelled` 被交付第二次。
        /// </summary>
        public void CloseSilently()
        {
            if (_done) return;
            _done = true;
            if (GetParent() is ArenaOl arena)
                foreach (var card in _cardUis.Values) arena.ReleaseGrid(card);
            PopupTransition.Close(this, free: true, animate: _req?.PrivateChoice != true);
        }
    }

    // 子窗口独立命中，避免把候选角标注册到战场坐标系或触发场上选卡/发动。
    internal partial class PickBadgePeek : CardBadgePeek
    {
        internal CardHoverPreview Preview;
        private ulong _closeAt;

        public override void _Ready()
        {
            base._Ready();
            ZIndex = Layers.CardHoverPreview;
        }

        public override void _Process(double delta)
        {
            var view = GetViewport();
            var mouse = view.GetMousePosition();
            if (Visible && (HoldOpen || ContainsGlobalPoint(mouse)))
            {
                _closeAt = Time.GetTicksMsec() + 160;
                TickMemberHover(mouse);
                return;
            }

            // 只检查滚动裁剪后鼠标实际命中的卡。
            Control hit = view.GuiGetHoveredControl();
            while (hit != null && hit is not CardUI) hit = hit.GetParent() as Control;
            if (hit is CardUI { VisualFaceUp: true } ui && !Preview.ClickPinned &&
                (TryOpen(ui, CardBadgeKind.Seal, mouse) || TryOpen(ui, CardBadgeKind.Attach, mouse)))
            {
                _closeAt = Time.GetTicksMsec() + 160;
                return;
            }
            if (!Visible || Time.GetTicksMsec() < _closeAt) return;
            HideNow();
            if (hit is CardUI { VisualFaceUp: true } card) card.OnMouseEnteredPreview();
        }

        internal bool TryOpen(CardUI ui, CardBadgeKind kind, Vector2 mouse)
        {
            var pill = CardBadges.GetRelationPill(ui, kind);
            if (pill == null || !pill.IsVisibleInTree() ||
                !CardLayoutHelper.VisualGlobalRect(pill).HasPoint(mouse)) return false;
            Preview.HidePreview();
            if (Visible && Host == pill) return true;
            var cards = MembersOf(ui.Instance, kind);
            if (cards.Count == 0) return false;
            HideNow();
            ShowNear(pill, kind == CardBadgeKind.Seal ? "封印卡" : "附属卡", cards, null, null);
            // 选卡窗通常只有一张卡高。侧面放得下时让出两颗角标，便于来回切换。
            Rect2 anchor = CardLayoutHelper.VisualGlobalRect(pill);
            float right = anchor.End.X + 6f;
            float left = anchor.Position.X - Size.X - 6f;
            Vector2 bounds = GetViewportRect().Size;
            if (right + Size.X <= bounds.X - 4f || left >= 4f)
                GlobalPosition = new Vector2(right + Size.X <= bounds.X - 4f ? right : left,
                    Mathf.Clamp(anchor.GetCenter().Y - Size.Y / 2f, 4f, Mathf.Max(4f, bounds.Y - Size.Y - 4f)));
            return true;
        }
    }
}
